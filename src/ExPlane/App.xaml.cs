using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows;
using ExPlane.Modules.Reminders;
using ExPlane.Services;

namespace ExPlane;

public partial class App : Application
{
    private const string ShowSignalName = "exPlane.ShowSignal";
    private const string ExitSignalName = "exPlane.ExitSignal";

    private EventWaitHandle? _showSignal;
    private EventWaitHandle? _exitSignal;
    private SettingsService _settingsService = null!;
    private AppSettings _settings = null!;
    private TopmostService _topmost = null!;
    private MainWindow? _main; // null until the data has loaded
    private TrayService? _tray;
    private HotkeyService? _hotkey;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // "exPlane.exe --exit" asks a running instance to quit cleanly (used by terminate.bat).
        if (e.Args.Contains("--exit", StringComparer.OrdinalIgnoreCase))
        {
            if (EventWaitHandle.TryOpenExisting(ExitSignalName, out var exitSignal))
            {
                exitSignal.Set();
                exitSignal.Dispose();
            }
            Shutdown();
            return;
        }

        // "--after <process id>": restarted after restoring a backup, so wait for the old instance to finish.
        var after = Array.IndexOf(e.Args, "--after");
        if (after >= 0 && after + 1 < e.Args.Length && int.TryParse(e.Args[after + 1], out var oldId)) WaitForExit(oldId);

        // Single instance: a second launch just asks the running one to show itself.
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowSignalName, out var createdNew);
        if (!createdNew)
        {
            _showSignal.Set();
            Shutdown();
            return;
        }
        ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) => Dispatcher.InvokeAsync(ShowMain), null, Timeout.Infinite, false);
        _exitSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ExitSignalName);
        ThreadPool.RegisterWaitForSingleObject(_exitSignal, (_, _) => Dispatcher.InvokeAsync(ExitApp), null, Timeout.Infinite, true);

        // A bug in one feature (e.g. a dialog) shouldn't take the whole plane down.
        DispatcherUnhandledException += (_, args) =>
        {
            LogError(args.Exception);
            MessageBox.Show($"Something went wrong:\n\n{args.Exception.Message}\n\nDetails were written to {ErrorLogPath}.",
                            "exPlane", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        _settingsService = new SettingsService();
        DataStore.RegisterFormat(SettingsService.FileName, json => SettingsService.Parse(json));
        DataStore.RegisterFormat(ReminderService.FileName, json => ReminderService.Parse(json));
        MainWindow main;
        try
        {
            DataStore.CheckReadable();
            _settings = _settingsService.Load();
            _topmost = new TopmostService(_settings.Topmost);
            main = new MainWindow(_settings, () => _settingsService.Save(_settings), _topmost);
        }
        catch (DataUnavailableException ex)
        {
            // Carrying on with defaults would overwrite the real data on the next save.
            MessageBox.Show($"exPlane can't read its data, so it will close without changing anything:\n\n{ex.Message}\n\n"
                            + "Another program may be using the file. Try starting exPlane again in a moment.",
                            "exPlane", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        _main = main;
        main.ExitRequested += (_, _) => ExitApp();
        main.RestoreRequested += RestoreBackup;

        _tray = new TrayService(_topmost.IsPinned, _settings.Hotkey);
        _tray.ShowHideRequested += (_, _) => { if (main.IsShowing) main.HideToTray(); else ShowMain(); };
        _tray.TogglePinRequested += (_, _) => _topmost.Toggle();
        _tray.ToggleStartupRequested += (_, _) =>
        {
            if (!StartupService.Set(!StartupService.IsEnabled, out var error))
                _tray.ShowBalloon("exPlane", $"Couldn't change the startup setting: {error}");
        };
        _tray.NotificationClicked += (_, _) => ShowMain();
        main.Reminders.Alert += (title, text) =>
        {
            SystemSounds.Exclamation.Play(); // Do Not Disturb silences the notification, but a timer should still be heard
            _tray.ShowReminder(title, text);
        };
        DataStore.Problem += message => _tray.ShowBalloon("exPlane", message);
        StartupService.Refresh();
        _tray.ExitRequested += (_, _) => ExitApp();

        _topmost.Changed += (_, _) =>
        {
            _tray.SetPinned(_topmost.IsPinned);
            _settings.Topmost = _topmost.IsPinned;
            _settingsService.Save(_settings);
        };

        _hotkey = new HotkeyService();
        _hotkey.Pressed += (_, _) => OnHotkey();
        if (!_hotkey.Register(main, _settings.Hotkey))
            _tray.ShowBalloon("exPlane", $"Couldn't register hotkey {_settings.Hotkey}. Use the pin button or tray menu instead.");

        ShowMain();
        main.Reminders.Start();
        if (DataStore.Notices.Count > 0)
        {
            Dispatcher.InvokeAsync(() => MessageBox.Show(main, string.Join("\n\n", DataStore.Notices), "exPlane",
                                                         MessageBoxButton.OK, MessageBoxImage.Information));
        }
    }

    private static void WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            process.WaitForExit(10_000);
        }
        catch (ArgumentException)
        {
            // Already gone.
        }
    }

    private static string ErrorLogPath => Path.Combine(DataStore.Folder, "error.log");

    private static void LogError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ErrorLogPath)!);
            File.AppendAllText(ErrorLogPath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception logEx) when (logEx is IOException or UnauthorizedAccessException)
        {
            // Logging must never cause a second failure.
        }
    }

    private void OnHotkey()
    {
        // From hidden or minimized, the hotkey brings the plane back pinned; otherwise it toggles.
        if (_main is { IsShowing: false })
        {
            ShowMain();
            _topmost.Set(true);
        }
        else
        {
            _topmost.Toggle();
        }
    }

    private void ShowMain() => _main?.ShowPlane();

    private void ExitApp()
    {
        SaveState();
        Shutdown();
    }

    /// <summary>Does nothing until the data has loaded, so defaults can never be saved over it.</summary>
    private void SaveState()
    {
        if (_main is null) return;
        _main.PrepareForExit();
        _settingsService.Save(_settings);
    }

    private void RestoreBackup(Backup backup)
    {
        try
        {
            // Include the latest typing in the copy of the current data.
            if (!_main!.Flush() || !_settingsService.Save(_settings))
                throw new IOException("Your latest changes couldn't be saved first, so nothing was restored.");
            DataStore.Restore(backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            MessageBox.Show(_main!, $"Couldn't restore the backup.\n\n{ex.Message}", "exPlane",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!)
            {
                ArgumentList = { "--after", Environment.ProcessId.ToString() },
            })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            MessageBox.Show(_main!, $"The backup was restored, but exPlane couldn't restart itself. Please start it again.\n\n{ex.Message}",
                            "exPlane", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        ExitApp();
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        SaveState();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _hotkey?.Dispose();
        _tray?.Dispose();
        _showSignal?.Dispose();
        _exitSignal?.Dispose();
        base.OnExit(e);
    }
}
