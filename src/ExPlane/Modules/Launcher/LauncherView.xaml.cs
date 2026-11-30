using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ExPlane.Services;
using Microsoft.Win32;

namespace ExPlane.Modules.Launcher;

public partial class LauncherView : UserControl
{
    private const string ItemFormat = "exPlane.LauncherItem";
    private const int ErrorCancelled = 1223; // user dismissed the UAC prompt
    private const int OpenAllConfirmAbove = 10;

    private readonly LauncherViewModel _viewModel;
    private LauncherItem? _pressedItem;
    private Point _pressPoint;
    private LauncherGroup? _dropGroup;
    private LauncherItem? _markedItem;

    private bool _isCompact;

    public LauncherView(LauncherViewModel viewModel, SearchField searchField)
    {
        InitializeComponent();
        DataContext = _viewModel = viewModel;
        SearchField = searchField;
        SearchBox.TextChanged += SearchBox_TextChanged;
        SearchBox.PreviewKeyDown += SearchBox_PreviewKeyDown;
        searchField.ClearButton.Click += (_, _) => CloseSearch();
        _viewModel.Changed += (_, _) =>
        {
            if (IsSearching) ShowResults((ResultsList.SelectedItem as SearchResult)?.Item);
        };
    }

    // ---- Search ----

    /// <summary>The search box; it sits in the top bar rather than in this view.</summary>
    public SearchField SearchField { get; }

    private TextBox SearchBox => SearchField.Box;

    /// <summary>There's something in the search box, so the results need to be visible.</summary>
    public event EventHandler? Searching;

    /// <summary>Only a narrow strip of icons.</summary>
    public bool IsCompact
    {
        get => _isCompact;
        set
        {
            _isCompact = value;
            ShowViews();
        }
    }

    private bool IsSearching => !string.IsNullOrWhiteSpace(SearchBox.Text);

    /// <summary>Moves to the search box and adds <paramref name="text"/>; with no text, selects what's already there.</summary>
    public void StartSearch(string text)
    {
        SearchBox.Focus();
        if (text.Length == 0)
        {
            SearchBox.SelectAll();
            return;
        }
        SearchBox.Text += text;
        SearchBox.CaretIndex = SearchBox.Text.Length;
    }

    /// <summary>Clears and leaves the search box; false if it was empty and not in use.</summary>
    public bool CloseSearch()
    {
        if (SearchBox.Text.Length == 0 && !SearchBox.IsKeyboardFocusWithin) return false;
        if (SearchBox.IsKeyboardFocusWithin) KeyboardFocus.MoveToWindow(SearchField); // typing then starts a new search
        SearchBox.Clear();
        return true;
    }

    private void ShowResults(LauncherItem? select = null)
    {
        var results = _viewModel.Search(SearchBox.Text);
        ResultsList.ItemsSource = results;
        ResultsList.SelectedItem = results.FirstOrDefault(r => ReferenceEquals(r.Item, select)) ?? results.FirstOrDefault();
        if (ResultsList.SelectedItem is { } selected) ResultsList.ScrollIntoView(selected);

        ShowViews();
    }

    /// <summary>One of: the icon strip, the groups, the search results, or "No matches".</summary>
    private void ShowViews()
    {
        Visibility When(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;
        var found = ResultsList.Items.Count > 0;
        CompactView.Visibility = When(_isCompact);
        GroupsView.Visibility = When(!_isCompact && !IsSearching);
        ResultsList.Visibility = When(!_isCompact && IsSearching && found);
        NoResults.Visibility = When(!_isCompact && IsSearching && !found);
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ShowResults();
        if (IsSearching) Searching?.Invoke(this, EventArgs.Empty);
    }

    private void SearchBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down or Key.Up when ResultsList.Items.Count > 0:
                var index = ResultsList.SelectedIndex + (e.Key == Key.Down ? 1 : -1);
                ResultsList.SelectedIndex = Math.Clamp(index, 0, ResultsList.Items.Count - 1);
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
                break;
            case Key.Enter when ResultsList.SelectedItem is SearchResult result:
                OpenResult(result.Item);
                break;
            case Key.Escape:
                CloseSearch();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Result_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (ContextOf<LauncherItem>(sender) is { } item) OpenResult(item);
    }

    private void OpenResult(LauncherItem item)
    {
        if (TryLaunch(item, asAdmin: false)) CloseSearch();
    }

    /// <summary>Clicking away from a text box (a group name, a note) leaves it, so typing then searches.</summary>
    private void View_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.FocusedElement is not TextBox box || ReferenceEquals(box, SearchBox)) return;
        for (var node = e.OriginalSource as DependencyObject; node is not null;
             node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is TextBox) return;
        }
        KeyboardFocus.MoveToWindow(this);
    }

    private static T? ContextOf<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    // ---- Items: click to launch, drag to reorder ----

    private void Item_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _pressedItem = ContextOf<LauncherItem>(sender);
        _pressPoint = e.GetPosition(this);
    }

    private void Item_MouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedItem is null || e.LeftButton != MouseButtonState.Pressed) return;

        var delta = e.GetPosition(this) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        // Past the threshold it's a drag, not a click.
        var item = _pressedItem;
        _pressedItem = null;
        if (item.IsFromPortal) return;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(ItemFormat, item), DragDropEffects.Move);
        ClearDropFeedback(); // cancelled drags (Esc, dropped outside) never reach Drop/DragLeave reliably
    }

    private void Item_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var item = ContextOf<LauncherItem>(sender);
        if (item is not null && ReferenceEquals(item, _pressedItem)) TryLaunch(item, asAdmin: false);
        _pressedItem = null;
    }

    private void OpenItem_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherItem>(sender) is { } item) TryLaunch(item, asAdmin: false);
    }

    private void RunAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherItem>(sender) is { } item) TryLaunch(item, asAdmin: true);
    }

    private void OpenLocation_Click(object sender, RoutedEventArgs e) => ContextOf<LauncherItem>(sender)?.OpenLocation();

    private void EditItem_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherItem>(sender) is not { } item) return;

        var dialog = new EditItemDialog(item, _viewModel.GroupOf(item)?.Name ?? "") { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true) return;
        item.Target = dialog.Target;
        item.Arguments = dialog.Arguments;
        item.Label = dialog.ItemLabel;
        item.RunAsAdmin = dialog.RunAsAdmin;
        _viewModel.Persist();
    }

    private void RemoveItem_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherItem>(sender) is { } item) _viewModel.RemoveItem(item);
    }

    /// <summary>False if it couldn't be opened or the user cancelled.</summary>
    private bool TryLaunch(LauncherItem item, bool asAdmin)
    {
        try
        {
            item.Launch(asAdmin);
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return false;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            item.Refresh();
            MessageBox.Show(Window.GetWindow(this), $"Couldn't open \"{item.Label}\".\n\n{ex.Message}", "exPlane",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
    }

    // ---- Drag & drop onto groups (files from Explorer, or items being moved) ----

    private void Group_DragOver(object sender, DragEventArgs e)
    {
        var group = ContextOf<LauncherGroup>(sender);
        var isItem = e.Data.GetDataPresent(ItemFormat);
        var files = isItem ? null : e.Data.GetData(DataFormats.FileDrop) as string[];
        var isLink = !isItem && files is null && DroppedLink.TryRead(e.Data, out _, out _);

        // Browsers offer links as Copy|Link; use whichever the source allows so the cursor doesn't show "no drop".
        var copy = (e.AllowedEffects & DragDropEffects.Copy) != 0 ? DragDropEffects.Copy : DragDropEffects.Link;
        e.Effects = group is null || group.IsPortal ? DragDropEffects.None
            : isItem ? DragDropEffects.Move
            : files is not null || isLink ? copy
            : DragDropEffects.None;
        e.Handled = true;

        if (group is null || e.Effects == DragDropEffects.None)
        {
            ClearDropFeedback();
            return;
        }

        if (!ReferenceEquals(group, _dropGroup))
        {
            _dropGroup?.HideDrop();
            _dropGroup = group;
        }
        group.ShowDrop(isItem ? "Move here" : isLink ? "Add link here" : $"Add {files!.Length} here");

        var index = DropIndex(e, group);
        SetInsertMarker(index >= 0 ? group.Items[index] : null);
    }

    private void Group_DragLeave(object sender, DragEventArgs e)
    {
        // DragLeave also fires when moving between child elements; only clear when the pointer really left the group.
        var element = (FrameworkElement)sender;
        var point = e.GetPosition(element);
        if (point.X >= 0 && point.Y >= 0 && point.X < element.ActualWidth && point.Y < element.ActualHeight) return;
        if (ReferenceEquals(ContextOf<LauncherGroup>(sender), _dropGroup)) ClearDropFeedback();
    }

    private void SetInsertMarker(LauncherItem? item)
    {
        if (ReferenceEquals(item, _markedItem)) return;
        if (_markedItem is not null) _markedItem.ShowInsertMarker = false;
        _markedItem = item;
        if (item is not null) item.ShowInsertMarker = true;
    }

    private void ClearDropFeedback()
    {
        _dropGroup?.HideDrop();
        _dropGroup = null;
        SetInsertMarker(null);
    }

    private void Group_Drop(object sender, DragEventArgs e)
    {
        ClearDropFeedback();
        if (ContextOf<LauncherGroup>(sender) is not { IsPortal: false } group) return;

        var index = DropIndex(e, group);
        if (e.Data.GetData(ItemFormat) is LauncherItem item) _viewModel.MoveItem(item, group, index);
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] paths) _viewModel.AddPaths(group, paths, index);
        else if (DroppedLink.TryRead(e.Data, out var url, out var title)) _viewModel.AddLink(group, url, title, index);
        e.Handled = true;
    }

    /// <summary>Index of the item under the cursor (insert before it), or -1 to append.</summary>
    private static int DropIndex(DragEventArgs e, LauncherGroup group)
    {
        for (var node = e.OriginalSource as DependencyObject; node is not null;
             node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node is FrameworkElement { DataContext: LauncherItem item } && group.Items.Contains(item))
                return group.Items.IndexOf(item);
        }
        return -1;
    }

    // ---- Groups ----

    private void GroupHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // The name TextBox handles its own clicks, so this only fires on the rest of the header.
        if (ContextOf<LauncherGroup>(sender) is { } group) group.IsCollapsed = !group.IsCollapsed;
    }

    private void GroupName_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;

        var binding = ((TextBox)sender).GetBindingExpression(TextBox.TextProperty);
        if (e.Key == Key.Enter) binding?.UpdateSource();
        else binding?.UpdateTarget();
        KeyboardFocus.MoveToWindow(this); // not ClearFocus: then nothing would get the next key press
        e.Handled = true;
    }

    private void AddItem_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherGroup>(sender) is not { } group) return;

        var dialog = new EditItemDialog(null, group.Name) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true)
        {
            _viewModel.AddItem(group, new LauncherItem(dialog.Target, dialog.ItemLabel, dialog.Arguments)
            {
                RunAsAdmin = dialog.RunAsAdmin,
            });
        }
    }

    private void OpenAll_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherGroup>(sender) is not { CanOpenAll: true } group) return;

        var items = group.Items.Where(i => !i.IsMissing).ToList();
        if (items.Count == 0) return;
        if (items.Count > OpenAllConfirmAbove
            && MessageBox.Show(Window.GetWindow(this), $"Open all {items.Count} items in \"{group.Name}\"?", "exPlane",
                               MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        var failed = new List<string>();
        foreach (var item in items)
        {
            try
            {
                item.Launch(asAdmin: false);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
            {
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                failed.Add(item.Label);
            }
        }

        if (failed.Count > 0)
        {
            MessageBox.Show(Window.GetWindow(this), "Couldn't open:\n\n" + string.Join("\n", failed), "exPlane",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void ToggleListView_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherGroup>(sender) is { } group) group.IsListView = !group.IsListView;
    }

    private void OpenPortalFolder_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherGroup>(sender) is { PortalPath: { } path } && Directory.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }

    private void MoveGroupUp_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherGroup>(sender) is { } group) _viewModel.MoveGroup(group, -1);
    }

    private void MoveGroupDown_Click(object sender, RoutedEventArgs e)
    {
        if (ContextOf<LauncherGroup>(sender) is { } group) _viewModel.MoveGroup(group, +1);
    }

    private void DeleteGroup_Click(object sender, RoutedEventArgs e)
    {
        // No confirmation: it can be undone, and the files themselves are never touched.
        if (ContextOf<LauncherGroup>(sender) is { } group) _viewModel.RemoveGroup(group);
    }

    private void AddGroup_Click(object sender, RoutedEventArgs e) => _viewModel.AddGroup();

    private void AddPortal_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder to show in the plane" };
        if (dialog.ShowDialog(Window.GetWindow(this)) == true) _viewModel.AddPortalGroup(dialog.FolderName);
    }
}
