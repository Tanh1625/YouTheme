using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using Xunit;

namespace GlassDesk.Tests;

public class SettingsServiceTests
{
    [Fact]
    public void SaveAndReload_PersistsConfigurationSafely()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"glassdesk_test_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new SettingsService(tempFile);
            svc.Current.LockWidgets = true;
            svc.Current.TaskbarMode = TaskbarMode.AutoHide;
            svc.Current.Clock.Left = 320;
            svc.Save();

            var reloaded = new SettingsService(tempFile);
            Assert.True(reloaded.Current.LockWidgets);
            Assert.Equal(TaskbarMode.AutoHide, reloaded.Current.TaskbarMode);
            Assert.Equal(320, reloaded.Current.Clock.Left);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void Presets_SaveSwitchAndDelete_PreservesPerPresetLayoutAndFont()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"glassdesk_preset_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new SettingsService(tempFile);
            Assert.Single(svc.Current.Presets);
            Assert.Equal("default", svc.Current.ActivePresetId);

            svc.Current.FontFamily = "Cascadia Code";
            svc.Current.LyricHighlightColor = "#FFFFD666";
            svc.Current.LyricTextColor = "#FFC4E8FF";
            svc.Current.Clock.Pinned = true;
            svc.Current.Clock.AlwaysOnTop = true;
            svc.Current.Clock.Width = 520;
            var custom = svc.SaveAsNewPreset("Gaming");

            Assert.Equal(2, svc.Current.Presets.Count);
            Assert.Equal(custom.Id, svc.Current.ActivePresetId);

            // Switch back to default: Clock.Pinned and FontFamily revert to default values.
            svc.ApplyPreset("default");
            Assert.Equal("default", svc.Current.ActivePresetId);
            Assert.False(svc.Current.Clock.Pinned);
            Assert.False(svc.Current.Clock.AlwaysOnTop);
            Assert.NotEqual("Cascadia Code", svc.Current.FontFamily);
            Assert.Equal("#FF78D8FF", svc.Current.LyricHighlightColor);
            Assert.Equal("#FFEBF0F6", svc.Current.LyricTextColor);

            // Switch back to custom: custom settings return.
            svc.ApplyPreset(custom.Id);
            Assert.Equal("Cascadia Code", svc.Current.FontFamily);
            Assert.Equal("#FFFFD666", svc.Current.LyricHighlightColor);
            Assert.Equal("#FFC4E8FF", svc.Current.LyricTextColor);
            Assert.True(svc.Current.Clock.Pinned);
            Assert.True(svc.Current.Clock.AlwaysOnTop);
            Assert.Equal(520, svc.Current.Clock.Width);

            // Default preset cannot be deleted; custom preset can.
            Assert.False(svc.DeletePreset("default"));
            Assert.True(svc.DeletePreset(custom.Id));
            Assert.Equal("default", svc.Current.ActivePresetId);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    [Fact]
    public void ResetAppearanceToDefaults_RestoresFactoryAppearanceAndPlacements()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"glassdesk_reset_{Guid.NewGuid():N}.json");
        try
        {
            var svc = new SettingsService(tempFile);
            svc.Current.FontFamily = "Cascadia Code";
            svc.Current.ClockFontFamily = "Georgia";
            svc.Current.ClockStyle = ClockStyle.EditorialSplit;
            svc.Current.GlassStyle = GlassStyle.Acrylic;
            svc.Current.LyricHighlightColor = "#FFFF8A65";
            svc.Current.LyricTextColor = "#FFC8D2E0";
            svc.Current.MediaCard.Left = 900;
            svc.Current.MediaCard.Pinned = true;
            svc.UpdateActivePreset();

            var custom = svc.SaveAsNewPreset("Custom");
            svc.ResetAppearanceToDefaults();

            Assert.Equal("default", svc.Current.ActivePresetId);
            Assert.Equal("Segoe UI Variable Display, Segoe UI", svc.Current.FontFamily);
            Assert.Equal("Segoe UI Variable Display, Segoe UI", svc.Current.ClockFontFamily);
            Assert.Equal(ClockStyle.ModernStacked, svc.Current.ClockStyle);
            Assert.Equal(GlassStyle.ClearBlur, svc.Current.GlassStyle);
            Assert.Equal("#FF78D8FF", svc.Current.LyricHighlightColor);
            Assert.Equal("#FFEBF0F6", svc.Current.LyricTextColor);
            Assert.Null(svc.Current.MediaCard.Left);
            Assert.False(svc.Current.MediaCard.Pinned);
            Assert.Contains(svc.Current.Presets, p => p.Id == custom.Id);
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }
}
