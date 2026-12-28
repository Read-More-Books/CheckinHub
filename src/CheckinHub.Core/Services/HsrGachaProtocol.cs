using System.Globalization;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>星铁官方跃迁接口的固定入口。测试可替换为本机回环地址；生产只使用米哈游官方 HTTPS 主机。</summary>
public sealed class HsrGachaEndpointConfig
{
    public const string OfficialChinaBaseUrl = "https://public-operation-hkrpg.mihoyo.com";
    public const string OfficialOverseasBaseUrl = "https://public-operation-hkrpg-sg.hoyoverse.com";
    // 官方页面只在用户查看单个卡池时按需请求；自动补齐六个池需要更保守的节奏。测试可显式注入更短间隔。
    public const int DefaultPageSpacingMs = 1000;
    public const int DefaultPoolSpacingMs = 1500;

    public string ChinaBaseUrl { get; init; } = OfficialChinaBaseUrl;
    public string OverseasBaseUrl { get; init; } = OfficialOverseasBaseUrl;
    public int PageSpacingMs { get; init; } = DefaultPageSpacingMs;
    public int PoolSpacingMs { get; init; } = DefaultPoolSpacingMs;
}

public enum HsrPageParseStatus
{
    Ok,
    Empty,
    Malformed,
}

public sealed class HsrPageParseResult
{
    public HsrPageParseStatus Status { get; init; }
    public string Error { get; init; } = string.Empty;
    public string Region { get; init; } = string.Empty;
    public string Uid { get; init; } = string.Empty;
    public string LastId { get; init; } = string.Empty;
    public bool HitExisting { get; init; }
    public List<GachaRecord> Records { get; init; } = new();
}

/// <summary>
/// 崩铁跃迁专用协议（不是原神/绝区零的泛型拷贝）：
/// 普通池与联动池使用不同官方入口；分页、校验和去重边界都在这里独立处理。
/// 未获得有效授权时不会用空列表冒充同步成功。
/// </summary>
public static class HsrGachaProtocol
{
    public const string RegularApiSuffix = "/common/hkrpg_gacha_record/api/getGachaLog";
    public const string CollaborationApiSuffix = "/common/hkrpg_gacha_record/api/getLdGachaLog";

    /// <summary>官方把角色联动（21）和光锥联动（22）放在独立 link 接口；普通接口会返回空列表。</summary>
    public static bool IsCollaborationPool(string? poolType) => poolType is "21" or "22";

    public static string ApiSuffix(string poolType)
        => IsCollaborationPool(poolType) ? CollaborationApiSuffix : RegularApiSuffix;

    /// <summary>只由固定的官方/回环基址、目标池和已清理的授权参数组成，不接受从用户输入拼出来的主机。</summary>
    public static string BuildPageUrl(
        HsrGachaEndpointConfig config, bool overseas, GachaLinkInfo link,
        string poolType, int page, int size, string endId)
    {
        var root = (overseas ? config.OverseasBaseUrl : config.ChinaBaseUrl).TrimEnd('/');
        var query = string.Join("&", link.Query
            .Where(kv => kv.Key is not ("page" or "size" or "gacha_type" or "end_id"))
            .Select(kv => kv.Key + "=" + kv.Value));
        return $"{root}{ApiSuffix(poolType)}?{query}&gacha_type={Uri.EscapeDataString(poolType)}&page={page}&size={size}&end_id={Uri.EscapeDataString(endId)}";
    }

    /// <summary>
    /// 严格解析一页：retcode 必须为 0，data.list 必须是数组；每条记录的 ID/池号/UID/稀有度/时间都要自洽。
    /// 只要有一条坏记录，整页不接收，避免把截断页当成完整记录。合法空数组是 Empty，不是 Ok/Error。
    /// </summary>
    public static HsrPageParseResult ParsePage(
        JsonNode? root, string requestedPool, string? expectedUid, string cursor, IReadOnlySet<string>? existingIds = null)
    {
        if (root is not JsonObject obj || !TryInteger(obj["retcode"], out var retcode) || retcode != 0)
            return Malformed("官方接口返回了无法识别的应答");
        if (obj["data"] is not JsonObject data || data["list"] is not JsonArray list)
            return Malformed("官方接口没有返回可识别的记录列表");

        if (!TryCursor(cursor, out var previous))
            return Malformed("分页游标无效");
        var region = data["region"] is JsonValue && TryScalar(data["region"], out var regionText) ? regionText : string.Empty;
        var rows = new List<GachaRecord>();
        var lastId = string.Empty;
        var uid = string.Empty;
        string? hitUid = null;
        var hitExisting = false;
        for (var index = 0; index < list.Count; index++)
        {
            if (list[index] is not JsonObject row)
                return Malformed($"第 {index + 1} 条记录格式无效");
            if (!TryScalar(row["id"], out var id) || !IsDigits(id) || id.Length > 19 || !ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var numericId) || numericId == 0)
                return Malformed($"第 {index + 1} 条记录 ID 无效");
            // 官方按新到旧返回；必须严格递减，反复出现同一游标或乱序都视为不完整应答。
            if (numericId >= previous)
                return Malformed($"第 {index + 1} 条记录顺序异常");
            if (!TryScalar(row["gacha_type"], out var rawPool) || rawPool.Length == 0)
                return Malformed($"第 {index + 1} 条记录缺少卡池类型");
            if (!IsDigits(rawPool, 1, 2) || rawPool != requestedPool)
                return Malformed($"第 {index + 1} 条记录不属于正在读取的卡池");
            if (!TryScalar(row["uid"], out var rowUid) || !IsDigits(rowUid, 5, 20))
                return Malformed($"第 {index + 1} 条记录缺少有效 UID");
            if (hitUid != null && rowUid != hitUid)
                return Malformed("同一页记录混入了不同账号");
            if (!string.IsNullOrEmpty(expectedUid) && rowUid != expectedUid)
                return Malformed("记录账号与本次读取的账号不一致");
            if (!TryScalar(row["rank_type"], out var rawRank) || !IsDigits(rawRank, 1, 1) || !int.TryParse(rawRank, NumberStyles.None, CultureInfo.InvariantCulture, out var rank) || rank is < 3 or > 5)
                return Malformed($"第 {index + 1} 条记录稀有度无效");
            if (!TryScalar(row["name"], out var name) || string.IsNullOrWhiteSpace(name))
                return Malformed($"第 {index + 1} 条记录缺少名称");
            if (!TryScalar(row["item_type"], out var itemType) || string.IsNullOrWhiteSpace(itemType))
                return Malformed($"第 {index + 1} 条记录缺少物品类型");
            if (!TryScalar(row["time"], out var time) || !DateTime.TryParseExact(time, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                return Malformed($"第 {index + 1} 条记录时间无效");
            if (!TryScalar(row["item_id"], out var itemId) || itemId.Length == 0)
                return Malformed($"第 {index + 1} 条记录缺少物品 ID");
            hitUid ??= rowUid;
            uid = rowUid;
            previous = numericId;
            lastId = id;
            if (existingIds != null && existingIds.Contains(id)) hitExisting = true;
            rows.Add(new GachaRecord
            {
                Id = id,
                PoolType = requestedPool,
                Name = name,
                ItemType = itemType,
                Rank = rank,
                Time = time,
                ResourceId = itemId,
                Uid = rowUid,
            });
        }
        return new HsrPageParseResult
        {
            Status = rows.Count == 0 ? HsrPageParseStatus.Empty : HsrPageParseStatus.Ok,
            Records = rows,
            LastId = lastId,
            Uid = uid,
            Region = region,
            HitExisting = hitExisting,
        };
    }

    private static HsrPageParseResult Malformed(string error)
        => new() { Status = HsrPageParseStatus.Malformed, Error = error };

    private static bool TryCursor(string? cursor, out ulong value)
    {
        value = 0;
        if (cursor == "0") { value = ulong.MaxValue; return true; }
        return !string.IsNullOrEmpty(cursor) && cursor.Length <= 19 && IsDigits(cursor)
            && ulong.TryParse(cursor, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
    }

    private static bool IsDigits(string? value, int min = 1, int max = 30)
        => !string.IsNullOrEmpty(value) && value.Length >= min && value.Length <= max && value.All(char.IsAsciiDigit);

    private static bool TryInteger(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue scalar) return false;
        if (scalar.TryGetValue<int>(out value)) return true;
        if (scalar.TryGetValue<long>(out var large) && large is >= int.MinValue and <= int.MaxValue) { value = (int)large; return true; }
        return false;
    }

    private static bool TryScalar(JsonNode? node, out string value)
    {
        value = string.Empty;
        if (node is not JsonValue scalar) return false;
        if (scalar.TryGetValue<string>(out var text) && text != null) { value = text; return true; }
        if (scalar.TryGetValue<long>(out var integer)) { value = integer.ToString(CultureInfo.InvariantCulture); return true; }
        return false;
    }
}
