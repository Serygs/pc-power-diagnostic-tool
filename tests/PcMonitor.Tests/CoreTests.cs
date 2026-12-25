using PcMonitor.Core;

namespace PcMonitor.Tests;

public sealed class AnomalyDetectorTests
{
    private readonly AnomalyDetector _detector = new(new Settings());
    private DateTimeOffset _time = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private IReadOnlyList<DiagnosticEvent> Feed(double temp, double load = 50, double clock = 4600)
    {
        _time = _time.AddSeconds(1);
        var cpu = new ComponentStatus
        {
            Id = "cpu",
            Kind = ComponentKind.Cpu,
            Name = "CPU",
            Temperature = temp,
            Load = load,
            Clock = clock,
        };
        return _detector.Process(new Snapshot(_time, [cpu]));
    }

    private List<DiagnosticEvent> FeedMany(int count, double temp, double load = 50, double clock = 4600) =>
        Enumerable.Range(0, count).SelectMany(_ => Feed(temp, load, clock)).ToList();

    [Fact]
    public void Normal_temperature_produces_nothing() => Assert.Empty(FeedMany(30, 60));

    [Fact]
    public void Single_sensor_glitch_is_ignored()
    {
        FeedMany(5, 84);
        Assert.Empty(Feed(90));
        Assert.Empty(FeedMany(5, 84));
    }

    [Fact]
    public void Overheat_is_reported_once_then_escalates_then_ends()
    {
        var start = Assert.Single(FeedMany(20, 87));
        Assert.Equal((EventType.Overheat, Severity.Warning), (start.Type, start.Severity));
        Assert.NotEmpty(start.History);

        Assert.Equal(Severity.Critical, Assert.Single(FeedMany(5, 93)).Severity);

        Assert.Empty(FeedMany(5, 82)); // within hysteresis
        var end = Assert.Single(Feed(70));
        Assert.Equal(EventType.OverheatEnded, end.Type);
        Assert.Contains("93", end.Message);
    }

    [Fact]
    public void Sudden_rise_is_a_spike_with_cooldown()
    {
        FeedMany(5, 55);
        Assert.Equal(EventType.TemperatureSpike, Assert.Single(Feed(80)).Type);
        Assert.Empty(FeedMany(5, 80));
    }

    [Fact]
    public void Slow_rise_is_not_a_spike()
    {
        var events = Enumerable.Range(55, 29).SelectMany(t => FeedMany(2, t)).ToList();
        Assert.Empty(events);
    }

    [Fact]
    public void Clock_drop_when_hot_under_load_is_throttling()
    {
        FeedMany(10, 84, load: 100, clock: 4600);
        var events = FeedMany(10, 90, load: 100, clock: 3600);
        Assert.Single(events, e => e.Type == EventType.Throttling);
    }

    [Theory]
    [InlineData(60, 100)] // cold: not overheating
    [InlineData(90, 10)]  // clocks drop normally without load
    public void Clock_drop_otherwise_is_not_throttling(double temp, double load)
    {
        FeedMany(10, temp, load: 100, clock: 4600);
        Assert.DoesNotContain(FeedMany(10, temp, load, clock: 3000), e => e.Type == EventType.Throttling);
    }

    [Fact]
    public void Gap_after_sleep_resets_history()
    {
        FeedMany(5, 50);
        _time = _time.AddHours(1);
        Assert.DoesNotContain(Feed(80), e => e.Type == EventType.TemperatureSpike);
    }
}

public sealed class StorageTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("pcmon").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static DiagnosticEvent Event(string message) => new()
    {
        Time = DateTimeOffset.Now,
        Type = EventType.Overheat,
        Severity = Severity.Warning,
        Component = "CPU",
        Message = message,
    };

    [Fact]
    public void Events_round_trip_newest_first_and_survive_a_torn_line()
    {
        var store = new EventStore(_dir);
        store.Append(Event("a"));
        File.AppendAllText(Path.Combine(_dir, "events.jsonl"), "{\"Time\":"); // power lost mid-write
        store.Append(Event("b"));

        Assert.Equal(["b", "a"], store.ReadRecent().Select(e => e.Message));
    }

    [Fact]
    public void Log_rotates_and_keeps_previous_file()
    {
        var store = new EventStore(_dir, maxBytes: 10);
        store.Append(Event("a"));
        store.Append(Event("b"));

        Assert.True(File.Exists(Path.Combine(_dir, "events.old.jsonl")));
        Assert.Equal(2, store.ReadRecent().Count);
    }

    [Fact]
    public void Leftover_session_file_means_unexpected_shutdown()
    {
        var guard = new SessionGuard(Path.Combine(_dir, "session.json"));
        Assert.Null(guard.CheckPrevious(DateTimeOffset.Now));

        var cpu = new ComponentStatus { Id = "cpu", Kind = ComponentKind.Cpu, Name = "Ryzen", Temperature = 91 };
        guard.Beat(new Snapshot(DateTimeOffset.Now, [cpu]));
        var crash = guard.CheckPrevious(DateTimeOffset.Now);

        Assert.Equal(EventType.UnexpectedShutdown, crash!.Type);
        Assert.Contains("91", crash.Message);
        Assert.Null(guard.CheckPrevious(DateTimeOffset.Now));
    }
}

public sealed class DisplayTests
{
    private static readonly ComponentStatus Cpu = new()
    {
        Id = "cpu",
        Kind = ComponentKind.Cpu,
        Name = "CPU",
        Load = 10,
        Clock = 4200,
    };

    [Fact]
    public void Only_reported_metrics_are_offered() =>
        Assert.Equal([Metric.Load, Metric.Clock], Display.Available(Cpu));

    [Fact]
    public void Hidden_items_apply_only_in_custom_mode()
    {
        var settings = new Settings();
        settings.HiddenItems.Add(Display.Key(Cpu, Metric.Clock));
        Assert.True(Display.IsVisible(settings, Cpu, Metric.Clock));

        settings.SetMode(DisplayMode.Custom);
        Assert.False(Display.IsVisible(settings, Cpu, Metric.Clock));
        Assert.True(Display.IsVisible(settings, Cpu, Metric.Load));
    }

    [Fact]
    public void Expanding_returns_to_the_mode_used_before_compact()
    {
        var settings = new Settings();
        settings.SetMode(DisplayMode.Custom);
        settings.SetMode(DisplayMode.Compact);
        Assert.Equal(DisplayMode.Custom, settings.ExpandedMode);
    }

    [Fact]
    public void Display_choice_survives_save_and_load()
    {
        var path = Path.Combine(Directory.CreateTempSubdirectory("pcmon").FullName, "settings.json");
        var settings = new Settings();
        settings.SetMode(DisplayMode.Custom);
        settings.HiddenItems.Add("cpu|Clock");
        settings.Save(path);

        var loaded = Settings.Load(path);
        Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);

        Assert.Equal(DisplayMode.Custom, loaded.Mode);
        Assert.Contains("cpu|Clock", loaded.HiddenItems);
    }
}

public sealed class OverlayViewTests
{
    private static readonly Snapshot Snapshot = new(DateTimeOffset.Now,
    [
        new ComponentStatus { Id = "cpu", Kind = ComponentKind.Cpu, Name = "Ryzen", Load = 10, Temperature = 93 },
        new ComponentStatus { Id = "d", Kind = ComponentKind.Disk, Name = "NVMe", Load = 1 },
    ]);

    private static IReadOnlyList<ViewRow> Build(Settings settings) =>
        OverlayView.Build(Snapshot, settings, new AnomalyDetector(settings).LimitFor);

    [Fact]
    public void Full_mode_colors_heat_and_marks_missing_disk_temperature()
    {
        var rows = Build(new Settings());

        Assert.Equal(Level.Critical, rows[0].Values[1].Level);
        Assert.Contains(rows[1].Values, v => v.Text == "темп. недоступна");
    }

    [Fact]
    public void Compact_mode_is_a_single_row_without_disks()
    {
        var settings = new Settings();
        settings.SetMode(DisplayMode.Compact);

        var row = Assert.Single(Build(settings));
        Assert.Equal(["CPU", "10%", "93°C"], row.Values.Select(v => v.Text));
    }

    [Fact]
    public void Component_with_everything_hidden_disappears()
    {
        var settings = new Settings();
        settings.SetMode(DisplayMode.Custom);
        settings.HiddenItems.UnionWith(["d|Load", "d|Temperature"]);

        Assert.Equal("CPU", Assert.Single(Build(settings)).Title);
    }
}
