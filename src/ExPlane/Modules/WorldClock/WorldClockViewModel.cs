using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Threading;
using ExPlane.Services;

namespace ExPlane.Modules.WorldClock;

public sealed class WorldClockViewModel : INotifyPropertyChanged
{
    private static readonly TimeSpan CompareStep = TimeSpan.FromMinutes(15);

    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly UndoService _undo;
    private readonly DispatcherTimer _timer;
    private bool _isComparing;
    private DateTime _compareStart; // UTC
    private double _compareSteps;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The system's own timezone, shown large above the list.</summary>
    public ClockEntry Local { get; } = new(null, "Local");

    /// <summary>The user's added timezones.</summary>
    public ObservableCollection<ClockEntry> Entries { get; } = new();

    public WorldClockViewModel(AppSettings settings, Action save, UndoService undo)
    {
        _settings = settings;
        _save = save;
        _undo = undo;

        foreach (var clock in settings.Clocks)
        {
            // Skip ids this machine doesn't know rather than failing startup.
            if (TimeZoneInfo.TryFindSystemTimeZoneById(clock.TimeZoneId, out var zone))
                Entries.Add(CreateEntry(zone, clock.Label));
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();
        _timer.Start();
        Refresh();
    }

    /// <summary>24-hour vs 12-hour times; follows the Windows time format until set.</summary>
    public bool Use24Hour
    {
        get => _settings.Use24HourClock ?? WindowsUses24Hour;
        set
        {
            _settings.Use24HourClock = value;
            _save();
            Refresh();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompareText)));
        }
    }

    // "H" (0-23) in the short time pattern means a 24-hour format, e.g. "HH:mm" vs "h:mm tt".
    private static bool WindowsUses24Hour => CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H');

    /// <summary>All clocks show the slider's time instead of now. Starts at the last quarter hour.</summary>
    public bool IsComparing
    {
        get => _isComparing;
        set
        {
            if (value == _isComparing) return;
            _isComparing = value;
            var now = DateTime.UtcNow;
            _compareStart = now.AddTicks(-(now.Ticks % CompareStep.Ticks));
            _compareSteps = 0;
            Refresh();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    /// <summary>Slider position: 15-minute steps before or after the start, up to 24 hours.</summary>
    public double CompareSteps
    {
        get => _compareSteps;
        set
        {
            _compareSteps = Math.Round(value);
            Refresh();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompareSteps)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CompareText)));
        }
    }

    public string CompareText => $"Comparing: {Local.DayText} {Local.TimeText}";

    private DateTime ShownUtc => _isComparing ? _compareStart + CompareStep * _compareSteps : DateTime.UtcNow;

    public void Move(int from, int to)
    {
        Entries.Move(from, to);
        Persist();
    }

    public void Add(TimeZoneInfo zone, string label)
    {
        var entry = CreateEntry(zone, label);
        entry.Update(ShownUtc, Use24Hour);
        Entries.Add(entry);
        Persist();
    }

    public void Remove(ClockEntry entry)
    {
        var index = Entries.IndexOf(entry);
        if (index < 0) return;

        Entries.RemoveAt(index);
        Persist();
        _undo.Offer($"Removed \"{entry.Label}\"", () =>
        {
            Entries.Insert(Math.Min(index, Entries.Count), entry);
            Refresh();
            Persist();
        });
    }

    private ClockEntry CreateEntry(TimeZoneInfo zone, string label)
    {
        var entry = new ClockEntry(zone, label);
        entry.LabelChanged += (_, _) => Persist();
        return entry;
    }

    private void Refresh()
    {
        var shown = ShownUtc;
        var use24Hour = Use24Hour;
        Local.Update(shown, use24Hour);
        foreach (var entry in Entries) entry.Update(shown, use24Hour);
    }

    private void Persist()
    {
        _settings.Clocks = Entries
            .Select(e => new ClockSettings { TimeZoneId = e.TimeZoneId, Label = e.Label })
            .ToList();
        _save();
    }
}
