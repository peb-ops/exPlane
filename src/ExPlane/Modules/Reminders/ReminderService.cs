using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows.Threading;
using ExPlane.Modules.WorldClock;
using ExPlane.Services;

namespace ExPlane.Modules.Reminders;

/// <summary>What's stored in reminders.json. IsDue: it went off and hasn't been dismissed.</summary>
public sealed record ReminderData(string Text, DateTime DueUtc, bool IsTimer, bool IsDue, bool IsMissed);

/// <summary>A running timer, an upcoming reminder, or one that's due.</summary>
public sealed class Reminder(ReminderData data) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ReminderData Data { get; set; } = data;

    public bool IsTimer => Data.IsTimer;

    /// <summary>Its text, or a stand-in while the see-through lock is on.</summary>
    public string Label { get; private set; } = "";

    /// <summary>"24:59", "1:05:00" or "2d 3h".</summary>
    public string TimeLeft { get; private set; } = "";

    /// <summary>"Due Mon 3:00 PM" or "Missed · Mon 3:00 PM".</summary>
    public string Detail { get; private set; } = "";

    public void Refresh(DateTime utcNow, bool hideText, bool use24Hour)
    {
        var due = Data.DueUtc.ToLocalTime();
        Label = hideText ? "Hidden while locked" : Data.Text;
        TimeLeft = FormatLeft(Data.DueUtc - utcNow);
        Detail = $"{(Data.IsMissed ? "Missed ·" : "Due")} {due:ddd} {ClockEntry.FormatTime(due, use24Hour)}";
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private static string FormatLeft(TimeSpan left)
    {
        left = TimeSpan.FromSeconds(Math.Max(0, Math.Ceiling(left.TotalSeconds)));
        return left.TotalDays >= 1 ? $"{left.Days}d {left.Hours}h"
            : left.TotalHours >= 1 ? $"{left.Hours}:{left.Minutes:00}:{left.Seconds:00}"
            : $"{left.Minutes}:{left.Seconds:00}";
    }
}

/// <summary>Keeps, saves and fires timers and reminders. Times are wall-clock, so sleep and restarts don't delay them.</summary>
public sealed class ReminderService
{
    public const string FileName = "reminders.json";

    private static readonly TimeSpan MissedAfter = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SnoozeLength = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SaveRetry = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly UndoService _undo;
    private readonly Func<bool> _hideText;
    private readonly Func<bool> _use24Hour;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _unsaved;
    private DateTime _retrySaveAt;

    /// <summary>Still to come, soonest first.</summary>
    public ObservableCollection<Reminder> Upcoming { get; } = new();

    /// <summary>Went off and not dismissed yet.</summary>
    public ObservableCollection<Reminder> Due { get; } = new();

    /// <summary>Something just went off: notification title and text.</summary>
    public event Action<string, string>? Alert;

    /// <param name="hideText">True while the text mustn't be shown (the see-through lock is on).</param>
    public ReminderService(UndoService undo, Func<bool> hideText, Func<bool> use24Hour)
    {
        _undo = undo;
        _hideText = hideText;
        _use24Hour = use24Hour;

        foreach (var data in DataStore.Load(FileName, Parse) ?? new())
        {
            if (data.IsDue) Due.Add(new Reminder(data));
            else Insert(new Reminder(data));
        }
        RefreshText();
        _timer.Tick += (_, _) => Tick(DateTime.UtcNow);
    }

    public bool Use24Hour => _use24Hour();

    /// <summary>Starts firing; call once something is listening to <see cref="Alert"/>.</summary>
    public void Start()
    {
        Tick(DateTime.UtcNow);
        _timer.Start();
    }

    public void Add(ParsedReminder parsed)
    {
        Insert(new Reminder(new ReminderData(parsed.Text, parsed.DueUtc, parsed.IsTimer, false, false)));
        Changed();
    }

    public void AddTimer(TimeSpan length) => Add(new ParsedReminder(DateTime.UtcNow + length, "Timer", true, length));

    /// <summary>Cancels an upcoming one, with undo. The message leaves out its text, which may have to stay hidden.</summary>
    public void Cancel(Reminder reminder)
    {
        if (!Upcoming.Remove(reminder)) return;
        Changed();
        _undo.Offer(reminder.IsTimer ? "Timer cancelled" : "Reminder cancelled", () =>
        {
            Insert(reminder);
            Changed();
        });
    }

    public void Dismiss(Reminder reminder)
    {
        if (Due.Remove(reminder)) Changed();
    }

    public void Snooze(Reminder reminder)
    {
        if (!Due.Remove(reminder)) return;
        reminder.Data = reminder.Data with { DueUtc = DateTime.UtcNow + SnoozeLength, IsDue = false, IsMissed = false };
        Insert(reminder);
        Changed();
    }

    /// <summary>Moves everything whose time has come to <see cref="Due"/>, with one alert for all of it.</summary>
    public void Tick(DateTime utcNow)
    {
        var fired = Upcoming.Where(r => r.Data.DueUtc <= utcNow).ToList();
        foreach (var reminder in fired)
        {
            Upcoming.Remove(reminder);
            reminder.Data = reminder.Data with { IsDue = true, IsMissed = utcNow - reminder.Data.DueUtc > MissedAfter };
            Due.Add(reminder);
        }

        if (fired.Count > 0) Save();
        else if (_unsaved && utcNow >= _retrySaveAt) Save();
        RefreshText(utcNow);

        if (fired.Count > 0)
        {
            Alert?.Invoke(AlertTitle(fired),
                          _hideText() ? "Unlock to see it." : string.Join(", ", fired.Select(r => r.Data.Text)));
        }
    }

    private static string AlertTitle(List<Reminder> fired)
    {
        var missed = fired.All(r => r.Data.IsMissed);
        if (fired.Count > 1) return missed ? $"{fired.Count} missed reminders" : $"{fired.Count} reminders";
        return (fired[0].IsTimer, missed) switch
        {
            (true, false) => "Timer finished",
            (true, true) => "Missed timer",
            (false, false) => "Reminder",
            (false, true) => "Missed reminder",
        };
    }

    /// <summary>Saves if the last save failed; false if it still can't be saved.</summary>
    public bool Flush()
    {
        if (_unsaved) Save();
        return !_unsaved;
    }

    public void RefreshText() => RefreshText(DateTime.UtcNow);

    private void RefreshText(DateTime utcNow)
    {
        foreach (var reminder in Upcoming.Concat(Due)) reminder.Refresh(utcNow, _hideText(), Use24Hour);
    }

    private void Insert(Reminder reminder)
    {
        var index = Upcoming.Count(r => r.Data.DueUtc <= reminder.Data.DueUtc);
        Upcoming.Insert(index, reminder);
    }

    private void Changed()
    {
        RefreshText();
        Save();
    }

    private void Save()
    {
        var all = Upcoming.Concat(Due).Select(r => r.Data).ToList();
        _unsaved = !DataStore.Write(FileName, JsonSerializer.Serialize(all, JsonOptions));
        _retrySaveAt = DateTime.UtcNow + SaveRetry;
    }

    /// <summary>Throws <see cref="JsonException"/> if damaged.</summary>
    public static List<ReminderData> Parse(string json)
    {
        var list = JsonSerializer.Deserialize<List<ReminderData>>(json, JsonOptions);
        if (list is null || list.Any(r => r?.Text is null)) throw new JsonException("A reminder is incomplete.");
        return list.Select(r => r with
        {
            DueUtc = r.DueUtc.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(r.DueUtc, DateTimeKind.Utc)
                : r.DueUtc.ToUniversalTime(),
        }).ToList();
    }
}
