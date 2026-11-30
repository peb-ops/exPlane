using System.Windows;
using ExPlane.Services;

namespace ExPlane.Modules.Launcher;

public sealed class LauncherModule(AppSettings settings, Action save, UndoService undo) : IPlaneModule
{
    public string Title => "Launcher";

    private readonly LauncherView _view = new(new LauncherViewModel(settings, save, undo), new SearchField());

    public FrameworkElement View => _view;

    /// <summary>Goes in the top bar.</summary>
    public FrameworkElement SearchField => _view.SearchField;

    /// <summary>There's something in the search box, so its results need to be visible.</summary>
    public event EventHandler? Searching
    {
        add => _view.Searching += value;
        remove => _view.Searching -= value;
    }

    /// <summary>Only a narrow strip of icons, while the notes are expanded.</summary>
    public bool IsCompact
    {
        get => _view.IsCompact;
        set => _view.IsCompact = value;
    }

    /// <summary>Moves to the search box, adding <paramref name="text"/> to what's in it.</summary>
    public void StartSearch(string text) => _view.StartSearch(text);

    /// <summary>Clears and leaves the search box; false if it was empty and not in use.</summary>
    public bool CloseSearch() => _view.CloseSearch();
}
