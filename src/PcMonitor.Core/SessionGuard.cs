using System.Text.Json;

namespace PcMonitor.Core;

/// <summary>
/// Periodically writes the latest snapshot to disk and deletes the file on a clean exit.
/// A file left over at startup means the previous session was cut off (power loss, BSOD, hang, kill).
/// </summary>
public sealed class SessionGuard(string path)
{
    public DiagnosticEvent? CheckPrevious(DateTimeOffset now)
    {
        if (!File.Exists(path)) return null;

        Snapshot? last = null;
        try { last = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(path)); }
        catch (Exception e) when (e is JsonException or IOException) { }
        Clear();

        var readings = last is null
            ? "показники не збереглися"
            : string.Join("; ", last.Components
                .Where(c => c.Temperature is not null || c.Load is not null)
                .Select(c => $"{c.Name}: " + string.Join(' ', new[] { Format(c.Temperature, "°C"), Format(c.Load, "%"), Format(c.Power, "Вт") }
                    .Where(v => v.Length > 0))));

        return new DiagnosticEvent
        {
            Time = last?.Time ?? now,
            Type = EventType.UnexpectedShutdown,
            Severity = Severity.Warning,
            Component = "Система",
            Message = $"Минулий сеанс обірвався без коректного завершення. Останні дані: {readings}",
        };

        static string Format(double? v, string unit) => v is null ? "" : $"{v:0}{unit}";
    }

    public void Beat(Snapshot snapshot)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        JsonSerializer.Serialize(stream, snapshot);
        stream.Flush(flushToDisk: true);
    }

    public void Clear()
    {
        try { File.Delete(path); }
        catch (IOException) { }
    }
}
