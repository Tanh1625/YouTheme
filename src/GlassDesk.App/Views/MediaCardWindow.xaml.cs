using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App.Views;

public partial class MediaCardWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly MediaService _mediaService;
    private readonly DispatcherTimer _progressTimer;
    private string _lastThumbTrackKey = string.Empty;
    private int _lastThumbLen;
    private TimeSpan _currentDuration = TimeSpan.Zero;

    public MediaCardWindow(SettingsService settingsService, MediaService mediaService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _mediaService = mediaService;

        WidgetBehavior.Attach(
            this,
            _settingsService,
            () => _settingsService.Current.MediaCard,
            DesktopZOrderHelper.WidgetLayer.DesktopPinned,
            GetDefaultPosition,
            useAcrylic: true,
            noActivate: true,
            minWidth: 210,
            minHeight: 82,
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

        _mediaService.MediaChanged += OnMediaChanged;

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _progressTimer.Tick += (_, _) => UpdateProgressTick();
        _progressTimer.Start();

        Loaded += (_, _) => ApplySnapshot(_mediaService.GetCurrentSnapshot());
    }

    public void ApplyDefaultPosition() => WidgetBehavior.ResetPosition(this, GetDefaultPosition);

    private (double Left, double Top) GetDefaultPosition()
    {
        double screenW = SystemParameters.PrimaryScreenWidth;
        return ((screenW - Width) / 2.0, 192);
    }

    private void OnMediaChanged(MediaSessionSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(() => ApplySnapshot(snapshot));
    }

    private void ApplySnapshot(MediaSessionSnapshot snapshot)
    {
        if (!snapshot.HasSession)
        {
            SourceLabel.Text = "MEDIA";
            TitleText.Text = "Chưa có nhạc đang phát";
            ArtistText.Text = "Mở Spotify hoặc trình duyệt để phát";
            PlayPauseGlyph.Text = "\uE768";
            TrackProgress.Value = 0;
            ElapsedText.Text = "0:00";
            DurationText.Text = "0:00";
            AlbumArtImage.Source = null;
            _lastThumbTrackKey = string.Empty;
            _lastThumbLen = 0;
            _currentDuration = TimeSpan.Zero;
            return;
        }

        SourceLabel.Text = snapshot.SourceApp;
        TitleText.Text = snapshot.Title;
        ArtistText.Text = string.IsNullOrWhiteSpace(snapshot.Artist) ? snapshot.SourceApp : snapshot.Artist;
        PlayPauseGlyph.Text = snapshot.IsPlaying ? "\uE769" : "\uE768";
        _currentDuration = snapshot.Duration;

        int thumbLen = snapshot.ThumbnailBytes?.Length ?? 0;
        if (!string.Equals(_lastThumbTrackKey, snapshot.TrackKey, StringComparison.Ordinal) ||
            (thumbLen > 0 && thumbLen != _lastThumbLen))
        {
            _lastThumbTrackKey = snapshot.TrackKey;
            _lastThumbLen = thumbLen;
            AlbumArtImage.Source = ImageUtils.DecodeThumbnail(snapshot.ThumbnailBytes, 140);
        }

        UpdateProgressValues(snapshot.Position, snapshot.Duration);
    }

    private void UpdateProgressTick()
    {
        var snap = _mediaService.GetCurrentSnapshot();
        if (snap.HasSession && snap.IsPlaying)
        {
            UpdateProgressValues(snap.Position, snap.Duration);
        }
    }

    private void UpdateProgressValues(TimeSpan pos, TimeSpan dur)
    {
        if (dur.TotalSeconds > 0.5)
        {
            TrackProgress.Maximum = dur.TotalSeconds;
            TrackProgress.Value = Math.Clamp(pos.TotalSeconds, 0, dur.TotalSeconds);
            ElapsedText.Text = FormatTime(pos);
            DurationText.Text = FormatTime(dur);
        }
        else
        {
            TrackProgress.Maximum = 100;
            TrackProgress.Value = 0;
            ElapsedText.Text = "0:00";
            DurationText.Text = "0:00";
        }
    }

    private static string FormatTime(TimeSpan ts)
    {
        return ts.TotalHours >= 1
            ? ts.ToString(@"h\:mm\:ss")
            : ts.ToString(@"m\:ss");
    }

    private void LockBtn_OnClick(object sender, RoutedEventArgs e) => WidgetBehavior.LockWidget(this);

    private async void PrevBtn_OnClick(object sender, RoutedEventArgs e) => await _mediaService.PreviousAsync();
    private async void PlayPauseBtn_OnClick(object sender, RoutedEventArgs e) => await _mediaService.TogglePlayPauseAsync();
    private async void NextBtn_OnClick(object sender, RoutedEventArgs e) => await _mediaService.NextAsync();

    private async void TrackProgress_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_currentDuration.TotalSeconds <= 1)
        {
            return;
        }

        double ratio = Math.Clamp(e.GetPosition(TrackProgress).X / Math.Max(1, TrackProgress.ActualWidth), 0, 1);
        await _mediaService.SeekAsync(TimeSpan.FromSeconds(_currentDuration.TotalSeconds * ratio));
    }

    protected override void OnClosed(EventArgs e)
    {
        _progressTimer.Stop();
        _mediaService.MediaChanged -= OnMediaChanged;
        base.OnClosed(e);
    }
}
