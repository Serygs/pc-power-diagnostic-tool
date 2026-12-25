using System.Text.Json;
using System.Text.Json.Serialization;

namespace PcMonitor.Core;

/// <summary>Event log with one JSON document per line. A line torn by a power loss is skipped.</summary>
public sealed class EventStore(string directory, long maxBytes = 5 * 1024 * 1024)
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };
    private readonly object _lock = new();

    public string Directory => directory;
    private string Current => Path.Combine(directory, "events.jsonl");
    private string Previous => Path.Combine(directory, "events.old.jsonl");

    public void Append(DiagnosticEvent e)
    {
        lock (_lock)
        {
            System.IO.Directory.CreateDirectory(directory);
            if (File.Exists(Current) && new FileInfo(Current).Length > maxBytes)
                File.Move(Current, Previous, overwrite: true);

            // If the previous write was torn, start on a fresh line.
            var prefix = EndsWithNewline(Current) ? "" : "\n";
            File.AppendAllText(Current, prefix + JsonSerializer.Serialize(e, Json) + "\n");
        }
    }

    /// <summary>Newest events first.</summary>
    public IReadOnlyList<DiagnosticEvent> ReadRecent(int count = 500)
    {
        lock (_lock)
        {
            var result = new List<DiagnosticEvent>();
            foreach (var path in new[] { Previous, Current })
            {
                if (!File.Exists(path)) continue;
                foreach (var line in File.ReadLines(path))
                {
                    try
                    {
                        if (JsonSerializer.Deserialize<DiagnosticEvent>(line, Json) is { } e) result.Add(e);
                    }
                    catch (JsonException) { }
                }
            }
            result.Reverse();
            return result.Count > count ? result.GetRange(0, count) : result;
        }
    }

    private static bool EndsWithNewline(string path)
    {
        if (!File.Exists(path)) return true;
        using var stream = File.OpenRead(path);
        if (stream.Length == 0) return true;
        stream.Seek(-1, SeekOrigin.End);
        return stream.ReadByte() == '\n';
    }
}
