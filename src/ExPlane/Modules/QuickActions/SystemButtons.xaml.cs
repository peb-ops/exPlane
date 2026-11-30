using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;

namespace ExPlane.Modules.QuickActions;

public partial class SystemButtons : UserControl
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    public SystemButtons()
    {
        InitializeComponent();
        // Every copy (strip and lock view) follows the one shared blocker. Both live as long as the app.
        WinKeyBlocker.Changed += (_, _) => ShowWinKeyState();
    }

    private void ShowWinKeyState()
    {
        WinKeyToggle.IsChecked = WinKeyBlocker.IsEnabled;
        WinKeyToggle.Content = WinKeyBlocker.IsEnabled ? "Win key off" : "Win key on";
        WinKeyToggle.ToolTip = WinKeyBlocker.IsEnabled ? "Windows key disabled — click to enable" : "Disable Windows key";
    }

    private void WinKey_Click(object sender, RoutedEventArgs e)
    {
        if (!WinKeyBlocker.Set(WinKeyToggle.IsChecked == true))
            MessageBox.Show("Couldn't disable the Windows key.", "exPlane", MessageBoxButton.OK, MessageBoxImage.Warning);
        ShowWinKeyState();
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => LockWorkStation();

    private void ViewLock_Click(object sender, RoutedEventArgs e) => ViewLock.Start(Window.GetWindow(this));
}
