using System.Diagnostics;
using System.IO;
using GlassDesk.Core.Models;

namespace GlassDesk.Services;

/// <summary>
/// Provides sidebar locations, directory listings, live FileSystemWatcher notifications, and safe item launching.
/// </summary>
public sealed class FileSystemService : IDisposable
{
    public const string ThisPcVirtualPath = "::THIS_PC::";

    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _debounceCts;

    public event Action? CurrentDirectoryChanged;

    public IReadOnlyList<SidebarLocation> GetSidebarLocations(AppSettings settings)
    {
        var items = new List<SidebarLocation>
        {
            new() { Label = "Desktop", Path = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Group = "Favorites", IconGlyph = "\uE8FC" }
        };

        foreach (var fav in settings.CustomFavorites)
        {
            if (Directory.Exists(fav.FolderPath))
            {
                items.Add(new SidebarLocation { Label = fav.Name, Path = fav.FolderPath, Group = "Favorites", IconGlyph = "\uE8B7" });
            }
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        AddFolderIfExists(items, "Downloads", Path.Combine(userProfile, "Downloads"), "Favorites", "\uE896");
        AddFolderIfExists(items, "Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Favorites", "\uE8A5");
        AddFolderIfExists(items, "Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Favorites", "\uEB9F");
        AddFolderIfExists(items, "Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), "Favorites", "\uEC4F");
        AddFolderIfExists(items, "Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Favorites", "\uE714");

        items.Add(new SidebarLocation { Label = "This PC", Path = ThisPcVirtualPath, Group = "Locations", IconGlyph = "\uE7F8" });

        foreach (var drive in DriveInfo.GetDrives())
        {
            if (!drive.IsReady)
            {
                continue;
            }

            string vol = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel;
            string letter = drive.Name.TrimEnd('\\');
            items.Add(new SidebarLocation
            {
                Label = $"{vol} ({letter})",
                Path = drive.RootDirectory.FullName,
                Group = "Locations",
                IconGlyph = "\uEDA2"
            });
        }

        return items;
    }

    public IReadOnlyList<FileEntryItem> ListEntries(string path, string? searchFilter = null)
    {
        var results = new List<FileEntryItem>();

        if (string.Equals(path, ThisPcVirtualPath, StringComparison.Ordinal))
        {
            StopWatcher();
            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                string vol = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel;
                results.Add(new FileEntryItem
                {
                    Name = $"{vol} ({drive.Name.TrimEnd('\\')})",
                    FullPath = drive.RootDirectory.FullName,
                    IsDirectory = true
                });
            }

            return FilterResults(results, searchFilter);
        }

        if (!Directory.Exists(path))
        {
            return results;
        }

        WatchDirectory(path);

        try
        {
            var dirInfo = new DirectoryInfo(path);
            foreach (var dir in dirInfo.EnumerateDirectories())
            {
                if ((dir.Attributes & FileAttributes.Hidden) != 0 || (dir.Attributes & FileAttributes.System) != 0)
                {
                    continue;
                }

                results.Add(new FileEntryItem
                {
                    Name = dir.Name,
                    FullPath = dir.FullName,
                    IsDirectory = true,
                    LastModified = dir.LastWriteTime
                });
            }

            foreach (var file in dirInfo.EnumerateFiles())
            {
                if ((file.Attributes & FileAttributes.Hidden) != 0 ||
                    (file.Attributes & FileAttributes.System) != 0 ||
                    file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add(new FileEntryItem
                {
                    Name = file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                        ? Path.GetFileNameWithoutExtension(file.Name)
                        : file.Name,
                    FullPath = file.FullName,
                    IsDirectory = false,
                    SizeBytes = file.Length,
                    LastModified = file.LastWriteTime,
                    Extension = file.Extension
                });
            }
        }
        catch
        {
            // Ignore access denied entries.
        }

        return FilterResults(results, searchFilter);
    }

    public static void OpenItem(string targetPath, string? arguments = null)
    {
        if (string.IsNullOrWhiteSpace(targetPath))
        {
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = targetPath,
                Arguments = arguments ?? string.Empty,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore invalid shortcuts or cancelled UAC prompts.
        }
    }

    private static IReadOnlyList<FileEntryItem> FilterResults(List<FileEntryItem> items, string? searchFilter)
    {
        if (string.IsNullOrWhiteSpace(searchFilter))
        {
            return items;
        }

        return items
            .Where(i => i.Name.Contains(searchFilter.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static void AddFolderIfExists(List<SidebarLocation> list, string label, string path, string group, string glyph)
    {
        if (Directory.Exists(path))
        {
            list.Add(new SidebarLocation { Label = label, Path = path, Group = group, IconGlyph = glyph });
        }
    }

    private void WatchDirectory(string path)
    {
        if (_watcher is not null && string.Equals(_watcher.Path, path, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        StopWatcher();

        try
        {
            _watcher = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
                EnableRaisingEvents = true
            };
            _watcher.Created += OnFsChanged;
            _watcher.Deleted += OnFsChanged;
            _watcher.Renamed += OnFsChanged;
        }
        catch
        {
            StopWatcher();
        }
    }

    private void OnFsChanged(object sender, FileSystemEventArgs e)
    {
        _debounceCts?.Cancel();
        _debounceCts = new CancellationTokenSource();
        var ct = _debounceCts.Token;

        _ = Task.Delay(250, ct).ContinueWith(t =>
        {
            if (!t.IsCanceled)
            {
                CurrentDirectoryChanged?.Invoke();
            }
        }, TaskScheduler.Default);
    }

    private void StopWatcher()
    {
        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
            _watcher = null;
        }
    }

    public void Dispose()
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        StopWatcher();
    }
}
