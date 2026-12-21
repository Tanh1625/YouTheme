using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace GlassDesk.Native;

/// <summary>
/// Detects fullscreen D3D games or borderless fullscreen apps so background animations can auto-pause.
/// </summary>
public static class FullscreenDetector
{
    private enum QUERY_USER_NOTIFICATION_STATE
    {
        QUNS_NOT_PRESENT = 1,
        QUNS_BUSY = 2,
        QUNS_RUNNING_D3D_FULL_SCREEN = 3,
        QUNS_PRESENTATION_MODE = 4,
        QUNS_ACCEPTS_NOTIFICATIONS = 5,
        QUNS_QUIET_TIME = 6,
        QUNS_APP = 7
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const int GWL_STYLE = -16;
    private const long WS_CAPTION = 0x00C00000;
    private static readonly int CurrentPid = Environment.ProcessId;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out QUERY_USER_NOTIFICATION_STATE pquns);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    /// <summary>
    /// Returns true if another process owns an exclusive or borderless fullscreen window (excluding normal titled maximized windows).
    /// </summary>
    public static bool IsOtherAppFullscreen()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(fg, out uint pid);
        if (pid == CurrentPid)
        {
            return false;
        }

        var className = new StringBuilder(64);
        _ = GetClassName(fg, className, className.Capacity);
        string cls = className.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow")
        {
            return false;
        }

        if (SHQueryUserNotificationState(out var state) == 0 &&
            state == QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN)
        {
            return true;
        }

        long style = GetWindowLongPtr(fg, GWL_STYLE).ToInt64();
        if ((style & WS_CAPTION) == WS_CAPTION)
        {
            // Normal titled window (even when maximized) should not pause widgets.
            return false;
        }

        return WindowCoversMonitor(fg);
    }

    /// <summary>
    /// Returns true if another app's window currently covers the bottom dock zone of the primary monitor.
    /// </summary>
    public static bool IsForegroundCoveringBottomDock()
    {
        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero)
        {
            return false;
        }

        _ = GetWindowThreadProcessId(fg, out uint pid);
        if (pid == CurrentPid)
        {
            return false;
        }

        var className = new StringBuilder(64);
        _ = GetClassName(fg, className, className.Capacity);
        string cls = className.ToString();
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow")
        {
            return false;
        }

        if (!GetWindowRect(fg, out var winRect))
        {
            return false;
        }

        int screenH = GetSystemMetrics(1);
        return screenH > 0 && winRect.Bottom >= screenH - 72 && (winRect.Right - winRect.Left) > 500;
    }

    public static bool IsCursorNearBottom(int thresholdPixels)
    {
        if (!GetCursorPos(out var pt))
        {
            return false;
        }

        int screenH = GetSystemMetrics(1);
        return screenH > 0 && pt.Y >= screenH - thresholdPixels;
    }

    private static bool WindowCoversMonitor(IntPtr fg)
    {
        if (!GetWindowRect(fg, out var winRect))
        {
            return false;
        }

        IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero)
        {
            return false;
        }

        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info))
        {
            return false;
        }

        return winRect.Left <= info.rcMonitor.Left &&
               winRect.Top <= info.rcMonitor.Top &&
               winRect.Right >= info.rcMonitor.Right &&
               winRect.Bottom >= info.rcMonitor.Bottom;
    }
}
