using System.Windows;
using System.Windows.Input;

namespace ExPlane.Services;

public static class KeyboardFocus
{
    /// <summary>
    /// Moves the keyboard from a text box to its window, so typing searches. Focusing the window alone isn't enough:
    /// it hands the keyboard straight back to the element it remembers.
    /// </summary>
    public static void MoveToWindow(DependencyObject element)
    {
        if (Window.GetWindow(element) is not { } window) return;
        FocusManager.SetFocusedElement(window, null);
        if (window.IsActive) window.Focus(); // never reach for the keyboard while another app is in use
    }
}
