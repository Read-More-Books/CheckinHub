using CheckinHub.Core.Diagnostics;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

public sealed class GachaService
{
    private readonly GachaRecordStore _store;
    private readonly GachaClient _client;
    private readonly SklandGachaClient _skland;
    private readonly StructuredDiagnostics? _diagnostics;

    public GachaService(GachaRecordStore store, GachaClient? client = null, SklandGachaClient? skland = null, StructuredDiagnostics? diagnostics = null)
    {
        _store = store;
        _diagnostics = diagnostics ?? StructuredDiagnostics.Current;
        _client = client ?? new GachaClient();
        _skland = skland ?? new SklandGachaClient(diagnostics: _diagnostics);
    }

    public GachaRecordStore Store => _store;

    /// <summary>本服务写入的结构化诊断（未配置或关闭时为 null/Enabled=false）。</summary>
    public StructuredDiagnostics? Diagnostics => _diagnostics;

    public async Task<GachaFetchResult> FetchAndUpdateAsync(
        string gameKey, string linkInput, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null)
            return new GachaFetchResult { State = GachaFetchState.Unsupported, Message = "不支持的游戏" };

        if (!GachaShareLink.TryParse(gameKey, linkInput, out var link, out var linkError))
            return new GachaFetchResult { State = GachaFetchState.InvalidLink, Message = linkError };

        return await FetchWithLinkAsync(gameKey, link, cancellationToken, progress).ConfigureAwait(false);
    }

    /// <summary>
    /// v3.7：复用 CheckinHub 已加密保存的森空岛登录与角色绑定，直接读取明日方舟/终末地官方抽卡记录。
    /// 登录 token 只在派生短期角色 token 时使用；派生值仅驻留内存。只有所有分类/渠道成功才合并落盘，失败不改动既有档案。
    /// </summary>
    public async Task<GachaFetchResult> FetchSklandAsync(string gameKey, AccountRecord account, RoleInfo role, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        var diagnostics = _diagnostics;
        diagnostics?.BeginRun(gameKey);
        try
        {
            return await FetchSklandCoreAsync(gameKey, account, role, cancellationToken, progress).ConfigureAwait(false);
        }
        finally
        {
            diagnostics?.EndRun();
        }
    }

    private async Task<GachaFetchResult> FetchSklandCoreAsync(string gameKey, AccountRecord account, RoleInfo role, CancellationToken cancellationToken, IProgress<string>? progress)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null || rule.AuthKind != "skland")
            return new GachaFetchResult { State = GachaFetchState.Unsupported, Message = "不支持的游戏" };
        if (account == null || account.Community != Community.Skland)
            return new GachaFetchResult { State = GachaFetchState.AuthKeyExpired, Message = "读取这款游戏的寻访记录需要使用已登录的森空岛账号。" };
        var hgToken = account.Secret("hgToken");
        if (hgToken.Length == 0)
            return new GachaFetchResult { State = GachaFetchState.AuthKeyExpired, Message = "该森空岛账号缺少可用的登录凭据，请到账号页重新登录后再读取；已有本机记录不受影响。" };
        if (role == null || string.IsNullOrWhiteSpace(role.Uid))
            return new GachaFetchResult { State = GachaFetchState.Error, Message = "当前森空岛账号没有可读取的对应游戏角色，请先到账号页刷新角色。" };

        SklandGachaBatch batch;
        if (gameKey == "arknights")
        {
            var key = (role.GameKey ?? string.Empty).Trim().ToLowerInvariant();
            var looksArknights = key == "arknights" || key.Length == 0 && (role.Game ?? string.Empty).Contains("明日方舟", StringComparison.Ordinal) && !(role.Game ?? string.Empty).Contains("终末地", StringComparison.Ordinal);
            if (!looksArknights)
                return new GachaFetchResult { State = GachaFetchState.Error, Message = "所选角色不是明日方舟角色。" };
            batch = await _skland.FetchArknightsAsync(hgToken, role.Uid, cancellationToken, progress).ConfigureAwait(false);
        }
        else
        {
            var key = (role.GameKey ?? string.Empty).Trim().ToLowerInvariant();
            var looksEndfield = key == "endfield" || key.Length == 0 && (role.Game ?? string.Empty).Contains("终末地", StringComparison.Ordinal);
            if (!looksEndfield)
                return new GachaFetchResult { State = GachaFetchState.Error, Message = "所选角色不是终末地角色。" };
            if (string.IsNullOrWhiteSpace(role.Region) || !role.Region.All(char.IsAsciiDigit))
                return new GachaFetchResult { State = GachaFetchState.Error, Message = "终末地角色缺少有效的数字区服编号，请先到账号页重新校验登录态并刷新角色。" };
            batch = await _skland.FetchEndfieldAsync(hgToken, role.Uid, role.Region, cancellationToken, progress).ConfigureAwait(false);
        }
        if (batch.State != GachaFetchState.Ok || batch.Records.Count == 0)
            return new GachaFetchResult { State = batch.State == GachaFetchState.Ok ? GachaFetchState.Empty : batch.State, Message = batch.Message };
        if (string.IsNullOrWhiteSpace(batch.Uid))
            return new GachaFetchResult { State = GachaFetchState.Error, Message = "官方记录未提供角色编号，无法保存。" };

        var stored = _store.Load(gameKey, batch.Uid) ?? new GachaStoredData { GameKey = gameKey, Uid = batch.Uid };
        var before = stored.Records.Count;
        stored.Records = MergeSkland(stored.Records, batch.Records);
        stored.UpdatedAt = DateTimeOffset.Now;
        stored.Complete = true;
        stored.NextCursor = null;
        _store.Save(stored);
        var added = Math.Max(0, stored.Records.Count - before);
        var summary = GachaAnalyzer.BuildSummary(gameKey, stored);
        EmitVerdictDiagnostics(gameKey, stored, summary);
        return new GachaFetchResult
        {
            State = GachaFetchState.Ok,
            AddedCount = added,
            TotalCount = stored.Records.Count,
            Summary = summary,
            Message = $"读取完成：新增 {added} 条，共 {stored.Records.Count} 条（{summary.GameName} · 六星 {summary.TopCount} · 五星 {summary.FourCount}）"
                + (gameKey == "arknights" && batch.ArknightsCategoriesQueried > 0
                    ? $" · 官方分类 {batch.ArknightsCategoriesQueried} 个 / {batch.ArknightsPagesFetched} 页 / 本机 {summary.Pools.Count} 个卡池"
                    : string.Empty),
        };
    }

    /// <summary>
    /// 已解析或由官方登录态签发得到的只读凭据 → 固定官方接口拉取 → 原子合并保存。
    /// GachaLinkInfo 只在本次调用内存中存在；写入本机的只有抽卡记录本体与来源完整度。
    /// </summary>
    public async Task<GachaFetchResult> FetchWithLinkAsync(
        string gameKey, GachaLinkInfo link, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        var diagnostics = _diagnostics;
        diagnostics?.BeginRun(gameKey);
        try
        {
            return await FetchWithLinkCoreAsync(gameKey, link, cancellationToken, progress).ConfigureAwait(false);
        }
        finally
        {
            diagnostics?.EndRun();
        }
    }

    private async Task<GachaFetchResult> FetchWithLinkCoreAsync(
        string gameKey, GachaLinkInfo link, CancellationToken cancellationToken, IProgress<string>? progress)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null)
            return new GachaFetchResult { State = GachaFetchState.Unsupported, Message = "不支持的游戏" };
        if (link == null)
            return new GachaFetchResult { State = GachaFetchState.InvalidLink, Message = "缺少官方只读授权，请重新登录或粘贴完整分享链接" };
        if (rule.AuthKind == "wuwa")
        {
            if (string.IsNullOrWhiteSpace(link.PlayerId) || string.IsNullOrWhiteSpace(link.ServerId) || string.IsNullOrWhiteSpace(link.RecordId))
                return new GachaFetchResult { State = GachaFetchState.InvalidLink, Message = "唤取记录授权不完整，请回到官方页面重新打开一次「唤取记录」" };
        }
        else if (string.IsNullOrWhiteSpace(link.AuthKey))
        {
            return new GachaFetchResult { State = GachaFetchState.InvalidLink, Message = "缺少官方只读授权，请重新登录或粘贴完整分享链接" };
        }

        var existingLatest = _store.LoadLatest(gameKey);
        // 只有上次完整走完所有卡池才使用增量边界；中断过的部分记录不能遮住更早的缺口。
        var existingIds = existingLatest?.Complete == true
            ? new HashSet<string>(existingLatest.Records.Where(r => !string.IsNullOrEmpty(r.Id)).Select(r => r.Id))
            : new HashSet<string>();

        progress?.Report("正在向官方记录接口查询，请保持网络畅通…");
        // 只有上次因单次请求预算暂停且留下断点时才续读；其他不完整（风控/断网/格式异常）下次从头全量补齐，不能用旧断点跳过缺口。
        var resumeCursor = existingLatest is { Complete: false, NextCursor: not null } ? existingLatest.NextCursor : null;
        var outcome = await _client.FetchAsync(gameKey, link, existingIds, cancellationToken, progress, resumeCursor).ConfigureAwait(false);
        if (outcome.Records.Count == 0)
        {
            var completedFromCursor = false;
            if (outcome.NextCursor != null && existingLatest != null && string.Equals(existingLatest.Uid, outcome.Uid, StringComparison.Ordinal))
            {
                existingLatest.NextCursor = outcome.NextCursor;
                _store.Save(existingLatest);
            }
            else if (existingLatest is { Complete: false, NextCursor: not null })
            {
                if (outcome.State == GachaFetchState.Ok)
                {
                    // 官方从断点起已没有更多记录：不要留下一个永远读到空页的旧断点。
                    existingLatest.NextCursor = null;
                    existingLatest.Complete = true;
                    existingLatest.UpdatedAt = DateTimeOffset.Now;
                    _store.Save(existingLatest);
                    completedFromCursor = true;
                }
                else if (outcome.State is GachaFetchState.Error or GachaFetchState.RateLimited or GachaFetchState.NetworkError or GachaFetchState.AuthKeyExpired)
                {
                    // 只有“达到请求预算”能留下断点。续读首请求即被限流/断网、或其它失败虽未带回记录，也必须丢弃旧断点，避免下次误以为从中间继续是完整同步。
                    existingLatest.NextCursor = null;
                    _store.Save(existingLatest);
                }
            }
            var zeroResult = new GachaFetchResult
            {
                State = outcome.State,
                Message = outcome.Message,
            };
            if (completedFromCursor && existingLatest != null)
            {
                zeroResult.TotalCount = existingLatest.Records.Count;
                zeroResult.Summary = GachaAnalyzer.BuildSummary(gameKey, existingLatest);
                EmitVerdictDiagnostics(gameKey, existingLatest, zeroResult.Summary);
                zeroResult.Message = $"读取完成：新增 0 条，共 {existingLatest.Records.Count} 条";
            }
            return zeroResult;
        }

        var uid = outcome.Uid;
        if (string.IsNullOrWhiteSpace(uid) && !string.IsNullOrWhiteSpace(link.PlayerId))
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
        stored.NextCursor = outcome.State == GachaFetchState.Error ? outcome.NextCursor : null;
        _store.Save(stored);

        var added = Math.Max(0, stored.Records.Count - before);
        var summary = GachaAnalyzer.BuildSummary(gameKey, stored);
        EmitVerdictDiagnostics(gameKey, stored, summary);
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

    /// <summary>
    /// 云工具页拿到的短期授权 → 官方接口只读拉取 → 仅返回内存预览统计，不修改任何本机文件。
    /// 调用方得到用户确认后才调用 CommitWuwaPreview；失败或取消时原有记录完全未动。
    /// </summary>
    public async Task<WuwaSyncPreview> PreviewWuwaCloudAsync(
        GachaLinkInfo link, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        if (link == null || !string.Equals(link.AuthKind, "wuwa", StringComparison.Ordinal))
            return new WuwaSyncPreview { State = GachaFetchState.InvalidLink, Message = "只能读取官方鸣潮唤取记录页面" };
        if (string.IsNullOrWhiteSpace(link.PlayerId) || string.IsNullOrWhiteSpace(link.ServerId) || string.IsNullOrWhiteSpace(link.RecordId))
            return new WuwaSyncPreview { State = GachaFetchState.InvalidLink, Message = "没有拿到完整的官方读取授权，请重新登录后再试一次" };
        var outcome = await _client.FetchAsync("wuwa", link, new HashSet<string>(), cancellationToken, progress).ConfigureAwait(false);
        if (outcome.State != GachaFetchState.Ok)
            return new WuwaSyncPreview { State = outcome.State == GachaFetchState.Empty ? GachaFetchState.Empty : outcome.State, Message = outcome.Message };
        var uid = string.IsNullOrWhiteSpace(outcome.Uid) ? link.PlayerId : outcome.Uid;
        var existing = _store.Load("wuwa", uid);
        return WuwaGachaMerger.Preview(outcome.State, outcome.Message, uid, outcome.Records, existing);
    }

    /// <summary>用户确认后才原子追加。重复保存同一预览不会新增重复记录；原有条目与顺序规则不变。</summary>
    public GachaFetchResult CommitWuwaPreview(WuwaSyncPreview preview)
    {
        if (preview == null || !preview.IsReady || !string.Equals(preview.GameKey, "wuwa", StringComparison.Ordinal))
            return new GachaFetchResult { State = GachaFetchState.InvalidLink, Message = "没有可保存的预览，已有记录不受影响" };
        var stored = _store.Load("wuwa", preview.Uid) ?? new GachaStoredData { GameKey = "wuwa", Uid = preview.Uid };
        var before = stored.Records.Count;
        var merged = MergeWuwa(stored.Records, preview.Records.ToList());
        var added = Math.Max(0, merged.Count - before);
        // 真幂等：没有新增且完整度已成立时不重写文件、不刷新时间，不产生无意义写盘。
        if (added == 0 && stored.Complete)
        {
            return new GachaFetchResult
            {
                State = GachaFetchState.Ok, AddedCount = 0, TotalCount = stored.Records.Count,
                Summary = GachaAnalyzer.BuildSummary("wuwa", stored),
                Message = $"同步完成：新增 0 条，共 {stored.Records.Count} 条",
            };
        }
        stored.Records = merged;
        stored.UpdatedAt = DateTimeOffset.Now;
        stored.Complete = true;
        _store.Save(stored);
        return new GachaFetchResult
        {
            State = GachaFetchState.Ok,
            AddedCount = added,
            TotalCount = stored.Records.Count,
            Summary = GachaAnalyzer.BuildSummary("wuwa", stored),
            Message = $"同步完成：新增 {added} 条，共 {stored.Records.Count} 条",
        };
    }

    /// <summary>
    /// 导入 UIGF/SRGF 离线备份或本应用的 CheckinHub 长期档案：按游戏与 UID 合并到本机现有记录，不联网、不修改原有完整度证明。
    /// 新文件不是官方全量证明，所以新账号的 Complete 保持 false；下次联网读取仍会全量补齐。
    /// </summary>
    /// <summary>导入前只读预览：按本机现有记录与同一批文件共同去重，不写盘、不改时间戳或完整度。</summary>
    public List<GachaImportOutcome> PreviewExternal(GachaFileParseResult parsed)
    {
        var outcomes = new List<GachaImportOutcome>();
        if (parsed == null || !parsed.Ok) return outcomes;
        foreach (var set in parsed.Sets)
        {
            var rule = GachaGameCatalog.Get(set.GameKey);
            if (rule == null || set.Records.Count == 0 || string.IsNullOrWhiteSpace(set.Uid)) continue;
            var incoming = set.Records.Select(r => CloneForStorage(set.GameKey, r, set.Uid)).ToList();
            var stored = _store.Load(set.GameKey, set.Uid) ?? new GachaStoredData { GameKey = set.GameKey, Uid = set.Uid };
            var before = stored.Records.Count;
            stored.Records = rule.AuthKind == "wuwa" ? MergeWuwa(stored.Records, incoming) : rule.AuthKind == "skland" ? MergeSkland(stored.Records, incoming) : MergeMiHoYo(stored.Records, incoming);
            outcomes.Add(new GachaImportOutcome { GameKey = set.GameKey, Uid = set.Uid, AddedCount = Math.Max(0, stored.Records.Count - before), TotalCount = stored.Records.Count, Summary = GachaAnalyzer.BuildSummary(set.GameKey, stored) });
        }
        return outcomes;
    }

    public List<GachaImportOutcome> ImportExternal(GachaFileParseResult parsed)
    {
        var outcomes = new List<GachaImportOutcome>();
        if (parsed == null || !parsed.Ok) return outcomes;
        foreach (var set in parsed.Sets)
        {
            var rule = GachaGameCatalog.Get(set.GameKey);
            if (rule == null || set.Records.Count == 0 || string.IsNullOrWhiteSpace(set.Uid)) continue;
            var incoming = set.Records.Select(r => CloneForStorage(set.GameKey, r, set.Uid)).ToList();
            var stored = _store.Load(set.GameKey, set.Uid) ?? new GachaStoredData { GameKey = set.GameKey, Uid = set.Uid };
            var before = stored.Records.Count;
            // UIGF/SRGF 只产出 mihoyo；本应用自己的档案还可含鸣潮（六元组计数合并），两种都只增不删并保留 Complete 证明。
            stored.Records = rule.AuthKind == "wuwa" ? MergeWuwa(stored.Records, incoming) : rule.AuthKind == "skland" ? MergeSkland(stored.Records, incoming) : MergeMiHoYo(stored.Records, incoming);
            stored.UpdatedAt = DateTimeOffset.Now;
            _store.Save(stored);
            outcomes.Add(new GachaImportOutcome
            {
                GameKey = set.GameKey,
                Uid = set.Uid,
                AddedCount = Math.Max(0, stored.Records.Count - before),
                TotalCount = stored.Records.Count,
                Summary = GachaAnalyzer.BuildSummary(set.GameKey, stored),
            });
        }
        return outcomes;
    }

    /// <summary>本机是否有可导出的真实抽卡记录（任一游戏、任一 UID）。</summary>
    public bool HasLocalArchive() => _store.LoadAll().Any(d => d.Records.Count > 0);

    /// <summary>把本机全部 UID 的游戏记录导出为自有的长期档案 JSON；不含授权、链接或账号凭据。</summary>
    public string ExportArchiveJson(DateTimeOffset exportedAt)
        => GachaArchiveFormat.Serialize(_store.LoadAll(), exportedAt);

    /// <summary>所有本机 UID 的鸣潮记录导出为 CSV；没有鸣潮记录时返回空串。数据来自已确认保存的本机档案。</summary>
    public bool HasLocalWuwaRecords() => _store.LoadAll().Any(s => s.GameKey == "wuwa" && s.Records.Count > 0);

    public string ExportWuwaCsv()
    {
        var sets = _store.LoadAll().Where(s => s.GameKey == "wuwa" && s.Records.Count > 0).ToList();
        return sets.Count == 0 ? string.Empty : WuwaGachaCsv.Build(sets);
    }

    public GachaSummary? LoadLatestSummary(string gameKey)
    {
        var stored = _store.LoadLatest(gameKey);
        if (stored == null || stored.Records.Count == 0)
            return null;
        return GachaAnalyzer.BuildSummary(gameKey, stored);
    }

    public GachaStoredData? LoadLatestData(string gameKey) => _store.LoadLatest(gameKey);

    private static GachaRecord CloneForStorage(string gameKey, GachaRecord r, string uid) => new()
    {
        Id = r.Id ?? string.Empty,
        PoolType = GachaGameCatalog.NormalizePoolType(gameKey, r.PoolType ?? string.Empty),
        PoolName = r.PoolName ?? string.Empty,
        Name = r.Name ?? string.Empty,
        ItemType = r.ItemType ?? string.Empty,
        Rank = r.Rank,
        Time = r.Time ?? string.Empty,
        ResourceId = r.ResourceId ?? string.Empty,
        Uid = uid,
        OccurredAtMs = r.OccurredAtMs,
        Position = r.Position,
        PoolVersion = r.PoolVersion,
        IsFree = r.IsFree,
        Category = r.Category ?? string.Empty,
        CategoryName = r.CategoryName ?? string.Empty,
        CategoryOrder = r.CategoryOrder,
    };

    /// <summary>
    /// 森空岛记录按官方唯一身份合并：方舟为 (gachaTs,pos)，终末地为物品侧 + (gachaTs,seqId)。
    /// 不按干员名、时间或池名去重；同秒十连逐条保留。新响应补全旧档案缺失的期次时只回填元数据。
    /// </summary>
    public static List<GachaRecord> MergeSkland(List<GachaRecord> existing, List<GachaRecord> incoming)
    {
        var map = new Dictionary<string, GachaRecord>(StringComparer.Ordinal);
        foreach (var old in existing ?? new List<GachaRecord>())
        {
            var key = SklandMergeKey(old);
            map[key] = old;
        }
        var freshList = incoming ?? new List<GachaRecord>();
        // 官网分类目录可能重排或改名：仅用本次官方元数据回填缺少分类名/顺序的旧记录，不改写已有官方名称。
        var categoryMeta = freshList.Where(r => !string.IsNullOrWhiteSpace(r.CategoryName) && !string.IsNullOrWhiteSpace(r.Category))
            .GroupBy(r => r.Category, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (Name: g.First().CategoryName, Order: g.Where(r => r.CategoryOrder > 0).Select(r => r.CategoryOrder).DefaultIfEmpty(0).Min()), StringComparer.Ordinal);
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fresh in freshList)
        {
            var key = SklandMergeKey(fresh);
            replaced.Add(key);
            if (map.TryGetValue(key, out var old))
            {
                if (old.PoolVersion.HasValue && !fresh.PoolVersion.HasValue)
                    fresh.PoolVersion = old.PoolVersion;
                if (string.IsNullOrWhiteSpace(fresh.PoolName) && !string.IsNullOrWhiteSpace(old.PoolName))
                    fresh.PoolName = old.PoolName;
                if (string.IsNullOrWhiteSpace(fresh.CategoryName) && !string.IsNullOrWhiteSpace(old.CategoryName))
                    fresh.CategoryName = old.CategoryName;
                if (fresh.CategoryOrder <= 0 && old.CategoryOrder > 0)
                    fresh.CategoryOrder = old.CategoryOrder;
                if (string.IsNullOrWhiteSpace(fresh.Category) && !string.IsNullOrWhiteSpace(old.Category))
                    fresh.Category = old.Category;
            }
            map[key] = fresh;
        }
        foreach (var pair in map.ToList())
        {
            if (replaced.Contains(pair.Key)) continue;
            var old = pair.Value;
            if (string.IsNullOrWhiteSpace(old.CategoryName) && !string.IsNullOrWhiteSpace(old.Category) && categoryMeta.TryGetValue(old.Category, out var meta))
            {
                var filled = CopySklandRecord(old);
                filled.CategoryName = meta.Name;
                if (filled.CategoryOrder <= 0) filled.CategoryOrder = meta.Order;
                map[pair.Key] = filled;
            }
        }
        return map.Values
            .OrderBy(r => r.OccurredAtMs)
            .ThenBy(r => r.Position)
            .ThenBy(r => r.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static GachaRecord CopySklandRecord(GachaRecord r) => new()
    {
        Id = r.Id, PoolType = r.PoolType, PoolName = r.PoolName, Name = r.Name, ItemType = r.ItemType, Rank = r.Rank,
        Time = r.Time, ResourceId = r.ResourceId, Uid = r.Uid, OccurredAtMs = r.OccurredAtMs, Position = r.Position,
        PoolVersion = r.PoolVersion, IsFree = r.IsFree, Category = r.Category, CategoryName = r.CategoryName, CategoryOrder = r.CategoryOrder,
    };

    private static string SklandMergeKey(GachaRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.Id)) return "id:" + record.Id;
        return "compat:" + record.PoolType + "|" + record.Time + "|" + record.ResourceId + "|" + record.Rank + "|" + record.Position;
    }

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

    /// <summary>把逐条最高稀有度命中的判定分支写入结构化诊断（仅脱敏的卡池/物品官方 ID 与分支，不含 UID、名称外的账号信息或凭据）。</summary>
    private void EmitVerdictDiagnostics(string gameKey, GachaStoredData stored, GachaSummary summary)
    {
        if (_diagnostics == null || !_diagnostics.Enabled || stored == null || summary == null) return;
        try
        {
            var list = new List<DiagnosticEntry>();
            var verdicts = GachaAnalyzer.ExplainVerdicts(gameKey, stored);
            foreach (var v in verdicts)
            {
                list.Add(new DiagnosticEntry
                {
                    Kind = "verdict",
                    Game = gameKey,
                    Interface = "gacha.verdict",
                    PoolId = ApiTraceRedactor.SanitizeIdentifier(v.PoolType, 48),
                    PoolName = NullIfEmpty(ApiTraceRedactor.SanitizeDisplay(v.PoolName, 40)),
                    ResourceId = ApiTraceRedactor.SanitizeIdentifier(v.ResourceId, 48),
                    ItemName = NullIfEmpty(ApiTraceRedactor.SanitizeDisplay(v.Name, 40)),
                    ItemTime = NullIfEmpty(ApiTraceRedactor.SanitizeDisplay(v.Time, 24)),
                    Branch = v.Branch,
                    Note = v.IsFeatured == true ? "featured=true" : v.IsFeatured == false ? "featured=false" : (v.Branch is "ark_standard_pool_no_off_banner" or "ef_standard_pool_no_off_banner") ? "not_applicable" : "featured=unknown",
                });
            }
            list.Add(new DiagnosticEntry
            {
                Kind = "verdict",
                Game = gameKey,
                Interface = "gacha.verdict.summary",
                Branch = "verdict_inventory_summary",
                Note = "tops=" + verdicts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + ";up=" + summary.UpCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + ";off=" + summary.OffBannerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + ";unknown=" + summary.VerdictUnknownCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + ";pools=" + summary.Pools.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       + ";records=" + stored.Records.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
            _diagnostics.AddRange(list);
        }
        catch
        {
            // 诊断失败不影响同步结果
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}



public sealed class GachaImportOutcome
{
    public string GameKey { get; init; } = string.Empty;
    public string Uid { get; init; } = string.Empty;
    public int AddedCount { get; init; }
    public int TotalCount { get; init; }
    public GachaSummary? Summary { get; init; }
}
