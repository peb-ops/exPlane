using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ExPlane.Modules.QuickActions;

public partial class QuickActionsView : UserControl
{
    private const double WheelStep = 2;
    private const double NarrowBelow = 460;
    private const double ButtonsWidth = 250;

    // Volume changed elsewhere (keyboard keys, the Windows flyout) shows up within a second while visible.
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _updating;
    private bool _muted;
    private bool _narrow;

    public QuickActionsView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => ShowLayout(e.NewSize.Width < NarrowBelow);
        _poll.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Refresh();
                _poll.Start();
            }
            else
            {
                _poll.Stop();
            }
        };
    }

    /// <summary>Narrow: a Volume button opens the slider in a popup, and all four buttons share the width.</summary>
    private void ShowLayout(bool narrow)
    {
        if (narrow == _narrow) return;
        _narrow = narrow;
        VolumePopup.IsOpen = false;
        InlineVolume.Child = PopupVolume.Child = null; // an element can only be in one place
        (narrow ? PopupVolume : InlineVolume).Child = VolumePanel;
        VolumeButton.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
        ButtonsColumn.Width = narrow ? new GridLength(3, GridUnitType.Star) : new GridLength(ButtonsWidth);
    }

    // The click that closes the popup would otherwise reach the button and open it again.
    private void VolumePopup_Opened(object? sender, EventArgs e) => VolumeButton.IsHitTestVisible = false;

    private void VolumePopup_Closed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => VolumeButton.IsHitTestVisible = true);

    private void Refresh()
    {
        // Don't fight the user mid-drag.
        if (VolumeSlider.IsMouseCaptureWithin) return;

        var available = SystemVolume.TryGet(out var level, out var muted);
        MuteButton.IsEnabled = VolumeSlider.IsEnabled = available;
        _muted = muted;
        _updating = true;
        VolumeSlider.Value = Math.Round(level * 100);
        _updating = false;
        ShowState(available);
    }

    private void ShowState(bool available = true)
    {
        var percent = (int)VolumeSlider.Value;
        LevelText.Text = available ? percent.ToString() : "–";
        VolumeSlider.Opacity = _muted ? 0.45 : 1;
        MuteButton.ToolTip = !available ? "No playback device" : _muted ? "Unmute" : "Mute";
        MuteButton.Content = !available || _muted ? ""
                           : percent == 0 ? ""
                           : percent < 34 ? ""
                           : percent < 67 ? ""
                           : "";
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        SystemVolume.SetLevel((float)(e.NewValue / 100));
        // Like the Windows flyout: moving the slider unmutes.
        if (_muted)
        {
            SystemVolume.SetMuted(false);
            _muted = false;
        }
        ShowState();
    }

    private void Mute_Click(object sender, RoutedEventArgs e)
    {
        SystemVolume.SetMuted(!_muted);
        Refresh();
    }

    private void Strip_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!VolumeSlider.IsEnabled) return;
        VolumeSlider.Value = Math.Clamp(VolumeSlider.Value + Math.Sign(e.Delta) * WheelStep, 0, 100);
        e.Handled = true;
    }

}
