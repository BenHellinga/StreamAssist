using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using StreamAssist.Components.Widgets.Model;

namespace StreamAssist.Components.Widgets.UI;



// keeps its children at its canvas's shape: as wide as it's given, as tall as that makes it (narrower if it's given
// less height than that), at the left. A canvas editor's stage (its previews) and its overlay (outlines and handles) sit
// in it on top of each other
public sealed class CanvasFrame : Panel
{
    public static readonly StyledProperty<double> CanvasWidthProperty = AvaloniaProperty.Register<CanvasFrame, double>(nameof(CanvasWidth), 1920);
    public static readonly StyledProperty<double> CanvasHeightProperty = AvaloniaProperty.Register<CanvasFrame, double>(nameof(CanvasHeight), 1080);

    public double CanvasWidth { get => GetValue(CanvasWidthProperty); set => SetValue(CanvasWidthProperty, value); }
    public double CanvasHeight { get => GetValue(CanvasHeightProperty); set => SetValue(CanvasHeightProperty, value); }



    static CanvasFrame() => AffectsMeasure<CanvasFrame>(CanvasWidthProperty, CanvasHeightProperty);



    protected override Size MeasureOverride(Size availableSize)
    {
        var size = Fit(availableSize);
        foreach (var child in Children) child.Measure(size);
        return size;
    }



    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = Fit(finalSize);
        foreach (var child in Children) child.Arrange(new Rect(size));
        return finalSize;
    }



    private Size Fit(Size room)
    {
        var ratio = CanvasWidth > 0 && CanvasHeight > 0 ? CanvasHeight / CanvasWidth : 9.0 / 16;
        var width = double.IsFinite(room.Width) ? room.Width : CanvasWidth;
        var height = width * ratio;
        if (double.IsFinite(room.Height) && height > room.Height)
        {
            height = room.Height;
            width = height / ratio;
        }
        return new(Math.Max(0, width), Math.Max(0, height));
    }
}



// a canvas editor's top layer, over its widgets' previews: the canvas's edge, each widget's box outlined with its name
// (red while it's off), and the selected one's handles. Like OBS: a widget's box is clicked to select it and dragged
// to move it, its corner and side handles resize it (Shift on a corner keeps its shape), the round one above it turns
// it (Shift: 15° steps). Moving and resizing snap to the canvas's edges and middle and to the other boxes' edges and
// middles, and turning to the square angles, while Snaps is on (Alt held: not this time). Arrows nudge the selected
// one a pixel (Shift: 10), Escape puts back a drag. A widget filling its canvas has no box to grab: its Fill Canvas
// box is unticked first. Every change goes to the widget's model as it's dragged, so OBS follows along
public sealed class CanvasOverlay : Control
{
    // constants



    private const double HandleSize = 8; // screen pixels
    private const double HandleReach = 8; // how near a handle counts as on it
    private const double RotateGap = 26; // the turn handle above the box's top
    private const double SnapReach = 8; // how near (screen pixels) an edge snaps
    private const double DragStart = 3; // a press only drags once it has moved this far (a click just selects)



    // properties



    public static readonly StyledProperty<double> CanvasWidthProperty = AvaloniaProperty.Register<CanvasOverlay, double>(nameof(CanvasWidth), 1920);
    public static readonly StyledProperty<double> CanvasHeightProperty = AvaloniaProperty.Register<CanvasOverlay, double>(nameof(CanvasHeight), 1080);
    public static readonly StyledProperty<IReadOnlyList<WidgetRegionViewModel>?> ItemsProperty = AvaloniaProperty.Register<CanvasOverlay, IReadOnlyList<WidgetRegionViewModel>?>(nameof(Items));
    public static readonly StyledProperty<WidgetRegionViewModel?> SelectedProperty =
        AvaloniaProperty.Register<CanvasOverlay, WidgetRegionViewModel?>(nameof(Selected), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);
    public static readonly StyledProperty<bool> SnapsProperty = AvaloniaProperty.Register<CanvasOverlay, bool>(nameof(Snaps), true);
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<CanvasOverlay, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> EdgeBrushProperty = AvaloniaProperty.Register<CanvasOverlay, IBrush?>(nameof(EdgeBrush));
    public static readonly StyledProperty<IBrush?> BoxBrushProperty = AvaloniaProperty.Register<CanvasOverlay, IBrush?>(nameof(BoxBrush));
    public static readonly StyledProperty<IBrush?> OffBrushProperty = AvaloniaProperty.Register<CanvasOverlay, IBrush?>(nameof(OffBrush));
    public static readonly StyledProperty<IBrush?> SelectedBrushProperty = AvaloniaProperty.Register<CanvasOverlay, IBrush?>(nameof(SelectedBrush));
    public static readonly StyledProperty<IBrush?> LabelBrushProperty = AvaloniaProperty.Register<CanvasOverlay, IBrush?>(nameof(LabelBrush));

    public double CanvasWidth { get => GetValue(CanvasWidthProperty); set => SetValue(CanvasWidthProperty, value); }
    public double CanvasHeight { get => GetValue(CanvasHeightProperty); set => SetValue(CanvasHeightProperty, value); }
    public IReadOnlyList<WidgetRegionViewModel>? Items { get => GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); } // front first
    public WidgetRegionViewModel? Selected { get => GetValue(SelectedProperty); set => SetValue(SelectedProperty, value); }
    public bool Snaps { get => GetValue(SnapsProperty); set => SetValue(SnapsProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); } // near-invisible, so the whole stage takes the pointer
    public IBrush? EdgeBrush { get => GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }
    public IBrush? BoxBrush { get => GetValue(BoxBrushProperty); set => SetValue(BoxBrushProperty, value); }
    public IBrush? OffBrush { get => GetValue(OffBrushProperty); set => SetValue(OffBrushProperty, value); }
    public IBrush? SelectedBrush { get => GetValue(SelectedBrushProperty); set => SetValue(SelectedBrushProperty, value); }
    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }



    // private



    private enum Gesture { None, Pending, Move, Resize, Rotate }

    private Gesture _gesture;
    private WidgetRegionViewModel? _dragged;
    private WidgetBox _start = new(0, 0, 100, 100); // the dragged one's box when the press started
    private Point _startPoint; // where the press started, in canvas pixels
    private double _startAngle; // the pointer's angle round the box's middle when a turn started
    private int _handleX, _handleY; // which handle (-1, 0, 1 across and down)
    private readonly List<(bool Vertical, double At)> _guides; // the lines being snapped to, shown while dragging
    private INotifyCollectionChanged? _listened; // the items list, listened to
    private readonly List<WidgetRegionViewModel> _listenedItems;



    // constructor



    public CanvasOverlay()
    {
        _guides = [];
        _listenedItems = [];
        Focusable = true;
        ClipToBounds = true;
    }



    // canvas pixels per screen pixel
    private double Scale => CanvasWidth > 0 ? Bounds.Width / CanvasWidth : 1;



    // property changes



    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ItemsProperty) ListenToItems();
        if (change.Property != BoundsProperty) InvalidateVisual();
    }



    private void ListenToItems()
    {
        if (_listened != null) _listened.CollectionChanged -= OnItemsChanged;
        foreach (var item in _listenedItems) item.PropertyChanged -= OnItemPropertyChanged;
        _listenedItems.Clear();

        _listened = Items as INotifyCollectionChanged;
        if (_listened != null) _listened.CollectionChanged += OnItemsChanged;
        foreach (var item in Items ?? []) Listen(item);
    }



    private void Listen(WidgetRegionViewModel item)
    {
        item.PropertyChanged += OnItemPropertyChanged;
        _listenedItems.Add(item);
    }



    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        foreach (var item in _listenedItems.Where(i => Items?.Contains(i) != true).ToList())
        {
            item.PropertyChanged -= OnItemPropertyChanged;
            _listenedItems.Remove(item);
        }
        foreach (var item in (Items ?? []).Where(i => !_listenedItems.Contains(i))) Listen(item);
        if (Selected != null && Items?.Contains(Selected) != true) Selected = null;
        if (_dragged != null && Items?.Contains(_dragged) != true) EndGesture();
        InvalidateVisual();
    }



    private void OnItemPropertyChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();



    // drawing



    public override void Render(DrawingContext context)
    {
        var k = Scale;
        context.FillRectangle(Fill ?? Brushes.Transparent, new Rect(Bounds.Size));
        context.DrawRectangle(new Pen(EdgeBrush ?? Brushes.Gray, 1), new Rect(Bounds.Size).Deflate(0.5));

        var items = Items ?? [];
        foreach (var item in items.Reverse())
        {
            if (!item.CanGrab) continue;
            var corners = Corners(item.Rect).Select(p => p * k).ToArray();
            var brush = item == Selected ? SelectedBrush : item.IsDisabled ? OffBrush : BoxBrush;
            DrawOutline(context, corners, new Pen(brush ?? Brushes.Gray, item == Selected ? 2 : 1));

            var label = new FormattedText(item.Name, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 11,
                item.IsDisabled ? OffBrush ?? Brushes.Gray : LabelBrush ?? Brushes.Gray);
            var top = corners.OrderBy(c => c.Y).ThenBy(c => c.X).First();
            context.DrawText(label, new Point(Math.Max(2, top.X + 3), Math.Max(1, top.Y + 2)));
        }

        // the snap lines
        var guide = new Pen(SelectedBrush ?? Brushes.Purple, 1, new DashStyle([4, 3], 0));
        foreach (var (vertical, at) in _guides)
        {
            if (vertical) context.DrawLine(guide, new Point(at * k, 0), new Point(at * k, Bounds.Height));
            else context.DrawLine(guide, new Point(0, at * k), new Point(Bounds.Width, at * k));
        }

        // the selected one's handles: its corners and sides, and the turn handle above its top
        if (Selected is not { } selected || !selected.CanGrab) return;
        var handleFill = Fill ?? Brushes.Transparent;
        var handlePen = new Pen(SelectedBrush ?? Brushes.Purple, 1.5);
        foreach (var (_, _, at) in Handles(selected.Rect))
            context.DrawRectangle(handleFill, handlePen, new Rect(at.X - HandleSize / 2, at.Y - HandleSize / 2, HandleSize, HandleSize));
        var (topMiddle, turn) = TurnHandle(selected.Rect);
        context.DrawLine(handlePen, topMiddle, turn);
        context.DrawEllipse(handleFill, handlePen, turn, HandleSize / 2 + 1, HandleSize / 2 + 1);
    }



    private static void DrawOutline(DrawingContext context, Point[] corners, Pen pen)
    {
        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(corners[0], false);
            foreach (var corner in corners.Skip(1)) g.LineTo(corner);
            g.EndFigure(true);
        }
        context.DrawGeometry(null, pen, geometry);
    }



    // the pointer



    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed) return;
        Focus();
        e.Handled = true;

        var screen = point.Position;
        var at = screen / Scale;

        // the selected one's handles first (they stick out past its box)
        if (Selected is { } selected && selected.CanGrab)
        {
            if (Distance(TurnHandle(selected.Rect).Handle, screen) <= HandleReach)
            {
                var middle = Middle(selected.Rect);
                Begin(Gesture.Rotate, selected, at, e);
                _startAngle = Math.Atan2(at.Y - middle.Y, at.X - middle.X) * 180 / Math.PI;
                return;
            }
            foreach (var (x, y, handle) in Handles(selected.Rect))
                if (Distance(handle, screen) <= HandleReach)
                {
                    Begin(Gesture.Resize, selected, at, e);
                    (_handleX, _handleY) = (x, y);
                    return;
                }
        }

        // then the boxes, front first
        var hit = (Items ?? []).FirstOrDefault(i => i.CanGrab && Contains(i.Rect, at));
        Selected = hit;
        if (hit != null) Begin(Gesture.Pending, hit, at, e);
    }



    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var screen = e.GetPosition(this);
        var at = screen / Scale;
        if (_gesture == Gesture.None || _dragged == null)
        {
            Cursor = CursorAt(screen, at);
            return;
        }

        var snap = Snaps && !e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (_gesture == Gesture.Pending)
        {
            if (Distance(at * Scale, _startPoint * Scale) < DragStart) return;
            _gesture = Gesture.Move;
        }

        _guides.Clear();
        var box = _gesture switch
        {
            Gesture.Move => Moved(at, snap),
            Gesture.Resize => Resized(at, snap, shift),
            _ => Turned(at, snap, shift),
        };
        _dragged.SetBox(box);
        InvalidateVisual();
    }



    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_gesture != Gesture.None) e.Handled = true;
        EndGesture();
        e.Pointer.Capture(null);
    }



    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        EndGesture();
    }



    // Escape puts back a drag, arrows nudge the selected one
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape && _dragged != null && _gesture != Gesture.None)
        {
            _dragged.SetBox(_start);
            EndGesture();
            e.Handled = true;
            return;
        }

        if (Selected is not { } selected || !selected.CanGrab || _gesture != Gesture.None) return;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1;
        var (dx, dy) = e.Key switch { Key.Left => (-step, 0), Key.Right => (step, 0), Key.Up => (0, -step), Key.Down => (0, step), _ => (0, 0) };
        if (dx == 0 && dy == 0) return;
        var box = selected.Box;
        selected.SetBox(box with { X = box.X + dx, Y = box.Y + dy });
        e.Handled = true;
    }



    private void Begin(Gesture gesture, WidgetRegionViewModel item, Point at, PointerPressedEventArgs e)
    {
        _gesture = gesture;
        _dragged = item;
        _start = item.Box;
        _startPoint = at;
        e.Pointer.Capture(this);
        StreamAssist.Shell.GlobalContext.UndoHistory?.Hold(); // the whole drag is one undo step
    }



    private void EndGesture()
    {
        if (_gesture != Gesture.None) StreamAssist.Shell.GlobalContext.UndoHistory?.Release();
        _gesture = Gesture.None;
        _dragged = null;
        _guides.Clear();
        InvalidateVisual();
    }



    // the gestures: what the dragged box becomes



    private WidgetBox Moved(Point at, bool snap)
    {
        var box = _start with { X = _start.X + at.X - _startPoint.X, Y = _start.Y + at.Y - _startPoint.Y };
        if (!snap) return box;

        var (left, top, right, bottom) = Bounding(box);
        var dx = SnapShift([left, (left + right) / 2, right], XTargets(), true);
        var dy = SnapShift([top, (top + bottom) / 2, bottom], YTargets(), false);
        return box with { X = box.X + dx, Y = box.Y + dy };
    }



    // in the box's own turned frame: the opposite side or corner stays put
    private WidgetBox Resized(Point at, bool snap, bool shift)
    {
        var start = _start;
        var middle = Middle(start);
        var local = Rotate(at - middle, -start.Rotation);
        var (anchorX, anchorY) = (-_handleX * start.Width / 2, -_handleY * start.Height / 2);
        var width = _handleX != 0 ? Math.Max(WidgetBox.MinSize, _handleX * (local.X - anchorX)) : start.Width;
        var height = _handleY != 0 ? Math.Max(WidgetBox.MinSize, _handleY * (local.Y - anchorY)) : start.Height;

        if (shift && _handleX != 0 && _handleY != 0)
        {
            var scale = Math.Max(width / start.Width, height / start.Height);
            (width, height) = (start.Width * scale, start.Height * scale);
        }
        else if (snap && start.Rotation == 0)
        {
            // an unturned box's moving edges snap (its fixed ones stay where they are)
            if (_handleX != 0)
            {
                var edge = middle.X + anchorX + _handleX * width;
                width = Math.Max(WidgetBox.MinSize, width + _handleX * SnapShift([edge], XTargets(), true));
            }
            if (_handleY != 0)
            {
                var edge = middle.Y + anchorY + _handleY * height;
                height = Math.Max(WidgetBox.MinSize, height + _handleY * SnapShift([edge], YTargets(), false));
            }
        }

        var newMiddle = middle + Rotate(new Point(_handleX != 0 ? anchorX + _handleX * width / 2 : 0, _handleY != 0 ? anchorY + _handleY * height / 2 : 0), start.Rotation);
        return start with { X = newMiddle.X - width / 2, Y = newMiddle.Y - height / 2, Width = width, Height = height };
    }



    private WidgetBox Turned(Point at, bool snap, bool shift)
    {
        var middle = Middle(_start);
        var angle = _start.Rotation + Math.Atan2(at.Y - middle.Y, at.X - middle.X) * 180 / Math.PI - _startAngle;
        if (shift) angle = Math.Round(angle / 15) * 15;
        else if (snap)
        {
            var square = Math.Round(angle / 90) * 90;
            if (Math.Abs(angle - square) < 4) angle = square;
        }
        return _start with { Rotation = angle };
    }



    // how far to shift so the nearest of the moving lines meets the nearest target (0: none near enough); the lines it
    // meets are shown
    private double SnapShift(double[] moving, IReadOnlyList<double> targets, bool vertical)
    {
        var reach = SnapReach / Scale;
        var best = (Shift: 0.0, Distance: double.MaxValue, At: 0.0);
        foreach (var line in moving)
            foreach (var target in targets)
                if (Math.Abs(target - line) < Math.Min(reach, best.Distance)) best = (target - line, Math.Abs(target - line), target);
        if (best.Distance == double.MaxValue) return 0;
        _guides.Add((vertical, best.At));
        return best.Shift;
    }



    // the canvas's sides and middle, and every other box's sides and middle
    private List<double> XTargets() => Targets(true);
    private List<double> YTargets() => Targets(false);

    private List<double> Targets(bool across)
    {
        var size = across ? CanvasWidth : CanvasHeight;
        var targets = new List<double> { 0, size / 2, size };
        foreach (var item in (Items ?? []).Where(i => i != _dragged && i.CanGrab))
        {
            var (left, top, right, bottom) = Bounding(item.Rect);
            targets.AddRange(across ? [left, (left + right) / 2, right] : [top, (top + bottom) / 2, bottom]);
        }
        return targets;
    }



    // the shape of things



    private static Point Middle(WidgetBox box) => new(box.X + box.Width / 2, box.Y + box.Height / 2);



    private static Point Rotate(Point p, double degrees)
    {
        var (sin, cos) = Math.SinCos(degrees * Math.PI / 180);
        return new(p.X * cos - p.Y * sin, p.X * sin + p.Y * cos);
    }



    // its corners in the canvas (top left, top right, bottom right, bottom left, before it's turned)
    private static Point[] Corners(WidgetBox box)
    {
        var middle = Middle(box);
        var (w, h) = (box.Width / 2, box.Height / 2);
        return [.. new[] { new Point(-w, -h), new Point(w, -h), new Point(w, h), new Point(-w, h) }.Select(p => middle + Rotate(p, box.Rotation))];
    }



    // the smallest unturned rectangle round it
    private static (double Left, double Top, double Right, double Bottom) Bounding(WidgetBox box)
    {
        var corners = Corners(box);
        return (corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y));
    }



    private static bool Contains(WidgetBox box, Point at)
    {
        var local = Rotate(at - Middle(box), -box.Rotation);
        return Math.Abs(local.X) <= box.Width / 2 && Math.Abs(local.Y) <= box.Height / 2;
    }



    // the eight resize handles, on screen: which way each pulls, and where it is
    private IEnumerable<(int X, int Y, Point At)> Handles(WidgetBox box)
    {
        var middle = Middle(box);
        for (var y = -1; y <= 1; y++)
            for (var x = -1; x <= 1; x++)
                if (x != 0 || y != 0)
                    yield return (x, y, (middle + Rotate(new Point(x * box.Width / 2, y * box.Height / 2), box.Rotation)) * Scale);
    }



    // the turn handle, on screen: the middle of its top, and the handle above it
    private (Point TopMiddle, Point Handle) TurnHandle(WidgetBox box)
    {
        var k = Scale;
        var middle = Middle(box);
        var topMiddle = (middle + Rotate(new Point(0, -box.Height / 2), box.Rotation)) * k;
        var up = Rotate(new Point(0, -1), box.Rotation);
        return (topMiddle, topMiddle + up * RotateGap);
    }



    private Cursor? CursorAt(Point screen, Point at)
    {
        if (Selected is { } selected && selected.CanGrab)
        {
            if (Distance(TurnHandle(selected.Rect).Handle, screen) <= HandleReach) return new Cursor(StandardCursorType.Hand);
            foreach (var (x, y, handle) in Handles(selected.Rect))
                if (Distance(handle, screen) <= HandleReach)
                    return new Cursor(x == 0 ? StandardCursorType.SizeNorthSouth : y == 0 ? StandardCursorType.SizeWestEast
                        : x == y ? StandardCursorType.TopLeftCorner : StandardCursorType.TopRightCorner);
        }
        return (Items ?? []).Any(i => i.CanGrab && Contains(i.Rect, at)) ? new Cursor(StandardCursorType.SizeAll) : null;
    }



    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
}
