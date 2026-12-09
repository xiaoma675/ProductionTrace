using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using TraceSystem.Api.Domain;

namespace TraceSystem.Api.Data;

public static class DbSeeder
{
    public static string Hash(string input) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));

    public static async Task SeedAsync(AppDbContext db)
    {
        if (!await db.Users.AnyAsync())
        {
            db.Users.AddRange(
                new User { Username = "admin", PasswordHash = Hash("admin123"), DisplayName = "系统管理员", Role = "Admin" },
                new User { Username = "operator", PasswordHash = Hash("operator123"), DisplayName = "操作员", Role = "Operator" }
            );
        }

        if (!await db.Lines.AnyAsync())
        {
            // 4 条产线（>3），每条 3 个工位。仅主数据，无业务数据。
            var defs = new[] { ("L1", "产线-A"), ("L2", "产线-B"), ("L3", "产线-C"), ("L4", "产线-D") };
            foreach (var (code, name) in defs)
            {
                var line = new ProductionLine { Code = code, Name = name };
                line.Stations.Add(new Station { Code = $"{code}-S1", Name = "装配工位", Type = StationType.Assembly, OrderNo = 1 });
                line.Stations.Add(new Station { Code = $"{code}-S2", Name = "设备参数采集", Type = StationType.DeviceParam, OrderNo = 2 });
                line.Stations.Add(new Station { Code = $"{code}-S3", Name = "终检工位", Type = StationType.Inspection, OrderNo = 3 });
                db.Lines.Add(line);
            }
        }

        await db.SaveChangesAsync();
    }
}