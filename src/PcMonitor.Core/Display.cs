namespace PcMonitor.Core;

public enum DisplayMode { Compact, Full, Custom }

public enum Metric { Load, Temperature, HotSpot, MemoryTemp, Clock, MemoryClock, Power, Memory, Fan }

/// <summary>Decides which metrics the overlay shows.</summary>
public static class Display
{
    /// <summary>Metrics the component actually reports.</summary>
    public static IEnumerable<Metric> Available(ComponentStatus c)
    {
        if (c.Load is not null) yield return Metric.Load;
        // Always offered for drives: "temperature unavailable" is shown instead of a value.
        if (c.Temperature is not null || c.Kind == ComponentKind.Disk) yield return Metric.Temperature;
        if (c.HotSpot is not null) yield return Metric.HotSpot;
        if (c.MemoryTemp is not null) yield return Metric.MemoryTemp;
        if (c.Clock is not null) yield return Metric.Clock;
        if (c.MemoryClock is not null) yield return Metric.MemoryClock;
        if (c.Power is not null) yield return Metric.Power;
        if (c.MemoryUsed is not null && c.MemoryTotal is not null) yield return Metric.Memory;
        if (c.FanRpm is not null) yield return Metric.Fan;
    }

    public static string Key(ComponentStatus c, Metric metric) => $"{c.Id}|{metric}";

    /// <summary>Hidden items apply in custom mode only. New sensors are visible by default.</summary>
    public static bool IsVisible(Settings settings, ComponentStatus c, Metric metric) =>
        settings.Mode != DisplayMode.Custom || !settings.HiddenItems.Contains(Key(c, metric));
}
