using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using ExPlane.Controls;
using ExPlane.Services;

namespace ExPlane.Modules.Notes;

public partial class NotesView : UserControl
{
    // Saved a moment after typing stops, on leaving the box, and on exit.
    private readonly DispatcherTimer _saveDelay = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly NotesViewModel _viewModel;
    private bool _showingTab;

    /// <summary>The Expand / Close button was clicked.</summary>
    public event EventHandler? ExpandToggled;

    public NotesView(NotesViewModel viewModel)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;

        DragReorder.Attach(TabStrip, viewModel.Move);
        _viewModel.ActiveChanged += (_, _) => ShowActiveTab();
        ShowActiveTab();
        SetLayout(full: false, canExpand: true);

        _saveDelay.Tick += (_, _) => Flush();
        Application.Current.Exit += (_, _) => Flush();
        Application.Current.SessionEnding += (_, _) => Flush();
    }

    /// <summary>The note being shown, and a few words about what's in it.</summary>
    public (string Name, string Summary) Current => (_viewModel.Active.Name, NoteLists.Summarize(_viewModel.Active.Text));

    /// <param name="full">There's room for the tabs and list buttons; otherwise the title opens a menu of notes.</param>
    /// <param name="canExpand">Show the Expand button, or Close when <paramref name="full"/>.</param>
    public void SetLayout(bool full, bool canExpand)
    {
        TabsRow.Visibility = ListButtons.Visibility = Heading.Visibility = full ? Visibility.Visible : Visibility.Collapsed;
        TitleButton.Visibility = full ? Visibility.Collapsed : Visibility.Visible;
        ExpandButton.Visibility = canExpand ? Visibility.Visible : Visibility.Collapsed;
        ExpandButton.Content = full ? "Close" : "Expand";
        AutomationProperties.SetName(ExpandButton, full ? "Close expanded notes" : "Expand notes");
    }

    private void Expand_Click(object sender, RoutedEventArgs e) => ExpandToggled?.Invoke(this, EventArgs.Empty);

    /// <summary>Menu to switch notes without expanding them.</summary>
    private void Title_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = TitleButton, Placement = PlacementMode.Bottom };
        foreach (var tab in _viewModel.Tabs)
        {
            // A TextBlock, so an underscore in a name isn't taken for a shortcut key.
            var item = new MenuItem { Header = new TextBlock { Text = tab.Name }, IsChecked = tab.IsActive };
            AutomationProperties.SetName(item, tab.Name);
            item.Click += (_, _) => _viewModel.Activate(tab);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "New note", Icon = "" };
        add.Click += AddTab_Click;
        menu.Items.Add(add);
        var rename = new MenuItem { Header = "Rename…", Icon = "" };
        rename.Click += (_, _) => Rename(_viewModel.Active);
        menu.Items.Add(rename);
        menu.IsOpen = true;
    }

    /// <summary>False if a note couldn't be saved; it's tried again on the next save.</summary>
    public bool Flush()
    {
        _saveDelay.Stop();
        return _viewModel.Flush();
    }

    private void ShowActiveTab()
    {
        _showingTab = true;
        // Turning undo off clears its history; otherwise Ctrl+Z could bring back another note's text.
        NoteBox.IsUndoEnabled = false;
        NoteBox.Text = _viewModel.Active.Text;
        NoteBox.IsUndoEnabled = true;
        _showingTab = false;
        ShowState();
    }

    private void ShowState()
    {
        NoteTitle.Text = _viewModel.Active.Name;
        Placeholder.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_showingTab) return;
        _viewModel.Active.Text = NoteBox.Text;
        _viewModel.Active.IsDirty = true;
        ShowState();
        _saveDelay.Stop();
        _saveDelay.Start();
    }

    private void NoteBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => Flush();

    // ---- Tabs ----

    private static NoteTab? TabOf(object sender) => (sender as FrameworkElement)?.DataContext as NoteTab;

    private void Tab_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (TabOf(sender) is { } tab) _viewModel.Activate(tab);
    }

    private void AddTab_Click(object sender, RoutedEventArgs e)
    {
        _viewModel.Add();
        NoteBox.Focus();
    }

    private void RenameTab_Click(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab) Rename(tab);
    }

    private void Rename(NoteTab tab)
    {
        var name = PromptDialog.Ask(Window.GetWindow(this), "Rename note", "Name", tab.Name);
        if (name is null) return;
        _viewModel.Rename(tab, name);
        ShowState();
    }

    /// <summary>The last note can't be deleted.</summary>
    private void TabMenu_Opened(object sender, RoutedEventArgs e)
    {
        foreach (var item in ((ContextMenu)sender).Items.OfType<MenuItem>())
        {
            if (Equals(item.Tag, "delete")) item.IsEnabled = _viewModel.Tabs.Count > 1;
        }
    }

    private void DeleteTab_Click(object sender, RoutedEventArgs e)
    {
        if (TabOf(sender) is { } tab) _viewModel.Remove(tab);
    }

    // ---- Lists ----

    private void BulletList_Click(object sender, RoutedEventArgs e) => ToggleList(ListKind.Bullet);

    private void NumberedList_Click(object sender, RoutedEventArgs e) => ToggleList(ListKind.Number);

    private void NoteBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        switch (Keyboard.Modifiers)
        {
            case ModifierKeys.Control:
                ToggleList(ListKind.Bullet);
                e.Handled = true;
                break;
            case ModifierKeys.Control | ModifierKeys.Shift:
                ToggleList(ListKind.Number);
                e.Handled = true;
                break;
            case ModifierKeys.None:
                e.Handled = ContinueList();
                break;
        }
    }

    /// <summary>False if Enter should just start a new line.</summary>
    private bool ContinueList()
    {
        if (NoteBox.SelectionLength > 0
            || NoteLists.Continue(NoteBox.Text, NoteBox.CaretIndex) is not var (start, length, text, caret)) return false;

        NoteBox.Select(start, length);
        NoteBox.SelectedText = text;
        NoteBox.Select(caret, 0);
        var line = NoteBox.GetLineIndexFromCharacterIndex(caret);
        if (line >= 0) NoteBox.ScrollToLine(line);
        return true;
    }

    private void ToggleList(ListKind kind)
    {
        var caret = NoteBox.SelectionStart;
        var selected = NoteBox.SelectionLength;
        var (start, length, text) = NoteLists.ToggleLines(NoteBox.Text, caret, selected, kind);

        // Replacing the selection (not Text) keeps it undoable.
        NoteBox.Select(start, length);
        NoteBox.SelectedText = text;
        if (selected > 0) NoteBox.Select(start, text.Length);
        else NoteBox.Select(Math.Clamp(caret + text.Length - length, start, start + text.Length), 0);
        NoteBox.Focus();
    }

    /// <summary>A click on a line's bullet switches it between ● and ✔.</summary>
    private void NoteBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) =>
        e.Handled = ToggleBulletAt(e.GetPosition(NoteBox));

    private bool ToggleBulletAt(Point point)
    {
        var bullet = BulletAt(point);
        if (bullet < 0) return false;

        var (caret, selected) = (NoteBox.SelectionStart, NoteBox.SelectionLength);
        NoteBox.Select(bullet, 1);
        NoteBox.SelectedText = (NoteBox.Text[bullet] == NoteLists.Open ? NoteLists.Done : NoteLists.Open).ToString();
        NoteBox.Select(caret, selected);
        return true;
    }

    /// <summary>Index of the bullet drawn at this point, or -1.</summary>
    private int BulletAt(Point point)
    {
        var index = NoteBox.GetCharacterIndexFromPoint(point, snapToText: true);
        if (index < 0) return -1;
        var bullet = NoteLists.BulletOnLine(NoteBox.Text, index);
        if (bullet < 0) return -1;

        var area = NoteBox.GetRectFromCharacterIndex(bullet);
        area.Union(NoteBox.GetRectFromCharacterIndex(bullet, trailingEdge: true));
        return area.Contains(point) ? bullet : -1;
    }
}
