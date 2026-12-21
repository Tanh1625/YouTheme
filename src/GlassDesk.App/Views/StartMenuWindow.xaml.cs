using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Services;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App.Views;

public partial class StartMenuWindow : Window
{
    public sealed class StartAppItem
    {
        public string Name { get; init; } = string.Empty;
        public string TargetPath { get; init; } = string.Empty;
        public string Subtitle { get; init; } = string.Empty;
        public TaskbarSyncEntry? PinnedEntry { get; init; }
        public ImageSource? Icon { get; init; }
    }

    public sealed class CategoryCardItem
    {
        public string Title { get; init; } = string.Empty;
        public List<StartAppItem> Apps { get; init; } = [];
        public ImageSource? Icon0 => Apps.Count > 0 ? Apps[0].Icon : null;
        public ImageSource? Icon1 => Apps.Count > 1 ? Apps[1].Icon : null;
        public ImageSource? Icon2 => Apps.Count > 2 ? Apps[2].Icon : null;
        public ImageSource? Icon3 => Apps.Count > 3 ? Apps[3].Icon : null;
    }

    [DllImport("user32.dll")]
    private static extern bool LockWorkStation();

    [DllImport("powrprof.dll", SetLastError = true)]
    private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    private readonly SettingsService _settingsService;
    private readonly StaWorker _staWorker;
    private readonly Func<IReadOnlyList<FloatingDockWindow.DockItemViewModel>> _dockItemsProvider;

    private List<StartAppItem>? _cachedAllApps;
    private List<StartAppItem>? _cachedRecentFiles;
    private List<CategoryCardItem>? _cachedCategories;
    private List<StartAppItem> _pinnedApps = [];
    private Task? _preloadTask;
    private bool _showAllPinned;
    private bool _showFlatAllApps;
    private string? _selectedCategoryTitle;
    private readonly PopupDismissHelper _powerPopupDismiss;

    public StartMenuWindow(
        SettingsService settingsService,
        StaWorker staWorker,
        Func<IReadOnlyList<FloatingDockWindow.DockItemViewModel>> dockItemsProvider)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _staWorker = staWorker;
        _dockItemsProvider = dockItemsProvider;

        AcrylicHelper.ConfigureAcrylicWindow(
            this,
            _settingsService.Current.AcrylicTintColor,
            glassStyle: _settingsService.Current.GlassStyle);

        DesktopZOrderHelper.ConfigureWindowLayer(this, DesktopZOrderHelper.WidgetLayer.AlwaysOnTop, noActivate: false);
        UserNameText.Text = Environment.UserName;

        Deactivated += (_, _) =>
        {
            if (IsVisible && !PowerPopup.IsOpen)
            {
                Hide();
            }
        };

        _powerPopupDismiss = new PopupDismissHelper(
            PowerPopup,
            () => PowerBtn);
        PowerPopup.Closed += (_, _) =>
        {
            if (IsVisible && !IsActive)
            {
                Hide();
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                if (!string.IsNullOrEmpty(_selectedCategoryTitle))
                {
                    _selectedCategoryTitle = null;
                    RefreshView();
                }
                else
                {
                    Hide();
                }
                e.Handled = true;
            }
        };
    }

    /// <summary>
    /// Pre-loads Start Menu apps, categories, and recent files on the background STA thread.
    /// </summary>
    public void PreloadInBackground()
    {
        if (_cachedAllApps is not null || _preloadTask is not null)
        {
            return;
        }

        _preloadTask = _staWorker.EnqueueAsync(() =>
        {
            if (_cachedAllApps is not null)
            {
                return;
            }

            var apps = ScanStartMenuApps();
            var recent = ScanRecentFiles();
            var categories = BuildCategories(apps);

            _cachedAllApps = apps;
            _cachedRecentFiles = recent;
            _cachedCategories = categories;
        });
    }

    public void ToggleOpen()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        var dockPinned = _dockItemsProvider()
            .Where(x => x.SyncEntry?.IsPinned == true)
            .Select(x => new StartAppItem
            {
                Name = x.Name,
                TargetPath = x.TargetPath,
                PinnedEntry = x.SyncEntry,
                Icon = x.Icon
            })
            .ToList();

        // Fill remaining pinned slots up to 12 with top installed Windows apps for a full Windows 11 Start look.
        if (dockPinned.Count < 12 && _cachedAllApps is not null)
        {
            var existing = dockPinned.Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var app in _cachedAllApps)
            {
                if (dockPinned.Count >= 18) break;
                if (!existing.Contains(app.Name))
                {
                    dockPinned.Add(app);
                    existing.Add(app.Name);
                }
            }
        }

        _pinnedApps = dockPinned;
        _selectedCategoryTitle = null;
        _showFlatAllApps = false;

        double screenW = SystemParameters.PrimaryScreenWidth;
        double screenH = SystemParameters.PrimaryScreenHeight;
        double bottomSpace = _settingsService.Current.TaskbarMode == Core.Models.TaskbarMode.Keep ? 124 : 76;
        Left = Math.Max(12, (screenW - Width) / 2.0);
        Top = Math.Max(12, screenH - Height - bottomSpace);

        SearchBox.Text = string.Empty;
        RefreshView();
        StartScrollViewer.ScrollToTop();

        Show();
        Activate();
        SearchBox.Focus();

        if (_cachedAllApps is null)
        {
            _ = FinishPreloadAndRefreshAsync();
        }
    }

    private async Task FinishPreloadAndRefreshAsync()
    {
        PreloadInBackground();
        if (_preloadTask is not null)
        {
            try { await _preloadTask; } catch { }
        }

        if (IsVisible)
        {
            await Dispatcher.InvokeAsync(RefreshView);
        }
    }

    private void RefreshView()
    {
        string query = SearchBox.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(query))
        {
            PinnedAppsGrid.Visibility = Visibility.Collapsed;
            RecentHeader.Visibility = Visibility.Collapsed;
            RecentGrid.Visibility = Visibility.Collapsed;
            CategoryGrid.Visibility = Visibility.Collapsed;
            AllAppsList.Visibility = Visibility.Visible;
            AllSectionTitle.Text = "Kết quả tìm kiếm";

            AllAppsList.ItemsSource = _pinnedApps
                .Concat(_cachedAllApps ?? [])
                .Where(a => a.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
            return;
        }

        PinnedAppsGrid.Visibility = Visibility.Visible;
        PinnedAppsGrid.ItemsSource = _showAllPinned ? _pinnedApps : _pinnedApps.Take(12).ToList();
        ShowAllBtnText.Text = _showAllPinned ? "Show less ▴" : "Show all ▾";

        RecentHeader.Visibility = Visibility.Visible;
        RecentGrid.Visibility = Visibility.Visible;
        RecentGrid.ItemsSource = _cachedRecentFiles ?? [];

        if (!string.IsNullOrEmpty(_selectedCategoryTitle))
        {
            CategoryGrid.Visibility = Visibility.Collapsed;
            AllAppsList.Visibility = Visibility.Visible;
            AllSectionTitle.Text = $"{_selectedCategoryTitle}  (Esc để quay lại)";
            ViewModeBtnText.Text = "Back to Categories";
            AllAppsList.ItemsSource = _cachedCategories?
                .FirstOrDefault(c => c.Title == _selectedCategoryTitle)?.Apps ?? [];
        }
        else if (_showFlatAllApps)
        {
            CategoryGrid.Visibility = Visibility.Collapsed;
            AllAppsList.Visibility = Visibility.Visible;
            AllSectionTitle.Text = "All";
            ViewModeBtnText.Text = "View: Category";
            AllAppsList.ItemsSource = _cachedAllApps ?? [];
        }
        else
        {
            CategoryGrid.Visibility = Visibility.Visible;
            AllAppsList.Visibility = Visibility.Collapsed;
            AllSectionTitle.Text = "All";
            ViewModeBtnText.Text = "View: List";
            CategoryGrid.ItemsSource = _cachedCategories ?? [];
        }
    }

    private static List<StartAppItem> ScanStartMenuApps()
    {
        var found = new Dictionary<string, StartAppItem>(StringComparer.OrdinalIgnoreCase);
        string[] roots =
        [
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs)
        ];

        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            try
            {
                foreach (string lnk in Directory.EnumerateFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    string name = Path.GetFileNameWithoutExtension(lnk);
                    if (string.IsNullOrWhiteSpace(name) ||
                        name.Contains("Uninstall", StringComparison.OrdinalIgnoreCase) ||
                        found.ContainsKey(name))
                    {
                        continue;
                    }

                    found[name] = new StartAppItem
                    {
                        Name = name,
                        TargetPath = lnk,
                        Icon = TaskbarSyncNative.GetSharpIconFromPath(lnk, 32) ?? ShellIconHelper.GetIcon(lnk, false)
                    };
                }
            }
            catch { }
        }

        return found.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static List<StartAppItem> ScanRecentFiles()
    {
        var results = new List<StartAppItem>();
        string recentDir = Environment.GetFolderPath(Environment.SpecialFolder.Recent);
        if (!Directory.Exists(recentDir))
        {
            return results;
        }

        try
        {
            var files = new DirectoryInfo(recentDir)
                .EnumerateFiles("*.lnk")
                .OrderByDescending(f => f.LastWriteTime)
                .Take(12);

            foreach (var f in files)
            {
                if (results.Count >= 6) break;
                string name = Path.GetFileNameWithoutExtension(f.Name);
                if (string.IsNullOrWhiteSpace(name)) continue;

                results.Add(new StartAppItem
                {
                    Name = name,
                    TargetPath = f.FullName,
                    Subtitle = f.LastWriteTime.ToString("dd/MM HH:mm"),
                    Icon = TaskbarSyncNative.GetSharpIconFromPath(f.FullName, 24) ?? ShellIconHelper.GetIcon(f.FullName, false)
                });
            }
        }
        catch { }

        return results;
    }

    private static List<CategoryCardItem> BuildCategories(List<StartAppItem> apps)
    {
        var dev = new List<StartAppItem>();
        var prod = new List<StartAppItem>();
        var util = new List<StartAppItem>();
        var other = new List<StartAppItem>();

        foreach (var app in apps)
        {
            string n = app.Name.ToLowerInvariant();
            if (n.Contains("visual studio") || n.Contains("intellij") || n.Contains("code") ||
                n.Contains("git") || n.Contains("terminal") || n.Contains("sql") ||
                n.Contains("python") || n.Contains("node") || n.Contains("antigravity"))
            {
                dev.Add(app);
            }
            else if (n.Contains("edge") || n.Contains("chrome") || n.Contains("word") ||
                     n.Contains("excel") || n.Contains("powerpoint") || n.Contains("wps") ||
                     n.Contains("office") || n.Contains("outlook") || n.Contains("notion"))
            {
                prod.Add(app);
            }
            else if (n.Contains("snipping") || n.Contains("calculator") || n.Contains("notepad") ||
                     n.Contains("paint") || n.Contains("task") || n.Contains("control") ||
                     n.Contains("explorer") || n.Contains("settings") || n.Contains("powershell"))
            {
                util.Add(app);
            }
            else
            {
                other.Add(app);
            }
        }

        var cards = new List<CategoryCardItem>();
        if (prod.Count > 0) cards.Add(new CategoryCardItem { Title = "Productivity", Apps = prod });
        if (dev.Count > 0) cards.Add(new CategoryCardItem { Title = "Developer Tools", Apps = dev });
        if (util.Count > 0) cards.Add(new CategoryCardItem { Title = "Utilities & Tools", Apps = util });
        if (other.Count > 0) cards.Add(new CategoryCardItem { Title = "Other", Apps = other });
        return cards;
    }

    private void SearchBox_OnTextChanged(object sender, TextChangedEventArgs e) => RefreshView();

    private void ToggleShowAllBtn_OnClick(object sender, RoutedEventArgs e)
    {
        _showAllPinned = !_showAllPinned;
        RefreshView();
    }

    private void ToggleCategoryViewBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrEmpty(_selectedCategoryTitle))
        {
            _selectedCategoryTitle = null;
        }
        else
        {
            _showFlatAllApps = !_showFlatAllApps;
        }
        RefreshView();
    }

    private void CategoryCardBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is CategoryCardItem card)
        {
            _selectedCategoryTitle = card.Title;
            RefreshView();
        }
    }

    private void AppItemBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not StartAppItem item)
        {
            return;
        }

        Hide();
        if (item.PinnedEntry is not null)
        {
            TaskbarSyncNative.ActivateOrLaunch(item.PinnedEntry);
        }
        else
        {
            FileSystemService.OpenItem(item.TargetPath);
        }
    }

    private void RecentItemBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is StartAppItem item)
        {
            Hide();
            FileSystemService.OpenItem(item.TargetPath);
        }
    }

    private void WinSettingsBtn_OnClick(object sender, RoutedEventArgs e)
    {
        Hide();
        FileSystemService.OpenItem("ms-settings:");
    }

    private void LockBtn_OnClick(object sender, RoutedEventArgs e)
    {
        Hide();
        LockWorkStation();
    }

    private void PowerBtn_OnClick(object sender, RoutedEventArgs e)
    {
        PowerPopup.IsOpen = !PowerPopup.IsOpen;
    }

    private void SleepBtn_OnClick(object sender, RoutedEventArgs e)
    {
        PowerPopup.IsOpen = false;
        Hide();
        SetSuspendState(false, true, false);
    }

    private void RestartBtn_OnClick(object sender, RoutedEventArgs e)
    {
        PowerPopup.IsOpen = false;
        Hide();
        Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
    }

    private void ShutdownBtn_OnClick(object sender, RoutedEventArgs e)
    {
        PowerPopup.IsOpen = false;
        Hide();
        Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
    }
}
