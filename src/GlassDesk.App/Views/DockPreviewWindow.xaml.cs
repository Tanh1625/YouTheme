using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using GlassDesk.Core.Services;
using GlassDesk.Native;

namespace GlassDesk.App.Views;

public partial class DockPreviewWindow : Window
{
    public sealed class PreviewCardViewModel
    {
        public IntPtr Hwnd { get; init; }
        public string Title { get; init; } = string.Empty;
        public ImageSource? AppIcon { get; init; }
    }

    private readonly SettingsService _settingsService;
    private readonly List<IntPtr> _activeThumbnails = [];
    private readonly Action _onWindowClosedFromPreview;

    public DockPreviewWindow(SettingsService settingsService, Action onWindowClosedFromPreview)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _onWindowClosedFromPreview = onWindowClosedFromPreview;

        AcrylicHelper.ConfigureAcrylicWindow(
            this,
            _settingsService.Current.AcrylicTintColor,
            glassStyle: _settingsService.Current.GlassStyle);

        DesktopZOrderHelper.ConfigureWindowLayer(this, DesktopZOrderHelper.WidgetLayer.AlwaysOnTop, noActivate: true);
    }

    public void ShowForWindows(
        IReadOnlyList<TaskbarWindowInfo> windows,
        ImageSource? appIcon,
        Point anchorScreenCenterTop)
    {
        ClearThumbnails();

        if (windows.Count == 0)
        {
            Hide();
            return;
        }

        var cards = windows.Take(5).Select(w => new PreviewCardViewModel
        {
            Hwnd = w.Hwnd,
            Title = string.IsNullOrWhiteSpace(w.Title) ? "Window" : w.Title,
            AppIcon = appIcon
        }).ToList();

        PreviewCardsList.ItemsSource = cards;

        // Measure to position accurately centered above the hovered dock icon.
        if (!IsVisible)
        {
            Opacity = 0;
            Show();
        }

        UpdateLayout();

        double w = ActualWidth > 0 ? ActualWidth : (cards.Count * 220) + 16;
        double h = ActualHeight > 0 ? ActualHeight : 164;
        double screenW = SystemParameters.PrimaryScreenWidth;

        Left = Math.Clamp(anchorScreenCenterTop.X - (w / 2.0), 10, Math.Max(10, screenW - w - 10));
        Top = Math.Max(10, anchorScreenCenterTop.Y - h - 4);
        Opacity = 1;

        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, RegisterAllSlotThumbnails);
    }

    public void HidePreview()
    {
        ClearThumbnails();
        if (IsVisible)
        {
            Hide();
        }
    }

    private void ThumbSlot_OnLoaded(object sender, RoutedEventArgs e)
    {
        // Thumbnails are registered collectively once layout completes in ShowForWindows.
    }

    private void RegisterAllSlotThumbnails()
    {
        ClearThumbnails();
        if (!IsVisible)
        {
            return;
        }

        IntPtr destHwnd = new WindowInteropHelper(this).Handle;
        if (destHwnd == IntPtr.Zero)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        foreach (var slot in FindVisualChildren<Border>(PreviewCardsList))
        {
            if (slot.Name != "ThumbSlot" || slot.Tag is not PreviewCardViewModel vm || vm.Hwnd == IntPtr.Zero)
            {
                continue;
            }

            if (slot.ActualWidth < 10 || slot.ActualHeight < 10)
            {
                continue;
            }

            if (DwmThumbnailHelper.DwmRegisterThumbnail(destHwnd, vm.Hwnd, out IntPtr thumbId) != 0 || thumbId == IntPtr.Zero)
            {
                continue;
            }

            _activeThumbnails.Add(thumbId);

            Point topLeft = slot.TranslatePoint(new Point(0, 0), this);
            int slotX = (int)Math.Round(topLeft.X * dpi.DpiScaleX);
            int slotY = (int)Math.Round(topLeft.Y * dpi.DpiScaleY);
            int slotW = (int)Math.Round(slot.ActualWidth * dpi.DpiScaleX);
            int slotH = (int)Math.Round(slot.ActualHeight * dpi.DpiScaleY);

            int destLeft = slotX;
            int destTop = slotY;
            int destRight = slotX + slotW;
            int destBottom = slotY + slotH;

            if (DwmThumbnailHelper.DwmQueryThumbnailSourceSize(thumbId, out var srcSize) == 0 &&
                srcSize.x > 0 && srcSize.y > 0)
            {
                double scale = Math.Min((double)slotW / srcSize.x, (double)slotH / srcSize.y);
                int fitW = Math.Max(1, (int)Math.Round(srcSize.x * scale));
                int fitH = Math.Max(1, (int)Math.Round(srcSize.y * scale));
                destLeft = slotX + ((slotW - fitW) / 2);
                destTop = slotY + ((slotH - fitH) / 2);
                destRight = destLeft + fitW;
                destBottom = destTop + fitH;
            }

            var props = new DwmThumbnailHelper.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = DwmThumbnailHelper.DWM_TNP_RECTDESTINATION |
                          DwmThumbnailHelper.DWM_TNP_OPACITY |
                          DwmThumbnailHelper.DWM_TNP_VISIBLE |
                          DwmThumbnailHelper.DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new DwmThumbnailHelper.RECT
                {
                    Left = destLeft,
                    Top = destTop,
                    Right = destRight,
                    Bottom = destBottom
                },
                opacity = 255,
                fVisible = true,
                fSourceClientAreaOnly = false
            };

            DwmThumbnailHelper.DwmUpdateThumbnailProperties(thumbId, ref props);
        }
    }

    private void ClearThumbnails()
    {
        foreach (IntPtr id in _activeThumbnails)
        {
            DwmThumbnailHelper.DwmUnregisterThumbnail(id);
        }
        _activeThumbnails.Clear();
    }

    private void Card_OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is PreviewCardViewModel vm)
        {
            HidePreview();
            TaskbarSyncNative.ActivateOrToggleWindow(vm.Hwnd, forceActivateOnly: true);
        }
    }

    private void CloseWindowBtn_OnClick(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is Button btn && btn.Tag is PreviewCardViewModel vm)
        {
            TaskbarSyncNative.CloseWindow(vm.Hwnd);
            HidePreview();
            _onWindowClosedFromPreview();
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t)
            {
                yield return t;
            }

            foreach (var nested in FindVisualChildren<T>(child))
            {
                yield return nested;
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        ClearThumbnails();
        base.OnClosed(e);
    }
}
