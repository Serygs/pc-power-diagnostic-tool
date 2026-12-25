using System;
using System.Threading;
using Microsoft.Gaming.XboxGameBar;
using Windows.Data.Json;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace PcMonitor.Widget
{
    public sealed partial class WidgetPage : Page
    {
        // Same order as PcMonitor.Core.Level: Normal, Dim, Warning, Critical.
        private readonly Brush[] _levels =
        {
            Brush(0xE8, 0xE8, 0xE8), Brush(0x9A, 0xA0, 0xA8), Brush(0xFF, 0xC8, 0x57), Brush(0xFF, 0x5C, 0x5C),
        };

        private const double BackdropOpacity = 0.55;

        private XboxGameBarWidget _widget;
        private CancellationTokenSource _cancel;
        private Size _size;
        private string _layout;

        public WidgetPage()
        {
            InitializeComponent();
            Loaded += OnLoaded;
            Unloaded += (_, __) => _cancel?.Cancel();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            _widget = e.Parameter as XboxGameBarWidget;
            if (_widget == null)
            {
                // Opened from the Start menu: data is shown, but overlaying a game requires Game Bar.
                Status.Text = "Запустіть PC Monitor. Щоб бачити це поверх гри: Win+G → меню віджетів → PC Monitor.";
                return;
            }
            // Pinned widget transparency is configured in Game Bar itself.
            _widget.RequestedOpacityChanged += async (sender, _) =>
                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => Backdrop.Opacity = BackdropOpacity * sender.RequestedOpacity);
            Backdrop.Opacity = BackdropOpacity * _widget.RequestedOpacity;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _cancel = new CancellationTokenSource();
            PipeClient.Start(
                async line => await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => Render(line)),
                async error => await Dispatcher.RunAsync(CoreDispatcherPriority.Low, () => Disconnected(error)),
                _cancel.Token);
        }

        private void Disconnected(int error)
        {
            // 2: no pipe (the app is not running); other codes mean an access failure.
            Status.Text = error == 0 || error == 2
                ? "Очікую дані. Запустіть PC Monitor."
                : $"Немає доступу до PC Monitor (код помилки {error}).";
            Rows.Children.Clear();
            _layout = null;
            Alert.Visibility = Visibility.Collapsed;
            Status.Visibility = Visibility.Visible;
        }

        private void Render(string line)
        {
            if (!JsonObject.TryParse(line, out var message)) return;
            Status.Visibility = Visibility.Collapsed;
            Rows.Children.Clear();

            var inline = message.GetNamedBoolean("inline", false);
            var strip = new StackPanel { Orientation = Orientation.Horizontal };
            if (inline) Rows.Children.Add(strip);

            foreach (var item in message.GetNamedArray("rows"))
            {
                var row = item.GetObject();
                var title = row.GetNamedString("title");
                if (title.Length > 0 && !inline)
                {
                    var header = new TextBlock { Margin = new Thickness(0, Rows.Children.Count == 0 ? 0 : 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                    header.Inlines.Add(new Run { Text = title + "  ", FontWeight = Windows.UI.Text.FontWeights.SemiBold });
                    header.Inlines.Add(new Run { Text = row.GetNamedString("name"), Foreground = _levels[1], FontSize = 11 });
                    Rows.Children.Add(header);
                }

                // A single paragraph wraps by itself when the widget is narrow.
                var values = new TextBlock { TextWrapping = inline ? TextWrapping.NoWrap : TextWrapping.Wrap };
                if (inline && title.Length > 0)
                    values.Inlines.Add(new Run { Text = title + "\u00A0", Foreground = _levels[1], FontWeight = Windows.UI.Text.FontWeights.SemiBold });
                foreach (var entry in row.GetNamedArray("values"))
                {
                    var value = entry.GetObject();
                    values.Inlines.Add(new Run
                    {
                        Text = value.GetNamedString("text").Replace(' ', '\u00A0'),
                        Foreground = _levels[(int)value.GetNamedNumber("level")],
                    });
                    values.Inlines.Add(new Run { Text = "   " });
                }
                (inline ? strip : Rows).Children.Add(values);

                if (!inline && row.GetNamedValue("load").ValueType == JsonValueType.Number)
                    Rows.Children.Add(new ProgressBar { Maximum = 100, Value = row.GetNamedNumber("load"), MinHeight = 3, Height = 3 });
            }

            var alert = message.GetNamedValue("alert");
            Alert.Visibility = alert.ValueType == JsonValueType.String ? Visibility.Visible : Visibility.Collapsed;
            if (alert.ValueType == JsonValueType.String) Alert.Text = alert.GetString();

            FitToContent(inline);
        }

        /// <summary>
        /// Sizes the widget window to its content. Grows immediately, shrinks only on a noticeable
        /// difference, so the widget does not jitter along with the digits.
        /// </summary>
        private async void FitToContent(bool inline)
        {
            if (_widget == null) return;

            // The set of blocks or the orientation changed: measure from scratch.
            var layout = $"{inline}|{Rows.Children.Count}|{Alert.Visibility}";
            Body.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var width = Math.Ceiling(Math.Max(Body.DesiredSize.Width, inline ? 120 : 240));
            var height = Math.Ceiling(Math.Max(Body.DesiredSize.Height, 40));

            var changed = layout != _layout
                || width > _size.Width || height > _size.Height
                || width < _size.Width - 30 || height < _size.Height - 20;
            if (!changed) return;

            _layout = layout;
            _size = new Size(width, height);
            try { await _widget.TryResizeWindowAsync(_size); }
            catch (Exception) { } // Game Bar may refuse, e.g. while the widget is closing
        }

        private static Brush Brush(byte r, byte g, byte b) => new SolidColorBrush(Color.FromArgb(0xFF, r, g, b));
    }
}
