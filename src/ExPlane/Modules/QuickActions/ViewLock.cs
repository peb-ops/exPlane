using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using ExPlane.Controls;
using ExPlane.Services;

namespace ExPlane.Modules.QuickActions;

/// <summary>
/// "See-through lock": the screen stays visible but every key, click and wheel is swallowed by low-level hooks
/// (plus a clear click-catching overlay for touch). The cursor still moves, and clicks on the badge get through.
/// Ends on PIN + Enter, or the badge's Unlock button (no check: guards against accidental input, not people).
/// Ctrl+Alt+Del and Win+L are handled by Windows and always get through.
/// </summary>
internal static class ViewLock
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WH_MOUSE_LL = 14;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;

    private const int MaxFailures = 5;
    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan EntryTimeout = TimeSpan.FromSeconds(8);
    private const int Iterations = 100_000;

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    // Held in fields so the GC can't collect the delegates while Windows still calls them.
    private static readonly HookProc KeyCallback = OnKey;
    private static readonly HookProc MouseCallback = OnMouse;
    private static IntPtr _keyHook;
    private static IntPtr _mouseHook;

    // Only releases whose press was swallowed are swallowed, so keys/buttons held when locking never stick.
    private static readonly HashSet<uint> SwallowedKeys = new();
    private static readonly HashSet<int> SwallowedButtons = new();

    private static AppSettings? _settings;
    private static Action? _save;

    private static ViewLockOverlay? _overlay;
    private static ViewLockBadge? _badge;
    private static IntPtr _badgeHwnd;
    private static readonly StringBuilder Entry = new();
    private static int _failures;
    private static DateTime _cooldownUntil;
    private static DispatcherTimer? _entryTimer;

    public static bool IsActive => _keyHook != IntPtr.Zero;

    public static event EventHandler? Changed;

    public static void Configure(AppSettings settings, Action save)
    {
        _settings = settings;
        _save = save;
    }

    /// <summary>Asks for a new PIN (twice) and stores its hash; false if cancelled.</summary>
    public static bool ChangePin(Window? owner)
    {
        if (_settings is null) return false;
        var pin = PinDialog.Ask(owner);
        if (pin is null) return false;
        _settings.ViewLockPin = Hash(pin);
        _save?.Invoke();
        return true;
    }

    public static void Start(Window? owner)
    {
        if (IsActive || _settings is null) return;
        if (_settings.ViewLockPin is null && !ChangePin(owner)) return;

        Entry.Clear();
        _failures = 0;
        _cooldownUntil = DateTime.MinValue;

        _overlay = new ViewLockOverlay();
        _overlay.Show();
        _badge = new ViewLockBadge();
        _badge.UnlockRequested += (_, _) => Stop();
        _badge.Show();
        _badge.ShowIdle();
        _badgeHwnd = new System.Windows.Interop.WindowInteropHelper(_badge).Handle;

        using var module = Process.GetCurrentProcess().MainModule;
        var hMod = GetModuleHandle(module?.ModuleName);
        _keyHook = SetWindowsHookEx(WH_KEYBOARD_LL, KeyCallback, hMod, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, MouseCallback, hMod, 0);
        if (_keyHook == IntPtr.Zero || _mouseHook == IntPtr.Zero)
        {
            Stop();
            MessageBox.Show("Couldn't start the see-through lock (Windows refused the input hooks).", "exPlane",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    private static void Stop()
    {
        if (_keyHook != IntPtr.Zero) UnhookWindowsHookEx(_keyHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
        _keyHook = _mouseHook = IntPtr.Zero;
        SwallowedKeys.Clear();
        SwallowedButtons.Clear();
        Entry.Clear();
        _entryTimer?.Stop();
        _overlay?.Close();
        _badge?.Close();
        _overlay = null;
        _badge = null;
        _badgeHwnd = IntPtr.Zero;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // ---- hooks: decide fast, do the work later on the dispatcher (slow hooks get dropped by Windows) ----

    private static IntPtr OnKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || !IsActive) return CallNextHookEx(_keyHook, nCode, wParam, lParam);

        var vk = (uint)Marshal.ReadInt32(lParam); // KBDLLHOOKSTRUCT.vkCode
        var msg = wParam.ToInt32();
        if (msg is WM_KEYDOWN or WM_SYSKEYDOWN)
        {
            SwallowedKeys.Add(vk);
            Application.Current.Dispatcher.BeginInvoke(() => OnPinKey(vk));
            return 1;
        }
        if (msg is WM_KEYUP or WM_SYSKEYUP && !SwallowedKeys.Remove(vk))
            return CallNextHookEx(_keyHook, nCode, wParam, lParam);
        return 1;
    }

    private static IntPtr OnMouse(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode < 0 || !IsActive) return CallNextHookEx(_mouseHook, nCode, wParam, lParam);

        var msg = wParam.ToInt32();
        switch (msg)
        {
            case 0x0200: // move: the cursor stays free so the badge can be reached
                return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            case 0x0201 or 0x0204 or 0x0207 or 0x020B: // L/R/M/X button down
                if (IsOverBadge(lParam)) return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
                SwallowedButtons.Add(msg);
                return 1;
            case 0x0202 or 0x0205 or 0x0208 or 0x020C: // matching up = down + 1
                return SwallowedButtons.Remove(msg - 1) ? 1 : CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            default: // wheels
                return 1;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    /// <summary>MSLLHOOKSTRUCT.pt (physical pixels) inside the badge window.</summary>
    private static bool IsOverBadge(IntPtr lParam)
    {
        if (_badgeHwnd == IntPtr.Zero || !GetWindowRect(_badgeHwnd, out var r)) return false;
        var x = Marshal.ReadInt32(lParam);
        var y = Marshal.ReadInt32(lParam, 4);
        return x >= r.Left && x < r.Right && y >= r.Top && y < r.Bottom;
    }

    // ---- PIN entry ----

    private static void OnPinKey(uint vk)
    {
        if (!IsActive || _badge is null) return;
        if (DateTime.UtcNow < _cooldownUntil) return;

        if (vk is >= 0x30 and <= 0x39) Append((char)('0' + vk - 0x30));
        else if (vk is >= 0x60 and <= 0x69) Append((char)('0' + vk - 0x60)); // numpad
        else if (vk == 0x08) { if (Entry.Length > 0) Entry.Length--; }      // Backspace
        else if (vk == 0x1B) Entry.Clear();                                  // Esc
        else if (vk == 0x0D) { Submit(); return; }                           // Enter
        else return;

        RestartEntryTimer();
        if (Entry.Length == 0) _badge.ShowIdle(); else _badge.ShowEntry(Entry.Length);
    }

    private static void Append(char c)
    {
        if (Entry.Length < 12) Entry.Append(c);
    }

    private static void Submit()
    {
        if (Entry.Length == 0 || _settings?.ViewLockPin is not { } stored || _badge is null) return;

        var ok = Verify(Entry.ToString(), stored);
        Entry.Clear();
        if (ok)
        {
            Stop();
            return;
        }

        _badge.Shake();
        if (++_failures >= MaxFailures)
        {
            _failures = 0;
            _cooldownUntil = DateTime.UtcNow + Cooldown;
            _badge.ShowMessage($"Too many tries — wait {Cooldown.TotalSeconds:0} s");
            var timer = new DispatcherTimer { Interval = Cooldown };
            timer.Tick += (_, _) => { timer.Stop(); _badge?.ShowIdle(); };
            timer.Start();
        }
        else
        {
            _badge.ShowMessage("Wrong PIN");
            RestartEntryTimer();
        }
    }

    private static void RestartEntryTimer()
    {
        if (_entryTimer is null)
        {
            _entryTimer = new DispatcherTimer { Interval = EntryTimeout };
            _entryTimer.Tick += (_, _) =>
            {
                _entryTimer.Stop();
                Entry.Clear();
                if (DateTime.UtcNow >= _cooldownUntil) _badge?.ShowIdle();
            };
        }
        _entryTimer.Stop();
        _entryTimer.Start();
    }

    // ---- hashing ----

    private static string Hash(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
    }

    private static bool Verify(string pin, string stored)
    {
        var parts = stored.Split(':');
        if (parts.Length != 2) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[0]);
            var expected = Convert.FromBase64String(parts[1]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(pin, salt, Iterations, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
