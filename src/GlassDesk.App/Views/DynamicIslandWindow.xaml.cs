using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Core.Utils;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App.Views;

public partial class DynamicIslandWindow : Window
{
    // Configurable brushes for active lyric line, karaoke spoken words, and surrounding lyric lines.
    private static readonly DropShadowEffect ActiveShadow = CreateFrozenShadow(14, 0.85, Color.FromRgb(0x06, 0x1A, 0x2E));
    private static readonly DropShadowEffect InactiveShadow = CreateFrozenShadow(10, 0.65, Colors.Black);

    private Brush _highlightLyricBrush = CreateFrozenBrush(Color.FromRgb(0x78, 0xD8, 0xFF));
    private Brush _karaokePendingBrush = CreateFrozenBrush(Color.FromArgb(0xD8, 0xF5, 0xF7, 0xFA));
    private Brush _inactiveLyricBrush = CreateFrozenBrush(Color.FromArgb(0xFF, 0xEB, 0xF0, 0xF6));

    private readonly SettingsService _settingsService;
    private readonly MediaService _mediaService;
    private readonly LyricsService _lyricsService;
    private readonly AudioVisualizerService _audioService;
    private readonly DispatcherTimer _lyricTimer;
    private readonly DispatcherTimer _typewriterTimer;
    private readonly DispatcherTimer _hoverHideTimer;
    private readonly PopupDismissHelper _stylePopupDismiss;
    private readonly Border[] _miniBars;
    private bool _colorDialogOpen;
    private readonly List<TextBlock> _trackLineBlocks = [];

    private LyricsTrack? _activeLyrics;
    private string _currentTrackKey = string.Empty;
    private int _lastThumbLen;
    private string _fallbackTitle = "GlassDesk · Sẵn sàng";

    private int _lastLineIndex = int.MinValue;
    private string _lastSingleText = string.Empty;
    private string _lastKaraokeKey = string.Empty;
    private string _typewriterFullText = string.Empty;
    private int _typewriterIndex;
    private int _transitionId;
    private bool _alignRight;

    public DynamicIslandWindow(
        SettingsService settingsService,
        MediaService mediaService,
        LyricsService lyricsService,
        AudioVisualizerService audioService)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _mediaService = mediaService;
        _lyricsService = lyricsService;
        _audioService = audioService;
        _miniBars = [Bar0, Bar1, Bar2, Bar3, Bar4];
        RefreshLyricColors(applyLive: false);

        WidgetBehavior.Attach(
            this,
            _settingsService,
            () => _settingsService.Current.DynamicIsland,
            DesktopZOrderHelper.WidgetLayer.AlwaysOnTop,
            GetDefaultPosition,
            useAcrylic: false,
            noActivate: true,
            allowWindowChromeResize: true,
            minWidth: 240,
            minHeight: 38,
            onEditModeVisualChanged: unlocked =>
            {
                bool locked = !unlocked;
                EditBorder.Visibility = WidgetBehavior.IsEditMode && unlocked ? Visibility.Visible : Visibility.Collapsed;
                ResizeThumb.Visibility = unlocked && (IsMouseOver || WidgetBehavior.IsEditMode) ? Visibility.Visible : Visibility.Collapsed;
                HoverControlsBar.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation((WidgetBehavior.IsEditMode || IsMouseOver) ? 1.0 : 0.45, TimeSpan.FromMilliseconds(120)));
                TransportControlsBar.BeginAnimation(
                    OpacityProperty,
                    new DoubleAnimation((WidgetBehavior.IsEditMode || IsMouseOver) ? 1.0 : 0.52, TimeSpan.FromMilliseconds(120)));

                string glyph = locked ? "\uE72E" : "\uE785";
                var brush = locked ? (Brush)FindResource("AccentBlue") : (Brush)FindResource("GlassTextSecondary");
                string tip = locked ? "Đang khóa — bấm để mở khóa" : "Đang mở khóa — bấm để khóa vị trí";
                LockIcon.Text = glyph;
                LockIcon.Foreground = brush;
                LockBtn.ToolTip = tip;
                PillLockIcon.Text = glyph;
                PillLockIcon.Foreground = brush;
                PillLockBtn.ToolTip = tip;
            },
            participateInCollision: false);

        _hoverHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _hoverHideTimer.Tick += (_, _) =>
        {
            _hoverHideTimer.Stop();
            if (!IsMouseOver && !HoverControlsBar.IsMouseOver && !TransportControlsBar.IsMouseOver && !WidgetBehavior.IsEditMode && !LyricStylePopup.IsOpen)
            {
                HoverControlsBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, TimeSpan.FromMilliseconds(220)));
                TransportControlsBar.BeginAnimation(OpacityProperty, new DoubleAnimation(0.52, TimeSpan.FromMilliseconds(220)));
                ResizeThumb.Visibility = Visibility.Collapsed;
            }
        };

        _stylePopupDismiss = new PopupDismissHelper(
            LyricStylePopup,
            () => _settingsService.Current.LyricLayoutStyle == LyricLayoutStyle.CompactPill ? StyleBtn : StyleToolbarBtn,
            () => _colorDialogOpen);

        _mediaService.MediaChanged += OnMediaChanged;
        _audioService.SpectrumUpdated += OnSpectrumUpdated;

        _lyricTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        _lyricTimer.Tick += (_, _) => UpdateActiveLyric();
        _lyricTimer.Start();

        _typewriterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _typewriterTimer.Tick += (_, _) => StepTypewriter();

        SizeChanged += (_, _) =>
        {
            UpdateHorizontalAlignmentForPosition();
            if (_lastLineIndex >= 0)
            {
                ScrollToTrackLine(_lastLineIndex, animate: false);
            }
        };

        LocationChanged += (_, _) => UpdateHorizontalAlignmentForPosition();

        Loaded += (_, _) =>
        {
            UpdateHorizontalAlignmentForPosition();
            RefreshLayoutMode();
            OnMediaChanged(_mediaService.GetCurrentSnapshot());
        };
    }

    private void UpdateHorizontalAlignmentForPosition()
    {
        double width = ActualWidth > 0 ? ActualWidth : Width;
        if (double.IsNaN(width) || width <= 0 || double.IsNaN(Left) || double.IsNaN(Top))
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var centerPx = new System.Drawing.Point(
            (int)Math.Round((Left + width / 2.0) * dpi.DpiScaleX),
            (int)Math.Round((Top + Math.Max(40, ActualHeight) / 2.0) * dpi.DpiScaleY));
        var area = System.Windows.Forms.Screen.FromPoint(centerPx).WorkingArea;

        double workLeft = area.Left / dpi.DpiScaleX;
        double workRight = area.Right / dpi.DpiScaleX;
        double leftGap = Left - workLeft;
        double rightGap = workRight - (Left + width);

        // Snap alignment to right when pulled near the right edge; otherwise keep default left alignment.
        bool alignRight = rightGap <= 90 && leftGap > 90;
        if (alignRight == _alignRight)
        {
            return;
        }

        _alignRight = alignRight;
        var hAlign = alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        HoverControlsBar.HorizontalAlignment = hAlign;
        TransportControlsBar.HorizontalAlignment = hAlign;
        var tAlign = alignRight ? TextAlignment.Right : TextAlignment.Left;
        var origin = new Point(alignRight ? 1.0 : 0.0, 0.5);

        foreach (var tb in _trackLineBlocks)
        {
            tb.HorizontalAlignment = hAlign;
            tb.TextAlignment = tAlign;
            tb.RenderTransformOrigin = origin;
        }
    }

    public void ApplyDefaultPosition() => WidgetBehavior.ResetPosition(this, GetDefaultPosition);

    public void RefreshLayoutMode()
    {
        RefreshLyricColors(applyLive: true);
        var layout = _settingsService.Current.LyricLayoutStyle;
        bool isPill = layout == LyricLayoutStyle.CompactPill;
        var p = _settingsService.Current.DynamicIsland;

        FloatingLyricsView.Visibility = isPill ? Visibility.Collapsed : Visibility.Visible;
        CompactPillView.Visibility = isPill ? Visibility.Visible : Visibility.Collapsed;

        if (isPill)
        {
            ResizeThumb.Visibility = Visibility.Collapsed;
            Width = 460;
            Height = 38;
            if (!p.Left.HasValue && !p.Top.HasValue)
            {
                Left = (SystemParameters.PrimaryScreenWidth - Width) / 2.0;
                Top = 10;
            }
            else
            {
                double maxLeft = Math.Max(0, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width);
                double maxTop = Math.Max(0, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height);
                Left = Math.Clamp(Left, SystemParameters.VirtualScreenLeft, maxLeft);
                Top = Math.Clamp(Top, SystemParameters.VirtualScreenTop, maxTop);
            }
        }
        else
        {
            double targetW = p.Width is >= 260 ? p.Width.Value : 500;
            double targetH = p.Height is >= 140 ? p.Height.Value : 210;
            Width = targetW;
            Height = targetH;

            if (!p.Left.HasValue && !p.Top.HasValue)
            {
                Left = 40;
                Top = 30;
            }
            else
            {
                double maxLeft = Math.Max(0, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - Width);
                double maxTop = Math.Max(0, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - Height);
                Left = Math.Clamp(Left, SystemParameters.VirtualScreenLeft, maxLeft);
                Top = Math.Clamp(Top, SystemParameters.VirtualScreenTop, maxTop);
            }

            UpdateHorizontalAlignmentForPosition();
        }

        _lastLineIndex = int.MinValue;
        _lastSingleText = string.Empty;
        _lastKaraokeKey = string.Empty;
        RebuildTrackElements();
        UpdateActiveLyric();
    }

    private (double Left, double Top) GetDefaultPosition()
    {
        if (_settingsService.Current.LyricLayoutStyle == LyricLayoutStyle.CompactPill)
        {
            return ((SystemParameters.PrimaryScreenWidth - Width) / 2.0, 10);
        }

        return (40, 30);
    }

    private void OnMediaChanged(MediaSessionSnapshot snapshot)
    {
        _ = HandleMediaChangedAsync(snapshot);
    }

    private async Task HandleMediaChangedAsync(MediaSessionSnapshot snapshot)
    {
        if (!snapshot.HasSession)
        {
            _currentTrackKey = string.Empty;
            _lastThumbLen = 0;
            _activeLyrics = null;
            _lastLineIndex = int.MinValue;
            _fallbackTitle = "GlassDesk · Sẵn sàng";
            await Dispatcher.InvokeAsync(() =>
            {
                UpdatePlayPauseGlyph(false);
                MiniAlbumArt.Source = null;
                RebuildTrackElements();
                ShowFallbackText(_fallbackTitle);
            });
            return;
        }

        await Dispatcher.InvokeAsync(() => UpdatePlayPauseGlyph(snapshot.IsPlaying));

        _fallbackTitle = string.IsNullOrWhiteSpace(snapshot.Artist)
            ? snapshot.Title
            : $"{snapshot.Title} — {snapshot.Artist}";

        bool trackChanged = !string.Equals(_currentTrackKey, snapshot.TrackKey, StringComparison.Ordinal);
        int thumbLen = snapshot.ThumbnailBytes?.Length ?? 0;

        if (trackChanged)
        {
            _currentTrackKey = snapshot.TrackKey;
            _lastThumbLen = thumbLen;
            _activeLyrics = null;
            _lastLineIndex = int.MinValue;

            await Dispatcher.InvokeAsync(() =>
            {
                MiniAlbumArt.Source = ImageUtils.DecodeThumbnail(snapshot.ThumbnailBytes, 64);
                RebuildTrackElements();
                ShowFallbackText(_fallbackTitle);
            });

            if (_settingsService.Current.EnableLyricsLookup)
            {
                var fetched = await _lyricsService.GetLyricsAsync(
                    snapshot.TrackKey,
                    snapshot.Title,
                    snapshot.Artist,
                    snapshot.Duration);

                if (string.Equals(_currentTrackKey, snapshot.TrackKey, StringComparison.Ordinal))
                {
                    _activeLyrics = fetched;
                    await Dispatcher.InvokeAsync(() =>
                    {
                        RebuildTrackElements();
                        UpdateActiveLyric();
                    });
                }
            }
        }
        else if (thumbLen > 0 && thumbLen != _lastThumbLen)
        {
            _lastThumbLen = thumbLen;
            await Dispatcher.InvokeAsync(() =>
            {
                MiniAlbumArt.Source = ImageUtils.DecodeThumbnail(snapshot.ThumbnailBytes, 64);
            });
        }
    }

    private void RebuildTrackElements()
    {
        _trackLineBlocks.Clear();
        LyricsTrackPanel.Children.Clear();
        TrackScrollTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        TrackScrollTranslate.Y = 0;

        var lines = _activeLyrics?.SyncedLines;
        if (lines is null || lines.Count == 0)
        {
            return;
        }

        for (int i = 0; i < lines.Count; i++)
        {
            var tb = CreateTrackLineBlock(lines[i].Text, isActive: false);
            _trackLineBlocks.Add(tb);
            LyricsTrackPanel.Children.Add(tb);
        }

        LyricsTrackPanel.UpdateLayout();
    }

    private TextBlock CreateTrackLineBlock(string text, bool isActive)
    {
        var tb = new TextBlock
        {
            Text = text,
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            LineHeight = 27,
            Foreground = isActive ? _highlightLyricBrush : _inactiveLyricBrush,
            Opacity = isActive ? 1.0 : 0.44,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = _alignRight ? TextAlignment.Right : TextAlignment.Left,
            HorizontalAlignment = _alignRight ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            Margin = new Thickness(0, 4, 0, 8),
            RenderTransformOrigin = new Point(_alignRight ? 1.0 : 0.0, 0.5),
            Effect = isActive ? ActiveShadow : InactiveShadow
        };

        var scale = isActive ? 1.0 : 0.86;
        tb.RenderTransform = new TransformGroup
        {
            Children =
            {
                new ScaleTransform(scale, scale),
                new TranslateTransform(0, 0)
            }
        };

        return tb;
    }

    private void UpdateActiveLyric()
    {
        var snap = _mediaService.GetCurrentSnapshot();
        if (!snap.HasSession)
        {
            ShowFallbackText(_fallbackTitle);
            return;
        }

        var lines = _activeLyrics?.SyncedLines;
        if (lines is null || lines.Count == 0)
        {
            ShowFallbackText(_fallbackTitle);
            return;
        }

        var (idx, progress) = LrcParser.GetActiveContext(lines, snap.Position);
        if (idx < 0)
        {
            if (_lastLineIndex != -1)
            {
                _lastLineIndex = -1;
                SetActiveTrackLine(-1, animate: false);
                RenderPillState(lines[0].Text, animate: true);
            }
            return;
        }

        string active = lines[idx].Text;
        if (idx != _lastLineIndex)
        {
            int prevIdx = _lastLineIndex;
            _lastLineIndex = idx;
            TransitionTrackLine(prevIdx, idx);
            RenderPillState(active, animate: true);
        }

        if (_settingsService.Current.LyricLayoutStyle == LyricLayoutStyle.FloatingKaraoke &&
            _settingsService.Current.LyricAnimationStyle != LyricAnimationStyle.Typewriter &&
            idx < _trackLineBlocks.Count)
        {
            ApplyWordHighlight(_trackLineBlocks[idx], active, progress);
        }
    }

    private void ShowFallbackText(string text)
    {
        if (_trackLineBlocks.Count == 1 && string.Equals(_lastSingleText, text, StringComparison.Ordinal))
        {
            return;
        }

        _lastSingleText = text;
        if (_trackLineBlocks.Count == 0)
        {
            LyricsTrackPanel.Children.Clear();
            var tb = CreateTrackLineBlock(text, isActive: true);
            _trackLineBlocks.Add(tb);
            LyricsTrackPanel.Children.Add(tb);
            TrackScrollTranslate.Y = 2;
        }

        RenderPillState(text, animate: true);
    }

    private void SetActiveTrackLine(int activeIdx, bool animate)
    {
        for (int i = 0; i < _trackLineBlocks.Count; i++)
        {
            var tb = _trackLineBlocks[i];
            bool active = i == activeIdx;
            tb.Opacity = active ? 1.0 : 0.44;
            tb.Foreground = active ? _highlightLyricBrush : _inactiveLyricBrush;
            tb.Effect = active ? ActiveShadow : InactiveShadow;
            var scale = GetScaleTransform(tb);
            scale.ScaleX = active ? 1.0 : 0.86;
            scale.ScaleY = active ? 1.0 : 0.86;
        }

        ScrollToTrackLine(Math.Max(0, activeIdx), animate);
    }

    private void TransitionTrackLine(int prevIdx, int nextIdx)
    {
        if (_settingsService.Current.LyricLayoutStyle == LyricLayoutStyle.CompactPill ||
            nextIdx < 0 || nextIdx >= _trackLineBlocks.Count)
        {
            return;
        }

        var style = _settingsService.Current.LyricAnimationStyle;
        bool instant = style == LyricAnimationStyle.Instant;
        var dur = instant ? TimeSpan.Zero : TimeSpan.FromMilliseconds(320);
        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };

        if (prevIdx >= 0 && prevIdx < _trackLineBlocks.Count)
        {
            var oldTb = _trackLineBlocks[prevIdx];
            oldTb.Inlines.Clear();
            oldTb.Text = _activeLyrics?.SyncedLines[prevIdx].Text ?? oldTb.Text;
            oldTb.Foreground = _inactiveLyricBrush;
            oldTb.Effect = InactiveShadow;

            var oldScale = GetScaleTransform(oldTb);
            if (instant)
            {
                oldTb.Opacity = 0.44;
                oldScale.ScaleX = 0.86;
                oldScale.ScaleY = 0.86;
            }
            else
            {
                oldTb.BeginAnimation(OpacityProperty, new DoubleAnimation(0.44, dur) { EasingFunction = easeOut });
                oldScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, dur) { EasingFunction = easeOut });
                oldScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, dur) { EasingFunction = easeOut });
            }
        }

        var newTb = _trackLineBlocks[nextIdx];
        string fullLine = _activeLyrics?.SyncedLines[nextIdx].Text ?? newTb.Text;
        newTb.Inlines.Clear();
        newTb.Text = fullLine;
        newTb.Foreground = _highlightLyricBrush;
        newTb.Effect = ActiveShadow;

        var newScale = GetScaleTransform(newTb);
        _typewriterTimer.Stop();

        if (instant)
        {
            newTb.Opacity = 1.0;
            newScale.ScaleX = 1.0;
            newScale.ScaleY = 1.0;
        }
        else if (style == LyricAnimationStyle.Typewriter)
        {
            newTb.Opacity = 1.0;
            newScale.ScaleX = 1.0;
            newScale.ScaleY = 1.0;
            _typewriterFullText = fullLine;
            _typewriterIndex = 0;
            newTb.Text = string.Empty;
            _typewriterTimer.Tag = newTb;
            _typewriterTimer.Start();
        }
        else if (style == LyricAnimationStyle.ScalePop)
        {
            var popEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
            newTb.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, dur) { EasingFunction = easeOut });
            newScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.86, 1.0, dur) { EasingFunction = popEase });
            newScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.86, 1.0, dur) { EasingFunction = popEase });
        }
        else
        {
            newTb.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, dur) { EasingFunction = easeOut });
            newScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = easeOut });
            newScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = easeOut });
        }

        // Slide the lyric track smoothly so the active line glides to the focal band.
        ScrollToTrackLine(nextIdx, animate: !instant);
    }

    private void ScrollToTrackLine(int index, bool animate)
    {
        if (index < 0 || index >= _trackLineBlocks.Count)
        {
            return;
        }

        LyricsTrackPanel.UpdateLayout();
        var targetTb = _trackLineBlocks[index];
        double topInPanel = targetTb.TransformToVisual(LyricsTrackPanel).Transform(new Point(0, 0)).Y;

        // Place active line near top focal band while leaving room for the previous dimmed line above it.
        double desiredOffset = 28.0 - topInPanel;

        if (!animate)
        {
            TrackScrollTranslate.BeginAnimation(TranslateTransform.YProperty, null);
            TrackScrollTranslate.Y = desiredOffset;
            return;
        }

        var slideAnim = new DoubleAnimation(desiredOffset, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        TrackScrollTranslate.BeginAnimation(TranslateTransform.YProperty, slideAnim);
    }

    private static ScaleTransform GetScaleTransform(TextBlock tb)
    {
        if (tb.RenderTransform is TransformGroup group && group.Children[0] is ScaleTransform s)
        {
            return s;
        }

        var created = new ScaleTransform(1.0, 1.0);
        tb.RenderTransform = new TransformGroup { Children = { created, new TranslateTransform(0, 0) } };
        return created;
    }

    private void RenderPillState(string text, bool animate)
    {
        if (_settingsService.Current.LyricLayoutStyle != LyricLayoutStyle.CompactPill)
        {
            return;
        }

        Height = 38;

        if (!animate)
        {
            PillLyricText.Text = text;
            return;
        }

        var style = _settingsService.Current.LyricAnimationStyle;
        int id = ++_transitionId;
        _typewriterTimer.Stop();

        PillLyricText.BeginAnimation(OpacityProperty, null);
        PillTranslate.BeginAnimation(TranslateTransform.YProperty, null);
        PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        PillBlur.BeginAnimation(BlurEffect.RadiusProperty, null);

        if (style == LyricAnimationStyle.Instant)
        {
            ResetPillTransforms();
            PillLyricText.Text = text;
            return;
        }

        if (style == LyricAnimationStyle.Typewriter)
        {
            ResetPillTransforms();
            PillLyricText.Opacity = 0.3;
            PillLyricText.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(180)));
            _typewriterFullText = text;
            _typewriterIndex = 0;
            PillLyricText.Text = string.Empty;
            _typewriterTimer.Tag = PillLyricText;
            _typewriterTimer.Start();
            return;
        }

        var fadeOut = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(130))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        };

        if (style == LyricAnimationStyle.SlideUp)
        {
            PillTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, -8, TimeSpan.FromMilliseconds(130)));
        }

        fadeOut.Completed += (_, _) =>
        {
            if (_transitionId != id)
            {
                return;
            }

            ResetPillTransforms();
            PillLyricText.Text = text;

            var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            var dur = TimeSpan.FromMilliseconds(260);

            switch (style)
            {
                case LyricAnimationStyle.Fade:
                    PillLyricText.Opacity = 0.0;
                    PillLyricText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = easeOut });
                    break;

                case LyricAnimationStyle.SlideUp:
                    PillLyricText.Opacity = 0.0;
                    PillLyricText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = easeOut });
                    PillTranslate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, dur) { EasingFunction = easeOut });
                    break;

                case LyricAnimationStyle.ScalePop:
                    PillLyricText.Opacity = 0.0;
                    var popEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 };
                    PillLyricText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, dur) { EasingFunction = easeOut });
                    PillScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.90, 1.0, dur) { EasingFunction = popEase });
                    PillScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.90, 1.0, dur) { EasingFunction = popEase });
                    break;

                case LyricAnimationStyle.GlowBlur:
                    PillLyricText.Opacity = 0.0;
                    PillLyricText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(300)) { EasingFunction = easeOut });
                    PillBlur.BeginAnimation(BlurEffect.RadiusProperty, new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(300)) { EasingFunction = easeOut });
                    break;
            }
        };

        PillLyricText.BeginAnimation(OpacityProperty, fadeOut);
    }

    private void ApplyWordHighlight(TextBlock targetTb, string line, double progress)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length <= 1)
        {
            return;
        }

        int litCount = Math.Clamp((int)Math.Ceiling(progress * words.Length), 1, words.Length);
        string key = $"{line}|{litCount}";
        if (string.Equals(key, _lastKaraokeKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastKaraokeKey = key;
        string spoken = string.Join(' ', words.Take(litCount));
        string pending = litCount < words.Length ? " " + string.Join(' ', words.Skip(litCount)) : string.Empty;

        targetTb.Inlines.Clear();
        targetTb.Inlines.Add(new Run(spoken) { Foreground = _highlightLyricBrush });
        if (!string.IsNullOrEmpty(pending))
        {
            targetTb.Inlines.Add(new Run(pending) { Foreground = _karaokePendingBrush });
        }
    }

    private void StepTypewriter()
    {
        if (_typewriterTimer.Tag is not TextBlock tb || _typewriterIndex >= _typewriterFullText.Length)
        {
            _typewriterTimer.Stop();
            return;
        }

        int step = Math.Max(1, _typewriterFullText.Length / 14);
        _typewriterIndex = Math.Min(_typewriterFullText.Length, _typewriterIndex + step);
        tb.Text = _typewriterFullText[.._typewriterIndex];
    }

    private void ResetPillTransforms()
    {
        PillLyricText.Opacity = 1.0;
        PillTranslate.Y = 0;
        PillScale.ScaleX = 1.0;
        PillScale.ScaleY = 1.0;
        PillBlur.Radius = 0;
    }

    private void Root_OnMouseEnter(object sender, MouseEventArgs e)
    {
        _hoverHideTimer.Stop();
        HoverControlsBar.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
        TransportControlsBar.BeginAnimation(OpacityProperty, new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)));
        if (!_settingsService.Current.DynamicIsland.Pinned &&
            _settingsService.Current.LyricLayoutStyle != LyricLayoutStyle.CompactPill)
        {
            ResizeThumb.Visibility = Visibility.Visible;
        }
    }

    private void Root_OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (!WidgetBehavior.IsEditMode && !LyricStylePopup.IsOpen)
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

    private async void PrevBtn_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaService.PreviousAsync();
    }

    private async void PlayPauseBtn_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaService.TogglePlayPauseAsync();
    }

    private async void NextBtn_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        await _mediaService.NextAsync();
    }

    private void UpdatePlayPauseGlyph(bool isPlaying)
    {
        string glyph = isPlaying ? "\uE769" : "\uE768";
        PlayPauseIcon.Text = glyph;
        PillPlayPauseIcon.Text = glyph;
    }

    private void StyleBtn_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        HighlightSelectedStyles();
        LyricStylePopup.PlacementTarget = _settingsService.Current.LyricLayoutStyle == LyricLayoutStyle.CompactPill
            ? (UIElement)CompactPillView
            : FloatingLyricsView;
        LyricStylePopup.IsOpen = !LyricStylePopup.IsOpen;
    }

    private void PickLayoutStyle_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is string tag && Enum.TryParse<LyricLayoutStyle>(tag, out var layout))
        {
            _settingsService.Current.LyricLayoutStyle = layout;
            _settingsService.UpdateActivePreset();
            LyricStylePopup.IsOpen = false;
            RefreshLayoutMode();
            HighlightSelectedStyles();
        }
    }

    private void PickLyricStyle_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is string tag && Enum.TryParse<LyricAnimationStyle>(tag, out var style))
        {
            _settingsService.Current.LyricAnimationStyle = style;
            _settingsService.UpdateActivePreset();
            LyricStylePopup.IsOpen = false;
            HighlightSelectedStyles();

            int active = _lastLineIndex;
            _lastLineIndex = int.MinValue;
            _lastSingleText = string.Empty;
            if (active >= 0)
            {
                TransitionTrackLine(Math.Max(0, active - 1), active);
                _lastLineIndex = active;
            }
            else
            {
                UpdateActiveLyric();
            }
        }
    }

    private void HighlightSelectedStyles()
    {
        var activeLayout = _settingsService.Current.LyricLayoutStyle;
        var activeAnim = _settingsService.Current.LyricAnimationStyle;
        var accent = (Brush)FindResource("AccentBlue");
        var normal = (Brush)FindResource("GlassTextPrimary");

        LayoutMultiLine.Foreground = activeLayout == LyricLayoutStyle.FloatingMultiLine ? accent : normal;
        LayoutKaraoke.Foreground = activeLayout == LyricLayoutStyle.FloatingKaraoke ? accent : normal;
        LayoutPill.Foreground = activeLayout == LyricLayoutStyle.CompactPill ? accent : normal;

        OptFade.Foreground = activeAnim == LyricAnimationStyle.Fade ? accent : normal;
        OptSlideUp.Foreground = activeAnim == LyricAnimationStyle.SlideUp ? accent : normal;
        OptScalePop.Foreground = activeAnim == LyricAnimationStyle.ScalePop ? accent : normal;
        OptTypewriter.Foreground = activeAnim == LyricAnimationStyle.Typewriter ? accent : normal;
        OptGlowBlur.Foreground = activeAnim == LyricAnimationStyle.GlowBlur ? accent : normal;
        OptInstant.Foreground = activeAnim == LyricAnimationStyle.Instant ? accent : normal;

        var swatchStyle = TryFindResource("ColorSwatchButtonStyle") as Style;
        ColorHelper.PopulateSwatches(
            HighlightSwatchesPanel,
            ColorHelper.HighlightSwatches,
            _settingsService.Current.LyricHighlightColor,
            hex => ApplyLyricColor(isHighlight: true, hex),
            () => PickCustomLyricColor(isHighlight: true, Color.FromRgb(0x78, 0xD8, 0xFF)),
            swatchStyle);

        ColorHelper.PopulateSwatches(
            TextSwatchesPanel,
            ColorHelper.TextSwatches,
            _settingsService.Current.LyricTextColor,
            hex => ApplyLyricColor(isHighlight: false, hex),
            () => PickCustomLyricColor(isHighlight: false, Color.FromRgb(0xEB, 0xF0, 0xF6)),
            swatchStyle);
    }

    private void PickCustomLyricColor(bool isHighlight, Color fallback)
    {
        _colorDialogOpen = true;
        try
        {
            string currentHex = isHighlight ? _settingsService.Current.LyricHighlightColor : _settingsService.Current.LyricTextColor;
            var custom = ColorHelper.ShowCustomColorDialog(currentHex, fallback);
            if (custom is not null)
            {
                ApplyLyricColor(isHighlight, custom);
            }
        }
        finally
        {
            _colorDialogOpen = false;
        }
    }

    private void ApplyLyricColor(bool isHighlight, string hex)
    {
        if (isHighlight)
        {
            _settingsService.Current.LyricHighlightColor = hex;
        }
        else
        {
            _settingsService.Current.LyricTextColor = hex;
        }

        _settingsService.UpdateActivePreset();
        RefreshLyricColors(applyLive: true);
        HighlightSelectedStyles();
    }

    private void RefreshLyricColors(bool applyLive)
    {
        _highlightLyricBrush = ColorHelper.CreateFrozenBrush(
            _settingsService.Current.LyricHighlightColor,
            Color.FromRgb(0x78, 0xD8, 0xFF));
        _inactiveLyricBrush = ColorHelper.CreateFrozenBrush(
            _settingsService.Current.LyricTextColor,
            Color.FromArgb(0xFF, 0xEB, 0xF0, 0xF6));
        _karaokePendingBrush = ColorHelper.CreateFrozenBrush(
            _settingsService.Current.LyricTextColor,
            Color.FromArgb(0xD8, 0xF5, 0xF7, 0xFA),
            overrideAlpha: 0xD8);

        PillLyricText.Foreground = _highlightLyricBrush;

        if (!applyLive)
        {
            return;
        }

        for (int i = 0; i < _trackLineBlocks.Count; i++)
        {
            var tb = _trackLineBlocks[i];
            bool isSingleFallback = _activeLyrics?.SyncedLines is null || _activeLyrics.SyncedLines.Count == 0;
            bool isActive = isSingleFallback || i == _lastLineIndex;

            if (isActive && tb.Inlines.Count > 1)
            {
                tb.Inlines.FirstInline.Foreground = _highlightLyricBrush;
                if (tb.Inlines.LastInline != tb.Inlines.FirstInline)
                {
                    tb.Inlines.LastInline.Foreground = _karaokePendingBrush;
                }
            }
            else
            {
                tb.Foreground = isActive ? _highlightLyricBrush : _inactiveLyricBrush;
            }
        }
    }

    private void ResizeThumb_OnDragDelta(object sender, DragDeltaEventArgs e)
    {
        Width = Math.Clamp(Width + e.HorizontalChange, 240, 960);
        Height = Math.Clamp(Height + e.VerticalChange, 38, 360);
    }

    private void ResizeThumb_OnDragCompleted(object sender, DragCompletedEventArgs e)
    {
        var p = _settingsService.Current.DynamicIsland;
        p.Width = Math.Round(Width, 1);
        p.Height = Math.Round(Height, 1);
        _settingsService.UpdateActivePreset();
    }

    private void OnSpectrumUpdated(AudioSpectrumSnapshot frame)
    {
        if (_settingsService.Current.LyricLayoutStyle != LyricLayoutStyle.CompactPill)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (frame.IsSilent)
            {
                for (int i = 0; i < _miniBars.Length; i++)
                {
                    _miniBars[i].Height = 4;
                }
                return;
            }

            int[] sampleIdx = [2, 6, 10, 15, 20];
            for (int i = 0; i < _miniBars.Length; i++)
            {
                float v = frame.Bars[sampleIdx[i]];
                _miniBars[i].Height = 4 + (v * 12);
            }
        });
    }

    private async void Pill_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1 &&
            !WidgetBehavior.IsEditMode &&
            !LyricStylePopup.IsOpen &&
            !HoverControlsBar.IsMouseOver &&
            !TransportControlsBar.IsMouseOver)
        {
            await _mediaService.TogglePlayPauseAsync();
        }
    }

    private static Brush CreateFrozenBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }

    private static DropShadowEffect CreateFrozenShadow(double blur, double opacity, Color color)
    {
        var effect = new DropShadowEffect
        {
            BlurRadius = blur,
            ShadowDepth = 1.5,
            Opacity = opacity,
            Color = color
        };
        effect.Freeze();
        return effect;
    }

    protected override void OnClosed(EventArgs e)
    {
        _hoverHideTimer.Stop();
        _stylePopupDismiss.Dispose();
        _lyricTimer.Stop();
        _typewriterTimer.Stop();
        _mediaService.MediaChanged -= OnMediaChanged;
        _audioService.SpectrumUpdated -= OnSpectrumUpdated;
        base.OnClosed(e);
    }
}
