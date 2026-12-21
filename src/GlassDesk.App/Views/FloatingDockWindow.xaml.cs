using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App.Views;

public partial class FloatingDockWindow : Window
{
    public sealed class DockItemViewModel
    {
        public string Name { get; init; } = string.Empty;
        public string TargetPath { get; init; } = string.Empty;
        public string Arguments { get; init; } = string.Empty;
        public TaskbarSyncEntry? SyncEntry { get; init; }
        public ImageSource? Icon { get; init; }
        public Visibility RunningVisibility { get; init; } = Visibility.Collapsed;
        public double IndicatorWidth { get; init; } = 6;
        public Brush IndicatorBrush { get; init; } = Brushes.Transparent;
        public Brush ItemBackground { get; init; } = Brushes.Transparent;
        public string? HoverToolTip => SyncEntry?.OpenWindows.Count > 0 ? null : Name;
    }

    private static readonly Brush ActivePillBrush = CreateFrozenBrush(Color.FromArgb(44, 255, 255, 255));
    private static readonly Brush ForegroundIndicatorBrush = CreateFrozenBrush(Color.FromRgb(0x58, 0xB8, 0xFF));
    private static readonly Brush RunningIndicatorBrush = CreateFrozenBrush(Color.FromArgb(190, 210, 224, 240));

    private readonly SettingsService _settingsService;
    private readonly SystemMonitorService _monitorService;
    private readonly StaWorker _staWorker;
    private readonly Action _onToggleStartMenu;
    private readonly Action _onToggleFileHub;
    private readonly Action _onOpenSettings;
    private readonly Action _onPinToggled;
    private readonly DispatcherTimer _syncTimer;
    private readonly DispatcherTimer _hoverOpenTimer;
    private readonly DispatcherTimer _hoverCloseTimer;
    private readonly DockPreviewWindow _previewWindow;
    private Button? _hoveredButton;
    private string _lastDockSignature = string.Empty;
    private bool _isRefreshing;

    public IReadOnlyList<DockItemViewModel> CurrentItems { get; private set; } = [];
    public bool IsPreviewOrDockActive => IsMouseOver || _previewWindow.IsVisible || _previewWindow.IsMouseOver;

    public FloatingDockWindow(
        SettingsService settingsService,
        SystemMonitorService monitorService,
        StaWorker staWorker,
        Action onToggleStartMenu,
        Action onToggleFileHub,
        Action onOpenSettings,
        Action onPinToggled)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _monitorService = monitorService;
        _staWorker = staWorker;
        _onToggleStartMenu = onToggleStartMenu;
        _onToggleFileHub = onToggleFileHub;
        _onOpenSettings = onOpenSettings;
        _onPinToggled = onPinToggled;

        DockAppsScroller.MaxWidth = Math.Max(320, SystemParameters.PrimaryScreenWidth - 310);

        _hoverOpenTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _hoverCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };

        _previewWindow = new DockPreviewWindow(
            _settingsService,
            () => _ = Task.Delay(250).ContinueWith(_ => Dispatcher.BeginInvoke(() => RebuildPinnedApps(force: true))));
        _previewWindow.MouseEnter += (_, _) => _hoverCloseTimer.Stop();
        _previewWindow.MouseLeave += (_, _) => _hoverCloseTimer.Start();

        _hoverOpenTimer.Tick += (_, _) =>
        {
            _hoverOpenTimer.Stop();
            ShowPreviewForHoveredButton();
        };

        _hoverCloseTimer.Tick += (_, _) =>
        {
            _hoverCloseTimer.Stop();
            if (!_previewWindow.IsMouseOver && (_hoveredButton is null || !_hoveredButton.IsMouseOver))
            {
                _previewWindow.HidePreview();
            }
        };

        WidgetBehavior.Attach(
            this,
            _settingsService,
            () => _settingsService.Current.FloatingDock,
            DesktopZOrderHelper.WidgetLayer.AlwaysOnTop,
            GetDefaultPosition,
            useAcrylic: true,
            noActivate: true,
            allowWindowChromeResize: false,
            onEditModeVisualChanged: unlocked =>
            {
                bool locked = !unlocked;
                CardBorder.BorderBrush = WidgetBehavior.IsEditMode && unlocked
                    ? new SolidColorBrush(Color.FromRgb(0x58, 0xB8, 0xFF))
                    : (Brush)FindResource("GlassBorderSubtle");
                LockDockIcon.Text = locked ? "\uE72E" : "\uE785";
                LockDockIcon.Foreground = locked ? (Brush)FindResource("AccentBlue") : (Brush)FindResource("GlassTextSecondary");
                LockDockBtn.ToolTip = locked
                    ? "Đang khóa vị trí Dock — bấm để mở khóa"
                    : "Đang mở khóa vị trí Dock — bấm để khóa";
            },
            canBePushedInCollision: false);

        PreviewMouseWheel += (_, e) =>
        {
            var p = _settingsService.Current.FloatingDock;
            if (!WidgetBehavior.IsEditMode || p.Pinned)
            {
                return;
            }

            p.Scale = Math.Clamp(Math.Round(p.Scale + (e.Delta > 0 ? 0.05 : -0.05), 2), 0.75, 1.5);
            ApplyDockScale();
            _settingsService.Save();
            e.Handled = true;
        };

        _monitorService.StatsUpdated += OnStatsUpdated;
        _monitorService.AudioStateChanged += OnAudioStateChanged;
        SizeChanged += (_, _) => AdjustPositionForExpansion();

        _syncTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _syncTimer.Tick += (_, _) =>
        {
            UpdateDockClock();
            RebuildPinnedApps();
        };
        _syncTimer.Start();

        UpdateDockClock();
        ApplyDockScale();
        RefreshPinVisual();
        var (_, initVol, initMuted) = _monitorService.GetCurrentAudioState();
        ApplyAudioUi(initVol, initMuted);
        RebuildPinnedApps(force: true);
    }

    public void RefreshPinVisual()
    {
        bool pinned = _settingsService.Current.FloatingDock.AlwaysOnTop;
        PinDockIcon.Text = pinned ? "\uE840" : "\uE718";
        PinDockIcon.Foreground = pinned
            ? (Brush)FindResource("AccentBlue")
            : (Brush)FindResource("GlassTextSecondary");
        PinDockBtn.ToolTip = pinned
            ? "Đã ghim thanh Dock trên mọi giao diện — Bấm để bỏ ghim"
            : "Ghim thanh Dock luôn hiển thị trên mọi giao diện";
    }

    public void ApplyDockScale()
    {
        double scale = Math.Clamp(_settingsService.Current.FloatingDock.Scale, 0.75, 1.5);
        DockScaleTransform.ScaleX = scale;
        DockScaleTransform.ScaleY = scale;
    }

    public void ApplyDefaultPosition() => WidgetBehavior.ResetPosition(this, GetDefaultPosition);

    public void RebuildPinnedApps(bool force = false)
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        bool syncWithTaskbar = _settingsService.Current.SyncDockWithWindowsTaskbar;
        _ = RefreshDockAsync(syncWithTaskbar, force);
    }

    private async Task RefreshDockAsync(bool syncWithTaskbar, bool force)
    {
        try
        {
            List<DockItemViewModel> items = await _staWorker.EnqueueAsync(() =>
                syncWithTaskbar ? BuildSyncedTaskbarItems() : BuildCustomPinItems());

            string sig = string.Join("|", items.Select(i =>
                $"{i.Name}:{(i.RunningVisibility == Visibility.Visible ? 1 : 0)}:{(i.IndicatorWidth > 8 ? 1 : 0)}:{i.SyncEntry?.WindowHandle.ToInt64() ?? 0}"));

            if (!force && string.Equals(sig, _lastDockSignature, StringComparison.Ordinal))
            {
                return;
            }

            _lastDockSignature = sig;
            CurrentItems = items;
            await Dispatcher.InvokeAsync(() => PinnedAppsList.ItemsSource = items);
        }
        catch
        {
            // Keep background refresh resilient.
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private static List<DockItemViewModel> BuildSyncedTaskbarItems()
    {
        var synced = TaskbarSyncNative.GetSyncedTaskbarItems();
        return synced.Select(entry => new DockItemViewModel
        {
            Name = entry.DisplayName,
            TargetPath = entry.ParsingPath,
            SyncEntry = entry,
            Icon = entry.Icon ?? ShellIconHelper.GetIcon(entry.ParsingPath, false),
            RunningVisibility = entry.IsRunning ? Visibility.Visible : Visibility.Collapsed,
            IndicatorWidth = entry.IsForeground ? 14 : 6,
            IndicatorBrush = entry.IsForeground ? ForegroundIndicatorBrush : RunningIndicatorBrush,
            ItemBackground = entry.IsForeground ? ActivePillBrush : Brushes.Transparent
        }).ToList();
    }

    private List<DockItemViewModel> BuildCustomPinItems()
    {
        var runningNames = Process.GetProcesses()
            .Select(p => { try { return p.ProcessName; } catch { return string.Empty; } })
            .Where(n => !string.IsNullOrEmpty(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return _settingsService.Current.DockPins.Select(pin =>
        {
            string exeName = Path.GetFileNameWithoutExtension(pin.TargetPath);
            bool isRunning = !string.IsNullOrEmpty(exeName) && runningNames.Contains(exeName);

            return new DockItemViewModel
            {
                Name = pin.Name,
                TargetPath = pin.TargetPath,
                Arguments = pin.Arguments,
                Icon = TaskbarSyncNative.GetSharpIconFromPath(pin.TargetPath)
                       ?? ShellIconHelper.GetIcon(pin.TargetPath, isDirectory: false),
                RunningVisibility = isRunning ? Visibility.Visible : Visibility.Collapsed,
                IndicatorWidth = 6,
                IndicatorBrush = RunningIndicatorBrush,
                ItemBackground = Brushes.Transparent
            };
        }).ToList();
    }

    private (double Left, double Top) GetDefaultPosition()
    {
        double screenW = SystemParameters.PrimaryScreenWidth;
        double screenH = SystemParameters.PrimaryScreenHeight;
        double width = ActualWidth > 0 ? ActualWidth : 460;
        double height = ActualHeight > 0 ? ActualHeight : 52;
        double bottomOffset = _settingsService.Current.TaskbarMode == TaskbarMode.Keep ? 64 : 16;
        return ((screenW - width) / 2.0, screenH - height - bottomOffset);
    }

    private void AdjustPositionForExpansion()
    {
        if (!_settingsService.Current.FloatingDock.Left.HasValue)
        {
            ApplyDefaultPosition();
            return;
        }

        double screenW = SystemParameters.PrimaryScreenWidth;
        if (Left + ActualWidth > screenW - 8)
        {
            Left = Math.Max(8, screenW - ActualWidth - 8);
        }
    }

    public void UpdatePreviewTheme()
    {
        AcrylicHelper.UpdateTint(
            _previewWindow,
            _settingsService.Current.AcrylicTintColor,
            _settingsService.Current.GlassStyle);
    }

    public void HidePreviewImmediate()
    {
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _previewWindow.HidePreview();
    }

    private void DockAppBtn_OnMouseEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not DockItemViewModel vm)
        {
            return;
        }

        _hoveredButton = btn;
        _hoverCloseTimer.Stop();

        if (vm.SyncEntry?.OpenWindows is not { Count: > 0 })
        {
            _hoverOpenTimer.Stop();
            _previewWindow.HidePreview();
            return;
        }

        if (_previewWindow.IsVisible)
        {
            ShowPreviewForHoveredButton();
        }
        else
        {
            _hoverOpenTimer.Stop();
            _hoverOpenTimer.Start();
        }
    }

    private void DockAppBtn_OnMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (ReferenceEquals(_hoveredButton, sender))
        {
            _hoveredButton = null;
        }

        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _hoverCloseTimer.Start();
    }

    private void ShowPreviewForHoveredButton()
    {
        if (_hoveredButton is null || !_hoveredButton.IsMouseOver || !IsVisible)
        {
            return;
        }

        if (_hoveredButton.Tag is not DockItemViewModel vm || vm.SyncEntry?.OpenWindows is not { Count: > 0 } windows)
        {
            return;
        }

        Point centerTop = _hoveredButton.PointToScreen(new Point(_hoveredButton.ActualWidth / 2.0, 0));
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            centerTop = source.CompositionTarget.TransformFromDevice.Transform(centerTop);
        }

        _previewWindow.ShowForWindows(windows, vm.Icon, centerTop);
    }

    private void OnStatsUpdated(SystemStatsSnapshot stats)
    {
        Dispatcher.BeginInvoke(() =>
        {
            ApplyAudioUi(stats.AudioVolumePercent, stats.AudioMuted);
            if (stats.HasBattery)
            {
                DockBatIcon.Visibility = Visibility.Visible;
                DockBatText.Visibility = Visibility.Visible;
                DockBatText.Text = $"{stats.BatteryPercent}%";
            }
            else
            {
                DockBatIcon.Visibility = Visibility.Collapsed;
                DockBatText.Visibility = Visibility.Collapsed;
            }
        });
    }

    private void OnAudioStateChanged(string _, int vol, bool muted)
    {
        Dispatcher.BeginInvoke(() => ApplyAudioUi(vol, muted));
    }

    private void ApplyAudioUi(int volumePercent, bool muted)
    {
        DockVolText.Text = muted ? "Mute" : $"{volumePercent}%";
        DockVolIcon.Text = muted
            ? "\uE74F"
            : volumePercent switch
            {
                0 => "\uE992",
                < 34 => "\uE993",
                < 67 => "\uE994",
                _ => "\uE767"
            };
    }

    private void VolumeBtn_OnClick(object sender, RoutedEventArgs e)
    {
        _monitorService.ToggleAudioMute();
    }

    private void VolumeBtn_OnPreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
    {
        _monitorService.AdjustAudioVolume(e.Delta > 0 ? 0.04f : -0.04f);
        e.Handled = true;
    }

    private void UpdateDockClock()
    {
        var now = DateTime.Now;
        var s = _settingsService.Current;
        bool isVi = string.Equals(s.Language, "vi", StringComparison.OrdinalIgnoreCase);

        DockTimeText.Text = s.Use24HourClock
            ? now.ToString("HH:mm")
            : now.ToString("hh:mm tt");

        string solarShort = now.ToString("dd/MM/yyyy");
        if (s.ShowLunarDate)
        {
            DockDateText.Text = $"{now:dd/MM} · {Core.Utils.VietnameseCalendarHelper.FormatLunarCompact(now, isVi)}";
            DockClockPanel.ToolTip = $"{solarShort}\n{Core.Utils.VietnameseCalendarHelper.FormatLunarDate(now, includeCanChi: true, isVi: isVi)}";
        }
        else
        {
            DockDateText.Text = solarShort;
            DockClockPanel.ToolTip = solarShort;
        }
    }

    private void StartBtn_OnClick(object sender, RoutedEventArgs e) => _onToggleStartMenu();
    private void HubBtn_OnClick(object sender, RoutedEventArgs e) => _onToggleFileHub();
    private void SettingsBtn_OnClick(object sender, RoutedEventArgs e) => _onOpenSettings();

    private void LockDockBtn_OnClick(object sender, RoutedEventArgs e) => WidgetBehavior.LockWidget(this);

    private void PinDockBtn_OnClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.FloatingDock.AlwaysOnTop = !_settingsService.Current.FloatingDock.AlwaysOnTop;
        _settingsService.UpdateActivePreset();
        RefreshPinVisual();
        _onPinToggled();
    }

    private void DockAppBtn_OnClick(object sender, RoutedEventArgs e)
    {
        HidePreviewImmediate();
        if (sender is not Button btn || btn.Tag is not DockItemViewModel vm)
        {
            return;
        }

        if (vm.SyncEntry is not null)
        {
            TaskbarSyncNative.ActivateOrLaunch(vm.SyncEntry);
            RebuildPinnedApps(force: true);
        }
        else
        {
            FileSystemService.OpenItem(vm.TargetPath, vm.Arguments);
        }
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    protected override void OnClosed(EventArgs e)
    {
        _syncTimer.Stop();
        _hoverOpenTimer.Stop();
        _hoverCloseTimer.Stop();
        _previewWindow.Close();
        _monitorService.StatsUpdated -= OnStatsUpdated;
        _monitorService.AudioStateChanged -= OnAudioStateChanged;
        base.OnClosed(e);
    }
}
