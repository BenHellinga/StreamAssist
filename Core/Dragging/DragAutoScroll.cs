using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace StreamAssist.Core.Dragging;



// scrolling while dragging: during a drag Windows sends no mouse wheel, so holding a drag near the top or bottom edge of
// a scroll viewer scrolls it, faster the closer to the edge. The innermost one under the pointer that can still go that
// way scrolls (a list inside a page scrolls before the page). Attached once to the window, so every tab has it
public static class DragAutoScroll
{
    // constants



    private const double Edge = 48; // how close to an edge (px) starts scrolling
    private const double MaxStep = 24; // px per tick right at the edge
    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(16);
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(250); // no drag-over for this long: the drag ended or left



    // private



    private static DispatcherTimer? _timer;
    private static ScrollViewer? _target;
    private static double _step; // px per tick, negative = up
    private static DateTime _lastDragOver;



    // public api



    public static void Attach(Control root)
    {
        root.AddHandler(DragDrop.DragOverEvent, OnDragOver, RoutingStrategies.Bubble, handledEventsToo: true);
        root.AddHandler(DragDrop.DropEvent, (_, _) => Stop(), RoutingStrategies.Bubble, handledEventsToo: true);
    }



    // helpers



    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        _lastDragOver = DateTime.UtcNow;
        _target = null;
        _step = 0;

        for (var scroll = (e.Source as Visual)?.FindAncestorOfType<ScrollViewer>(includeSelf: true); scroll != null; scroll = scroll.FindAncestorOfType<ScrollViewer>())
        {
            var y = e.GetPosition(scroll).Y;
            var height = scroll.Viewport.Height;
            var step = y < Edge ? -MaxStep * (1 - Math.Max(y, 0) / Edge)
                : y > height - Edge ? MaxStep * (1 - Math.Max(height - y, 0) / Edge)
                : 0;
            if (step == 0) continue;

            var canGo = step < 0 ? scroll.Offset.Y > 0 : scroll.Offset.Y < scroll.Extent.Height - height;
            if (!canGo) continue;

            _target = scroll;
            _step = step;
            break;
        }

        if (_target == null) return;
        _timer ??= new DispatcherTimer(Tick, DispatcherPriority.Input, OnTick);
        _timer.Start();
    }



    private static void OnTick(object? sender, EventArgs e)
    {
        if (_target == null || DateTime.UtcNow - _lastDragOver > Quiet)
        {
            Stop();
            return;
        }

        var maxY = Math.Max(_target.Extent.Height - _target.Viewport.Height, 0);
        _target.Offset = _target.Offset.WithY(Math.Clamp(_target.Offset.Y + _step, 0, maxY));
    }



    private static void Stop()
    {
        _timer?.Stop();
        _target = null;
        _step = 0;
    }
}
