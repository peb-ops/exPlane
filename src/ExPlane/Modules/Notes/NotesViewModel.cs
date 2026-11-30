using System.Collections.ObjectModel;
using System.ComponentModel;
using ExPlane.Services;

namespace ExPlane.Modules.Notes;

/// <summary>One note; its text is in notes/&lt;id&gt;.txt, its name and order in settings.json.</summary>
public sealed class NoteTab(string id, string name) : INotifyPropertyChanged
{
    private string _name = name;
    private bool _isActive;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Id => id;

    public string FileName => $"notes/{id}.txt";

    public string Text { get; set; } = "";

    /// <summary>Has changes that aren't in its file yet.</summary>
    public bool IsDirty { get; set; }

    /// <summary>Only tabs with a file go in the settings, so an unsaved note can't leave an empty tab behind.</summary>
    public bool HasFile { get; set; }

    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set
        {
            _isActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }
}

public sealed class NotesViewModel
{
    private const string OldFileName = "notes.txt";

    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly UndoService _undo;

    /// <summary>Never empty.</summary>
    public ObservableCollection<NoteTab> Tabs { get; } = new();

    public NoteTab Active { get; private set; }

    /// <summary>A different tab is active.</summary>
    public event EventHandler? ActiveChanged;

    public NotesViewModel(AppSettings settings, Action save, UndoService undo)
    {
        _settings = settings;
        _save = save;
        _undo = undo;

        foreach (var saved in settings.Notes.Tabs.Where(t => IsValidId(t.Id)).DistinctBy(t => t.Id))
        {
            var tab = new NoteTab(saved.Id, saved.Name) { HasFile = true };
            SetLoadedText(tab, DataStore.LoadText(tab.FileName, restoreIfMissing: true) ?? "");
            Tabs.Add(tab);
        }
        var known = Tabs.Count;

        // Notes the settings don't know about, e.g. after the settings came from an older backup.
        foreach (var file in DataStore.NoteFiles())
        {
            var id = file["notes/".Length..^".txt".Length];
            if (!IsValidId(id) || Tabs.Any(t => t.Id == id)) continue;
            if (DataStore.LoadText(file) is not { } text || string.IsNullOrWhiteSpace(text)) continue;
            var tab = new NoteTab(id, "Recovered note") { HasFile = true };
            SetLoadedText(tab, text);
            Tabs.Add(tab);
        }

        Active = Tabs.FirstOrDefault(t => t.Id == settings.Notes.ActiveTab) ?? Tabs.FirstOrDefault()!;
        if (Active is null)
        {
            // First run with tabs: the single note becomes the first one. notes.txt itself is left as it was.
            Active = new NoteTab(NewId(), "Note 1");
            SetLoadedText(Active, DataStore.LoadText(OldFileName) ?? "");
            Active.IsDirty = true; // it has no file yet
            Tabs.Add(Active);
        }
        Active.IsActive = true;

        Flush();
        if (Tabs.Count != known) Persist();
    }

    /// <summary>Notes from before bullets have square boxes; a converted note is saved again.</summary>
    private static void SetLoadedText(NoteTab tab, string text)
    {
        tab.Text = NoteLists.ReplaceOldBoxes(text);
        tab.IsDirty = tab.Text != text;
    }

    public void Activate(NoteTab tab)
    {
        if (ReferenceEquals(tab, Active)) return;
        SetActive(tab);
        Persist();
    }

    public NoteTab Add()
    {
        var number = 1;
        while (Tabs.Any(t => t.Name == $"Note {number}")) number++;

        var tab = new NoteTab(NewId(), $"Note {number}") { IsDirty = true };
        Tabs.Add(tab);
        SetActive(tab);
        Flush();
        return tab;
    }

    public void Rename(NoteTab tab, string name)
    {
        tab.Name = name;
        Persist();
    }

    public void Move(int from, int to)
    {
        Tabs.Move(from, to);
        Persist();
    }

    /// <summary>Deletes a note (never the last one), with undo.</summary>
    public void Remove(NoteTab tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0 || Tabs.Count == 1) return;

        var wasActive = ReferenceEquals(tab, Active);
        Tabs.RemoveAt(index);
        if (wasActive) SetActive(Tabs[Math.Min(index, Tabs.Count - 1)]);
        Persist();
        DataStore.Delete(tab.FileName);
        tab.HasFile = false;
        tab.IsDirty = true; // so undo writes the file again

        _undo.Offer($"Deleted \"{tab.Name}\"", () =>
        {
            Tabs.Insert(Math.Min(index, Tabs.Count), tab);
            if (wasActive) SetActive(tab);
            Flush();
        });
    }

    /// <summary>Saves every changed note; false if any couldn't be saved (tried again next time).</summary>
    public bool Flush()
    {
        var newFiles = false;
        foreach (var tab in Tabs.Where(t => t.IsDirty))
        {
            if (!DataStore.Write(tab.FileName, tab.Text)) continue;
            tab.IsDirty = false;
            newFiles |= !tab.HasFile;
            tab.HasFile = true;
        }
        if (newFiles) Persist();
        return Tabs.All(t => !t.IsDirty);
    }

    private void SetActive(NoteTab tab)
    {
        Active.IsActive = false;
        Active = tab;
        tab.IsActive = true;
        ActiveChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Persist()
    {
        _settings.Notes.Tabs = Tabs.Where(t => t.HasFile)
            .Select(t => new NoteTabSettings { Id = t.Id, Name = t.Name })
            .ToList();
        _settings.Notes.ActiveTab = Active.Id;
        _save();
    }

    private static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>Ids become file names, so nothing from the settings file may point outside the notes folder.</summary>
    private static bool IsValidId(string id) => id.Length is > 0 and <= 64 && id.All(char.IsAsciiLetterOrDigit);
}
