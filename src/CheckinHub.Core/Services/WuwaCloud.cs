using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>
/// 鸣潮云工具页的公开契约（不是凭据）：入口、允许捕获的官方记录页主机、官方查询接口与查询间隔。
/// 前三个运行时值与 2026-12-22 匿名读取到的云工具公开前端一致；查询协议与官方 gacha 1.0.0 前端一致。
/// 页面改版后只需改这里（Android 的 DOM 选择器另集中在 Assets/wuwa-cloud-page-config.json）。
/// </summary>
public sealed class WuwaCloudEndpointConfig
{
    public string EntryUrl { get; init; } = "https://mc.kurogames.com/cloud/index.html#/tools";

    public IReadOnlyList<string> CaptureHosts { get; init; } = new[]
    {
        "aki-gm-resources.aki-game.com",
        "aki-gm-resources.aki-game2.com",
        "aki-gm-resources-oversea.aki-game.net",
        "aki-gm-resources-oversea.aki-game2.net",
    };

    public string CapturePathPrefix { get; init; } = "/aki/gacha";

    public string ChinaApiUrl { get; init; } = "https://gmserver-api.aki-game2.com/gacha/record/query";

    public string GlobalApiUrl { get; init; } = "https://gmserver-api.aki-game2.net/gacha/record/query";

    /// <summary>官方云工具当前为所有卡池下发的 resources_id；手动分享链未带该字段时使用。不是 Cookie 或账号密钥。</summary>
    public string OfficialCardPoolResourceId { get; init; } = "5c13a63f85465e9fcc0f24d6efb15083";

    /// <summary>
    /// 官方前端一次返回该卡池当前可见的全部记录，没有 page/size 参数；以卡池为单位顺序查询并留间隔。
    /// 官方页面按用户选择的单个卡池按需请求，本应用一次读全部 13 池，因此把间隔放宽到 1.2 秒，
    /// 降低短时间连发被网关以 403 拒绝的概率（测试可注入更短间隔）。
    /// </summary>
    public int PoolSpacingMs { get; init; } = 1200;
}

public static class WuwaCloudDefaults
{
    public static readonly WuwaCloudEndpointConfig Current = new();
}

/// <summary>只存在于内存的已捕获授权。ToString 明确不带出任何字段，避免异常消息或日志意外泄漏。</summary>
public sealed class WuwaCloudCapture
{
    public string PlayerId { get; init; } = string.Empty;
    public string ServerId { get; init; } = string.Empty;
    public string RecordId { get; init; } = string.Empty;
    public string ResourcesId { get; init; } = string.Empty;
    public string LanguageCode { get; init; } = "zh-Hans";
    public string Area { get; init; } = "cn";
    public bool Overseas => string.Equals(Area, "global", StringComparison.OrdinalIgnoreCase);

    public GachaLinkInfo ToLinkInfo() => new()
    {
        GameKey = "wuwa",
        AuthKind = "wuwa",
        PlayerId = PlayerId,
        ServerId = ServerId,
        RecordId = RecordId,
        ResourcesId = ResourcesId,
        Lang = LanguageCode,
        Overseas = Overseas,
    };

    public override string ToString() => "WuwaCloudCapture(redacted)";
}

/// <summary>
/// 从 WebView 的只读请求监听中识别官方唤取记录页。只认 HTTPS、允许列表中的精确官方主机、
/// /aki/gacha 路径与四个必要 query 字段；绝不把相似主机、任意自定义 scheme 或只含 # 小程序的文本当作授权。
/// </summary>
public static class WuwaCloudCapturePolicy
{
    private static readonly Regex Digits = new(@"^\d{5,20}$", RegexOptions.Compiled);
    private static readonly Regex Record = new(@"^[A-Za-z0-9_-]{16,256}$", RegexOptions.Compiled);
    private static readonly Regex Resource = new(@"^[A-Za-z0-9_-]{8,128}$", RegexOptions.Compiled);
    private static readonly Regex Server = new(@"^[A-Za-z0-9_-]{16,128}$", RegexOptions.Compiled);
    private static readonly Regex Language = new(@"^[A-Za-z]{2,3}(?:-[A-Za-z0-9]{2,8}){0,3}$", RegexOptions.Compiled);

    public static bool TryCapture(Uri? uri, out WuwaCloudCapture capture, WuwaCloudEndpointConfig? config = null)
    {
        config ??= WuwaCloudDefaults.Current;
        capture = null!;
        if (uri == null || !uri.IsAbsoluteUri || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            return false;
        var host = uri.Host.TrimEnd('.').ToLowerInvariant();
        if (!config.CaptureHosts.Any(h => string.Equals(h, host, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (uri.AbsolutePath.Length == 0 || !uri.AbsolutePath.StartsWith(config.CapturePathPrefix, StringComparison.Ordinal))
            return false;
        // /aki/gacha 后必须是路径边界，不能是 /aki/gacha-evil 之类的前缀混淆。
        if (uri.AbsolutePath.Length > config.CapturePathPrefix.Length &&
            uri.AbsolutePath[config.CapturePathPrefix.Length] != '/')
            return false;

        var pairs = ParseQuery(uri.Query);
        if (!TrySingle(pairs, "player_id", out var playerId) || !Digits.IsMatch(playerId)) return false;
        if (!TrySingle(pairs, "svr_id", out var serverId) || !Server.IsMatch(serverId)) return false;
        if (!TrySingle(pairs, "record_id", out var recordId) || !Record.IsMatch(recordId)) return false;
        if (!TrySingle(pairs, "resources_id", out var resourcesId) || !Resource.IsMatch(resourcesId)) return false;
        var language = pairs.TryGetValue("lang", out var rawLang) && rawLang.Count == 1 && Language.IsMatch(rawLang[0])
            ? rawLang[0] : "zh-Hans";
        var area = pairs.TryGetValue("svr_area", out var rawArea) && rawArea.Count == 1 && rawArea[0] is "global"
            ? "global" : "cn";
        if (host.Contains("oversea", StringComparison.OrdinalIgnoreCase) && !pairs.ContainsKey("svr_area")) area = "global";
        capture = new WuwaCloudCapture
        {
            PlayerId = playerId, ServerId = serverId, RecordId = recordId, ResourcesId = resourcesId,
            LanguageCode = language, Area = area,
        };
        return true;
    }

    public static bool TryCapture(string? url, out WuwaCloudCapture capture, WuwaCloudEndpointConfig? config = null)
    {
        capture = null!;
        return !string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri) && TryCapture(uri, out capture, config);
    }

    /// <summary>脱敏日志辅助：只留主机名与字段名，不含任何 query 的值或 path 后的授权片段。</summary>
    public static string DescribeRedacted(Uri? uri)
    {
        if (uri == null || !uri.IsAbsoluteUri) return "[invalid-url]";
        var names = ParseQuery(uri.Query).Keys.OrderBy(k => k, StringComparer.Ordinal);
        return uri.Scheme + "://" + uri.Host + uri.AbsolutePath + " [" + string.Join(",", names) + "]";
    }

    private static Dictionary<string, List<string>> ParseQuery(string query)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(query)) return result;
        foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var at = part.IndexOf('=');
            var key = Uri.UnescapeDataString((at >= 0 ? part[..at] : part).Replace('+', ' ')).Trim();
            var value = Uri.UnescapeDataString((at >= 0 ? part[(at + 1)..] : string.Empty).Replace('+', ' ')).Trim();
            if (key.Length == 0) continue;
            if (!result.TryGetValue(key, out var list)) result[key] = list = new List<string>();
            list.Add(value);
        }
        return result;
    }

    private static bool TrySingle(Dictionary<string, List<string>> pairs, string key, out string value)
    {
        value = string.Empty;
        if (!pairs.TryGetValue(key, out var list) || list.Count != 1) return false;
        value = list[0];
        return value.Length > 0;
    }
}

/// <summary>官方唤取 JSON 到本应用 GachaRecord 的纯映射；不含任何网络/凭据行为，便于离线回归。</summary>
public static class WuwaGachaProtocol
{
    public static bool IsSuccess(int code, string? message)
        => code == 0 || code == 200 || string.Equals(message, "成功", StringComparison.Ordinal);

    /// <summary>
    /// 与官方 gacha 页面当前请求体逐字段对应；不发送未经证实的 page/size。
    /// 官方页面与公开可用的开源实现（Hub-yys/WutheringWavesHelper、fenlyin0420/wuthering-waves-gacha-record）
    /// 都把同一组参数同时放进查询串和 JSON body；本方法保留 6 个字段的 body 形式。
    /// </summary>
    public static string BuildQueryJson(GachaLinkInfo link, string poolType, WuwaCloudEndpointConfig? config = null)
    {
        config ??= WuwaCloudDefaults.Current;
        var fields = QueryFields(link, poolType, config);
        return JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["playerId"] = fields["playerId"],
            ["cardPoolId"] = fields["cardPoolId"],
            ["cardPoolType"] = int.Parse(poolType, System.Globalization.CultureInfo.InvariantCulture),
            ["serverId"] = fields["serverId"],
            ["languageCode"] = fields["languageCode"],
            ["recordId"] = fields["recordId"],
        });
    }

    /// <summary>
    /// 查询串使用接口参数名（playerId/serverId/recordId/cardPoolId/cardPoolType/languageCode），不是分享链接里的原名。
    /// 只进本次 HTTPS 请求 URL，不写入日志或本机文件；诊断层只保留白名单里的 cardPoolType。
    /// </summary>
    public static string BuildQueryString(GachaLinkInfo link, string poolType, WuwaCloudEndpointConfig? config = null)
    {
        config ??= WuwaCloudDefaults.Current;
        var fields = QueryFields(link, poolType, config);
        return "playerId=" + Uri.EscapeDataString(fields["playerId"])
            + "&serverId=" + Uri.EscapeDataString(fields["serverId"])
            + "&recordId=" + Uri.EscapeDataString(fields["recordId"])
            + "&cardPoolId=" + Uri.EscapeDataString(fields["cardPoolId"])
            + "&cardPoolType=" + Uri.EscapeDataString(poolType)
            + "&languageCode=" + Uri.EscapeDataString(fields["languageCode"]);
    }

    private static Dictionary<string, string> QueryFields(GachaLinkInfo link, string poolType, WuwaCloudEndpointConfig config)
    {
        var cardPoolId = string.IsNullOrWhiteSpace(link.ResourcesId) ? config.OfficialCardPoolResourceId : link.ResourcesId;
        var language = string.IsNullOrWhiteSpace(link.Lang) || link.Lang == "zh-cn" ? "zh-Hans" : link.Lang;
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["playerId"] = link.PlayerId ?? string.Empty,
            ["cardPoolId"] = cardPoolId ?? string.Empty,
            ["serverId"] = link.ServerId ?? string.Empty,
            ["recordId"] = link.RecordId ?? string.Empty,
            ["languageCode"] = language ?? "zh-Hans",
        };
    }

    /// <summary>
    /// 官方记录接口的 cardPoolType：公开可核验的 1–13 已知类型，加上 14–20 的新增池探测。
    /// 探测只读、顺序、带间隔；旧版本只请求 1–13，导致新池（如常驻自选/忆旅等）有记录也读不到。
    /// </summary>
    public static readonly int[] ProbePoolTypes = Enumerable.Range(1, 20).ToArray();

    public static List<GachaRecord> MapRows(JsonArray? rows, string poolType, string uid)
    {
        var records = new List<GachaRecord>();
        if (rows == null) return records;
        foreach (var row in rows)
        {
            if (row is not JsonObject item) continue;
            var quality = ReadInt(item["qualityLevel"]);
            var name = ReadString(item["name"]);
            var time = ReadString(item["time"]);
            if (quality <= 0 || name.Length == 0 || time.Length == 0) continue;
            records.Add(new GachaRecord
            {
                Id = string.Empty,
                PoolType = poolType,
                Name = name,
                ItemType = ReadString(item["resourceType"]),
                Rank = quality,
                Time = time,
                ResourceId = ReadString(item["resourceId"]),
                Uid = uid,
            });
        }
        return records;
    }

    private static string ReadString(JsonNode? node)
    {
        if (node is not JsonValue value) return string.Empty;
        if (value.TryGetValue<string>(out var text)) return text.Trim();
        if (value.TryGetValue<int>(out var number)) return number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (value.TryGetValue<long>(out var big)) return big.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return string.Empty;
    }

    private static int ReadInt(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        if (value.TryGetValue<int>(out var number)) return number;
        if (value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed)) return parsed;
        return 0;
    }
}

public sealed class WuwaPoolPreview
{
    public string PoolType { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public int IncomingCount { get; init; }
    public int AddedCount { get; init; }
    public int SkippedCount { get; init; }
    public string LatestTime { get; init; } = string.Empty;
}

/// <summary>拉取完成但尚未写入的预览。只包含普通抽卡记录与统计，不含捕获 URL/record_id/会话。</summary>
public sealed class WuwaSyncPreview
{
    public GachaFetchState State { get; init; } = GachaFetchState.Error;
    public string Message { get; init; } = string.Empty;
    public string GameKey { get; init; } = "wuwa";
    public string Uid { get; init; } = string.Empty;
    public IReadOnlyList<GachaRecord> Records { get; init; } = Array.Empty<GachaRecord>();
    public int AddedCount { get; init; }
    public int SkippedCount { get; init; }
    public IReadOnlyList<WuwaPoolPreview> Pools { get; init; } = Array.Empty<WuwaPoolPreview>();
    public bool IsReady => State == GachaFetchState.Ok && Records.Count > 0 && !string.IsNullOrWhiteSpace(Uid);
}

/// <summary>鸣潮记录的无损增量规则：本机已有分组计数保留，新批次只补足比旧批次多出的份数。</summary>
public static class WuwaGachaMerger
{
    public static string KeyOf(GachaRecord r)
        => $"{r.PoolType}|{r.Time}|{r.ResourceId}|{r.Name}|{r.ItemType}|{r.Rank}";

    public static WuwaSyncPreview Preview(GachaFetchState state, string message, string uid, IReadOnlyList<GachaRecord> incoming, GachaStoredData? existing)
    {
        if (state != GachaFetchState.Ok || incoming.Count == 0)
            return new WuwaSyncPreview { State = incoming.Count == 0 && state == GachaFetchState.Ok ? GachaFetchState.Empty : state, Message = message, Uid = uid };
        var old = (existing?.Records ?? new List<GachaRecord>()).GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var now = incoming.GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var added = now.Sum(kv => Math.Max(0, kv.Value - old.GetValueOrDefault(kv.Key)));
        var rule = GachaGameCatalog.Get("wuwa")!;
        var pools = new List<WuwaPoolPreview>();
        // 已知 13 池固定列出；14–20 探测到的新池只在确有记录时追加，使用官方类型码标注为未收录。
        var poolRules = rule.Pools.Select(p => (p.PoolType, p.Label)).ToList();
        foreach (var extra in incoming.Select(r => r.PoolType).Distinct(StringComparer.Ordinal))
        {
            if (!poolRules.Any(p => p.PoolType == extra))
                poolRules.Add((extra, GachaGameCatalog.PoolLabel("wuwa", extra)));
        }
        foreach (var pool in poolRules)
        {
            var incomingPool = incoming.Where(r => r.PoolType == pool.PoolType).ToList();
            var incomingKeys = incomingPool.GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var addedPool = incomingKeys.Sum(kv => Math.Max(0, kv.Value - old.GetValueOrDefault(kv.Key)));
            var existingPool = existing?.Records?.Where(r => r.PoolType == pool.PoolType) ?? Enumerable.Empty<GachaRecord>();
            var latest = incomingPool.Concat(existingPool)
                .Select(r => r.Time).Where(t => !string.IsNullOrWhiteSpace(t))
                .OrderByDescending(t => t, StringComparer.Ordinal).FirstOrDefault() ?? string.Empty;
            pools.Add(new WuwaPoolPreview
            {
                PoolType = pool.PoolType, Label = pool.Label, IncomingCount = incomingPool.Count,
                AddedCount = addedPool, SkippedCount = incomingPool.Count - addedPool, LatestTime = latest,
            });
        }
        return new WuwaSyncPreview
        {
            State = GachaFetchState.Ok, Message = message, Uid = uid, Records = incoming.ToList(),
            AddedCount = added, SkippedCount = incoming.Count - added, Pools = pools,
        };
    }
}
