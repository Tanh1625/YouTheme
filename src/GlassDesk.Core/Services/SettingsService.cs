using System.Text.Json;
using GlassDesk.Core.Models;

namespace GlassDesk.Core.Services;

/// <summary>
/// Loads, persists, and manages AppSettings and named LayoutPresets safely in %AppData%\GlassDesk\settings.json.
/// </summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsPath;
    private readonly object _sync = new();

    public AppSettings Current { get; private set; }

    public SettingsService(string? customSettingsPath = null)
    {
        _settingsPath = customSettingsPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "GlassDesk",
            "settings.json");
        Current = LoadOrCreateDefault();
    }

    public AppSettings LoadOrCreateDefault()
    {
        lock (_sync)
        {
            try
            {
                if (File.Exists(_settingsPath))
                {
                    var json = File.ReadAllText(_settingsPath);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                    if (loaded is not null)
                    {
                        EnsureDefaults(loaded);
                        Current = loaded;
                        return Current;
                    }
                }
            }
            catch
            {
                // Fall back to defaults if JSON is corrupted.
            }

            var defaults = new AppSettings();
            EnsureDefaults(defaults);
            Current = defaults;
            Save(Current);
            return Current;
        }
    }

    public void Save(AppSettings? settings = null)
    {
        lock (_sync)
        {
            if (settings is not null)
            {
                Current = settings;
            }

            EnsureDefaults(Current);

            var dir = Path.GetDirectoryName(_settingsPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var tempPath = _settingsPath + ".tmp";
            var json = JsonSerializer.Serialize(Current, JsonOptions);
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _settingsPath, overwrite: true);
        }
    }

    /// <summary>
    /// Applies a saved LayoutPreset to Current settings and sets it active.
    /// </summary>
    public void ApplyPreset(string presetId)
    {
        lock (_sync)
        {
            var preset = Current.Presets.FirstOrDefault(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
            if (preset is null)
            {
                return;
            }

            Current.ActivePresetId = preset.Id;
            Current.FontFamily = preset.FontFamily;
            Current.ClockFontFamily = string.IsNullOrWhiteSpace(preset.ClockFontFamily) ? preset.FontFamily : preset.ClockFontFamily;
            Current.ClockStyle = preset.ClockStyle;
            Current.GlassStyle = preset.GlassStyle;
            Current.LyricAnimationStyle = preset.LyricAnimationStyle;
            Current.LyricLayoutStyle = preset.LyricLayoutStyle;
            Current.LyricHighlightColor = string.IsNullOrWhiteSpace(preset.LyricHighlightColor) ? "#FF78D8FF" : preset.LyricHighlightColor;
            Current.LyricTextColor = string.IsNullOrWhiteSpace(preset.LyricTextColor) ? "#FFEBF0F6" : preset.LyricTextColor;
            Current.DockAlwaysVisible = preset.DockAlwaysVisible;
            Current.AcrylicTintColor = preset.AcrylicTintColor;

            Current.DynamicIsland = preset.DynamicIsland.Clone();
            Current.Clock = preset.Clock.Clone();
            Current.MediaCard = preset.MediaCard.Clone();
            Current.SystemMonitor = preset.SystemMonitor.Clone();
            Current.FileHub = preset.FileHub.Clone();
            Current.FloatingDock = preset.FloatingDock.Clone();

            Save(Current);
        }
    }

    /// <summary>
    /// Saves the current live layout and styling as a new named preset and activates it.
    /// </summary>
    public LayoutPreset SaveAsNewPreset(string name)
    {
        lock (_sync)
        {
            string cleanName = string.IsNullOrWhiteSpace(name) ? $"Mẫu {Current.Presets.Count + 1}" : name.Trim();
            var preset = CaptureFromCurrent(Guid.NewGuid().ToString("N"), cleanName);
            Current.Presets.Add(preset);
            Current.ActivePresetId = preset.Id;
            Save(Current);
            return preset;
        }
    }

    /// <summary>
    /// Updates the currently active preset with live layout/style changes.
    /// </summary>
    public void UpdateActivePreset()
    {
        lock (_sync)
        {
            var existing = Current.Presets.FirstOrDefault(p => string.Equals(p.Id, Current.ActivePresetId, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                return;
            }

            existing.FontFamily = Current.FontFamily;
            existing.ClockFontFamily = Current.ClockFontFamily;
            existing.ClockStyle = Current.ClockStyle;
            existing.GlassStyle = Current.GlassStyle;
            existing.LyricAnimationStyle = Current.LyricAnimationStyle;
            existing.LyricLayoutStyle = Current.LyricLayoutStyle;
            existing.LyricHighlightColor = Current.LyricHighlightColor;
            existing.LyricTextColor = Current.LyricTextColor;
            existing.DockAlwaysVisible = Current.DockAlwaysVisible;
            existing.AcrylicTintColor = Current.AcrylicTintColor;
            existing.DynamicIsland = Current.DynamicIsland.Clone();
            existing.Clock = Current.Clock.Clone();
            existing.MediaCard = Current.MediaCard.Clone();
            existing.SystemMonitor = Current.SystemMonitor.Clone();
            existing.FileHub = Current.FileHub.Clone();
            existing.FloatingDock = Current.FloatingDock.Clone();
            Save(Current);
        }
    }

    /// <summary>
    /// Deletes a custom preset (default preset is protected) and falls back to default if active.
    /// </summary>
    public bool DeletePreset(string presetId)
    {
        lock (_sync)
        {
            if (string.Equals(presetId, "default", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            int removed = Current.Presets.RemoveAll(p => string.Equals(p.Id, presetId, StringComparison.OrdinalIgnoreCase));
            if (removed == 0)
            {
                return false;
            }

            if (string.Equals(Current.ActivePresetId, presetId, StringComparison.OrdinalIgnoreCase))
            {
                ApplyPreset("default");
            }
            else
            {
                Save(Current);
            }
            return true;
        }
    }

    /// <summary>
    /// Reverts all appearance, lyric styling, glass settings, and widget placements back to factory defaults.
    /// </summary>
    public void ResetAppearanceToDefaults()
    {
        lock (_sync)
        {
            var defaults = new AppSettings();
            Current.FontFamily = defaults.FontFamily;
            Current.ClockFontFamily = defaults.ClockFontFamily;
            Current.ClockStyle = defaults.ClockStyle;
            Current.GlassStyle = defaults.GlassStyle;
            Current.UseClearBlurBehind = defaults.UseClearBlurBehind;
            Current.LyricAnimationStyle = defaults.LyricAnimationStyle;
            Current.LyricLayoutStyle = defaults.LyricLayoutStyle;
            Current.LyricHighlightColor = defaults.LyricHighlightColor;
            Current.LyricTextColor = defaults.LyricTextColor;
            Current.DockAlwaysVisible = defaults.DockAlwaysVisible;
            Current.AcrylicTintColor = defaults.AcrylicTintColor;

            Current.DynamicIsland = defaults.DynamicIsland.Clone();
            Current.Clock = defaults.Clock.Clone();
            Current.MediaCard = defaults.MediaCard.Clone();
            Current.SystemMonitor = defaults.SystemMonitor.Clone();
            Current.FileHub = defaults.FileHub.Clone();
            Current.FloatingDock = defaults.FloatingDock.Clone();

            var cleanDefault = CaptureFromCurrent("default", "Mặc định");
            int idx = Current.Presets.FindIndex(p => string.Equals(p.Id, "default", StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
            {
                Current.Presets[idx] = cleanDefault;
            }
            else
            {
                Current.Presets.Insert(0, cleanDefault);
            }

            Current.ActivePresetId = "default";
            Save(Current);
        }
    }

    private LayoutPreset CaptureFromCurrent(string id, string name) => new()
    {
        Id = id,
        Name = name,
        FontFamily = string.IsNullOrWhiteSpace(Current.FontFamily) ? "Segoe UI Variable Display, Segoe UI" : Current.FontFamily,
        ClockFontFamily = string.IsNullOrWhiteSpace(Current.ClockFontFamily) ? "Segoe UI Variable Display, Segoe UI" : Current.ClockFontFamily,
        ClockStyle = Current.ClockStyle,
        GlassStyle = Current.GlassStyle,
        LyricAnimationStyle = Current.LyricAnimationStyle,
        LyricLayoutStyle = Current.LyricLayoutStyle,
        LyricHighlightColor = Current.LyricHighlightColor,
        LyricTextColor = Current.LyricTextColor,
        DockAlwaysVisible = Current.DockAlwaysVisible,
        AcrylicTintColor = Current.AcrylicTintColor,
        DynamicIsland = Current.DynamicIsland.Clone(),
        Clock = Current.Clock.Clone(),
        MediaCard = Current.MediaCard.Clone(),
        SystemMonitor = Current.SystemMonitor.Clone(),
        FileHub = Current.FileHub.Clone(),
        FloatingDock = Current.FloatingDock.Clone()
    };

    private static void EnsureDefaults(AppSettings settings)
    {
        settings.DynamicIsland ??= new();
        settings.Clock ??= new();
        settings.MediaCard ??= new();
        settings.SystemMonitor ??= new();
        settings.FileHub ??= new();
        settings.FloatingDock ??= new();
        settings.CustomFavorites ??= new();
        settings.Presets ??= new();

        if (string.IsNullOrWhiteSpace(settings.FontFamily))
        {
            settings.FontFamily = "Segoe UI Variable Display, Segoe UI";
        }

        if (string.IsNullOrWhiteSpace(settings.ClockFontFamily))
        {
            settings.ClockFontFamily = settings.FontFamily;
        }

        if (string.IsNullOrWhiteSpace(settings.LyricHighlightColor))
        {
            settings.LyricHighlightColor = "#FF78D8FF";
        }

        if (string.IsNullOrWhiteSpace(settings.LyricTextColor))
        {
            settings.LyricTextColor = "#FFEBF0F6";
        }

        if (settings.DockPins is null || settings.DockPins.Count == 0)
        {
            settings.DockPins = CreateDefaultDockPins();
        }

        if (settings.Presets.Count == 0)
        {
            settings.Presets.Add(new LayoutPreset
            {
                Id = "default",
                Name = "Mặc định",
                FontFamily = settings.FontFamily,
                ClockFontFamily = settings.ClockFontFamily,
                ClockStyle = settings.ClockStyle,
                GlassStyle = settings.GlassStyle,
                LyricAnimationStyle = settings.LyricAnimationStyle,
                LyricLayoutStyle = settings.LyricLayoutStyle,
                LyricHighlightColor = settings.LyricHighlightColor,
                LyricTextColor = settings.LyricTextColor,
                DockAlwaysVisible = settings.DockAlwaysVisible,
                AcrylicTintColor = settings.AcrylicTintColor,
                DynamicIsland = settings.DynamicIsland.Clone(),
                Clock = settings.Clock.Clone(),
                MediaCard = settings.MediaCard.Clone(),
                SystemMonitor = settings.SystemMonitor.Clone(),
                FileHub = settings.FileHub.Clone(),
                FloatingDock = settings.FloatingDock.Clone()
            });
            settings.ActivePresetId = "default";
        }
        else if (!settings.Presets.Any(p => string.Equals(p.Id, settings.ActivePresetId, StringComparison.OrdinalIgnoreCase)))
        {
            settings.ActivePresetId = settings.Presets[0].Id;
        }
    }

    private static List<DockPinItem> CreateDefaultDockPins()
    {
        var candidates = new List<DockPinItem>
        {
            new() { Name = "Explorer", TargetPath = "explorer.exe" },
            new() { Name = "Edge", TargetPath = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe" },
            new() { Name = "Chrome", TargetPath = @"C:\Program Files\Google\Chrome\Application\chrome.exe" },
            new() { Name = "Spotify", TargetPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Spotify\Spotify.exe") },
            new() { Name = "Terminal", TargetPath = "wt.exe" },
            new() { Name = "Notepad", TargetPath = "notepad.exe" }
        };

        return candidates.Where(c => !c.TargetPath.Contains('\\') || File.Exists(c.TargetPath)).ToList();
    }
}
