using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Native;

namespace GlassDesk.App.Views;

public partial class SettingsWindow : Window
{
    public sealed class WidgetCardViewModel
    {
        public required string Key { get; init; }
        public required string Title { get; init; }
        public required Func<WidgetPlacement> GetPlacement { get; init; }

        public bool Enabled
        {
            get => GetPlacement().Enabled;
            set => GetPlacement().Enabled = value;
        }

        public bool AlwaysOnTop
        {
            get => GetPlacement().AlwaysOnTop;
            set => GetPlacement().AlwaysOnTop = value;
        }

        public bool Pinned
        {
            get => GetPlacement().Pinned;
            set => GetPlacement().Pinned = value;
        }
    }

    private readonly SettingsService _settingsService;
    private readonly Action _onApplied;
    private readonly Action _onResetPositions;
    private readonly Action _onExitApp;
    private bool _isLoading = true;
    private int _modalDialogDepth;
    private bool _isClosing;

    public SettingsWindow(
        SettingsService settingsService,
        Action onApplied,
        Action onResetPositions,
        Action onExitApp)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _onApplied = onApplied;
        _onResetPositions = onResetPositions;
        _onExitApp = onExitApp;

        AcrylicHelper.ConfigureAcrylicWindow(this, 0xCC241A14, glassStyle: GlassStyle.Acrylic);
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left && e.OriginalSource is FrameworkElement fe &&
                fe is not System.Windows.Controls.Primitives.ButtonBase &&
                fe is not System.Windows.Controls.Primitives.Thumb &&
                fe is not Slider &&
                fe is not TextBox)
            {
                try { DragMove(); } catch { }
            }
        };

        PopulateFontList();
        LoadFromSettings();
        _isLoading = false;
        Loaded += (_, _) => MainScrollViewer.ScrollToTop();
        Deactivated += (_, _) =>
        {
            if (!_isClosing && _modalDialogDepth == 0 && !WidgetBehavior.IsEditMode && IsVisible)
            {
                Close();
            }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && _modalDialogDepth == 0)
            {
                e.Handled = true;
                Close();
            }
        };
        Closing += (_, _) => _isClosing = true;
        Closed += (_, _) => WidgetBehavior.SetEditMode(false);
    }

    private T RunChildDialog<T>(Func<T> dialogAction)
    {
        _modalDialogDepth++;
        try
        {
            return dialogAction();
        }
        finally
        {
            _modalDialogDepth--;
        }
    }

    public void RefreshFromSettings()
    {
        if (!IsVisible)
        {
            return;
        }

        _isLoading = true;
        LoadFromSettings();
        _isLoading = false;
    }

    private void PopulateFontList()
    {
        var preferred = new[]
        {
            "Segoe UI Variable Display, Segoe UI",
            "Segoe UI",
            "Bahnschrift",
            "Cascadia Code",
            "Consolas",
            "Arial",
            "Tahoma",
            "Georgia",
            "Times New Roman"
        };

        var installed = Fonts.SystemFontFamilies
            .Select(f => f.Source)
            .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var all = preferred.Concat(installed).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        CmbFontFamily.ItemsSource = all;
        CmbClockFontFamily.ItemsSource = all;
    }

    private void LoadFromSettings()
    {
        var s = _settingsService.Current;

        CmbPresets.ItemsSource = null;
        CmbPresets.ItemsSource = s.Presets;
        CmbPresets.SelectedValue = s.ActivePresetId;

        WidgetCardsList.ItemsSource = new List<WidgetCardViewModel>
        {
            new() { Key = "DynamicIsland", Title = "Dynamic Island", GetPlacement = () => _settingsService.Current.DynamicIsland },
            new() { Key = "Clock", Title = "Đồng hồ Desktop", GetPlacement = () => _settingsService.Current.Clock },
            new() { Key = "MediaCard", Title = "Media / Spotify", GetPlacement = () => _settingsService.Current.MediaCard },
            new() { Key = "SystemMonitor", Title = "Hệ thống", GetPlacement = () => _settingsService.Current.SystemMonitor },
            new() { Key = "FileHub", Title = "File & App Hub", GetPlacement = () => _settingsService.Current.FileHub },
            new() { Key = "FloatingDock", Title = "Floating Dock", GetPlacement = () => _settingsService.Current.FloatingDock }
        };

        CmbFontFamily.SelectedItem = CmbFontFamily.Items.Cast<string>()
            .FirstOrDefault(f => string.Equals(f, s.FontFamily, StringComparison.OrdinalIgnoreCase))
            ?? "Segoe UI Variable Display, Segoe UI";

        CmbClockFontFamily.SelectedItem = CmbClockFontFamily.Items.Cast<string>()
            .FirstOrDefault(f => string.Equals(f, s.ClockFontFamily, StringComparison.OrdinalIgnoreCase))
            ?? CmbFontFamily.SelectedItem;

        ChkPauseFullscreen.IsChecked = s.PauseOnFullscreen;
        ChkLyricsLookup.IsChecked = s.EnableLyricsLookup;
        ChkAutoStart.IsChecked = s.AutoStartWithWindows;
        ChkSyncTaskbar.IsChecked = s.SyncDockWithWindowsTaskbar;
        Chk24h.IsChecked = s.Use24HourClock;
        ChkShowLunar.IsChecked = s.ShowLunarDate;

        SelectByTag(CmbClockStyle, s.ClockStyle.ToString());
        SelectByTag(CmbGlassStyle, s.GlassStyle.ToString());
        SelectByTag(CmbLyricLayout, s.LyricLayoutStyle.ToString());
        SelectByTag(CmbLyricStyle, s.LyricAnimationStyle.ToString());
        SelectByTag(CmbTaskbarMode, s.TaskbarMode.ToString());
        SelectByTag(CmbLanguage, s.Language);

        byte alpha = (byte)((s.AcrylicTintColor >> 24) & 0xFF);
        SliderGlassOpacity.Value = Math.Clamp((int)alpha, 0, 120);
        GlassOpacityText.Text = $"{Math.Round(SliderGlassOpacity.Value / 255.0 * 100)}%";

        double dockScale = Math.Clamp(s.FloatingDock.Scale, 0.75, 1.5);
        SliderDockScale.Value = dockScale;
        DockScaleText.Text = $"{Math.Round(dockScale * 100)}%";

        RefreshLyricColorSwatches();
        BtnDeletePreset.IsEnabled = !string.Equals(s.ActivePresetId, "default", StringComparison.OrdinalIgnoreCase);
        SyncEditModeUi();
    }

    private void RefreshLyricColorSwatches()
    {
        var s = _settingsService.Current;
        var swatchStyle = TryFindResource("ColorSwatchButtonStyle") as Style;

        ColorHelper.PopulateSwatches(
            SettingsHighlightSwatches,
            ColorHelper.HighlightSwatches,
            s.LyricHighlightColor,
            hex =>
            {
                s.LyricHighlightColor = hex;
                _settingsService.UpdateActivePreset();
                RefreshLyricColorSwatches();
                _onApplied();
            },
            () =>
            {
                var custom = RunChildDialog(() => ColorHelper.ShowCustomColorDialog(s.LyricHighlightColor, System.Windows.Media.Color.FromRgb(0x78, 0xD8, 0xFF)));
                if (custom is not null)
                {
                    s.LyricHighlightColor = custom;
                    _settingsService.UpdateActivePreset();
                    RefreshLyricColorSwatches();
                    _onApplied();
                }
            },
            swatchStyle);

        ColorHelper.PopulateSwatches(
            SettingsTextSwatches,
            ColorHelper.TextSwatches,
            s.LyricTextColor,
            hex =>
            {
                s.LyricTextColor = hex;
                _settingsService.UpdateActivePreset();
                RefreshLyricColorSwatches();
                _onApplied();
            },
            () =>
            {
                var custom = RunChildDialog(() => ColorHelper.ShowCustomColorDialog(s.LyricTextColor, System.Windows.Media.Color.FromRgb(0xEB, 0xF0, 0xF6)));
                if (custom is not null)
                {
                    s.LyricTextColor = custom;
                    _settingsService.UpdateActivePreset();
                    RefreshLyricColorSwatches();
                    _onApplied();
                }
            },
            swatchStyle);
    }

    private void SyncEditModeUi()
    {
        bool edit = WidgetBehavior.IsEditMode;
        EditModePanel.Visibility = edit ? Visibility.Visible : Visibility.Collapsed;
        PresetLockedBanner.Visibility = edit ? Visibility.Collapsed : Visibility.Visible;
        EditModeBtnText.Text = edit ? "Xong chỉnh sửa" : "Chỉnh sửa giao diện";
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if (string.Equals(item.Tag?.ToString(), tag, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = 0;
    }

    private void ToggleEditModeBtn_OnClick(object sender, RoutedEventArgs e)
    {
        WidgetBehavior.SetEditMode(!WidgetBehavior.IsEditMode);
        SyncEditModeUi();
    }

    private void RevertDefaultBtn_OnClick(object sender, RoutedEventArgs e)
    {
        var confirm = RunChildDialog(() => MessageBox.Show(
            this,
            "Khôi phục toàn bộ cài đặt giao diện (kiểu kính, font, màu chữ lyric, vị trí, kích thước và ghim/khóa) về mặc định ban đầu?",
            "Khôi phục mặc định",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question));
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        WidgetBehavior.SetEditMode(false);
        _settingsService.ResetAppearanceToDefaults();
        _onApplied();
        RefreshFromSettings();
    }

    private void CmbPresets_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbPresets.SelectedValue is not string presetId)
        {
            return;
        }

        // Switching to a saved preset exits edit mode so only Hide/Pin controls are active until Edit is clicked.
        WidgetBehavior.SetEditMode(false);
        _settingsService.ApplyPreset(presetId);
        _onApplied();
        RefreshFromSettings();
    }

    private void WidgetCardToggle_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isLoading)
        {
            return;
        }

        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void CmbFontFamily_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbFontFamily.SelectedItem is not string font)
        {
            return;
        }

        _settingsService.Current.FontFamily = font;
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void CmbClockStyle_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbClockStyle.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<ClockStyle>(item.Tag?.ToString(), out var clockStyle))
        {
            return;
        }

        _settingsService.Current.ClockStyle = clockStyle;
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void CmbClockFontFamily_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbClockFontFamily.SelectedItem is not string clockFont)
        {
            return;
        }

        _settingsService.Current.ClockFontFamily = clockFont;
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void CmbGlassStyle_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbGlassStyle.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<GlassStyle>(item.Tag?.ToString(), out var style))
        {
            return;
        }

        _settingsService.Current.GlassStyle = style;
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void CmbLyricLayout_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbLyricLayout.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<LyricLayoutStyle>(item.Tag?.ToString(), out var layout))
        {
            return;
        }

        _settingsService.Current.LyricLayoutStyle = layout;
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void CmbLyricStyle_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || CmbLyricStyle.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<LyricAnimationStyle>(item.Tag?.ToString(), out var style))
        {
            return;
        }

        _settingsService.Current.LyricAnimationStyle = style;
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void SliderGlassOpacity_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || GlassOpacityText is null)
        {
            return;
        }

        byte alpha = (byte)Math.Clamp((int)Math.Round(e.NewValue), 0, 120);
        uint rgb = _settingsService.Current.AcrylicTintColor & 0x00FFFFFF;
        uint updated = ((uint)alpha << 24) | rgb;
        _settingsService.Current.AcrylicTintColor = updated;
        GlassOpacityText.Text = $"{Math.Round(alpha / 255.0 * 100)}%";
        _onApplied();
    }

    private void SliderDockScale_OnValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_isLoading || DockScaleText is null)
        {
            return;
        }

        double scale = Math.Clamp(Math.Round(e.NewValue, 2), 0.75, 1.5);
        _settingsService.Current.FloatingDock.Scale = scale;
        DockScaleText.Text = $"{Math.Round(scale * 100)}%";
        _settingsService.UpdateActivePreset();
        _onApplied();
    }

    private void SaveNewPresetBtn_OnClick(object sender, RoutedEventArgs e)
    {
        string name = TxtNewPresetName.Text.Trim();
        _settingsService.SaveAsNewPreset(name);
        TxtNewPresetName.Text = string.Empty;
        WidgetBehavior.SetEditMode(false);
        RefreshFromSettings();
    }

    private void UpdateActivePresetBtn_OnClick(object sender, RoutedEventArgs e)
    {
        _settingsService.UpdateActivePreset();
        WidgetBehavior.SetEditMode(false);
        RefreshFromSettings();
    }

    private void DeletePresetBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (_settingsService.DeletePreset(_settingsService.Current.ActivePresetId))
        {
            WidgetBehavior.SetEditMode(false);
            _onApplied();
            RefreshFromSettings();
        }
    }

    private void AddDockPin_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Chọn ứng dụng hoặc shortcut để ghim lên Dock",
            Filter = "Ứng dụng (*.exe;*.lnk)|*.exe;*.lnk|Tất cả (*.*)|*.*"
        };

        if (RunChildDialog(() => dlg.ShowDialog()) == true)
        {
            _settingsService.Current.DockPins.Add(new DockPinItem
            {
                Name = Path.GetFileNameWithoutExtension(dlg.FileName),
                TargetPath = dlg.FileName
            });
            _settingsService.Save();
            _onApplied();
        }
    }

    private void AddFavoriteFolder_OnClick(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Chọn thư mục ghim vào File Hub" };
        if (RunChildDialog(() => dlg.ShowDialog()) == true)
        {
            _settingsService.Current.CustomFavorites.Add(new PinnedFolderItem
            {
                Name = Path.GetFileName(dlg.FolderName.TrimEnd('\\')),
                FolderPath = dlg.FolderName
            });
            _settingsService.Save();
            _onApplied();
        }
    }

    private void ResetPosBtn_OnClick(object sender, RoutedEventArgs e)
    {
        _onResetPositions();
        RefreshFromSettings();
    }

    private void ExitAppBtn_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
        _onExitApp();
    }

    private void SaveBtn_OnClick(object sender, RoutedEventArgs e)
    {
        var s = _settingsService.Current;
        s.PauseOnFullscreen = ChkPauseFullscreen.IsChecked == true;
        s.EnableLyricsLookup = ChkLyricsLookup.IsChecked == true;
        s.AutoStartWithWindows = ChkAutoStart.IsChecked == true;
        s.SyncDockWithWindowsTaskbar = ChkSyncTaskbar.IsChecked == true;
        s.Use24HourClock = Chk24h.IsChecked == true;
        s.ShowLunarDate = ChkShowLunar.IsChecked == true;

        if (CmbTaskbarMode.SelectedItem is ComboBoxItem tbItem &&
            Enum.TryParse<TaskbarMode>(tbItem.Tag?.ToString(), out var mode))
        {
            s.TaskbarMode = mode;
        }

        if (CmbLanguage.SelectedItem is ComboBoxItem langItem && langItem.Tag is string lang)
        {
            s.Language = lang;
        }

        StartupHelper.SetAutoStart(s.AutoStartWithWindows);
        _settingsService.UpdateActivePreset();
        WidgetBehavior.SetEditMode(false);
        _onApplied();
        Close();
    }

    private void CancelBtn_OnClick(object sender, RoutedEventArgs e) => Close();
}
