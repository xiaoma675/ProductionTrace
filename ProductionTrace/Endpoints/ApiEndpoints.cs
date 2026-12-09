using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TraceSystem.Api.Data;
using TraceSystem.Api.Domain;
using TraceSystem.Api.Services;

namespace TraceSystem.Api.Endpoints;

public record LoginRequest(string Username, string Password);
public record CreateBatchRequest(string BatchNo, string ProductModel, string LineCode, int PlannedQty);

public static class ApiEndpoints
{
    public static void MapApiEndpoints(this WebApplication app)
    {
        // ============ 设备上报（API Key 认证） ============
        app.MapPost("/api/ingest/station", async (RawStationMessage msg, DeviceMessageBus bus, HttpContext http, IConfiguration cfg) =>
        {
            var key = http.Request.Headers["X-Api-Key"].ToString();
            var expected = cfg["Channels:Http:ApiKey"];
            if (string.IsNullOrEmpty(expected) || key != expected)
                return Results.Json(new { message = "无效的 API Key" }, statusCode: 401);

            if (string.IsNullOrWhiteSpace(msg.LineCode) || string.IsNullOrWhiteSpace(msg.StationCode) || string.IsNullOrWhiteSpace(msg.SerialNo))
                return Results.BadRequest(new { message = "LineCode / StationCode / SerialNo 不能为空" });

            await bus.PublishAsync(msg, http.RequestAborted);
            return Results.Accepted();
        });

        var api = app.MapGroup("/api");

        // ============ 登录 ============
        api.MapPost("/auth/login", async (LoginRequest req, AppDbContext db, JwtService jwt, HttpContext http) =>
        {
            var hash = DbSeeder.Hash(req.Password ?? "");
            var user = await db.Users.FirstOrDefaultAsync(u => u.Username == req.Username && u.PasswordHash == hash && u.IsEnabled);
            if (user is null) return Results.Json(new { message = "用户名或密码错误" }, statusCode: 401);

            db.OperationLogs.Add(new OperationLog
            {
                Username = user.Username,
                Action = "登录",
                Detail = "用户登录成功",
                Ip = http.Connection.RemoteIpAddress?.ToString(),
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();

            return Results.Ok(new { token = jwt.Generate(user), username = user.Username, displayName = user.DisplayName, role = user.Role });
        });

        // ============ 以下需 JWT ============
        var authed = app.MapGroup("/api").RequireAuthorization();

        authed.MapGet("/auth/me", (ClaimsPrincipal u) => Results.Ok(new
        {
            username = u.Identity?.Name,
            displayName = u.FindFirst("displayName")?.Value,
            role = u.FindFirst(ClaimTypes.Role)?.Value
        }));

        authed.MapGet("/lines", async (AppDbContext db) => Results.Ok(
            await db.Lines.Include(l => l.Stations).OrderBy(l => l.Code)
                .Select(l => new
                {
                    l.Code,
                    l.Name,
                    stations = l.Stations.OrderBy(s => s.OrderNo).Select(s => new { s.Code, s.Name, type = s.Type.ToString() })
                }).ToListAsync()));

        // ============ 批次 ============
        authed.MapGet("/batches", async (AppDbContext db, int page, int size) =>
        {
            page = page <= 0 ? 1 : page; size = size <= 0 ? 20 : Math.Min(size, 200);
            var q = db.Batches.AsNoTracking().OrderByDescending(b => b.CreatedAt);
            var total = await q.CountAsync();
            var items = await q.Skip((page - 1) * size).Take(size).ToListAsync();
            return Results.Ok(new { total, page, size, items });
        });

        authed.MapPost("/batches", async (CreateBatchRequest req, AppDbContext db, ClaimsPrincipal user) =>
        {
            if (string.IsNullOrWhiteSpace(req.BatchNo)) return Results.BadRequest(new { message = "批次号不能为空" });
            if (await db.Batches.AnyAsync(b => b.BatchNo == req.BatchNo)) return Results.Conflict(new { message = "批次号已存在" });

            var line = await db.Lines.FirstOrDefaultAsync(l => l.Code == req.LineCode);
            if (line is null) return Results.BadRequest(new { message = $"产线 {req.LineCode} 不存在" });

            var batch = new Batch
            {
                BatchNo = req.BatchNo,
                ProductModel = req.ProductModel ?? "",
                LineId = line.Id,
                LineCode = line.Code,
                PlannedQty = req.PlannedQty,
                CreatedAt = DateTime.UtcNow,
                CreatedBy = user.Identity?.Name ?? "unknown"
            };
            db.Batches.Add(batch);
            db.OperationLogs.Add(new OperationLog
            {
                Username = user.Identity?.Name ?? "unknown",
                Action = "创建批次",
                Detail = $"批次号={batch.BatchNo} 产线={batch.LineCode} 数量={batch.PlannedQty}",
                CreatedAt = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
            return Results.Ok(batch);
        });

        // ============ 产品追溯（核心接口） ============
        authed.MapGet("/trace/{serialNo}", async (string serialNo, AppDbContext db) =>
        {
            var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.SerialNo == serialNo);
            if (product is null) return Results.NotFound(new { message = $"未找到序列号 {serialNo} 的产品" });

            var records = await db.StationRecords.AsNoTracking()
                .Where(r => r.SerialNo == serialNo).OrderBy(r => r.ReportedAt).ToListAsync();
            var alarms = await db.Alarms.AsNoTracking()
                .Where(a => a.SerialNo == serialNo).OrderBy(a => a.CreatedAt).ToListAsync();

            return Results.Ok(new
            {
                product.SerialNo,
                product.BatchNo,
                product.LineCode,
                status = product.Status.ToString(),
                product.CreatedAt,
                product.LastUpdatedAt,
                records = records.Select(r => new
                {
                    r.LineCode,
                    r.StationCode,
                    recordType = r.RecordType.ToString(),
                    payload = SafeParse(r.PayloadJson),
                    r.Result,
                    r.IsError,
                    r.ErrorMessage,
                    r.ReportedAt
                }),
                alarms
            });
        });

        // ============ 产品 / 报警 列表 ============
        authed.MapGet("/products", async (AppDbContext db, string? lineCode, string? status, int page, int size) =>
        {
            page = page <= 0 ? 1 : page; size = size <= 0 ? 20 : Math.Min(size, 200);
            var q = db.Products.AsNoTracking().AsQueryable();
            if (!string.IsNullOrEmpty(lineCode)) q = q.Where(p => p.LineCode == lineCode);
            if (!string.IsNullOrEmpty(status) && Enum.TryParse<ProductStatus>(status, true, out var st))
                q = q.Where(p => p.Status == st);

            var total = await q.CountAsync();
            var items = await q.OrderByDescending(p => p.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync();
            return Results.Ok(new { total, page, size, items });
        });

        authed.MapGet("/alarms", async (AppDbContext db, string? lineCode, int page, int size) =>
        {
            page = page <= 0 ? 1 : page; size = size <= 0 ? 20 : Math.Min(size, 200);
            var q = db.Alarms.AsNoTracking().AsQueryable();
            if (!string.IsNullOrEmpty(lineCode)) q = q.Where(a => a.LineCode == lineCode);
            var total = await q.CountAsync();
            var items = await q.OrderByDescending(a => a.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync();
            return Results.Ok(new { total, page, size, items });
        });

        // ============ 管理员：操作日志 ============
        authed.MapGet("/admin/logs", async (AppDbContext db, int page, int size) =>
        {
            page = page <= 0 ? 1 : page; size = size <= 0 ? 50 : Math.Min(size, 200);
            var q = db.OperationLogs.AsNoTracking();
            var total = await q.CountAsync();
            var items = await q.OrderByDescending(l => l.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync();
            return Results.Ok(new { total, page, size, items });
        }).RequireAuthorization("AdminOnly");
    }

    private static JsonElement SafeParse(string json)
    {
        try { return JsonSerializer.Deserialize<JsonElement>(json); }
        catch { return JsonSerializer.SerializeToElement(new { raw = json }); }
    }
}