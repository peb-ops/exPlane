using System.Windows.Threading;

namespace ExPlane.Services;

/// <summary>Offers to undo the latest removal for a few seconds. A new removal replaces the previous offer.</summary>
public sealed class UndoService
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(8) };
    private Action? _undo;

    public UndoService() => _timer.Tick += (_, _) => Clear();

    /// <summary>What was removed, or null when there's nothing to undo.</summary>
    public string? Message { get; private set; }

    public event EventHandler? Changed;

    public void Offer(string message, Action undo)
    {
        Message = message;
        _undo = undo;
        _timer.Stop();
        _timer.Start();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>False if there was nothing to undo.</summary>
    public bool Undo()
    {
        if (_undo is not { } undo) return false;
        Clear();
        undo();
        return true;
    }

    public void Clear()
    {
        _timer.Stop();
        _undo = null;
        Message = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
