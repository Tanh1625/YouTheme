using GlassDesk.Core.Utils;
using Xunit;

namespace GlassDesk.Tests;

public class VietnameseCalendarHelperTests
{
    [Fact]
    public void GetLunarDate_CalculatesExpectedDatesAndCanChi()
    {
        var dec2026 = VietnameseCalendarHelper.GetLunarDate(new DateTime(2026, 12, 21));
        Assert.Equal(13, dec2026.Day);
        Assert.Equal(11, dec2026.Month);
        Assert.Equal(2026, dec2026.Year);
        Assert.False(dec2026.IsLeapMonth);
        Assert.Equal("Bính Ngọ", dec2026.CanChiYear);

        // 2026-02-17 is Mùng 1 Tết Bính Ngọ
        var tet2026 = VietnameseCalendarHelper.GetLunarDate(new DateTime(2026, 2, 17));
        Assert.Equal(1, tet2026.Day);
        Assert.Equal(1, tet2026.Month);
        Assert.Equal(2026, tet2026.Year);
        Assert.Equal("Bính Ngọ", tet2026.CanChiYear);
    }
}
