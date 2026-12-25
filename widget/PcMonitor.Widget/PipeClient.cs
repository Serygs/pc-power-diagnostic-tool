using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace PcMonitor.Widget
{
    /// <summary>Reads lines from the pipe created by PC Monitor and reconnects after a disconnect.</summary>
    internal static class PipeClient
    {
        [DllImport("api-ms-win-core-file-l1-2-0.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile2(string name, uint access, uint share, uint disposition, IntPtr parameters);

        [DllImport("api-ms-win-core-file-l1-1-0.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle file, byte[] buffer, int count, out int read, IntPtr overlapped);

        private const uint GenericRead = 0x80000000, OpenExisting = 3;

        public static void Start(Action<string> received, Action<int> disconnected, CancellationToken cancel) =>
            Task.Factory.StartNew(() => Run(received, disconnected, cancel), TaskCreationOptions.LongRunning);

        private static void Run(Action<string> received, Action<int> disconnected, CancellationToken cancel)
        {
            while (!cancel.IsCancellationRequested)
            {
                var error = 0;
                using (var pipe = CreateFile2(@"\\.\pipe\LOCAL\PcMonitor", GenericRead, 0, OpenExisting, IntPtr.Zero))
                {
                    if (pipe.IsInvalid) error = Marshal.GetLastWin32Error();
                    else ReadLines(pipe, received, cancel);
                }
                if (cancel.IsCancellationRequested) return;
                disconnected(error);
                cancel.WaitHandle.WaitOne(2000);
            }
        }

        private static void ReadLines(SafeFileHandle pipe, Action<string> received, CancellationToken cancel)
        {
            var buffer = new byte[16 * 1024];
            var line = new List<byte>();
            while (!cancel.IsCancellationRequested && ReadFile(pipe, buffer, buffer.Length, out var read, IntPtr.Zero) && read > 0)
            {
                for (var i = 0; i < read; i++)
                {
                    if (buffer[i] != (byte)'\n') { line.Add(buffer[i]); continue; }
                    received(Encoding.UTF8.GetString(line.ToArray()));
                    line.Clear();
                }
            }
        }
    }
}
