using System.Collections.ObjectModel;
using System.Globalization;
using ExPlane.Services;

namespace ExPlane.Modules.Launcher;

/// <summary>A search match and the group it's in.</summary>
public sealed record SearchResult(LauncherItem Item, string GroupName);

public sealed class LauncherViewModel
{
    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly UndoService _undo;

    public ObservableCollection<LauncherGroup> Groups { get; } = new();

    /// <summary>Items or groups changed, so search results may be out of date.</summary>
    public event EventHandler? Changed;

    public LauncherViewModel(AppSettings settings, Action save, UndoService undo)
    {
        _settings = settings;
        _save = save;
        _undo = undo;

        foreach (var saved in settings.Launcher.Groups) Groups.Add(CreateGroup(saved));

        // Something to drop onto on first run.
        if (Groups.Count == 0) Groups.Add(CreateGroup(new() { Name = "Apps" }));
    }

    private LauncherGroup CreateGroup(LauncherGroupSettings saved)
    {
        var group = new LauncherGroup(saved.Name, saved.Collapsed, saved.PortalPath, Persist, saved.ShowAsList);
        if (!group.IsPortal)
        {
            foreach (var item in saved.Items)
                group.Items.Add(new LauncherItem(item.Target, item.Label, item.Arguments) { RunAsAdmin = item.RunAsAdmin });
        }
        group.PortalReloaded += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
        return group;
    }

    public void AddGroup()
    {
        Groups.Add(CreateGroup(new() { Name = "New group" }));
        Persist();
    }

    public void AddPortalGroup(string folder)
    {
        Groups.Add(CreateGroup(new() { Name = LauncherItem.DefaultLabel(folder), PortalPath = folder }));
        Persist();
    }

    public void RemoveGroup(LauncherGroup group)
    {
        var index = Groups.IndexOf(group);
        if (index < 0) return;

        // A removed portal stops watching its folder, so undo builds the group again instead of reusing it.
        var saved = group.ToSettings();
        Groups.RemoveAt(index);
        group.Dispose();
        Persist();
        _undo.Offer($"Deleted \"{saved.Name}\"", () =>
        {
            Groups.Insert(Math.Min(index, Groups.Count), CreateGroup(saved));
            Persist();
        });
    }

    public void MoveGroup(LauncherGroup group, int delta)
    {
        var from = Groups.IndexOf(group);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= Groups.Count) return;
        Groups.Move(from, to);
        Persist();
    }

    /// <summary>Adds dropped files/folders at <paramref name="index"/> (-1 = end).</summary>
    public void AddPaths(LauncherGroup group, IEnumerable<string> paths, int index)
    {
        foreach (var path in paths)
        {
            Insert(group, new LauncherItem(path, LauncherItem.DefaultLabel(path)), index);
            if (index >= 0) index++;
        }
        Persist();
    }

    /// <summary>Adds a link dragged from a browser, labelled with the page title when there is one.</summary>
    public void AddLink(LauncherGroup group, string url, string? title, int index)
    {
        var label = string.IsNullOrWhiteSpace(title) ? LauncherItem.DefaultLabel(url) : title.Trim();
        Insert(group, new LauncherItem(url, label), index);
        Persist();
    }

    private static void Insert(LauncherGroup group, LauncherItem item, int index)
    {
        if (index < 0 || index >= group.Items.Count) group.Items.Add(item);
        else group.Items.Insert(index, item);
    }

    public void AddItem(LauncherGroup group, LauncherItem item)
    {
        group.Items.Add(item);
        Persist();
    }

    public void RemoveItem(LauncherItem item)
    {
        if (GroupOf(item) is not { } group) return;

        var index = group.Items.IndexOf(item);
        group.Items.RemoveAt(index);
        Persist();
        // The group is still there: deleting it would have replaced this offer.
        _undo.Offer($"Removed \"{item.Label}\"", () =>
        {
            Insert(group, item, index);
            Persist();
        });
    }

    /// <summary>Moves an item within or between groups, inserting before <paramref name="index"/> (-1 = end).</summary>
    public void MoveItem(LauncherItem item, LauncherGroup target, int index)
    {
        var source = GroupOf(item);
        if (source is null || target.IsPortal) return;

        var from = source.Items.IndexOf(item);
        source.Items.RemoveAt(from);
        if (ReferenceEquals(source, target) && index > from) index--;
        if (index < 0 || index > target.Items.Count) index = target.Items.Count;
        target.Items.Insert(index, item);
        Persist();
    }

    /// <summary>
    /// Items in any group (rolled-up ones too) that contain every word of the query, ignoring case and accents.
    /// Best first: name starts with it, a word in the name does, name contains it, then path or web address.
    /// </summary>
    public IReadOnlyList<SearchResult> Search(string query)
    {
        query = query.Trim();
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return Array.Empty<SearchResult>();

        return (from g in Groups
                from item in g.Items
                let rank = Rank(item, query, words)
                where rank >= 0
                orderby rank // stable: equal matches keep the plane's order
                select new SearchResult(item, g.Name)).ToList();
    }

    private static int Rank(LauncherItem item, string query, string[] words)
    {
        if (words.All(w => IndexOf(item.Label, w) >= 0))
        {
            var at = IndexOf(item.Label, query);
            return at == 0 ? 0
                : at > 0 && !char.IsLetterOrDigit(item.Label[at - 1]) ? 1
                : 2;
        }
        return words.All(w => IndexOf(item.Label, w) >= 0 || IndexOf(item.Target, w) >= 0) ? 3 : -1;
    }

    private static int IndexOf(string text, string value) =>
        CultureInfo.CurrentCulture.CompareInfo.IndexOf(text, value, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    public LauncherGroup? GroupOf(LauncherItem item) => Groups.FirstOrDefault(g => g.Items.Contains(item));

    public void Persist()
    {
        _settings.Launcher.Groups = Groups.Select(g => g.ToSettings()).ToList();
        _save();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
