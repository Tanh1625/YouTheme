namespace GlassDesk.Core.Models;

/// <summary>
/// Snapshot of the current Windows GSMTC media session.
/// </summary>
public sealed record MediaSessionSnapshot(
    bool HasSession,
    string SourceApp,
    string Title,
    string Artist,
    bool IsPlaying,
    TimeSpan Position,
    TimeSpan Duration,
    byte[]? ThumbnailBytes,
    string TrackKey);

/// <summary>
/// Single timestamped line from a synced LRC file.
/// </summary>
public sealed record LyricLine(TimeSpan Timestamp, string Text);

/// <summary>
/// Parsed lyrics payload associated with a track key.
/// </summary>
public sealed class LyricsTrack
{
    public string TrackKey { get; init; } = string.Empty;
    public IReadOnlyList<LyricLine> SyncedLines { get; init; } = Array.Empty<LyricLine>();
    public string? PlainText { get; init; }
}
