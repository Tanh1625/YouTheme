using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using GlassDesk.Core.Services;

namespace GlassDesk.App.Infrastructure;

/// <summary>
/// Manages the Windows system tray icon and context menu so GlassDesk runs unobtrusively in the background.
/// </summary>
public sealed class TrayManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private readonly SettingsService _settingsService;

    public TrayManager(
        SettingsService settingsService,
        Action<string> onToggleWidget,
        Action onToggleEditMode,
        Action onToggleFullscreenPause,
        Action onToggleAutoStart,
        Action onOpenSettings,
        Action onRestoreTaskbar,
        Action onExit)
    {
        _settingsService = settingsService;
        _trayIcon = CreateGlassTrayIcon();

        var menu = new ContextMenuStrip();
        menu.Opening += (_, _) => RebuildMenu(
            menu,
            onToggleWidget,
            onToggleEditMode,
            onToggleFullscreenPause,
            onToggleAutoStart,
            onOpenSettings,
            onRestoreTaskbar,
            onExit);

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "GlassDesk — Desktop Widgets",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => onOpenSettings();
    }

    private void RebuildMenu(
        ContextMenuStrip menu,
        Action<string> onToggleWidget,
        Action onToggleEditMode,
        Action onToggleFullscreenPause,
        Action onToggleAutoStart,
        Action onOpenSettings,
        Action onRestoreTaskbar,
        Action onExit)
    {
        menu.Items.Clear();
        var s = _settingsService.Current;

        menu.Items.Add(CreateCheckItem("Dynamic Island (Lyrics)", s.DynamicIsland.Enabled, () => onToggleWidget("DynamicIsland")));
        menu.Items.Add(CreateCheckItem("Đồng hồ Desktop", s.Clock.Enabled, () => onToggleWidget("Clock")));
        menu.Items.Add(CreateCheckItem("Spotify / Media Card", s.MediaCard.Enabled, () => onToggleWidget("MediaCard")));
        menu.Items.Add(CreateCheckItem("Hệ thống & Audio Spectrum", s.SystemMonitor.Enabled, () => onToggleWidget("SystemMonitor")));
        menu.Items.Add(CreateCheckItem("File & App Hub (Alt+Space)", s.FileHub.Enabled, () => onToggleWidget("FileHub")));
        menu.Items.Add(CreateCheckItem("Floating Glass Dock", s.FloatingDock.Enabled, () => onToggleWidget("FloatingDock")));

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(CreateCheckItem("Chế độ chỉnh sửa giao diện (Kéo / Phóng to)", WidgetBehavior.IsEditMode, onToggleEditMode));
        menu.Items.Add(CreateCheckItem("Tạm dừng khi Fullscreen / Game", s.PauseOnFullscreen, onToggleFullscreenPause));
        menu.Items.Add(CreateCheckItem("Khởi động cùng Windows", s.AutoStartWithWindows, onToggleAutoStart));

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Cài đặt...", null, (_, _) => onOpenSettings());
        menu.Items.Add("Khôi phục Taskbar Windows (Ctrl+Alt+Shift+T)", null, (_, _) => onRestoreTaskbar());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Thoát GlassDesk", null, (_, _) => onExit());
    }

    private static ToolStripMenuItem CreateCheckItem(string text, bool isChecked, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static Icon CreateGlassTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new LinearGradientBrush(
            new Rectangle(2, 2, 28, 28),
            Color.FromArgb(240, 88, 184, 255),
            Color.FromArgb(240, 140, 92, 246),
            45f);
        using var path = RoundedRect(new Rectangle(2, 2, 28, 28), 8);
        g.FillPath(bgBrush, path);

        using var innerPen = new Pen(Color.FromArgb(180, 255, 255, 255), 1.5f);
        g.DrawPath(innerPen, path);

        using var dotBrush = new SolidBrush(Color.White);
        g.FillEllipse(dotBrush, 8, 9, 7, 7);
        g.FillRectangle(dotBrush, 17, 10, 7, 5);
        g.FillRectangle(dotBrush, 8, 19, 16, 4);

        return Icon.FromHandle(bmp.GetHicon());
    }

    private static GraphicsPath RoundedRect(Rectangle bounds, int radius)
    {
        int d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
