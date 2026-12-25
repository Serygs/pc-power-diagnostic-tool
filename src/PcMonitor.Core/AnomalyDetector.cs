namespace PcMonitor.Core;

/// <summary>Consumes snapshots in order and returns new events. Not thread-safe.</summary>
public sealed class AnomalyDetector(Settings settings)
{
    private const int ConfirmSamples = 3;                 // single sensor glitches are ignored
    private static readonly TimeSpan HistoryLength = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan BaselineLength = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(15); // sleep / hibernation

    private sealed class Episode
    {
        public int Hot;
        public bool Active;
        public Severity Severity;
        public DateTimeOffset Start;
        public double Peak;
    }

    private sealed class State
    {
        public readonly List<HistoryPoint> History = [];
        public readonly Queue<(DateTimeOffset Time, double Clock)> Baseline = new();
        public readonly Dictionary<string, Episode> Episodes = [];
        public readonly Dictionary<string, List<(DateTimeOffset Time, double Value)>> Temps = [];
        public readonly Dictionary<string, DateTimeOffset> LastSpike = [];
        public DateTimeOffset LastSeen;
        public DateTimeOffset LastThrottle = DateTimeOffset.MinValue;
        public int Throttled;
    }

    private readonly Dictionary<string, State> _states = [];

    public IReadOnlyList<DiagnosticEvent> Process(Snapshot snapshot)
    {
        var events = new List<DiagnosticEvent>();
        foreach (var component in snapshot.Components)
        {
            if (!_states.TryGetValue(component.Id, out var state) || snapshot.Time - state.LastSeen > MaxGap)
                _states[component.Id] = state = new State();
            state.LastSeen = snapshot.Time;

            state.History.Add(new HistoryPoint(snapshot.Time, component.Load, component.Temperature, component.Clock, component.Power));
            state.History.RemoveAll(p => snapshot.Time - p.Time > HistoryLength);

            foreach (var (sensor, value, limit) in Temperatures(component))
            {
                CheckOverheat(snapshot.Time, component, state, sensor, value, limit, events);
                // Drives and boards heat slowly, so a jump there is sensor noise.
                if (component.Kind is ComponentKind.Cpu or ComponentKind.Gpu)
                    CheckSpike(snapshot.Time, component, state, sensor, value, events);
            }

            if (component.Kind is ComponentKind.Cpu or ComponentKind.Gpu)
                CheckThrottling(snapshot.Time, component, state, events);
        }
        return events;
    }

    public TempLimit LimitFor(ComponentStatus c) => c.Kind switch
    {
        ComponentKind.Cpu => settings.Cpu,
        ComponentKind.Gpu => settings.Gpu,
        ComponentKind.Disk => c.Name.Contains("NVMe", StringComparison.OrdinalIgnoreCase) || c.Id.Contains("nvme", StringComparison.OrdinalIgnoreCase)
            ? settings.NvmeDisk : settings.HddDisk,
        _ => settings.Motherboard,
    };

    private IEnumerable<(string Sensor, double Value, TempLimit Limit)> Temperatures(ComponentStatus c)
    {
        if (c.Temperature is { } t) yield return ("температура", t, LimitFor(c));
        if (c.HotSpot is { } h) yield return ("hot spot", h, settings.GpuHotSpot);
        if (c.MemoryTemp is { } m) yield return ("пам'ять", m, settings.GpuMemory);
    }

    private void CheckOverheat(DateTimeOffset now, ComponentStatus c, State state, string sensor, double value,
        TempLimit limit, List<DiagnosticEvent> events)
    {
        if (!state.Episodes.TryGetValue(sensor, out var episode))
            state.Episodes[sensor] = episode = new Episode();

        if (!episode.Active)
        {
            episode.Hot = value >= limit.Warning ? episode.Hot + 1 : 0;
            if (episode.Hot < ConfirmSamples) return;

            episode.Active = true;
            episode.Start = now;
            episode.Peak = value;
            episode.Severity = value >= limit.Critical ? Severity.Critical : Severity.Warning;
            events.Add(Create(now, EventType.Overheat, episode.Severity, c, state,
                $"Перегрів ({sensor}): {value:0} °C, поріг {limit.Warning:0} °C"));
            return;
        }

        episode.Peak = Math.Max(episode.Peak, value);
        if (value >= limit.Critical && episode.Severity != Severity.Critical)
        {
            episode.Severity = Severity.Critical;
            events.Add(Create(now, EventType.Overheat, Severity.Critical, c, state,
                $"Критична температура ({sensor}): {value:0} °C"));
        }
        else if (value < limit.Warning - settings.Hysteresis)
        {
            episode.Active = false;
            episode.Hot = 0;
            events.Add(Create(now, EventType.OverheatEnded, Severity.Info, c, state,
                $"Перегрів ({sensor}) минув: тривав {(now - episode.Start).TotalSeconds:0} с, пік {episode.Peak:0} °C"));
        }
    }

    private void CheckSpike(DateTimeOffset now, ComponentStatus c, State state, string sensor, double value,
        List<DiagnosticEvent> events)
    {
        if (!state.Temps.TryGetValue(sensor, out var temps))
            state.Temps[sensor] = temps = [];
        temps.Add((now, value));
        temps.RemoveAll(p => (now - p.Time).TotalSeconds > settings.SpikeWindowSeconds);

        var min = temps.Min(p => p.Value);
        if (value < settings.SpikeFloor || value - min < settings.SpikeDelta) return;
        if (state.LastSpike.TryGetValue(sensor, out var last) && now - last < Cooldown) return;

        state.LastSpike[sensor] = now;
        events.Add(Create(now, EventType.TemperatureSpike, Severity.Warning, c, state,
            $"Різкий стрибок ({sensor}): {min:0} → {value:0} °C"));
    }

    private void CheckThrottling(DateTimeOffset now, ComponentStatus c, State state, List<DiagnosticEvent> events)
    {
        if (c.Clock is not { } clock || c.Load is not { } load) return;

        while (state.Baseline.Count > 0 && now - state.Baseline.Peek().Time > BaselineLength)
            state.Baseline.Dequeue();

        if (load < settings.ThrottleMinLoad)
        {
            state.Throttled = 0;
            return;
        }

        var peak = state.Baseline.Count > 0 ? state.Baseline.Max(p => p.Clock) : 0;
        var limit = LimitFor(c);
        var hot = c.Temperature >= limit.Warning || c.HotSpot >= settings.GpuHotSpot.Warning;
        var dropped = peak > 0 && clock < peak * settings.ThrottleClockRatio;

        state.Throttled = hot && dropped ? state.Throttled + 1 : 0;
        state.Baseline.Enqueue((now, clock));

        if (state.Throttled < ConfirmSamples || now - state.LastThrottle < Cooldown) return;
        state.LastThrottle = now;
        events.Add(Create(now, EventType.Throttling, Severity.Critical, c, state,
            $"Тротлінг: частота {clock:0} МГц замість {peak:0} МГц при {c.Temperature:0} °C і навантаженні {load:0}%"));
    }

    private static DiagnosticEvent Create(DateTimeOffset now, EventType type, Severity severity,
        ComponentStatus c, State state, string message) => new()
        {
            Time = now,
            Type = type,
            Severity = severity,
            Component = c.Name,
            Message = message,
            History = state.History.ToArray(),
        };
}
