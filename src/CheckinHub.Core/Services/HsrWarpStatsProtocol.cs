using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Services;

/// <summary>路线 A（官方跃迁统计）的固定官方入口。测试可替换为本机回环地址；生产只使用米哈游官方 HTTPS 主机。</summary>
public sealed class HsrWarpStatsEndpointConfig
{
    public const string OfficialApiBaseUrl = "https://api-takumi.mihoyo.com";
    public const int DefaultRequestSpacingMs = 350;
    public string BadgeChinaBaseUrl { get; init; } = OfficialApiBaseUrl;
    public string GachaChinaBaseUrl { get; init; } = OfficialApiBaseUrl;
    public int RequestSpacingMs { get; init; } = DefaultRequestSpacingMs;
}

public sealed class HsrWarpProtocolException : Exception
{
    public HsrWarpProtocolException(string message) : base(message) { }
}

public sealed class HsrWarpFiveStarPage
{
    public List<HsrWarpFiveStar> FiveStars { get; init; } = new();
    public int? Pity { get; init; }
    public bool PityReturned { get; init; }
    public bool HasMore { get; init; }
    public string VersionId { get; init; } = string.Empty;
    public string NextMaxId { get; init; } = string.Empty;
}

/// <summary>
/// 星铁官方跃迁统计协议（公开实现：seriaati/genshin.py 的 hsr_warp_records.py 与 miao-plugin PR #1337）。
/// 只读 brief / pool_stat / five_star_list；不涉及完整 getGachaLog 的 authkey，也不会生成假的三四星记录。
/// </summary>
public static class HsrWarpStatsProtocol
{
    public const string ChinaSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    public const string GameBiz = "hkrpg_cn";
    public const string Lang = "zh-cn";
    public const string Referer = "https://act.mihoyo.com/sr/event/gt-aio/gacha-records/index.html";
    public const string UserAgent = "Mozilla/5.0 (Linux; Android 13; V2183A) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36 miHoYoBBS/2.71.1";
    public const string BadgeLoginPath = "/common/badge/v1/login/account";
    public const string WarpRecordPath = "/event/rpg_gacha_record";
    public const string AppVersion = "2.11.1";
    public const string ClientType = "5";
    public const int MaxFiveStarPages = 30;
    public static readonly string[] BadgeCookieNames = { "e_hkrpg_token", "e_lrsag", "SERVERID", "SERVERCORSID" };

    /// <summary>六类池与官方 GachaType_* 键；顺序即界面分区顺序。</summary>
    /// <summary>常驻与新手跃迁没有 UP／歪：即使旧快照或官方字段带了 is_up，也不得展示歪或未标注。</summary>
    public static bool SupportsUpVerdict(string? gachaType) => gachaType is "11" or "12" or "21" or "22";

    public static readonly IReadOnlyList<(string GachaType, string Key, string Label)> PoolTypes = new[]
    {
        ("11", "GachaType_AvatarUp", "角色活动跃迁"),
        ("12", "GachaType_EquipmentUp", "光锥活动跃迁"),
        ("1", "GachaType_Standard", "常驻跃迁"),
        ("2", "GachaType_Newbie", "新手跃迁"),
        ("21", "GachaType_CollabAvatarUp", "角色联动跃迁"),
        ("22", "GachaType_CollabEquipmentUp", "光锥联动跃迁"),
    };

    /// <summary>只支持国服官服（prod_gf_cn）与 B 服（prod_qd_cn）；UID 前缀是权威区服依据，不用猜测海外服。</summary>
    public static string? ResolveChinaRegion(string? uid, string? regionHint = null)
    {
        var text = (uid ?? string.Empty).Trim();
        if (text.Length < 9 || !text.All(char.IsAsciiDigit)) return null;
        var prefix = text[..^8];
        var fromUid = prefix switch
        {
            "1" or "2" => "prod_gf_cn",
            "5" => "prod_qd_cn",
            _ => null,
        };
        if (fromUid != null) return fromUid;
        return (regionHint ?? string.Empty).Trim() switch
        {
            "prod_gf_cn" or "cn_gf01" => "prod_gf_cn",
            "prod_qd_cn" or "cn_qd01" => "prod_qd_cn",
            _ => null,
        };
    }

    /// <summary>与 genshin.py generate_cn_dynamic_secret 一致的动态签名：md5("salt=...&t=...&r=...&b=...&q=...")。</summary>
    public static string BuildChinaDynamicSecret(string salt, long timestamp, int nonce, string body, string query)
        => $"{timestamp},{nonce},{Crypto.Md5Hex($"salt={salt}&t={timestamp}&r={nonce}&b={body}&q={query}")}";

    public static string BuildDsQuery(IEnumerable<KeyValuePair<string, string>> parameters)
        => string.Join("&", parameters.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value));

    /// <summary>Python json.dumps 默认格式（body 与 DS 的 b 必须完全一致，含冒号/逗号后的空格）。</summary>
    public static string BuildBadgeLoginBody(string uid, string region)
        => $"{{\"game_biz\": \"{GameBiz}\", \"lang\": \"{Lang}\", \"region\": \"{region}\", \"uid\": \"{uid}\"}}";

    public static Dictionary<string, string> BuildBadgeHeaders(string cookie, string body, long timestamp, int nonce)
    {
        var ds = BuildChinaDynamicSecret(ChinaSalt, timestamp, nonce, body, string.Empty);
        return new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["User-Agent"] = UserAgent,
            ["x-rpc-app_version"] = AppVersion,
            ["x-rpc-client_type"] = ClientType,
            ["x-rpc-lang"] = Lang,
            ["x-rpc-language"] = Lang,
            ["DS"] = ds,
            ["Origin"] = "https://act.mihoyo.com",
            ["Referer"] = Referer,
            ["Cookie"] = cookie,
        };
    }

    public static Dictionary<string, string> BuildWarpHeaders(string cookie, IReadOnlyList<KeyValuePair<string, string>> query, long timestamp, int nonce)
    {
        var ds = BuildChinaDynamicSecret(ChinaSalt, timestamp, nonce, string.Empty, BuildDsQuery(query));
        return new Dictionary<string, string>
        {
            ["Accept"] = "application/json",
            ["User-Agent"] = UserAgent,
            ["x-rpc-app_version"] = AppVersion,
            ["x-rpc-client_type"] = ClientType,
            ["x-rpc-lang"] = Lang,
            ["x-rpc-language"] = Lang,
            ["DS"] = ds,
            ["Origin"] = "https://act.mihoyo.com",
            ["Referer"] = Referer,
            ["Cookie"] = cookie,
        };
    }

    public static int NextNonce() => Random.Shared.Next(100001, 200001);
    public static long NowUnixSeconds() => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    public static string BadgeCookieFromResponse(ApiResponse response)
    {
        var parts = new List<string>();
        foreach (var name in BadgeCookieNames)
        {
            if (response.Cookies.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
                parts.Add(name + "=" + value);
        }
        return parts.Any(p => p.StartsWith("e_hkrpg_token=", StringComparison.Ordinal)) ? string.Join("; ", parts) : string.Empty;
    }

    public static (int Code, string Message) ReadRetcode(JsonNode? root)
    {
        if (root is not JsonObject obj) return (-1, string.Empty);
        var code = TryInteger(obj["retcode"]) ?? -1;
        var message = TryString(obj["message"]) ?? string.Empty;
        return (code, message);
    }

    public static bool IsInvalidCredentialCode(int code) => code is -100 or -101 or -10001 or 10001;
    public static bool IsVerificationCode(int code) => code is 10035 or 5003 or 10041 or 1034;
    public static bool IsRateLimitCode(int code, string message)
    {
        if (code is -110 or 429) return true;
        if (code == 403) return true;
        return message.Contains("频繁", StringComparison.Ordinal) || message.Contains("限流", StringComparison.Ordinal)
            || message.Contains("frequently", StringComparison.OrdinalIgnoreCase) || message.Contains("too many", StringComparison.OrdinalIgnoreCase);
    }

    public static HsrWarpItem ParseItem(JsonNode? node, string label)
    {
        if (node is not JsonObject obj) throw new HsrWarpProtocolException(label + "缺少物品对象");
        var itemId = TryString(obj["item_id"]);
        var name = TryString(obj["name"]);
        var itemType = TryString(obj["item_type"]);
        var rarity = TryInteger(obj["rarity"]);
        if (string.IsNullOrWhiteSpace(itemId)) throw new HsrWarpProtocolException(label + "缺少 item_id");
        if (string.IsNullOrWhiteSpace(name)) throw new HsrWarpProtocolException(label + "缺少 name");
        if (string.IsNullOrWhiteSpace(itemType)) throw new HsrWarpProtocolException(label + "缺少 item_type");
        if (rarity is null or < 1 or > 5) throw new HsrWarpProtocolException(label + "稀有度无效");
        return new HsrWarpItem
        {
            ItemId = itemId,
            Name = name,
            Icon = TryString(obj["icon"]) ?? string.Empty,
            BigIcon = TryString(obj["big_icon"]) ?? string.Empty,
            ItemType = itemType,
            Rarity = rarity.Value,
        };
    }

    /// <summary>解析 brief：data.items 每项含 item 与 count。</summary>
    public static (string VersionId, List<HsrWarpBriefItem> Items) ParseBrief(JsonNode? root)
    {
        var (code, message) = ReadRetcode(root);
        if (code != 0) throw new HsrWarpProtocolException($"brief retcode {code} {message}".Trim());
        if (root?["data"] is not JsonObject data) throw new HsrWarpProtocolException("brief 缺少 data");
        var version = TryString(data["version_id"]) ?? string.Empty;
        var result = new List<HsrWarpBriefItem>();
        if (data["items"] is JsonNode itemsNode && itemsNode != null)
        {
            if (itemsNode is not JsonArray items) throw new HsrWarpProtocolException("brief.items 不是数组");
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is not JsonObject row) throw new HsrWarpProtocolException($"brief.items[{i}] 格式无效");
                var count = TryInteger(row["count"]);
                if (count is null or < 0) throw new HsrWarpProtocolException($"brief.items[{i}] count 无效");
                result.Add(new HsrWarpBriefItem { Item = ParseItem(row["item"], $"brief.items[{i}]."), Count = count.Value });
            }
        }
        return (version, result);
    }

    /// <summary>解析某池类型的历史卡池统计：data.cards。</summary>
    public static List<HsrWarpPoolStat> ParsePoolStats(JsonNode? root, string gachaType)
    {
        var (code, message) = ReadRetcode(root);
        if (code != 0) throw new HsrWarpProtocolException($"pool_stat({gachaType}) retcode {code} {message}".Trim());
        if (root?["data"] is not JsonObject data) throw new HsrWarpProtocolException("pool_stat 缺少 data");
        var result = new List<HsrWarpPoolStat>();
        if (data["cards"] is JsonNode cardsNode && cardsNode != null)
        {
            if (cardsNode is not JsonArray cards) throw new HsrWarpProtocolException("pool_stat.cards 不是数组");
            for (var i = 0; i < cards.Count; i++)
            {
                if (cards[i] is not JsonObject card) throw new HsrWarpProtocolException($"pool_stat.cards[{i}] 格式无效");
                var gachaId = TryString(card["gacha_id"]);
                var poolName = TryString(card["pool_name"]);
                var total = TryInteger(card["total_count"]);
                var upCount = TryInteger(card["up_count"]);
                if (string.IsNullOrWhiteSpace(gachaId)) throw new HsrWarpProtocolException($"pool_stat.cards[{i}] 缺少 gacha_id");
                if (string.IsNullOrWhiteSpace(poolName)) throw new HsrWarpProtocolException($"pool_stat.cards[{i}] 缺少 pool_name");
                if (total is null or < 0) throw new HsrWarpProtocolException($"pool_stat.cards[{i}] total_count 无效");
                if (upCount is null or < 0) throw new HsrWarpProtocolException($"pool_stat.cards[{i}] up_count 无效");
                HsrWarpItem? upItem = null;
                if (card["up_item"] is JsonNode upNode && upNode != null)
                    upItem = ParseItem(upNode, $"pool_stat.cards[{i}].up_item.");
                result.Add(new HsrWarpPoolStat
                {
                    GachaType = gachaType,
                    GachaId = gachaId,
                    Version = TryString(card["version"]) ?? string.Empty,
                    PoolName = poolName,
                    TotalCount = total.Value,
                    UpCount = upCount.Value,
                    UpItem = upItem,
                });
            }
        }
        return result;
    }

    /// <summary>
    /// 解析 five_star_list 一页：含 item 的行是五星（带官方 is_up 与 gacha_count）；
    /// 不含 item 的行是在途垫抽（gacha_count 为当前垫抽，不是第五条五星）。
    /// has_more=true 时 next_max_id / version_id 必须齐全且游标前进，否则整页拒绝。
    /// </summary>
    public static HsrWarpFiveStarPage ParseFiveStarPage(JsonNode? root, string gachaType, string? previousMaxId = null)
    {
        var (code, message) = ReadRetcode(root);
        if (code != 0) throw new HsrWarpProtocolException($"five_star_list({gachaType}) retcode {code} {message}".Trim());
        if (root?["data"] is not JsonObject data) throw new HsrWarpProtocolException("five_star_list 缺少 data");
        if (data["list"] is not JsonArray list) throw new HsrWarpProtocolException("five_star_list.list 不是数组");
        var hasMoreNode = data["has_more"];
        var hasMore = TryBool(hasMoreNode) ?? throw new HsrWarpProtocolException("five_star_list 缺少 has_more");
        var versionId = TryString(data["version_id"]) ?? string.Empty;
        var nextMaxId = TryString(data["next_max_id"]) ?? string.Empty;
        if (hasMore)
        {
            if (string.IsNullOrWhiteSpace(versionId)) throw new HsrWarpProtocolException("five_star_list has_more=true 但缺少 version_id");
            if (string.IsNullOrWhiteSpace(nextMaxId) || nextMaxId == "0") throw new HsrWarpProtocolException("five_star_list has_more=true 但缺少有效 next_max_id");
            if (!string.IsNullOrEmpty(previousMaxId) && nextMaxId == previousMaxId) throw new HsrWarpProtocolException("five_star_list 游标未前进");
        }
        var rows = new List<HsrWarpFiveStar>();
        int? pity = null;
        var pityReturned = false;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i] is not JsonObject row) throw new HsrWarpProtocolException($"five_star_list[{i}] 格式无效");
            var count = TryInteger(row["gacha_count"]);
            if (count is null or < 0) throw new HsrWarpProtocolException($"five_star_list[{i}] gacha_count 无效");
            var itemNode = row["item"];
            if (itemNode is JsonObject)
            {
                var id = TryString(row["id"]);
                var uuid = TryString(row["uuid"]);
                if (string.IsNullOrWhiteSpace(id)) throw new HsrWarpProtocolException($"five_star_list[{i}] 缺少 id");
                if (string.IsNullOrWhiteSpace(uuid)) throw new HsrWarpProtocolException($"five_star_list[{i}] 缺少 uuid");
                bool? isUp = null;
                if (row["is_up"] is JsonNode upNode && upNode != null)
                    isUp = TryBool(upNode) ?? throw new HsrWarpProtocolException($"five_star_list[{i}] is_up 无效");
                rows.Add(new HsrWarpFiveStar
                {
                    Id = id,
                    Uuid = uuid,
                    GachaType = gachaType,
                    VersionId = versionId,
                    Item = ParseItem(itemNode, $"five_star_list[{i}].item."),
                    IsUp = isUp,
                    GachaCount = count.Value,
                });
            }
            else if (itemNode is null)
            {
                if (!pityReturned) { pity = count.Value; pityReturned = true; }
            }
            else
            {
                throw new HsrWarpProtocolException($"five_star_list[{i}].item 格式无效");
            }
        }
        if (hasMore && list.Count == 0) throw new HsrWarpProtocolException("five_star_list has_more=true 但本页为空");
        return new HsrWarpFiveStarPage
        {
            FiveStars = rows,
            Pity = pity,
            PityReturned = pityReturned,
            HasMore = hasMore,
            VersionId = versionId,
            NextMaxId = nextMaxId,
        };
    }

    private static string? TryString(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        try
        {
            if (value.TryGetValue<string>(out var text)) return text;
            if (value.TryGetValue<long>(out var integer)) return integer.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<int>(out var small)) return small.ToString(CultureInfo.InvariantCulture);
        }
        catch { }
        return null;
    }

    private static int? TryInteger(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        try
        {
            if (value.TryGetValue<int>(out var small)) return small;
            if (value.TryGetValue<long>(out var integer)) return integer is >= int.MinValue and <= int.MaxValue ? (int)integer : null;
            if (value.TryGetValue<string>(out var text) && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return parsed;
        }
        catch { }
        return null;
    }

    private static bool? TryBool(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        try
        {
            if (value.TryGetValue<bool>(out var flag)) return flag;
            if (value.TryGetValue<int>(out var integer)) return integer != 0;
            if (value.TryGetValue<long>(out var large)) return large != 0;
            if (value.TryGetValue<string>(out var text))
            {
                if (bool.TryParse(text, out var parsed)) return parsed;
                if (text == "1") return true;
                if (text == "0") return false;
            }
        }
        catch { }
        return null;
    }
}
