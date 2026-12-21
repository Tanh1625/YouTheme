using System.Text.Json.Serialization;

namespace GlassDesk.Core.Models;

/// <summary>
/// Controls how the native Windows taskbar behaves while GlassDesk is running.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TaskbarMode
{
    Keep,
    AutoHide,
    HideNative
}

/// <summary>
/// Controls the DWM glass composition mode used across GlassDesk windows.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum GlassStyle
{
    CrystalGlass,
    ClearBlur,
    Acrylic
}

/// <summary>
/// Controls the lyric line transition animation on Dynamic Island.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LyricAnimationStyle
{
    Fade,
    SlideUp,
    ScalePop,
    Typewriter,
    GlowBlur,
    Instant
}

/// <summary>
/// Controls how lyrics are visually arranged on screen (frameless multi-line, word-karaoke, or compact pill).
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum LyricLayoutStyle
{
    FloatingMultiLine,
    FloatingKaraoke,
    CompactPill
}

/// <summary>
/// Controls the desktop clock visual layout style.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ClockStyle
{
    ModernStacked,
    MinimalInline,
    EditorialSplit,
    GlassCard
}

/// <summary>
/// Persistent placement, size, pin, and visibility settings for a single widget window.
/// </summary>
public sealed class WidgetPlacement
{
    public bool Enabled { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = false;
    public bool Pinned { get; set; } = false;
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public double Scale { get; set; } = 1.0;

    public WidgetPlacement Clone() => new()
    {
        Enabled = Enabled,
        AlwaysOnTop = AlwaysOnTop,
        Pinned = Pinned,
        Left = Left,
        Top = Top,
        Width = Width,
        Height = Height,
        Scale = Scale
    };
}

/// <summary>
/// Named visual layout preset capturing font, glass style, tint, and all widget placements.
/// </summary>
public sealed class LayoutPreset
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Mặc định";
    public string FontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";
    public string ClockFontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";
    public ClockStyle ClockStyle { get; set; } = ClockStyle.ModernStacked;
    public GlassStyle GlassStyle { get; set; } = GlassStyle.ClearBlur;
    public LyricAnimationStyle LyricAnimationStyle { get; set; } = LyricAnimationStyle.Fade;
    public LyricLayoutStyle LyricLayoutStyle { get; set; } = LyricLayoutStyle.FloatingMultiLine;
    public string LyricHighlightColor { get; set; } = "#FF78D8FF";
    public string LyricTextColor { get; set; } = "#FFEBF0F6";
    public bool DockAlwaysVisible { get; set; } = false;
    public uint AcrylicTintColor { get; set; } = 0x18FFFFFF;

    public WidgetPlacement DynamicIsland { get; set; } = new() { AlwaysOnTop = true };
    public WidgetPlacement Clock { get; set; } = new();
    public WidgetPlacement MediaCard { get; set; } = new();
    public WidgetPlacement SystemMonitor { get; set; } = new();
    public WidgetPlacement FileHub { get; set; } = new();
    public WidgetPlacement FloatingDock { get; set; } = new();
}

/// <summary>
/// Represents a pinned shortcut shown on the Floating Glass Dock.
/// </summary>
public sealed class DockPinItem
{
    public string Name { get; set; } = string.Empty;
    public string TargetPath { get; set; } = string.Empty;
    public string Arguments { get; set; } = string.Empty;
}

/// <summary>
/// Represents a custom pinned folder in the File Hub sidebar.
/// </summary>
public sealed class PinnedFolderItem
{
    public string Name { get; set; } = string.Empty;
    public string FolderPath { get; set; } = string.Empty;
}

/// <summary>
/// Root application configuration serialized to %AppData%\GlassDesk\settings.json.
/// </summary>
public sealed class AppSettings
{
    public bool LockWidgets { get; set; } = true;
    public bool AutoStartWithWindows { get; set; } = false;
    public bool PauseOnFullscreen { get; set; } = true;
    public bool EnableLyricsLookup { get; set; } = true;
    public bool Use24HourClock { get; set; } = true;
    public bool ShowLunarDate { get; set; } = true;
    public bool SyncDockWithWindowsTaskbar { get; set; } = true;
    public bool UseClearBlurBehind { get; set; } = true;
    public GlassStyle GlassStyle { get; set; } = GlassStyle.ClearBlur;
    public LyricAnimationStyle LyricAnimationStyle { get; set; } = LyricAnimationStyle.Fade;
    public LyricLayoutStyle LyricLayoutStyle { get; set; } = LyricLayoutStyle.FloatingMultiLine;
    public string LyricHighlightColor { get; set; } = "#FF78D8FF";
    public string LyricTextColor { get; set; } = "#FFEBF0F6";
    public bool DockAlwaysVisible { get; set; } = false;
    public string FontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";
    public string ClockFontFamily { get; set; } = "Segoe UI Variable Display, Segoe UI";
    public ClockStyle ClockStyle { get; set; } = ClockStyle.ModernStacked;
    public string Language { get; set; } = "vi";
    public TaskbarMode TaskbarMode { get; set; } = TaskbarMode.HideNative;

    /// <summary>
    /// ABGR tint color passed to SetWindowCompositionAttribute / glass tint alpha (0xAABBGGRR).
    /// </summary>
    public uint AcrylicTintColor { get; set; } = 0x18FFFFFF;

    public WidgetPlacement DynamicIsland { get; set; } = new() { AlwaysOnTop = true };
    public WidgetPlacement Clock { get; set; } = new();
    public WidgetPlacement MediaCard { get; set; } = new();
    public WidgetPlacement SystemMonitor { get; set; } = new();
    public WidgetPlacement FileHub { get; set; } = new();
    public WidgetPlacement FloatingDock { get; set; } = new();

    public string ActivePresetId { get; set; } = "default";
    public List<LayoutPreset> Presets { get; set; } = new();

    public List<DockPinItem> DockPins { get; set; } = new();
    public List<PinnedFolderItem> CustomFavorites { get; set; } = new();
}
