using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Services;

/// <summary>
/// 星铁路线 A：用 App 已保存的米游社登录态换取官方跃迁统计凭证（e_hkrpg_token），读取 brief / pool_stat / five_star_list。
/// 不重新走账号登录；同一账号的统计凭证会被加密缓存，命中时不发 badge 请求；
/// 单个读取流程内 badge 换取最多 2 次、stoken 续期最多 1 次，任何限流/风控/结构异常立即停止，绝不循环。
/// </summary>
public sealed class HsrWarpStatsService
{
    private readonly HsrWarpStatsEndpointConfig _config;

    public HsrWarpStatsService(HsrWarpStatsEndpointConfig? config = null)
    {
        _config = config ?? new HsrWarpStatsEndpointConfig();
    }

    public HsrWarpStatsEndpointConfig Config => _config;

    public Task<HsrWarpStatsFetchResult> FetchAsync(
        AccountRecord account,
        string uid,
        string regionHint,
        Func<AccountRecord, CancellationToken, Task<string>>? ensureCookie,
        Func<AccountRecord, CancellationToken, Task<string>>? refreshCookie,
        CancellationToken cancellationToken,
        IProgress<string>? progress = null)
    {
        if (account.Community != Community.MiHoYo)
            return Task.FromResult(Fail(HsrWarpStatsOutcome.NotLoggedIn, "当前不是米游社账号，无法读取星铁五星统计。"));
        var normalizedUid = (uid ?? string.Empty).Trim();
        var region = HsrWarpStatsProtocol.ResolveChinaRegion(normalizedUid, regionHint);
        if (region == null)
            return Task.FromResult(Fail(HsrWarpStatsOutcome.UnsupportedRegion, "当前账号区服不在首版支持范围（仅国服官服/B 服）；不会用其他区服参数猜测读取，本机旧记录未改动。"));
        var fetcher = new Fetcher(_config, account, normalizedUid, region, ensureCookie, refreshCookie, cancellationToken, progress);
        return fetcher.RunAsync();
    }

    private static HsrWarpStatsFetchResult Fail(HsrWarpStatsOutcome outcome, string message)
        => new() { Outcome = outcome, Message = message };

    private sealed class Fetcher
    {
        private readonly HsrWarpStatsEndpointConfig _config;
        private readonly AccountRecord _account;
        private readonly string _uid;
        private readonly string _region;
        private readonly Func<AccountRecord, CancellationToken, Task<string>>? _ensureCookie;
        private readonly Func<AccountRecord, CancellationToken, Task<string>>? _refreshCookie;
        private readonly CancellationToken _ct;
        private readonly IProgress<string>? _progress;
        private string _cookie = string.Empty;
        private string _badgeCookie = string.Empty;
        private bool _reusedSavedBadge;
        private int _badgeRequests;
        private int _cookieRefreshes;
        private int _warpRequests;

        public Fetcher(
            HsrWarpStatsEndpointConfig config, AccountRecord account, string uid, string region,
            Func<AccountRecord, CancellationToken, Task<string>>? ensureCookie,
            Func<AccountRecord, CancellationToken, Task<string>>? refreshCookie,
            CancellationToken ct, IProgress<string>? progress)
        {
            _config = config;
            _account = account;
            _uid = uid;
            _region = region;
            _ensureCookie = ensureCookie;
            _refreshCookie = refreshCookie;
            _ct = ct;
            _progress = progress;
        }

        public async Task<HsrWarpStatsFetchResult> RunAsync()
        {
            try
            {
                _progress?.Report("复用已保存的米游社登录态（不重新登录账号）…");
                _cookie = _ensureCookie != null
                    ? (await _ensureCookie(_account, _ct).ConfigureAwait(false)).Trim()
                    : _account.Secret("cookie").Trim();
                if (_cookie.Length == 0) _cookie = _account.Secret("cookie").Trim();
                if (_cookie.Length == 0)
                    return WithCounts(Fail(HsrWarpStatsOutcome.NotLoggedIn, "当前米游社账号没有可复用的登录态。请先到「账号」页登录一次；之后会复用加密保存的登录会话，不会每次读取都重新登录。"));

                _badgeCookie = LoadSavedBadge();
                if (_badgeCookie.Length > 0)
                {
                    _reusedSavedBadge = true;
                }
                else
                {
                    var badge = await LoginBadgeAsync().ConfigureAwait(false);
                    if (!badge.Ok) return WithCounts(Fail(badge.Outcome, badge.Message));
                }

                _progress?.Report("正在读取五星概览…");
                var briefRequest = await RequestWarpAsync("brief", Array.Empty<KeyValuePair<string, string>>()).ConfigureAwait(false);
                if (briefRequest.Failure != null) return WithCounts(briefRequest.Failure);
                var brief = HsrWarpStatsProtocol.ParseBrief(briefRequest.Root);

                var types = new List<HsrWarpTypeStats>();
                for (var i = 0; i < HsrWarpStatsProtocol.PoolTypes.Count; i++)
                {
                    var (gachaType, key, label) = HsrWarpStatsProtocol.PoolTypes[i];
                    _progress?.Report($"正在读取{label}统计（{i + 1}/{HsrWarpStatsProtocol.PoolTypes.Count}）…");
                    var statsRequest = await RequestWarpAsync("pool_stat", new[] { new KeyValuePair<string, string>("gacha_type", key) }).ConfigureAwait(false);
                    if (statsRequest.Failure != null) return WithCounts(statsRequest.Failure);
                    var poolStats = HsrWarpStatsProtocol.ParsePoolStats(statsRequest.Root, gachaType);

                    var typeStats = new HsrWarpTypeStats { GachaType = gachaType, GachaTypeKey = key, Label = label, PoolStats = poolStats };
                    var versionId = string.Empty;
                    var maxId = string.Empty;
                    for (var page = 0; page < HsrWarpStatsProtocol.MaxFiveStarPages; page++)
                    {
                        var extras = new List<KeyValuePair<string, string>> { new("gacha_type", key) };
                        if (page > 0)
                        {
                            extras.Add(new KeyValuePair<string, string>("version_id", versionId));
                            extras.Add(new KeyValuePair<string, string>("max_id", maxId));
                        }
                        var pageRequest = await RequestWarpAsync("five_star_list", extras).ConfigureAwait(false);
                        if (pageRequest.Failure != null) return WithCounts(pageRequest.Failure);
                        var parsed = HsrWarpStatsProtocol.ParseFiveStarPage(pageRequest.Root, gachaType, page > 0 ? maxId : null);
                        if (!HsrWarpStatsProtocol.SupportsUpVerdict(gachaType))
                            foreach (var hit in parsed.FiveStars) hit.IsUp = null;
                        typeStats.FiveStars.AddRange(parsed.FiveStars);
                        if (parsed.PityReturned && !typeStats.PityReturned)
                        {
                            typeStats.PityReturned = true;
                            typeStats.CurrentPity = parsed.Pity;
                        }
                        typeStats.VersionId = parsed.VersionId;
                        if (!parsed.HasMore) break;
                        if (page == HsrWarpStatsProtocol.MaxFiveStarPages - 1)
                            throw new HsrWarpProtocolException($"{label}五星列表超过 {HsrWarpStatsProtocol.MaxFiveStarPages} 页上限，未覆盖旧快照");
                        versionId = parsed.VersionId;
                        maxId = parsed.NextMaxId;
                    }
                    types.Add(typeStats);
                }

                var snapshot = new HsrWarpStatsSnapshot
                {
                    SchemaVersion = 1,
                    GameKey = "hsr",
                    Source = "official_warp_stats",
                    Uid = _uid,
                    Region = _region,
                    GameBiz = HsrWarpStatsProtocol.GameBiz,
                    FetchedAt = DateTimeOffset.UtcNow,
                    BriefVersionId = brief.VersionId,
                    BriefItems = brief.Items,
                    Types = types,
                };
                var message = $"五星统计已更新：五星 {snapshot.FiveStarCount} 条 · 卡池 {snapshot.PoolStatCount} 个 · 总抽 {snapshot.OfficialTotalPulls}（不含四星、三星逐抽）";
                message += _badgeRequests == 0
                    ? " · 复用已保存登录，本次未重新登录"
                    : " · 复用账号登录换取统计凭证，未重新输入账号密码";
                if (_cookieRefreshes > 0) message += " · 登录态按需续期 1 次";
                return WithCounts(new HsrWarpStatsFetchResult { Outcome = HsrWarpStatsOutcome.Ok, Message = message, Snapshot = snapshot, ReusedSavedBadge = _badgeRequests == 0 && _reusedSavedBadge });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (HsrWarpProtocolException)
            {
                return WithCounts(Fail(HsrWarpStatsOutcome.ProtocolError, "返回的数据无法通过校验。本次未覆盖上次成功统计，本机完整逐抽记录不受影响。"));
            }
            catch (HttpRequestException)
            {
                return WithCounts(Fail(HsrWarpStatsOutcome.NetworkError, "读取五星统计时网络异常。本次未覆盖上次成功统计，稍后可手动重试。"));
            }
        }

        private HsrWarpStatsFetchResult WithCounts(HsrWarpStatsFetchResult result)
        {
            result.BadgeRequestCount = _badgeRequests;
            result.CookieRefreshCount = _cookieRefreshes;
            result.WarpRequestCount = _warpRequests;
            return result;
        }

        private string LoadSavedBadge()
        {
            if (_account.Secret("hsrBadgeUid") != _uid || _account.Secret("hsrBadgeRegion") != _region) return string.Empty;
            var saved = _account.Secret("hsrBadgeCookie");
            return saved.Contains("e_hkrpg_token=", StringComparison.Ordinal) ? saved : string.Empty;
        }

        private void SaveBadge()
        {
            _account.Secrets["hsrBadgeCookie"] = _badgeCookie;
            _account.Secrets["hsrBadgeUid"] = _uid;
            _account.Secrets["hsrBadgeRegion"] = _region;
            _account.Secrets["hsrBadgeAt"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        }

        private string CombinedCookie() => _badgeCookie.Length > 0 ? _cookie + "; " + _badgeCookie : _cookie;

        private async Task<(bool Ok, HsrWarpStatsOutcome Outcome, string Message)> LoginBadgeAsync()
        {
            while (true)
            {
                if (_badgeRequests >= 2)
                    return (false, HsrWarpStatsOutcome.SessionExpired, "已保存的米游社登录本次无法获取统计凭证，且已达到单次读取上限；为避免反复请求已停止。旧记录未改动，请稍后手动重试，或在「账号」页重新登录一次。");
                var body = HsrWarpStatsProtocol.BuildBadgeLoginBody(_uid, _region);
                var headers = HsrWarpStatsProtocol.BuildBadgeHeaders(_cookie, body, HsrWarpStatsProtocol.NowUnixSeconds(), HsrWarpStatsProtocol.NextNonce());
                _badgeRequests++;
                ApiResponse response;
                try
                {
                    response = await HttpUtil.PostJsonAsync(_config.BadgeChinaBaseUrl.TrimEnd('/') + HsrWarpStatsProtocol.BadgeLoginPath, body, headers, _ct).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    return (false, HsrWarpStatsOutcome.NetworkError, "获取统计凭证时网络异常。本次未改动任何记录，稍后可手动重试。");
                }
                if (response.StatusCode is 403 or 429)
                    return (false, HsrWarpStatsOutcome.RateLimited, "统计服务拒绝了这次请求或提示过于频繁，已停止且不会自动重试。请稍后再手动读取。");
                if (!response.HttpOk)
                    return (false, HsrWarpStatsOutcome.NetworkError, "统计服务暂时不可用，已停止且未改动旧记录，请稍后再试。");
                var (code, message) = HsrWarpStatsProtocol.ReadRetcode(response.Json);
                if (code == 0)
                {
                    var badgeCookie = HsrWarpStatsProtocol.BadgeCookieFromResponse(response);
                    if (badgeCookie.Length == 0)
                        return (false, HsrWarpStatsOutcome.ProtocolError, "统计凭证响应不完整，本次未覆盖旧统计。");
                    _badgeCookie = badgeCookie;
                    SaveBadge();
                    return (true, HsrWarpStatsOutcome.Ok, string.Empty);
                }
                if (HsrWarpStatsProtocol.IsVerificationCode(code) || LooksLikeVerification(message))
                    return (false, HsrWarpStatsOutcome.VerificationRequired, "需要先完成安全验证，已停止且不会自动重试或重新登录；请先在米游社完成验证后手动读取。本次未改动旧记录。");
                if (HsrWarpStatsProtocol.IsRateLimitCode(code, message))
                    return (false, HsrWarpStatsOutcome.RateLimited, "请求过于频繁或被限流，已停止且不会自动重试，请稍后再手动读取。");
                if (HsrWarpStatsProtocol.IsInvalidCredentialCode(code) || message.Contains("未登录", StringComparison.Ordinal) || message.Contains("登录失效", StringComparison.Ordinal))
                {
                    // 登录态过期时只用已保存的 stoken 续期一次（不是重新登录账号），续期后仍失败就停。
                    if (_cookieRefreshes == 0 && _refreshCookie != null)
                    {
                        _cookieRefreshes++;
                        string refreshed = string.Empty;
                        try { refreshed = (await _refreshCookie(_account, _ct).ConfigureAwait(false)).Trim(); }
                        catch (HttpRequestException) { refreshed = string.Empty; }
                        if (refreshed.Length > 0 && refreshed != _cookie)
                        {
                            _cookie = refreshed;
                            continue;
                        }
                    }
                    return (false, HsrWarpStatsOutcome.SessionExpired, "已保存的米游社登录需要续期或重新登录，本次未能获取统计凭证。本机旧记录与完整逐抽未改动；不会反复登录或重试，请稍后手动重试，或在「账号」页重新登录一次。");
                }
                return (false, HsrWarpStatsOutcome.ProtocolError, "统计服务返回了暂时无法处理的结果，已停止且未改动旧记录。");
            }
        }

        private async Task<(JsonNode? Root, HsrWarpStatsFetchResult? Failure)> RequestWarpAsync(
            string endpoint, IReadOnlyList<KeyValuePair<string, string>> extras)
        {
            for (var attempt = 0; attempt < 2; attempt++)
            {
                if (_badgeCookie.Length == 0)
                {
                    var login = await LoginBadgeAsync().ConfigureAwait(false);
                    if (!login.Ok) return (null, Fail(login.Outcome, login.Message));
                }
                if (_warpRequests > 0 && _config.RequestSpacingMs > 0)
                    await Task.Delay(_config.RequestSpacingMs, _ct).ConfigureAwait(false);
                await Task.Yield();
                var query = new List<KeyValuePair<string, string>>
                {
                    new("game_biz", HsrWarpStatsProtocol.GameBiz),
                    new("region", _region),
                    new("uid", _uid),
                };
                query.AddRange(extras);
                var queryString = string.Join("&", query.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));
                var url = _config.GachaChinaBaseUrl.TrimEnd('/') + HsrWarpStatsProtocol.WarpRecordPath + "/" + endpoint + "?" + queryString;
                var headers = HsrWarpStatsProtocol.BuildWarpHeaders(CombinedCookie(), query, HsrWarpStatsProtocol.NowUnixSeconds(), HsrWarpStatsProtocol.NextNonce());
                _warpRequests++;
                ApiResponse response;
                try
                {
                    response = await HttpUtil.GetAsync(url, headers, _ct).ConfigureAwait(false);
                }
                catch (HttpRequestException)
                {
                    return (null, Fail(HsrWarpStatsOutcome.NetworkError, "读取五星统计时网络异常。已停止本次读取，旧统计与完整记录未改动。"));
                }
                if (response.StatusCode is 403 or 429)
                    return (null, Fail(HsrWarpStatsOutcome.RateLimited, "请求被拒绝或限流，已停止且不会自动重试，也不会继续后续卡池。请稍后再手动读取。"));
                if (response.StatusCode == 401)
                    return (null, Fail(HsrWarpStatsOutcome.SessionExpired, "统计凭证已失效，已停止且未改动旧记录；请稍后手动重试，或在「账号」页重新登录一次。"));
                if (!response.HttpOk)
                    return (null, Fail(HsrWarpStatsOutcome.NetworkError, "统计服务暂时不可用，已停止且未覆盖旧统计，请稍后再试。"));
                var (code, message) = HsrWarpStatsProtocol.ReadRetcode(response.Json);
                if (code == 0) return (response.Json, null);
                if (HsrWarpStatsProtocol.IsVerificationCode(code) || LooksLikeVerification(message))
                    return (null, Fail(HsrWarpStatsOutcome.VerificationRequired, "需要先完成安全验证，已停止且不会自动重试；请先在米游社完成验证后手动读取。旧统计未改动。"));
                if (HsrWarpStatsProtocol.IsRateLimitCode(code, message))
                    return (null, Fail(HsrWarpStatsOutcome.RateLimited, "请求过于频繁或被限流，已停止且不会自动重试，也不会继续后续卡池；请稍后再手动读取。"));
                if (HsrWarpStatsProtocol.IsInvalidCredentialCode(code) || message.Contains("未登录", StringComparison.Ordinal))
                {
                    if (attempt == 0 && _badgeRequests < 2)
                    {
                        // 只允许重新换取一次统计凭证（使用已保存的登录态）；不能重新走账号登录。
                        _badgeCookie = string.Empty;
                        _reusedSavedBadge = false;
                        var relogin = await LoginBadgeAsync().ConfigureAwait(false);
                        if (relogin.Ok) continue;
                        return (null, Fail(relogin.Outcome, relogin.Message));
                    }
                    return (null, Fail(HsrWarpStatsOutcome.SessionExpired, "统计凭证已失效，本次已停止且不会反复请求。请稍后手动重试，或在「账号」页重新登录一次；旧记录未改动。"));
                }
                return (null, Fail(HsrWarpStatsOutcome.ProtocolError, "统计服务返回了暂时无法处理的结果，已停止且未覆盖旧统计。"));
            }
            return (null, Fail(HsrWarpStatsOutcome.SessionExpired, "统计凭证本次未能恢复，已停止请求；旧统计未改动，请稍后手动重试。"));
        }

        private static bool LooksLikeVerification(string message)
            => message.Contains("验证", StringComparison.Ordinal) || message.Contains("人机", StringComparison.Ordinal)
               || message.Contains("captcha", StringComparison.OrdinalIgnoreCase) || message.Contains("geetest", StringComparison.OrdinalIgnoreCase);

    }
}
