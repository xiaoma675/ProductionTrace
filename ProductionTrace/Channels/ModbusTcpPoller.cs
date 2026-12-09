using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TraceSystem.Api.Services;

namespace TraceSystem.Api.Channels;

public class ModbusTcpPoller : BackgroundService
{
    private readonly ChannelOptions _options;
    private readonly DeviceMessageBus _bus;
    private readonly ILogger<ModbusTcpPoller> _logger;
    private ushort _transactionId;
    private DateTime _lastErrorLog = DateTime.MinValue;

    public ModbusTcpPoller(IOptions<ChannelOptions> options, DeviceMessageBus bus, ILogger<ModbusTcpPoller> logger)
    {
        _options = options.Value;
        _bus = bus;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var opt = _options.Modbus;
        if (!opt.Enabled) { _logger.LogInformation("Modbus 通道未启用"); return; }
        if (string.IsNullOrWhiteSpace(opt.Host) || opt.Points.Count == 0)
        {
            _logger.LogWarning("Modbus 已启用但 Host/Points 未配置，跳过");
            return;
        }

        _logger.LogInformation("Modbus 轮询启动：{Host}:{Port} Unit={Unit} 点位 {Count} 个",
            opt.Host, opt.Port, opt.UnitId, opt.Points.Count);

        while (!ct.IsCancellationRequested)
        {
            using var client = new TcpClient();
            try
            {
                var connectTask = client.ConnectAsync(opt.Host, opt.Port, ct).AsTask();
                var timeout = Task.Delay(opt.ConnectTimeoutMs, ct);
                if (await Task.WhenAny(connectTask, timeout) != connectTask)
                    throw new TimeoutException("Modbus 连接超时");
                await connectTask;

                _logger.LogInformation("Modbus 已连接 {Host}:{Port}", opt.Host, opt.Port);
                await using var stream = client.GetStream();

                while (!ct.IsCancellationRequested && client.Connected)
                {
                    foreach (var p in opt.Points)
                    {
                        if (ct.IsCancellationRequested) break;
                        await PollPointAsync(stream, p, ct);
                    }
                    await Task.Delay(opt.PollIntervalMs, ct);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                if ((DateTime.UtcNow - _lastErrorLog).TotalSeconds > 30)
                {
                    _logger.LogError(ex, "Modbus 连接/轮询失败 {Host}:{Port}", opt.Host, opt.Port);
                    _lastErrorLog = DateTime.UtcNow;
                }
                await Task.Delay(5000, ct);
            }
        }
    }

    private async Task PollPointAsync(NetworkStream stream, ModbusPoint point, CancellationToken ct)
    {
        try
        {
            string serialNo = point.FixedSerialNo;
            if (point.SerialNoRegister >= 0)
            {
                var s = await ReadRegistersAsync(stream, point.FunctionCode, (ushort)point.SerialNoRegister, 1, ct);
                serialNo = $"{point.LineCode}-{point.StationCode}-{s[0]:D8}";
            }
            if (string.IsNullOrWhiteSpace(serialNo))
            {
                _logger.LogWarning("Modbus 点位缺序列号：{Line}/{Station}", point.LineCode, point.StationCode);
                return;
            }

            var values = await ReadRegistersAsync(stream, point.FunctionCode, point.StartAddress, point.Quantity, ct);
            var dict = new Dictionary<string, object>();
            for (int i = 0; i < values.Length && i < point.RegisterNames.Count; i++)
                dict[point.RegisterNames[i]] = values[i];

            string result = point.ResultMode?.ToUpperInvariant() ?? "NA";
            if (point.ResultRegister >= 0)
            {
                var r = await ReadRegistersAsync(stream, point.FunctionCode, (ushort)point.ResultRegister, 1, ct);
                result = r[0] == 0 ? "Pass" : "Fail";
            }

            var msg = new RawStationMessage(
                point.LineCode, point.StationCode, point.BatchNo, serialNo,
                "DeviceParam", JsonSerializer.Serialize(dict), result, false, null, DateTime.UtcNow);

            _bus.TryPublish(msg);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Modbus 读点位失败 {Line}/{Station} 起始寄存器={Addr}",
                point.LineCode, point.StationCode, point.StartAddress);
        }
    }

    private async Task<ushort[]> ReadRegistersAsync(NetworkStream stream, byte functionCode, ushort startAddress, ushort quantity, CancellationToken ct)
    {
        var tid = unchecked(++_transactionId);
        var frame = new byte[12];
        frame[0] = (byte)(tid >> 8); frame[1] = (byte)(tid & 0xFF);
        frame[2] = 0; frame[3] = 0;
        frame[4] = 0; frame[5] = 6;
        frame[6] = _options.Modbus.UnitId;
        frame[7] = functionCode;
        frame[8] = (byte)(startAddress >> 8); frame[9] = (byte)(startAddress & 0xFF);
        frame[10] = (byte)(quantity >> 8); frame[11] = (byte)(quantity & 0xFF);

        await stream.WriteAsync(frame, ct);

        var header = new byte[9];
        await ReadExactAsync(stream, header, ct);

        var respTid = (ushort)((header[0] << 8) | header[1]);
        if (respTid != tid) throw new InvalidOperationException("Modbus 事务号不匹配");
        if ((header[7] & 0x80) != 0) throw new InvalidOperationException($"Modbus 异常响应：0x{header[8]:X2}");

        int byteCount = header[8];
        var data = new byte[byteCount];
        await ReadExactAsync(stream, data, ct);

        var regs = new ushort[byteCount / 2];
        for (int i = 0; i < regs.Length; i++) regs[i] = (ushort)((data[i * 2] << 8) | data[i * 2 + 1]);
        return regs;
    }

    private static async Task ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
    {
        int off = 0;
        while (off < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(off), ct);
            if (n == 0) throw new EndOfStreamException("Modbus 连接被关闭");
            off += n;
        }
    }
}