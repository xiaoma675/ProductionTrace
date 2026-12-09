using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using TraceSystem.Api.Data;
using TraceSystem.Api.Domain;
using TraceSystem.Api.Hubs;

namespace TraceSystem.Api.Services;

public class DashboardBroadcaster : BackgroundService
{
    private readonly IHubContext<DashboardHub> _hub;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DashboardBroadcaster> _logger;

    public DashboardBroadcaster(IHubContext<DashboardHub> hub, IServiceScopeFactory scopeFactory, ILogger<DashboardBroadcaster> logger)
    {
        _hub = hub; _scopeFactory = scopeFactory; _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

                var now = DateTime.UtcNow;
                var lines = await db.Lines.OrderBy(l => l.Code).ToListAsync(ct);
                var list = new List<object>();

                foreach (var line in lines)
                {
                    var stats = await db.Products.Where(p => p.LineId == line.Id)
                        .GroupBy(p => p.Status)
                        .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);

                    var total = stats.Sum(s => s.Count);
                    var ok = stats.FirstOrDefault(s => s.Status == ProductStatus.Pass)?.Count ?? 0;
                    var ng = stats.FirstOrDefault(s => s.Status == ProductStatus.Fail)?.Count ?? 0;

                    var lastReportAt = await db.StationRecords.Where(r => r.LineId == line.Id)
                        .OrderByDescending(r => r.ReportedAt).Select(r => (DateTime?)r.ReportedAt).FirstOrDefaultAsync(ct);

                    var online = lastReportAt.HasValue && (now - lastReportAt.Value).TotalSeconds < 10;

                    list.Add(new { lineCode = line.Code, lineName = line.Name, total, ok, ng, online, lastReportAt });
                }

                await _hub.Clients.All.SendAsync("dashboard", new { timestamp = now, lines = list }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) { _logger.LogError(ex, "看板推送失败"); }

            await Task.Delay(1000, ct);   // 1 秒推送（满足 <2 秒）
        }
    }
}