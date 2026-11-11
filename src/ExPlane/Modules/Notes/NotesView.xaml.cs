using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ExPlane.Services;

namespace ExPlane.Modules.Notes;

public partial class NotesView : UserControl
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "exPlane", "notes.txt");

    // Saved a moment after typing stops, on leaving the box, and on exit.
    private readonly DispatcherTimer _saveDelay = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly AppSettings _settings;
    private readonly Action _save;
    private bool _dirty;

    public NotesView(AppSettings settings, Action save)
    {
        InitializeComponent();
        _settings = settings;
        _save = save;

        NoteBox.Text = Load();
        _dirty = false;
        ShowState();

        _saveDelay.Tick += (_, _) => Flush();
        Application.Current.Exit += (_, _) => Flush();
        Application.Current.SessionEnding += (_, _) => Flush();
    }

    private void ShowState()
    {
        var collapsed = _settings.Notes.Collapsed;
        Body.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        Chevron.Text = collapsed ? "" : "";
        Placeholder.Visibility = NoteBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        var firstLine = NoteBox.Text.TrimStart().Split('\n', 2)[0].Trim();
        Preview.Text = firstLine;
        Preview.Visibility = collapsed && firstLine.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Header_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _settings.Notes.Collapsed = !_settings.Notes.Collapsed;
        _save();
        ShowState();
        if (!_settings.Notes.Collapsed) NoteBox.Focus();
    }

    private void NoteBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _dirty = true;
        ShowState();
        _saveDelay.Stop();
        _saveDelay.Start();
    }

    private void NoteBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => Flush();

    private void Flush()
    {
        _saveDelay.Stop();
        if (!_dirty) return;
        _dirty = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Write-then-replace so a crash mid-write can't leave a truncated file.
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, NoteBox.Text);
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"exPlane: failed to save notes: {ex.Message}");
            _dirty = true; // try again on the next save
        }
    }

    private static string Load()
    {
        try
        {
            return File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"exPlane: failed to load notes: {ex.Message}");
            return "";
        }
    }
}
