using System.Text.RegularExpressions;

namespace GlassDesk.Core.Utils;

/// <summary>
/// Normalizes noisy browser/YouTube media titles and channel names into clean (Artist, Title) candidates.
/// </summary>
public static partial class TrackMetadataNormalizer
{
    [GeneratedRegex(@"\s*[\(\[](?:[^)\]]*(?:official|lyric|lyrics|audio|video|mv|hd|4k|live|remaster|visualizer|feat\.|ft\.|vietsub|karaoke)[^)\]]*)[\)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex NoiseBracketRegex();

    [GeneratedRegex(@"\s*\|.*?(official|mv|video|lyrics|audio).*$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex PipeSuffixRegex();

    [GeneratedRegex(@"\s+(?:VEVO|Official|- Topic)$", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ChannelSuffixRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.Compiled)]
    private static partial Regex MultiSpaceRegex();

    public static IReadOnlyList<(string Artist, string Title)> BuildSearchCandidates(string rawTitle, string rawArtist)
    {
        var list = new List<(string Artist, string Title)>();
        string cleanTitle = CleanTitle(rawTitle);
        string cleanArtist = CleanArtist(rawArtist);

        if (string.IsNullOrWhiteSpace(cleanTitle))
        {
            return list;
        }

        // Check if browser title embeds "Artist - Track" or "Artist – Track".
        foreach (string sep in new[] { " - ", " – ", " — ", " | " })
        {
            int idx = cleanTitle.IndexOf(sep, StringComparison.Ordinal);
            if (idx > 1 && idx + sep.Length < cleanTitle.Length - 1)
            {
                string left = cleanTitle[..idx].Trim();
                string right = cleanTitle[(idx + sep.Length)..].Trim();
                AddUnique(list, left, right);
                if (!string.IsNullOrWhiteSpace(cleanArtist) &&
                    !string.Equals(cleanArtist, left, StringComparison.OrdinalIgnoreCase))
                {
                    AddUnique(list, cleanArtist, right);
                }
                break;
            }
        }

        AddUnique(list, cleanArtist, cleanTitle);

        // Fallback title-only candidate when artist is a YouTube channel or missing.
        if (!string.IsNullOrWhiteSpace(cleanArtist))
        {
            AddUnique(list, string.Empty, cleanTitle);
        }

        return list;
    }

    public static string CleanTitle(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return string.Empty;
        }

        string s = NoiseBracketRegex().Replace(title, string.Empty);
        s = PipeSuffixRegex().Replace(s, string.Empty);
        s = MultiSpaceRegex().Replace(s, " ").Trim(' ', '-', '|');
        return s;
    }

    public static string CleanArtist(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist))
        {
            return string.Empty;
        }

        string first = artist.Split(',', ';').FirstOrDefault()?.Trim() ?? artist.Trim();
        first = ChannelSuffixRegex().Replace(first, string.Empty).Trim();
        return MultiSpaceRegex().Replace(first, " ");
    }

    private static void AddUnique(List<(string Artist, string Title)> list, string artist, string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        if (!list.Any(x => string.Equals(x.Artist, artist, StringComparison.OrdinalIgnoreCase) &&
                           string.Equals(x.Title, title, StringComparison.OrdinalIgnoreCase)))
        {
            list.Add((artist, title));
        }
    }
}
