using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using TraceSystem.Api.Data;
using TraceSystem.Api.Domain;

namespace TraceSystem.Api.Services;

public class StationIngestService : BackgroundService
{
    private readonly ChannelReader<RawStationMessage> _reader;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<StationIngestService> _logger;

    public StationIngestService(Channel<RawStationMessage> channel, IServiceScopeFactory scopeFactory, ILogger<StationIngestService> logger)
    {
        _reader = channel.Reader;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        _logger.LogInformation("工位数据消费服务已启动");
        await foreach (var msg in _reader.ReadAllAsync(ct))
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await ProcessAsync(db, msg, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "[入库失败] 产线={Line} 工位={Station} 序列号={SerialNo} 上报时间={Time}",
                    msg.LineCode, msg.StationCode, msg.SerialNo, msg.ReportedAt);
            }
        }
    }

    private async Task ProcessAsync(AppDbContext db, RawStationMessage msg, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(msg.SerialNo) || string.IsNullOrWhiteSpace(msg.LineCode) || string.IsNullOrWhiteSpace(msg.StationCode))
        {
            _logger.LogWarning("[报文不完整] 产线={Line} 工位={Station} 序列号={SerialNo}", msg.LineCode, msg.StationCode, msg.SerialNo);
            return;
        }

        // 1. 产线校验
        var line = await db.Lines.FirstOrDefaultAsync(x => x.Code == msg.LineCode, ct);
        if (line is null)
        {
            _logger.LogError("[未知产线] 产线={Line} 工位={Station} 序列号={SerialNo} 上报时间={Time}",
                msg.LineCode, msg.StationCode, msg.SerialNo, msg.ReportedAt);
            return;
        }

        // 2. 工位校验（必须同时匹配产线，防串线）
        var station = await db.Stations.FirstOrDefaultAsync(x => x.LineId == line.Id && x.Code == msg.StationCode, ct);
        if (station is null)
        {
            _logger.LogError("[工位不存在] 产线={Line} 工位={Station} 序列号={SerialNo} 上报时间={Time}",
                msg.LineCode, msg.StationCode, msg.SerialNo, msg.ReportedAt);
            db.Alarms.Add(new AlarmRecord
            {
                LineCode = msg.LineCode,
                StationCode = msg.StationCode,
                SerialNo = msg.SerialNo,
                AlarmCode = "UNKNOWN_STATION",
                Message = $"工位 {msg.StationCode} 不属于产线 {msg.LineCode}",
                Level = "Error",
                CreatedAt = msg.ReportedAt
            });
            await db.SaveChangesAsync(ct);
            return;
        }

        // 3. 产品建档 / 防串线
        var product = await db.Products.FirstOrDefaultAsync(x => x.SerialNo == msg.SerialNo, ct);
        if (product is null)
        {
            var batch = await GetOrCreateBatchAsync(db, msg, line, ct);
            product = new Product
            {
                SerialNo = msg.SerialNo,
                BatchId = batch.Id,
                BatchNo = batch.BatchNo,
                LineId = line.Id,
                LineCode = line.Code,
                Status = ProductStatus.InProgress,
                CreatedAt = msg.ReportedAt,
                LastUpdatedAt = msg.ReportedAt
            };
            db.Products.Add(product);
            await db.SaveChangesAsync(ct);
        }
        else if (product.LineId != line.Id)
        {
            _logger.LogError("[串线拦截] 序列号={SerialNo} 已属产线 {Owner}，却收到 {Line}/{Station} 上报，时间={Time}",
                msg.SerialNo, product.LineCode, msg.LineCode, msg.StationCode, msg.ReportedAt);
            db.Alarms.Add(new AlarmRecord
            {
                LineCode = msg.LineCode,
                StationCode = msg.StationCode,
                SerialNo = msg.SerialNo,
                AlarmCode = "CROSS_LINE",
                Message = $"序列号已属产线 {product.LineCode}，收到 {msg.LineCode} 上报",
                Level = "Error",
                CreatedAt = msg.ReportedAt
            });
            await db.SaveChangesAsync(ct);
            return;
        }

        // 4. 记录工位数据
        var recordType = Enum.TryParse<StationType>(msg.RecordType, true, out var rt) ? rt : StationType.Assembly;
        db.StationRecords.Add(new StationRecord
        {
            SerialNo = msg.SerialNo,
            ProductId = product.Id,
            LineId = line.Id,
            LineCode = line.Code,
            StationId = station.Id,
            StationCode = station.Code,
            RecordType = recordType,
            PayloadJson = msg.PayloadJson ?? "{}",
            Result = string.IsNullOrEmpty(msg.Result) ? "NA" : msg.Result,
            IsError = msg.IsError,
            ErrorMessage = msg.ErrorMessage,
            ReportedAt = msg.ReportedAt
        });

        // 5. 更新产品状态
        if (recordType == StationType.Inspection)
            product.Status = string.Equals(msg.Result, "Fail", StringComparison.OrdinalIgnoreCase)
                ? ProductStatus.Fail : ProductStatus.Pass;
        product.LastUpdatedAt = msg.ReportedAt;

        // 6. 异常 → 报警 + 可定位日志
        if (msg.IsError)
        {
            db.Alarms.Add(new AlarmRecord
            {
                LineCode = msg.LineCode,
                StationCode = msg.StationCode,
                SerialNo = msg.SerialNo,
                AlarmCode = "DATA_ABNORMAL",
                Message = msg.ErrorMessage ?? "工位数据异常",
                Level = "Error",
                CreatedAt = msg.ReportedAt
            });
            _logger.LogWarning("[数据异常] 产线={Line} 工位={Station} 序列号={SerialNo} 上报时间={Time} 原因={Reason}",
                msg.LineCode, msg.StationCode, msg.SerialNo, msg.ReportedAt, msg.ErrorMessage);
        }

        await db.SaveChangesAsync(ct);
    }

    private static async Task<Batch> GetOrCreateBatchAsync(AppDbContext db, RawStationMessage msg, ProductionLine line, CancellationToken ct)
    {
        var batchNo = string.IsNullOrWhiteSpace(msg.BatchNo)
            ? $"AUTO-{msg.LineCode}-{msg.ReportedAt:yyyyMMdd}"
            : msg.BatchNo;

        var batch = await db.Batches.FirstOrDefaultAsync(x => x.BatchNo == batchNo, ct);
        if (batch is not null) return batch;

        batch = new Batch
        {
            BatchNo = batchNo,
            ProductModel = "UNSPECIFIED",
            LineId = line.Id,
            LineCode = line.Code,
            PlannedQty = 0,
            CreatedAt = msg.ReportedAt,
            CreatedBy = "device-ingest"
        };
        db.Batches.Add(batch);
        await db.SaveChangesAsync(ct);
        return batch;
    }
}