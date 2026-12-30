using System.Text.Json;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>本应用自己的抽卡档案备份：与原分享链接/登录态无关，纯记录快照，可长期保存与重新导入。</summary>
public sealed class GachaArchive
{
    public string Format { get; set; } = GachaArchiveFormat.FormatName;
    public int Schema { get; set; } = GachaArchiveFormat.SchemaVersion;
    public DateTimeOffset ExportedAt { get; set; }
    public List<GachaArchiveSet> Sets { get; set; } = new();
}

public sealed class GachaArchiveSet
{
    public string GameKey { get; set; } = string.Empty;
    public string Uid { get; set; } = string.Empty;
    public List<GachaRecord> Records { get; set; } = new();
}

/// <summary>
/// 档案是值快照，不冒充 UIGF/SRGF，也不携带 authkey、record_id、URL 或登录 Cookie。
/// 同一份档案可由原神/星铁/绝区零/鸣潮/明日方舟/终末地重新导入；再次导入按各游戏既有规则合并，不删除已保存记录。
/// v3.7 在同一 schema 1 内仅追加可选字段（poolName/poolVersion/isFree/occurredAtMs/position/category），旧版档案原样可读。
/// </summary>
public static class GachaArchiveFormat
{
    public const string FormatName = "checkinhub-gacha-archive";
    public const int SchemaVersion = 1;
    public const string DisplayName = "CheckinHub 抽卡档案 v1";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    public static GachaArchive Create(IEnumerable<GachaStoredData> stored, DateTimeOffset exportedAt)
    {
        var archive = new GachaArchive { ExportedAt = exportedAt };
        foreach (var data in stored ?? Enumerable.Empty<GachaStoredData>())
        {
            var rule = GachaGameCatalog.Get(data.GameKey);
            if (rule == null || data.Records.Count == 0)
                continue;
            archive.Sets.Add(new GachaArchiveSet
            {
                GameKey = rule.GameKey,
                Uid = data.Uid,
                Records = data.Records.Select(r => new GachaRecord
                {
                    Id = r.Id ?? string.Empty,
                    PoolType = r.PoolType ?? string.Empty,
                    Name = r.Name ?? string.Empty,
                    ItemType = r.ItemType ?? string.Empty,
                    Rank = r.Rank,
                    Time = r.Time ?? string.Empty,
                    ResourceId = r.ResourceId ?? string.Empty,
                    Uid = data.Uid,
                    PoolName = r.PoolName ?? string.Empty,
                    PoolVersion = r.PoolVersion,
                    IsFree = r.IsFree,
                    OccurredAtMs = r.OccurredAtMs,
                    Position = r.Position,
                    Category = r.Category ?? string.Empty,
                    CategoryName = r.CategoryName ?? string.Empty,
                    CategoryOrder = r.CategoryOrder,
                }).ToList(),
            });
        }
        return archive;
    }

    public static string Serialize(IEnumerable<GachaStoredData> stored, DateTimeOffset exportedAt)
        => JsonSerializer.Serialize(Create(stored, exportedAt), JsonOptions);
}