namespace GlassDesk.Core.Models;

/// <summary>
/// Periodic snapshot of CPU, RAM, battery, network throughput, and audio volume.
/// </summary>
public sealed record SystemStatsSnapshot(
    double CpuPercent,
    double CpuClockGHz,
    int LogicalThreads,
    double RamUsedGb,
    double RamTotalGb,
    double RamPercent,
    bool HasBattery,
    int BatteryPercent,
    bool IsCharging,
    TimeSpan Uptime,
    double NetworkDownKbps,
    double NetworkUpKbps,
    double[] NetworkDownHistory,
    double[] NetworkUpHistory,
    string AudioDeviceName,
    int AudioVolumePercent,
    bool AudioMuted);

/// <summary>
/// Audio FFT bar frame for visualizers.
/// </summary>
public sealed record AudioSpectrumSnapshot(float[] Bars, bool IsSilent);

/// <summary>
/// Represents a file, folder, or shortcut shown in the Glass File Hub.
/// </summary>
public sealed class FileEntryItem
{
    public string Name { get; init; } = string.Empty;
    public string FullPath { get; init; } = string.Empty;
    public bool IsDirectory { get; init; }
    public long SizeBytes { get; init; }
    public DateTime LastModified { get; init; }
    public string Extension { get; init; } = string.Empty;
}

/// <summary>
/// Navigation item in the File Hub sidebar.
/// </summary>
public sealed class SidebarLocation
{
    public string Label { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public string Group { get; init; } = "Favorites";
    public string IconGlyph { get; init; } = "\uE8B7";
}
