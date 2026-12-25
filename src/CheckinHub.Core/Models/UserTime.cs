using System.Globalization;

namespace CheckinHub.Core.Models;

/// <summary>
/// 面向用户的绝对时间：以设备本地时区和本地日历日为准。
/// 今日只给 HH:mm；明日/昨日加短前缀；同年日期省略年份；跨年才保留年份。
/// 内部日志、存储键与 CSV 导出不使用此层。
/// </summary>
public static class UserTime
{
    public static string Format(long unixSeconds, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        if (unixSeconds <= 0)
            return string.Empty;
        return Format(DateTimeOffset.FromUnixTimeSeconds(unixSeconds), now, zone);
    }

    public static string Format(DateTimeOffset moment, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        var local = TimeZoneInfo.ConvertTime(moment, zone);
        var today = TimeZoneInfo.ConvertTime(now, zone);
        var clock = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        var dayDelta = (local.Date - today.Date).Days;
        if (dayDelta == 0)
            return clock;
        if (dayDelta == 1)
            return "明日 " + clock;
        if (dayDelta == -1)
            return "昨日 " + clock;
        var calendar = local.ToString("M月d日", CultureInfo.InvariantCulture);
        return local.Year == today.Year
            ? $"{calendar} {clock}"
            : $"{local.Year}年{calendar} {clock}";
    }

    /// <summary>把适配器原始 Detail 里由 InfoText.StartDisplayTime 生成的墙钟时间转换为自然时间。</summary>
    internal static string NormalizeEmbedded(string text, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        zone ??= TimeZoneInfo.Local;
        return System.Text.RegularExpressions.Regex.Replace(
            text,
            @"(?<!\d)(\d{4})-(\d{2})-(\d{2})(?: (\d{2}):(\d{2})(?::\d{2})?)?",
            match =>
            {
                var y = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var m = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                var d = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                var hh = match.Groups[4].Success ? int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture) : 0;
                var mm = match.Groups[5].Success ? int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture) : 0;
                try
                {
                    var wall = new DateTime(y, m, d, hh, mm, 0, DateTimeKind.Unspecified);
                    var offset = zone.GetUtcOffset(wall);
                    var moment = new DateTimeOffset(wall, offset);
                    if (match.Groups[4].Success)
                        return Format(moment, now, zone);
                    // 仅日期不是“零点整”的承诺：不要凭空补出 00:00。
                    var today = TimeZoneInfo.ConvertTime(now, zone).Date;
                    var delta = (wall.Date - today).Days;
                    if (delta == 0) return "今日";
                    if (delta == 1) return "明日";
                    if (delta == -1) return "昨日";
                    return wall.Year == today.Year ? wall.ToString("M月d日", CultureInfo.InvariantCulture) : wall.ToString("yyyy年M月d日", CultureInfo.InvariantCulture);
                }
                catch (ArgumentException)
                {
                    return match.Value;
                }
            });
    }
}
