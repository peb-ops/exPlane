using System.Drawing;
using System.Windows.Forms;

namespace ExPlane.Services;

/// <summary>Notification-area icon. Left click shows/hides; right click opens the menu.</summary>
public sealed class TrayService : IDisposable
{
    private readonly Icon _image;
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _pinItem;

    public event EventHandler? ShowHideRequested;
    public event EventHandler? TogglePinRequested;
    public event EventHandler? ToggleStartupRequested;
    public event EventHandler? ExitRequested;

    /// <summary>A notification was clicked.</summary>
    public event EventHandler? NotificationClicked;

    public TrayService(bool pinned, string hotkey)
    {
        _image = LoadIcon();

        _pinItem = new ToolStripMenuItem("Always on top", null, (_, _) => TogglePinRequested?.Invoke(this, EventArgs.Empty))
        {
            Checked = pinned,
            ShortcutKeyDisplayString = hotkey,
        };

        var startupItem = new ToolStripMenuItem("Start with Windows", null, (_, _) => ToggleStartupRequested?.Invoke(this, EventArgs.Empty));

        var menu = new ContextMenuStrip();
        // The shortcut can be added or removed elsewhere, so read it fresh each time.
        menu.Opening += (_, _) => startupItem.Checked = StartupService.IsEnabled;
        menu.Items.Add("Show / hide", null, (_, _) => ShowHideRequested?.Invoke(this, EventArgs.Empty));
        menu.Items.Add(_pinItem);
        menu.Items.Add(startupItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _icon = new NotifyIcon
        {
            Icon = _image,
            Text = "exPlane",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.BalloonTipClicked += (_, _) => NotificationClicked?.Invoke(this, EventArgs.Empty);
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ShowHideRequested?.Invoke(this, EventArgs.Empty);
        };
    }

    public void SetPinned(bool pinned) => _pinItem.Checked = pinned;

    public void ShowBalloon(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text, ToolTipIcon.Warning);

    /// <summary>A timer or reminder went off. Windows limits the text to 255 characters.</summary>
    public void ShowReminder(string title, string text) =>
        _icon.ShowBalloonTip(5000, title, text.Length <= 250 ? text : text[..249] + "…", ToolTipIcon.Info);

    private static Icon LoadIcon()
    {
        var uri = new Uri("pack://application:,,,/Assets/exPlane.ico");
        using var stream = System.Windows.Application.GetResourceStream(uri)!.Stream;
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }
}
