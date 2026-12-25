namespace PcMonitor.Core;

public enum Level { Normal, Dim, Warning, Critical }

public sealed record ViewValue(string Text, Level Level = Level.Normal);

/// <summary>One overlay block: title, values and load bar.</summary>
public sealed record ViewRow(string Title, string Name, IReadOnlyList<ViewValue> Values, double? Load);

/// <summary>Display-ready rows for the current mode, shared by the overlay and the Game Bar widget.</summary>
public static class OverlayView
{
    public static IReadOnlyList<ViewRow> Build(Snapshot snapshot, Settings settings, Func<ComponentStatus, TempLimit> limitFor) =>
        settings.Mode == DisplayMode.Compact
            ? Summary(snapshot, limitFor)
            : snapshot.Components.Select(c => Row(c, settings, limitFor)).OfType<ViewRow>().ToList();

    private static List<ViewRow> Summary(Snapshot snapshot, Func<ComponentStatus, TempLimit> limitFor)
    {
        var values = new List<ViewValue>();
        foreach (var c in snapshot.Components)
        {
            if (c.Kind is not (ComponentKind.Cpu or ComponentKind.Gpu or ComponentKind.Memory)) continue;
            values.Add(new(Title(c.Kind), Level.Dim));
            if (c.Load is { } load) values.Add(new($"{load:0}%"));
            if (c.Temperature is { } t) values.Add(new($"{t:0}°C", Heat(t, limitFor(c))));
        }
        return values.Count > 0 ? [new ViewRow("", "", values, null)] : [];
    }

    private static ViewRow? Row(ComponentStatus c, Settings settings, Func<ComponentStatus, TempLimit> limitFor)
    {
        bool Shown(Metric metric) => Display.IsVisible(settings, c, metric);
        if (!Display.Available(c).Any(Shown)) return null;

        var values = new List<ViewValue>();
        void Add(string text, Level level = Level.Normal) => values.Add(new(text, level));

        if (Shown(Metric.Load) && c.Load is { } load) Add($"{load:0}%");
        if (Shown(Metric.Temperature))
        {
            if (c.Temperature is { } t) Add($"{t:0}°C", Heat(t, limitFor(c)));
            else if (c.Kind == ComponentKind.Disk) Add("темп. недоступна", Level.Dim);
        }
        if (Shown(Metric.HotSpot) && c.HotSpot is { } h) Add($"hot {h:0}°C", Heat(h, settings.GpuHotSpot));
        if (Shown(Metric.MemoryTemp) && c.MemoryTemp is { } m) Add($"mem {m:0}°C", Heat(m, settings.GpuMemory));
        if (Shown(Metric.Clock) && c.Clock is { } clock) Add($"{clock:0} МГц");
        if (Shown(Metric.MemoryClock) && c.MemoryClock is { } memClock) Add($"mem {memClock:0} МГц");
        if (Shown(Metric.Power) && c.Power is { } power) Add($"{power:0} Вт");
        if (Shown(Metric.Memory) && c.MemoryUsed is { } used && c.MemoryTotal is { } total) Add($"{used:0.0}/{total:0.0} ГБ");
        if (Shown(Metric.Fan) && c.FanRpm is { } fan) Add($"{fan:0} об/хв");

        return new ViewRow(Title(c.Kind), c.Name, values, Shown(Metric.Load) ? c.Load : null);
    }

    private static string Title(ComponentKind kind) => kind switch
    {
        ComponentKind.Cpu => "CPU",
        ComponentKind.Gpu => "GPU",
        ComponentKind.Memory => "RAM",
        ComponentKind.Disk => "SSD/HDD",
        _ => "Плата",
    };

    private static Level Heat(double value, TempLimit limit) =>
        value >= limit.Critical ? Level.Critical : value >= limit.Warning ? Level.Warning : Level.Normal;
}
