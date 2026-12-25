using System.IO;

namespace PcMonitor.App;

internal static class Dump
{
    public static void Write(string path)
    {
        using var reader = new HardwareReader();
        var lines = reader.Dump().ToList();
        lines.Add("");
        lines.Add("--- зведені показники ---");
        lines.AddRange(reader.Read().Components.Select(c => c.ToString()));
        File.WriteAllLines(path, lines);
    }
}
