using System.IO;
using System.Windows;
using System.Windows.Threading;
using GlassDesk.App.Infrastructure;
using GlassDesk.App.Views;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App;

/// <summary>
/// Background daemon entry point hosting single-instance mutex, services, hotkeys, and 6 widget windows.
/// </summary>
public partial class App : System.Windows.Application
{
    private Mutex? _instanceMutex;
    private SettingsService? _settingsService;
    private MediaService? _mediaService;
    private LyricsService? _lyricsService;
    private SystemMonitorService? _systemMonitorService;
    private AudioVisualizerService? _audioVisualizerService;
    private FileSystemService? _fileSystemService;
    private StaWorker? _staWorker;
    private TrayManager? _trayManager;
    private GlobalHotkeyHelper? _hotkeyHelper;
    private DispatcherTimer? _fullscreenGuardTimer;
    private int _guardTickCount;
    private bool _isFullscreenPaused;
    private bool _dockRevealedOverCoveredWindow;
    private DateTime _dockLeaveGraceUntilUtc = DateTime.MinValue;

    private DynamicIslandWindow? _dynamicIsland;
    private ClockWidgetWindow? _clockWidget;
    private MediaCardWindow? _mediaCard;
    private SystemMonitorWindow? _systemMonitor;
    private FileHubWindow? _fileHub;
    private FloatingDockWindow? _floatingDock;
    private StartMenuWindow? _startMenu;
    private SettingsWindow? _settingsWindow;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => string.Equals(a, "--restore-taskbar", StringComparison.OrdinalIgnoreCase)))
        {
            TaskbarHelper.RestoreOriginalState();
            Shutdown(0);
            return;
        }

        _instanceMutex = new Mutex(true, @"Global\GlassDesk_SingleInstance_Mutex", out bool createdNew);
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        // Always restore native Taskbar on unexpected exit or Windows logoff/shutdown.
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            LogDiagnostic($"UnhandledException: {args.ExceptionObject}");
            TaskbarHelper.RestoreOriginalState();
        };
        SessionEnding += (_, _) => TaskbarHelper.RestoreOriginalState();
        DispatcherUnhandledException += (_, args) =>
        {
            LogDiagnostic($"DispatcherUnhandledException: {args.Exception}");
            args.Handled = true;
        };

        _settingsService = new SettingsService();
        _mediaService = new MediaService();
        _lyricsService = new LyricsService();
        _systemMonitorService = new SystemMonitorService();
        _audioVisualizerService = new AudioVisualizerService();
        _fileSystemService = new FileSystemService();
        _staWorker = new StaWorker();

        InitializeWindows();
        WidgetBehavior.ConfigureCallbacks(
            onOpenSettingsRequested: OpenSettings,
            onPlacementChanged: () => _settingsWindow?.RefreshFromSettings());
        ApplyAllSettings();

        _trayManager = new TrayManager(
            _settingsService,
            onToggleWidget: ToggleWidget,
            onToggleEditMode: () =>
            {
                bool next = !WidgetBehavior.IsEditMode;
                WidgetBehavior.SetEditMode(next);
                _settingsWindow?.RefreshFromSettings();
            },
            onToggleFullscreenPause: ToggleFullscreenPause,
            onToggleAutoStart: ToggleAutoStart,
            onOpenSettings: OpenSettings,
            onRestoreTaskbar: () =>
            {
                _settingsService.Current.TaskbarMode = TaskbarMode.Keep;
                _settingsService.Save();
                TaskbarHelper.RestoreOriginalState();
            },
            onExit: ExitApplication);

        // Register global hotkeys on the dock window handle.
        _hotkeyHelper = new GlobalHotkeyHelper();
        if (_floatingDock is not null)
        {
            _hotkeyHelper.Initialize(
                _floatingDock,
                onToggleFileHub: ToggleFileHubVisibility,
                onEmergencyRestoreTaskbar: () =>
                {
                    _settingsService.Current.TaskbarMode = TaskbarMode.Keep;
                    _settingsService.Save();
                    TaskbarHelper.RestoreOriginalState();
                });
        }

        await _mediaService.InitializeAsync();
        _systemMonitorService.Start();
        _audioVisualizerService.Start();

        // Pre-warm Start Menu & Desktop icon caches quietly in the background after startup.
        _ = Task.Delay(1200).ContinueWith(_ =>
        {
            _startMenu?.PreloadInBackground();
            _fileHub?.PreloadDesktopIconsInBackground();
        }, TaskScheduler.Default);

        _fullscreenGuardTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _fullscreenGuardTimer.Tick += (_, _) =>
        {
            _guardTickCount++;
            if (_guardTickCount % 5 == 0)
            {
                EvaluateFullscreenGuard();
            }
            UpdateDockAutoHideCoexistence();
        };
        _fullscreenGuardTimer.Start();
    }

    private void InitializeWindows()
    {
        if (_settingsService is null || _mediaService is null || _lyricsService is null ||
            _systemMonitorService is null || _audioVisualizerService is null || _fileSystemService is null)
        {
            return;
        }

        _clockWidget = new ClockWidgetWindow(_settingsService);
        _mediaCard = new MediaCardWindow(_settingsService, _mediaService);
        _dynamicIsland = new DynamicIslandWindow(_settingsService, _mediaService, _lyricsService, _audioVisualizerService);
        _systemMonitor = new SystemMonitorWindow(_settingsService, _systemMonitorService, _audioVisualizerService);
        _fileHub = new FileHubWindow(_settingsService, _fileSystemService, _staWorker!);
        _startMenu = new StartMenuWindow(_settingsService, _staWorker!, () => _floatingDock?.CurrentItems ?? []);
        _floatingDock = new FloatingDockWindow(
            _settingsService,
            _systemMonitorService,
            _staWorker!,
            () => _startMenu?.ToggleOpen(),
            ToggleFileHubVisibility,
            OpenSettings,
            () =>
            {
                WidgetBehavior.ApplyAllPlacementsFromSettings();
                UpdateDockAutoHideCoexistence();
                _settingsWindow?.RefreshFromSettings();
            });
    }

    public void ApplyAllSettings()
    {
        if (_settingsService is null)
        {
            return;
        }

        var s = _settingsService.Current;
        ApplyDynamicFont(s.FontFamily);
        ApplyWindowVisibility(_dynamicIsland, s.DynamicIsland.Enabled);
        ApplyWindowVisibility(_clockWidget, s.Clock.Enabled);
        ApplyWindowVisibility(_mediaCard, s.MediaCard.Enabled);
        ApplyWindowVisibility(_systemMonitor, s.SystemMonitor.Enabled);
        ApplyWindowVisibility(_fileHub, s.FileHub.Enabled);
        ApplyWindowVisibility(_floatingDock, s.FloatingDock.Enabled);

        WidgetBehavior.ApplyAllPlacementsFromSettings();
        _dynamicIsland?.RefreshLayoutMode();
        _clockWidget?.RefreshFormat();
        _systemMonitor?.RefreshLocalization();
        _floatingDock?.ApplyDockScale();
        _floatingDock?.RefreshPinVisual();
        _floatingDock?.RebuildPinnedApps();
        AcrylicHelper.UpdateTint(_mediaCard, s.AcrylicTintColor, s.GlassStyle);
        AcrylicHelper.UpdateTint(_systemMonitor, s.AcrylicTintColor, s.GlassStyle);
        AcrylicHelper.UpdateTint(_fileHub, s.AcrylicTintColor, s.GlassStyle);
        AcrylicHelper.UpdateTint(_floatingDock, s.AcrylicTintColor, s.GlassStyle);
        AcrylicHelper.UpdateTint(_startMenu, s.AcrylicTintColor, s.GlassStyle);
        _floatingDock?.UpdatePreviewTheme();
        UpdateDynamicGlassOverlay(s.AcrylicTintColor);
        TaskbarHelper.ApplyMode(s.TaskbarMode);
    }

    private static void ApplyDynamicFont(string? fontFamily)
    {
        if (string.IsNullOrWhiteSpace(fontFamily))
        {
            return;
        }

        try
        {
            Current.Resources["GlassFontFamily"] = new System.Windows.Media.FontFamily(fontFamily);
        }
        catch { }
    }

    private static void UpdateDynamicGlassOverlay(uint abgrTint)
    {
        byte baseAlpha = (byte)Math.Clamp((int)((abgrTint >> 24) & 0xFF), 0, 120);
        byte topAlpha = (byte)Math.Min(160, (int)Math.Round(baseAlpha * 1.4));
        byte midAlpha = (byte)Math.Max(0, (int)Math.Round(baseAlpha * 0.65));

        var brush = new System.Windows.Media.LinearGradientBrush
        {
            StartPoint = new System.Windows.Point(0, 0),
            EndPoint = new System.Windows.Point(1, 1)
        };
        brush.GradientStops.Add(new System.Windows.Media.GradientStop(System.Windows.Media.Color.FromArgb(topAlpha, 0xFF, 0xFF, 0xFF), 0.0));
        brush.GradientStops.Add(new System.Windows.Media.GradientStop(System.Windows.Media.Color.FromArgb(midAlpha, 0xFF, 0xFF, 0xFF), 0.55));
        brush.GradientStops.Add(new System.Windows.Media.GradientStop(System.Windows.Media.Color.FromArgb(baseAlpha, 0xFF, 0xFF, 0xFF), 1.0));
        brush.Freeze();

        Current.Resources["GlassWindowTintBrush"] = brush;
    }

    private static void ApplyWindowVisibility(Window? window, bool enabled)
    {
        if (window is null)
        {
            return;
        }

        if (enabled && !window.IsVisible)
        {
            window.Show();
        }
        else if (!enabled && window.IsVisible)
        {
            window.Hide();
        }
    }

    private void ToggleWidget(string key)
    {
        if (_settingsService is null)
        {
            return;
        }

        var s = _settingsService.Current;
        switch (key)
        {
            case "DynamicIsland": s.DynamicIsland.Enabled = !s.DynamicIsland.Enabled; break;
            case "Clock": s.Clock.Enabled = !s.Clock.Enabled; break;
            case "MediaCard": s.MediaCard.Enabled = !s.MediaCard.Enabled; break;
            case "SystemMonitor": s.SystemMonitor.Enabled = !s.SystemMonitor.Enabled; break;
            case "FileHub": s.FileHub.Enabled = !s.FileHub.Enabled; break;
            case "FloatingDock": s.FloatingDock.Enabled = !s.FloatingDock.Enabled; break;
        }

        _settingsService.Save();
        ApplyAllSettings();
    }

    private void ToggleFileHubVisibility()
    {
        if (_settingsService is null || _fileHub is null)
        {
            return;
        }

        bool show = !_fileHub.IsVisible;
        _settingsService.Current.FileHub.Enabled = show;
        _settingsService.Save();
        ApplyWindowVisibility(_fileHub, show);
        if (show)
        {
            _fileHub.Activate();
        }
    }

    private void ToggleFullscreenPause()
    {
        if (_settingsService is null) return;
        _settingsService.Current.PauseOnFullscreen = !_settingsService.Current.PauseOnFullscreen;
        _settingsService.Save();
        EvaluateFullscreenGuard();
    }

    private void ToggleAutoStart()
    {
        if (_settingsService is null) return;
        _settingsService.Current.AutoStartWithWindows = !_settingsService.Current.AutoStartWithWindows;
        StartupHelper.SetAutoStart(_settingsService.Current.AutoStartWithWindows);
        _settingsService.Save();
    }

    private void OpenSettings()
    {
        if (_settingsService is null) return;

        if (_settingsWindow is not null && _settingsWindow.IsVisible)
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settingsService, ApplyAllSettings, ResetWidgetPositions, ExitApplication);
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    private void ResetWidgetPositions()
    {
        if (_settingsService is null) return;
        var s = _settingsService.Current;
        foreach (var p in new[] { s.DynamicIsland, s.Clock, s.MediaCard, s.SystemMonitor, s.FileHub, s.FloatingDock })
        {
            p.Left = null;
            p.Top = null;
            p.Width = null;
            p.Height = null;
            p.Scale = 1.0;
        }
        _settingsService.Save();

        _dynamicIsland?.ApplyDefaultPosition();
        _clockWidget?.ApplyDefaultPosition();
        _mediaCard?.ApplyDefaultPosition();
        _systemMonitor?.ApplyDefaultPosition();
        _fileHub?.ApplyDefaultPosition();
        _floatingDock?.ApplyDefaultPosition();
        _floatingDock?.ApplyDockScale();
    }

    private void EvaluateFullscreenGuard()
    {
        if (_settingsService is null || _audioVisualizerService is null || _systemMonitorService is null)
        {
            return;
        }

        bool shouldPause = _settingsService.Current.PauseOnFullscreen && FullscreenDetector.IsOtherAppFullscreen();
        if (shouldPause == _isFullscreenPaused)
        {
            return;
        }

        _isFullscreenPaused = shouldPause;
        _audioVisualizerService.SetPaused(shouldPause);
        _systemMonitorService.SetThrottled(shouldPause);

        if (shouldPause)
        {
            _dynamicIsland?.Hide();
            _floatingDock?.Hide();
        }
        else
        {
            ApplyWindowVisibility(_dynamicIsland, _settingsService.Current.DynamicIsland.Enabled);
            ApplyWindowVisibility(_floatingDock, _settingsService.Current.FloatingDock.Enabled);
        }
    }

    private void UpdateDockAutoHideCoexistence()
    {
        if (_settingsService is null || _floatingDock is null)
        {
            return;
        }

        bool nativeExpanded = TaskbarHelper.UpdateTaskbarHoverReveal(_settingsService.Current.TaskbarMode);

        if (!_settingsService.Current.FloatingDock.Enabled)
        {
            return;
        }

        if (nativeExpanded)
        {
            _dockRevealedOverCoveredWindow = false;
            _floatingDock.HidePreviewImmediate();
            ApplyWindowVisibility(_floatingDock, false);
            return;
        }

        if (_startMenu?.IsVisible == true || (_settingsService.Current.FloatingDock.AlwaysOnTop && !_isFullscreenPaused))
        {
            _dockRevealedOverCoveredWindow = false;
            ApplyWindowVisibility(_floatingDock, true);
            return;
        }

        bool covered = _isFullscreenPaused || FullscreenDetector.IsForegroundCoveringBottomDock();
        if (!covered)
        {
            _dockRevealedOverCoveredWindow = false;
            ApplyWindowVisibility(_floatingDock, true);
            return;
        }

        // When a maximized or fullscreen window covers the bottom area, reveal Dock on bottom-edge hover
        // and keep it open as long as the cursor is over the Dock, Preview popup, or within a short grace window.
        bool keepAlive = _floatingDock.IsPreviewOrDockActive || FullscreenDetector.IsCursorNearBottom(96);
        if (!_dockRevealedOverCoveredWindow && FullscreenDetector.IsCursorNearBottom(14))
        {
            _dockRevealedOverCoveredWindow = true;
            _dockLeaveGraceUntilUtc = DateTime.UtcNow.AddMilliseconds(500);
        }
        else if (_dockRevealedOverCoveredWindow)
        {
            if (keepAlive)
            {
                _dockLeaveGraceUntilUtc = DateTime.UtcNow.AddMilliseconds(450);
            }
            else if (DateTime.UtcNow >= _dockLeaveGraceUntilUtc)
            {
                _dockRevealedOverCoveredWindow = false;
            }
        }

        if (!_dockRevealedOverCoveredWindow && _floatingDock.IsVisible)
        {
            _floatingDock.HidePreviewImmediate();
        }
        ApplyWindowVisibility(_floatingDock, _dockRevealedOverCoveredWindow);
    }

    private void ExitApplication()
    {
        _fullscreenGuardTimer?.Stop();
        TaskbarHelper.RestoreOriginalState();
        _hotkeyHelper?.Dispose();
        _trayManager?.Dispose();
        _audioVisualizerService?.Dispose();
        _systemMonitorService?.Dispose();
        _mediaService?.Dispose();
        _lyricsService?.Dispose();
        _fileSystemService?.Dispose();
        _staWorker?.Dispose();
        _instanceMutex?.ReleaseMutex();
        _instanceMutex?.Dispose();
        Shutdown();
    }

    private static void LogDiagnostic(string message)
    {
        try
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GlassDesk");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "app.log"), $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }
}
