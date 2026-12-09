using System.Threading.Channels;

namespace TraceSystem.Api.Services;

/// <summary>统一队列发布入口，所有采集通道都通过它写入。</summary>
public class DeviceMessageBus
{
    private readonly Channel<RawStationMessage> _channel;
    public DeviceMessageBus(Channel<RawStationMessage> channel) => _channel = channel;

    public ValueTask PublishAsync(RawStationMessage msg, CancellationToken ct = default)
        => _channel.Writer.WriteAsync(Normalize(msg), ct);

    public bool TryPublish(RawStationMessage msg) => _channel.Writer.TryWrite(Normalize(msg));

    private static RawStationMessage Normalize(RawStationMessage msg)
    {
        // 时间戳兜底
        if (msg.ReportedAt == default || msg.ReportedAt.Year < 2000)
            return msg with { ReportedAt = DateTime.UtcNow };
        return msg;
    }
}