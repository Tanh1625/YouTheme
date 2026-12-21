using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace GlassDesk.App.Infrastructure;

/// <summary>
/// Reliably dismisses WPF Popups hosted inside WS_EX_NOACTIVATE or overlay windows when clicking outside.
/// </summary>
public sealed class PopupDismissHelper : IDisposable
{
    private const int VkLbutton = 0x01;
    private const int VkRbutton = 0x02;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    private readonly Popup _popup;
    private readonly Func<UIElement?> _anchorProvider;
    private readonly Func<bool>? _shouldIgnore;
    private readonly DispatcherTimer _timer;
    private bool _wasMouseDown;

    public PopupDismissHelper(Popup popup, Func<UIElement?> anchorProvider, Func<bool>? shouldIgnore = null)
    {
        _popup = popup;
        _anchorProvider = anchorProvider;
        _shouldIgnore = shouldIgnore;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(55) };
        _timer.Tick += OnTick;

        _popup.Opened += (_, _) =>
        {
            _wasMouseDown = IsAnyMouseButtonPressed();
            _timer.Start();
        };
        _popup.Closed += (_, _) => _timer.Stop();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!_popup.IsOpen)
        {
            _timer.Stop();
            return;
        }

        if (_shouldIgnore?.Invoke() == true)
        {
            _wasMouseDown = IsAnyMouseButtonPressed();
            return;
        }

        bool isDown = IsAnyMouseButtonPressed();
        bool justPressed = isDown && !_wasMouseDown;
        _wasMouseDown = isDown;

        if (!justPressed || !GetCursorPos(out var pt))
        {
            return;
        }

        var screenPt = new Point(pt.X, pt.Y);
        if (IsInsideElement(_popup.Child as FrameworkElement, screenPt) ||
            IsInsideElement(_anchorProvider() as FrameworkElement, screenPt))
        {
            return;
        }

        _popup.IsOpen = false;
    }

    private static bool IsAnyMouseButtonPressed()
        => (GetAsyncKeyState(VkLbutton) & 0x8000) != 0 || (GetAsyncKeyState(VkRbutton) & 0x8000) != 0;

    private static bool IsInsideElement(FrameworkElement? element, Point screenPx)
    {
        if (element is null || !element.IsVisible || PresentationSource.FromVisual(element) is null)
        {
            return false;
        }

        try
        {
            var topLeft = element.PointToScreen(new Point(0, 0));
            var bottomRight = element.PointToScreen(new Point(element.ActualWidth, element.ActualHeight));
            var rect = new Rect(topLeft, bottomRight);
            return rect.Contains(screenPx);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => _timer.Stop();
}
