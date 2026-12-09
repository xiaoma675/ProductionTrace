namespace TraceSystem.Api.Domain;

public enum StationType { Assembly = 1, DeviceParam = 2, Inspection = 3 }
public enum ProductStatus { InProgress = 0, Pass = 1, Fail = 2 }

public class ProductionLine
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsEnabled { get; set; } = true;
    public List<Station> Stations { get; set; } = new();
}

public class Station
{
    public int Id { get; set; }
    public int LineId { get; set; }
    public ProductionLine? Line { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public StationType Type { get; set; }
    public int OrderNo { get; set; }
}

public class Batch
{
    public int Id { get; set; }
    public string BatchNo { get; set; } = "";
    public string ProductModel { get; set; } = "";
    public int LineId { get; set; }
    public string LineCode { get; set; } = "";
    public int PlannedQty { get; set; }
    public DateTime CreatedAt { get; set; }
    public string CreatedBy { get; set; } = "";
}

public class Product
{
    public int Id { get; set; }
    public string SerialNo { get; set; } = "";
    public int BatchId { get; set; }
    public string BatchNo { get; set; } = "";
    public int LineId { get; set; }
    public string LineCode { get; set; } = "";
    public ProductStatus Status { get; set; } = ProductStatus.InProgress;
    public DateTime CreatedAt { get; set; }
    public DateTime LastUpdatedAt { get; set; }
}

public class StationRecord
{
    public long Id { get; set; }
    public string SerialNo { get; set; } = "";
    public int ProductId { get; set; }
    public int LineId { get; set; }
    public string LineCode { get; set; } = "";
    public int StationId { get; set; }
    public string StationCode { get; set; } = "";
    public StationType RecordType { get; set; }
    public string PayloadJson { get; set; } = "";
    public string Result { get; set; } = "";
    public bool IsError { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime ReportedAt { get; set; }
}

public class AlarmRecord
{
    public long Id { get; set; }
    public string LineCode { get; set; } = "";
    public string StationCode { get; set; } = "";
    public string SerialNo { get; set; } = "";
    public string AlarmCode { get; set; } = "";
    public string Message { get; set; } = "";
    public string Level { get; set; } = "Warning";
    public DateTime CreatedAt { get; set; }
}

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Role { get; set; } = "Operator";
    public bool IsEnabled { get; set; } = true;
}

public class OperationLog
{
    public long Id { get; set; }
    public string Username { get; set; } = "";
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
    public string? Ip { get; set; }
    public DateTime CreatedAt { get; set; }
}