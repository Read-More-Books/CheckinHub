using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CheckinHub.Core.Models;

/// <summary>
/// 米游社官方 wiki 的当前卡池立绘补充。官方战绩日历只给卡池名与时间，部分游戏不返回图片；
/// 角色/音擎池再查同官方域名的 gacha_pool 元数据，不按卡池名猜角色，不接第三方图片站。
/// 纯映射无网络，便于离线夹具回归。
/// </summary>
public static class OfficialBannerArtwork
{
    private static readonly char[] StarRailTitleSeparators = { '/', '／', '⁄', '∕' };

    public static void Apply(string gameKey, JsonNode? wikiList, List<ProgressStat> events, long now)
    {
        if (wikiList is not JsonArray pools) return;
        // 星铁官方日历会把同档期同时开放、但拥有各自跃迁名与官方图的角色池塞进一个 Label（如「A/B」）。
        // 只有每个名字都能在官方 wiki 匹配到一张带官方图的当期角色池，才拆为独立卡池；匹配不全就保留原条目，绝不猜图。
        if (gameKey == "hsr") SplitConcurrentStarRailBanners(pools, events, now);
        // 在补任何条目前记录日历是否已有星铁角色池；后续临时加入的 wiki 条目不能反过来阻止其余当期 wiki 池。
        var hasCalendarCharacterBanners = gameKey == "hsr" && events.Any(e =>
            BannerCatalog.IsBanner(e) && e.BannerType == BannerPoolType.Character);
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
                    // 只补缺图，不覆盖官方日历自带的角色高清图。日历图通常不带星级角标，wiki 头像可能带。
                    if (icon.Length > 0)
                        foreach (var banner in existing)
                            if (string.IsNullOrWhiteSpace(banner.IconUrl)) banner.IconUrl = icon;
                    continue;
                }
                // 可完整核对的「A/B」已在上方拆成独立卡池；其余情况仍以日历已给出的角色池为准，
                // 不把 wiki 的单池头像猜配给标题、也不重复追加 wiki 条目。
                if (hasCalendarCharacterBanners) continue;
                // 仅日历完全没有角色卡池（例如日历接口未返回）时，用官方 wiki 当期事实兜底；
                // 只收当前开放且官方域有图的项，不把预告/常驻占位当当前卡池。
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

    /// <summary>
    /// 解析官方 wiki content/info 的单条角色/光锥资料。只取官方 HTTPS 图片域的立绘字段；
    /// 角色取 rpg_new_tmp_content.base.userInfo.figurePath（透明全身立绘，不含星级排/命途角标）。
    /// </summary>
    public static OfficialWikiEntry? ParseWikiEntry(JsonNode? response)
    {
        var content = response?["data"]?["content"] as JsonObject;
        if (content == null) return null;
        var title = Text(content["title"]).Trim();
        if (title.Length == 0) return null;
        var kind = Text(content["tmp_type"]);
        var rawArt = Text(content["rpg_new_tmp_content"]?["base"]?["userInfo"]?["figurePath"]);
        var rarity = ReadRarity(content["rpg_new_tmp_content"]?["base"]?["userInfo"]?["rarity"]);
        return new OfficialWikiEntry(title, OfficialWikiImage(rawArt), kind, rarity);
    }

    /// <summary>
    /// 把官方 wiki 条目详情合入已映射的 HSR 角色卡池：pool[] 的每个链接对应一个官方名单条目。
    /// 只有整张名单都解析成功才写入 FeaturedNames；主视觉只在取得无星标官方立绘时替换，不猜名不补假图。
    /// </summary>
    public static void ApplyWikiDetails(string gameKey, JsonNode? wikiList,
        IReadOnlyDictionary<string, OfficialWikiEntry> details, List<ProgressStat> events)
    {
        if (gameKey != "hsr" || wikiList is not JsonArray pools || details.Count == 0) return;
        foreach (var node in pools)
        {
            if (node is not JsonObject obj) continue;
            var title = NormalizeTitle(Text(obj["title"]));
            if (title.Length == 0 || obj["pool"] is not JsonArray pool) continue;
            var existing = events.Where(e => BannerCatalog.IsBanner(e)
                && e.BannerType == BannerPoolType.Character
                && NormalizeTitle(e.Label) == title).ToList();
            if (existing.Count == 0) continue;
            var ids = pool.OfType<JsonObject>()
                .Select(item => WikiContentId(Text(item["url"])))
                .Where(id => id.Length > 0).Distinct(StringComparer.Ordinal).ToList();
            if (ids.Count == 0) continue;
            var resolved = ids.Select(id => details.TryGetValue(id, out var entry) ? entry : null).ToList();
            var names = resolved.Where(e => e != null && e.Title.Length > 0).Select(e => e!.Title)
                .Distinct(StringComparer.Ordinal).ToList();
            var completeRoster = names.Count == ids.Count && names.Count > 0;
            var cleanArt = details.TryGetValue(ids[0], out var main) ? main.CleanArtworkUrl : string.Empty;
            foreach (var banner in existing)
            {
                if (completeRoster)
                {
                    banner.FeaturedNames = new List<string>(names);
                    // userInfo.rarity 是每个官方条目的显式数值；全名单缺任何一条星级时 Builder 返回空，不贴猜测标签。
                    banner.FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(resolved.Select(e =>
                        (e!.Title, e.Rarity, BannerPoolType.Character)));
                }
                if (cleanArt.Length > 0) banner.IconUrl = cleanArt;
            }
        }
    }

    private static string WikiContentId(string url)
    {
        var match = Regex.Match(url ?? string.Empty, @"/content/(\d+)(?:/|$)");
        return match.Success ? match.Groups[1].Value : string.Empty;
    }

    /// <summary>把绝区零官方图鉴条目的名称合入由同一 gacha_pool 链接生成的频道卡池；仅填正式条目名。</summary>
    public static void ApplyZzzNames(JsonNode? wikiList, IReadOnlyDictionary<string, string> namesByEntryId,
        List<ProgressStat> events)
    {
        if (wikiList is not JsonArray pools || namesByEntryId.Count == 0) return;
        foreach (var node in pools)
        {
            if (node is not JsonObject obj || obj["pool"] is not JsonArray pool) continue;
            var title = NormalizeTitle(Text(obj["title"]));
            var first = pool.FirstOrDefault() as JsonObject;
            var ext = Text(first?["ext"]);
            var type = ext.Contains("\"type\":\"people\"", StringComparison.Ordinal) ? BannerPoolType.Character
                : ext.Contains("\"type\":\"music\"", StringComparison.Ordinal) ? BannerPoolType.WEngine
                : BannerPoolType.Unspecified;
            if (title.Length == 0 || type == BannerPoolType.Unspecified) continue;
            var id = WikiContentId(Text(first?["url"]));
            if (id.Length == 0 || !namesByEntryId.TryGetValue(id, out var name) || string.IsNullOrWhiteSpace(name)) continue;
            var rarity = ZzzOfficialWiki.ReadPoolRarity(ext);
            foreach (var banner in events.Where(e => BannerCatalog.IsBanner(e) && e.BannerType == type
                         && NormalizeTitle(e.Label) == title))
                AssignSingleFeaturedName(banner, name, rarity, type);
        }
    }

    /// <summary>公告口径优先：同名频道条目只用公告明确写出的 S 级代理人/音擎名，不用公告里其他卡池的名字。</summary>
    public static void ApplyZzzAnnouncementNames(JsonNode? wikiList, IReadOnlyDictionary<string, string> namesByTitle,
        List<ProgressStat> events)
    {
        if (wikiList is not JsonArray pools || namesByTitle.Count == 0) return;
        foreach (var node in pools)
        {
            if (node is not JsonObject obj || obj["pool"] is not JsonArray pool) continue;
            var title = NormalizeTitle(Text(obj["title"]));
            var ext = Text((pool.FirstOrDefault() as JsonObject)?["ext"]);
            var type = ext.Contains("\"type\":\"people\"", StringComparison.Ordinal) ? BannerPoolType.Character
                : ext.Contains("\"type\":\"music\"", StringComparison.Ordinal) ? BannerPoolType.WEngine
                : BannerPoolType.Unspecified;
            if (title.Length == 0 || type == BannerPoolType.Unspecified || !namesByTitle.TryGetValue(title, out var name)) continue;
            foreach (var banner in events.Where(e => BannerCatalog.IsBanner(e) && e.BannerType == type
                         && NormalizeTitle(e.Label) == title))
                AssignSingleFeaturedName(banner, name, 5, type);
        }
    }

    private static void AssignSingleFeaturedName(ProgressStat banner, string name, int rarity, BannerPoolType type)
    {
        var cleaned = (name ?? string.Empty).Trim();
        if (cleaned.Length == 0) return;
        banner.FeaturedNames = new List<string> { cleaned };
        banner.FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(new[] { (cleaned, rarity, type) });
    }

    private static int ReadRarity(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        try
        {
            if (value.TryGetValue<int>(out var i)) return i;
            if (value.TryGetValue<long>(out var l) && l is >= int.MinValue and <= int.MaxValue) return (int)l;
            if (value.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Truncate(d) == d && d is >= 0 and <= 10) return (int)d;
            if (value.TryGetValue<string>(out var s) && int.TryParse(s.Trim(), out var parsed)) return parsed;
        }
        catch { /* 字段形状不合时按缺少官方稀有度处理 */ }
        return 0;
    }

    private static string OfficialWikiImage(string raw)
    {
        var value = InfoText.NormalizeImageUrl(raw);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return string.Empty;
        var host = uri.Host.ToLowerInvariant();
        return host.EndsWith(".mihoyo.com", StringComparison.Ordinal) || host.EndsWith(".hoyoverse.com", StringComparison.Ordinal)
            ? value : string.Empty;
    }

    private static void SplitConcurrentStarRailBanners(JsonArray pools, List<ProgressStat> events, long now)
    {
        var official = new Dictionary<string, (long Start, long End, string Icon)>(StringComparer.Ordinal);
        foreach (var node in pools)
        {
            if (node is not JsonObject obj) continue;
            var title = NormalizeTitle(Text(obj["title"]));
            if (title.Length == 0) continue;
            var start = ParseTimestamp(Text(obj["start_time"]));
            var end = ParseTimestamp(Text(obj["end_time"]));
            if (start <= 0 || end > 0 && end <= now) continue;
            var icon = ReadArtworkUrl((obj["pool"] as JsonArray)?.FirstOrDefault() as JsonObject);
            if (icon.Length == 0) continue;
            official.TryAdd(title, (start, end, icon));
        }

        foreach (var stat in events.Where(e => BannerCatalog.IsBanner(e) && e.BannerType == BannerPoolType.Character
                     && e.Label.IndexOfAny(StarRailTitleSeparators) >= 0).ToList())
        {
            var names = stat.Label.Split(StarRailTitleSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(NormalizeTitle).Where(n => n.Length > 0).ToList();
            if (names.Count < 2 || names.Distinct(StringComparer.Ordinal).Count() != names.Count) continue;
            if (names.Any(n => !official.ContainsKey(n))) continue;
            // 已经拆过或另一个来源已经给出同名独立池：不再追加，保证多次刷新幂等。
            if (events.Any(e => !ReferenceEquals(e, stat) && names.Contains(NormalizeTitle(e.Label)))) continue;

            var split = new List<ProgressStat>(names.Count);
            foreach (var name in names)
            {
                var art = official[name];
                split.Add(new ProgressStat
                {
                    Label = name,
                    Current = stat.Current,
                    Max = stat.Max,
                    Period = stat.Period,
                    Section = stat.Section,
                    BannerType = stat.BannerType,
                    Detail = art.Start > now ? "即将开始" : "开放中",
                    Completed = stat.Completed,
                    Claimed = stat.Claimed,
                    Kind = stat.Kind,
                    Reward = stat.Reward,
                    StartTimestamp = art.Start,
                    EndTimestamp = art.End,
                    IconUrl = art.Icon,
                    NotYetOpen = stat.NotYetOpen,
                    IconKey = stat.IconKey,
                });
            }
            var index = events.IndexOf(stat);
            events.RemoveAt(index);
            events.InsertRange(index, split);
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
