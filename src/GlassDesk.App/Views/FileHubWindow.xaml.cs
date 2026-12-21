using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GlassDesk.App.Infrastructure;
using GlassDesk.Core.Services;
using GlassDesk.Native;
using GlassDesk.Services;

namespace GlassDesk.App.Views;

public partial class FileHubWindow : Window
{
    public sealed class EntryViewModel : INotifyPropertyChanged
    {
        private ImageSource? _icon;
        public string Name { get; init; } = string.Empty;
        public string FullPath { get; init; } = string.Empty;
        public bool IsDirectory { get; init; }

        public ImageSource? Icon
        {
            get => _icon;
            set
            {
                if (!ReferenceEquals(_icon, value))
                {
                    _icon = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
                }
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly SettingsService _settingsService;
    private readonly FileSystemService _fileService;
    private readonly StaWorker _staWorker;
    private readonly Stack<string> _backHistory = new();
    private string _currentPath;
    private bool _initializedContent;
    private int _loadGeneration;

    public FileHubWindow(SettingsService settingsService, FileSystemService fileService, StaWorker staWorker)
    {
        InitializeComponent();
        _settingsService = settingsService;
        _fileService = fileService;
        _staWorker = staWorker;
        _currentPath = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

        WidgetBehavior.Attach(
            this,
            _settingsService,
            () => _settingsService.Current.FileHub,
            DesktopZOrderHelper.WidgetLayer.NormalToggleable,
            GetDefaultPosition,
            useAcrylic: true,
            minWidth: 460,
            minHeight: 300,
            onEditModeVisualChanged: unlocked =>
            {
                bool locked = !unlocked;
                CardBorder.BorderBrush = WidgetBehavior.IsEditMode && unlocked
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x58, 0xB8, 0xFF))
                    : (System.Windows.Media.Brush)FindResource("GlassBorderSubtle");
                LockIcon.Text = locked ? "\uE72E" : "\uE785";
                LockIcon.Foreground = locked ? (System.Windows.Media.Brush)FindResource("AccentBlue") : (System.Windows.Media.Brush)FindResource("GlassTextSecondary");
                LockBtn.ToolTip = locked ? "Đang khóa — bấm để mở khóa" : "Đang mở khóa — bấm để khóa vị trí";
            },
            participateInCollision: false);

        _fileService.CurrentDirectoryChanged += () =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(ReloadDirectory);
            }
        };

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && !_initializedContent)
            {
                _initializedContent = true;
                LoadSidebar();
                NavigateTo(_currentPath, pushHistory: false);
            }
        };

        Deactivated += (_, _) =>
        {
            if (IsVisible &&
                !_settingsService.Current.FileHub.AlwaysOnTop &&
                !WidgetBehavior.IsEditMode &&
                ContextMenu?.IsOpen != true)
            {
                _settingsService.Current.FileHub.Enabled = false;
                _settingsService.Save();
                Hide();
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseBtn_OnClick(this, e);
                e.Handled = true;
            }
        };
    }

    public void PreloadDesktopIconsInBackground()
    {
        string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        _ = _staWorker.EnqueueAsync(() =>
        {
            var entries = _fileService.ListEntries(desktop);
            foreach (var e in entries)
            {
                _ = ShellIconHelper.GetIcon(e.FullPath, e.IsDirectory);
            }
        });
    }

    public void ApplyDefaultPosition() => WidgetBehavior.ResetPosition(this, GetDefaultPosition);

    private (double Left, double Top) GetDefaultPosition()
    {
        double screenW = SystemParameters.PrimaryScreenWidth;
        double screenH = SystemParameters.PrimaryScreenHeight;
        return ((screenW - Width) / 2.0, ((screenH - Height) / 2.0) + 48);
    }

    private void LoadSidebar()
    {
        var all = _fileService.GetSidebarLocations(_settingsService.Current);
        FavoritesList.ItemsSource = all.Where(x => x.Group == "Favorites").ToList();
        LocationsList.ItemsSource = all.Where(x => x.Group == "Locations").ToList();
    }

    private void NavigateTo(string path, bool pushHistory = true)
    {
        if (pushHistory && !string.IsNullOrEmpty(_currentPath) && !string.Equals(_currentPath, path, StringComparison.OrdinalIgnoreCase))
        {
            _backHistory.Push(_currentPath);
        }

        _currentPath = path;
        ReloadDirectory();
    }

    private void ReloadDirectory()
    {
        int gen = Interlocked.Increment(ref _loadGeneration);
        string targetPath = _currentPath;
        string filter = SearchBox.Text;

        var entries = _fileService.ListEntries(targetPath, filter);
        var vms = entries.Select(e => new EntryViewModel
        {
            Name = e.Name,
            FullPath = e.FullPath,
            IsDirectory = e.IsDirectory
        }).ToList();

        EntriesGrid.ItemsSource = vms;
        FolderTitleText.Text = targetPath == FileSystemService.ThisPcVirtualPath
            ? "This PC"
            : (Path.GetFileName(targetPath.TrimEnd('\\')) is { Length: > 0 } name ? name : targetPath);
        ItemCountText.Text = $" · {vms.Count} mục";

        // Extract shell icons asynchronously off the UI thread so navigation never lags.
        _ = LoadIconsAsync(vms, gen);
    }

    private async Task LoadIconsAsync(List<EntryViewModel> vms, int gen)
    {
        var resolved = await _staWorker.EnqueueAsync(() =>
        {
            var icons = new ImageSource?[vms.Count];
            for (int i = 0; i < vms.Count; i++)
            {
                if (Volatile.Read(ref _loadGeneration) != gen)
                {
                    return icons;
                }
                icons[i] = ShellIconHelper.GetIcon(vms[i].FullPath, vms[i].IsDirectory);
            }
            return icons;
        });

        if (Volatile.Read(ref _loadGeneration) != gen)
        {
            return;
        }

        await Dispatcher.InvokeAsync(() =>
        {
            if (_loadGeneration != gen)
            {
                return;
            }

            for (int i = 0; i < vms.Count; i++)
            {
                vms[i].Icon = resolved[i];
            }
        });
    }

    private void SidebarBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string path)
        {
            SearchBox.Text = string.Empty;
            NavigateTo(path);
        }
    }

    private void EntryItem_OnDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is Button btn && btn.Tag is EntryViewModel vm)
        {
            if (vm.IsDirectory)
            {
                SearchBox.Text = string.Empty;
                NavigateTo(vm.FullPath);
            }
            else
            {
                FileSystemService.OpenItem(vm.FullPath);
            }
        }
    }

    private void BackBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (_backHistory.Count > 0)
        {
            NavigateTo(_backHistory.Pop(), pushHistory: false);
        }
    }

    private void UpBtn_OnClick(object sender, RoutedEventArgs e)
    {
        if (_currentPath == FileSystemService.ThisPcVirtualPath)
        {
            return;
        }

        var parent = Directory.GetParent(_currentPath);
        NavigateTo(parent?.FullName ?? FileSystemService.ThisPcVirtualPath);
    }

    private void RefreshBtn_OnClick(object sender, RoutedEventArgs e)
    {
        LoadSidebar();
        ReloadDirectory();
    }

    private void SearchBox_OnTextChanged(object sender, TextChangedEventArgs e) => ReloadDirectory();

    private void LockBtn_OnClick(object sender, RoutedEventArgs e) => WidgetBehavior.LockWidget(this);

    private void CloseBtn_OnClick(object sender, RoutedEventArgs e)
    {
        _settingsService.Current.FileHub.Enabled = false;
        _settingsService.Save();
        Hide();
    }
}
