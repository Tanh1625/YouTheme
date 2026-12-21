using System.Text.RegularExpressions;
using GlassDesk.Core.Models;

namespace GlassDesk.Core.Utils;

/// <summary>
/// Parses synced LRC lyric files and performs fast binary-search lookup by playback timestamp.
/// </summary>
public static partial class LrcParser
{
    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex TimestampRegex();

    /// <summary>
    /// Parses raw LRC text into chronologically sorted LyricLine entries.
    /// </summary>
    public static IReadOnlyList<LyricLine> Parse(string? lrcContent)
    {
        if (string.IsNullOrWhiteSpace(lrcContent))
        {
            return Array.Empty<LyricLine>();
        }

        var lines = new List<LyricLine>();
        using var reader = new StringReader(lrcContent);
        string? rawLine;
        while ((rawLine = reader.ReadLine()) is not null)
        {
            var matches = TimestampRegex().Matches(rawLine);
            if (matches.Count == 0)
            {
                continue;
            }

            var text = TimestampRegex().Replace(rawLine, string.Empty).Trim();
            if (string.IsNullOrEmpty(text))
            {
                continue;
            }

            foreach (Match m in matches)
            {
                if (!int.TryParse(m.Groups[1].Value, out var minutes) ||
                    !int.TryParse(m.Groups[2].Value, out var seconds))
                {
                    continue;
                }

                var ms = 0;
                if (m.Groups[3].Success)
                {
                    var frac = m.Groups[3].Value;
                    ms = frac.Length switch
                    {
                        1 => int.Parse(frac) * 100,
                        2 => int.Parse(frac) * 10,
                        _ => int.Parse(frac[..3])
                    };
                }

                var ts = new TimeSpan(0, 0, minutes, seconds, ms);
                lines.Add(new LyricLine(ts, text));
            }
        }

        lines.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return lines;
    }

    /// <summary>
    /// Finds the active lyric text for the given playback position using binary search.
    /// </summary>
    public static string? GetActiveLine(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        var (idx, _) = GetActiveContext(lines, position);
        return idx >= 0 ? lines[idx].Text : null;
    }

    /// <summary>
    /// Returns the active line index (-1 if before first line) and normalized [0..1] progress within that line.
    /// </summary>
    public static (int Index, double Progress) GetActiveContext(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        if (lines.Count == 0)
        {
            return (-1, 0.0);
        }

        // Small lead offset (180ms) compensates for UI frame delay.
        var target = position + TimeSpan.FromMilliseconds(180);
        if (target < lines[0].Timestamp)
        {
            return (-1, 0.0);
        }

        int lo = 0;
        int hi = lines.Count - 1;
        int best = 0;

        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (lines[mid].Timestamp <= target)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        TimeSpan start = lines[best].Timestamp;
        TimeSpan end = best + 1 < lines.Count
            ? lines[best + 1].Timestamp
            : start + TimeSpan.FromSeconds(4);

        double spanMs = Math.Max(300.0, (end - start).TotalMilliseconds);
        double progress = Math.Clamp((target - start).TotalMilliseconds / spanMs, 0.0, 1.0);
        return (best, progress);
    }
}
