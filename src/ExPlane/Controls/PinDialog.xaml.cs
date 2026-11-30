using System.Windows;
using ExPlane.Services;

namespace ExPlane.Controls;

/// <summary>Asks for a numeric PIN twice (masked) for the see-through lock.</summary>
public partial class PinDialog : Window
{
    private PinDialog()
    {
        InitializeComponent();
        WindowCorners.Round(this);
    }

    /// <returns>The PIN, or null if cancelled.</returns>
    public static string? Ask(Window? owner)
    {
        var dialog = new PinDialog();
        if (owner is { IsVisible: true }) dialog.Owner = owner;
        else dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true ? dialog.PinBox.Password : null;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var pin = PinBox.Password;
        string? error = null;
        if (pin.Length is < 4 or > 12 || !pin.All(char.IsAsciiDigit)) error = "Use 4–12 digits (0–9).";
        else if (pin != ConfirmBox.Password) error = "The two PINs don't match.";

        if (error is null)
        {
            DialogResult = true;
            return;
        }
        ErrorText.Text = error;
        ErrorText.Visibility = Visibility.Visible;
        PinBox.Focus();
        PinBox.SelectAll();
    }
}
