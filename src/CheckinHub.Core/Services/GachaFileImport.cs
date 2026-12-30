using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>一个文件内某游戏某 UID 的已校验导入集合。仅原神/星铁/绝区零的标准 UIGF v4.x 与 SRGF v1.0。</summary>
public sealed class GachaImportSet
{
    public string GameKey { get; init; } = string.Empty;
    public string Uid { get; init; } = string.Empty;
    public List<GachaRecord> Records { get; init; } = new();
}

public sealed class GachaFileParseResult
{
    public bool Ok { get; init; }
    public string Format { get; init; } = string.Empty;
    public string Error { get; init; } = string.Empty;
    public List<GachaImportSet> Sets { get; init; } = new();
    public int SkippedRecords { get; set; }
}

/// <summary>
/// 离线迁移其他开源抽卡工具的备份：不联网、不执行文件内的任何路径/URL、只读取白名单字段。
/// UIGF v4.x: info + hk4e/hkrpg/nap[]，每项 {uid,timezone,lang,list[]}。SRGF v1.0: info.srgf_version + list[]（星铁）。
/// 不把旧版 UIGF v2/v3 或鸣潮私有格式猜成标准；不支持就明确报错，不写半份坏数据。
/// </summary>
public static class GachaFileImport
{
    public const int MaxFileBytes = 32 * 1024 * 1024;

    public static GachaFileParseResult Parse(string? json)
    {
        var result = new GachaFileParseResult();
        if (string.IsNullOrWhiteSpace(json))
            return Fail("文件是空的。");
        JsonNode? rootNode;
        try { rootNode = JsonNode.Parse(json.TrimStart('\uFEFF')); }
        catch (JsonException) { return Fail("这不是有效的 JSON 备份文件，可能选错了文件或内容损坏。"); }
        if (rootNode is not JsonObject root) return Fail("无法识别的抽卡记录备份：根节点应为 UIGF/SRGF JSON 对象。");
        if (string.Equals(Scalar(root["format"]).Trim(), GachaArchiveFormat.FormatName, StringComparison.Ordinal))
            return ParseArchive(root);
        var info = root["info"] as JsonObject;
        var isSrgf = false;
        var sv = string.Empty;
        if (info?["srgf_version"] is JsonValue sr && sr.TryGetValue<string>(out var parsedSv))
        {
            sv = parsedSv ?? string.Empty;
            isSrgf = !string.IsNullOrWhiteSpace(sv);
        }
        var sets = new List<GachaImportSet>();
        var skipped = 0;
        if (isSrgf)
        {
            var uid = CleanUid(Scalar(info?["uid"]));
            if (!ValidUid(uid)) return Fail("SRGF 文件缺少有效的 info.uid。");
            var records = ParseList(root["list"], "hsr", ref skipped);
            if (records.Count > 0) sets.Add(new GachaImportSet { GameKey = "hsr", Uid = uid, Records = records });
            return Finish(sets, skipped, "SRGF " + sv.Trim(), skipped > 0 && sets.Count == 0 ? "SRGF 文件里没有格式合规的抽卡条目。" : string.Empty);
        }

        var version = Scalar(info?["version"]);
        var hasV4 = root.ContainsKey("hk4e") || root.ContainsKey("hkrpg") || root.ContainsKey("nap");
        if (!hasV4)
        {
            var legacy = info?["uigf_version"] != null || !string.IsNullOrWhiteSpace(version);
            return Fail(legacy
                ? "这是旧版 UIGF 单游戏格式，当前只直接支持 UIGF v4.x 多游戏备份和 SRGF v1.0。请用原导出工具或 Snap Hutao / HoYo.Gacha 等重新导出 UIGF v4 后再导入。"
                : "没有找到 UIGF v4 的 hk4e / hkrpg / nap 分区或 SRGF v1.0 标记，无法确认这是标准抽卡备份。");
        }

        foreach (var (section, gameKey) in new[] { ("hk4e", "genshin"), ("hkrpg", "hsr"), ("nap", "zzz") })
        {
            if (!root.TryGetPropertyValue(section, out var sectionNode) || sectionNode == null) continue;
            if (sectionNode is not JsonArray accounts) { skipped++; continue; }
            foreach (var accountNode in accounts)
            {
                if (accountNode is not JsonObject account) { skipped++; continue; }
                var uid = CleanUid(Scalar(account["uid"]));
                if (!ValidUid(uid)) { skipped++; continue; }
                var records = ParseList(account["list"], gameKey, ref skipped);
                if (records.Count > 0)
                    sets.Add(new GachaImportSet { GameKey = gameKey, Uid = uid, Records = records });
            }
        }
        return Finish(sets, skipped, string.IsNullOrWhiteSpace(version) ? "UIGF v4" : "UIGF " + version.Trim(), skipped > 0 && sets.Count == 0 ? "UIGF 文件里没有格式合规的抽卡条目。" : string.Empty);
    }

    /// <summary>仅接受本应用导出的 checkinhub-gacha-archive；不是 UIGF 扩展，不把鸣潮私有 JSON 冒充标准。</summary>
    private static GachaFileParseResult ParseArchive(JsonObject root)
    {
        var schema = Scalar(root["schema"]).Trim();
        if (schema != GachaArchiveFormat.SchemaVersion.ToString(CultureInfo.InvariantCulture))
            return Fail("这不是受支持的 CheckinHub 抽卡档案版本；请使用当前应用重新导出备份。");
        if (root["sets"] is not JsonArray setsNode)
            return Fail("CheckinHub 抽卡档案缺少 sets 记录集合。");
        var sets = new List<GachaImportSet>();
        var skipped = 0;
        foreach (var setNode in setsNode)
        {
            if (setNode is not JsonObject set) { skipped++; continue; }
            var gameKey = Scalar(set["gameKey"]).Trim();
            var rule = GachaGameCatalog.Get(gameKey);
            var uid = CleanUid(Scalar(set["uid"]));
            if (rule == null || !ValidUid(uid) || set["records"] is not JsonArray items) { skipped++; continue; }
            var records = new List<GachaRecord>();
            foreach (var recordNode in items)
            {
                if (recordNode is not JsonObject record) { skipped++; continue; }
                var id = Scalar(record["id"]).Trim();
                var time = Scalar(record["time"]).Trim();
                var pool = Scalar(record["poolType"]).Trim();
                var name = Scalar(record["name"]).Trim();
                var itemType = Scalar(record["itemType"]).Trim();
                var resourceId = Scalar(record["resourceId"]).Trim();
                var rankText = Scalar(record["rank"]).Trim();
                var idOk = rule.AuthKind switch
                {
                    "wuwa" => id.Length == 0 || IsDigits(id),
                    // 方舟/终末地身份是官方 (时间,位置/序号) 派生的命名空间键，须原样保留才能跨文件逐抽去重。
                    "skland" => id.StartsWith(rule.GameKey == "arknights" ? "ark:" : "ef:", StringComparison.Ordinal) && id.Length <= 96,
                    _ => IsDigits(id) && id.Length <= 30,
                };
                // 米游三游戏必须保留原始数值 ID；鸣潮无原生 ID；森空岛两游戏保留协议命名空间 ID。
                if (!idOk || !IsValidTime(time) || pool.Length == 0 || name.Length == 0 || itemType.Length == 0
                    || resourceId.Length == 0 || !int.TryParse(rankText, NumberStyles.None, CultureInfo.InvariantCulture, out var rank)
                    || rank < 1 || rank > 9)
                {
                    skipped++;
                    continue;
                }
                var parsed = new GachaRecord
                {
                    Id = id,
                    PoolType = GachaGameCatalog.NormalizePoolType(gameKey, pool),
                    Name = name,
                    ItemType = itemType,
                    Rank = rank,
                    Time = time,
                    ResourceId = resourceId,
                    Uid = uid,
                    PoolName = Scalar(record["poolName"]).Trim(),
                    Category = Scalar(record["category"]).Trim(),
                    CategoryName = Scalar(record["categoryName"]).Trim(),
                };
                var orderText = Scalar(record["categoryOrder"]).Trim();
                if (orderText.Length > 0)
                {
                    if (!int.TryParse(orderText, NumberStyles.None, CultureInfo.InvariantCulture, out var categoryOrder)) { skipped++; continue; }
                    parsed.CategoryOrder = categoryOrder;
                }
                var freeText = Scalar(record["isFree"]).Trim();
                if (freeText.Equals("true", StringComparison.OrdinalIgnoreCase)) parsed.IsFree = true;
                var versionText = Scalar(record["poolVersion"]).Trim();
                if (versionText.Length > 0)
                {
                    if (!int.TryParse(versionText, NumberStyles.None, CultureInfo.InvariantCulture, out var poolVersion)) { skipped++; continue; }
                    parsed.PoolVersion = poolVersion;
                }
                var msText = Scalar(record["occurredAtMs"]).Trim();
                if (msText.Length > 0)
                {
                    if (!long.TryParse(msText, NumberStyles.None, CultureInfo.InvariantCulture, out var ms)) { skipped++; continue; }
                    parsed.OccurredAtMs = ms;
                }
                var posText = Scalar(record["position"]).Trim();
                if (posText.Length > 0)
                {
                    if (!long.TryParse(posText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var position)) { skipped++; continue; }
                    parsed.Position = position;
                }
                records.Add(parsed);
            }
            if (records.Count > 0)
                sets.Add(new GachaImportSet { GameKey = gameKey, Uid = uid, Records = records });
        }
        return Finish(sets, skipped, GachaArchiveFormat.DisplayName, skipped > 0 && sets.Count == 0 ? "抽卡档案里没有格式合规的记录。" : string.Empty);
    }

    private static GachaFileParseResult Finish(List<GachaImportSet> sets, int skipped, string format, string explicitError)
    {
        // 同文件同游戏同 UID 的多个分区条目累计到同一集合，后续由 Service 按 ID 去重。
        var merged = sets.GroupBy(s => (s.GameKey, s.Uid)).Select(g => new GachaImportSet
        {
            GameKey = g.Key.GameKey,
            Uid = g.Key.Uid,
            Records = g.SelectMany(x => x.Records).ToList(),
        }).ToList();
        return new GachaFileParseResult
        {
            Ok = merged.Count > 0 && string.IsNullOrEmpty(explicitError),
            Format = format,
            Error = string.IsNullOrEmpty(explicitError) ? (merged.Count == 0 ? "文件里没有可导入的抽卡记录。" : string.Empty) : explicitError,
            Sets = merged,
            SkippedRecords = skipped,
        };
    }

    /// <summary>多文件导入共用一次预览/写入：任一文件失败则整批不导入；同一游戏 UID 的集合先归并再按记录键去重。</summary>
    public static GachaFileParseResult Combine(IReadOnlyList<GachaFileParseResult> files)
    {
        if (files == null || files.Count == 0) return Fail("没有选择可导入的备份文件。");
        var bad = files.FirstOrDefault(f => f == null || !f.Ok);
        if (bad != null) return Fail(bad?.Error ?? "备份文件无法读取。");
        var sets = files.SelectMany(f => f.Sets).GroupBy(s => (s.GameKey, s.Uid)).Select(g => new GachaImportSet { GameKey = g.Key.GameKey, Uid = g.Key.Uid, Records = g.SelectMany(x => x.Records).ToList() }).ToList();
        return new GachaFileParseResult { Ok = sets.Count > 0, Format = string.Join(" + ", files.Select(f => f.Format).Where(x => x.Length > 0).Distinct()), Error = sets.Count == 0 ? "所选文件没有可导入的记录。" : string.Empty, Sets = sets, SkippedRecords = files.Sum(f => f.SkippedRecords) };
    }

    private static GachaFileParseResult Fail(string message) => new() { Ok = false, Error = message };

    private static List<GachaRecord> ParseList(JsonNode? node, string gameKey, ref int skipped)
    {
        var list = new List<GachaRecord>();
        if (node is not JsonArray items) { skipped++; return list; }
        foreach (var itemNode in items)
        {
            if (itemNode is not JsonObject item) { skipped++; continue; }
            var id = Scalar(item["id"]).Trim();
            var time = Scalar(item["time"]).Trim();
            var rankText = Scalar(item["rank_type"]).Trim();
            var poolRaw = Scalar(item["gacha_type"]).Trim();
            if (!IsDigits(id) || id.Length > 30 || !IsValidTime(time) || !int.TryParse(rankText, out var rank) || rank < 1 || rank > 9 || poolRaw.Length == 0)
            {
                skipped++;
                continue;
            }
            var pool = GachaGameCatalog.NormalizePoolType(gameKey, poolRaw);
            var name = Scalar(item["name"]).Trim();
            if (name.Length == 0) name = "未命名物品";
            var itemType = Scalar(item["item_type"]).Trim();
            if (itemType.Length == 0) itemType = "unknown";
            list.Add(new GachaRecord
            {
                Id = id,
                PoolType = pool,
                Name = name,
                ItemType = itemType,
                Rank = rank,
                Time = time,
                ResourceId = Scalar(item["item_id"]).Trim(),
                Uid = string.Empty, // 使用外层 info/account uid；Service 写入时会归属到对应集合
            });
        }
        return list;
    }

    private static string Scalar(JsonNode? node)
    {
        if (node is not JsonValue value) return string.Empty;
        try
        {
            if (value.TryGetValue<string>(out var s)) return s ?? string.Empty;
            if (value.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return d.ToString("0", CultureInfo.InvariantCulture);
            if (value.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            return value.ToJsonString().Trim('"');
        }
        catch { return string.Empty; }
    }

    private static string CleanUid(string raw)
    {
        var s = (raw ?? string.Empty).Trim();
        return IsDigits(s) ? s : string.Empty;
    }

    private static bool ValidUid(string uid) => uid.Length is >= 5 and <= 20 && IsDigits(uid);
    private static bool IsDigits(string s) => s.Length > 0 && s.All(c => c is >= '0' and <= '9');
    private static bool IsValidTime(string s)
        => DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}