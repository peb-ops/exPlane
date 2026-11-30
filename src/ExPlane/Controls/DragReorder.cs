using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace ExPlane.Controls;

/// <summary>Drag-to-reorder for small lists, wrapping (note tabs) or vertical (clocks), with a line showing where the item lands.</summary>
public sealed class DragReorder
{
    private readonly ItemsControl _list;
    private readonly Action<int, int> _move;
    private readonly bool _vertical;
    private readonly string _format = "exPlane.Reorder." + Guid.NewGuid().ToString("N"); // only this list accepts its items
    private int _pressed = -1;
    private Point _pressPoint;
    private MarkerAdorner? _marker;

    private DragReorder(ItemsControl list, Action<int, int> move, bool vertical)
    {
        _vertical = vertical;
        _list = list;
        _move = move;
        list.AllowDrop = true;
        list.Background ??= Brushes.Transparent; // the gaps between items accept drops too
        list.PreviewMouseLeftButtonDown += OnDown;
        list.PreviewMouseLeftButtonUp += (_, _) => _pressed = -1;
        list.PreviewMouseMove += OnMove;
        list.DragEnter += OnDragOver;
        list.DragOver += OnDragOver;
        list.DragLeave += (_, _) => ShowMarker(-1);
        list.Drop += OnDrop;
    }

    /// <param name="move">Gets the item's old and new index, as ObservableCollection.Move expects.</param>
    public static void Attach(ItemsControl list, Action<int, int> move, bool vertical = false) =>
        _ = new DragReorder(list, move, vertical);

    /// <summary>Index to insert before for a pointer position; the item count means "at the end".</summary>
    public int InsertIndex(Point point)
    {
        for (var i = 0; i < _list.Items.Count; i++)
        {
            if (BoundsOf(i) is not { } bounds) continue;
            if (_vertical)
            {
                if (point.Y < bounds.Top + bounds.Height / 2) return i;
                continue;
            }
            if (point.Y < bounds.Top) return i; // past the end of the previous line
            if (point.Y <= bounds.Bottom && point.X < bounds.Left + bounds.Width / 2) return i;
        }
        return _list.Items.Count;
    }

    private Rect? BoundsOf(int index) =>
        _list.ItemContainerGenerator.ContainerFromIndex(index) is FrameworkElement { IsVisible: true } item
            ? item.TransformToAncestor(_list).TransformBounds(new Rect(item.RenderSize))
            : null;

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        _pressPoint = e.GetPosition(_list);
        _pressed = -1;
        for (var i = 0; i < _list.Items.Count; i++)
        {
            if (BoundsOf(i)?.Contains(_pressPoint) == true) _pressed = i;
        }
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_pressed < 0 || e.LeftButton != MouseButtonState.Pressed) return;

        var delta = e.GetPosition(_list) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        DragDrop.DoDragDrop(_list, new DataObject(_format, "item"), DragDropEffects.Move);
        _pressed = -1;
        ShowMarker(-1);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(_format)) return;
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
        ShowMarker(InsertIndex(e.GetPosition(_list)));
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(_format) || _pressed < 0) return;
        e.Handled = true;
        ShowMarker(-1);

        var target = InsertIndex(e.GetPosition(_list));
        if (target > _pressed) target--; // the item leaves its old place first
        if (target != _pressed && _pressed < _list.Items.Count) _move(_pressed, target);
    }

    private void ShowMarker(int index)
    {
        if (AdornerLayer.GetAdornerLayer(_list) is not { } layer) return;
        if (_marker is not null) layer.Remove(_marker);
        _marker = null;
        if (index < 0 || _list.Items.Count == 0) return;

        var atEnd = index >= _list.Items.Count;
        if (BoundsOf(atEnd ? _list.Items.Count - 1 : index) is not { } bounds) return;
        var line = _vertical
            ? new Rect(bounds.Left, atEnd ? bounds.Bottom - 2 : bounds.Top, bounds.Width, 2)
            : new Rect(atEnd ? bounds.Right - 3 : Math.Max(0, bounds.Left - 3), bounds.Top, 2, bounds.Height);
        _marker = new MarkerAdorner(_list, line, (Brush)_list.FindResource(_vertical ? "OnNavyAccentBrush" : "AccentBrush"));
        layer.Add(_marker);
    }

    private sealed class MarkerAdorner : Adorner
    {
        private readonly Rect _line;
        private readonly Brush _brush;

        public MarkerAdorner(UIElement target, Rect line, Brush brush) : base(target)
        {
            _line = line;
            _brush = brush;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext dc) =>
            dc.DrawRoundedRectangle(_brush, null, _line, 1, 1);
    }
}
