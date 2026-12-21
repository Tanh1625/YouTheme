using System.Globalization;

namespace GlassDesk.Core.Utils;

/// <summary>
/// Converts Gregorian dates to Vietnamese Lunar Calendar dates with Can-Chi year naming.
/// </summary>
public static class VietnameseCalendarHelper
{
    private static readonly ChineseLunisolarCalendar LunarCal = new();

    private static readonly string[] Can =
    [
        "Giáp", "Ất", "Bính", "Đinh", "Mậu",
        "Kỷ", "Canh", "Tân", "Nhâm", "Quý"
    ];

    private static readonly string[] Chi =
    [
        "Tý", "Sửu", "Dần", "Mão", "Thìn", "Tỵ",
        "Ngọ", "Mùi", "Thân", "Dậu", "Tuất", "Hợi"
    ];

    public readonly record struct LunarDate(int Day, int Month, int Year, bool IsLeapMonth, string CanChiYear);

    public static LunarDate GetLunarDate(DateTime solarDate)
    {
        var d = solarDate.Date;
        if (d < LunarCal.MinSupportedDateTime || d > LunarCal.MaxSupportedDateTime)
        {
            return new LunarDate(d.Day, d.Month, d.Year, false, GetCanChiYear(d.Year));
        }

        int lunarYear = LunarCal.GetYear(d);
        int rawMonth = LunarCal.GetMonth(d);
        int leapMonth = LunarCal.GetLeapMonth(lunarYear);
        bool isLeap = leapMonth > 0 && rawMonth == leapMonth;
        int lunarMonth = (leapMonth > 0 && rawMonth >= leapMonth) ? rawMonth - 1 : rawMonth;
        int lunarDay = LunarCal.GetDayOfMonth(d);

        return new LunarDate(lunarDay, lunarMonth, lunarYear, isLeap, GetCanChiYear(lunarYear));
    }

    public static string GetCanChiYear(int lunarYear)
    {
        int canIndex = ((lunarYear + 6) % 10 + 10) % 10;
        int chiIndex = ((lunarYear + 8) % 12 + 12) % 12;
        return $"{Can[canIndex]} {Chi[chiIndex]}";
    }

    public static string FormatLunarDate(DateTime solarDate, bool includeCanChi = true, bool isVi = true)
    {
        var lunar = GetLunarDate(solarDate);
        string leapSuffix = lunar.IsLeapMonth ? (isVi ? " nhuận" : " leap") : string.Empty;
        string prefix = isVi ? "Âm lịch:" : "Lunar:";
        string datePart = $"{lunar.Day:00}/{lunar.Month:00}{leapSuffix}";
        return includeCanChi
            ? $"{prefix} {datePart} ({lunar.CanChiYear})"
            : $"{prefix} {datePart}";
    }

    public static string FormatLunarCompact(DateTime solarDate, bool isVi = true)
    {
        var lunar = GetLunarDate(solarDate);
        string leapMark = lunar.IsLeapMonth ? "*" : string.Empty;
        string suffix = isVi ? "ÂL" : "Lunar";
        return $"{lunar.Day:00}/{lunar.Month:00}{leapMark} {suffix}";
    }
}
