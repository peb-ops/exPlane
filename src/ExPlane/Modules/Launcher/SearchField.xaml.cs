using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ExPlane.Modules.Launcher;

/// <summary>The launcher's search box, shown in the top bar. LauncherView does the searching.</summary>
public partial class SearchField : UserControl
{
    public SearchField() => InitializeComponent();

    private void Box_TextChanged(object sender, TextChangedEventArgs e)
    {
        var empty = Box.Text.Length == 0;
        Hint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Clicking the icon or the edge works like clicking the text.</summary>
    private void Frame_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        Box.Focus();
        e.Handled = true;
    }
}
