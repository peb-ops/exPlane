using System.Windows;

namespace ExPlane.Modules;

/// <summary>A tool hosted on the plane. Add new tools by implementing this and giving them a place in MainWindow.</summary>
public interface IPlaneModule
{
    string Title { get; }
    FrameworkElement View { get; }
}
