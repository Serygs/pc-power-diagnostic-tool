using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using PcMonitor.Core;
using Forms = System.Windows.Forms;

namespace PcMonitor.App;

/// <summary>Wires together the monitor, overlay, tray icon and event log.</summary>
public sealed class TrayController : IDisposable
{
    private readonly string _settingsPath = Path.Combine(App.DataDirectory, "settings.json");
    private readonly Settings _settings;
    private readonly EventStore _store = new(App.DataDirectory);
    private readonly Monitor _monitor;
    private readonly WidgetFeed _widget = new();
    private readonly OverlayWindow _overlay;
    private readonly Forms.NotifyIcon _tray;
    private readonly Forms.ToolStripMenuItem _clickThrough;
    private EventsWindow? _events;
    private DisplayWindow? _view;

    public static bool IsElevated { get; } =
        new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);

    public TrayController()
    {
        _settings = Settings.Load(_settingsPath);
        if (!File.Exists(_settingsPath)) _settings.Save(_settingsPath);

        _overlay = new OverlayWindow(_settings);
        _overlay.ToggleRequested += ToggleOverlay;
        _overlay.LockRequested += () => SetClickThrough(!_settings.ClickThrough);
        _overlay.EventsRequested += ShowEvents;
        _overlay.ExitRequested += () => Application.Current.Shutdown();
        _overlay.ViewRequested += ShowView;
        _overlay.ModeChanged += () => { _view?.ShowMode(); SaveSettings(); };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Показати / сховати (Ctrl+Alt+O)", null, (_, _) => ToggleOverlay());
        _clickThrough = new Forms.ToolStripMenuItem("Пропускати кліки (Ctrl+Alt+L)", null,
            (_, _) => SetClickThrough(!_settings.ClickThrough))
        { Checked = _settings.ClickThrough };
        menu.Items.Add(_clickThrough);
        menu.Items.Add("Вигляд…", null, (_, _) => ShowView());
        menu.Items.Add("Журнал подій", null, (_, _) => ShowEvents());
        menu.Items.Add("Відкрити теку з даними", null, (_, _) =>
            Process.Start(new ProcessStartInfo(App.DataDirectory) { UseShellExecute = true }));
        if (!IsElevated)
            menu.Items.Add("Перезапустити від адміністратора", null, (_, _) => RestartElevated());
        menu.Items.Add("Вихід", null, (_, _) => Application.Current.Shutdown());

        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
            Text = "PC Monitor",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => ToggleOverlay();

        _monitor = new Monitor(_settings, _store, new SessionGuard(Path.Combine(App.DataDirectory, "session.json")));
        _monitor.Updated += (snapshot, events) => Application.Current?.Dispatcher.BeginInvoke(() => OnUpdated(snapshot, events));
        _monitor.Failed += message => Application.Current?.Dispatcher.BeginInvoke(() => _overlay.ShowError(message));

        _overlay.Show();
        _widget.Start();
        _monitor.Start();
    }

    private void OnUpdated(Snapshot snapshot, IReadOnlyList<DiagnosticEvent> events)
    {
        _overlay.Render(snapshot, events);
        _widget.Publish(_overlay.BuildRows(snapshot), _overlay.Alert, _settings.Inline);
        if (events.Count == 0) return;

        _events?.Reload();
        if (events.FirstOrDefault(e => e.Severity == Severity.Critical) is { } critical)
            _tray.ShowBalloonTip(5000, critical.Component, critical.Message, Forms.ToolTipIcon.Warning);
    }

    private void ToggleOverlay()
    {
        if (_overlay.IsVisible) _overlay.Hide();
        else _overlay.Show();
    }

    private void SetClickThrough(bool value)
    {
        _settings.ClickThrough = value;
        _clickThrough.Checked = value;
        _overlay.ApplyClickThrough();
    }

    private void ShowEvents()
    {
        if (_events is null)
        {
            _events = new EventsWindow(_store);
            _events.Closed += (_, _) => _events = null;
            _events.Show();
        }
        _events.Activate();
    }

    private void ShowView()
    {
        if (_view is null)
        {
            _view = new DisplayWindow(_settings, _overlay.LastSnapshot, () => { _overlay.Refresh(); SaveSettings(); });
            _view.Closed += (_, _) => _view = null;
            _view.Show();
        }
        _view.Activate();
    }

    private void SaveSettings()
    {
        try { _settings.Save(_settingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { App.Log(e); }
    }

    private void RestartElevated()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--restart") { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception) { } // the user declined the UAC prompt
    }

    public void Stop() => _monitor.Dispose();

    public void Dispose()
    {
        Stop();
        _widget.Dispose();
        _tray.Visible = false;
        _tray.Dispose();
        SaveSettings();
    }
}
