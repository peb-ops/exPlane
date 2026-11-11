using System.Windows;
using ExPlane.Services;

namespace ExPlane.Modules.Notes;

/// <summary>Collapsible scratchpad between the launcher and the clock footer.</summary>
public sealed class NotesModule : IPlaneModule
{
    public NotesModule(AppSettings settings, Action save) => View = new NotesView(settings, save);

    public string Title => "Notes";

    public bool FillsSpace => false;

    public FrameworkElement View { get; }
}
