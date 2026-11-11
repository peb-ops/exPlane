using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ExPlane.Modules.QuickActions;

public partial class QuickActionsView : UserControl
{
    private const double WheelStep = 2;

    // Volume changed elsewhere (keyboard keys, the Windows flyout) shows up within a second while visible.
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _updating;
    private bool _muted;

    public QuickActionsView()
    {
        InitializeComponent();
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
