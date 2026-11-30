using System.Windows;
using ExPlane.Services;

namespace ExPlane.Modules.WorldClock;

/// <summary>Clocks card (local time, then the other timezones), plus the idle lock view.</summary>
public sealed class WorldClockModule : IPlaneModule
{
    public WorldClockModule(AppSettings settings, Action save, UndoService undo)
    {
        _viewModel = new WorldClockViewModel(settings, save, undo);
        _view = new WorldClockView(_viewModel);
        LockView = new LockScreenView { DataContext = _viewModel };
    }

    private readonly WorldClockViewModel _viewModel;
    private readonly WorldClockView _view;

    public bool Use24Hour => _viewModel.Use24Hour;

    /// <summary>Back to live time; false if no comparison was open.</summary>
    public bool EndComparison()
    {
        if (!_viewModel.IsComparing) return false;
        _viewModel.IsComparing = false;
        return true;
    }

    public string Title => "World clock";

    public FrameworkElement View => _view;

    /// <summary>Big time, date and timezone rows, shown by the plane while idle.</summary>
    public LockScreenView LockView { get; }
}
