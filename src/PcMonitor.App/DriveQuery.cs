using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PcMonitor.App;

/// <summary>
/// Reads a drive model name through Windows. Fallback for NVMe drives on vendor drivers,
/// for which the sensor library returns a blank name.
/// </summary>
internal static class DriveQuery
{
    private const uint IoctlStorageQueryProperty = 0x002D1400;
    private const int DeviceProperty = 0;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize,
        byte[] output, int outputSize, out int returned, IntPtr overlapped);

    public static string? Model(int drive)
    {
        if (Query(drive) is not { } data) return null;

        var offset = BitConverter.ToInt32(data, 16); // ProductIdOffset
        if (offset <= 0 || offset >= data.Length) return null;
        var end = Array.IndexOf(data, (byte)0, offset);
        var model = Encoding.ASCII.GetString(data, offset, (end < 0 ? data.Length : end) - offset).Trim();
        return model.Length > 0 ? model : null;
    }

    private static byte[]? Query(int drive)
    {
        using var handle = CreateFile($@"\\.\PhysicalDrive{drive}", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;

        var query = new byte[12];
        BitConverter.TryWriteBytes(query, DeviceProperty);
        var result = new byte[1024];
        return DeviceIoControl(handle, IoctlStorageQueryProperty, query, query.Length, result, result.Length, out var size, IntPtr.Zero) && size >= 28
            ? result : null;
    }
}
