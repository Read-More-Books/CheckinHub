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
}

/// <summary>抽卡记录拉取：米游社三游戏按 authkey 分页；鸣潮按唤取分享链接。</summary>
public sealed class GachaClient
{
    private const int PageSize = 20;
    private const string MiHoYoUa =
        "Mozilla/5.0 (Linux; Android 12; Unspecified Device) AppleWebKit/537.36 (KHTML, like Gecko) Version/4.0 Chrome/103.0.5060.129 Mobile Safari/537.36 miHoYoBBS/2.106.2";
    private const string WuwaUa =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko)  KuroGameBox/3.5.0";

    public async Task<GachaClientResult> FetchAsync(
        string gameKey,
        GachaLinkInfo link,
        IReadOnlySet<string> existingIds,
        CancellationToken cancellationToken,
        IProgress<string>? progress = null)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null)
            return new GachaClientResult { State = GachaFetchState.Unsupported, Message = "不支持的游戏" };

        if (rule.AuthKind == "wuwa")
            return await FetchWuwaAsync(rule, link, cancellationToken, progress).ConfigureAwait(false);
        return await FetchMiHoYoAsync(rule, link, existingIds, cancellationToken, progress).ConfigureAwait(false);
    }

    private static string MiHoYoGachaBase(string gameKey, bool overseas) => (gameKey, overseas) switch
    {
        ("genshin", false) => "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog",
        ("genshin", true) => "https://public-operation-hk4e-sg.hoyoverse.com/gacha_info/api/getGachaLog",
        ("hsr", false) => "https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog",
        ("hsr", true) => "https://public-operation-hkrpg-sg.hoyoverse.com/common/hkrpg_gacha_record/api/getGachaLog",
        ("zzz", false) => "https://public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog",
        _ => "https://public-operation-nap-sg.hoyoverse.com/common/gacha_record/api/getGachaLog",
    };

    private async Task<GachaClientResult> FetchMiHoYoAsync(
        GachaGameRule rule, GachaLinkInfo link, IReadOnlySet<string> existingIds, CancellationToken ct, IProgress<string>? progress)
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
        for (var poolIndex = 0; poolIndex < rule.Pools.Count; poolIndex++)
        {
            ct.ThrowIfCancellationRequested();
            var pool = rule.Pools[poolIndex];
            var page = 1;
            var endId = "0";
            progress?.Report($"正在读取 {pool.Label} · 第 1 页");
            while (page <= 500)
            {
                var url = $"{baseUrl}?{baseQuery}&gacha_type={Uri.EscapeDataString(pool.PoolType)}&page={page}&size={PageSize}" +
                          (endId != "0" ? $"&end_id={Uri.EscapeDataString(endId)}" : string.Empty);

                var (response, networkError) = await GetWithRetryAsync(url, headers, ct).ConfigureAwait(false);
                if (response == null)
                {
                    if (result.Records.Count > 0)
                    {
                        result.State = GachaFetchState.NetworkError;
                        result.Message = "网络异常，已保留已拉取记录";
                        return result;
                    }
                    return new GachaClientResult
                    {
                        State = GachaFetchState.NetworkError,
                        Message = "网络异常：" + (networkError.Length > 0 ? networkError : "请稍后重试"),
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
                        var retried = await RetryRateLimitAsync(url, headers, result, ct).ConfigureAwait(false);
                        if (retried == null)
                        {
                            result.State = GachaFetchState.RateLimited;
                            result.Message = "请求过于频繁，已保存已拉取记录，请稍后再试";
                            return result;
                        }
                        response = retried;
                        code = response.RetCode;
                        message = response.Message;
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
                await Task.Delay(350, ct).ConfigureAwait(false);
                if (page % 10 == 0)
                    await Task.Delay(1000, ct).ConfigureAwait(false);
            }

            await Task.Delay(250, ct).ConfigureAwait(false);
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

    private async Task<GachaClientResult> FetchWuwaAsync(GachaGameRule rule, GachaLinkInfo link, CancellationToken ct, IProgress<string>? progress)
    {
        var result = new GachaClientResult { Uid = link.PlayerId };
        var url = link.Overseas
            ? "https://gmserver-api.aki-game2.net/gacha/record/query"
            : "https://gmserver-api.aki-game2.com/gacha/record/query";
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/json;charset=UTF-8",
            ["User-Agent"] = WuwaUa,
            ["Accept"] = "application/json",
        };

        for (var i = 0; i < rule.Pools.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var pool = rule.Pools[i];
            progress?.Report($"正在读取 {pool.Label}（服务器一次返回该池全部可见记录）");
            var body = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["playerId"] = link.PlayerId,
                ["cardPoolType"] = pool.PoolType,
                ["serverId"] = link.ServerId,
                ["languageCode"] = "zh-Hans",
                ["recordId"] = link.RecordId,
            });
            var (response, networkError) = await PostWithRetryAsync(url, body, headers, ct).ConfigureAwait(false);
            if (response == null)
            {
                if (result.Records.Count > 0)
                {
                    result.State = GachaFetchState.NetworkError;
                    result.Message = "网络异常，已保留已拉取记录";
                    return result;
                }
                return new GachaClientResult
                {
                    State = GachaFetchState.NetworkError,
                    Message = "网络异常：" + (networkError.Length > 0 ? networkError : "请稍后重试"),
                };
            }

            var code = response.Code;
            var message = response.Message;
            if (code != 0)
            {
                if (i == 0)
                {
                    return new GachaClientResult
                    {
                        State = GachaFetchState.AuthKeyExpired,
                        Message = "唤取链接已过期或无效：请在游戏内重新打开一次「唤取记录」并复制新的链接"
                                  + (message.Length > 0 ? $"（{message}）" : string.Empty),
                    };
                }
                continue;
            }

            if (response.Json?["data"] is not JsonArray rows)
                continue;
            foreach (var row in rows)
            {
                if (row == null)
                    continue;
                var quality = ReadInt(row["qualityLevel"]);
                if (quality <= 0)
                    continue;
                result.Records.Add(new GachaRecord
                {
                    Id = string.Empty,
                    PoolType = pool.PoolType,
                    Name = Str(row["name"]),
                    ItemType = Str(row["resourceType"]),
                    Rank = quality,
                    Time = Str(row["time"]),
                    ResourceId = Str(row["resourceId"]),
                    Uid = link.PlayerId,
                });
            }

            if (i + 1 < rule.Pools.Count)
                await Task.Delay(250, ct).ConfigureAwait(false);
        }

        if (result.Records.Count == 0)
        {
            return new GachaClientResult
            {
                State = GachaFetchState.Empty,
                Message = "未读取到唤取记录；请确认链接对应账号有记录，或链接是否已过期",
            };
        }

        result.State = GachaFetchState.Ok;
        result.Message = $"读取 {result.Records.Count} 条记录";
        return result;
    }

    private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error)> GetWithRetryAsync(
        string url, Dictionary<string, string> headers, CancellationToken ct)
    {
        string lastError = string.Empty;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var response = await CheckinHub.Core.Net.HttpUtil.GetAsync(url, headers, ct).ConfigureAwait(false);
                if (response.HttpOk && response.Json != null)
                    return (response, string.Empty);
                lastError = $"HTTP {response.StatusCode}";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }

            if (attempt < 2)
                await Task.Delay(800 * (attempt + 1), ct).ConfigureAwait(false);
        }
        return (null, lastError);
    }

    private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error)> PostWithRetryAsync(
        string url, string body, Dictionary<string, string> headers, CancellationToken ct)
    {
        string lastError = string.Empty;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                var response = await CheckinHub.Core.Net.HttpUtil.PostJsonAsync(url, body, headers, ct).ConfigureAwait(false);
                if (response.HttpOk && response.Json != null)
                    return (response, string.Empty);
                lastError = $"HTTP {response.StatusCode}";
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                lastError = ex.Message;
            }

            if (attempt < 2)
                await Task.Delay(800 * (attempt + 1), ct).ConfigureAwait(false);
        }
        return (null, lastError);
    }

    private static async Task<CheckinHub.Core.Net.ApiResponse?> RetryRateLimitAsync(
        string url, Dictionary<string, string> headers, GachaClientResult result, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            await Task.Delay(3000, ct).ConfigureAwait(false);
            try
            {
                var response = await CheckinHub.Core.Net.HttpUtil.GetAsync(url, headers, ct).ConfigureAwait(false);
                if (response.RetCode == 0)
                    return response;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 继续重试
            }
        }
        return null;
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
