using System.Windows;
using ExPlane.Services;

namespace ExPlane.Modules.Notes;

/// <summary>Notes card, one note per tab.</summary>
public sealed class NotesModule : IPlaneModule
{
    private readonly NotesView _view;

    public NotesModule(AppSettings settings, Action save, UndoService undo) =>
        _view = new NotesView(new NotesViewModel(settings, save, undo));

    public string Title => "Notes";

    public FrameworkElement View => _view;

    /// <summary>The user asked to expand the notes, or to close them again.</summary>
    public event EventHandler? ExpandToggled
    {
        add => _view.ExpandToggled += value;
        remove => _view.ExpandToggled -= value;
    }

    /// <inheritdoc cref="NotesView.SetLayout"/>
    public void SetLayout(bool full, bool canExpand) => _view.SetLayout(full, canExpand);

    /// <summary>The note being shown, and a few words about what's in it.</summary>
    public (string Name, string Summary) Current => _view.Current;

    /// <summary>Saves unsaved typing now; false if that failed.</summary>
    public bool Flush() => _view.Flush();
}
