using GlassDesk.Core.Utils;
using Xunit;

namespace GlassDesk.Tests;

public class TrackMetadataNormalizerTests
{
    [Fact]
    public void BuildSearchCandidates_ExtractsArtistAndTitleFromYouTubeFormat()
    {
        var candidates = TrackMetadataNormalizer.BuildSearchCandidates(
            "One Direction - Night Changes (Official Video)",
            "OneDirectionVEVO");

        Assert.NotEmpty(candidates);
        Assert.Equal("One Direction", candidates[0].Artist);
        Assert.Equal("Night Changes", candidates[0].Title);
    }

    [Fact]
    public void BuildSearchCandidates_StripsPipeAndOfficialTags()
    {
        var candidates = TrackMetadataNormalizer.BuildSearchCandidates(
            "CHÚNG TA CỦA HIỆN TẠI | OFFICIAL MUSIC VIDEO",
            "Sơn Tùng M-TP Official");

        Assert.Contains(candidates, c => c.Artist == "Sơn Tùng M-TP" && c.Title == "CHÚNG TA CỦA HIỆN TẠI");
    }
}
