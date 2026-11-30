using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using ExPlane.Controls;
using ExPlane.Modules;
using ExPlane.Modules.Launcher;
using ExPlane.Modules.Notes;
using ExPlane.Modules.QuickActions;
using ExPlane.Modules.Reminders;
using ExPlane.Modules.WorldClock;
using ExPlane.Services;

namespace ExPlane;

public partial class MainWindow : Window
{
    private const double ScreenMargin = 24;
    private const double NarrowBelow = 480;
    private const double Gap = 12;
    private const double CompactLauncherWidth = 72;
    private const double MinLauncherWidth = 230;
    private const double DefaultSideWidth = 212;
    private const double MinSideWidth = 190;
    private const double MinNotesHeight = 180;

    private enum Section { Launcher, Clocks, Timers, Notes }

    private static readonly TimeSpan FadeDuration = TimeSpan.FromMilliseconds(200);

    private readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private DateTime _lastActivity = DateTime.UtcNow;
    private bool _isLocked;

    private readonly DispatcherTimer _summaryTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Section _section = Section.Launcher; // the one shown while narrow
    private bool _notesExpanded;                 // while wide
    private bool _isNarrow;

    private readonly AppSettings _settings;
    private readonly Action _save;
    private readonly TopmostService _topmost;
    private readonly UndoService _undo = new();
    private readonly LauncherModule _launcher;
    private readonly NotesModule _notes;
    private readonly WorldClockModule _clocks;
    private bool _allowClose;

    /// <summary>On screen: neither hidden to the tray nor minimized to the taskbar.</summary>
    public bool IsShowing => IsVisible && WindowState != WindowState.Minimized;

    /// <summary>"Exit exPlane" in the ⋯ menu; the app decides how to shut down.</summary>
    public event EventHandler? ExitRequested;

    /// <summary>A backup was picked in the ⋯ menu; the app restores it and restarts.</summary>
    public event Action<Backup>? RestoreRequested;

    public ReminderService Reminders { get; }

    public MainWindow(AppSettings settings, Action save, TopmostService topmost)
    {
        InitializeComponent();
        WindowCorners.Round(this);
        _settings = settings;
        _save = save;
        _topmost = topmost;
        ViewLock.Configure(settings, save);

        _launcher = new LauncherModule(settings, save, _undo);
        _clocks = new WorldClockModule(settings, save, _undo);
        _notes = new NotesModule(settings, save, _undo);
        Reminders = new ReminderService(_undo, () => ViewLock.IsActive, () => _clocks.Use24Hour);
        ViewLock.Changed += (_, _) => Reminders.RefreshText();
        AlertsHost.Content = new ReminderAlerts(Reminders);
        SearchHost.Content = _launcher.SearchField;
        LauncherCard.Child = _launcher.View;
        ClocksCard.Child = _clocks.View;
        TimersCard.Child = new RemindersCard(Reminders);
        NotesCard.Child = _notes.View;
        FooterHost.Content = new QuickActionsModule().View;

        // The search box is in the top bar, so it can be used while the launcher is hidden or the plane is locked.
        _launcher.Searching += (_, _) =>
        {
            SetLocked(false, animate: true);
            NoteActivity();
            ShowLauncher();
        };
        _notes.ExpandToggled += (_, _) =>
        {
            _notesExpanded = !_notesExpanded;
            if (_notesExpanded) _launcher.CloseSearch(); // its results wouldn't be visible
            ApplyLayout();
        };
        _summaryTimer.Tick += (_, _) => ShowSummaries();
        _summaryTimer.Start();
        _clocks.LockView.Actions = new SystemButtons();
        LockLayer.Child = _clocks.LockView;

        ApplyBounds(settings.Window);
        ApplyPinned();
        _topmost.Changed += (_, _) => ApplyPinned();

        _undo.Changed += (_, _) =>
        {
            UndoText.Text = _undo.Message ?? "";
            UndoBar.Visibility = _undo.Message is null ? Visibility.Collapsed : Visibility.Visible;
        };

        // Anything done to the plane counts as use and postpones the lock view.
        PreviewMouseMove += (_, _) => NoteActivity();
        PreviewMouseDown += (_, _) => NoteActivity();
        PreviewMouseWheel += (_, _) => NoteActivity();
        PreviewKeyDown += (_, _) => NoteActivity();
        PreviewDragOver += (_, _) => NoteActivity();
        IsVisibleChanged += (_, _) =>
        {
            // Coming back from the tray / hotkey always shows the main view.
            if (!IsVisible) return;
            SetLocked(false, animate: false);
            NoteActivity();
        };
        _idleTimer.Tick += (_, _) => CheckIdle();
        _idleTimer.Start();
    }

    private void NoteActivity() => _lastActivity = DateTime.UtcNow;

    private void CheckIdle()
    {
        if (_isLocked || !IsShowing || _settings.LockAfterSeconds <= 0) return;

        // The pointer resting on the plane, an open dialog/menu, or a rename in progress all mean "in use".
        var busy = IsMouseOver
                   || OwnedWindows.Count > 0
                   || PopupTracker.AnyOpen()
                   || (Keyboard.FocusedElement is TextBox box && IsAncestorOf(box));
        if (busy)
        {
            NoteActivity();
            return;
        }

        if (DateTime.UtcNow - _lastActivity >= TimeSpan.FromSeconds(_settings.LockAfterSeconds))
            SetLocked(true, animate: true);
    }

    /// <summary>Cross-fades between the main view and the lock view.</summary>
    private void SetLocked(bool locked, bool animate)
    {
        if (locked == _isLocked) return;
        _isLocked = locked;
        var duration = animate ? FadeDuration : TimeSpan.Zero;

        if (locked)
        {
            _clocks.EndComparison(); // the lock view always shows the real time
            KeyboardFocus.MoveToWindow(this); // typing must not reach a hidden note
            LockLayer.Visibility = Visibility.Visible;
            Fade(LockLayer, 1, duration);
            Fade(ModuleHost, 0, duration, () =>
            {
                if (_isLocked) ModuleHost.Visibility = Visibility.Hidden; // no clicks reach the launcher behind
            });
        }
        else
        {
            ModuleHost.Visibility = Visibility.Visible;
            Fade(ModuleHost, 1, duration);
            Fade(LockLayer, 0, duration, () =>
            {
                if (!_isLocked) LockLayer.Visibility = Visibility.Collapsed;
            });
        }
    }

    private static void Fade(UIElement element, double to, TimeSpan duration, Action? completed = null)
    {
        if (duration == TimeSpan.Zero)
        {
            element.BeginAnimation(OpacityProperty, null);
            element.Opacity = to;
            completed?.Invoke();
            return;
        }

        var animation = new DoubleAnimation(to, duration) { EasingFunction = new QuadraticEase() };
        if (completed is not null) animation.Completed += (_, _) => completed();
        element.BeginAnimation(OpacityProperty, animation);
    }

    private void LockLayer_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_isLocked) return;
        SetLocked(false, animate: true);
        NoteActivity();
        e.Handled = true; // the unlocking click must not also act on the launcher
    }

    /// <summary>Brings the plane back from the tray or the taskbar.</summary>
    public void ShowPlane()
    {
        var wasShowing = IsShowing;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Show();
        Activate();
        if (!wasShowing) KeyboardFocus.MoveToWindow(this); // ready for type-to-search, whatever had the keyboard before
    }

    public void HideToTray()
    {
        SetLocked(false, animate: false);
        CaptureBounds();
        _save();
        Hide();
    }

    /// <summary>Saves unsaved typing now; false if that failed.</summary>
    public bool Flush() => _notes.Flush() & Reminders.Flush(); // & so both always save

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Keyboard.Modifiers != ModifierKeys.Control || IsInMenu) return;

        if (e.Key == Key.F)
        {
            StartSearch("");
            e.Handled = true;
        }
        // In a text box Ctrl+Z undoes typing as usual.
        else if (e.Key == Key.Z && !IsTyping)
        {
            e.Handled = _undo.Undo();
        }
    }

    /// <summary>Esc that nothing else wanted closes the search, or else the time comparison, or else the open section.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape && !IsInMenu)
            e.Handled = _launcher.CloseSearch() || _clocks.EndComparison() || ShowLauncher();
    }

    /// <summary>Typing anywhere but in a text box searches the launcher, from the idle lock view too.</summary>
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (IsTyping || IsInMenu || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        StartSearch(e.Text);
        e.Handled = true;
    }

    private void StartSearch(string text)
    {
        SetLocked(false, animate: true);
        NoteActivity();
        _launcher.StartSearch(text);
    }

    private static bool IsInMenu => Keyboard.FocusedElement is MenuItem or System.Windows.Controls.ContextMenu;

    private static bool IsTyping => Keyboard.FocusedElement is TextBoxBase or PasswordBox;

    public void PrepareForExit()
    {
        CaptureBounds();
        Flush();
        _allowClose = true;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose)
        {
            e.Cancel = true;
            HideToTray();
        }
        base.OnClosing(e);
    }

    protected override void OnStateChanged(EventArgs e)
    {
        // No maximize (caption double-click).
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;

        // Minimizing and restoring both reset to the main view, like hiding to the tray does.
        SetLocked(false, animate: false);
        NoteActivity();
        base.OnStateChanged(e);
    }

    // ---- Layout ----

    private void ModuleHost_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyLayout();

    /// <summary>Puts the launcher back to normal; false if it already was.</summary>
    private bool ShowLauncher()
    {
        if (_isNarrow ? _section == Section.Launcher : !_notesExpanded) return false;
        _section = Section.Launcher;
        _notesExpanded = false;
        ApplyLayout();
        return true;
    }

    /// <summary>
    /// Wide: the launcher beside the clocks, timers and notes (or just its icons, while the notes are expanded).
    /// Narrow: one section at a time, with a summary of the others below it.
    /// </summary>
    private void ApplyLayout()
    {
        var width = ModuleHost.ActualWidth;
        if (width <= 0) return;

        _isNarrow = width < NarrowBelow;
        var expanded = !_isNarrow && _notesExpanded;
        var launcherOnly = _isNarrow && _section == Section.Launcher;
        var sideOnly = _isNarrow && !launcherOnly;
        bool Shows(Section section) => _isNarrow ? _section == section : !expanded;

        Show(BackButton, sideOnly);
        Show(SummaryRow, _isNarrow);
        Show(LauncherCard, !sideOnly);
        Show(SideScroll, !launcherOnly);
        Show(Splitter, !_isNarrow && !expanded);
        Show(ClocksCard, Shows(Section.Clocks));
        Show(TimersCard, Shows(Section.Timers));
        Show(NotesCard, !_isNarrow || _section == Section.Notes);

        var star = new GridLength(1, GridUnitType.Star);
        var none = new GridLength(0);
        LauncherColumn.Width = sideOnly ? none : expanded ? new GridLength(CompactLauncherWidth) : star;
        GapColumn.Width = _isNarrow ? none : new GridLength(Gap);
        SideColumn.Width = launcherOnly ? none
            : sideOnly || expanded ? star
            : new GridLength(LimitSideWidth(_settings.SideWidth ?? DefaultSideWidth));

        _launcher.IsCompact = expanded;
        LauncherCard.Padding = expanded ? new Thickness(12, 12, 12, 4) : new Thickness(12, 4, 8, 8);
        _notes.SetLayout(full: expanded || _isNarrow, canExpand: !_isNarrow);

        // A comparison that can't be seen would be easy to forget, so leaving the clocks ends it.
        if (!Shows(Section.Clocks)) _clocks.EndComparison();

        ShowSummaries();
        UpdateSideHeight();
    }

    private static void Show(UIElement element, bool visible) =>
        element.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    private void SideCard_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateSideHeight();

    /// <summary>The notes fill the rest of the column but keep a usable height; beyond that the column scrolls.</summary>
    private void UpdateSideHeight()
    {
        var others = new[] { ClocksCard, TimersCard }
            .Where(card => card.Visibility == Visibility.Visible)
            .Sum(card => card.ActualHeight + card.Margin.Bottom);
        SideGrid.Height = NotesCard.Visibility != Visibility.Visible ? double.NaN
            : _isNarrow ? SideScroll.ActualHeight
            : Math.Max(SideScroll.ActualHeight, others + MinNotesHeight);
    }

    private double LimitSideWidth(double width)
    {
        var max = Math.Max(MinSideWidth, ModuleHost.ActualWidth - 3 * Gap - MinLauncherWidth);
        return double.IsFinite(width) ? Math.Clamp(width, MinSideWidth, max) : DefaultSideWidth;
    }

    /// <summary>The splitter moves with the column, so each delta is relative to the last.</summary>
    private void Splitter_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var width = LimitSideWidth(SideColumn.Width.Value - e.HorizontalChange);
        SideColumn.Width = new GridLength(width);
        _settings.SideWidth = width;
    }

    private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e) => _save();

    private void Summary_Click(object sender, RoutedEventArgs e)
    {
        _launcher.CloseSearch();
        _section = Enum.Parse<Section>((string)((Button)sender).Tag);
        ApplyLayout();
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => ShowLauncher();

    /// <summary>Always the real time, even while comparing.</summary>
    private void ShowSummaries()
    {
        if (!_isNarrow || !IsShowing) return;

        ClocksSummaryText.Text = ClockEntry.FormatTime(DateTime.Now, _clocks.Use24Hour);
        TimersSummaryText.Text = Reminders.Upcoming.FirstOrDefault()?.TimeLeft ?? "None";
        (NotesSummaryName.Text, NotesSummaryText.Text) = _notes.Current;

        var selected = (Brush)FindResource("AccentBrush");
        ClocksSummary.BorderBrush = _section == Section.Clocks ? (Brush)FindResource("OnNavyAccentBrush") : Brushes.Transparent;
        TimersSummary.BorderBrush = _section == Section.Timers ? selected : Brushes.Transparent;
        NotesSummary.BorderBrush = _section == Section.Notes ? selected : Brushes.Transparent;
    }

    /// <summary>The gaps between the cards drag the window, since the search box takes up most of the top bar.</summary>
    private void ModuleHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var isGap = ReferenceEquals(e.OriginalSource, ModuleHost) || ReferenceEquals(e.OriginalSource, SideGrid);
        if (isGap && e.LeftButton == MouseButtonState.Pressed) DragMove();
    }

    private void ApplyPinned()
    {
        var pinned = _topmost.IsPinned;
        Topmost = pinned;
        PinButton.IsChecked = pinned;
        PinButton.ToolTip = pinned ? $"Unpin ({_settings.Hotkey})" : $"Keep on top ({_settings.Hotkey})";
    }

    private void ApplyBounds(WindowSettings w)
    {
        if (w.Width is double width) Width = width;
        if (w.Height is double height) Height = height;

        // Only restore the saved position if the title bar would still be on a screen.
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                              SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (w.Left is double left && w.Top is double top && screen.Contains(new Point(left + 40, top + 15)))
        {
            Left = left;
            Top = top;
        }
        else
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - Width - ScreenMargin;
            Top = work.Top + ScreenMargin;
        }
    }

    private void CaptureBounds()
    {
        if (ActualWidth <= 0) return;
        // A minimized window is parked off-screen, so save where it will restore to.
        var bounds = WindowState == WindowState.Minimized
            ? RestoreBounds
            : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (bounds.IsEmpty) return;
        _settings.Window = new WindowSettings
        {
            Left = bounds.Left,
            Top = bounds.Top,
            Width = bounds.Width,
            Height = bounds.Height,
        };
    }

    private void PinButton_Click(object sender, RoutedEventArgs e) => _topmost.Toggle();

    private void MinimizeButton_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MoreButton_Click(object sender, RoutedEventArgs e)
    {
        MoreMenu.PlacementTarget = MoreButton;
        MoreMenu.Placement = PlacementMode.Bottom;
        MoreMenu.IsOpen = true;
    }

    private void MoreMenu_Opened(object sender, RoutedEventArgs e)
    {
        TopmostMenuItem.IsChecked = _topmost.IsPinned;
        TopmostMenuItem.InputGestureText = _settings.Hotkey;
        StartupMenuItem.IsChecked = StartupService.IsEnabled;
        foreach (var option in LockAfterMenu.Items.OfType<MenuItem>())
            option.IsChecked = Equals(option.Tag, _settings.LockAfterSeconds.ToString());
    }

    private void LockNowMenuItem_Click(object sender, RoutedEventArgs e) => SetLocked(true, animate: true);

    private void ViewLockPinMenuItem_Click(object sender, RoutedEventArgs e) => ViewLock.ChangePin(this);

    private void LockAfterMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string tag } || !int.TryParse(tag, out var seconds)) return;
        _settings.LockAfterSeconds = seconds;
        _save();
        NoteActivity();
    }

    private void TopmostMenuItem_Click(object sender, RoutedEventArgs e) => _topmost.Toggle();

    private void StartupMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (!StartupService.Set(!StartupService.IsEnabled, out var error))
            MessageBox.Show($"Couldn't change the startup setting:\n\n{error}", "exPlane", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void RestoreBackupMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (RestoreBackupDialog.Ask(this) is { } backup) RestoreRequested?.Invoke(backup);
    }

    private void Undo_Click(object sender, RoutedEventArgs e) => _undo.Undo();

    private void DismissUndo_Click(object sender, RoutedEventArgs e) => _undo.Clear();

    private void HideMenuItem_Click(object sender, RoutedEventArgs e) => HideToTray();

    private void ExitMenuItem_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke(this, EventArgs.Empty);
}
