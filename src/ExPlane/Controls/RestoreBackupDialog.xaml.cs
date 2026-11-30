using System.Windows;
using System.Windows.Controls;
using ExPlane.Services;

namespace ExPlane.Controls;

/// <summary>Picks a backup to restore; the app does the restoring.</summary>
public partial class RestoreBackupDialog : Window
{
    private RestoreBackupDialog()
    {
        InitializeComponent();
        WindowCorners.Round(this);
        BackupList.ItemsSource = DataStore.ListBackups();
        if (BackupList.Items.Count > 0) return;
        BackupList.Visibility = Visibility.Collapsed;
        EmptyText.Visibility = Visibility.Visible;
    }

    /// <returns>The chosen backup, or null if cancelled.</returns>
    public static Backup? Ask(Window? owner)
    {
        var dialog = new RestoreBackupDialog { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.BackupList.SelectedItem as Backup : null;
    }

    private void BackupList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RestoreButton.IsEnabled = BackupList.SelectedItem is not null;
        RestoreButton.Opacity = RestoreButton.IsEnabled ? 1 : 0.5;
    }

    private void Restore_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
