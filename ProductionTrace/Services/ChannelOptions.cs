namespace TraceSystem.Api.Services;

public class ChannelOptions
{
    public TcpChannelOptions Tcp { get; set; } = new();
    public SerialChannelOptions Serial { get; set; } = new();
    public ModbusChannelOptions Modbus { get; set; } = new();
    public HttpIngestOptions Http { get; set; } = new();
}

public class TcpChannelOptions
{
    public bool Enabled { get; set; } = true;
    public int Port { get; set; } = 9001;
}

public class SerialChannelOptions
{
    public bool Enabled { get; set; } = false;
    public string PortName { get; set; } = "COM3";
    public int BaudRate { get; set; } = 9600;
    public int DataBits { get; set; } = 8;
    public string Parity { get; set; } = "None";
    public string StopBits { get; set; } = "One";
}

public class ModbusChannelOptions
{
    public bool Enabled { get; set; } = false;
    public string Host { get; set; } = "";
    public int Port { get; set; } = 502;
    public byte UnitId { get; set; } = 1;
    public int PollIntervalMs { get; set; } = 1000;
    public int ConnectTimeoutMs { get; set; } = 2000;
    public List<ModbusPoint> Points { get; set; } = new();
}

public class ModbusPoint
{
    public string LineCode { get; set; } = "";
    public string StationCode { get; set; } = "";
    public string BatchNo { get; set; } = "";
    public byte FunctionCode { get; set; } = 3;
    public ushort StartAddress { get; set; }
    public ushort Quantity { get; set; } = 1;
    public List<string> RegisterNames { get; set; } = new();
    public short SerialNoRegister { get; set; } = -1;
    public string FixedSerialNo { get; set; } = "";
    public short ResultRegister { get; set; } = -1;
    public string ResultMode { get; set; } = "NA";
}

public class HttpIngestOptions
{
    public string ApiKey { get; set; } = "changeme";
}