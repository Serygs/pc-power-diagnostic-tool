using System.Text.Json;

namespace PcMonitor.Core;

public sealed record TempLimit(double Warning, double Critical);

public sealed class Settings
{
    public double IntervalSeconds { get; set; } = 1;

    public TempLimit Cpu { get; set; } = new(85, 92);
    public TempLimit Gpu { get; set; } = new(85, 95);
    public TempLimit GpuHotSpot { get; set; } = new(95, 105);
    public TempLimit GpuMemory { get; set; } = new(95, 102);
    public TempLimit NvmeDisk { get; set; } = new(70, 80);
    public TempLimit HddDisk { get; set; } = new(50, 58);
    public TempLimit Motherboard { get; set; } = new(80, 95);

    /// <summary>How far below the warning limit a component must cool for an overheat to end.</summary>
    public double Hysteresis { get; set; } = 5;

    /// <summary>Spike: a rise of SpikeDelta °C within SpikeWindowSeconds to at least SpikeFloor.</summary>
    public double SpikeDelta { get; set; } = 20;
    public double SpikeWindowSeconds { get; set; } = 10;
    public double SpikeFloor { get; set; } = 75;

    /// <summary>Throttling: hot and loaded, with the clock below this share of its recent peak.</summary>
    public double ThrottleClockRatio { get; set; } = 0.85;
    public double ThrottleMinLoad { get; set; } = 80;

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    /// <summary>Right edge: near the right side of the screen the window grows leftwards.</summary>
    public double? WindowRight { get; set; }
    /// <summary>All metrics in one line instead of blocks.</summary>
    public bool Inline { get; set; }
    public double Opacity { get; set; } = 0.9;
    public bool ClickThrough { get; set; }

    public DisplayMode Mode { get; set; } = DisplayMode.Full;
    /// <summary>Mode the expand button returns to from compact mode.</summary>
    public DisplayMode ExpandedMode { get; set; } = DisplayMode.Full;
    public HashSet<string> HiddenItems { get; set; } = [];

    public void SetMode(DisplayMode mode)
    {
        Mode = mode;
        if (mode != DisplayMode.Compact) ExpandedMode = mode;
    }

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static Settings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Do not silently overwrite a broken file: keep a copy so manual edits survive.
            try { File.Copy(path, path + ".bad", overwrite: true); } catch (IOException) { }
        }
        return new Settings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    }
}
