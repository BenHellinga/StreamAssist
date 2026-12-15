using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;

namespace StreamAssist.Core.Dragging;



// the mouse wheel during a drag: Windows' drag loop keeps the wheel from reaching the app, so while a drag runs a
// low-level mouse hook catches it and scrolls the innermost scroll viewer under the pointer that can still go that way.
// Only wheel turns over this window are taken (anywhere else they go on as usual), and the hook only exists during a
// drag (Start ... Dispose). Low-level hooks are called on the thread that set them, through its message loop, which the
// drag loop keeps running
public static class DragWheel
{
    // constants



    private const int LowLevelMouseHook = 14; // WH_MOUSE_LL
    private const int MouseWheel = 0x020A; // WM_MOUSEWHEEL
    private const double StepPerNotch = 50; // px scrolled per wheel notch (one notch = 120)



    // private



    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData // MSLLHOOKSTRUCT
    {
        public int X;
        public int Y;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int hookId, HookProc proc, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    private static readonly HookProc Proc = OnHook; // kept, so the delegate Windows calls is never collected
    private static IntPtr _hook;
    private static TopLevel? _window;



    // public api



    // catches the wheel over this window until the result is disposed (nothing if a drag is already doing it)
    public static IDisposable Start(TopLevel? window)
    {
        if (!OperatingSystem.IsWindows() || window == null || _hook != IntPtr.Zero) return Nothing.Instance;

        _window = window;
        _hook = SetWindowsHookEx(LowLevelMouseHook, Proc, GetModuleHandle(null), 0);
        return _hook == IntPtr.Zero ? Nothing.Instance : new Ending();
    }



    // helpers



    private static IntPtr OnHook(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message == MouseWheel && _window != null)
        {
            var info = Marshal.PtrToStructure<MouseHookData>(data);
            var notches = (short)(info.MouseData >> 16) / 120.0;
            if (TryScroll(new PixelPoint(info.X, info.Y), notches)) return 1; // taken: it was over this window
        }

        return CallNextHookEx(_hook, code, message, data);
    }



    // true if the pointer is over the window (scrolled or not, so a wheel turn that does arrive doesn't scroll twice)
    private static bool TryScroll(PixelPoint screen, double notches)
    {
        var window = _window!;
        var point = window.PointToClient(screen);
        if (point.X < 0 || point.Y < 0 || point.X > window.Bounds.Width || point.Y > window.Bounds.Height) return false;

        var step = -notches * StepPerNotch; // wheel forward (positive) scrolls up
        var hit = window.InputHitTest(point) as Visual;
        for (var scroll = hit?.FindAncestorOfType<ScrollViewer>(includeSelf: true); scroll != null; scroll = scroll.FindAncestorOfType<ScrollViewer>())
        {
            var maxY = Math.Max(scroll.Extent.Height - scroll.Viewport.Height, 0);
            var canGo = step < 0 ? scroll.Offset.Y > 0 : scroll.Offset.Y < maxY;
            if (!canGo) continue;

            scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + step, 0, maxY));
            break;
        }
        return true;
    }



    private static void Stop()
    {
        if (_hook != IntPtr.Zero) UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _window = null;
    }



    private sealed class Ending : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            Stop();
        }
    }



    private sealed class Nothing : IDisposable
    {
        public static readonly Nothing Instance = new();
        public void Dispose() { }
    }
}
