using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GlassDesk.Core.Models;
using GlassDesk.Core.Utils;

namespace GlassDesk.Services;

/// <summary>
/// Fetches and caches synced LRC lyrics (with plain-lyrics timed fallback) from LRCLIB for apps and browsers.
/// </summary>
public sealed class LyricsService : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _cacheDir;
    private readonly Dictionary<string, LyricsTrack> _memoryCache = new(StringComparer.Ordinal);
    private CancellationTokenSource? _activeFetchCts;

    public LyricsService()
    {
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("GlassDesk/1.0 (https://github.com/glassdesk)");

        _cacheDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "GlassDesk",
            "lyrics_cache");
        Directory.CreateDirectory(_cacheDir);
    }

    public async Task<LyricsTrack?> GetLyricsAsync(string trackKey, string title, string artist, TimeSpan duration)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        if (_memoryCache.TryGetValue(trackKey, out var cached))
        {
            return cached;
        }

        _activeFetchCts?.Cancel();
        _activeFetchCts = new CancellationTokenSource();
        var ct = _activeFetchCts.Token;

        string diskPath = GetCachePath(trackKey);
        if (File.Exists(diskPath))
        {
            try
            {
                string raw = await File.ReadAllTextAsync(diskPath, ct);
                if (raw == "__NONE__")
                {
                    // Remove legacy negative cache markers so improved normalization can re-query.
                    File.Delete(diskPath);
                }
                else
                {
                    var parsed = new LyricsTrack
                    {
                        TrackKey = trackKey,
                        SyncedLines = LrcParser.Parse(raw)
                    };
                    if (parsed.SyncedLines.Count > 0)
                    {
                        _memoryCache[trackKey] = parsed;
                        return parsed;
                    }
                }
            }
            catch
            {
                // Re-fetch on read failure.
            }
        }

        var candidates = TrackMetadataNormalizer.BuildSearchCandidates(title, artist);
        if (candidates.Count == 0)
        {
            return null;
        }

        try
        {
            string? syncedLrc = null;
            string? plainFallback = null;

            foreach (var (candArtist, candTitle) in candidates)
            {
                if (ct.IsCancellationRequested) return null;

                if (!string.IsNullOrWhiteSpace(candArtist))
                {
                    var (s, p) = await FetchFromLrcLibGetAsync(candTitle, candArtist, duration, ct);
                    syncedLrc ??= s;
                    plainFallback ??= p;
                    if (!string.IsNullOrWhiteSpace(syncedLrc)) break;
                }

                var (searchSynced, searchPlain) = await FetchFromLrcLibSearchAsync(candTitle, candArtist, duration, ct);
                syncedLrc ??= searchSynced;
                plainFallback ??= searchPlain;
                if (!string.IsNullOrWhiteSpace(syncedLrc)) break;
            }

            if (ct.IsCancellationRequested)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(syncedLrc))
            {
                await File.WriteAllTextAsync(diskPath, syncedLrc, CancellationToken.None);
                var track = new LyricsTrack
                {
                    TrackKey = trackKey,
                    SyncedLines = LrcParser.Parse(syncedLrc)
                };
                _memoryCache[trackKey] = track;
                return track;
            }

            if (!string.IsNullOrWhiteSpace(plainFallback))
            {
                var syntheticLines = BuildTimedFallbackFromPlain(plainFallback, duration);
                var track = new LyricsTrack
                {
                    TrackKey = trackKey,
                    SyncedLines = syntheticLines,
                    PlainText = plainFallback
                };
                _memoryCache[trackKey] = track;
                return track;
            }

            var empty = new LyricsTrack { TrackKey = trackKey };
            _memoryCache[trackKey] = empty;
            return empty;
        }
        catch
        {
            return null;
        }
    }

    private async Task<(string? Synced, string? Plain)> FetchFromLrcLibGetAsync(
        string title, string artist, TimeSpan duration, CancellationToken ct)
    {
        var url = $"https://lrclib.net/api/get?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}";
        if (duration.TotalSeconds > 10)
        {
            url += $"&duration={(int)Math.Round(duration.TotalSeconds)}";
        }

        using var resp = await _http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return (null, null);
        }

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        string? synced = GetStringProp(doc.RootElement, "syncedLyrics");
        string? plain = GetStringProp(doc.RootElement, "plainLyrics");
        return (synced, plain);
    }

    private async Task<(string? Synced, string? Plain)> FetchFromLrcLibSearchAsync(
        string title, string artist, TimeSpan duration, CancellationToken ct)
    {
        var q = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} {title}";
        var url = $"https://lrclib.net/api/search?q={Uri.EscapeDataString(q)}";

        using var resp = await _http.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return (null, null);
        }

        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return (null, null);
        }

        string? bestSynced = null;
        string? bestPlain = null;
        double bestDiff = double.MaxValue;

        foreach (var item in doc.RootElement.EnumerateArray())
        {
            string? synced = GetStringProp(item, "syncedLyrics");
            string? plain = GetStringProp(item, "plainLyrics");
            if (string.IsNullOrWhiteSpace(synced) && string.IsNullOrWhiteSpace(plain))
            {
                continue;
            }

            double itemDuration = item.TryGetProperty("duration", out var durProp) && durProp.ValueKind == JsonValueKind.Number
                ? durProp.GetDouble()
                : 0;
            double diff = duration.TotalSeconds > 10 && itemDuration > 0
                ? Math.Abs(duration.TotalSeconds - itemDuration)
                : 0;

            if (!string.IsNullOrWhiteSpace(synced) && (bestSynced is null || diff < bestDiff))
            {
                bestSynced = synced;
                bestDiff = diff;
            }

            bestPlain ??= plain;
        }

        return (bestSynced, bestPlain);
    }

    private static IReadOnlyList<LyricLine> BuildTimedFallbackFromPlain(string plainText, TimeSpan duration)
    {
        var rawLines = plainText
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        if (rawLines.Count == 0)
        {
            return Array.Empty<LyricLine>();
        }

        double totalSec = duration.TotalSeconds > 15 ? duration.TotalSeconds : rawLines.Count * 4.0;
        double startOffset = Math.Min(8.0, totalSec * 0.05);
        double usableSpan = Math.Max(10.0, totalSec - startOffset - Math.Min(8.0, totalSec * 0.05));
        double step = usableSpan / rawLines.Count;

        var lines = new List<LyricLine>(rawLines.Count);
        for (int i = 0; i < rawLines.Count; i++)
        {
            lines.Add(new LyricLine(TimeSpan.FromSeconds(startOffset + (i * step)), rawLines[i]));
        }

        return lines;
    }

    private static string? GetStringProp(JsonElement elem, string propName)
    {
        if (elem.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            string? val = prop.GetString();
            return string.IsNullOrWhiteSpace(val) ? null : val;
        }
        return null;
    }

    private string GetCachePath(string trackKey)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(trackKey)));
        return Path.Combine(_cacheDir, hash + ".lrc");
    }

    public void Dispose()
    {
        _activeFetchCts?.Cancel();
        _activeFetchCts?.Dispose();
        _http.Dispose();
    }
}
