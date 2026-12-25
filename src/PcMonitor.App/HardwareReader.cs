using LibreHardwareMonitor.Hardware;
using PcMonitor.Core;

namespace PcMonitor.App;

/// <summary>Reads LibreHardwareMonitor sensors and maps them to <see cref="ComponentStatus"/>.</summary>
public sealed class HardwareReader : IDisposable
{
    private static readonly TimeSpan StorageInterval = TimeSpan.FromSeconds(10); // frequent SMART queries wake up HDDs

    private readonly Computer _computer = new()
    {
        IsCpuEnabled = true,
        IsGpuEnabled = true,
        IsMemoryEnabled = true,
        IsMotherboardEnabled = true,
        IsStorageEnabled = true,
    };

    private DateTime _lastStorage = DateTime.MinValue;
    private readonly Dictionary<string, string> _driveNames = [];

    public HardwareReader() => _computer.Open();

    public Snapshot Read()
    {
        var updateStorage = DateTime.UtcNow - _lastStorage >= StorageInterval;
        if (updateStorage) _lastStorage = DateTime.UtcNow;

        var components = new List<ComponentStatus>();
        foreach (var hardware in _computer.Hardware)
        {
            if (hardware.HardwareType != HardwareType.Storage || updateStorage)
                Update(hardware);

            if (Map(hardware) is not { } status) continue;
            components.Add(status.Kind == ComponentKind.Disk ? NameDisk(status) : status);
        }
        return new Snapshot(DateTimeOffset.Now, components.OrderBy(c => c.Kind).ToList());
    }

    /// <summary>Every sensor as reported, for troubleshooting (--dump).</summary>
    public IEnumerable<string> Dump()
    {
        Read();
        foreach (var root in _computer.Hardware)
            foreach (var h in root.SubHardware.Prepend(root))
            {
                yield return $"[{h.HardwareType}] {h.Name} ({h.Identifier})";
                foreach (var s in h.Sensors.OrderBy(s => s.SensorType))
                    yield return $"    {s.SensorType,-12} {s.Name} = {s.Value}";
            }
    }

    private ComponentStatus NameDisk(ComponentStatus disk)
    {
        // In an identifier like /nvme/2 the last number is the physical drive number.
        if (!int.TryParse(disk.Id[(disk.Id.LastIndexOf('/') + 1)..], out var number)) return disk;

        if (!_driveNames.TryGetValue(disk.Id, out var name))
        {
            name = disk.Name.Trim(' ', '\0');
            _driveNames[disk.Id] = name = name.Length > 0 ? name : DriveQuery.Model(number) ?? $"Диск {number}";
        }
        return disk with { Name = name };
    }

    private static void Update(IHardware hardware)
    {
        hardware.Update();
        foreach (var sub in hardware.SubHardware) Update(sub);
    }

    private static ComponentStatus? Map(IHardware h)
    {
        var sensors = h.SubHardware.SelectMany(s => s.Sensors).Concat(h.Sensors).ToList();

        // 0 °C / 0 MHz means the sensor cannot be read (usually no administrator rights).
        double? Get(SensorType type, params string[] names)
        {
            foreach (var name in names)
            {
                var s = sensors.FirstOrDefault(x => x.SensorType == type && x.Name == name);
                if (s?.Value is { } v && float.IsFinite(v) && !(v <= 0 && type is SensorType.Temperature or SensorType.Clock or SensorType.Power))
                    return v;
            }
            return null;
        }

        double? Max(SensorType type, Func<string, bool> filter)
        {
            var values = sensors.Where(s => s.SensorType == type && filter(s.Name) && s.Value > 0)
                .Select(s => (double)s.Value!.Value).ToList();
            return values.Count > 0 ? values.Max() : null;
        }

        var status = new ComponentStatus { Id = h.Identifier.ToString(), Name = h.Name, Kind = ComponentKind.Cpu };

        switch (h.HardwareType)
        {
            case HardwareType.Cpu:
                return status with
                {
                    Load = Get(SensorType.Load, "CPU Total"),
                    Temperature = Get(SensorType.Temperature, "Core (Tctl/Tdie)", "CPU Package", "Core Average")
                                  ?? Max(SensorType.Temperature, n => !n.Contains("Distance")),
                    Clock = Max(SensorType.Clock, n => (n.StartsWith("Core #") || n.StartsWith("CPU Core #")) && !n.Contains("Effective")),
                    Power = Get(SensorType.Power, "Package", "CPU Package"),
                };

            case HardwareType.GpuAmd or HardwareType.GpuNvidia or HardwareType.GpuIntel:
                var used = Get(SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used");
                var total = Get(SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total");
                return status with
                {
                    Kind = ComponentKind.Gpu,
                    Load = Get(SensorType.Load, "GPU Core", "D3D 3D"),
                    Temperature = Get(SensorType.Temperature, "GPU Core"),
                    HotSpot = Get(SensorType.Temperature, "GPU Hot Spot"),
                    MemoryTemp = Get(SensorType.Temperature, "GPU Memory", "GPU Memory Junction"),
                    Clock = Get(SensorType.Clock, "GPU Core"),
                    MemoryClock = Get(SensorType.Clock, "GPU Memory"),
                    Power = Get(SensorType.Power, "GPU Package", "GPU Power"),
                    FanRpm = Get(SensorType.Fan, "GPU Fan", "GPU Fan 1"),
                    MemoryUsed = used / 1024,
                    MemoryTotal = total / 1024,
                };

            case HardwareType.Memory:
                if (h.Name.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) return null;
                var ramUsed = Get(SensorType.Data, "Memory Used");
                if (ramUsed is null) return null; // individual modules (SPD) carry no usage data
                return status with
                {
                    Kind = ComponentKind.Memory,
                    Name = "Оперативна пам'ять",
                    Load = Get(SensorType.Load, "Memory"),
                    MemoryUsed = ramUsed,
                    MemoryTotal = ramUsed + Get(SensorType.Data, "Memory Available"),
                };

            case HardwareType.Storage:
                return status with
                {
                    Kind = ComponentKind.Disk,
                    Load = Get(SensorType.Load, "Total Activity"),
                    Temperature = Get(SensorType.Temperature, "Composite Temperature", "Temperature", "Temperature #1"),
                };

            case HardwareType.Motherboard:
                var temps = sensors.Where(s => s.SensorType == SensorType.Temperature).Select(s => s.Name).ToList();
                if (temps.Count == 0 && !sensors.Any(s => s.SensorType == SensorType.Fan)) return null;
                return status with
                {
                    Kind = ComponentKind.Motherboard,
                    // Known sensors only: unconnected SuperIO inputs report garbage.
                    Temperature = Get(SensorType.Temperature, "Motherboard", "System", "VRM MOS", "Chipset"),
                    FanRpm = Max(SensorType.Fan, _ => true),
                };

            default:
                return null;
        }
    }

    public void Dispose() => _computer.Close();
}
