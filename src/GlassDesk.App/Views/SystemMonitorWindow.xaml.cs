using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App.Views;

public partial class SystemMonitorWindow : Window
{
    private const int SpectrumBarCount = 24;
    private readonly SettingsService _settingsService;
    private readonly SystemMonitorService _monitorService;
    private readonly AudioVisualizerService _audioService;
    private readonly System.Windows.Shapes.Rectangle[] _spectrumBars = new System.Windows.Shapes.Rectangle[SpectrumBarCount];
    private bool _spectrumInitialized;

    public SystemMonitorWindow(
        SettingsService settingsService,
        SystemMonitorService monitorService,
        AudioVisualizerService audioService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _monitorService = monitorService;
        _audioService = audioService;

        WidgetBehavior.Attach(
            this,
            _settingsService,
            () => _settingsService.Current.SystemMonitor,
            DesktopZOrderHelper.WidgetLayer.DesktopPinned,
            GetDefaultPosition,
            useAcrylic: true,
            noActivate: true,
            minWidth: 220,
            minHeight: 180,
            onEditModeVisualChanged: unlocked =>
            {
                bool locked = !unlocked;
                CardBorder.BorderBrush = WidgetBehavior.IsEditMode && unlocked
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x58, 0xB8, 0xFF))
                    : (System.Windows.Media.Brush)FindResource("GlassBorderSubtle");
                LockIcon.Text = locked ? "\uE72E" : "\uE785";
                LockIcon.Foreground = locked ? (System.Windows.Media.Brush)FindResource("AccentBlue") : (System.Windows.Media.Brush)FindResource("GlassTextMuted");
                LockBtn.ToolTip = locked ? "Đang khóa — bấm để mở khóa" : "Đang mở khóa — bấm để khóa vị trí";
            });

        SpectrumCanvas.SizeChanged += (_, _) => LayoutSpectrumBars();
        _monitorService.StatsUpdated += OnStatsUpdated;
        _monitorService.AudioStateChanged += OnAudioStateChanged;
        _audioService.SpectrumUpdated += OnSpectrumUpdated;
        RefreshLocalization();
    }

    private void OnAudioStateChanged(string deviceName, int vol, bool muted)
    {
        Dispatcher.BeginInvoke(() =>
        {
            bool isVi = string.Equals(_settingsService.Current.Language, "vi", StringComparison.OrdinalIgnoreCase);
            AudioVolText.Text = muted
                ? (isVi ? "Âm thanh · Tắt tiếng" : "Audio · Muted")
                : (isVi ? $"Âm thanh · {vol}%" : $"Audio · {vol}%");
            AudioDeviceText.Text = deviceName;
        });
    }

    private void LockBtn_OnClick(object sender, RoutedEventArgs e) => WidgetBehavior.LockWidget(this);

    public void ApplyDefaultPosition() => WidgetBehavior.ResetPosition(this, GetDefaultPosition);

    public void RefreshLocalization()
    {
        bool isVi = string.Equals(_settingsService.Current.Language, "vi", StringComparison.OrdinalIgnoreCase);
        HeaderLabel.Text = isVi ? "HỆ THỐNG" : "SYSTEM";
        NetworkHeaderLabel.Text = isVi ? "MẠNG" : "NETWORK";
    }

    private (double Left, double Top) GetDefaultPosition()
    {
        double screenW = SystemParameters.PrimaryScreenWidth;
        return (screenW - Width - 22, 18);
    }

    private void LayoutSpectrumBars()
    {
        double w = SpectrumCanvas.ActualWidth;
        double h = SpectrumCanvas.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        if (!_spectrumInitialized)
        {
            var barBrush = new LinearGradientBrush(
                Color.FromRgb(0x6C, 0xA8, 0xFF),
                Color.FromRgb(0xC0, 0x7A, 0xFF),
                90);
            barBrush.Freeze();

            for (int i = 0; i < SpectrumBarCount; i++)
            {
                var rect = new System.Windows.Shapes.Rectangle
                {
                    Fill = barBrush,
                    RadiusX = 1.5,
                    RadiusY = 1.5,
                    Height = 3
                };
                _spectrumBars[i] = rect;
                SpectrumCanvas.Children.Add(rect);
            }
            _spectrumInitialized = true;
        }

        double slotW = w / SpectrumBarCount;
        double barW = Math.Max(2.0, slotW - 2.0);
        for (int i = 0; i < SpectrumBarCount; i++)
        {
            _spectrumBars[i].Width = barW;
            Canvas.SetLeft(_spectrumBars[i], (i * slotW) + 1.0);
            Canvas.SetBottom(_spectrumBars[i], 0);
        }
    }

    private void OnSpectrumUpdated(AudioSpectrumSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (!_spectrumInitialized)
            {
                return;
            }

            double maxH = Math.Max(12, SpectrumCanvas.ActualHeight - 4);
            for (int i = 0; i < SpectrumBarCount; i++)
            {
                float level = i < snapshot.Bars.Length ? snapshot.Bars[i] : 0f;
                _spectrumBars[i].Height = Math.Max(3.0, level * maxH);
            }
        });
    }

    private void OnStatsUpdated(SystemStatsSnapshot stats)
    {
        Dispatcher.BeginInvoke(() => ApplyStats(stats));
    }

    private void ApplyStats(SystemStatsSnapshot stats)
    {
        bool isVi = string.Equals(_settingsService.Current.Language, "vi", StringComparison.OrdinalIgnoreCase);

        int cpuRounded = (int)Math.Round(stats.CpuPercent);
        CpuPercentText.Text = $"{cpuRounded}%";
        CpuDetailText.Text = isVi
            ? $"{stats.CpuClockGHz:0.0} GHz · {stats.LogicalThreads} luồng"
            : $"{stats.CpuClockGHz:0.0} GHz · {stats.LogicalThreads} threads";
        UpdateCpuArc(stats.CpuPercent);

        int upHours = (int)stats.Uptime.TotalHours;
        UptimeText.Text = isVi
            ? $"Đã chạy {upHours}:{stats.Uptime.Minutes:00}"
            : $"Uptime {upHours}:{stats.Uptime.Minutes:00}";

        AudioVolText.Text = stats.AudioMuted
            ? (isVi ? "Âm thanh · Tắt tiếng" : "Audio · Muted")
            : (isVi ? $"Âm thanh · {stats.AudioVolumePercent}%" : $"Audio · {stats.AudioVolumePercent}%");
        AudioDeviceText.Text = stats.AudioDeviceName;

        RamDetailText.Text = $"{stats.RamUsedGb:0.0} / {stats.RamTotalGb:0.0} GB · {stats.RamPercent:0}%";
        RamProgress.Value = stats.RamPercent;

        if (stats.HasBattery)
        {
            BatteryText.Visibility = Visibility.Visible;
            string prefix = isVi ? "Pin" : "Bat";
            BatteryText.Text = stats.IsCharging ? $"{prefix} {stats.BatteryPercent}% ⚡" : $"{prefix} {stats.BatteryPercent}%";
        }
        else
        {
            BatteryText.Visibility = Visibility.Collapsed;
        }

        NetworkSpeedText.Text = $"↓ {FormatSpeed(stats.NetworkDownKbps)}   ↑ {FormatSpeed(stats.NetworkUpKbps)}";
        RenderSparklines(stats.NetworkDownHistory, stats.NetworkUpHistory);
    }

    private void UpdateCpuArc(double percent)
    {
        double clamped = Math.Clamp(percent, 0.5, 99.9);
        double angle = clamped / 100.0 * 360.0;
        const double radius = 33.0;
        const double center = 36.0;

        double startRad = -Math.PI / 2.0;
        double endRad = startRad + (angle * Math.PI / 180.0);

        var startPt = new Point(center + (radius * Math.Cos(startRad)), center + (radius * Math.Sin(startRad)));
        var endPt = new Point(center + (radius * Math.Cos(endRad)), center + (radius * Math.Sin(endRad)));

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(startPt, false, false);
            ctx.ArcTo(endPt, new Size(radius, radius), 0, angle > 180.0, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();
        CpuArcPath.Data = geo;
    }

    private void RenderSparklines(double[] down, double[] up)
    {
        double w = Math.Max(60, NetDownLine.Parent is FrameworkElement fe ? fe.ActualWidth - 4 : 260);
        double h = Math.Max(20, NetDownLine.Parent is FrameworkElement fe2 ? fe2.ActualHeight - 4 : 34);

        double peak = 10.0;
        foreach (double v in down) if (v > peak) peak = v;
        foreach (double v in up) if (v > peak) peak = v;

        NetDownLine.Points = BuildPoints(down, w, h, peak);
        NetUpLine.Points = BuildPoints(up, w, h, peak);
    }

    private static PointCollection BuildPoints(double[] values, double width, double height, double peak)
    {
        var pts = new PointCollection(values.Length);
        if (values.Length == 0)
        {
            return pts;
        }

        double step = values.Length > 1 ? width / (values.Length - 1) : width;
        for (int i = 0; i < values.Length; i++)
        {
            double x = i * step;
            double y = height - (Math.Clamp(values[i] / peak, 0, 1) * (height - 4)) - 2;
            pts.Add(new Point(x, y));
        }

        return pts;
    }

    private static string FormatSpeed(double kbps)
    {
        if (kbps >= 1024)
        {
            return $"{kbps / 1024.0:0.0} MB/s";
        }
        return $"{kbps:0.0} KB/s";
    }

    protected override void OnClosed(EventArgs e)
    {
        _monitorService.StatsUpdated -= OnStatsUpdated;
        _monitorService.AudioStateChanged -= OnAudioStateChanged;
        _audioService.SpectrumUpdated -= OnSpectrumUpdated;
        base.OnClosed(e);
    }
}
