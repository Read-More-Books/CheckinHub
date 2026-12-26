using System.Globalization;
using System.Text.Json.Nodes;

namespace CheckinHub.Core.Models;

/// <summary>
/// 米游社官方 wiki 的当前卡池立绘补充。官方战绩日历只给卡池名与时间，部分游戏不返回图片；
/// 角色/音擎池再查同官方域名的 gacha_pool 元数据，不按卡池名猜角色，不接第三方图片站。
/// 纯映射无网络，便于离线夹具回归。
/// </summary>
public static class OfficialBannerArtwork
{
    public static void Apply(string gameKey, JsonNode? wikiList, List<ProgressStat> events, long now)
    {
        if (wikiList is not JsonArray pools) return;
        foreach (var node in pools)
        {
            if (node is not JsonObject obj) continue;
            var title = NormalizeTitle(Text(obj["title"]));
            if (title.Length == 0) continue;
            var start = ParseTimestamp(Text(obj["start_time"]));
            var end = ParseTimestamp(Text(obj["end_time"]));
            if (end > 0 && end <= now) continue;
            var pool = obj["pool"] as JsonArray;
            var icon = ReadArtworkUrl(pool?.FirstOrDefault() as JsonObject);

            if (gameKey == "hsr")
            {
                // 星铁日历显式区分角色池与光锥池；只给角色活动池补图，不串到光锥或常驻。
                var existing = events.Where(e => BannerCatalog.IsBanner(e)
                    && e.BannerType == BannerPoolType.Character
                    && NormalizeTitle(e.Label) == title).ToList();
                if (existing.Count > 0)
                {
                    if (icon.Length > 0)
                        foreach (var banner in existing)
                            if (string.IsNullOrWhiteSpace(banner.IconUrl)) banner.IconUrl = icon;
                    continue;
                }
                // 日历漏掉某期当期角色池时，用官方 wiki 的当期事实补齐；只收当前开放项，不把长期占位/预告当卡池。
                // 同名条目已由日历以其它类型提供时只补角色卡图，不再造第二条同名项。
                if (icon.Length == 0 || start <= 0 || start > now) continue;
                if (events.Any(e => NormalizeTitle(e.Label) == title)) continue;
                events.Add(new ProgressStat
                {
                    Label = title, Period = "角色卡池", Section = ProgressSection.Banner, BannerType = BannerPoolType.Character,
                    Kind = ProgressKind.Status, Detail = end > now ? "开放中" : "时间待确认",
                    StartTimestamp = start, EndTimestamp = end, IconUrl = icon,
                });
                continue;
            }

            if (gameKey == "zzz")
            {
                // 绝区零战绩日历只给活动；wiki 当前卡池项按 ext.type 区分角色与音擎，不从标题字词猜。
                var ext = Text((pool?.FirstOrDefault() as JsonObject)?["ext"]);
                var bannerType = ext.Contains("\"type\":\"people\"", StringComparison.Ordinal) ? BannerPoolType.Character
                    : ext.Contains("\"type\":\"music\"", StringComparison.Ordinal) ? BannerPoolType.WEngine
                    : BannerPoolType.Unspecified;
                if (bannerType == BannerPoolType.Unspecified || icon.Length == 0 || start <= 0 || start > now || end <= now) continue;
                // 已有同名条目只补图，绝不再插入一条。
                var existing = events.FirstOrDefault(e => NormalizeTitle(e.Label) == title);
                if (existing != null)
                {
                    if (BannerCatalog.IsBanner(existing) && string.IsNullOrWhiteSpace(existing.IconUrl)) existing.IconUrl = icon;
                    continue;
                }
                events.Add(new ProgressStat
                {
                    Label = title,
                    Period = bannerType == BannerPoolType.Character ? "角色频段" : "音擎频段",
                    Section = ProgressSection.Banner, BannerType = bannerType, Kind = ProgressKind.Status,
                    Detail = end > 0 ? "开放中" : "时间待确认",
                    StartTimestamp = start, EndTimestamp = end, IconUrl = icon,
                });
            }
        }
    }

    private static string ReadArtworkUrl(JsonObject? first)
    {
        if (first == null) return string.Empty;
        var value = InfoText.NormalizeImageUrl(Text(first["icon"]));
        // 只接受官方图片域 HTTPS；协议相对由 NormalizeImageUrl 规范化后仍校验主机后缀。
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return string.Empty;
        var host = uri.Host.ToLowerInvariant();
        return host == "act-upload.mihoyo.com" || host.EndsWith(".mihoyo.com", StringComparison.Ordinal) || host.EndsWith(".hoyoverse.com", StringComparison.Ordinal)
            ? value : string.Empty;
    }

    private static string NormalizeTitle(string? value)
    {
        var s = (value ?? string.Empty).Trim();
        return s.Trim('「', '」', '『', '』', '“', '”', '"', '\'').Trim();
    }

    private static long ParseTimestamp(string? value)
    {
        if (!DateTime.TryParseExact((value ?? string.Empty).Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            return 0;
        // 米游社 wiki 活动时间明确按北京时间；用固定偏移而非设备时区，避免海外/手动时区误判。
        return new DateTimeOffset(dt, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
    }

    private static string Text(JsonNode? node)
    {
        if (node == null) return string.Empty;
        try { return node is JsonValue v && v.TryGetValue<string>(out var s) ? s ?? string.Empty : node.ToJsonString().Trim('"'); }
        catch { return string.Empty; }
    }
}
