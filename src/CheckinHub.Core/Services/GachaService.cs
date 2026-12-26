using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

public sealed class GachaService
{
    private readonly GachaRecordStore _store;
    private readonly GachaClient _client;

    public GachaService(GachaRecordStore store, GachaClient? client = null)
    {
        _store = store;
        _client = client ?? new GachaClient();
    }

    public GachaRecordStore Store => _store;

    public async Task<GachaFetchResult> FetchAndUpdateAsync(
        string gameKey, string linkInput, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null)
            return new GachaFetchResult { State = GachaFetchState.Unsupported, Message = "不支持的游戏" };

        if (!GachaShareLink.TryParse(gameKey, linkInput, out var link, out var linkError))
            return new GachaFetchResult { State = GachaFetchState.InvalidLink, Message = linkError };

        var existingLatest = _store.LoadLatest(gameKey);
        // 只有上次完整走完所有卡池才使用增量边界；中断过的部分记录不能遮住更早的缺口。
        var existingIds = existingLatest?.Complete == true
            ? new HashSet<string>(existingLatest.Records.Where(r => !string.IsNullOrEmpty(r.Id)).Select(r => r.Id))
            : new HashSet<string>();

        progress?.Report("正在向官方记录接口查询，请保持网络畅通…");
        var outcome = await _client.FetchAsync(gameKey, link, existingIds, cancellationToken, progress).ConfigureAwait(false);
        if (outcome.Records.Count == 0)
        {
            return new GachaFetchResult
            {
                State = outcome.State,
                Message = outcome.Message,
            };
        }

        var uid = outcome.Uid;
        if (string.IsNullOrWhiteSpace(uid) && rule.AuthKind == "wuwa")
            uid = link.PlayerId;
        if (string.IsNullOrWhiteSpace(uid))
            return new GachaFetchResult { State = GachaFetchState.Empty, Message = "未读取到账号 UID，无法保存记录" };

        var stored = _store.Load(gameKey, uid) ?? new GachaStoredData { GameKey = gameKey, Uid = uid };
        var before = stored.Records.Count;
        stored.Records = rule.AuthKind == "wuwa"
            ? MergeWuwa(stored.Records, outcome.Records)
            : MergeMiHoYo(stored.Records, outcome.Records);
        stored.UpdatedAt = DateTimeOffset.Now;
        stored.Complete = outcome.State == GachaFetchState.Ok;
        _store.Save(stored);

        var added = Math.Max(0, stored.Records.Count - before);
        var summary = GachaAnalyzer.BuildSummary(gameKey, stored);
        var result = new GachaFetchResult
        {
            State = outcome.State,
            AddedCount = added,
            TotalCount = stored.Records.Count,
            Summary = summary,
        };
        result.Message = outcome.State switch
        {
            GachaFetchState.RateLimited => $"{outcome.Message}（本次新增 {added} 条，共 {stored.Records.Count} 条）",
            GachaFetchState.NetworkError => $"{outcome.Message}（本次新增 {added} 条，共 {stored.Records.Count} 条）",
            GachaFetchState.AuthKeyExpired => $"{outcome.Message}（本次新增 {added} 条，共 {stored.Records.Count} 条）",
            GachaFetchState.Ok => $"读取完成：新增 {added} 条，共 {stored.Records.Count} 条",
            _ => $"{outcome.Message}（本次新增 {added} 条，共 {stored.Records.Count} 条）",
        };
        return result;
    }

    public GachaSummary? LoadLatestSummary(string gameKey)
    {
        var stored = _store.LoadLatest(gameKey);
        if (stored == null || stored.Records.Count == 0)
            return null;
        return GachaAnalyzer.BuildSummary(gameKey, stored);
    }

    public GachaStoredData? LoadLatestData(string gameKey) => _store.LoadLatest(gameKey);

    private static List<GachaRecord> MergeMiHoYo(List<GachaRecord> existing, List<GachaRecord> incoming)
    {
        var map = new Dictionary<string, GachaRecord>(StringComparer.Ordinal);
        foreach (var record in existing)
        {
            var key = RecordKey(record);
            map[key] = record;
        }
        foreach (var record in incoming)
        {
            var key = RecordKey(record);
            map[key] = record;
        }
        return map.Values
            .OrderBy(r => r.Time, StringComparer.Ordinal)
            .ThenBy(r => ParseId(r.Id))
            .ToList();
    }

    private static string RecordKey(GachaRecord record)
    {
        if (!string.IsNullOrEmpty(record.Id))
            return "id:" + record.Id;
        return $"c:{record.PoolType}|{record.Time}|{record.ResourceId}|{record.Name}|{record.ItemType}|{record.Rank}";
    }

    private static List<GachaRecord> MergeWuwa(List<GachaRecord> existing, List<GachaRecord> incoming)
    {
        static string KeyOf(GachaRecord r)
            => $"{r.PoolType}|{r.Time}|{r.ResourceId}|{r.Name}|{r.ItemType}|{r.Rank}";

        var oldGroups = existing.GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.ToList());
        var newGroups = incoming.GroupBy(KeyOf).ToDictionary(g => g.Key, g => g.ToList());
        var merged = new List<GachaRecord>();
        foreach (var key in oldGroups.Keys.Union(newGroups.Keys))
        {
            oldGroups.TryGetValue(key, out var oldList);
            newGroups.TryGetValue(key, out var newList);
            var oldCount = oldList?.Count ?? 0;
            var newCount = newList?.Count ?? 0;
            var take = Math.Max(oldCount, newCount);
            var source = newCount >= oldCount && newList != null && newList.Count > 0 ? newList : oldList!;
            for (var i = 0; i < take; i++)
                merged.Add(source[Math.Min(i, source.Count - 1)]);
        }

        return merged
            .OrderBy(r => r.Time, StringComparer.Ordinal)
            .ThenBy(r => r.ResourceId, StringComparer.Ordinal)
            .ThenBy(r => r.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static long ParseId(string id)
    {
        if (long.TryParse(id, out var value))
            return value;
        return 0;
    }
}
