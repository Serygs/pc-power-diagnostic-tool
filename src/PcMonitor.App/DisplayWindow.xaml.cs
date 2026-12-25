using System.Windows;
using System.Windows.Controls;
using PcMonitor.Core;

namespace PcMonitor.App;

/// <summary>Overlay view selection. Changes apply immediately.</summary>
public partial class DisplayWindow : Window
{
    private readonly Settings _settings;
    private readonly Action _changed;

    public DisplayWindow(Settings settings, Snapshot? snapshot, Action changed)
    {
        InitializeComponent();
        _settings = settings;
        _changed = changed;

        BuildItems(snapshot);
        ShowMode();

        InlineLayout.IsChecked = settings.Inline;
        InlineLayout.Checked += (_, _) => SetInline(true);
        InlineLayout.Unchecked += (_, _) => SetInline(false);

        CompactMode.Checked += (_, _) => SetMode(DisplayMode.Compact);
        FullMode.Checked += (_, _) => SetMode(DisplayMode.Full);
        CustomMode.Checked += (_, _) => SetMode(DisplayMode.Custom);
    }

    /// <summary>Syncs the selected mode after it was changed from the overlay.</summary>
    public void ShowMode()
    {
        var button = _settings.Mode switch
        {
            DisplayMode.Compact => CompactMode,
            DisplayMode.Custom => CustomMode,
            _ => FullMode,
        };
        button.IsChecked = true;
        Items.IsEnabled = _settings.Mode == DisplayMode.Custom;
    }

    private void SetMode(DisplayMode mode)
    {
        if (_settings.Mode == mode) return;
        _settings.SetMode(mode);
        Items.IsEnabled = mode == DisplayMode.Custom;
        _changed();
    }

    private void SetInline(bool value)
    {
        _settings.Inline = value;
        _changed();
    }

    private void BuildItems(Snapshot? snapshot)
    {
        if (snapshot is null)
        {
            Items.Children.Add(new TextBlock { Text = "Сенсори ще зчитуються. Відкрийте вікно ще раз за кілька секунд.", TextWrapping = TextWrapping.Wrap });
            return;
        }

        foreach (var component in snapshot.Components)
        {
            Items.Children.Add(new TextBlock { Text = component.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 4) });
            var panel = new WrapPanel { Margin = new Thickness(8, 0, 0, 0) };
            foreach (var metric in Display.Available(component))
            {
                var key = Display.Key(component, metric);
                var box = new CheckBox
                {
                    Content = Label(metric),
                    IsChecked = !_settings.HiddenItems.Contains(key),
                    Margin = new Thickness(0, 0, 14, 4),
                };
                box.Checked += (_, _) => { _settings.HiddenItems.Remove(key); _changed(); };
                box.Unchecked += (_, _) => { _settings.HiddenItems.Add(key); _changed(); };
                panel.Children.Add(box);
            }
            Items.Children.Add(panel);
        }
    }

    private static string Label(Metric metric) => metric switch
    {
        Metric.Load => "Навантаження",
        Metric.Temperature => "Температура",
        Metric.HotSpot => "Hot spot",
        Metric.MemoryTemp => "Темп. пам'яті",
        Metric.Clock => "Частота",
        Metric.MemoryClock => "Частота пам'яті",
        Metric.Power => "Потужність",
        Metric.Memory => "Зайнята пам'ять",
        Metric.Fan => "Вентилятор",
        _ => metric.ToString(),
    };
}
