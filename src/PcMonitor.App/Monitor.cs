using PcMonitor.Core;

namespace PcMonitor.App;

/// <summary>Background sensor polling loop. <c>Updated</c> is raised on a background thread.</summary>
public sealed class Monitor(Settings settings, EventStore store, SessionGuard guard) : IDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private Task? _task;

    public event Action<Snapshot, IReadOnlyList<DiagnosticEvent>>? Updated;
    public event Action<string>? Failed;

    public void Start() => _task = Task.Run(RunAsync);

    private async Task RunAsync()
    {
        try
        {
            if (guard.CheckPrevious(DateTimeOffset.Now) is { } crash) store.Append(crash);

            using var reader = new HardwareReader();
            var detector = new AnomalyDetector(settings);
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(Math.Clamp(settings.IntervalSeconds, 0.5, 10)));
            var lastBeat = DateTimeOffset.MinValue;

            do
            {
                try
                {
                    var snapshot = reader.Read();
                    var events = detector.Process(snapshot);
                    foreach (var e in events) store.Append(e);

                    // Persist the snapshot right after events: data just before a shutdown matters most.
                    if (events.Count > 0 || snapshot.Time - lastBeat >= TimeSpan.FromSeconds(5))
                    {
                        guard.Beat(snapshot);
                        lastBeat = snapshot.Time;
                    }
                    Updated?.Invoke(snapshot, events);
                }
                catch (Exception e) // one failed cycle must not stop monitoring
                {
                    App.Log(e);
                }
            }
            while (await timer.WaitForNextTickAsync(_cancel.Token));
        }
        catch (OperationCanceledException) { }
        catch (Exception e)
        {
            App.Log(e);
            Failed?.Invoke(e.Message);
        }
    }

    public void Dispose()
    {
        if (_cancel.IsCancellationRequested) return;
        _cancel.Cancel();
        // Do not block exit if the loop is stuck inside a driver.
        _task?.Wait(TimeSpan.FromSeconds(3));
        guard.Clear();
    }
}
