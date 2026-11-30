using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace ExPlane.Modules.QuickActions;

/// <summary>
/// Near-invisible topmost window over the whole virtual screen. The hooks already stop mouse and keys;
/// this catches touch/pen taps so they can't reach the apps underneath.
/// </summary>
internal sealed class ViewLockOverlay : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOACTIVATE = 0x10;
    private const uint SWP_SHOWWINDOW = 0x40;

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    public ViewLockOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        // Alpha 1, not 0: fully transparent pixels let clicks fall through.
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        Left = Top = 0;
        Width = Height = 1;
        SourceInitialized += (_, _) => CoverVirtualScreen();
    }

    /// <summary>Keeps a lock window out of Alt+Tab and from ever taking focus.</summary>
    internal static void MakeToolWindow(IntPtr hwnd) =>
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);

    /// <summary>Sized in physical pixels so mixed-DPI monitor setups are covered exactly.</summary>
    private void CoverVirtualScreen()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        MakeToolWindow(hwnd);
        SetWindowPos(hwnd, HWND_TOPMOST,
                     GetSystemMetrics(76), GetSystemMetrics(77),  // SM_XVIRTUALSCREEN, SM_YVIRTUALSCREEN
                     GetSystemMetrics(78), GetSystemMetrics(79),  // SM_CXVIRTUALSCREEN, SM_CYVIRTUALSCREEN
                     SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }
}
