using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace ExPlane.Modules.Reminders;

/// <summary>Timers card: what's running or coming up, quick timers, and "Other" for anything else.</summary>
public partial class RemindersCard : UserControl
{
    private readonly ReminderService _service;

    public RemindersCard(ReminderService service)
    {
        InitializeComponent();
        DataContext = _service = service;
        OtherHost.Content = new ReminderButton(service);
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string minutes })
            _service.AddTimer(TimeSpan.FromMinutes(int.Parse(minutes, CultureInfo.InvariantCulture)));
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Reminder reminder }) _service.Cancel(reminder);
    }
}
