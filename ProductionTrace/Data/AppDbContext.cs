using Microsoft.EntityFrameworkCore;
using TraceSystem.Api.Domain;

namespace TraceSystem.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    public DbSet<ProductionLine> Lines => Set<ProductionLine>();
    public DbSet<Station> Stations => Set<Station>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StationRecord> StationRecords => Set<StationRecord>();
    public DbSet<AlarmRecord> Alarms => Set<AlarmRecord>();
    public DbSet<User> Users => Set<User>();
    public DbSet<OperationLog> OperationLogs => Set<OperationLog>();

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.Entity<ProductionLine>().HasIndex(x => x.Code).IsUnique();
        mb.Entity<Station>().HasIndex(x => new { x.LineId, x.Code }).IsUnique();
        mb.Entity<Batch>().HasIndex(x => x.BatchNo).IsUnique();
        mb.Entity<Product>().HasIndex(x => x.SerialNo).IsUnique();
        mb.Entity<StationRecord>().HasIndex(x => new { x.SerialNo, x.ReportedAt });
        // 支持按 "产线+工位+时间" 定位异常（验收关键）
        mb.Entity<StationRecord>().HasIndex(x => new { x.LineCode, x.StationCode, x.ReportedAt });
        mb.Entity<User>().HasIndex(x => x.Username).IsUnique();
    }
}