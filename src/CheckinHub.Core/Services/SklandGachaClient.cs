using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Diagnostics;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Services;

public sealed class SklandGachaBatch
{
    public GachaFetchState State { get; init; } = GachaFetchState.Ok;
    public string Message { get; init; } = string.Empty;
    public string Uid { get; init; } = string.Empty;
    public List<GachaRecord> Records { get; init; } = new();
    public int ArknightsCategoriesQueried { get; init; }
    public int ArknightsPagesFetched { get; init; }
}

/// <summary>可替换传输层，使授权换取、分页、过滤、失败不落盘全部能离线测试；默认实现使用应用统一 HttpUtil。</summary>
public interface ISklandGachaTransport
{
    Task<ApiResponse> SendAsync(HttpMethod method, string url, IReadOnlyDictionary<string, string>? headers = null, string? jsonBody = null, CancellationToken cancellationToken = default);
}

public sealed class HttpSklandGachaTransport : ISklandGachaTransport
{
    public Task<ApiResponse> SendAsync(HttpMethod method, string url, IReadOnlyDictionary<string, string>? headers = null, string? jsonBody = null, CancellationToken cancellationToken = default)
        => HttpUtil.SendAsync(method, url, headers, jsonBody: jsonBody, cancellationToken: cancellationToken);
}

/// <summary>
/// 只用 App 已保存的鹰角登录 token 派生读取抽卡所需的短期角色 token。
/// 方舟：官网通行证 token → U8 role token → 官网 Cookie → 分类/历史；
/// 终末地：官网通行证 token → 账号级绑定 UID → U8 token → 官方记录网页角色/武器接口。
/// 所有派生 token / Cookie 只存在本次调用内存；不保存、不写日志、不放入返回给界面的错误文本。
/// </summary>
public sealed class SklandGachaClient
{
    private const string AsBase = "https://as.hypergryph.com";
    private const string BindingBase = "https://binding-api-account-prod.hypergryph.com";
    private const string ArkBase = "https://ak.hypergryph.com";
    private const string EndfieldBase = "https://ef-webview.hypergryph.com";
    private const string WebAppCode = "be36d44aa36bfb5b";
    private const string UserAgent = "Skland/1.32.1 (com.hypergryph.skland; build:103201004; Android 33; ) Okhttp/4.11.0";
    private const int ArkPageSize = 100;
    private const int MaxPagesPerSource = 1000;

    private readonly ISklandGachaTransport _transport;
    private readonly TimeSpan _pacing;
    private readonly StructuredDiagnostics? _diagnostics;

    public SklandGachaClient(ISklandGachaTransport? transport = null, TimeSpan? pacing = null, StructuredDiagnostics? diagnostics = null)
    {
        _transport = transport ?? new HttpSklandGachaTransport();
        _pacing = pacing ?? TimeSpan.FromMilliseconds(220);
        _diagnostics = diagnostics;
    }

    public async Task<SklandGachaBatch> FetchArknightsAsync(string hgToken, string roleUid, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hgToken) || string.IsNullOrWhiteSpace(roleUid))
                return Fail(GachaFetchState.AuthKeyExpired, "未找到可用的森空岛登录或方舟角色，请先到账号页登录森空岛。");
            progress?.Report("正在验证森空岛登录状态…");
            var websiteToken = await GetWebsiteTokenAsync(hgToken, cancellationToken).ConfigureAwait(false);
            var roleToken = await GetU8TokenAsync(websiteToken, roleUid, "明日方舟", cancellationToken).ConfigureAwait(false);
            var cookie = await GetArknightsCookieAsync(roleToken, cancellationToken).ConfigureAwait(false);

            progress?.Report("正在读取明日方舟寻访分类…");
            var headers = new Dictionary<string, string>
            {
                ["User-Agent"] = UserAgent,
                ["Accept"] = "application/json",
                ["X-Account-Token"] = hgToken,
                ["X-Role-Token"] = roleToken,
                ["Cookie"] = "ak-user-center=" + cookie,
            };
            var catResponse = await SendOkAsync(HttpMethod.Get, ArkBase + "/user/api/inquiry/gacha/cate?uid=" + Uri.EscapeDataString(roleUid), headers, null, "明日方舟寻访分类", cancellationToken).ConfigureAwait(false);
            var categories = SklandGachaParser.ParseArknightsCategories(catResponse.Json);
            // 脱敏分类诊断：只记官方分类 id/展示名与数量，用来确认真实账号到底返回了几个分类。
            _diagnostics?.Add(new DiagnosticEntry
            {
                Kind = "gacha", Game = "arknights", Interface = "gacha.ark.categories",
                Items = categories.Count,
                Branch = categories.Count > 0 ? "ark_categories_parsed" : "ark_categories_empty",
                Note = categories.Count > 0
                    ? Truncate(string.Join("|", categories.Select(c => ApiTraceRedactor.SanitizeIdentifier(c.Id, 40) + "=" + ApiTraceRedactor.SanitizeDisplay(c.Name, 24))), 400)
                    : null,
            });
            if (categories.Count == 0)
                return Fail(GachaFetchState.Empty, "官方暂未返回可查询的寻访分类：可能当前没有寻访记录，或登录态不包含该角色的官网查询权限。");

            var records = new Dictionary<string, GachaRecord>(StringComparer.Ordinal);
            var pagesFetched = 0;
            for (var ci = 0; ci < categories.Count; ci++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var category = categories[ci];
                progress?.Report($"正在读取 {category.Name}（{ci + 1}/{categories.Count}）…");
                string cursorTs = string.Empty;
                long cursorPos = 0;
                var hasCursor = false;
                for (var pageNo = 0; pageNo < MaxPagesPerSource; pageNo++)
                {
                    var url = ArkBase + "/user/api/inquiry/gacha/history?uid=" + Uri.EscapeDataString(roleUid)
                              + "&category=" + Uri.EscapeDataString(category.Id) + "&size=" + ArkPageSize.ToString(CultureInfo.InvariantCulture);
                    if (hasCursor)
                        url += "&gachaTs=" + Uri.EscapeDataString(cursorTs) + "&pos=" + cursorPos.ToString(CultureInfo.InvariantCulture);
                    var response = await SendOkAsync(HttpMethod.Get, url, headers, null, $"明日方舟寻访记录（{category.Name}，第 {pageNo + 1} 页）", cancellationToken).ConfigureAwait(false);
                    pagesFetched++;
                    var page = SklandGachaParser.ParseArknightsHistory(response.Json, category.Id, category.Name, ci + 1);
                    _diagnostics?.Add(new DiagnosticEntry
                    {
                        Kind = "gacha", Game = "arknights", Interface = "gacha.ark.history",
                        Category = ApiTraceRedactor.SanitizeIdentifier(category.Id, 48),
                        Items = page.Records.Count,
                        HasMore = page.HasMore,
                        Cursor = "gachaTs=" + ApiTraceRedactor.SanitizeIdentifier(page.RawLastTimestamp, 24) + ";pos=" + page.RawLastPosition.ToString(CultureInfo.InvariantCulture),
                        PoolId = Truncate(string.Join(",", page.Records.Select(r => ApiTraceRedactor.SanitizeIdentifier(r.PoolType, 48)).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(16)), 300),
                        Branch = "ark_history_page_parsed",
                        Note = "page=" + (pageNo + 1).ToString(CultureInfo.InvariantCulture),
                    });
                    foreach (var record in page.Records) records[record.Id] = record;
                    if (!page.HasMore) break;
                    if (string.IsNullOrWhiteSpace(page.RawLastTimestamp) || page.Records.Count == 0 && page.RawLastTimestamp.Length == 0)
                        throw new SklandGachaParser.ProtocolException("方舟官网分页游标缺失，已停止读取，原有本机记录未改动。");
                    if (hasCursor && page.RawLastTimestamp == cursorTs && page.RawLastPosition == cursorPos)
                        throw new SklandGachaParser.ProtocolException("方舟官网分页游标没有前进，已停止读取，原有本机记录未改动。");
                    cursorTs = page.RawLastTimestamp;
                    cursorPos = page.RawLastPosition;
                    hasCursor = true;
                    if (pageNo + 1 >= MaxPagesPerSource)
                        throw new SklandGachaParser.ProtocolException("方舟官网分页超出安全上限，已停止读取，原有本机记录未改动。");
                    await PaceAsync(cancellationToken).ConfigureAwait(false);
                }
                if (ci + 1 < categories.Count)
                    await PaceAsync(cancellationToken).ConfigureAwait(false);
            }
            if (records.Count == 0)
                return new SklandGachaBatch { State = GachaFetchState.Empty, Uid = roleUid, Message = "官方返回的寻访记录为空：该角色可能尚未抽卡，或记录已超出官方可查询期限。" };
            var list = records.Values.OrderBy(r => r.OccurredAtMs).ThenBy(r => r.Position).ToList();
            progress?.Report($"官方返回 {list.Count} 条记录，正在合并到本机…");
            return new SklandGachaBatch { State = GachaFetchState.Ok, Uid = roleUid, Records = list, ArknightsCategoriesQueried = categories.Count, ArknightsPagesFetched = pagesFetched };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SklandGachaParser.ProtocolException ex)
        {
            _diagnostics?.Add(new DiagnosticEntry { Kind = "gacha", Game = "arknights", Interface = "gacha.ark.read", Branch = "ark_protocol_error", Message = ApiTraceRedactor.SanitizeMessage(ex.Message, 160), Note = "state=" + ex.State });
            return Fail(ex.State, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _diagnostics?.Add(new DiagnosticEntry { Kind = "gacha", Game = "arknights", Interface = "gacha.ark.read", Branch = "ark_network_error", ErrorType = ex.GetType().Name });
            return Fail(GachaFetchState.NetworkError, "读取失败：无法连接官方记录服务或请求超时，请检查网络后重试；原有本机记录未改动。");
        }
        catch (Exception)
        {
            _diagnostics?.Add(new DiagnosticEntry { Kind = "gacha", Game = "arknights", Interface = "gacha.ark.read", Branch = "ark_unexpected_error" });
            return Fail(GachaFetchState.Error, "读取失败：官方返回了无法处理的响应，请稍后重试；原有本机记录未改动。");
        }
    }

    public async Task<SklandGachaBatch> FetchEndfieldAsync(string hgToken, string roleId, string serverId, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(hgToken) || string.IsNullOrWhiteSpace(roleId) || string.IsNullOrWhiteSpace(serverId))
                return Fail(GachaFetchState.AuthKeyExpired, "未找到可用的森空岛登录或终末地角色/区服，请先到账号页登录森空岛并刷新角色。");
            progress?.Report("正在验证森空岛登录状态…");
            var websiteToken = await GetWebsiteTokenAsync(hgToken, cancellationToken).ConfigureAwait(false);
            progress?.Report("正在定位终末地账号绑定…");
            var accountUid = await FindEndfieldAccountUidAsync(websiteToken, roleId, serverId, cancellationToken).ConfigureAwait(false);
            var roleToken = await GetU8TokenAsync(websiteToken, accountUid, "终末地", cancellationToken).ConfigureAwait(false);
            var records = new Dictionary<string, GachaRecord>(StringComparer.Ordinal);
            var sources = new List<(string Label, bool Weapon, string PoolType)>();
            foreach (var type in SklandGachaParser.EndfieldCharacterPoolTypes)
                sources.Add((EndfieldCharacterPoolName(type), false, type));
            sources.Add(("武器申领", true, string.Empty));

            for (var si = 0; si < sources.Count; si++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var source = sources[si];
                progress?.Report($"正在读取终末地 {source.Label}（{si + 1}/{sources.Count}）…");
                string? cursor = null;
                for (var pageNo = 0; pageNo < MaxPagesPerSource; pageNo++)
                {
                    var endpoint = source.Weapon ? "/api/record/weapon" : "/api/record/char";
                    var query = "token=" + Uri.EscapeDataString(roleToken) + "&server_id=" + Uri.EscapeDataString(serverId) + "&lang=zh-cn";
                    if (!source.Weapon)
                        query += "&pool_type=" + Uri.EscapeDataString(source.PoolType);
                    if (cursor != null)
                        query += "&seq_id=" + Uri.EscapeDataString(cursor);
                    var response = await SendOkAsync(HttpMethod.Get, EndfieldBase + endpoint + "?" + query, new Dictionary<string, string> { ["User-Agent"] = UserAgent, ["Accept"] = "application/json" }, null, "终末地官方记录", cancellationToken).ConfigureAwait(false);
                    var page = SklandGachaParser.ParseEndfieldHistory(response.Json, source.Weapon, source.PoolType);
                    _diagnostics?.Add(new DiagnosticEntry
                    {
                        Kind = "gacha", Game = "endfield", Interface = source.Weapon ? "gacha.ef.weapon" : "gacha.ef.char",
                        PoolType = source.PoolType.Length > 0 ? ApiTraceRedactor.SanitizeIdentifier(source.PoolType, 48) : null,
                        PoolId = Truncate(string.Join(",", page.Records.Select(r => ApiTraceRedactor.SanitizeIdentifier(r.PoolType, 48)).Where(p => p.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Take(16)), 300),
                        Items = page.Records.Count,
                        HasMore = page.HasMore,
                        Cursor = "seqId=" + ApiTraceRedactor.SanitizeIdentifier(page.RawLastSequence, 24),
                        Branch = "ef_history_page_parsed",
                        Note = "source=" + (si + 1).ToString(CultureInfo.InvariantCulture) + ";page=" + (pageNo + 1).ToString(CultureInfo.InvariantCulture),
                    });
                    foreach (var record in page.Records) records[record.Id] = record;
                    if (!page.HasMore) break;
                    var next = SklandGachaParser.ParseSequence(page.RawLastSequence);
                    if (next <= 0)
                        throw new SklandGachaParser.ProtocolException($"终末地 {source.Label} 分页游标缺失，已停止读取，原有本机记录未改动。");
                    if (cursor != null && next >= SklandGachaParser.ParseSequence(cursor))
                        throw new SklandGachaParser.ProtocolException($"终末地 {source.Label} 分页游标没有前进，已停止读取，原有本机记录未改动。");
                    cursor = page.RawLastSequence;
                    if (pageNo + 1 >= MaxPagesPerSource)
                        throw new SklandGachaParser.ProtocolException($"终末地 {source.Label} 分页超出安全上限，已停止读取，原有本机记录未改动。");
                    await PaceAsync(cancellationToken).ConfigureAwait(false);
                }
                if (si + 1 < sources.Count)
                    await PaceAsync(cancellationToken).ConfigureAwait(false);
            }
            if (records.Count == 0)
                return new SklandGachaBatch { State = GachaFetchState.Empty, Uid = roleId, Message = "官方返回的寻访记录为空：该角色可能尚未抽卡，或记录已超出官方可查询期限。" };
            var list = records.Values.OrderBy(r => r.OccurredAtMs).ThenBy(r => r.Position).ToList();
            progress?.Report($"官方返回 {list.Count} 条记录，正在合并到本机…");
            return new SklandGachaBatch { State = GachaFetchState.Ok, Uid = roleId, Records = list };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SklandGachaParser.ProtocolException ex)
        {
            _diagnostics?.Add(new DiagnosticEntry { Kind = "gacha", Game = "endfield", Interface = "gacha.ef.read", Branch = "ef_protocol_error", Message = ApiTraceRedactor.SanitizeMessage(ex.Message, 160), Note = "state=" + ex.State });
            return Fail(ex.State, ex.Message);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            _diagnostics?.Add(new DiagnosticEntry { Kind = "gacha", Game = "endfield", Interface = "gacha.ef.read", Branch = "ef_network_error", ErrorType = ex.GetType().Name });
            return Fail(GachaFetchState.NetworkError, "读取失败：无法连接官方记录服务或请求超时，请检查网络后重试；原有本机记录未改动。");
        }
        catch (Exception)
        {
            _diagnostics?.Add(new DiagnosticEntry { Kind = "gacha", Game = "endfield", Interface = "gacha.ef.read", Branch = "ef_unexpected_error" });
            return Fail(GachaFetchState.Error, "读取失败：官方返回了无法处理的响应，请稍后重试；原有本机记录未改动。");
        }
    }

    private async Task<string> GetWebsiteTokenAsync(string hgToken, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new { appCode = WebAppCode, token = hgToken, type = 1 });
        var response = await SendRawAsync(HttpMethod.Post, AsBase + "/user/oauth2/v2/grant", AuthHeaders(), body, cancellationToken).ConfigureAwait(false);
        var data = JsonObjectOrNull(response.Json, "data");
        var token = data == null ? string.Empty : Scalar(data["token"]).Trim();
        if (!IsSuccessStatus(response.Json) || token.Length == 0)
            throw new SklandGachaParser.ProtocolException("森空岛登录状态已无法换取抽卡授权，请到账号页重新登录后再试。", GachaFetchState.AuthKeyExpired);
        return token;
    }

    private async Task<string> GetU8TokenAsync(string websiteToken, string uid, string gameLabel, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new { uid, token = websiteToken });
        var response = await SendRawAsync(HttpMethod.Post, BindingBase + "/account/binding/v1/u8_token_by_uid", new Dictionary<string, string> { ["User-Agent"] = UserAgent, ["Accept"] = "application/json" }, body, cancellationToken).ConfigureAwait(false);
        var data = JsonObjectOrNull(response.Json, "data");
        var token = data == null ? string.Empty : Scalar(data["token"]).Trim();
        if (!IsSuccessStatus(response.Json) || token.Length == 0)
            throw new SklandGachaParser.ProtocolException($"{gameLabel}抽卡授权换取失败，请确认森空岛仍为登录状态并刷新过角色；必要时重新登录。", GachaFetchState.AuthKeyExpired);
        return token;
    }

    private async Task<string> FindEndfieldAccountUidAsync(string websiteToken, string roleId, string serverId, CancellationToken cancellationToken)
    {
        var url = BindingBase + "/account/binding/v1/binding_list?token=" + Uri.EscapeDataString(websiteToken) + "&appCode=endfield";
        var response = await SendOkAsync(HttpMethod.Get, url, new Dictionary<string, string> { ["User-Agent"] = UserAgent, ["Accept"] = "application/json" }, null, "终末地账号绑定", cancellationToken).ConfigureAwait(false);
        if (JsonObjectOrNull(response.Json, "data")?["list"] is not JsonArray apps)
            throw new SklandGachaParser.ProtocolException("终末地账号绑定响应格式异常，请稍后重试。");
        foreach (var appNode in apps)
        {
            if (appNode is not JsonObject app) continue;
            if (app["bindingList"] is not JsonArray bindings) continue;
            foreach (var bindingNode in bindings)
            {
                if (bindingNode is not JsonObject binding) continue;
                var accountUid = Scalar(binding["uid"]).Trim();
                if (accountUid.Length == 0 || binding["roles"] is not JsonArray roles) continue;
                foreach (var roleNode in roles)
                {
                    if (roleNode is not JsonObject role) continue;
                    if (Scalar(role["roleId"]).Trim() != roleId) continue;
                    var roleServer = Scalar(role["serverId"]).Trim();
                    if (roleServer.Length > 0 && roleServer != serverId) continue;
                    return accountUid;
                }
            }
        }
        throw new SklandGachaParser.ProtocolException("未在当前森空岛登录的终末地绑定中找到该角色；请先在账号页重新校验登录态，再刷新抽卡记录。", GachaFetchState.AuthKeyExpired);
    }

    private async Task<string> GetArknightsCookieAsync(string roleToken, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new { token = roleToken });
        var headers = new Dictionary<string, string> { ["User-Agent"] = UserAgent, ["Accept"] = "application/json" };
        var response = await SendRawAsync(HttpMethod.Post, ArkBase + "/user/api/role/login", headers, body, cancellationToken).ConfigureAwait(false);
        if (response.Cookies.TryGetValue("ak-user-center", out var cookie) && !string.IsNullOrWhiteSpace(cookie) && IsSuccessStatus(response.Json))
            return cookie;
        throw new SklandGachaParser.ProtocolException("明日方舟官网登录授权换取失败，请重新登录森空岛后再试。", GachaFetchState.AuthKeyExpired);
    }

    private async Task<ApiResponse> SendOkAsync(HttpMethod method, string url, IReadOnlyDictionary<string, string> headers, string? body, string what, CancellationToken cancellationToken)
    {
        var response = await SendRawAsync(method, url, headers, body, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is 401 or 403)
            throw new SklandGachaParser.ProtocolException($"读取{what}失败：登录授权已失效，请到账号页重新登录后再试。", GachaFetchState.AuthKeyExpired);
        if (!response.HttpOk)
            throw new SklandGachaParser.ProtocolException($"读取{what}失败：官方服务暂时不可用（HTTP {response.StatusCode}），原有本机记录未改动。");
        return response;
    }

    private Task<ApiResponse> SendRawAsync(HttpMethod method, string url, IReadOnlyDictionary<string, string> headers, string? body, CancellationToken cancellationToken)
        => _transport.SendAsync(method, url, headers, body, cancellationToken);

    private Task PaceAsync(CancellationToken cancellationToken) => _pacing <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(_pacing, cancellationToken);

    private static Dictionary<string, string> AuthHeaders() => new() { ["User-Agent"] = UserAgent, ["Accept"] = "application/json" };

    private static SklandGachaBatch Fail(GachaFetchState state, string message) => new() { State = state, Message = message };

    private static string Truncate(string value, int maxLength)
        => string.IsNullOrEmpty(value) ? string.Empty : (value.Length <= maxLength ? value : value[..maxLength]);

    private static string EndfieldCharacterPoolName(string type)
    {
        var shortName = type.StartsWith(SklandGachaParser.CharacterPoolPrefix, StringComparison.Ordinal) ? type[SklandGachaParser.CharacterPoolPrefix.Length..] : type;
        return shortName switch
        {
            "Standard" => "基础寻访",
            "Special" => "特许寻访",
            "Beginner" => "启程寻访",
            "Joint" => "联合寻访",
            "Rerun" => "重构寻访",
            _ => shortName,
        };
    }

    private static JsonObject? JsonObjectOrNull(JsonNode? root, string key)
    {
        try { return root is JsonObject obj ? obj[key] as JsonObject : null; }
        catch { return null; }
    }

    private static bool IsSuccessStatus(JsonNode? root)
    {
        if (root is not JsonObject obj) return false;
        var code = Scalar(obj["code"]).Trim();
        var status = Scalar(obj["status"]).Trim();
        if (code.Length > 0 && code != "0") return false;
        if (status.Length > 0 && status != "0") return false;
        return code.Length > 0 || status.Length > 0;
    }

    private static string Scalar(JsonNode? node)
    {
        if (node is not JsonValue value) return string.Empty;
        if (value.TryGetValue<string>(out var s)) return s ?? string.Empty;
        if (value.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<double>(out var d) && double.IsFinite(d)) return ((long)d).ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<decimal>(out var m)) return m.ToString(CultureInfo.InvariantCulture);
        return string.Empty;
    }
}