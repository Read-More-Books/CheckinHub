using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Adapters;

/// <summary>网易大神登录接口返回的完整会话。</summary>
public sealed record NeteaseLoginInfo(string Uid, string Token, string Nick);

/// <summary>App 层用官方 WASM 签名组件请求 /v1/web/base/login 后的结果：原始响应体与交换过程中新增的 Cookie。</summary>
public sealed record NeteaseSignedLogin(string Body, IReadOnlyDictionary<string, string> Cookies);

/// <summary>
/// 网易大神（ds.163.com）。
/// 登录：
///   · 扫码：q.reg.163.com 官方二维码协议（getqrcodeid → getGeneralUrlQrcode →
///     qrcodeauthstatus → qrcodeauth → qrcodeSetCookie → inf.ds.163.com 换取 uid + cst）。
///   · 手机号：由 App 的 NeteaseWebLoginForm 内嵌网易官方 URS 登录组件完成，
///     成功后用同一套 inf.ds.163.com 登录响应换取 uid + cst，再经 <see cref="CreateAccount"/> 保存。
/// 签到：
///   走网易超级会员 / 大神 VIP 通宝的网页签到链路（与 vip.ds.163.com 页面一致）：
///   commonAppConfig 取「数值表配置ID」→ vip-currency/info → get-user-sign-in-info →
///   未签到则调用 vip-currency/grant 领取通宝。请求头 GL-CheckSum = SHA1(原始 JSON body + GL-XSRF-TOKEN) 小写 hex。
/// </summary>
public sealed class NeteaseAdapter : ICommunityAdapter
{
    /// <summary>
    /// App 层注入的签名登录交换：在 WebView2 里加载 ds.163.com 的 sig WASM 组件，按真实前端的
    /// GL-ClientType / GL-DeviceId / GL-Nonce / GL-CheckSum 规则签名后 POST /v1/web/base/login。
    /// 桌面浏览器用 WASM 签名，缺省或 md5 回退签名会被服务端当作未登录（code 836）。
    /// 无界面场景（如 Core 探针）为 null 时退回旧的 md5 回退请求。
    /// </summary>
    public static Func<IReadOnlyDictionary<string, string>, CancellationToken, Task<NeteaseSignedLogin?>>? SignedLoginExchange { get; set; }

    /// <summary>
    /// App 层注入的扫码会话交换：参数为已确认登录的二维码 uuid。实现会在 WebView2 里以官方页面同样的
    /// JSONP 方式请求 q.reg.163.com/qrcode/qrcodeSetCookie，让 .163.com Cookie 由浏览器原生保存，
    /// 再用 sig WASM 签名 POST /v1/web/base/login 换取 uid + cst。为 null 时退回 Core 的裸 HTTP 流程。
    /// </summary>
    public static Func<string, IReadOnlyDictionary<string, string>, CancellationToken, Task<NeteaseSignedLogin?>>? SignedQrExchange { get; set; }

    private const string QrBase = "https://q.reg.163.com/qrcode";
    private const string LoginUrl = "https://inf.ds.163.com/v1/web/base/login?csv=1";
    private const string VipCommonConfigUrl = "https://inf-act.ds.163.com/v1/act-web/pageConf/commonAppConfig";
    private const string VipInfoUrl = "https://inf.ds.163.com/v1/web/exp-vip/vip-currency/info";
    private const string VipSignInfoUrl = "https://inf-sign-in.ds.163.com/v1/web/sign-in/get-user-sign-in-info";
    private const string VipGrantUrl = "https://inf.ds.163.com/v1/web/exp-vip/vip-currency/grant";
    private const string VipConfigIdFallback = "6788df9e1c8fe9012c0e8a80";
    private const string VipOrigin = "https://vip.ds.163.com";
    private const string VipReferer = "https://vip.ds.163.com/";
    private const string Referer = "https://ds.163.com/";
    private const string Product = "godlike_web";
    private const string RoleNote = "网易大神未开放网页角色查询，游戏签到暂不可用";

    public Community Community => Community.Netease;

    public bool SupportsQrLogin => true;

    public string ImportHint =>
        "推荐直接使用「手机号登录（官方登录组件）」或「扫码登录」，无需手动导入。如需导入，请粘贴 JSON：" +
        "{\"uid\":\"用户ID\",\"token\":\"cst\",\"cookies\":\"P_INFO=...\"}（cookies 为 ds.163.com 登录后的 Cookie 字符串）。";

    private sealed class QrState
    {
        public string Uuid { get; set; } = string.Empty;

        public bool AuthStage { get; set; }

        public Dictionary<string, string> Cookies { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    // ---------------- 扫码登录 ----------------

    public async Task<QrLoginSession> BeginQrLoginAsync(CancellationToken cancellationToken)
    {
        var state = new QrState();
        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var url = $"{QrBase}/getqrcodeid/?product={Product}&callback={Callback(ts)}";
        var response = await HttpUtil.SendAsync(HttpMethod.Get, url, QrHeaders(state.Cookies), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        MergeCookies(state, response);
        if (response.StatusCode != 200)
            throw new InvalidOperationException($"网易大神二维码创建失败（HTTP {response.StatusCode}）");

        var root = ParseJsonp(response.Body);
        var detail = root?["content"];
        if (detail is JsonValue contentValue && contentValue.TryGetValue<string>(out var contentText))
        {
            try
            {
                detail = JsonNode.Parse(contentText);
            }
            catch
            {
                detail = null;
            }
        }

        var uuid = NodeStr(detail, "l", "i");
        if (uuid.Length == 0)
            throw new InvalidOperationException("网易大神二维码创建失败：未获取到二维码标识");
        state.Uuid = uuid;

        var image = await DownloadQrImageAsync(uuid, cancellationToken).ConfigureAwait(false);
        return new QrLoginSession
        {
            Id = uuid,
            ImageBytes = image,
            Hint = "请打开网易大神 App，使用「扫一扫」扫描上方二维码；二维码有效期约 3 分钟",
            State = state,
        };
    }

    public async Task<QrPollResult> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken)
    {
        if (session.State is not QrState state || state.Uuid.Length == 0)
            return QrPollResult.Of(QrPollState.Failed, "扫码会话无效，请刷新二维码");

        if (!state.AuthStage)
        {
            var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var url = $"{QrBase}/qrcodeauthstatus?product={Product}&uuid={Uri.EscapeDataString(state.Uuid)}&callback={Callback(ts)}";
            var response = await HttpUtil.SendAsync(HttpMethod.Get, url, QrHeaders(state.Cookies), cancellationToken: cancellationToken)
                .ConfigureAwait(false);
            MergeCookies(state, response);
            if (response.StatusCode != 200)
                return QrPollResult.Of(QrPollState.Failed, $"扫码状态查询失败（HTTP {response.StatusCode}）");

            var root = ParseJsonp(response.Body);
            var code = FirstNonEmpty(NodeStr(root, "retCode"), NodeStr(root, "code"));
            switch (code)
            {
                case "408":
                    return QrPollResult.Of(QrPollState.Pending, "等待扫码…");
                case "404":
                case "401":
                    return QrPollResult.Of(QrPollState.Expired, "二维码已过期，请刷新");
                case "409":
                case "200":
                case "201":
                    state.AuthStage = true;
                    break;
                default:
                    return QrPollResult.Of(QrPollState.Failed, code.Length == 0
                        ? "扫码状态查询返回了未知内容，请刷新二维码"
                        : $"扫码状态查询失败（retCode {code}）");
            }
        }

        var authTs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var authUrl = $"{QrBase}/qrcodeauth?product={Product}&uuid={Uri.EscapeDataString(state.Uuid)}&newQrCode=1&callback={Callback(authTs)}";
        var authResponse = await HttpUtil.SendAsync(HttpMethod.Get, authUrl, QrHeaders(state.Cookies), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        MergeCookies(state, authResponse);
        if (authResponse.StatusCode != 200)
            return QrPollResult.Of(QrPollState.Failed, $"扫码确认状态查询失败（HTTP {authResponse.StatusCode}）");

        var authRoot = ParseJsonp(authResponse.Body);
        var authCode = FirstNonEmpty(NodeStr(authRoot, "retCode"), NodeStr(authRoot, "code"));
        switch (authCode)
        {
            case "408":
            case "409":
            case "201":
                return QrPollResult.Of(QrPollState.Scanned, "已扫码，请在网易大神 App 中确认登录");
            case "200":
                return QrPollResult.Of(QrPollState.Confirmed, "已确认登录，正在保存凭据…");
            case "404":
            case "401":
                return QrPollResult.Of(QrPollState.Expired, "二维码已过期，请刷新");
            default:
                return QrPollResult.Of(QrPollState.Failed, authCode.Length == 0
                    ? "扫码确认状态返回了未知内容，请刷新二维码"
                    : $"扫码确认状态异常（retCode {authCode}）");
        }
    }

    public async Task<AccountRecord> CompleteQrLoginAsync(QrLoginSession session, QrPollResult result, CancellationToken cancellationToken)
    {
        if (session.State is not QrState currentState || currentState.Uuid.Length == 0)
            throw new InvalidOperationException("扫码会话无效，请刷新二维码后重新扫码");

        if (SignedQrExchange is { } signedQr)
        {
            var signed = await signedQr(
                currentState.Uuid,
                new Dictionary<string, string>(currentState.Cookies, StringComparer.OrdinalIgnoreCase),
                cancellationToken).ConfigureAwait(false);
            if (signed == null)
                throw new InvalidOperationException("网易扫码登录换取会话失败，请重新扫码");

            var merged = new Dictionary<string, string>(signed.Cookies, StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in currentState.Cookies)
            {
                if (!merged.ContainsKey(name))
                    merged[name] = value;
            }

            merged.TryGetValue("GOD_UUID", out var signedUid);
            var signedInfo = ParseLoginResponse(signed.Body, out var signedMessage, signedUid ?? string.Empty);
            if (signedInfo == null)
                throw new InvalidOperationException(signedMessage.Length > 0 ? signedMessage : "网易扫码登录失败，请重新扫码");

            return CreateAccount(signedInfo.Uid, signedInfo.Token, signedInfo.Nick, CookieHeader(merged));
        }

        var cookies = await FetchQrSessionCookiesAsync(session, cancellationToken).ConfigureAwait(false);
        var (info, message) = await ExchangeTicketAsync(cookies, cancellationToken, attempts: 2).ConfigureAwait(false);
        if (info == null)
            throw new InvalidOperationException(message);

        return CreateAccount(info.Uid, info.Token, info.Nick, CookieHeader(cookies));
    }

    /// <summary>
    /// 扫码确认后向网易换取会话 Cookie（GET qrcodeSetCookie），返回整次扫码累计的 Cookie 副本。
    /// App 层把这份 Cookie 注入 WebView2，再用官方 WASM 签名组件完成 /v1/web/base/login 的登录态交换。
    /// </summary>
    public async Task<Dictionary<string, string>> FetchQrSessionCookiesAsync(QrLoginSession session, CancellationToken cancellationToken)
    {
        if (session.State is not QrState state || state.Uuid.Length == 0)
            throw new InvalidOperationException("扫码会话无效，请刷新二维码后重新扫码");

        var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var url = $"{QrBase}/qrcodeSetCookie?product={Product}&uuid={Uri.EscapeDataString(state.Uuid)}" +
                  $"&url=https%3A%2F%2Fds.163.com&url2=https%3A%2F%2Fds.163.com&callback={Callback(ts)}";
        var response = await HttpUtil.SendAsync(HttpMethod.Get, url, QrHeaders(state.Cookies), cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        MergeCookies(state, response);
        if (response.StatusCode != 200)
            throw new InvalidOperationException($"登录凭据换取失败（HTTP {response.StatusCode}）");

        return new Dictionary<string, string>(state.Cookies, StringComparer.OrdinalIgnoreCase);
    }

    // ---------------- 账号构造与校验 ----------------

    /// <summary>把网易登录接口拿到的真实 uid / cst 会话构造成账号记录（供 App 的官方组件登录窗口调用）。</summary>
    public AccountRecord CreateAccount(string uid, string token, string nickname, string cookies)
    {
        return new AccountRecord
        {
            Community = Community.Netease,
            Identity = uid,
            DisplayName = string.IsNullOrWhiteSpace(nickname) ? "网易大神账号" : nickname.Trim(),
            Secrets = new Dictionary<string, string>
            {
                ["uid"] = uid,
                ["token"] = token,
                ["cookies"] = cookies ?? string.Empty,
            },
            Meta = new Dictionary<string, string> { ["roleError"] = RoleNote },
        };
    }

    public async Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var cookies = ParseCookieHeader(account.Secret("cookies"));
        if (cookies.Count == 0)
            return SessionCheck.Fail("缺少网易登录会话（cookies），请重新登录");

        var (info, message) = await ExchangeTicketAsync(cookies, cancellationToken, attempts: 2).ConfigureAwait(false);
        if (info == null)
            return SessionCheck.Fail(message);

        account.Secrets["cookies"] = CookieHeader(cookies);
        account.Secrets["token"] = info.Token;
        account.Secrets["uid"] = info.Uid;
        if (info.Nick.Length > 0)
            account.DisplayName = info.Nick;
        account.Meta["roleError"] = RoleNote;

        return SessionCheck.Ok(account.DisplayName, info.Uid, Array.Empty<RoleInfo>());
    }

    public async Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken)
    {
        var text = (rawText ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;

        JsonObject? obj;
        try
        {
            obj = JsonNode.Parse(text) as JsonObject;
        }
        catch
        {
            obj = null;
        }

        if (obj == null)
            throw new InvalidOperationException("无法识别的凭据格式：请粘贴包含 uid、token、cookies 的 JSON");

        var uid = FirstNonEmpty(NodeStr(obj, "uid"), NodeStr(obj, "userId"), NodeStr(obj, "user_id"));
        var token = FirstNonEmpty(NodeStr(obj, "token"), NodeStr(obj, "cst"));
        var nick = FirstNonEmpty(NodeStr(obj, "nick"), NodeStr(obj, "nickname"), NodeStr(obj, "displayName"));

        string cookies;
        if (obj["cookies"] is JsonObject cookieObject)
        {
            var pairs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in cookieObject)
                pairs[name] = Scalar(value);
            cookies = CookieHeader(pairs);
        }
        else
        {
            cookies = FirstNonEmpty(NodeStr(obj, "cookies"), NodeStr(obj, "cookie"));
        }

        if (uid.Length == 0)
            throw new InvalidOperationException("凭据缺少 uid");
        if (cookies.Length == 0)
            throw new InvalidOperationException("凭据缺少 cookies：仅凭 cst 无法完成登录态校验，请重新登录或提供完整的 cookies");

        var account = CreateAccount(uid, token, nick, cookies);
        var check = await ValidateAsync(account, cancellationToken).ConfigureAwait(false);
        if (!check.Valid)
            throw new InvalidOperationException(check.Message.Length > 0 ? check.Message : "网易大神登录态校验失败");
        if (!string.IsNullOrWhiteSpace(check.DisplayName))
            account.DisplayName = check.DisplayName;
        if (!string.IsNullOrWhiteSpace(check.Identity))
            account.Identity = check.Identity;
        return account;
    }

    // ---------------- 签到 ----------------

    /// <summary>
    /// 网易大神 / 超级会员每日通宝签到（与 vip.ds.163.com 页面同一套接口）。
    /// 先查当天是否已签，未签才领取，已签如实返回；接口错误原样报告，不伪造成功。
    /// </summary>
    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        CheckinOutcome outcome;
        try
        {
            var cookies = ParseCookieHeader(account.Secret("cookies"));
            if (cookies.Count == 0)
                return new[] { Fail(account, "网易大神签到失败：缺少登录会话（cookies），请重新登录") };

            var xsrf = cookies.TryGetValue("GL-XSRF-TOKEN", out var xsrfValue) ? xsrfValue : string.Empty;
            if (xsrf.Length == 0)
                return new[] { Fail(account, "网易大神签到失败：登录会话缺少 GL-XSRF-TOKEN，请重新登录") };

            var deviceId = account.Meta.TryGetValue("deviceId", out var metaDeviceId) && !string.IsNullOrWhiteSpace(metaDeviceId)
                ? metaDeviceId
                : Guid.NewGuid().ToString();
            var uid = cookies.TryGetValue("GOD_UUID", out var cookieUid) && cookieUid.Length > 0 ? cookieUid : account.Secret("uid");
            var cookieHeader = CookieHeader(cookies);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            var ct = cts.Token;

            async Task<(JsonObject? Json, int Status)> PostAsync(string url, string json)
            {
                var headers = new Dictionary<string, string>
                {
                    ["User-Agent"] = HttpUtil.BrowserUserAgent,
                    ["Accept"] = "application/json, text/plain, */*",
                    ["Accept-Language"] = "zh-CN,zh;q=0.9",
                    ["Origin"] = VipOrigin,
                    ["Referer"] = VipReferer,
                    ["Cookie"] = cookieHeader,
                    ["GL-ClientType"] = "60",
                    ["GL-DeviceId"] = deviceId,
                    ["GL-Uid"] = uid,
                    ["GL-X-XSRF-TOKEN"] = xsrf,
                    ["GL-CheckSum"] = Sha1Hex(json + xsrf),
                };
                var response = await HttpUtil.PostJsonAsync(url, json, headers, ct).ConfigureAwait(false);
                return (response.Json as JsonObject, response.StatusCode);
            }

            // 1) 取当前生效的「数值表配置ID」（网页每次加载都会先查这个配置）。
            var (configRoot, configStatus) = await PostAsync(
                VipCommonConfigUrl, "{\"id\":\"6788b5878b20930e40aa7799\"}").ConfigureAwait(false);
            var configId = ExtractVipConfigId(configRoot);
            if (configId.Length == 0)
                configId = VipConfigIdFallback;

            // 2) 查询通宝账户信息（校验登录态与活动资格）。
            var infoBody = "{\"configId\":" + JsonString(configId) + ",\"appKey\":\"dashen\"}";
            var (infoRoot, infoStatus) = await PostAsync(VipInfoUrl, infoBody).ConfigureAwait(false);
            var infoCode = NodeStr(infoRoot, "code");
            if (infoRoot == null)
            {
                outcome = Fail(account, $"网易大神签到失败：通宝账户接口返回异常（HTTP {infoStatus}）");
            }
            else if (infoCode.Length > 0 && infoCode != "200")
            {
                outcome = Fail(account, "网易大神签到失败：" + DescribeVipError(infoRoot));
            }
            else
            {
                // 3) 查询今日是否已签到。
                var signInfoBody = "{\"bizId\":" + JsonString(configId) + ",\"periodType\":\"MONTH\",\"bizType\":\"VIP_CURRENCY\"}";
                var (signRoot, signStatus) = await PostAsync(VipSignInfoUrl, signInfoBody).ConfigureAwait(false);
                var signResult = signRoot?["result"] as JsonObject;
                if (signResult == null)
                {
                    outcome = Fail(account, $"网易大神签到失败：签到状态接口返回异常（HTTP {signStatus}）"
                                            + (signRoot == null ? string.Empty : "：" + DescribeVipError(signRoot)));
                }
                else
                {
                    var todaySigned = NodeStr(signResult, "todaySignIned") is "true" or "True";
                    var signedDays = NodeStr(signResult, "signInedDays");
                    if (todaySigned)
                    {
                        outcome = Outcome(account, true, already: true,
                            signedDays.Length > 0 ? $"今日已签到（本月已签 {signedDays} 天）" : "今日已签到");
                    }
                    else
                    {
                        // 4) 领取今日通宝。ext 的值是 JSON 字符串，必须保持与网页一致的转义，否则签名不匹配（code 825）。
                        var ext = "{\"giftGetPage\":\"vip_benefits_page\",\"url\":\"https://vip.ds.163.com/landing/\"}";
                        var grantBody = "{\"configId\":" + JsonString(configId) + ",\"appKey\":\"dashen\",\"ext\":" + JsonString(ext) + "}";
                        var (grantRoot, grantStatus) = await PostAsync(VipGrantUrl, grantBody).ConfigureAwait(false);
                        var grantCode = NodeStr(grantRoot, "code");
                        var grantError = NodeStr(grantRoot, "errmsg");
                        if (grantRoot != null && grantCode == "200")
                        {
                            var amount = NodeStr(grantRoot["result"], "grantedAmount");
                            outcome = Outcome(account, true, already: false,
                                amount.Length > 0 ? $"签到成功，获得 {amount} 通宝" : "签到成功");
                        }
                        else if (grantError.Contains("已签到") || grantError.Contains("已领取") || grantError.Contains("重复"))
                        {
                            outcome = Outcome(account, true, already: true, grantError);
                        }
                        else
                        {
                            outcome = Fail(account, "网易大神签到失败："
                                + (grantRoot == null ? $"领奖接口返回异常（HTTP {grantStatus}）" : DescribeVipError(grantRoot)));
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            outcome = Fail(account, "网易大神签到请求失败：" + ex.Message);
        }

        return new[] { outcome };
    }

    public bool IsGameSupported(string gameKey, string gameName) => false;

    private static string ExtractVipConfigId(JsonNode? root)
    {
        if (root?["result"]?["itemList"] is JsonArray items)
        {
            foreach (var item in items)
            {
                if (NodeStr(item, "name") != "数值表配置ID")
                    continue;
                var content = NodeStr(item, "content");
                if (content.Length > 0)
                    return content;
            }
        }

        return string.Empty;
    }

    private static string DescribeVipError(JsonNode? root)
    {
        var message = FirstNonEmpty(NodeStr(root, "errmsg"), NodeStr(root, "message"), NodeStr(root, "msg"));
        var code = FirstNonEmpty(NodeStr(root, "code"), NodeStr(root, "retCode"));
        if (message.Length > 0)
            return code.Length > 0 ? $"{message}（code {code}）" : message;
        return code.Length > 0 ? $"code {code}" : "接口返回异常";
    }

    /// <summary>最小 JSON 字符串转义：只转义 JSON 必需的字符，不把引号写成 \\u0022（否则 GL-CheckSum 对不上）。</summary>
    private static string JsonString(string value)
    {
        var sb = new StringBuilder(value.Length + 16);
        sb.Append('"');
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '"':
                    sb.Append("\\\"");
                    break;
                case '\\':
                    sb.Append("\\\\");
                    break;
                case '\n':
                    sb.Append("\\n");
                    break;
                case '\r':
                    sb.Append("\\r");
                    break;
                case '\t':
                    sb.Append("\\t");
                    break;
                default:
                    if (ch < 0x20)
                        sb.Append($"\\u{(int)ch:x4}");
                    else
                        sb.Append(ch);
                    break;
            }
        }

        sb.Append('"');
        return sb.ToString();
    }

    private static string Sha1Hex(string text)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static CheckinOutcome Outcome(AccountRecord account, bool success, bool already, string message) => new()
    {
        AccountId = account.Id,
        Community = Community.Netease,
        AccountName = account.DisplayName,
        Step = "大神每日签到",
        Game = "网易大神",
        Success = success,
        AlreadySigned = already,
        Message = message,
    };

    private static CheckinOutcome Fail(AccountRecord account, string message) => Outcome(account, false, false, message);

    // ---------------- 登录接口解析 ----------------

    /// <summary>
    /// 解析 POST https://inf.ds.163.com/v1/web/base/login?csv=&lt;版本&gt; 的响应。
    /// 只有同时拿到 uid 与 cst（token）才算登录成功；uid 也可以来自浏览器里的 GOD_UUID Cookie（cookieUid）。
    /// 失败时 message 给出接口原始提示。
    /// </summary>
    public static NeteaseLoginInfo? ParseLoginResponse(string body, out string message, string cookieUid = "")
    {
        message = string.Empty;
        JsonNode? root;
        try
        {
            root = JsonNode.Parse((body ?? string.Empty).TrimStart('\uFEFF'));
        }
        catch
        {
            message = "网易登录接口返回了无法解析的内容";
            return null;
        }

        if (root is not JsonObject rootObject)
        {
            message = "网易登录接口返回格式异常";
            return null;
        }

        var result = rootObject["result"] as JsonObject ?? rootObject;
        var user = result["user"] as JsonObject ?? result["userInfo"] as JsonObject ?? result;
        var uid = FirstNonEmpty(
            NodeStr(user, "uid"), NodeStr(user, "userId"), NodeStr(result, "uid"),
            NodeStr(rootObject, "uid"), NodeStr(result, "user", "uid"), NodeStr(result, "userInfo", "uid"),
            NodeStr(rootObject, "data", "uid"), (cookieUid ?? string.Empty).Trim());
        var token = FirstNonEmpty(
            NodeStr(result, "cst"), NodeStr(result, "token"),
            NodeStr(rootObject, "cst"), NodeStr(rootObject, "token"),
            NodeStr(result, "user", "cst"), NodeStr(result, "user", "token"));
        var nick = FirstNonEmpty(
            NodeStr(user, "nick"), NodeStr(user, "nickname"), NodeStr(user, "nickName"),
            NodeStr(result, "nick"), NodeStr(result, "nickname"), NodeStr(result, "user", "nick"));
        if (uid.Length > 0 && token.Length > 0)
            return new NeteaseLoginInfo(uid, token, nick);

        var err = FirstNonEmpty(NodeStr(rootObject, "errmsg"), NodeStr(rootObject, "message"), NodeStr(rootObject, "msg"));
        var code = NodeStr(rootObject, "code");
        if (err.Length > 0)
        {
            message = code.Length > 0 ? $"网易登录未完成（code {code}）：{err}" : "网易登录未完成：" + err;
        }
        else
        {
            message = "网易登录未完成：接口未返回 uid / cst";
        }

        return null;
    }

    private static async Task<(NeteaseLoginInfo? Info, string Message)> ExchangeTicketAsync(
        Dictionary<string, string> cookies, CancellationToken cancellationToken, int attempts = 1)
    {
        var lastMessage = "网易登录未完成：接口未返回 uid / cst";
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            if (attempt > 0)
                await Task.Delay(700, cancellationToken).ConfigureAwait(false);

            if (SignedLoginExchange is { } signedExchange)
            {
                NeteaseSignedLogin? signed;
                try
                {
                    signed = await signedExchange(new Dictionary<string, string>(cookies, StringComparer.OrdinalIgnoreCase), cancellationToken)
                        .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    lastMessage = "请求网易登录接口失败：" + ex.Message;
                    continue;
                }

                if (signed == null)
                {
                    lastMessage = "网易安全组件未能完成签名登录，请重试";
                    continue;
                }

                foreach (var (name, value) in signed.Cookies)
                    cookies[name] = value;

                cookies.TryGetValue("GOD_UUID", out var signedUid);
                var signedInfo = ParseLoginResponse(signed.Body, out var signedMessage, signedUid ?? string.Empty);
                if (signedInfo != null)
                    return (signedInfo, string.Empty);
                lastMessage = signedMessage;
                continue;
            }

            var xsrf = cookies.TryGetValue("GL-XSRF-TOKEN", out var xsrfValue) ? xsrfValue : string.Empty;
            var headers = new Dictionary<string, string>
            {
                ["User-Agent"] = HttpUtil.BrowserUserAgent,
                ["Accept"] = "application/json, text/plain, */*",
                ["Origin"] = "https://ds.163.com",
                ["Referer"] = Referer,
                ["Content-Type"] = "application/json;charset=UTF-8",
                ["GL-ClientType"] = "61",
                ["GL-DeviceId"] = "7b1c2f4e-4a9d-4e0a-9c3b-8d5a6f0e1c2d",
                ["GL-Nonce"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
                ["GL-CheckSum"] = Md5Hex("null" + xsrf),
                ["GL-Uid"] = cookies.TryGetValue("GOD_UUID", out var godUid) ? godUid : string.Empty,
                ["GL-X-XSRF-TOKEN"] = xsrf,
            };
            var cookie = CookieHeader(cookies);
            if (cookie.Length > 0)
                headers["Cookie"] = cookie;

            ApiResponse response;
            try
            {
                response = await HttpUtil.SendAsync(HttpMethod.Post, LoginUrl, headers, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return (null, "请求网易登录接口失败：" + ex.Message);
            }

            foreach (var (name, value) in response.Cookies)
                cookies[name] = value;

            if (response.StatusCode != 200)
            {
                lastMessage = $"网易登录接口返回 HTTP {response.StatusCode}";
                continue;
            }

            cookies.TryGetValue("GOD_UUID", out var cookieUid);
            var info = ParseLoginResponse(response.Body, out var message, cookieUid ?? string.Empty);
            if (info != null)
                return (info, string.Empty);
            lastMessage = message;
        }

        return (null, lastMessage);
    }

    private static async Task<byte[]> DownloadQrImageAsync(string uuid, CancellationToken cancellationToken)
    {
        var url = $"{QrBase}/getGeneralUrlQrcode?uuid={Uri.EscapeDataString(uuid)}&size=200" +
                  $"&url=https%3A%2F%2Fds.163.com&url2=https%3A%2F%2Fds.163.com&product={Product}";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.TryAddWithoutValidation("User-Agent", HttpUtil.BrowserUserAgent);
        request.Headers.TryAddWithoutValidation("Referer", Referer);
        using var response = await HttpUtil.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException($"网易大神二维码图片下载失败（HTTP {(int)response.StatusCode}）");

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        var isPng = bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        var isJpeg = bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8;
        if (!isPng && !isJpeg)
            throw new InvalidOperationException("网易大神二维码图片下载失败：返回内容不是图片");
        return bytes;
    }

    // ---------------- HTTP / JSON 小工具 ----------------

    private static Dictionary<string, string> QrHeaders(IReadOnlyDictionary<string, string> cookies)
    {
        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = HttpUtil.BrowserUserAgent,
            ["Accept"] = "*/*",
            ["Referer"] = Referer,
        };
        var cookie = CookieHeader(cookies);
        if (cookie.Length > 0)
            headers["Cookie"] = cookie;
        return headers;
    }

    private static string Callback(long ts) => $"_jp{ts}";

    private static void MergeCookies(QrState state, ApiResponse response)
    {
        foreach (var (name, value) in response.Cookies)
            state.Cookies[name] = value;
    }

    private static string CookieHeader(IReadOnlyDictionary<string, string> cookies)
        => cookies.Count == 0 ? string.Empty : string.Join("; ", cookies.Select(kv => $"{kv.Key}={kv.Value}"));

    private static Dictionary<string, string> ParseCookieHeader(string header)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (header ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var idx = part.IndexOf('=');
            if (idx <= 0)
                continue;
            result[part[..idx].Trim()] = part[(idx + 1)..].Trim();
        }

        return result;
    }

    private static JsonNode? ParseJsonp(string body)
    {
        var text = (body ?? string.Empty).Trim().TrimStart('\uFEFF');
        var start = text.IndexOf('(');
        var end = text.LastIndexOf(')');
        if (start >= 0 && end > start)
            text = text[(start + 1)..end];
        try
        {
            return JsonNode.Parse(text);
        }
        catch
        {
            return null;
        }
    }

    private static string Scalar(JsonNode? node)
    {
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
                return text ?? string.Empty;
            if (value.TryGetValue<long>(out var number))
                return number.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<double>(out var real))
                return real.ToString(CultureInfo.InvariantCulture);
            if (value.TryGetValue<bool>(out var flag))
                return flag ? "true" : "false";
        }

        return string.Empty;
    }

    private static string NodeStr(JsonNode? node, params string[] keys)
    {
        var current = node;
        foreach (var key in keys)
        {
            if (current == null)
                return string.Empty;
            current = current[key];
        }

        return Scalar(current);
    }

    private static string FirstNonEmpty(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    private static string Md5Hex(string text)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
