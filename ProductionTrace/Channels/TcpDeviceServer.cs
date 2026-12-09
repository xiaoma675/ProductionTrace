using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TraceSystem.Api.Services;

namespace TraceSystem.Api.Channels;

public class TcpDeviceServer : BackgroundService
{
    private readonly ChannelOptions _options;
    private readonly DeviceMessageBus _bus;
    private readonly ILogger<TcpDeviceServer> _logger;
    private TcpListener? _listener;

    public TcpDeviceServer(IOptions<ChannelOptions> options, DeviceMessageBus bus, ILogger<TcpDeviceServer> logger)
    {
        _options = options.Value;
        _bus = bus;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!_options.Tcp.Enabled) { _logger.LogInformation("TCP 通道未启用"); return; }

        var port = _options.Tcp.Port;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                _listener.Start();
                _logger.LogInformation("TCP 通道启动，监听端口 {Port}", port);
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "TCP 端口 {Port} 绑定失败，5 秒后重试", port);
                await Task.Delay(5000, ct);
            }
        }

        if (_listener is null) return;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
        }
        catch (OperationCanceledException) { }
        finally { _listener.Stop(); }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        var remote = client.Client.RemoteEndPoint?.ToString() ?? "unknown";
        _logger.LogInformation("TCP 设备接入：{Remote}", remote);
        client.NoDelay = true;

        try
        {
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream);
            while (!ct.IsCancellationRequested && client.Connected)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (string.IsNullOrWhiteSpace(line)) continue;

                try
                {
                    var msg = JsonSerializer.Deserialize<RawStationMessage>(line);
                    if (msg is null || string.IsNullOrWhiteSpace(msg.LineCode) || string.IsNullOrWhiteSpace(msg.StationCode))
                    {
                        _logger.LogWarning("TCP 报文缺 LineCode/StationCode，来自 {Remote}：{Raw}", remote, line);
                        continue;
                    }
                    if (!_bus.TryPublish(msg))
                        _logger.LogWarning("TCP 队列已满，丢弃来自 {Remote} 的报文", remote);
                }
                catch (JsonException ex)
                {
                    _logger.LogWarning(ex, "TCP 报文解析失败，来自 {Remote}：{Raw}", remote, line);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "TCP 连接异常断开：{Remote}", remote);
        }
        finally
        {
            client.Dispose();
            _logger.LogInformation("TCP 设备断开：{Remote}", remote);
        }
    }
}