using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using PcMonitor.Core;

namespace PcMonitor.App;

public partial class OverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x20, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const int WmHotkey = 0x0312;
    private const uint SwpNoSize = 0x1, SwpNoMove = 0x2, SwpNoActivate = 0x10;
    private static readonly IntPtr HwndTopmost = -1;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModNoRepeat = 0x4000;

    [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

    private static readonly Brush Normal = Frozen(0xE8, 0xE8, 0xE8);
    private static readonly Brush Dim = Frozen(0x9A, 0xA0, 0xA8);
    private static readonly Brush Warning = Frozen(0xFF, 0xC8, 0x57);
    private static readonly Brush Critical = Frozen(0xFF, 0x5C, 0x5C);

    private readonly Settings _settings;
    private readonly AnomalyDetector _limits;
    // A click-through window gets no mouse events, so the cursor position is polled.
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private Snapshot? _last;
    private double? _right;
    private string? _layout;
    // Borderless games can cover a topmost window, so it is raised periodically.
    private readonly DispatcherTimer _onTop = new() { Interval = TimeSpan.FromSeconds(1) };
    private IntPtr _handle;

    public event Action? ToggleRequested;
    public event Action? LockRequested;
    public event Action? EventsRequested;
    public event Action? ExitRequested;
    public event Action? ViewRequested;
    public event Action? ModeChanged;

    public Snapshot? LastSnapshot => _last;

    public OverlayWindow(Settings settings)
    {
        InitializeComponent();
        _settings = settings;
        _limits = new AnomalyDetector(settings);
        Opacity = Math.Clamp(settings.Opacity, 0.2, 1);

        RestorePosition();
        SizeChanged += (_, e) => KeepRightEdge(e);

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { EventsRequested?.Invoke(); return; }
            DragMove();
            RememberPosition();
        };

        _hover.Tick += (_, _) => SetTransparent(!IsCursorOverBar());
        _onTop.Tick += (_, _) => BringToTop();
        IsVisibleChanged += (_, _) => _onTop.IsEnabled = IsVisible;
        UpdateButtons();

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { EventsRequested?.Invoke(); return; }
            DragMove();
            _settings.WindowLeft = Left;
            _settings.WindowTop = Top;
        };

        if (!TrayController.IsElevated)
            ShowNotice("Без прав адміністратора частина сенсорів (зокрема температура CPU) недоступна. Меню в треї → перезапуск.");
    }

    private static bool OnRightHalf(double left) =>
        left > SystemParameters.WorkArea.Left + SystemParameters.WorkArea.Width / 2;

    private void RestorePosition()
    {
        MaxWidth = SystemParameters.WorkArea.Width;
        var area = SystemParameters.WorkArea;
        var left = _settings.WindowLeft ?? area.Right - 346;
        var top = _settings.WindowTop ?? area.Top + 16;
        var right = _settings.WindowRight ?? left + 330;

        // The saved position may be off screen after a monitor change.
        var visible = right > SystemParameters.VirtualScreenLeft + 40
            && left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 40
            && top >= SystemParameters.VirtualScreenTop
            && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 40;
        if (!visible) (left, top, right) = (area.Right - 346, area.Top + 16, area.Right - 16);

        Left = left;
        Top = top;
        _right = OnRightHalf(left) ? right : null;
    }

    private void RememberPosition()
    {
        _right = OnRightHalf(Left) ? Left + ActualWidth : null;
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        _settings.WindowRight = Left + ActualWidth;
    }

    private void KeepRightEdge(SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || _right is not { } right) return;
        Left = right - e.NewSize.Width;
        _settings.WindowLeft = Left;
        _settings.WindowRight = right;
    }

    /// <summary>Width only grows until the view changes, otherwise the window would jitter with every digit.</summary>
    private void ResetSize()
    {
        Rows.MinWidth = 0;
        _layout = null;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _handle = new WindowInteropHelper(this).Handle;
        ApplyClickThrough();

        var keys = new[] { (Id: 1, Key: Key.O), (Id: 2, Key: Key.L) };
        foreach (var (id, key) in keys)
            if (!RegisterHotKey(_handle, id, ModControl | ModAlt | ModNoRepeat, (uint)KeyInterop.VirtualKeyFromKey(key)))
                ShowNotice($"Гаряча клавіша Ctrl+Alt+{key} зайнята іншою програмою.");

        HwndSource.FromHwnd(_handle)!.AddHook((IntPtr _, int message, IntPtr wParam, IntPtr _, ref bool handled) =>
        {
            if (message != WmHotkey) return IntPtr.Zero;
            if (wParam == 1) ToggleRequested?.Invoke();
            else if (wParam == 2) LockRequested?.Invoke();
            handled = true;
            return IntPtr.Zero;
        });
    }

    private void BringToTop()
    {
        // Skip while hovered, or the window would cover its own tooltips.
        if (_handle != IntPtr.Zero && !IsMouseOver)
            SetWindowPos(_handle, HwndTopmost, 0, 0, 0, 0, SwpNoSize | SwpNoMove | SwpNoActivate);
    }

    public void ApplyClickThrough()
    {
        UpdateButtons();
        if (_handle == IntPtr.Zero) return;
        _hover.IsEnabled = _settings.ClickThrough;
        SetTransparent(_settings.ClickThrough && !IsCursorOverBar());
    }

    private void SetTransparent(bool transparent)
    {
        var current = GetWindowLong(_handle, GwlExStyle);
        var style = current | WsExToolWindow | WsExNoActivate;
        style = transparent ? style | WsExTransparent : style & ~WsExTransparent;
        if (style != current) SetWindowLong(_handle, GwlExStyle, style);
    }

    private bool IsCursorOverBar()
    {
        if (!Bar.IsVisible || !GetCursorPos(out var cursor)) return false;
        var point = Bar.PointFromScreen(new Point(cursor.X, cursor.Y));
        return point.X >= 0 && point.Y >= 0 && point.X <= Bar.ActualWidth && point.Y <= Bar.ActualHeight;
    }

    private void UpdateButtons()
    {
        var compact = _settings.Mode == DisplayMode.Compact;
        CollapseButton.Content = compact ? "\uE70D" : "\uE70E";
        CollapseButton.ToolTip = compact ? "Розгорнути" : "Згорнути";
        LockButton.Content = _settings.ClickThrough ? "\uE72E" : "\uE785";
        LockButton.Foreground = _settings.ClickThrough ? Warning : Normal;
        LockButton.ToolTip = _settings.ClickThrough
            ? "Кліки йдуть крізь оверлей. Натисніть, щоб вимкнути (Ctrl+Alt+L)"
            : "Пропускати кліки крізь оверлей (Ctrl+Alt+L)";
    }

    private void OnCollapse(object sender, RoutedEventArgs e)
    {
        _settings.SetMode(_settings.Mode == DisplayMode.Compact ? _settings.ExpandedMode : DisplayMode.Compact);
        Refresh();
        ModeChanged?.Invoke();
    }

    /// <summary>Redraws right after a view change instead of waiting for the next poll.</summary>
    public void Refresh()
    {
        ResetSize();
        UpdateButtons();
        if (_last is not null) Draw(_last);
    }

    private void OnView(object sender, RoutedEventArgs e) => ViewRequested?.Invoke();

    private void OnLock(object sender, RoutedEventArgs e) => LockRequested?.Invoke();
    private void OnHide(object sender, RoutedEventArgs e) => ToggleRequested?.Invoke();
    private void OnExit(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();

    public void ShowError(string message) => ShowNotice("Помилка моніторингу: " + message);

    private void ShowNotice(string text)
    {
        Notice.Text = text;
        Notice.Visibility = Visibility.Visible;
    }

    private void Draw(Snapshot snapshot)
    {
        var rows = BuildRows(snapshot);
        var layout = $"{_settings.Mode}|{_settings.Inline}";
        if (layout != _layout)
        {
            ResetSize();
            _layout = layout;
            DockPanel.SetDock(Bar, _settings.Inline ? Dock.Right : Dock.Top);
            Bar.Margin = _settings.Inline ? new Thickness(12, 0, -4, 0) : new Thickness(0, -2, -4, 4);
        }
        else Rows.MinWidth = Math.Max(Rows.MinWidth, Rows.ActualWidth);

        Rows.Children.Clear();
        if (_settings.Inline) AddLine(rows);
        else foreach (var row in rows) AddRow(row);
        if (rows.Count == 0)
            Rows.Children.Add(new TextBlock { Text = "Нічого не вибрано", Foreground = Dim });
        // The compact view hides the hint; recent events stay visible.
        Notice.Visibility = _settings.Mode != DisplayMode.Compact && Notice.Text.Length > 0
            ? Visibility.Visible : Visibility.Collapsed;
    }

    public IReadOnlyList<ViewRow> BuildRows(Snapshot snapshot) => OverlayView.Build(snapshot, _settings, _limits.LimitFor);

    public void Render(Snapshot snapshot, IReadOnlyList<DiagnosticEvent> events)
    {
        _last = snapshot;
        Draw(snapshot);

        if (events.LastOrDefault(e => e.Severity != Severity.Info) is { } last)
        {
            LastEvent.Text = $"{last.Time:HH:mm:ss}  {last.Component}: {last.Message}";
            LastEvent.Foreground = last.Severity == Severity.Critical ? Critical : Warning;
            LastEvent.Visibility = Visibility.Visible;
        }
    }

    /// <summary>Latest important event shown in the overlay.</summary>
    public string? Alert => LastEvent.Visibility == Visibility.Visible ? LastEvent.Text : null;

    private void AddRow(ViewRow row)
    {
        if (row.Title.Length > 0)
        {
            var header = new TextBlock { Margin = new Thickness(0, Rows.Children.Count == 0 ? 0 : 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            header.Inlines.Add(new System.Windows.Documents.Run(row.Title + "  ") { FontWeight = FontWeights.SemiBold });
            header.Inlines.Add(new System.Windows.Documents.Run(row.Name) { Foreground = Dim, FontSize = 11 });
            Rows.Children.Add(header);
        }

        var values = new WrapPanel();
        AddValues(values, row, row.Title.Length > 0 ? 12 : 8);
        Rows.Children.Add(values);

        if (row.Load is { } load)
            Rows.Children.Add(new ProgressBar
            {
                Value = load,
                Maximum = 100,
                Height = 3,
                BorderThickness = new Thickness(0),
                Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)),
                Foreground = load >= 90 ? Warning : Frozen(0x4C, 0xB8, 0xFF),
            });
    }

    /// <summary>All components in a single line; wraps only when it does not fit on screen.</summary>
    private void AddLine(IReadOnlyList<ViewRow> rows)
    {
        var line = new WrapPanel();
        foreach (var row in rows)
        {
            var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0) };
            if (row.Title.Length > 0)
                group.Children.Add(new TextBlock { Text = row.Title, Foreground = Dim, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 6, 0) });
            AddValues(group, row, 7);
            line.Children.Add(group);
        }
        if (rows.Count > 0) Rows.Children.Add(line);
    }

    private void AddValues(Panel panel, ViewRow row, double gap)
    {
        foreach (var value in row.Values)
        {
            var brush = value.Level switch { Level.Dim => Dim, Level.Warning => Warning, Level.Critical => Critical, _ => Normal };
            panel.Children.Add(new TextBlock { Text = value.Text, Foreground = brush, Margin = new Thickness(0, 0, gap, 0) });
        }
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
