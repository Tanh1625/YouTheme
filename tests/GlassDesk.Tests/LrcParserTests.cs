using GlassDesk.Core.Utils;
using Xunit;

namespace GlassDesk.Tests;

public class LrcParserTests
{
    [Fact]
    public void Parse_HandlesStandardAndMultiTimestampLines()
    {
        const string lrc = """
            [00:12.50]First line
            [00:25.100][01:05.00]Chorus line
            [00:18.00]Second line
            """;

        var lines = LrcParser.Parse(lrc);

        Assert.Equal(4, lines.Count);
        Assert.Equal("First line", lines[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(12.5), lines[0].Timestamp);
        Assert.Equal("Second line", lines[1].Text);
        Assert.Equal("Chorus line", lines[2].Text);
        Assert.Equal("Chorus line", lines[3].Text);
    }

    [Fact]
    public void GetActiveLine_ReturnsMatchingLyricForTimestamp()
    {
        var lines = LrcParser.Parse("""
            [00:10.00]Line A
            [00:20.00]Line B
            [00:30.00]Line C
            """);

        Assert.Null(LrcParser.GetActiveLine(lines, TimeSpan.FromSeconds(5)));
        Assert.Equal("Line A", LrcParser.GetActiveLine(lines, TimeSpan.FromSeconds(15)));
        Assert.Equal("Line B", LrcParser.GetActiveLine(lines, TimeSpan.FromSeconds(20)));
        Assert.Equal("Line C", LrcParser.GetActiveLine(lines, TimeSpan.FromSeconds(45)));

        var (idx, prog) = LrcParser.GetActiveContext(lines, TimeSpan.FromSeconds(15));
        Assert.Equal(0, idx);
        Assert.InRange(prog, 0.45, 0.55);
    }
}
