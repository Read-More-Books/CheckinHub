using System.Globalization;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>纯解析层：把方舟官网 / 终末地官方记录网页的响应转为本应用的原始抽卡事实，不接触凭据、不发请求。</summary>
public static class SklandGachaParser
{
    public const string CharacterPoolPrefix = "E_CharacterGachaPoolType_";
    public static readonly string[] EndfieldCharacterPoolTypes =
    {
        CharacterPoolPrefix + "Standard",
        CharacterPoolPrefix + "Special",
        CharacterPoolPrefix + "Beginner",
        CharacterPoolPrefix + "Joint",
        CharacterPoolPrefix + "Rerun",
    };

    public sealed class ArknightsCategory
    {
        public string Id { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
    }

    public sealed class ArknightsPage
    {
        public List<GachaRecord> Records { get; init; } = new();
        public bool HasMore { get; init; }
        public string RawLastTimestamp { get; init; } = string.Empty;
        public long RawLastPosition { get; init; }
    }

    public sealed class EndfieldPage
    {
        public List<GachaRecord> Records { get; init; } = new();
        public bool HasMore { get; init; }
        public string RawLastSequence { get; init; } = string.Empty;
    }

    /// <summary>确定只属于本协议的格式/业务错误；Client 将它转成可展示且不含响应原文的结果。</summary>
    public sealed class ProtocolException : Exception
    {
        public GachaFetchState State { get; }
        public ProtocolException(string message, GachaFetchState state = GachaFetchState.Error) : base(message) { State = state; }
    }

    public static List<ArknightsCategory> ParseArknightsCategories(JsonNode? root)
    {
        EnsureSuccess(root, "读取明日方舟寻访分类");
        if (root?["data"] is not JsonArray data)
            throw new ProtocolException("明日方舟官网返回的分类格式异常。");
        var result = new List<ArknightsCategory>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in data)
        {
            if (node is not JsonObject item) continue;
            var id = Str(item["id"]).Trim();
            var name = CleanName(Str(item["name"]));
            if (id.Length == 0 || name.Length == 0) continue;
            if (seen.Add(id)) result.Add(new ArknightsCategory { Id = id, Name = name });
        }
        return result;
    }

    public static ArknightsPage ParseArknightsHistory(JsonNode? root, string categoryId, string? categoryName = null, int categoryOrder = 0)
    {
        EnsureSuccess(root, "读取明日方舟寻访记录");
        if (root?["data"] is not JsonObject data || data["list"] is not JsonArray list || !TryBool(data["hasMore"], out var hasMore))
            throw new ProtocolException("明日方舟官网返回的寻访记录格式异常。");
        var records = new List<GachaRecord>();
        string rawLastTs = string.Empty;
        long rawLastPos = 0;
        foreach (var node in list)
        {
            if (node is not JsonObject item)
                throw new ProtocolException("明日方舟寻访记录中出现无法识别的条目。");
            // 分页边界永远取原始末项，即使某些字段异常也不从中间猜下一页。
            var gachaTs = Scalar(item["gachaTs"]).Trim();
            if (!long.TryParse(gachaTs, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) || ms <= 0
                || !TryLong(item["pos"], out var pos))
                throw new ProtocolException("明日方舟寻访记录缺少有效的时间或位置编号。");
            rawLastTs = gachaTs;
            rawLastPos = pos;
            var poolId = Str(item["poolId"]).Trim();
            var poolName = CleanName(Str(item["poolName"]));
            var charId = Str(item["charId"]).Trim();
            var charName = CleanName(Str(item["charName"]));
            if (poolId.Length == 0 || charId.Length == 0 || charName.Length == 0 || !TryInt(item["rarity"], out var rarity) || rarity < 1 || rarity > 6)
                throw new ProtocolException("明日方舟寻访记录缺少有效的干员或稀有度。");
            records.Add(new GachaRecord
            {
                // (gachaTs,pos) 是官方十连内每条记录的唯一身份，不用时间或干员名去重。
                Id = "ark:" + gachaTs + ":" + pos.ToString(CultureInfo.InvariantCulture),
                PoolType = poolId,
                PoolName = poolName.Length > 0 ? poolName : poolId,
                Name = charName,
                ItemType = "角色",
                Rank = rarity,
                Time = FormatChinaTime(ms),
                ResourceId = charId,
                OccurredAtMs = ms,
                Position = pos,
                Category = categoryId ?? string.Empty,
                CategoryName = CleanName(categoryName ?? string.Empty),
                CategoryOrder = categoryOrder,
            });
        }
        return new ArknightsPage { Records = records, HasMore = hasMore, RawLastTimestamp = rawLastTs, RawLastPosition = rawLastPos };
    }

    /// <summary>终末地角色/武器共用解析。weaponSide 只影响字段名和是否检查 isFree；过滤奖励事件不影响原始分页游标。</summary>
    public static EndfieldPage ParseEndfieldHistory(JsonNode? root, bool weaponSide, string requestedPoolType)
    {
        EnsureSuccess(root, weaponSide ? "读取终末地武器记录" : "读取终末地角色记录");
        if (root?["data"] is not JsonObject data || data["list"] is not JsonArray list || !TryBool(data["hasMore"], out var hasMore))
            throw new ProtocolException("终末地官方记录格式异常。");
        var records = new List<GachaRecord>();
        var rawLastSequence = string.Empty;
        foreach (var node in list)
        {
            if (node is not JsonObject item)
                throw new ProtocolException("终末地官方记录中出现无法识别的条目。");
            // 无论本条是否 draw，都记下原始末项 seqId 作为下一页游标。
            var rawSeq = Scalar(item["seqId"]).Trim();
            if (rawSeq.Length == 0)
                throw new ProtocolException("终末地官方记录缺少分页序号。");
            rawLastSequence = rawSeq;
            var kindNode = item["kind"];
            var kind = Scalar(kindNode).Trim();
            // 角色接口自始至终要求显式 draw；武器旧响应允许省略 kind，但赠礼等其它 kind 永远不是抽卡。
            var isDraw = weaponSide
                ? (kind.Length == 0 || string.Equals(kind, "draw", StringComparison.Ordinal))
                : string.Equals(kind, "draw", StringComparison.Ordinal);
            if (!isDraw) continue;

            var poolId = Str(item["poolId"]).Trim();
            var poolName = CleanName(Str(item["poolName"]));
            var itemId = Str(item[weaponSide ? "weaponId" : "charId"]).Trim();
            var itemName = CleanName(Str(item[weaponSide ? "weaponName" : "charName"]));
            var gachaTs = Scalar(item["gachaTs"]).Trim();
            if (poolId.Length == 0 || itemId.Length == 0 || itemName.Length == 0
                || !TryInt(item["rarity"], out var rarity) || rarity < 1 || rarity > 6
                || !long.TryParse(gachaTs, NumberStyles.None, CultureInfo.InvariantCulture, out var ms) || ms <= 0
                || !long.TryParse(rawSeq, NumberStyles.None, CultureInfo.InvariantCulture, out var seq) || seq <= 0)
                throw new ProtocolException("终末地抽卡记录缺少有效的物品、时间或序号。");
            int? version = null;
            var verNode = item["poolVersion"];
            if (verNode != null && !string.IsNullOrWhiteSpace(Scalar(verNode)))
            {
                if (!TryInt(verNode, out var parsedVersion) || parsedVersion < 0)
                    throw new ProtocolException("终末地卡池期次格式异常。");
                version = parsedVersion;
            }
            var officialCategory = EndfieldOfficialCategory(weaponSide ? "weapon" : requestedPoolType, poolId, weaponSide ? "武器" : "角色");
            records.Add(new GachaRecord
            {
                Id = (weaponSide ? "ef:w:" : "ef:c:") + gachaTs + ":" + rawSeq,
                PoolType = poolId,
                PoolName = poolName.Length > 0 ? poolName : poolId,
                Name = itemName,
                ItemType = weaponSide ? "武器" : "角色",
                Rank = rarity,
                Time = FormatChinaTime(ms),
                ResourceId = itemId,
                OccurredAtMs = ms,
                Position = seq,
                PoolVersion = version,
                IsFree = !weaponSide && IsTrue(item["isFree"]),
                Category = officialCategory.Key,
                CategoryName = officialCategory.Name,
                CategoryOrder = officialCategory.Order,
            });
        }
        return new EndfieldPage { Records = records, HasMore = hasMore, RawLastSequence = rawLastSequence };
    }

    /// <summary>终末地：官方 pool_type 枚举对应官方分类名；武器渠道再区分武库申领与重构申领。</summary>
    /// <remarks>优先使用官方返回/保存的 pool_type；老档案仅存池 ID 时按已知前缀回退，未知枚举不冒充任何已知官方池。</remarks>
    public static (string Key, string Name, int Order) EndfieldOfficialCategory(string? rawCategory, string? poolId, string? itemType = null)
    {
        var raw = (rawCategory ?? string.Empty).Trim();
        var pid = (poolId ?? string.Empty).Trim().ToLowerInvariant();
        var weapon = raw is "weapon" or "rerun_weapon" || (itemType ?? string.Empty).Contains("武器", StringComparison.Ordinal)
            || pid.StartsWith("weapon", StringComparison.Ordinal) || pid.StartsWith("wepon", StringComparison.Ordinal)
            || pid.StartsWith("rerun_wpn_", StringComparison.Ordinal);
        if (weapon)
            return raw == "rerun_weapon" || pid.StartsWith("rerun_wpn_", StringComparison.Ordinal) || pid.StartsWith("rerun", StringComparison.Ordinal)
                ? ("rerun_weapon", "重构申领", 40) : ("weapon", "武库申领", 30);
        if (raw == "E_CharacterGachaPoolType_Rerun" || pid.StartsWith("rerun_chr_", StringComparison.Ordinal)) return ("rerun", "重构寻访", 20);
        if (raw == "E_CharacterGachaPoolType_Special" || pid.StartsWith("special", StringComparison.Ordinal)) return ("special", "特许寻访", 10);
        if (raw == "E_CharacterGachaPoolType_Joint" || pid.StartsWith("joint", StringComparison.Ordinal)) return ("joint", "辉光庆典", 50);
        if (raw == "E_CharacterGachaPoolType_Beginner" || pid.StartsWith("beginner", StringComparison.Ordinal)) return ("beginner", "启程寻访", 70);
        if (raw == "E_CharacterGachaPoolType_Standard" || pid.StartsWith("standard", StringComparison.Ordinal)) return ("standard", "基础寻访", 60);
        return ("other", "其他寻访", 90);
    }

    public static long ParseSequence(string? raw)
        => long.TryParse((raw ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : -1;

    public static string FormatChinaTime(long milliseconds)
        => DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    private static void EnsureSuccess(JsonNode? root, string what)
    {
        if (root is not JsonObject obj)
            throw new ProtocolException(what + "失败：官方返回格式异常。");
        var code = Scalar(obj["code"]).Trim();
        var status = Scalar(obj["status"]).Trim();
        if (code.Length > 0 && code != "0" || status.Length > 0 && status != "0")
        {
            var message = CleanError(Str(obj["message"]));
            if (message.Length == 0) message = CleanError(Str(obj["msg"]));
            if (code is "10000" or "10001" or "10002" or "401" or "403" || status is "401" or "403")
                throw new ProtocolException("森空岛登录授权已过期或无权读取寻访记录，请到账号页重新登录后再试。", GachaFetchState.AuthKeyExpired);
            throw new ProtocolException(what + "失败" + (message.Length > 0 ? "：" + message : "，请稍后重试。"));
        }
        if (!obj.ContainsKey("data") || obj["data"] == null)
            throw new ProtocolException(what + "失败：官方响应缺少记录数据。");
    }

    private static string Scalar(JsonNode? node)
    {
        if (node is not JsonValue value) return string.Empty;
        if (value.TryGetValue<string>(out var s)) return s ?? string.Empty;
        if (value.TryGetValue<bool>(out var b)) return b ? "true" : "false";
        if (value.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Abs(d - Math.Round(d)) < 1e-9) return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<decimal>(out var m)) return m.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<System.Text.Json.JsonElement>(out var element)) return element.ValueKind == System.Text.Json.JsonValueKind.String ? element.GetString() ?? string.Empty : element.ToString();
        return string.Empty;
    }

    private static string Str(JsonNode? node) => Scalar(node);

    private static string CleanName(string value)
        => string.Join(" ", (value ?? string.Empty).Replace("\n", " ").Replace("\r", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static string CleanError(string value)
    {
        var clean = CleanName(value);
        return clean.Length <= 120 ? clean : clean[..120];
    }

    private static bool TryBool(JsonNode? node, out bool value)
    {
        value = false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) { value = b; return true; }
            if (v.TryGetValue<string>(out var s) && bool.TryParse(s, out var parsed)) { value = parsed; return true; }
        }
        return false;
    }

    private static bool IsTrue(JsonNode? node) => TryBool(node, out var value) && value;

    private static bool TryInt(JsonNode? node, out int value)
    {
        value = 0;
        var raw = Scalar(node).Trim();
        return int.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    private static bool TryLong(JsonNode? node, out long value)
    {
        value = 0;
        var raw = Scalar(node).Trim();
        return long.TryParse(raw, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }
}