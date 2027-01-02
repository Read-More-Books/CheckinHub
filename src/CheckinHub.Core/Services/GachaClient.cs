using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

public sealed class GachaClientResult
{
    public GachaFetchState State { get; set; } = GachaFetchState.Ok;

    public string Message { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public List<GachaRecord> Records { get; set; } = new();

    /// <summary>仅达到单次请求上限且尚未读完时非空；下次用户主动同步从该断点继续。</summary>
    public GachaSyncCursor? NextCursor { get; set; }
}

/// <summary>用户主动同步抽卡记录时的请求预算。默认每页/每池之间留出较大间隔，并把一次同步限制在 100 次请求。</summary>
public sealed class GachaRequestPolicy
{
    public const int DefaultPageSpacingMs = 1000;
    public const int DefaultPoolSpacingMs = 1500;
    public const int DefaultMaxRequestsPerSync = 100;

    public int PageSpacingMs { get; init; } = DefaultPageSpacingMs;
    public int PoolSpacingMs { get; init; } = DefaultPoolSpacingMs;
    public int MaxRequestsPerSync { get; init; } = DefaultMaxRequestsPerSync;
}

/// <summary>抽卡记录拉取：米游社三游戏按 authkey 分页（星铁走独立跃迁协议与入口）；鸣潮按官方唤取协议。</summary>
public sealed class GachaClient
{
    private readonly WuwaCloudEndpointConfig _wuwaCloud;
    private readonly HsrGachaEndpointConfig _hsr;
    private readonly GachaRequestPolicy _policy;

    public GachaClient(WuwaCloudEndpointConfig? wuwaCloud = null, HsrGachaEndpointConfig? hsr = null, GachaRequestPolicy? policy = null)
    {
        _wuwaCloud = wuwaCloud ?? WuwaCloudDefaults.Current;
        _hsr = hsr ?? new HsrGachaEndpointConfig();
        _policy = policy ?? new GachaRequestPolicy();
    }

    private const int PageSize = 20;
    private const string MiHoYoUa =
        "Mozilla/5.0 (Linux; Android 12; Unspecified Device) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/103.0.5060.129 Mobile Safari/537.36 miHoYoBBS/2.106.2";
    private const string WuwaUa =
        "Mozilla/5.0 (Linux; Android 14; wv) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/126.0.6478.122 Mobile Safari/537.36";

    public async Task<GachaClientResult> FetchAsync(
        string gameKey,
        GachaLinkInfo link,
        IReadOnlySet<string> existingIds,
        CancellationToken cancellationToken,
        IProgress<string>? progress = null,
        GachaSyncCursor? resumeCursor = null)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null)
            return new GachaClientResult { State = GachaFetchState.Unsupported, Message = "不支持的游戏" };

        if (rule.AuthKind == "wuwa")
            return await FetchWuwaAsync(rule, link, cancellationToken, progress).ConfigureAwait(false);
        if (rule.GameKey == "hsr")
            return await FetchHsrAsync(rule, link, existingIds, cancellationToken, progress, resumeCursor).ConfigureAwait(false);
        return await FetchMiHoYoAsync(rule, link, existingIds, cancellationToken, progress, resumeCursor).ConfigureAwait(false);
    }

    private static string ExpectedUid(GachaLinkInfo link)
    {
        if (!string.IsNullOrWhiteSpace(link.PlayerId)) return link.PlayerId;
        foreach (var pair in link.Query)
        {
            if (!string.Equals(pair.Key, "role_id", StringComparison.OrdinalIgnoreCase)) continue;
            try { return Uri.UnescapeDataString(pair.Value); } catch { return pair.Value; }
        }
        return string.Empty;
    }

    private static GachaSyncCursor? ValidResume(GachaGameRule rule, GachaLinkInfo link, GachaSyncCursor? cursor)
    {
        if (cursor == null || !string.Equals(cursor.GameKey, rule.GameKey, StringComparison.Ordinal)) return null;
        if (cursor.PoolIndex < 0 || cursor.PoolIndex >= rule.Pools.Count || cursor.Page < 1) return null;
        var uid = ExpectedUid(link);
        // 断点只能用于同一账号；换了账号/链接就从头开始，绝不把上一账号的分页位置混入。
        if (uid.Length == 0 || !string.Equals(uid, cursor.Uid, StringComparison.Ordinal)) return null;
        return cursor;
    }

    private static string MiHoYoGachaBase(string gameKey, bool overseas) => (gameKey, overseas) switch
    {
        ("genshin", false) => "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog",
        ("genshin", true) => "https://public-operation-hk4e-sg.hoyoverse.com/gacha_info/api/getGachaLog",
        ("zzz", false) => "https://public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog",
        _ => "https://public-operation-nap-sg.hoyoverse.com/common/gacha_record/api/getGachaLog",
    };

    private async Task<GachaClientResult> FetchMiHoYoAsync(
        GachaGameRule rule, GachaLinkInfo link, IReadOnlySet<string> existingIds, CancellationToken ct, IProgress<string>? progress, GachaSyncCursor? resumeCursor)
    {
        var result = new GachaClientResult();
        var baseUrl = MiHoYoGachaBase(rule.GameKey, link.Overseas);
        var baseQuery = string.Join("&", link.Query.Select(kv => $"{kv.Key}={kv.Value}"));
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["User-Agent"] = MiHoYoUa,
        };

        string firstError = string.Empty;
        var resume = ValidResume(rule, link, resumeCursor);
        if (resume != null) result.Uid = resume.Uid;
        var requestsUsed = 0;
        var requestLimit = Math.Max(1, _policy.MaxRequestsPerSync);
        for (var poolIndex = resume?.PoolIndex ?? 0; poolIndex < rule.Pools.Count; poolIndex++)
        {
            ct.ThrowIfCancellationRequested();
            var pool = rule.Pools[poolIndex];
            var resumingPool = resume != null && poolIndex == resume.PoolIndex;
            var page = resumingPool ? resume!.Page : 1;
            var endId = resumingPool && !string.IsNullOrWhiteSpace(resume!.EndId) ? resume.EndId : "0";
            progress?.Report(resumingPool && page > 1
                ? $"正在从上次断点继续读取 {pool.Label} · 第 {page} 页"
                : $"正在读取 {pool.Label} · 第 1 页");
            while (page <= 500)
            {
                if (requestsUsed >= requestLimit)
                {
                    result.State = GachaFetchState.Error;
                    result.NextCursor = new GachaSyncCursor { GameKey = rule.GameKey, Uid = result.Uid.Length > 0 ? result.Uid : resume?.Uid ?? string.Empty, PoolIndex = poolIndex, Page = page, EndId = endId };
                    result.Message = $"已达到单次请求上限 {requestLimit} 次，为避免连续请求已暂停；本次已读取 {result.Records.Count} 条（未完整同步）。记录和进度已保留，请稍后再次同步，会从断点继续。";
                    return result;
                }
                var url = $"{baseUrl}?{baseQuery}&gacha_type={Uri.EscapeDataString(pool.PoolType)}&page={page}&size={PageSize}" +
                          (endId != "0" ? $"&end_id={Uri.EscapeDataString(endId)}" : string.Empty);

                requestsUsed++;
                var (response, networkError, httpStatus) = await GetOnceAsync(url, headers, ct).ConfigureAwait(false);
                if (response == null)
                {
                    var limited = httpStatus is 403 or 429;
                    var expired = httpStatus == 401;
                    if (limited)
                    {
                        result.State = GachaFetchState.RateLimited;
                        result.Message = $"官方记录接口返回 HTTP {httpStatus}（拒绝访问或请求过多），已停止本次同步且不会自动重试。请等待一段时间后再手动同步；本次已读取的 {result.Records.Count} 条已保留（未完整同步）";
                        return result;
                    }
                    if (expired)
                    {
                        result.State = GachaFetchState.AuthKeyExpired;
                        result.Message = "抽卡链接已过期或无效（HTTP 401），请重新获取分享链接；已拉取的记录已保留（未完整同步）";
                        return result;
                    }
                    return new GachaClientResult
                    {
                        State = GachaFetchState.NetworkError,
                        Records = result.Records,
                        Uid = result.Uid,
                        Message = result.Records.Count > 0
                            ? "网络异常，已保留已拉取记录（未完整同步），请稍后手动同步"
                            : "网络异常：" + (networkError.Length > 0 ? networkError : "请稍后重试"),
                    };
                }

                var code = response.RetCode;
                var message = response.Message;
                if (code != 0)
                {
                    if (code is -101 or -100 || message.Contains("authkey", StringComparison.OrdinalIgnoreCase))
                    {
                        if (result.Records.Count > 0)
                        {
                            result.State = GachaFetchState.AuthKeyExpired;
                            result.Message = "抽卡链接已过期或无效，已保留本次已拉取的记录";
                            return result;
                        }
                        return new GachaClientResult
                        {
                            State = GachaFetchState.AuthKeyExpired,
                            Message = "抽卡链接已过期或无效，请在游戏内重新打开抽卡记录并复制新的分享链接",
                        };
                    }
                    if (code == -110 || message.Contains("frequently", StringComparison.OrdinalIgnoreCase) || message.Contains("频繁", StringComparison.Ordinal))
                    {
                        // 限流是停止信号，不是“等三秒再试两次”的邀请：立即结束整次同步，保留已读记录，由用户稍后手动触发。
                        result.State = GachaFetchState.RateLimited;
                        result.Message = result.Records.Count > 0
                            ? $"请求过于频繁（{message}）。已停止且不会自动重试，本次已保留 {result.Records.Count} 条记录（未完整同步），请稍后再手动同步"
                            : $"请求过于频繁（{message}）。已停止且不会自动重试，请稍后再手动同步";
                        return result;
                    }
                    if (code != 0)
                    {
                        var err = $"{pool.Label}读取失败：{(message.Length > 0 ? message : "retcode " + code)}";
                        if (poolIndex == 0 && result.Records.Count == 0)
                        {
                            return new GachaClientResult { State = GachaFetchState.Error, Message = err };
                        }
                        if (firstError.Length == 0)
                            firstError = err;
                        break;
                    }
                }

                var list = response.Json?["data"]?["list"] as JsonArray;
                if (list == null || list.Count == 0)
                    break;

                var hitExisting = false;
                string lastId = string.Empty;
                foreach (var item in list)
                {
                    if (item == null)
                        continue;
                    var id = Str(item["id"]);
                    var rawPool = Str(item["gacha_type"]);
                    var poolType = GachaGameCatalog.NormalizePoolType(
                        rule.GameKey, rawPool.Length > 0 ? rawPool : pool.PoolType);
                    var uid = Str(item["uid"]);
                    var record = new GachaRecord
                    {
                        Id = id,
                        PoolType = poolType,
                        Name = Str(item["name"]),
                        ItemType = Str(item["item_type"]),
                        Rank = ReadInt(item["rank_type"]),
                        Time = Str(item["time"]),
                        ResourceId = Str(item["item_id"]),
                        Uid = uid,
                    };
                    result.Records.Add(record);
                    if (result.Uid.Length == 0 && uid.Length > 0)
                        result.Uid = uid;
                    if (id.Length > 0 && existingIds.Contains(id))
                        hitExisting = true;
                    if (id.Length > 0)
                        lastId = id;
                }

                if (list.Count < PageSize || lastId.Length == 0 || lastId == endId || hitExisting)
                    break;
                endId = lastId;
                page++;
                progress?.Report($"正在读取 {pool.Label} · 第 {page} 页 · 已获取 {result.Records.Count} 条");
                if (_policy.PageSpacingMs > 0)
                    await Task.Delay(_policy.PageSpacingMs, ct).ConfigureAwait(false);
            }

            if (poolIndex + 1 < rule.Pools.Count && _policy.PoolSpacingMs > 0)
                await Task.Delay(_policy.PoolSpacingMs, ct).ConfigureAwait(false);
        }

        if (result.Records.Count == 0)
        {
            return new GachaClientResult
            {
                State = firstError.Length > 0 ? GachaFetchState.Error : GachaFetchState.Empty,
                Message = firstError.Length > 0 ? firstError : "未读取到抽卡记录；请确认链接对应账号有记录，或链接是否已过期",
            };
        }

        if (firstError.Length > 0)
        {
            // 有其他卡池成功时保留已读记录，但不能把部分成功说成全部完成；下次会全量补齐。
            result.State = GachaFetchState.Error;
            result.Message = $"部分卡池读取失败：{firstError}。已保留本次取得的 {result.Records.Count} 条记录";
            return result;
        }

        result.State = GachaFetchState.Ok;
        result.Message = $"读取 {result.Records.Count} 条记录";
        return result;
    }

    /// <summary>
    /// 星铁独立读取：官方目前把普通跃迁（11/12/1/2）与联动跃迁（21/22）放在不同入口，分页游标也不与原神共用实现。
    /// 六个池全部成功才标 Ok；任一池报错/超上限/格式不自洽都保留已取记录并标失败，由 GachaService 记 Complete=false。
    /// </summary>
    private async Task<GachaClientResult> FetchHsrAsync(
        GachaGameRule rule, GachaLinkInfo link, IReadOnlySet<string> existingIds, CancellationToken ct, IProgress<string>? progress, GachaSyncCursor? resumeCursor)
    {
        var result = new GachaClientResult();
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json",
            ["User-Agent"] = MiHoYoUa,
        };
        const int maxPagesPerPool = 500;
        var firstError = string.Empty;
        var failed = false;
        var resume = ValidResume(rule, link, resumeCursor);
        string? expectedUid = resume?.Uid;
        if (resume != null) result.Uid = resume.Uid;
        var requestsUsed = 0;
        var requestLimit = Math.Max(1, _policy.MaxRequestsPerSync);
        for (var poolIndex = resume?.PoolIndex ?? 0; poolIndex < rule.Pools.Count; poolIndex++)
        {
            ct.ThrowIfCancellationRequested();
            var pool = rule.Pools[poolIndex];
            var resumingPool = resume != null && poolIndex == resume.PoolIndex;
            var page = resumingPool ? resume!.Page : 1;
            var endId = resumingPool && !string.IsNullOrWhiteSpace(resume!.EndId) ? resume.EndId : "0";
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                if (requestsUsed >= requestLimit)
                {
                    result.State = GachaFetchState.Error;
                    result.NextCursor = new GachaSyncCursor { GameKey = rule.GameKey, Uid = expectedUid ?? string.Empty, PoolIndex = poolIndex, Page = page, EndId = endId };
                    result.Uid = expectedUid ?? string.Empty;
                    result.Message = $"已达到单次请求上限 {requestLimit} 次，为避免连续请求已暂停；本次已读取 {result.Records.Count} 条（未完整同步）。记录和进度已保留，请稍后再次同步，会从断点继续。";
                    return result;
                }
                progress?.Report(resumingPool && page > 1
                    ? $"正在从上次断点继续读取 {pool.Label} · 第 {page} 页"
                    : $"正在读取 {pool.Label} · 第 {page} 页");
                var url = HsrGachaProtocol.BuildPageUrl(_hsr, link.Overseas, link, pool.PoolType, page, PageSize, endId);
                requestsUsed++;
                var (response, networkError, httpStatus) = await GetOnceAsync(url, headers, ct).ConfigureAwait(false);
                if (response == null)
                {
                    if (httpStatus is 403 or 429)
                    {
                        result.State = GachaFetchState.RateLimited;
                        result.Uid = expectedUid ?? string.Empty;
                        result.Message = $"官方记录接口返回 HTTP {httpStatus}（拒绝访问或请求过多），已停止本次同步且不会自动重试，也不会继续后续卡池。请等待一段时间后再手动同步；已读取的 {result.Records.Count} 条已保留（未完整同步）";
                        return result;
                    }
                    return new GachaClientResult
                    {
                        State = httpStatus == 401 ? GachaFetchState.AuthKeyExpired : GachaFetchState.NetworkError,
                        Records = result.Records,
                        Uid = expectedUid ?? string.Empty,
                        Message = httpStatus == 401
                            ? "跃迁链接已过期或无效（HTTP 401），请重新复制完整链接；已拉取的记录已保留（未完整同步）"
                            : result.Records.Count > 0 ? "网络异常，已保留本次已拉取的记录（未完整同步），请稍后手动同步" : "网络异常：" + (networkError.Length > 0 ? networkError : "请稍后重试"),
                    };
                }

                var code = response.RetCode;
                var message = response.Message;
                if (code is -101 or -100 || message.Contains("authkey", StringComparison.OrdinalIgnoreCase))
                {
                    return new GachaClientResult
                    {
                        State = GachaFetchState.AuthKeyExpired,
                        Records = result.Records,
                        Uid = expectedUid ?? string.Empty,
                        Message = result.Records.Count > 0
                            ? "跃迁链接已过期或无效，已保留本次已拉取的记录（未完整同步）"
                            : "跃迁链接已过期或无效，请重新打开官方跃迁历史记录并复制最新完整链接",
                    };
                }
                if (code == -110 || code is 403 or 429 or 1034 or 10035 or 5003 or 10041 || message.Contains("frequently", StringComparison.OrdinalIgnoreCase) || message.Contains("频繁", StringComparison.Ordinal) || message.Contains("限流", StringComparison.Ordinal))
                {
                    // 风控/限流只发这一次：不等待后自动重放、也不继续剩余卡池。
                    return new GachaClientResult
                    {
                        State = GachaFetchState.RateLimited,
                        Records = result.Records,
                        Uid = expectedUid ?? string.Empty,
                        Message = result.Records.Count > 0
                            ? $"官方接口提示请求过于频繁或受限（{(message.Length > 0 ? message : "retcode " + code)}），已停止且不会自动重试，也不会继续后续卡池。已保留本次拉取的 {result.Records.Count} 条记录（未完整同步），请稍后再手动同步"
                            : $"官方接口提示请求过于频繁或受限（{(message.Length > 0 ? message : "retcode " + code)}），已停止且不会自动重试，也不会继续后续卡池，请稍后再手动同步",
                    };
                }
                if (code != 0)
                {
                    failed = true;
                    if (firstError.Length == 0)
                        firstError = $"{pool.Label}读取失败：{(message.Length > 0 ? message : "retcode " + code)}";
                    break;
                }

                var parsed = HsrGachaProtocol.ParsePage(response.Json, pool.PoolType, expectedUid, endId, existingIds);
                if (parsed.Status == HsrPageParseStatus.Malformed || parsed.Records.Count > PageSize)
                {
                    failed = true;
                    if (firstError.Length == 0)
                        firstError = $"{pool.Label}返回的数据无法校验：{(parsed.Error.Length > 0 ? parsed.Error : "单页记录数超过上限")}";
                    break;
                }
                if (parsed.Status == HsrPageParseStatus.Empty)
                    break;
                expectedUid ??= parsed.Uid;
                result.Uid = expectedUid;
                result.Records.AddRange(parsed.Records);
                if (parsed.HitExisting)
                    break;
                if (parsed.Records.Count < PageSize)
                    break;
                if (page >= maxPagesPerPool)
                {
                    failed = true;
                    if (firstError.Length == 0)
                        firstError = $"{pool.Label}超过单次 {maxPagesPerPool} 页上限，未标记为完整同步";
                    break;
                }
                endId = parsed.LastId;
                page++;
                if (_hsr.PageSpacingMs > 0)
                    await Task.Delay(_hsr.PageSpacingMs, ct).ConfigureAwait(false);
            }
            if (poolIndex + 1 < rule.Pools.Count && _hsr.PoolSpacingMs > 0)
                await Task.Delay(_hsr.PoolSpacingMs, ct).ConfigureAwait(false);
        }

        if (result.Records.Count == 0)
        {
            return new GachaClientResult
            {
                State = failed ? GachaFetchState.Error : GachaFetchState.Empty,
                Message = failed ? firstError : "未读取到跃迁记录；请确认该账号在官方记录页有记录，或链接已过期",
            };
        }
        if (failed)
        {
            result.State = GachaFetchState.Error;
            result.Message = $"部分卡池读取失败：{firstError}。已保留本次取得的 {result.Records.Count} 条记录，但本次未完整同步";
            return result;
        }
        result.State = GachaFetchState.Ok;
        result.Message = $"读取 {result.Records.Count} 条记录";
        return result;
    }

    private async Task<GachaClientResult> FetchWuwaAsync(GachaGameRule rule, GachaLinkInfo link, CancellationToken ct, IProgress<string>? progress)
    {
        var result = new GachaClientResult { Uid = link.PlayerId };
        var cfg = _wuwaCloud;
        var url = link.Overseas ? cfg.GlobalApiUrl : cfg.ChinaApiUrl;
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json;charset=UTF-8",
            ["User-Agent"] = WuwaUa,
            ["Accept"] = "application/json",
            ["Accept-Language"] = "zh-CN,zh;q=0.9",
            // 与官方唤取记录页 Axios 发出的浏览器请求保持同源头，避免被网关当成异常客户端。
            ["Origin"] = "https://aki-gm-resources.aki-game.com",
            ["Referer"] = "https://aki-gm-resources.aki-game.com/aki/gacha/index.html",
        };
        // 对照官方 gacha 页面与公开可用的开源实现：
        //   · POST /gacha/record/query 的查询串和 JSON body 使用同一组接口参数（playerId/serverId/recordId/cardPoolId/cardPoolType/languageCode）；
        //   · 一次返回该池全部可见记录，页面自己切片，所以不发未获证实的 page/size。
        // 先前只发 body、不带查询串，网关/接口对首轮请求返回 403；补齐查询串后首轮即为官方页面同构请求。
        // 1–13 是已核验类型；14–20 只做可选探测，探测失败不影响已成功读取的已知池，避免新池有记录却永远读不到。
        var targets = rule.Pools.Select(p => (PoolType: p.PoolType, Label: p.Label, Known: true)).ToList();
        for (var probe = 14; probe <= 20; probe++)
        {
            var codeText = probe.ToString(System.Globalization.CultureInfo.InvariantCulture);
            targets.Add((codeText, $"探测新池类型 {codeText}", false));
        }
        var busyRetries = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < targets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var target = targets[i];
            progress?.Report($"正在拉取记录 · {target.Label}（{i + 1}/{targets.Count}）" + (busyRetries.TryGetValue(target.PoolType, out var waiting) && waiting > 0 ? " · 官方繁忙，自动重试中" : string.Empty));
            var body = WuwaGachaProtocol.BuildQueryJson(link, target.PoolType, cfg);
            var requestUrl = url + "?" + WuwaGachaProtocol.BuildQueryString(link, target.PoolType, cfg);
            var (response, networkError, statusCode) = await PostOnceAsync(requestUrl, body, headers, ct).ConfigureAwait(false);
            if (response == null)
            {
                if (!target.Known) break; // 可选新池探测失败/无数据：保留已成功读取的已知池
                if (statusCode is 403 or 429)
                {
                    return new GachaClientResult
                    {
                        State = GachaFetchState.RateLimited,
                        Records = result.Records,
                        Message = statusCode == 403
                            ? "官方记录接口返回 HTTP 403（拒绝访问）：请稍后重新从官方页面打开一次「唤取记录」再试。"
                            : "官方记录接口返回 HTTP 429（请求过多），请稍后再试。",
                    };
                }
                return new GachaClientResult
                {
                    State = GachaFetchState.NetworkError,
                    Records = result.Records,
                    Message = result.Records.Count > 0 ? "网络异常，已保留已拉取记录" : "网络异常，请检查连接后重试",
                };
            }

            var code = response.Code;
            var message = response.Message;
            if (!WuwaGachaProtocol.IsSuccess(code, message))
            {
                if (!target.Known) break; // 未收录的新类型不被识别：视作没有该类型记录
                var rateLimited = code is 403 or 429 || message.Contains("频繁", StringComparison.Ordinal) || message.Contains("限流", StringComparison.Ordinal) || message.Contains("frequent", StringComparison.OrdinalIgnoreCase) || message.Contains("too many", StringComparison.OrdinalIgnoreCase);
                // 2027-01 实测：云工具刚完成登录后，官方首个查询偶尔以业务码 341 返回；同一短期授权稍后立刻可读。
                // 它是临时上游繁忙，不是授权过期，也不应把错误码原样甩给用户。每个已知池最多再给两次短等待，仍失败才明确报“稍后重试”。
                var transientBusy = code == 341 || string.Equals(message.Trim(), "341", StringComparison.Ordinal);
                if (transientBusy && target.Known && busyRetries.GetValueOrDefault(target.PoolType) < 2)
                {
                    busyRetries[target.PoolType] = busyRetries.GetValueOrDefault(target.PoolType) + 1;
                    await Task.Delay(Math.Max(350, cfg.PoolSpacingMs), ct).ConfigureAwait(false);
                    i--;
                    continue;
                }
                // 限流优先于「首池即过期」的启发式：HTTP 200 里的 429/频繁 不能误导用户重新登录。
                var expired = !rateLimited && !transientBusy && (i == 0 || code is -101 or -100 || message.Contains("record", StringComparison.OrdinalIgnoreCase) && message.Contains("expire", StringComparison.OrdinalIgnoreCase));
                return new GachaClientResult
                {
                    State = rateLimited ? GachaFetchState.RateLimited : expired ? GachaFetchState.AuthKeyExpired : GachaFetchState.Error,
                    Records = result.Records,
                    Message = rateLimited ? "官方接口提示请求过于频繁或被限流，请稍后再试，不要连续重试" : transientBusy ? "官方记录接口暂时繁忙，已自动重试仍未恢复，请稍后重新点「云工具页自动获取」，无需重新登录" : expired ? "唤取记录授权已过期或无效，请回到官方页面再打开一次「唤取记录」" : "官方记录接口本次没有返回可用数据，请稍后再试",
                };
            }

            if (response.Json?["data"] is not JsonArray rows)
            {
                if (!target.Known) break;
                return new GachaClientResult
                {
                    State = GachaFetchState.Error,
                    Records = result.Records,
                    Message = "官方记录接口返回了无法识别的数据，请稍后再试",
                };
            }
            result.Records.AddRange(WuwaGachaProtocol.MapRows(rows, target.PoolType, link.PlayerId));
            if (i + 1 < targets.Count && cfg.PoolSpacingMs > 0)
                await Task.Delay(cfg.PoolSpacingMs, ct).ConfigureAwait(false);
        }

        if (result.Records.Count == 0)
        {
            return new GachaClientResult
            {
                State = GachaFetchState.Empty,
                Message = "没有读取到可显示的唤取记录；请确认该账号在官方记录页有记录",
            };
        }

        result.State = GachaFetchState.Ok;
        result.Message = $"读取 {result.Records.Count} 条记录";
        return result;
    }

    // 抽卡同步只由用户主动触发，每次请求都计费/计风险：不再在传输层自动重试，失败就保留已读记录并交回界面说明原因。
    private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error, int StatusCode)> GetOnceAsync(
        string url, Dictionary<string, string> headers, CancellationToken ct)
    {
        try
        {
            var response = await CheckinHub.Core.Net.HttpUtil.GetAsync(url, headers, ct).ConfigureAwait(false);
            if (response.HttpOk && response.Json != null)
                return (response, string.Empty, response.StatusCode);
            return (null, $"HTTP {response.StatusCode}", response.StatusCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, ex.Message, 0);
        }
    }

    private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error, int StatusCode)> PostOnceAsync(
        string url, string body, Dictionary<string, string> headers, CancellationToken ct)
    {
        try
        {
            var response = await CheckinHub.Core.Net.HttpUtil.PostJsonAsync(url, body, headers, ct).ConfigureAwait(false);
            if (response.HttpOk && response.Json != null)
                return (response, string.Empty, response.StatusCode);
            return (null, $"HTTP {response.StatusCode}", response.StatusCode);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (null, ex.Message, 0);
        }
    }

    private static string Str(JsonNode? node)
    {
        if (node == null)
            return string.Empty;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<string>(out var text))
                    return text ?? string.Empty;
                if (value.TryGetValue<long>(out var number))
                    return number.ToString();
            }
        }
        catch
        {
            // 忽略解析失败
        }
        return node.ToJsonString().Trim('"');
    }

    private static int ReadInt(JsonNode? node)
    {
        if (node == null)
            return 0;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<int>(out var number))
                    return number;
                if (value.TryGetValue<long>(out var longNumber))
                    return (int)longNumber;
                if (value.TryGetValue<string>(out var text) && int.TryParse(text, out var parsed))
                    return parsed;
            }
        }
        catch
        {
            // 忽略解析失败
        }
        return 0;
    }
}
