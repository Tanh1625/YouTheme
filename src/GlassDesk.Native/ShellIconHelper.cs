using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace GlassDesk.Native;

/// <summary>
/// Extracts and caches high-DPI Windows shell icons for files, folders, drives, and shortcuts.
/// </summary>
public static class ShellIconHelper
{
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    private static readonly ConcurrentDictionary<string, BitmapSource> IconCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Returns a frozen WPF BitmapSource for the given path, caching by path or extension.
    /// </summary>
    public static BitmapSource? GetIcon(string path, bool isDirectory)
    {
        string ext = isDirectory ? "<DIR>" : Path.GetExtension(path);
        bool usePerFileKey = isDirectory || ext is ".exe" or ".lnk" or ".ico" or "";
        string cacheKey = usePerFileKey ? path : ext;

        if (IconCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var shfi = new SHFILEINFO();
        uint flags = SHGFI_ICON | SHGFI_LARGEICON;
        uint attrs = isDirectory ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;

        if (!File.Exists(path) && !Directory.Exists(path))
        {
            flags |= SHGFI_USEFILEATTRIBUTES;
        }

        IntPtr result = SHGetFileInfo(path, attrs, ref shfi, (uint)Marshal.SizeOf<SHFILEINFO>(), flags);
        if (result == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var src = Imaging.CreateBitmapSourceFromHIcon(
                shfi.hIcon,
                Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            src.Freeze();
            IconCache.TryAdd(cacheKey, src);
            return src;
        }
        finally
        {
            DestroyIcon(shfi.hIcon);
        }
    }
}
