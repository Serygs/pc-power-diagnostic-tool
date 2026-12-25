using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PcMonitor.Core;

namespace PcMonitor.App;

/// <summary>
/// Streams overlay rows to the Game Bar widget over a named pipe, one JSON document per line.
/// The pipe lives in the widget's app container namespace and is readable only by it and the current user.
/// </summary>
public sealed class WidgetFeed : IDisposable
{
    // Derived from the name and publisher in the widget's Package.appxmanifest.
    private const string PackageFamily = "PcMonitor.Widget_zdq0mfkfngk7r";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly CancellationTokenSource _cancel = new();
    private TaskCompletionSource<byte[]> _next = NewSignal();

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeriveAppContainerSidFromAppContainerName(string name, out IntPtr sid);

    [DllImport("advapi32.dll")]
    private static extern IntPtr FreeSid(IntPtr sid);

    public void Start() => _ = Task.Run(AcceptAsync);

    public void Publish(IReadOnlyList<ViewRow> rows, string? alert, bool inline)
    {
        var message = new { rows = rows.Select(r => new { r.Title, r.Name, r.Load, values = r.Values.Select(v => new { v.Text, level = (int)v.Level }) }), alert, inline };
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message, Json) + "\n");
        Interlocked.Exchange(ref _next, NewSignal()).TrySetResult(bytes);
    }

    private static TaskCompletionSource<byte[]> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The pipe must live as long as the app does, so it is recreated after any failure.</summary>
    private async Task AcceptAsync()
    {
        while (!_cancel.IsCancellationRequested)
        {
            try
            {
                await ListenAsync();
            }
            catch (Exception e) when (!_cancel.IsCancellationRequested)
            {
                Log("канал зупинився, перезапуск: " + e);
                try { await Task.Delay(TimeSpan.FromSeconds(2), _cancel.Token); }
                catch (OperationCanceledException) { }
            }
            catch (OperationCanceledException) { } // application exit
        }
        Log("канал закрито");
    }

    private async Task ListenAsync()
    {
        var result = DeriveAppContainerSidFromAppContainerName(PackageFamily, out var pointer);
        if (result != 0) Marshal.ThrowExceptionForHR(result);
        var package = new SecurityIdentifier(pointer);
        FreeSid(pointer);

        var security = new PipeSecurity();
        using var user = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(user.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(package, PipeAccessRights.Read | PipeAccessRights.Synchronize, AccessControlType.Allow));

        var session = System.Diagnostics.Process.GetCurrentProcess().SessionId;
        var name = $@"Sessions\{session}\AppContainerNamedObjects\{package.Value}\PcMonitor";

        while (true)
        {
            var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.Out, NamedPipeServerStream.MaxAllowedServerInstances,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 64 * 1024, security);
            try
            {
                Log("канал чекає на віджет");
                await pipe.WaitForConnectionAsync(_cancel.Token);
            }
            catch
            {
                await pipe.DisposeAsync();
                throw;
            }
            Log("віджет підключився");
            _ = ServeAsync(pipe);
        }
    }

    private static void Log(string message)
    {
        try
        {
            var path = Path.Combine(App.DataDirectory, "widget.log");
            if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024) File.Delete(path);
            Directory.CreateDirectory(App.DataDirectory);
            File.AppendAllText(path, $"{DateTime.Now:O} [{Environment.ProcessId}] {message}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe)
    {
        await using (pipe)
        {
            try
            {
                while (true)
                {
                    var bytes = await _next.Task.WaitAsync(_cancel.Token);
                    // A widget suspended by Windows stops reading; do not wait for it forever.
                    await pipe.WriteAsync(bytes, _cancel.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), _cancel.Token);
                }
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or TimeoutException)
            {
                Log("віджет відключився: " + e.GetType().Name);
            }
        }
    }

    public void Dispose() => _cancel.Cancel();
}
