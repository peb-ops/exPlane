using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ExPlane.Modules.WorldClock;

namespace ExPlane.Modules.Reminders;

/// <summary>"Other" on the timers card; its panel adds any timer or reminder.</summary>
public partial class ReminderButton : UserControl
{
    private readonly ReminderService _service;

    public ReminderButton(ReminderService service)
    {
        InitializeComponent();
        _service = service;
    }

    private void Panel_Opened(object? sender, EventArgs e)
    {
        // The click that closes the panel would otherwise reach the button and open it again.
        OtherButton.IsHitTestVisible = false;
        EntryBox.Clear();
        ShowPreview();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => EntryBox.Focus());
    }

    private void Panel_Closed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => OtherButton.IsHitTestVisible = true);

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string minutes }) return;
        _service.AddTimer(TimeSpan.FromMinutes(int.Parse(minutes, CultureInfo.InvariantCulture)));
        Panel.IsOpen = false;
    }

    private void Add_Click(object sender, RoutedEventArgs e) => Add();

    private void EntryBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Add();
        else if (e.Key == Key.Escape) Panel.IsOpen = false;
        else return;
        e.Handled = true;
    }

    /// <summary>Reads the entry again, so a timer starts now rather than when it was typed.</summary>
    private void Add()
    {
        if (Read() is not { } parsed) return;
        _service.Add(parsed);
        Panel.IsOpen = false;
    }

    private ParsedReminder? Read() =>
        ReminderParser.TryParse(EntryBox.Text, DateTime.UtcNow, TimeZoneInfo.Local, _service.Use24Hour, out var parsed) ? parsed : null;

    private void EntryBox_TextChanged(object sender, TextChangedEventArgs e) => ShowPreview();

    /// <summary>Says how the entry was understood before it's added.</summary>
    private void ShowPreview()
    {
        var parsed = Read();
        AddButton.IsEnabled = parsed is not null;
        AddButton.Opacity = parsed is null ? 0.5 : 1;
        PreviewText.Text = parsed is null ? "For example: 25m tea, 1h30m or 3:00 PM call" : Describe(parsed);
        PreviewText.Foreground = (Brush)FindResource(
            parsed is not null ? "AccentBrush" : string.IsNullOrWhiteSpace(EntryBox.Text) ? "SubtleBrush" : "WarnBrush");
    }

    private string Describe(ParsedReminder parsed)
    {
        var due = parsed.DueUtc.ToLocalTime();
        var days = (due.Date - DateTime.Now.Date).Days;
        var day = days switch { 0 => "today", 1 => "tomorrow", _ => due.ToString("ddd", CultureInfo.CurrentCulture) };
        var when = $"{day} at {ClockEntry.FormatTime(due, _service.Use24Hour)}";
        return parsed.IsTimer
            ? $"{parsed.Text}: {FormatLength(parsed.Length)} timer, ends {when}"
            : $"{parsed.Text}: {when}";
    }

    private static string FormatLength(TimeSpan length)
    {
        var parts = new List<string>();
        if ((int)length.TotalHours > 0) parts.Add($"{(int)length.TotalHours} h");
        if (length.Minutes > 0) parts.Add($"{length.Minutes} min");
        if (length.Seconds > 0 || parts.Count == 0) parts.Add($"{length.Seconds} s");
        return string.Join(" ", parts);
    }
}
