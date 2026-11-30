using System.Windows;

namespace ExPlane.Modules.QuickActions;

/// <summary>Bottom controls: volume, Windows key, "lock PC" and the see-through lock.</summary>
public sealed class QuickActionsModule : IPlaneModule
{
    public string Title => "Quick actions";

    public FrameworkElement View { get; } = new QuickActionsView();
}
