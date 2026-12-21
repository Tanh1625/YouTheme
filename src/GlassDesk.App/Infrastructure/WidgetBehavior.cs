using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using GlassDesk.Core.Models;
using GlassDesk.Core.Services;
using GlassDesk.Core.Utils;
using GlassDesk.Native;

namespace GlassDesk.App.Infrastructure;

/// <summary>
/// Manages per-widget drag/resize when unlocked, strict layer locking (unlockable only from Settings),
/// context menu actions, and preset placement sync.
/// </summary>
public static class WidgetBehavior
{
    private sealed class AttachedWidgetState
    {
        public required Window Window { get; init; }
        public required SettingsService SettingsService { get; init; }
        public required Func<WidgetPlacement> GetPlacement { get; init; }
        public required DesktopZOrderHelper.WidgetLayer Layer { get; init; }
        public required Func<(double Left, double Top)> DefaultPositionFactory { get; init; }
        public required double DefaultWidth { get; init; }
        public required double DefaultHeight { get; init; }
        public required bool UseAcrylic { get; init; }
        public required bool AllowWindowChromeResize { get; init; }
        public required bool ParticipateInCollision { get; init; }
        public required bool CanBePushedInCollision { get; init; }
        public Action<bool>? OnEditModeVisualChanged { get; init; }
        public bool IsDragging { get; set; }
        public ResizeEdge ActiveResizeEdge { get; set; }
        public Point ResizeStartCursorDip { get; set; }
        public Rect ResizeStartBounds { get; set; }
    }

    [Flags]
    private enum ResizeEdge
    {
        None = 0,
        Left = 1,
        Right = 2,
        Top = 4,
        Bottom = 8
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    private static readonly List<AttachedWidgetState> RegisteredWidgets = [];
    private static bool _isEditMode;
    private static bool _isResolvingOverlaps;
    private static Action? _onOpenSettingsRequested;
    private static Action? _onPlacementChanged;

    public static bool IsEditMode => _isEditMode;

    public static void ConfigureCallbacks(Action onOpenSettingsRequested, Action onPlacementChanged)
    {
        _onOpenSettingsRequested = onOpenSettingsRequested;
        _onPlacementChanged = onPlacementChanged;
    }

    public static void SetEditMode(bool enabled)
    {
        _isEditMode = enabled;
        foreach (var state in RegisteredWidgets)
        {
            ApplyEditModeToWidget(state);
        }
    }

    public static void ApplyAllPlacementsFromSettings()
    {
        foreach (var state in RegisteredWidgets)
        {
            ApplyPlacementGeometry(state);
            ApplyEditModeToWidget(state);
        }

        ResolveOverlaps(null, savePlacements: false);
    }

    /// <summary>
    /// Ensures visible desktop widgets never overlap; active widget pushes colliding neighbors out of the way.
    /// </summary>
    public static void ResolveOverlaps(Window? activeWindow, bool savePlacements)
    {
        if (_isResolvingOverlaps)
        {
            return;
        }

        var participants = RegisteredWidgets
            .Where(s => s.ParticipateInCollision && s.Window.IsLoaded && s.Window.IsVisible)
            .ToList();
        if (participants.Count <= 1)
        {
            return;
        }

        _isResolvingOverlaps = true;
        try
        {
            var rects = new List<LayoutCollisionResolver.WidgetRect>(participants.Count);
            string? activeId = null;

            for (int i = 0; i < participants.Count; i++)
            {
                var s = participants[i];
                var w = s.Window;
                double width = w.ActualWidth > 0 ? w.ActualWidth : (!double.IsNaN(w.Width) && w.Width > 0 ? w.Width : s.DefaultWidth);
                double height = w.ActualHeight > 0 ? w.ActualHeight : (!double.IsNaN(w.Height) && w.Height > 0 ? w.Height : s.DefaultHeight);
                string id = i.ToString();
                if (ReferenceEquals(w, activeWindow))
                {
                    activeId = id;
                }

                rects.Add(new LayoutCollisionResolver.WidgetRect
                {
                    Id = id,
                    Left = double.IsNaN(w.Left) ? 0 : w.Left,
                    Top = double.IsNaN(w.Top) ? 0 : w.Top,
                    Width = width,
                    Height = height,
                    CanBePushed = s.CanBePushedInCollision
                });
            }

            double boundLeft = SystemParameters.VirtualScreenLeft;
            double boundTop = SystemParameters.VirtualScreenTop;
            double boundRight = boundLeft + SystemParameters.VirtualScreenWidth;
            double boundBottom = boundTop + SystemParameters.VirtualScreenHeight;

            LayoutCollisionResolver.Resolve(rects, activeId, boundLeft, boundTop, boundRight, boundBottom, gap: 10.0);

            bool anyMoved = false;
            SettingsService? settings = null;
            for (int i = 0; i < participants.Count; i++)
            {
                var s = participants[i];
                var w = s.Window;
                var r = rects[i];
                if (Math.Abs(w.Left - r.Left) > 0.5 || Math.Abs(w.Top - r.Top) > 0.5)
                {
                    w.Left = Math.Round(r.Left, 1);
                    w.Top = Math.Round(r.Top, 1);
                    var p = s.GetPlacement();
                    p.Left = w.Left;
                    p.Top = w.Top;
                    settings = s.SettingsService;
                    anyMoved = true;

                    if (s.Layer == DesktopZOrderHelper.WidgetLayer.DesktopPinned && !p.AlwaysOnTop)
                    {
                        DesktopZOrderHelper.SendToBottom(w);
                    }
                }
            }

            if (savePlacements && anyMoved && settings is not null)
            {
                settings.UpdateActivePreset();
            }
        }
        finally
        {
            _isResolvingOverlaps = false;
        }
    }

    /// <summary>
    /// Toggles layer lock state (Pinned) directly from the widget lock button without opening Settings.
    /// </summary>
    public static void LockWidget(Window window)
    {
        var state = RegisteredWidgets.FirstOrDefault(s => ReferenceEquals(s.Window, window));
        if (state is null)
        {
            return;
        }

        var p = state.GetPlacement();
        p.Pinned = !p.Pinned;
        state.SettingsService.UpdateActivePreset();
        ApplyEditModeToWidget(state);
        _onPlacementChanged?.Invoke();
    }

    public static void Attach(
        Window window,
        SettingsService settingsService,
        Func<WidgetPlacement> getPlacement,
        DesktopZOrderHelper.WidgetLayer layer,
        Func<(double Left, double Top)> defaultPositionFactory,
        bool useAcrylic = true,
        bool noActivate = false,
        bool smallCorners = false,
        bool allowWindowChromeResize = true,
        double minWidth = 140,
        double minHeight = 32,
        Action<bool>? onEditModeVisualChanged = null,
        bool participateInCollision = true,
        bool canBePushedInCollision = true)
    {
        double defaultWidth = window.Width > 0 && !double.IsNaN(window.Width) ? window.Width : 300;
        double defaultHeight = window.Height > 0 && !double.IsNaN(window.Height) ? window.Height : 100;

        window.MinWidth = minWidth;
        window.MinHeight = minHeight;

        if (useAcrylic)
        {
            // Keep NoResize so Win32 never adds WS_THICKFRAME / WS_CAPTION, which turns DWM glass opaque white.
            window.ResizeMode = ResizeMode.NoResize;
            AcrylicHelper.ConfigureAcrylicWindow(
                window,
                settingsService.Current.AcrylicTintColor,
                smallCorners,
                settingsService.Current.GlassStyle);
        }
        else
        {
            window.WindowStyle = WindowStyle.None;
            window.AllowsTransparency = true;
            window.Background = Brushes.Transparent;
        }

        DesktopZOrderHelper.WidgetLayer initialLayer = getPlacement().AlwaysOnTop
            ? DesktopZOrderHelper.WidgetLayer.AlwaysOnTop
            : layer;
        DesktopZOrderHelper.ConfigureWindowLayer(window, initialLayer, noActivate);

        var state = new AttachedWidgetState
        {
            Window = window,
            SettingsService = settingsService,
            GetPlacement = getPlacement,
            Layer = layer,
            DefaultPositionFactory = defaultPositionFactory,
            DefaultWidth = defaultWidth,
            DefaultHeight = defaultHeight,
            UseAcrylic = useAcrylic,
            AllowWindowChromeResize = allowWindowChromeResize,
            ParticipateInCollision = participateInCollision,
            CanBePushedInCollision = canBePushedInCollision,
            OnEditModeVisualChanged = onEditModeVisualChanged
        };

        RegisteredWidgets.Add(state);
        AttachContextMenu(state);

        window.Loaded += (_, _) =>
        {
            ApplyPlacementGeometry(state);
            ApplyEditModeToWidget(state);
            if (participateInCollision)
            {
                ResolveOverlaps(window, savePlacements: false);
            }
        };

        if (participateInCollision)
        {
            window.LocationChanged += (_, _) =>
            {
                if (state.IsDragging && !_isResolvingOverlaps)
                {
                    ResolveOverlaps(window, savePlacements: false);
                }
            };
        }

        if (allowWindowChromeResize)
        {
            AttachCustomEdgeResize(state);
        }

        // Allow dragging whenever this component is NOT locked (!p.Pinned).
        window.MouseLeftButtonDown += (_, e) =>
        {
            var p = getPlacement();
            if (p.Pinned || e.ChangedButton != MouseButton.Left)
            {
                return;
            }

            if (IsInteractiveAncestor(e.OriginalSource as DependencyObject))
            {
                return;
            }

            try
            {
                state.IsDragging = true;
                window.DragMove();
            }
            catch
            {
                // DragMove throws if mouse button is released early.
            }
            finally
            {
                state.IsDragging = false;
            }

            if (participateInCollision)
            {
                ResolveOverlaps(window, savePlacements: true);
            }

            double left = window.Left;
            double top = window.Top;
            ClampToVirtualScreen(window, ref left, ref top);
            window.Left = left;
            window.Top = top;
            p.Left = left;
            p.Top = top;
            settingsService.UpdateActivePreset();

            if (layer == DesktopZOrderHelper.WidgetLayer.DesktopPinned && !p.AlwaysOnTop)
            {
                DesktopZOrderHelper.SendToBottom(window);
            }
        };

        window.Closed += (_, _) => RegisteredWidgets.Remove(state);
    }

    public static void ResetPosition(Window window, Func<(double Left, double Top)> defaultPositionFactory)
    {
        var state = RegisteredWidgets.FirstOrDefault(s => ReferenceEquals(s.Window, window));
        if (state is not null)
        {
            var p = state.GetPlacement();
            p.Left = null;
            p.Top = null;
            p.Width = null;
            p.Height = null;
            p.Scale = 1.0;
            ApplyPlacementGeometry(state);
            return;
        }

        var (left, top) = defaultPositionFactory();
        ClampToVirtualScreen(window, ref left, ref top);
        window.Left = left;
        window.Top = top;
    }

    private static void ApplyPlacementGeometry(AttachedWidgetState state)
    {
        var window = state.Window;
        var p = state.GetPlacement();

        if (state.AllowWindowChromeResize)
        {
            window.Width = p.Width ?? state.DefaultWidth;
            window.Height = p.Height ?? state.DefaultHeight;
        }

        double left;
        double top;
        if (p.Left.HasValue && p.Top.HasValue)
        {
            left = p.Left.Value;
            top = p.Top.Value;
        }
        else
        {
            (left, top) = state.DefaultPositionFactory();
        }

        ClampToVirtualScreen(window, ref left, ref top);
        window.Left = left;
        window.Top = top;
    }

    private static void ApplyEditModeToWidget(AttachedWidgetState state)
    {
        var window = state.Window;
        var p = state.GetPlacement();
        bool unlocked = !p.Pinned;

        if (!unlocked)
        {
            if (state.ActiveResizeEdge != ResizeEdge.None)
            {
                state.ActiveResizeEdge = ResizeEdge.None;
                window.ReleaseMouseCapture();
            }

            window.ClearValue(FrameworkElement.CursorProperty);
        }

        var targetLayer = p.AlwaysOnTop
            ? DesktopZOrderHelper.WidgetLayer.AlwaysOnTop
            : state.Layer;
        DesktopZOrderHelper.SetWindowLayer(window, targetLayer);

        if (state.UseAcrylic)
        {
            var tint = state.SettingsService.Current.AcrylicTintColor;
            var style = state.SettingsService.Current.GlassStyle;
            AcrylicHelper.UpdateTint(window, tint, style);
            window.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
                AcrylicHelper.UpdateTint(window, tint, style));
        }

        state.OnEditModeVisualChanged?.Invoke(unlocked);
    }

    private static void AttachCustomEdgeResize(AttachedWidgetState state)
    {
        var window = state.Window;

        window.PreviewMouseMove += (_, e) =>
        {
            var p = state.GetPlacement();
            if (p.Pinned)
            {
                if (state.ActiveResizeEdge != ResizeEdge.None)
                {
                    FinishCustomResize(state, save: false);
                }

                window.ClearValue(FrameworkElement.CursorProperty);
                return;
            }

            if (state.ActiveResizeEdge != ResizeEdge.None)
            {
                ApplyCustomResizeDelta(state, GetCursorDip(window));
                e.Handled = true;
                return;
            }

            if (IsInteractiveAncestor(e.OriginalSource as DependencyObject))
            {
                window.ClearValue(FrameworkElement.CursorProperty);
                return;
            }

            var edge = HitTestResizeEdge(window, e.GetPosition(window));
            var cursor = GetCursorForEdge(edge);
            if (cursor is not null)
            {
                window.Cursor = cursor;
            }
            else
            {
                window.ClearValue(FrameworkElement.CursorProperty);
            }
        };

        window.PreviewMouseLeftButtonDown += (_, e) =>
        {
            var p = state.GetPlacement();
            if (p.Pinned || e.ChangedButton != MouseButton.Left || IsInteractiveAncestor(e.OriginalSource as DependencyObject))
            {
                return;
            }

            var edge = HitTestResizeEdge(window, e.GetPosition(window));
            if (edge == ResizeEdge.None)
            {
                return;
            }

            state.ActiveResizeEdge = edge;
            state.ResizeStartCursorDip = GetCursorDip(window);
            state.ResizeStartBounds = new Rect(window.Left, window.Top, window.ActualWidth, window.ActualHeight);
            window.CaptureMouse();
            e.Handled = true;
        };

        window.PreviewMouseLeftButtonUp += (_, _) =>
        {
            if (state.ActiveResizeEdge != ResizeEdge.None)
            {
                FinishCustomResize(state, save: true);
            }
        };

        window.LostMouseCapture += (_, _) =>
        {
            if (state.ActiveResizeEdge != ResizeEdge.None)
            {
                FinishCustomResize(state, save: true);
            }
        };

        window.MouseLeave += (_, _) =>
        {
            if (state.ActiveResizeEdge == ResizeEdge.None)
            {
                window.ClearValue(FrameworkElement.CursorProperty);
            }
        };
    }

    private static void FinishCustomResize(AttachedWidgetState state, bool save)
    {
        var window = state.Window;
        state.ActiveResizeEdge = ResizeEdge.None;
        if (window.IsMouseCaptured)
        {
            window.ReleaseMouseCapture();
        }

        window.ClearValue(FrameworkElement.CursorProperty);

        if (!save)
        {
            return;
        }

        var p = state.GetPlacement();
        p.Left = Math.Round(window.Left, 1);
        p.Top = Math.Round(window.Top, 1);
        p.Width = Math.Round(window.ActualWidth, 1);
        p.Height = Math.Round(window.ActualHeight, 1);
        if (state.ParticipateInCollision)
        {
            ResolveOverlaps(window, savePlacements: false);
            p.Left = Math.Round(window.Left, 1);
            p.Top = Math.Round(window.Top, 1);
        }
        state.SettingsService.UpdateActivePreset();
    }

    private static void ApplyCustomResizeDelta(AttachedWidgetState state, Point currentDip)
    {
        var window = state.Window;
        var edge = state.ActiveResizeEdge;
        var start = state.ResizeStartBounds;
        double dx = currentDip.X - state.ResizeStartCursorDip.X;
        double dy = currentDip.Y - state.ResizeStartCursorDip.Y;

        double minW = Math.Max(80, window.MinWidth);
        double minH = Math.Max(32, window.MinHeight);
        double maxW = double.IsInfinity(window.MaxWidth) ? 1800 : window.MaxWidth;
        double maxH = double.IsInfinity(window.MaxHeight) ? 1200 : window.MaxHeight;

        double left = start.Left;
        double top = start.Top;
        double width = start.Width;
        double height = start.Height;

        if (edge.HasFlag(ResizeEdge.Right))
        {
            width = Math.Clamp(start.Width + dx, minW, maxW);
        }
        else if (edge.HasFlag(ResizeEdge.Left))
        {
            double nextWidth = Math.Clamp(start.Width - dx, minW, maxW);
            left = start.Right - nextWidth;
            width = nextWidth;
        }

        if (edge.HasFlag(ResizeEdge.Bottom))
        {
            height = Math.Clamp(start.Height + dy, minH, maxH);
        }
        else if (edge.HasFlag(ResizeEdge.Top))
        {
            double nextHeight = Math.Clamp(start.Height - dy, minH, maxH);
            top = start.Bottom - nextHeight;
            height = nextHeight;
        }

        window.Left = left;
        window.Top = top;
        window.Width = width;
        window.Height = height;

        if (state.ParticipateInCollision)
        {
            ResolveOverlaps(window, savePlacements: false);
        }
    }

    private static Point GetCursorDip(Window window)
    {
        if (!GetCursorPos(out var pt))
        {
            return new Point(window.Left, window.Top);
        }

        var dpi = VisualTreeHelper.GetDpi(window);
        return new Point(pt.X / dpi.DpiScaleX, pt.Y / dpi.DpiScaleY);
    }

    private static ResizeEdge HitTestResizeEdge(Window window, Point pos, double margin = 7.0)
    {
        double w = window.ActualWidth;
        double h = window.ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return ResizeEdge.None;
        }

        var edge = ResizeEdge.None;
        if (pos.X <= margin) edge |= ResizeEdge.Left;
        else if (pos.X >= w - margin) edge |= ResizeEdge.Right;

        if (pos.Y <= margin) edge |= ResizeEdge.Top;
        else if (pos.Y >= h - margin) edge |= ResizeEdge.Bottom;

        return edge;
    }

    private static Cursor? GetCursorForEdge(ResizeEdge edge) => edge switch
    {
        ResizeEdge.Left | ResizeEdge.Top or ResizeEdge.Right | ResizeEdge.Bottom => Cursors.SizeNWSE,
        ResizeEdge.Right | ResizeEdge.Top or ResizeEdge.Left | ResizeEdge.Bottom => Cursors.SizeNESW,
        ResizeEdge.Left or ResizeEdge.Right => Cursors.SizeWE,
        ResizeEdge.Top or ResizeEdge.Bottom => Cursors.SizeNS,
        _ => null
    };

    private static void AttachContextMenu(AttachedWidgetState state)
    {
        var menu = new ContextMenu();
        var hideItem = new MenuItem { Header = "Ẩn widget này" };
        var pinTopItem = new MenuItem { Header = "Ghim trên mọi giao diện", IsCheckable = true };
        var lockItem = new MenuItem();
        var settingsItem = new MenuItem { Header = "Cài đặt giao diện..." };

        menu.Opened += (_, _) =>
        {
            var p = state.GetPlacement();
            pinTopItem.IsChecked = p.AlwaysOnTop;
            lockItem.Header = p.Pinned
                ? "Mở khóa vị trí (cho phép kéo/chỉnh)"
                : "Khóa layer (Cố định vị trí)";
        };

        hideItem.Click += (_, _) =>
        {
            var p = state.GetPlacement();
            p.Enabled = false;
            state.SettingsService.UpdateActivePreset();
            state.Window.Hide();
            _onPlacementChanged?.Invoke();
        };

        pinTopItem.Click += (_, _) =>
        {
            var p = state.GetPlacement();
            p.AlwaysOnTop = !p.AlwaysOnTop;
            state.SettingsService.UpdateActivePreset();
            ApplyEditModeToWidget(state);
            _onPlacementChanged?.Invoke();
        };

        lockItem.Click += (_, _) => LockWidget(state.Window);
        settingsItem.Click += (_, _) => _onOpenSettingsRequested?.Invoke();

        menu.Items.Add(hideItem);
        menu.Items.Add(pinTopItem);
        menu.Items.Add(lockItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(settingsItem);

        state.Window.ContextMenu = menu;
    }

    private static void ClampToVirtualScreen(Window window, ref double left, ref double top)
    {
        double vLeft = SystemParameters.VirtualScreenLeft;
        double vTop = SystemParameters.VirtualScreenTop;
        double vRight = vLeft + SystemParameters.VirtualScreenWidth;
        double vBottom = vTop + SystemParameters.VirtualScreenHeight;

        double w = window.Width > 0 && !double.IsNaN(window.Width) ? window.Width : window.ActualWidth;
        double h = window.Height > 0 && !double.IsNaN(window.Height) ? window.Height : window.ActualHeight;
        if (w <= 0) w = 120;
        if (h <= 0) h = 40;

        left = Math.Clamp(left, vLeft, Math.Max(vLeft, vRight - w));
        top = Math.Clamp(top, vTop, Math.Max(vTop, vBottom - h));
    }

    private static bool IsInteractiveAncestor(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is System.Windows.Controls.Primitives.ButtonBase ||
                source is System.Windows.Controls.Primitives.Thumb ||
                source is System.Windows.Controls.Slider ||
                source is System.Windows.Controls.TextBox ||
                source is System.Windows.Controls.ListBoxItem)
            {
                return true;
            }

            source = VisualTreeHelper.GetParent(source);
        }

        return false;
    }
}
