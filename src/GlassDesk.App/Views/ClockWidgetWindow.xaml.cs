using System.Globalization;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Core.Utils;
using GlassDesk.Native;

namespace GlassDesk.App.Views;

public partial class ClockWidgetWindow : Window
{
    private static readonly string[] VietnameseDays =
    [
        "Chủ Nhật", "Thứ Hai", "Thứ Ba", "Thứ Tư", "Thứ Năm", "Thứ Sáu", "Thứ Bảy"
    ];

    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _hoverHideTimer;
    private int _lastMinute = -1;
    private int _lastSecond = -1;
    private string _lastLang = string.Empty;
    private bool _last24h;
    private bool _lastShowLunar;
    private ClockStyle _lastClockStyle = (ClockStyle)(-1);
    private string _lastClockFont = string.Empty;

    public ClockWidgetWindow(SettingsService settingsService)
    {
        InitializeComponent();
        _settingsService = settingsService;

        WidgetBehavior.Attach(
            this,
            _settingsService,
            () => _settingsService.Current.Clock,
            DesktopZOrderHelper.WidgetLayer.DesktopPinned,
            GetDefaultPosition,
            useAcrylic: false,
            allowWindowChromeResize: true,
            minWidth: 180,
            minHeight: 64,
            onEditModeVisualChanged: unlocked =>
            {
                bool locked = !unlocked;
                EditBorder.Visibility = WidgetBehavior.IsEditMode && unlocked ? Visibility.Visible : Visibility.Collapsed;
                ResizeThumb.Visibility = unlocked && (IsMouseOver || WidgetBehavior.IsEditMode) ? Visibility.Visible : Visibility.Collapsed;
                HoverControlsBar.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation(IsMouseOver || WidgetBehavior.IsEditMode ? 1.0 : 0.42, TimeSpan.FromMilliseconds(120)));
                LockIcon.Text = locked ? "\uE72E" : "\uE785";
                LockIcon.Foreground = locked ? (Brush)FindResource("AccentBlue") : (Brush)FindResource("GlassTextSecondary");
                LockBtn.ToolTip = locked ? "Đang khóa — bấm để mở khóa" : "Đang mở khóa — bấm để khóa vị trí";
            });

        _hoverHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _hoverHideTimer.Tick += (_, _) =>
        {
            _hoverHideTimer.Stop();
            if (!IsMouseOver && !HoverControlsBar.IsMouseOver && !WidgetBehavior.IsEditMode)
            {
                HoverControlsBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.42, TimeSpan.FromMilliseconds(220)));
                ResizeThumb.Visibility = Visibility.Collapsed;
            }
        };

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => UpdateClock();
        _timer.Start();

        UpdateClock();
    }

    private void Root_OnMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverHideTimer.Stop();
        HoverControlsBar.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
        if (!_settingsService.Current.Clock.Pinned)
        {
            ResizeThumb.Visibility = Visibility.Visible;
        }
    }

    private void Root_OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!WidgetBehavior.IsEditMode)
        {
            _hoverHideTimer.Stop();
            _hoverHideTimer.Start();
        }
    }

    private void LockBtn_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        WidgetBehavior.LockWidget(this);
    }

    private void ResizeThumb_OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Clamp(Width + e.HorizontalChange, 180, 900);
        Height = Math.Clamp(Height + e.VerticalChange, 64, 380);
        WidgetBehavior.ResolveOverlaps(this, savePlacements: false);
    }

    private void ResizeThumb_OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var p = _settingsService.Current.Clock;
        p.Width = Math.Round(Width, 1);
        p.Height = Math.Round(Height, 1);
        WidgetBehavior.ResolveOverlaps(this, savePlacements: true);
        _settingsService.UpdateActivePreset();
    }

    public void ApplyDefaultPosition() => WidgetBehavior.ResetPosition(this, GetDefaultPosition);

    public void RefreshFormat() => UpdateClock();

    private (double Left, double Top) GetDefaultPosition()
    {
        double screenW = SystemParameters.PrimaryScreenWidth;
        return ((screenW - Width) / 2.0, 56);
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        var s = _settingsService.Current;
        string lang = s.Language;
        bool use24h = s.Use24HourClock;
        bool showLunar = s.ShowLunarDate;
        var style = s.ClockStyle;
        string fontName = string.IsNullOrWhiteSpace(s.ClockFontFamily) ? s.FontFamily : s.ClockFontFamily;
        bool showSeconds = style is ClockStyle.EditorialSplit or ClockStyle.GlassCard;

        bool styleOrFontChanged = style != _lastClockStyle || !string.Equals(fontName, _lastClockFont, StringComparison.OrdinalIgnoreCase);
        bool timeChanged = showSeconds ? (now.Second != _lastSecond || now.Minute != _lastMinute) : now.Minute != _lastMinute;

        if (!styleOrFontChanged &&
            !timeChanged &&
            string.Equals(lang, _lastLang, StringComparison.OrdinalIgnoreCase) &&
            use24h == _last24h &&
            showLunar == _lastShowLunar)
        {
            return;
        }

        _lastMinute = now.Minute;
        _lastSecond = now.Second;
        _lastLang = lang;
        _last24h = use24h;
        _lastShowLunar = showLunar;
        _lastClockStyle = style;
        _lastClockFont = fontName;

        try
        {
            var ff = new FontFamily(fontName);
            DateText.FontFamily = ff;
            LunarDateText.FontFamily = ff;
            TimeText.FontFamily = ff;
            SecondsText.FontFamily = ff;
            InlineTimeText.FontFamily = ff;
            InlineDayText.FontFamily = ff;
            InlineDateText.FontFamily = ff;
            InlineLunarText.FontFamily = ff;
        }
        catch { }

        bool isInline = style == ClockStyle.MinimalInline;
        StackedClockView.Visibility = isInline ? Visibility.Collapsed : Visibility.Visible;
        InlineClockView.Visibility = isInline ? Visibility.Visible : Visibility.Collapsed;
        ClockCardBorder.Visibility = style == ClockStyle.GlassCard ? Visibility.Visible : Visibility.Collapsed;
        SecondsText.Visibility = showSeconds ? Visibility.Visible : Visibility.Collapsed;
        LunarDateText.Visibility = showLunar ? Visibility.Visible : Visibility.Collapsed;
        InlineLunarText.Visibility = showLunar ? Visibility.Visible : Visibility.Collapsed;

        bool isVi = string.Equals(lang, "vi", StringComparison.OrdinalIgnoreCase);
        string dayName = isVi ? VietnameseDays[(int)now.DayOfWeek] : now.ToString("dddd", CultureInfo.InvariantCulture);
        string dateShort = isVi ? $"{now.Day} Tháng {now.Month}" : now.ToString("dd MMMM", CultureInfo.InvariantCulture);
        string fullDate = $"{dayName}, {dateShort}";
        string timeFormatted = use24h
            ? now.ToString("HH:mm")
            : now.ToString("hh:mm tt", CultureInfo.InvariantCulture);

        DateText.Text = style == ClockStyle.EditorialSplit ? fullDate.ToUpperInvariant() : fullDate;
        LunarDateText.Text = VietnameseCalendarHelper.FormatLunarDate(now, includeCanChi: true, isVi: isVi);
        TimeText.Text = timeFormatted;
        SecondsText.Text = $":{now:ss}";

        InlineTimeText.Text = timeFormatted;
        InlineDayText.Text = dayName;
        InlineDateText.Text = dateShort;
        InlineLunarText.Text = VietnameseCalendarHelper.FormatLunarCompact(now, isVi: isVi);
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        base.OnClosed(e);
    }
}
