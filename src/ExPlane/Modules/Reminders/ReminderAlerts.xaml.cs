using System.Windows;
using System.Windows.Controls;

namespace ExPlane.Modules.Reminders;

/// <summary>Bars under the title for timers and reminders that went off, until dismissed or snoozed.</summary>
public partial class ReminderAlerts : UserControl
{
    private readonly ReminderService _service;

    public ReminderAlerts(ReminderService service)
    {
        InitializeComponent();
        DataContext = _service = service;
    }

    private void Dismiss_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Reminder reminder }) _service.Dismiss(reminder);
    }

    private void Snooze_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Reminder reminder }) _service.Snooze(reminder);
    }
}
