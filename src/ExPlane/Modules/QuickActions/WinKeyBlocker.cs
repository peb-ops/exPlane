using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ExPlane.Modules.QuickActions;

/// <summary>
/// Swallows both Windows keys (and so every Win+… shortcut) through a low-level keyboard hook while enabled.
/// Win+L and Ctrl+Alt+Del are handled by Windows itself and keep working. Not persisted: off on every start.
/// </summary>
internal static class WinKeyBlocker
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const uint VK_LWIN = 0x5B;
    private const uint VK_RWIN = 0x5C;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    // Held in a field so the GC can't collect the delegate while Windows still calls it.
    private static readonly HookProc Callback = OnKey;
    private static IntPtr _hook;

    // Keys whose press was swallowed; only their release is swallowed too. A Win key already held when
    // blocking starts still gets its release through, so Windows never thinks it is stuck down.
    private static readonly HashSet<uint> Swallowed = new();

    public static bool IsEnabled => _hook != IntPtr.Zero;

    public static event EventHandler? Changed;

    /// <summary>Installs or removes the hook; false if Windows refused to install it.</summary>
    public static bool Set(bool enabled)
    {
        if (enabled == IsEnabled) return true;
        if (enabled)
        {
            using var module = Process.GetCurrentProcess().MainModule;
            _hook = SetWindowsHookEx(WH_KEYBOARD_LL, Callback, GetModuleHandle(module?.ModuleName), 0);
            if (!IsEnabled) return false;
        }
        else
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
            Swallowed.Clear();
        }
        Changed?.Invoke(null, EventArgs.Empty);
        return true;
    }

    private static IntPtr OnKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var vk = (uint)Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode
            if (vk is VK_LWIN or VK_RWIN)
            {
                var msg = wParam.ToInt32();
                if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    Swallowed.Add(vk);
                    return 1;
                }
                if (Swallowed.Remove(vk)) return 1;
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }
}
