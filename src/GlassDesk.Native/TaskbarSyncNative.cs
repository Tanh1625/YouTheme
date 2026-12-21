using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace GlassDesk.Native;

/// <summary>
/// Represents an individual open window associated with a Taskbar item.
/// </summary>
public sealed record TaskbarWindowInfo(IntPtr Hwnd, string Title);

/// <summary>
/// Represents a pinned or currently open item mirrored from the Windows 11 Taskbar.
/// </summary>
public sealed class TaskbarSyncEntry
{
    public string Key { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string ParsingPath { get; init; } = string.Empty;
    public byte[]? PidlBytes { get; init; }
    public bool IsPinned { get; init; }
    public bool IsRunning { get; init; }
    public bool IsForeground { get; init; }
    public IntPtr WindowHandle { get; init; }
    public IReadOnlyList<TaskbarWindowInfo> OpenWindows { get; init; } = Array.Empty<TaskbarWindowInfo>();
    public BitmapSource? Icon { get; init; }
}

/// <summary>
/// Reads Windows 11 Taskbar pinned items (Taskband\Favorites PIDLs), active Taskbar windows,
/// extracts real Shell/Taskbar icons, activates/toggles windows, and opens the Windows Start Menu.
/// </summary>
public static class TaskbarSyncNative
{
    private const string TaskbandKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";

    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_LWIN = 0x5B;

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int WS_EX_APPWINDOW = 0x00040000;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;
    private const int SW_SHOW = 5;
    private const uint SEE_MASK_IDLIST = 0x00000004;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    private const uint WM_CLOSE = 0x0010;
    private const int WM_GETICON = 0x007F;
    private static readonly IntPtr ICON_BIG = new(1);
    private static readonly IntPtr ICON_SMALL2 = new(2);
    private const int GCLP_HICON = -14;

    private static readonly Guid IID_IShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly ConcurrentDictionary<string, BitmapSource> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly int SelfPid = Environment.ProcessId;

    private enum SIGDN : uint
    {
        SIGDN_NORMALDISPLAY = 0x00000000,
        SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000
    }

    [Flags]
    private enum SIIGBF : uint
    {
        SIIGBF_RESIZETOFIT = 0x00,
        SIIGBF_BIGGERSIZEOK = 0x01,
        SIIGBF_ICONONLY = 0x04
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public KEYBDINPUT ki;
        [FieldOffset(0)]
        public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        public string? lpVerb;
        public string? lpFile;
        public string? lpParameters;
        public string? lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        public string? lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIconOrMonitor;
        public IntPtr hProcess;
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(SIGDN sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("shell32.dll", PreserveSig = true)]
    private static extern int SHCreateItemFromIDList(IntPtr pidl, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string pszPath, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IShellItem ppv);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO lpExecInfo);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static extern IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Synthesizes a Windows key press to open the Windows 11 Start Menu.
    /// </summary>
    public static void OpenWindowsStartMenu()
    {
        var inputs = new INPUT[]
        {
            new()
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_LWIN } }
            },
            new()
            {
                type = INPUT_KEYBOARD,
                U = new InputUnion { ki = new KEYBDINPUT { wVk = VK_LWIN, dwFlags = KEYEVENTF_KEYUP } }
            }
        };

        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    /// <summary>
    /// Reads pinned Taskbar items in Windows 11 Taskbar order and merges currently running Taskbar windows.
    /// Must be called on an STA thread (WPF Dispatcher) so Shell COM icon extraction succeeds cleanly.
    /// </summary>
    public static IReadOnlyList<TaskbarSyncEntry> GetSyncedTaskbarItems()
    {
        var pinned = ReadPinnedTaskbandItems();
        var runningWindows = EnumerateTaskbarWindows();
        IntPtr foreground = GetForegroundWindow();

        var matchedWindows = new HashSet<IntPtr>();
        var result = new List<TaskbarSyncEntry>();

        foreach (var pin in pinned)
        {
            var matched = FindMatchingWindows(pin, runningWindows, matchedWindows);
            var openList = new List<TaskbarWindowInfo>();
            IntPtr primaryHwnd = IntPtr.Zero;
            foreach (var w in matched)
            {
                matchedWindows.Add(w.Hwnd);
                openList.Add(new TaskbarWindowInfo(w.Hwnd, w.Title));
                if (primaryHwnd == IntPtr.Zero || w.Hwnd == foreground)
                {
                    primaryHwnd = w.Hwnd;
                }
            }

            result.Add(new TaskbarSyncEntry
            {
                Key = pin.Key,
                DisplayName = pin.DisplayName,
                ParsingPath = pin.ParsingPath,
                PidlBytes = pin.PidlBytes,
                IsPinned = true,
                IsRunning = primaryHwnd != IntPtr.Zero,
                IsForeground = primaryHwnd != IntPtr.Zero && primaryHwnd == foreground,
                WindowHandle = primaryHwnd,
                OpenWindows = openList,
                Icon = pin.Icon
            });
        }

        // Append open non-pinned apps grouped by process path / AppName, matching real Taskbar behavior.
        var groupedOpen = new Dictionary<string, (List<TaskbarWindowInfo> Windows, string ExePath)>(StringComparer.OrdinalIgnoreCase);
        foreach (var win in runningWindows)
        {
            if (matchedWindows.Contains(win.Hwnd))
            {
                continue;
            }

            string groupKey = !string.IsNullOrEmpty(win.ExePath) ? win.ExePath : win.Title;
            if (!groupedOpen.TryGetValue(groupKey, out var group))
            {
                group = (new List<TaskbarWindowInfo>(), win.ExePath);
                groupedOpen[groupKey] = group;
            }
            group.Windows.Add(new TaskbarWindowInfo(win.Hwnd, win.Title));
        }

        foreach (var kvp in groupedOpen)
        {
            var open = kvp.Value;
            var primary = open.Windows.FirstOrDefault(w => w.Hwnd == foreground) ?? open.Windows[0];
            string name = !string.IsNullOrEmpty(open.ExePath)
                ? Path.GetFileNameWithoutExtension(open.ExePath)
                : primary.Title;

            var icon = (!string.IsNullOrEmpty(open.ExePath) ? GetSharpIconFromPath(open.ExePath) : null)
                       ?? GetWindowIcon(primary.Hwnd);

            result.Add(new TaskbarSyncEntry
            {
                Key = kvp.Key,
                DisplayName = string.IsNullOrWhiteSpace(primary.Title) ? name : primary.Title,
                ParsingPath = open.ExePath,
                IsPinned = false,
                IsRunning = true,
                IsForeground = primary.Hwnd == foreground,
                WindowHandle = primary.Hwnd,
                OpenWindows = open.Windows,
                Icon = icon
            });
        }

        return result;
    }

    public static void ActivateOrLaunch(TaskbarSyncEntry entry)
    {
        if (entry.WindowHandle != IntPtr.Zero)
        {
            ActivateOrToggleWindow(entry.WindowHandle);
            return;
        }

        if (!string.IsNullOrWhiteSpace(entry.ParsingPath) &&
            (File.Exists(entry.ParsingPath) || Directory.Exists(entry.ParsingPath)))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = entry.ParsingPath,
                    UseShellExecute = true
                });
                return;
            }
            catch
            {
                // Fall back to PIDL execution below.
            }
        }

        if (entry.PidlBytes is { Length: > 0 })
        {
            LaunchByPidl(entry.PidlBytes);
        }
    }

    public static void ActivateOrToggleWindow(IntPtr hwnd, bool forceActivateOnly = false)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        IntPtr fg = GetForegroundWindow();
        if (!forceActivateOnly && fg == hwnd && !IsIconic(hwnd))
        {
            ShowWindow(hwnd, SW_MINIMIZE);
            return;
        }

        if (IsIconic(hwnd))
        {
            ShowWindow(hwnd, SW_RESTORE);
        }
        else
        {
            ShowWindow(hwnd, SW_SHOW);
        }
        SetForegroundWindow(hwnd);
    }

    public static void CloseWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    public static BitmapSource? GetSharpIconFromPath(string path, int size = 48)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (IconCache.TryGetValue(path, out var cached))
        {
            return cached;
        }

        if (SHCreateItemFromParsingName(path, IntPtr.Zero, IID_IShellItem, out var item) == 0 && item is not null)
        {
            try
            {
                var bmp = ExtractShellItemImage(item, size);
                if (bmp is not null)
                {
                    IconCache.TryAdd(path, bmp);
                    return bmp;
                }
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }

        return null;
    }

    private static List<TaskbarSyncEntry> ReadPinnedTaskbandItems()
    {
        var list = new List<TaskbarSyncEntry>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(TaskbandKeyPath);
            if (key?.GetValue("Favorites") is not byte[] bytes || bytes.Length < 6)
            {
                return FallbackUserPinnedFolder();
            }

            int pos = 0;
            while (pos + 5 < bytes.Length)
            {
                byte flag = bytes[pos];
                if (flag == 0xFF)
                {
                    break;
                }

                int len = BitConverter.ToInt32(bytes, pos + 1);
                if (len <= 0 || pos + 5 + len > bytes.Length)
                {
                    break;
                }

                var pidlBytes = new byte[len];
                Buffer.BlockCopy(bytes, pos + 5, pidlBytes, 0, len);
                pos += 5 + len;

                var entry = DecodePidlEntry(pidlBytes);
                if (entry is not null)
                {
                    list.Add(entry);
                }
            }
        }
        catch
        {
            return FallbackUserPinnedFolder();
        }

        return list.Count > 0 ? list : FallbackUserPinnedFolder();
    }

    private static List<TaskbarSyncEntry> FallbackUserPinnedFolder()
    {
        var list = new List<TaskbarSyncEntry>();
        string dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");

        if (!Directory.Exists(dir))
        {
            return list;
        }

        foreach (var lnk in Directory.EnumerateFiles(dir, "*.lnk"))
        {
            list.Add(new TaskbarSyncEntry
            {
                Key = lnk,
                DisplayName = Path.GetFileNameWithoutExtension(lnk),
                ParsingPath = lnk,
                IsPinned = true,
                Icon = GetSharpIconFromPath(lnk) ?? ShellIconHelper.GetIcon(lnk, false)
            });
        }

        return list;
    }

    private static TaskbarSyncEntry? DecodePidlEntry(byte[] pidlBytes)
    {
        IntPtr pPidl = Marshal.AllocCoTaskMem(pidlBytes.Length);
        try
        {
            Marshal.Copy(pidlBytes, 0, pPidl, pidlBytes.Length);
            if (SHCreateItemFromIDList(pPidl, IID_IShellItem, out var item) != 0 || item is null)
            {
                return null;
            }

            try
            {
                item.GetDisplayName(SIGDN.SIGDN_NORMALDISPLAY, out string displayName);
                string parsingPath = string.Empty;
                try { item.GetDisplayName(SIGDN.SIGDN_DESKTOPABSOLUTEPARSING, out parsingPath); } catch { }

                string cacheKey = !string.IsNullOrWhiteSpace(parsingPath) ? parsingPath : displayName;
                if (!IconCache.TryGetValue(cacheKey, out var icon))
                {
                    icon = ExtractShellItemImage(item, 48);
                    if (icon is not null)
                    {
                        IconCache.TryAdd(cacheKey, icon);
                    }
                }

                return new TaskbarSyncEntry
                {
                    Key = cacheKey,
                    DisplayName = displayName,
                    ParsingPath = parsingPath,
                    PidlBytes = pidlBytes,
                    IsPinned = true,
                    Icon = icon
                };
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            Marshal.FreeCoTaskMem(pPidl);
        }
    }

    private static BitmapSource? ExtractShellItemImage(IShellItem item, int size)
    {
        if (item is not IShellItemImageFactory factory)
        {
            return null;
        }

        int hr = factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF.SIIGBF_ICONONLY | SIIGBF.SIIGBF_BIGGERSIZEOK, out IntPtr hBitmap);
        if (hr != 0 || hBitmap == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap,
                IntPtr.Zero,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        finally
        {
            DeleteObject(hBitmap);
        }
    }

    private static void LaunchByPidl(byte[] pidlBytes)
    {
        IntPtr pPidl = Marshal.AllocCoTaskMem(pidlBytes.Length);
        try
        {
            Marshal.Copy(pidlBytes, 0, pPidl, pidlBytes.Length);
            var info = new SHELLEXECUTEINFO
            {
                cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(),
                fMask = SEE_MASK_IDLIST,
                nShow = SW_SHOW,
                lpIDList = pPidl
            };
            ShellExecuteEx(ref info);
        }
        finally
        {
            Marshal.FreeCoTaskMem(pPidl);
        }
    }

    private static List<(IntPtr Hwnd, string Title, string ExePath)> EnumerateTaskbarWindows()
    {
        var list = new List<(IntPtr, string, string)>();
        var titleSb = new StringBuilder(256);
        var classSb = new StringBuilder(64);

        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            long exStyle = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
            if ((exStyle & WS_EX_TOOLWINDOW) != 0)
            {
                return true;
            }

            bool isAppWindow = (exStyle & WS_EX_APPWINDOW) != 0;
            if (!isAppWindow && GetWindow(hwnd, GW_OWNER) != IntPtr.Zero)
            {
                return true;
            }

            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == SelfPid || pid == 0)
            {
                return true;
            }

            titleSb.Clear();
            if (GetWindowText(hwnd, titleSb, titleSb.Capacity) <= 0)
            {
                return true;
            }

            classSb.Clear();
            _ = GetClassName(hwnd, classSb, classSb.Capacity);
            string cls = classSb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Windows.UI.Core.CoreWindow")
            {
                return true;
            }

            string exePath = QueryProcessExePath(pid);
            list.Add((hwnd, titleSb.ToString(), exePath));
            return true;
        }, IntPtr.Zero);

        return list;
    }

    private static List<(IntPtr Hwnd, string Title, string ExePath)> FindMatchingWindows(
        TaskbarSyncEntry pin,
        List<(IntPtr Hwnd, string Title, string ExePath)> windows,
        HashSet<IntPtr> alreadyMatched)
    {
        var matches = new List<(IntPtr, string, string)>();
        string pinName = pin.DisplayName;
        string pinFileName = Path.GetFileNameWithoutExtension(pin.ParsingPath);
        string? matchedExePath = null;

        foreach (var w in windows)
        {
            if (alreadyMatched.Contains(w.Hwnd))
            {
                continue;
            }

            string exeName = Path.GetFileNameWithoutExtension(w.ExePath);
            bool isMatch = false;

            if (!string.IsNullOrEmpty(matchedExePath) &&
                string.Equals(w.ExePath, matchedExePath, StringComparison.OrdinalIgnoreCase))
            {
                isMatch = true;
            }
            else if (string.Equals(pinName, "File Explorer", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(exeName, "explorer", StringComparison.OrdinalIgnoreCase))
            {
                isMatch = true;
            }
            else if (string.Equals(pinName, "Microsoft Edge", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(exeName, "msedge", StringComparison.OrdinalIgnoreCase))
            {
                isMatch = true;
            }
            else if (!string.IsNullOrEmpty(pinFileName) &&
                     !string.IsNullOrEmpty(exeName) &&
                     (exeName.Contains(pinFileName, StringComparison.OrdinalIgnoreCase) ||
                      pinFileName.Contains(exeName, StringComparison.OrdinalIgnoreCase)))
            {
                isMatch = true;
            }
            else if (!string.IsNullOrEmpty(pinName) &&
                     (w.Title.Contains(pinName, StringComparison.OrdinalIgnoreCase) ||
                      (!string.IsNullOrEmpty(exeName) && pinName.Contains(exeName, StringComparison.OrdinalIgnoreCase))))
            {
                isMatch = true;
            }

            if (isMatch)
            {
                matches.Add(w);
                if (string.IsNullOrEmpty(matchedExePath) && !string.IsNullOrEmpty(w.ExePath))
                {
                    matchedExePath = w.ExePath;
                }
            }
        }

        return matches;
    }

    private static string QueryProcessExePath(uint pid)
    {
        IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (hProc == IntPtr.Zero)
        {
            return string.Empty;
        }

        try
        {
            var sb = new StringBuilder(512);
            int size = sb.Capacity;
            return QueryFullProcessImageName(hProc, 0, sb, ref size) ? sb.ToString() : string.Empty;
        }
        finally
        {
            CloseHandle(hProc);
        }
    }

    private static BitmapSource? GetWindowIcon(IntPtr hwnd)
    {
        IntPtr hIcon = IntPtr.Zero;
        if (SendMessageTimeout(hwnd, WM_GETICON, ICON_BIG, IntPtr.Zero, 2, 100, out hIcon) == IntPtr.Zero || hIcon == IntPtr.Zero)
        {
            SendMessageTimeout(hwnd, WM_GETICON, ICON_SMALL2, IntPtr.Zero, 2, 100, out hIcon);
        }

        if (hIcon == IntPtr.Zero)
        {
            hIcon = GetClassLongPtr(hwnd, GCLP_HICON);
        }

        if (hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
