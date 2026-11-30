using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ExPlane.Modules.QuickActions;

public partial class ViewLockBadge : Window
{
    private const double ScreenMargin = 12;

    public ViewLockBadge()
    {
        InitializeComponent();
        // Keep it bottom-right of the primary work area as the text (and so the width) changes.
        SizeChanged += (_, _) => PlaceInCorner();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            ViewLockOverlay.MakeToolWindow(hwnd);
        };
    }

    /// <summary>The Unlock button: ends the lock with no PIN check.</summary>
    public event EventHandler? UnlockRequested;

    private void Unlock_Click(object sender, RoutedEventArgs e) => UnlockRequested?.Invoke(this, EventArgs.Empty);

    public void ShowIdle() => Display(FindBrush("AccentBrush"), "Locked · type PIN + Enter");

    public void ShowEntry(int length) => Display(FindBrush("AccentBrush"), new string('●', length));

    public void ShowMessage(string text) => Display(FindBrush("DangerBrush"), text);

    public void Shake()
    {
        var shake = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(360) };
        double[] offsets = { -8, 8, -6, 6, -3, 0 };
        for (var i = 0; i < offsets.Length; i++)
            shake.KeyFrames.Add(new LinearDoubleKeyFrame(offsets[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(60 * (i + 1)))));
        ShakeOffset.BeginAnimation(TranslateTransform.XProperty, shake);
    }

    private void Display(Brush iconBrush, string text)
    {
        LockIcon.Foreground = iconBrush;
        BadgeText.Text = text;
    }

    private Brush FindBrush(string key) => (Brush)FindResource(key);

    private void PlaceInCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - ScreenMargin;
        Top = area.Bottom - ActualHeight - ScreenMargin;
    }
}
