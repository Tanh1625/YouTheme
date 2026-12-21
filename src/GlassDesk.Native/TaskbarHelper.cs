using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using GlassDesk.Core.Models;
using Microsoft.Win32;

namespace GlassDesk.Native;

/// <summary>
/// Safely manages Windows Taskbar visibility/auto-hide, startup registry entry, and global hotkeys.
/// </summary>
public static class TaskbarHelper
{
    private const uint ABM_GETSTATE = 0x00000004;
    private const uint ABM_SETSTATE = 0x0000000A;
    private const int ABS_AUTOHIDE = 0x0000001;
    private const int ABS_ALWAYSONTOP = 0x0000002;
    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int left, top, right, bottom;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private const int SM_CYSCREEN = 1;

    private static bool _hasModifiedTaskbar;
    private static int _originalState = ABS_ALWAYSONTOP;
    private static bool _isTempRevealedByHover;

    public static void ApplyMode(TaskbarMode mode)
    {
        if (!_hasModifiedTaskbar)
        {
            _originalState = GetTaskbarState();
        }

        switch (mode)
        {
            case TaskbarMode.Keep:
                RestoreOriginalState();
                break;

            case TaskbarMode.AutoHide:
                SetTrayVisibility(true);
                SetTaskbarState(ABS_AUTOHIDE);
                _hasModifiedTaskbar = true;
                break;

            case TaskbarMode.HideNative:
                SetTaskbarState(ABS_AUTOHIDE);
                SetTrayVisibility(false);
                _hasModifiedTaskbar = true;
                break;
        }
    }

    /// <summary>
    /// Keeps Shell_TrayWnd hidden strictly in HideNative mode; in AutoHide mode reports whether native Taskbar is popped open.
    /// </summary>
    public static bool UpdateTaskbarHoverReveal(TaskbarMode mode)
    {
        if (mode == TaskbarMode.AutoHide)
        {
            return IsAutoHideTaskbarExpanded();
        }

        if (mode == TaskbarMode.HideNative)
        {
            _isTempRevealedByHover = false;
            EnsureHiddenIfNeeded(mode);
        }

        return false;
    }

    public static void EnsureHiddenIfNeeded(TaskbarMode mode)
    {
        if (mode != TaskbarMode.HideNative || _isTempRevealedByHover)
        {
            return;
        }

        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero && IsWindowVisible(tray))
        {
            ShowWindow(tray, SW_HIDE);
        }

        IntPtr secondaryTray = FindWindow("Shell_SecondaryTrayWnd", null);
        if (secondaryTray != IntPtr.Zero && IsWindowVisible(secondaryTray))
        {
            ShowWindow(secondaryTray, SW_HIDE);
        }
    }

    /// <summary>
    /// Returns true when Windows Auto-Hide Taskbar is currently popped up on hover.
    /// </summary>
    public static bool IsAutoHideTaskbarExpanded()
    {
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !IsWindowVisible(tray) || !GetWindowRect(tray, out var rc))
        {
            return false;
        }

        int screenH = GetSystemMetrics(SM_CYSCREEN);
        return screenH > 0 && rc.top < screenH - 12;
    }

    /// <summary>
    /// Always restores Windows Taskbar visibility and non-autohide docked state on exit or emergency hotkey.
    /// </summary>
    public static void RestoreOriginalState()
    {
        if (_hasModifiedTaskbar)
        {
            int targetState = (_originalState & ABS_AUTOHIDE) != 0 ? ABS_ALWAYSONTOP : _originalState;
            SetTaskbarState(targetState == 0 ? ABS_ALWAYSONTOP : targetState);
            _hasModifiedTaskbar = false;
        }
        else
        {
            SetTaskbarState(ABS_ALWAYSONTOP);
        }

        SetTrayVisibility(true);
    }

    private static void SetTrayVisibility(bool visible)
    {
        int cmd = visible ? SW_SHOW : SW_HIDE;
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray != IntPtr.Zero)
        {
            ShowWindow(tray, cmd);
        }

        IntPtr secondaryTray = FindWindow("Shell_SecondaryTrayWnd", null);
        if (secondaryTray != IntPtr.Zero)
        {
            ShowWindow(secondaryTray, cmd);
        }
    }

    private static int GetTaskbarState()
    {
        var data = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>() };
        return (int)SHAppBarMessage(ABM_GETSTATE, ref data);
    }

    private static void SetTaskbarState(int state)
    {
        IntPtr tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero)
        {
            return;
        }

        var data = new APPBARDATA
        {
            cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
            hWnd = tray,
            lParam = new IntPtr(state)
        };
        SHAppBarMessage(ABM_SETSTATE, ref data);
    }
}

/// <summary>
/// Registers or removes the current executable from HKCU Windows Run startup.
/// </summary>
public static class StartupHelper
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "GlassDesk";

    public static void SetAutoStart(bool enable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key is null)
        {
            return;
        }

        if (enable)
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath))
            {
                key.SetValue(AppName, $"\"{exePath}\"");
            }
        }
        else
        {
            key.DeleteValue(AppName, throwOnMissingValue: false);
        }
    }
}

/// <summary>
/// Registers global hotkeys (Alt+Space for File Hub toggle, Ctrl+Alt+Shift+T for Taskbar restore).
/// </summary>
public sealed class GlobalHotkeyHelper : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const uint MOD_ALT = 0x0001;
    private const uint MOD_CONTROL = 0x0002;
    private const uint MOD_SHIFT = 0x0004;
    private const uint VK_SPACE = 0x20;
    private const uint VK_T = 0x54;

    private const int HotkeyFileHubId = 9001;
    private const int HotkeyRestoreTaskbarId = 9002;

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    private HwndSource? _source;
    private Action? _onToggleFileHub;
    private Action? _onEmergencyRestoreTaskbar;

    public void Initialize(Window hostWindow, Action onToggleFileHub, Action onEmergencyRestoreTaskbar)
    {
        _onToggleFileHub = onToggleFileHub;
        _onEmergencyRestoreTaskbar = onEmergencyRestoreTaskbar;

        void Register()
        {
            var hwnd = new WindowInteropHelper(hostWindow).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            _source = HwndSource.FromHwnd(hwnd);
            _source?.AddHook(WndProc);
            RegisterHotKey(hwnd, HotkeyFileHubId, MOD_ALT, VK_SPACE);
            RegisterHotKey(hwnd, HotkeyRestoreTaskbarId, MOD_CONTROL | MOD_ALT | MOD_SHIFT, VK_T);
        }

        if (new WindowInteropHelper(hostWindow).Handle != IntPtr.Zero)
        {
            Register();
        }
        else
        {
            hostWindow.SourceInitialized += (_, _) => Register();
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (id == HotkeyFileHubId)
            {
                _onToggleFileHub?.Invoke();
                handled = true;
            }
            else if (id == HotkeyRestoreTaskbarId)
            {
                _onEmergencyRestoreTaskbar?.Invoke();
                handled = true;
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_source is not null)
        {
            UnregisterHotKey(_source.Handle, HotkeyFileHubId);
            UnregisterHotKey(_source.Handle, HotkeyRestoreTaskbarId);
            _source.RemoveHook(WndProc);
            _source = null;
        }
    }
}
