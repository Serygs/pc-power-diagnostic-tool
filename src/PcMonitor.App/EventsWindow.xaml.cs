using System.Text;
using System.Windows;
using System.Windows.Controls;
using PcMonitor.Core;

namespace PcMonitor.App;

public partial class EventsWindow : Window
{
    private readonly EventStore _store;

    public EventsWindow(EventStore store)
    {
        InitializeComponent();
        _store = store;
        Reload();
    }

    public void Reload()
    {
        var selected = (Events.SelectedItem as DiagnosticEvent)?.Time;
        var items = _store.ReadRecent();
        Events.ItemsSource = items;
        Events.SelectedItem = items.FirstOrDefault(e => e.Time == selected);
    }

    private void OnSelected(object sender, SelectionChangedEventArgs e)
    {
        if (Events.SelectedItem is not DiagnosticEvent selected) return;

        var text = new StringBuilder().AppendLine(selected.Message).AppendLine();
        if (selected.History.Count > 0)
        {
            text.AppendLine("Час       Навант.%   °C     МГц    Вт");
            foreach (var p in selected.History)
                text.AppendLine($"{p.Time:HH:mm:ss}  {p.Load,7:0}  {p.Temperature,4:0}  {p.Clock,6:0}  {p.Power,4:0}");
        }
        Details.Text = text.ToString();
    }
}
