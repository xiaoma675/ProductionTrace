namespace TraceSystem.Api.Services;

public record RawStationMessage(
    string LineCode,
    string StationCode,
    string BatchNo,
    string SerialNo,
    string RecordType,       // Assembly / DeviceParam / Inspection
    string PayloadJson,
    string Result,           // Pass / Fail / NA
    bool IsError,
    string? ErrorMessage,
    DateTime ReportedAt);