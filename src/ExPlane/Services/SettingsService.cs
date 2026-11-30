using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExPlane.Services;

public sealed class AppSettings
{
    public bool Topmost { get; set; } = true;
    public string Hotkey { get; set; } = "Ctrl+Alt+T";
    public WindowSettings Window { get; set; } = new();
    public List<ClockSettings> Clocks { get; set; } = new();
    /// <summary>null = follow the Windows time format until the user picks one.</summary>
    public bool? Use24HourClock { get; set; }
    /// <summary>Switch to the lock view after this long without using the plane; 0 = never.</summary>
    public int LockAfterSeconds { get; set; } = 60;
    /// <summary>See-through lock PIN as "salt:hash" (PBKDF2-SHA256, base64); null until one is set.</summary>
    public string? ViewLockPin { get; set; }
    public LauncherSettings Launcher { get; set; } = new();
    public NotesSettings Notes { get; set; } = new();
    /// <summary>Width of the clocks, timers and notes column, as last dragged; null = default.</summary>
    public double? SideWidth { get; set; }
}

/// <summary>The text of each note lives in its own file: notes\&lt;id&gt;.txt in the data folder.</summary>
public sealed class NotesSettings
{
    /// <summary>Id of the tab being shown.</summary>
    public string? ActiveTab { get; set; }
    public List<NoteTabSettings> Tabs { get; set; } = new();
}

public sealed class NoteTabSettings
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class LauncherSettings
{
    public List<LauncherGroupSettings> Groups { get; set; } = new();
}

public sealed class LauncherGroupSettings
{
    public string Name { get; set; } = "";
    public bool Collapsed { get; set; }
    /// <summary>Compact rows instead of icon tiles.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool ShowAsList { get; set; }
    /// <summary>Set for folder-portal groups; their items come from the folder and aren't stored.</summary>
    public string? PortalPath { get; set; }
    public List<LauncherItemSettings> Items { get; set; } = new();
}

public sealed class LauncherItemSettings
{
    public string Label { get; set; } = "";
    public string Target { get; set; } = "";
    public string? Arguments { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool RunAsAdmin { get; set; }
}

public sealed class WindowSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
}

public sealed class ClockSettings
{
    public string TimeZoneId { get; set; } = "";
    public string Label { get; set; } = "";
}

/// <summary>Reads and writes settings.json in the data folder.</summary>
public sealed class SettingsService
{
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public AppSettings Load() => DataStore.Load(FileName, Parse) ?? new AppSettings();

    /// <summary>False if it couldn't be saved.</summary>
    public bool Save(AppSettings settings) => DataStore.Write(FileName, JsonSerializer.Serialize(settings, JsonOptions));

    /// <summary>Throws <see cref="JsonException"/> if damaged, including nulls where the app needs a value.</summary>
    public static AppSettings Parse(string json)
    {
        var s = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        var valid = s is { Hotkey: not null, Window: not null, Clocks: not null, Notes.Tabs: not null, Launcher.Groups: not null }
                    && s.Clocks.All(c => c is { TimeZoneId: not null, Label: not null })
                    && s.Notes.Tabs.All(t => t is { Id: not null, Name: not null })
                    && s.Launcher.Groups.All(g => g is { Name: not null, Items: not null }
                                                  && g.Items.All(i => i is { Target: not null, Label: not null }));
        return valid ? s! : throw new JsonException("A required setting is missing.");
    }
}
