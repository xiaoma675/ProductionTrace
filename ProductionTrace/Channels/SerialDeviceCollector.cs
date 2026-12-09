using System.IO.Ports;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TraceSystem.Api.Services;

namespace TraceSystem.Api.Channels;

public class SerialDeviceCollector : BackgroundService
{
    private readonly ChannelOptions _options;
    private readonly DeviceMessageBus _bus;
    private readonly ILogger<SerialDeviceCollector> _logger;

    public SerialDeviceCollector(IOptions<ChannelOptions> options, DeviceMessageBus bus, ILogger<SerialDeviceCollector> logger)
    {
        _options = options.Value;
        _bus = bus;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var opt = _options.Serial;
        if (!opt.Enabled) { _logger.LogInformation("串口通道未启用"); return; }

        while (!ct.IsCancellationRequested)
        {
            if (!SerialPort.GetPortNames().Contains(opt.PortName, StringComparer.OrdinalIgnoreCase))
            {
                _logger.LogWarning("串口 {Port} 不存在，5 秒后重试（可用：{Ports}）",
                    opt.PortName, string.Join(",", SerialPort.GetPortNames()));
                await Task.Delay(5000, ct);
                continue;
            }

            SerialPort? port = null;
            try
            {
                port = new SerialPort(opt.PortName, opt.BaudRate, ParseParity(opt.Parity), opt.DataBits, ParseStopBits(opt.StopBits))
                {
                    ReadTimeout = 1000,
                    NewLine = "\n"
                };
                port.Open();
                _logger.LogInformation("串口 {Port} 已打开", opt.PortName);

                while (!ct.IsCancellationRequested)
                {
                    string line;
                    try { line = port.ReadLine().Trim(); }
                    catch (TimeoutException) { continue; }
                    if (string.IsNullOrWhiteSpace(line)) continue;

                    try
                    {
                        var msg = JsonSerializer.Deserialize<RawStationMessage>(line);
                        if (msg is not null) _bus.TryPublish(msg);
                    }
                    catch (JsonException ex)
                    {
                        _logger.LogWarning(ex, "串口报文解析失败：{Raw}", line);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "串口 {Port} 读取异常，5 秒后重试", opt.PortName);
                await Task.Delay(5000, ct);
            }
            finally { port?.Dispose(); }
        }
    }

    private static Parity ParseParity(string s) => s.ToLower() switch
    {
        "odd" => Parity.Odd,
        "even" => Parity.Even,
        "mark" => Parity.Mark,
        "space" => Parity.Space,
        _ => Parity.None
    };
    private static StopBits ParseStopBits(string s) => s.ToLower() switch
    {
        "two" => StopBits.Two,
        "onepointfive" => StopBits.OnePointFive,
        _ => StopBits.One
    };
}