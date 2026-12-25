namespace PcMonitor.Core;

public enum ComponentKind { Cpu, Gpu, Memory, Disk, Motherboard }

/// <summary>Readings of one component at one moment. A null value means the sensor is unavailable.</summary>
public sealed record ComponentStatus
{
    public required string Id { get; init; }
    public required ComponentKind Kind { get; init; }
    public required string Name { get; init; }

    public double? Load { get; init; }          // %
    public double? Temperature { get; init; }   // °C
    public double? HotSpot { get; init; }       // °C
    public double? MemoryTemp { get; init; }    // °C
    public double? Clock { get; init; }         // MHz
    public double? MemoryClock { get; init; }   // MHz
    public double? Power { get; init; }         // W
    public double? FanRpm { get; init; }
    public double? MemoryUsed { get; init; }    // GB
    public double? MemoryTotal { get; init; }   // GB
}

public sealed record Snapshot(DateTimeOffset Time, IReadOnlyList<ComponentStatus> Components);

public enum Severity { Info, Warning, Critical }

public enum EventType { Overheat, OverheatEnded, TemperatureSpike, Throttling, UnexpectedShutdown }

public sealed record HistoryPoint(DateTimeOffset Time, double? Load, double? Temperature, double? Clock, double? Power);

public sealed record DiagnosticEvent
{
    public required DateTimeOffset Time { get; init; }
    public required EventType Type { get; init; }
    public required Severity Severity { get; init; }
    public required string Component { get; init; }
    public required string Message { get; init; }
    /// <summary>Component readings leading up to the event.</summary>
    public IReadOnlyList<HistoryPoint> History { get; init; } = [];
}
