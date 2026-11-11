using System.Windows;

namespace ExPlane.Modules.QuickActions;

/// <summary>Bottom strip: system volume and "lock PC".</summary>
public sealed class QuickActionsModule : IPlaneModule
{
    public string Title => "Quick actions";

    public bool FillsSpace => false;

    public FrameworkElement View { get; } = new QuickActionsView();
}
