using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace GlassDesk.Native;

/// <summary>
/// Controls widget Z-order layering (Desktop-pinned, Normal, or Always-on-Top) dynamically at runtime.
/// </summary>
public static class DesktopZOrderHelper
{
    public enum WidgetLayer
    {
        DesktopPinned,
        NormalToggleable,
        AlwaysOnTop
    }

    private const int GWL_EXSTYLE = -20;
    private const int GWLP_HWNDPARENT = -8;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_NOACTIVATE = 0x08000000;
    private const int WS_EX_APPWINDOW = 0x00040000;

    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_BOTTOM = new(1);
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_NOTOPMOST = new(-2);

    private static readonly ConcurrentDictionary<IntPtr, WidgetLayer> LayerByHwnd = new();
    private static readonly ConcurrentDictionary<IntPtr, bool> HookAttached = new();

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    public static void ConfigureWindowLayer(Window window, WidgetLayer layer, bool noActivate = false)
    {
        window.ShowInTaskbar = false;
        window.Topmost = layer == WidgetLayer.AlwaysOnTop;

        void Attach()
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            long exStyle = GetWindowLongPtr64(hwnd, GWL_EXSTYLE).ToInt64();
            exStyle |= WS_EX_TOOLWINDOW;
            exStyle &= ~WS_EX_APPWINDOW;
            if (noActivate)
            {
                exStyle |= WS_EX_NOACTIVATE;
            }

            SetWindowLongPtr64(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
            ApplyLayerToHwnd(window, hwnd, layer);
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            Attach();
        }
        else
        {
            window.SourceInitialized += (_, _) => Attach();
        }

        window.Closed += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd != IntPtr.Zero)
            {
                LayerByHwnd.TryRemove(hwnd, out _);
                HookAttached.TryRemove(hwnd, out _);
            }
        };
    }

    /// <summary>
    /// Dynamically switches an active window between Desktop-pinned, Normal, and Always-on-Top only when layer changes.
    /// </summary>
    public static void SetWindowLayer(Window window, WidgetLayer layer)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            window.Topmost = layer == WidgetLayer.AlwaysOnTop;
            return;
        }

        if (LayerByHwnd.TryGetValue(hwnd, out var current) && current == layer)
        {
            return;
        }

        ApplyLayerToHwnd(window, hwnd, layer);
    }

    public static void SendToBottom(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero && LayerByHwnd.TryGetValue(hwnd, out var layer) && layer == WidgetLayer.DesktopPinned)
        {
            SendToBottom(hwnd);
        }
    }

    private static void ApplyLayerToHwnd(Window window, IntPtr hwnd, WidgetLayer layer)
    {
        LayerByHwnd[hwnd] = layer;

        if (layer == WidgetLayer.DesktopPinned)
        {
            window.Topmost = false;
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                SetWindowLongPtr64(hwnd, GWLP_HWNDPARENT, progman);
            }

            if (HookAttached.TryAdd(hwnd, true))
            {
                HwndSource.FromHwnd(hwnd)?.AddHook(DesktopBottomHook);
            }

            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SendToBottom(hwnd);
        }
        else if (layer == WidgetLayer.AlwaysOnTop)
        {
            SetWindowLongPtr64(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
            window.Topmost = true;
            SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
        else
        {
            SetWindowLongPtr64(hwnd, GWLP_HWNDPARENT, IntPtr.Zero);
            window.Topmost = false;
            SetWindowPos(hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SetWindowPos(hwnd, HWND_TOP, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private static void SendToBottom(IntPtr hwnd)
    {
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private static IntPtr DesktopBottomHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING &&
            lParam != IntPtr.Zero &&
            LayerByHwnd.TryGetValue(hwnd, out var layer) &&
            layer == WidgetLayer.DesktopPinned)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            if ((pos.flags & SWP_NOZORDER) == 0 && pos.hwndInsertAfter != HWND_BOTTOM)
            {
                pos.hwndInsertAfter = HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lParam, false);
            }
        }

        return IntPtr.Zero;
    }
}
