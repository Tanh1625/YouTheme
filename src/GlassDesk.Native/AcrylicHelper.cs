using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using GlassDesk.Core.Models;

namespace GlassDesk.Native;

/// <summary>
/// Applies Windows 11 hardware-accelerated DWM rounded corners and Acrylic blur behind WPF windows.
/// </summary>
public static class AcrylicHelper
{
    private enum AccentState
    {
        ACCENT_DISABLED = 0,
        ACCENT_ENABLE_GRADIENT = 1,
        ACCENT_ENABLE_TRANSPARENTGRADIENT = 2,
        ACCENT_ENABLE_BLURBEHIND = 3,
        ACCENT_ENABLE_ACRYLICBLURBEHIND = 4,
        ACCENT_INVALID_STATE = 5
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public uint AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    private enum WindowCompositionAttribute
    {
        WCA_ACCENT_POLICY = 19
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public WindowCompositionAttribute Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    private enum DwmWindowAttribute
    {
        DWMWA_WINDOW_CORNER_PREFERENCE = 33,
        DWMWA_BORDER_COLOR = 34
    }

    private enum DwmWindowCornerPreference
    {
        DWMWCP_DEFAULT = 0,
        DWMWCP_DONOTROUND = 1,
        DWMWCP_ROUND = 2,
        DWMWCP_ROUNDSMALL = 3
    }

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    /// <summary>
    /// Configures a borderless WPF window with WindowChrome and native Windows 11 DWM glass composition.
    /// </summary>
    public static void ConfigureAcrylicWindow(
        Window window,
        uint abgrTintColor = 0x0EFFFFFF,
        bool smallCorners = false,
        GlassStyle glassStyle = GlassStyle.CrystalGlass)
    {
        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        window.AllowsTransparency = false;
        window.Background = Brushes.Transparent;

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 0,
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(-1),
            ResizeBorderThickness = new Thickness(0),
            UseAeroCaptionButtons = false
        });

        void ApplyOnSourceReady()
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            {
                target.BackgroundColor = Colors.Transparent;
            }

            ApplyGlass(hwnd, abgrTintColor, glassStyle);
            ApplyRoundedCorners(hwnd, smallCorners);
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            ApplyOnSourceReady();
        }
        else
        {
            window.SourceInitialized += (_, _) => ApplyOnSourceReady();
        }
    }

    /// <summary>
    /// Re-applies DWM glass composition to an already initialized WPF window.
    /// </summary>
    public static void UpdateTint(Window? window, uint abgrTintColor, GlassStyle glassStyle = GlassStyle.CrystalGlass)
    {
        if (window is null)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero)
        {
            ApplyGlass(hwnd, abgrTintColor, glassStyle);
        }
    }

    /// <summary>
    /// Applies CrystalGlass (pure see-through transparent pane), ClearBlur (DWM BlurBehind), or Acrylic.
    /// </summary>
    public static void ApplyGlass(IntPtr hwnd, uint abgrTintColor, GlassStyle glassStyle)
    {
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
        {
            target.BackgroundColor = Colors.Transparent;
        }

        var accent = glassStyle switch
        {
            GlassStyle.CrystalGlass => new AccentPolicy
            {
                AccentState = AccentState.ACCENT_ENABLE_TRANSPARENTGRADIENT,
                AccentFlags = 2,
                GradientColor = 0x01000000,
                AnimationId = 0
            },
            GlassStyle.ClearBlur => new AccentPolicy
            {
                AccentState = AccentState.ACCENT_ENABLE_BLURBEHIND,
                AccentFlags = 0,
                GradientColor = 0,
                AnimationId = 0
            },
            _ => new AccentPolicy
            {
                AccentState = AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND,
                AccentFlags = 2,
                GradientColor = abgrTintColor,
                AnimationId = 0
            }
        };

        int size = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WindowCompositionAttribute.WCA_ACCENT_POLICY,
                SizeOfData = size,
                Data = ptr
            };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>
    /// Sets Windows 11 rounded corners and subtle translucent border color via DWM.
    /// </summary>
    public static void ApplyRoundedCorners(IntPtr hwnd, bool smallCorners = false)
    {
        int corner = (int)(smallCorners
            ? DwmWindowCornerPreference.DWMWCP_ROUNDSMALL
            : DwmWindowCornerPreference.DWMWCP_ROUND);
        _ = DwmSetWindowAttribute(hwnd, (int)DwmWindowAttribute.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));

        // Disable DWM's own opaque border so the WPF Border draws cleanly with matching corner radius.
        int borderColor = unchecked((int)0xFFFFFFFE);
        _ = DwmSetWindowAttribute(hwnd, (int)DwmWindowAttribute.DWMWA_BORDER_COLOR, ref borderColor, sizeof(int));
    }
}
