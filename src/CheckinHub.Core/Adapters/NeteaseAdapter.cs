using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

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
///   · 网易大神 VIP 通宝每日签到（与 vip.ds.163.com 页面一致）：commonAppConfig 取「数值表配置ID」→
///     vip-currency/info → get-user-sign-in-info → 未签到则调用 vip-currency/grant 领取通宝。
///   · 「阴阳师」游戏福利签到（与 ds.163.com 福利页一致）：角色绑定列表 → 阴阳师奖励袋列表 →
///     对已完成且未领取的礼包调用 reward/applyReward 领取（每日启动、每周启动、累计启动等）。
///   网页会话过期（code 873）时调用 /v1/web/base/login 轮换 JSESSIONID 并写回账号 Cookie。
///   请求头 GL-CheckSum = SHA1(原始 JSON body + GL-XSRF-TOKEN) 小写 hex。
/// </summary>
public sealed class NeteaseAdapter : ICommunityAdapter, IPhoneLoginAdapter, IGameInfoProvider
{
    /// <summary>
    /// App 层注入的签名登录交换：在 WebView2 里加载 ds.163.com 的 sig WASM 组件，按真实前端的
    /// GL-ClientType / GL-DeviceId / GL-Nonce / GL-CheckSum 规则签名后 POST /v1/web/base/login。
    /// 桌面浏览器用 WASM 签名，缺省或 md5 回退签名会被服务端当作未登录（code 836）。
    /// 无界面场景（如 Core 探针）为 null 时退回旧的 md5 回退请求。
    /// </summary>
    /// <summary>步骤日志输出（Android 端接入 logcat）；记录每一步耗时、HTTP/业务码与错误信息。</summary>
    public static Action<string>? LogSink { get; set; }

    private static void LogStep(string step, long elapsedMs, string code, string message)
    {
        var line = $"[Netease] step={step} elapsed={elapsedMs}ms code={code}" +
                   (string.IsNullOrWhiteSpace(message) ? string.Empty : $" msg={message}");
        System.Diagnostics.Debug.WriteLine(line);
        try
        {
            LogSink?.Invoke(line);
        }
        catch
        {
            // 日志失败不影响业务
        }
    }

    private static string StepFailure(string step, ApiResponse response, JsonObject? root)
    {
        if (root == null)
            return $"步骤「{step}」返回 HTTP {response.StatusCode}（非 JSON 响应）";
        var code = NodeStr(root, "code");
        if (code.Length == 0)
            code = $"HTTP {response.StatusCode}";
        return $"步骤「{step}」返回 code={code}：{DescribeVipError(root)}";
    }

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
    private const int StepTimeoutSeconds = 18;
    private const int WelfareClaimConcurrency = 3;
    private static readonly TimeSpan StepTimeout = TimeSpan.FromSeconds(StepTimeoutSeconds);

    private sealed class NeteaseStepTimeoutException : Exception
    {
        public NeteaseStepTimeoutException(string step, int seconds)
            : base($"步骤「{step}」超过 {seconds} 秒未返回")
        {
            Step = step;
            Seconds = seconds;
        }

        public string Step { get; }

        public int Seconds { get; }
    }
    private const string Referer = "https://ds.163.com/";
    private const string Product = "godlike_web";
    private const string RoleNote = "网易大神仅开放阴阳师网页福利签到（需先在网易大神绑定阴阳师角色）";

    public Community Community => Community.Netease;

    public bool SupportsQrLogin => true;

    public bool RequiresCaptcha => false;

    public string ImportHint =>
        "粘贴网易大神登录后的 JSON：{\"uid\":\"用户ID\",\"token\":\"cst\",\"cookies\":\"P_INFO=...\"}" +
        "（cookies 为 ds.163.com 登录后的 Cookie 字符串）；也可直接使用扫码登录。";

    // ---------------- 原生手机号 / 邮箱验证码登录 ----------------
    // 网易官方 URS 网页组件内部使用加密参数 encParams + 风控接口（webzjac.reg.163.com/v3/b），
    // 旧版公开的 getSmsCode.do / login.do 仅对白名单产品开放。这里仍按原生输入框直接调用官方接口，
    // 接口拒绝时立即返回明确原因（不加载任何网页组件、不无限转圈），用户可改用扫码或手动导入。

    private const string UyNativeSmsUrl = "https://reg.163.com/interfaces/yd/getSmsCode.do";
    private const string UyNativeLoginUrl = "https://reg.163.com/interfaces/yd/web/login.do";

    public async Task<PhoneLoginSession> SendPhoneCodeAsync(string phone, string? captchaJson, CancellationToken cancellationToken)
    {
        var value = (phone ?? string.Empty).Trim();
        var isEmail = value.Contains('@');
        if (!isEmail && !Regex.IsMatch(value, @"^1[3-9]\d{9}$"))
            throw new InvalidOperationException("请输入正确的手机号或邮箱");
        if (isEmail && !Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]+$"))
            throw new InvalidOperationException("请输入正确的邮箱地址");

        var query = isEmail
            ? $"product={Product}&email={Uri.EscapeDataString(value)}"
            : $"product={Product}&mobile={Uri.EscapeDataString(value)}&countrycode=86";
        var response = await RequestNativeUrsAsync(UyNativeSmsUrl, query, cancellationToken).ConfigureAwait(false);
        var result = response.Json?["result"]?.ToString() ?? string.Empty;
        var msg = response.Json?["msg"]?.ToString() ?? response.Message;
        if (result == "200")
        {
            return new PhoneLoginSession
            {
                Phone = value,
                DeviceCode = "urs-native",
                ExpiresAt = DateTimeOffset.Now.AddMinutes(10),
            };
        }

        if (result.Length == 0)
            throw new InvalidOperationException($"网易发送验证码失败：官方原生接口不可用（HTTP {response.StatusCode}），请改用扫码登录或手动导入凭据");
        throw new InvalidOperationException(DescribeNativeUrsError(result, msg, "发送验证码"));
    }

    public async Task<AccountRecord> LoginByPhoneAsync(PhoneLoginSession session, string code, CancellationToken cancellationToken)
    {
        var value = (session.Phone ?? string.Empty).Trim();
        var smsCode = (code ?? string.Empty).Trim();
        if (value.Length == 0)
            throw new InvalidOperationException("请先获取验证码");
        if (!Regex.IsMatch(smsCode, @"^\d{4,8}$"))
            throw new InvalidOperationException("请输入短信中的数字验证码");
        if (session.ExpiresAt <= DateTimeOffset.Now)
            throw new InvalidOperationException("本次验证码已超时，请重新获取");

        var isEmail = value.Contains('@');
        var query = (isEmail
                        ? $"product={Product}&email={Uri.EscapeDataString(value)}"
                        : $"product={Product}&mobile={Uri.EscapeDataString(value)}&countrycode=86")
                    + $"&code={Uri.EscapeDataString(smsCode)}";
        var response = await RequestNativeUrsAsync(UyNativeLoginUrl, query, cancellationToken).ConfigureAwait(false);
        var result = response.Json?["result"]?.ToString() ?? string.Empty;
        var msg = response.Json?["msg"]?.ToString() ?? response.Message;
        if (result.Length == 0)
            throw new InvalidOperationException($"网易验证码登录失败：官方原生接口不可用（HTTP {response.StatusCode}），请改用扫码登录或手动导入凭据");
        throw new InvalidOperationException(DescribeNativeUrsError(result, msg, "验证码登录"));
    }

    private static async Task<ApiResponse> RequestNativeUrsAsync(string url, string query, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Referer"] = Referer,
            ["Origin"] = "https://ds.163.com",
            ["User-Agent"] = HttpUtil.BrowserUserAgent,
        };
        try
        {
            return await HttpUtil.GetAsync(url + "?" + query, headers, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("网易登录接口请求失败：" + ex.Message);
        }
    }

    private static string DescribeNativeUrsError(string result, string msg, string action)
    {
        var detail = string.IsNullOrEmpty(msg) ? $"result {result}" : $"{msg}（{result}）";
        if (result == "401" || msg.Contains("product not allowed", StringComparison.OrdinalIgnoreCase))
            return $"网易{action}失败：官方未向第三方应用开放原生验证码接口（{detail}），请改用扫码登录或手动导入凭据";
        if (result == "410" || msg.Contains("ip not allowed", StringComparison.OrdinalIgnoreCase))
            return $"网易{action}失败：官方原生接口限制当前网络（{detail}），请改用扫码登录或手动导入凭据";
        if (msg.Contains("params invalid", StringComparison.OrdinalIgnoreCase))
            return $"网易{action}失败：官方原生接口不支持该登录方式（{detail}），请改用手机号、扫码登录或手动导入凭据";
        return $"网易{action}失败：{detail}";
    }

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
    /// <summary>
    /// 后台官方 URS 登录完成后，用签名交换结果与浏览器 Cookie 构造账号记录。
    /// 与扫码登录共用同一套 uid/cst 解析，保证两种登录方式保存的凭据格式一致。
    /// </summary>
    public AccountRecord CompleteSignedLogin(NeteaseSignedLogin signed, IReadOnlyDictionary<string, string>? cookies)
    {
        var merged = new Dictionary<string, string>(signed.Cookies, StringComparer.OrdinalIgnoreCase);
        if (cookies != null)
        {
            foreach (var (name, value) in cookies)
            {
                if (!merged.ContainsKey(name))
                    merged[name] = value;
            }
        }

        merged.TryGetValue("GOD_UUID", out var cookieUid);
        var info = ParseLoginResponse(signed.Body, out var message, cookieUid ?? string.Empty);
        if (info == null)
            throw new InvalidOperationException(message.Length > 0 ? message : "网易登录未完成：接口未返回 uid / cst");

        return CreateAccount(info.Uid, info.Token, info.Nick, CookieHeader(merged));
    }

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

        var deviceId = account.Meta.TryGetValue("deviceId", out var metaDeviceId) && !string.IsNullOrWhiteSpace(metaDeviceId)
            ? metaDeviceId
            : Guid.NewGuid().ToString();
        var session = new WebSession(account, cookies, deviceId);

        // 校验优先走与福利页同一套轻量 Web 接口（单步 18 秒超时，耗时/返回码写入 CheckinHubNetease 日志）。
        // 不再默认在隐藏 WebView 里加载 sig WASM 做 /v1/web/base/login 交换：那条路径单次最长 25 秒、
        // 外层还会重试 2 次，弱网/低端机上必然超过单账号校验预算，且之前没有分步日志，只能看到「校验超时」。
        var (rolesResp, rolesRoot) = await WebPostAsync(
            session, RoleBindingListUrl, "{}", "校验大神登录态", cancellationToken).ConfigureAwait(false);
        var code = NodeStr(rolesRoot, "code");
        if (rolesRoot != null && (code.Length == 0 || code == "200"))
        {
            account.Secrets["cookies"] = CookieHeader(session.Cookies);
            if (session.Cookies.TryGetValue("GOD_UUID", out var uid) && uid.Length > 0)
                account.Secrets["uid"] = uid;
            account.Meta["roleError"] = RoleNote;
            return SessionCheck.Ok(account.DisplayName,
                string.IsNullOrWhiteSpace(account.Identity) ? session.Uid : account.Identity,
                Array.Empty<RoleInfo>());
        }

        if (IsSessionExpired(rolesRoot))
        {
            // 只有接口明确返回 873（网页会话过期）时，才尝试一次签名交换刷新会话。
            var refresh = await TryRefreshSessionBySignedLoginAsync(session, cancellationToken).ConfigureAwait(false);
            if (refresh.Info != null)
            {
                account.Secrets["cookies"] = CookieHeader(session.Cookies);
                account.Secrets["token"] = refresh.Info.Token;
                account.Secrets["uid"] = refresh.Info.Uid;
                if (refresh.Info.Nick.Length > 0)
                    account.DisplayName = refresh.Info.Nick;
                account.Meta["roleError"] = RoleNote;
                return SessionCheck.Ok(account.DisplayName, refresh.Info.Uid, Array.Empty<RoleInfo>());
            }

            return SessionCheck.Fail(refresh.Message);
        }

        // 非 873 的失败（HTTP 5xx / 接口报错等）不能当成「登录已过期」，抛出具体步骤/返回码，
        // 由界面标成校验失败并保留原因，方便直接看到卡在哪一步。
        if (IsRiskRoot(rolesRoot))
            return SessionCheck.Fail("平台安全验证或频率限制：网易大神暂时限制了本次请求，登录凭据不一定失效。自动任务已暂停，请按官方提示人工处理后再手动重试。", RefreshFailureKind.PlatformVerificationOrRateLimit);
        throw new InvalidOperationException("网易大神登录态校验失败：" + StepFailure("校验大神登录态", rolesResp, rolesRoot));
    }

    /// <summary>873 后尝试一次签名交换刷新会话（12 秒上限），无论成败都写入分步日志。</summary>
    private static async Task<(NeteaseLoginInfo? Info, string Message)> TryRefreshSessionBySignedLoginAsync(
        WebSession session, CancellationToken ct)
    {
        if (SignedLoginExchange == null)
            return (null, "网易大神网页会话已过期（code 873），请重新登录");
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        using var refreshCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        refreshCts.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var snapshot = new Dictionary<string, string>(session.Cookies, StringComparer.OrdinalIgnoreCase);
            var signed = await SignedLoginExchange(snapshot, refreshCts.Token).ConfigureAwait(false);
            if (signed == null)
            {
                LogStep("刷新大神会话(签名交换)", stopwatch.ElapsedMilliseconds, "FAIL", "未返回签名登录结果");
                return (null, "网易大神网页会话已过期（code 873），刷新会话失败，请重新登录");
            }

            foreach (var (name, value) in signed.Cookies)
                session.Cookies[name] = value;
            session.Cookies.TryGetValue("GOD_UUID", out var signedUid);
            var info = ParseLoginResponse(signed.Body, out var message, signedUid ?? string.Empty);
            if (info == null)
            {
                LogStep("刷新大神会话(签名交换)", stopwatch.ElapsedMilliseconds, "FAIL", message);
                return (null, "网易大神网页会话已过期（code 873），刷新会话失败："
                              + (message.Length > 0 ? message : "接口未返回 uid / cst"));
            }

            LogStep("刷新大神会话(签名交换)", stopwatch.ElapsedMilliseconds, "200", string.Empty);
            return (info, string.Empty);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            LogStep("刷新大神会话(签名交换)", stopwatch.ElapsedMilliseconds, "TIMEOUT", "超过 12 秒未返回");
            return (null, "网易大神网页会话已过期（code 873），刷新会话超过 12 秒未返回，请重新登录");
        }
        catch (Exception ex)
        {
            LogStep("刷新大神会话(签名交换)", stopwatch.ElapsedMilliseconds, "ERROR", ex.Message);
            return (null, "网易大神网页会话已过期（code 873），刷新会话失败：" + ex.Message);
        }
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
    /// 网易大神一键签到：
    ///   1) 大神 VIP 通宝每日签到（vip.ds.163.com 同一套接口）；
    ///   2) 「网易大神」阴阳师游戏福利签到：读取绑定角色 → 拉取阴阳师奖励袋 →
    ///      逐个领取今日已完成且未领取的奖励（每日启动、每周启动、累计启动等礼包）。
    /// 网页会话（JSESSIONID）过期时，按网页端相同流程调用 /v1/web/base/login 刷新并持久化新 Cookie 后重试。
    /// 每项结果如实汇总，不伪造成功。
    /// </summary>
    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        CheckinProgress.Report("正在准备网易大神签到");
        var cookies = ParseCookieHeader(account.Secret("cookies"));
        if (cookies.Count == 0)
            return new[] { Fail(account, "网易大神签到失败：缺少登录会话（cookies），请重新登录") };

        var xsrf = cookies.TryGetValue("GL-XSRF-TOKEN", out var xsrfValue) ? xsrfValue : string.Empty;
        if (xsrf.Length == 0)
            return new[] { Fail(account, "网易大神签到失败：登录会话缺少 GL-XSRF-TOKEN，请重新登录") };

        var deviceId = account.Meta.TryGetValue("deviceId", out var metaDeviceId) && !string.IsNullOrWhiteSpace(metaDeviceId)
            ? metaDeviceId
            : Guid.NewGuid().ToString();
        var session = new WebSession(account, cookies, deviceId);

        var outcomes = new List<CheckinOutcome>();
        // 不在这里设置固定总预算：每个步骤单独按 StepTimeout 计时，整体由 CheckinService
        // 的账号预算兜底，预算随实际步骤数（尤其福利领取批次数）自然分配。
        var ct = cancellationToken;

        try
        {
            var vipOutcome = await VipSignAsync(session, ct).ConfigureAwait(false);
            outcomes.Add(vipOutcome);
            if (IsTerminalFailure(vipOutcome.FailureKind))
            {
                // 通宝签到已遇到风控/限流或会话失效：不再发给阴阳师福利的任何请求。
                account.Secrets["cookies"] = CookieHeader(cookies);
                return outcomes;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (NeteaseStepTimeoutException ex)
        {
            outcomes.Add(Fail(account, $"网易大神通宝签到超时：{ex.Message}，请检查网络后重试"));
        }
        catch (HttpRequestException ex)
        {
            outcomes.Add(Fail(account, "网易大神通宝签到请求失败：" + ex.Message));
        }
        catch (Exception ex)
        {
            outcomes.Add(Fail(account, "网易大神通宝签到请求失败：" + ex.Message));
        }

        try
        {
            outcomes.AddRange(await OnmyojiWelfareAsync(session, ct).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (NeteaseStepTimeoutException ex)
        {
            outcomes.Add(WelfareOutcome(account, "阴阳师", string.Empty, false, false,
                $"网易大神阴阳师福利签到超时：{ex.Message}，请检查网络后重试"));
        }
        catch (HttpRequestException ex)
        {
            outcomes.Add(WelfareOutcome(account, "阴阳师", string.Empty, false, false, "网易大神阴阳师福利签到请求失败：" + ex.Message));
        }
        catch (Exception ex)
        {
            outcomes.Add(WelfareOutcome(account, "阴阳师", string.Empty, false, false, "网易大神阴阳师福利签到请求失败：" + ex.Message));
        }

        // 刷新后的 Cookie 可能只在本次内存字典里更新过，这里统一落回账号，由调用方保存。
        account.Secrets["cookies"] = CookieHeader(cookies);
        return outcomes;
    }

    /// <summary>大神 VIP 通宝每日签到（保留原功能，接入会话自动刷新）。</summary>
    private static async Task<CheckinOutcome> VipSignAsync(WebSession session, CancellationToken ct)
    {
        var account = session.Account;

        // 1) 取当前生效的「数值表配置ID」（网页每次加载都会先查这个配置）。
        CheckinProgress.Report("正在读取大神通宝活动配置");
        var (_, configRoot) = await WebPostAsync(
            session, VipCommonConfigUrl, "{\"id\":\"6788b5878b20930e40aa7799\"}", "读取大神通宝活动配置", ct).ConfigureAwait(false);
        var configId = ExtractVipConfigId(configRoot);
        if (configId.Length == 0)
            configId = VipConfigIdFallback;

        // 2) 查询通宝账户信息与今日签到状态：两者都只依赖 configId，可以并行，省掉一轮串行等待。
        CheckinProgress.Report("正在校验大神登录态并查询签到状态");
        var infoBody = "{\"configId\":" + JsonString(configId) + ",\"appKey\":\"dashen\"}";
        var signInfoBody = "{\"bizId\":" + JsonString(configId) + ",\"periodType\":\"MONTH\",\"bizType\":\"VIP_CURRENCY\"}";
        var infoTask = WebPostWithRefreshAsync(session, VipInfoUrl, infoBody, "校验大神登录态", ct);
        var signTask = WebPostWithRefreshAsync(session, VipSignInfoUrl, signInfoBody, "查询大神通宝签到状态", ct);
        await Task.WhenAll(infoTask, signTask).ConfigureAwait(false);
        var (infoResp, infoRoot) = await infoTask.ConfigureAwait(false);
        var infoCode = NodeStr(infoRoot, "code");
        if (infoRoot == null)
            return Fail(account, $"网易大神签到失败：{StepFailure("校验大神登录态", infoResp, infoRoot)}", infoResp.StatusCode == 429 || infoResp.StatusCode == 403 ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.Network);
        if (infoCode.Length > 0 && infoCode != "200")
            return Fail(account, "网易大神签到失败：" + StepFailure("校验大神登录态", infoResp, infoRoot), IsRiskRoot(infoRoot, infoResp.StatusCode) ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.None);

        var (signResp, signRoot) = await signTask.ConfigureAwait(false);
        var signResult = signRoot?["result"] as JsonObject;
        if (signResult == null)
        {
            return Fail(account, $"网易大神签到失败：{StepFailure("查询大神通宝签到状态", signResp, signRoot)}", IsRiskRoot(signRoot, signResp.StatusCode) ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.None);
        }

        var todaySigned = NodeStr(signResult, "todaySignIned") is "true" or "True";
        var signedDays = NodeStr(signResult, "signInedDays");
        var progress = signedDays.Length > 0 ? $"本月已签 {signedDays} 天" : string.Empty;
        if (todaySigned)
            return Outcome(account, true, already: true, "今日已签到", progress: progress);

        // 4) 领取今日通宝。ext 的值是 JSON 字符串，必须保持与网页一致的转义，否则签名不匹配（code 825）。
        CheckinProgress.Report("正在领取大神通宝");
        var ext = "{\"giftGetPage\":\"vip_benefits_page\",\"url\":\"https://vip.ds.163.com/landing/\"}";
        var grantBody = "{\"configId\":" + JsonString(configId) + ",\"appKey\":\"dashen\",\"ext\":" + JsonString(ext) + "}";
        var (grantResp, grantRoot) = await WebPostWithRefreshAsync(session, VipGrantUrl, grantBody, "领取大神通宝", ct).ConfigureAwait(false);
        var grantCode = NodeStr(grantRoot, "code");
        var grantError = FirstNonEmpty(NodeStr(grantRoot, "errmsg"), NodeStr(grantRoot, "message"), NodeStr(grantRoot, "msg"));
        if (grantRoot != null && grantCode == "200")
        {
            var amount = NodeStr(grantRoot["result"], "grantedAmount");
            return Outcome(account, true, already: false, "签到成功",
                rewards: amount.Length > 0 ? $"{amount} 通宝" : string.Empty,
                progress: progress);
        }

        if (grantError.Contains("已签到") || grantError.Contains("已领取") || grantError.Contains("重复"))
            return Outcome(account, true, already: true, grantError);

        return Fail(account, "网易大神签到失败：" + StepFailure("领取大神通宝", grantResp, grantRoot), IsRiskRoot(grantRoot, grantResp.StatusCode) ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.None);
    }

    /// <summary>
    /// 网易大神「阴阳师」游戏福利签到（与网页端 ds.163.com 福利页同一套 Web 接口）：
    /// 绑定角色 → 奖励袋列表 → 对已完成且未领取的奖励调用 applyReward。
    /// </summary>
    private static async Task<IReadOnlyList<CheckinOutcome>> OnmyojiWelfareAsync(WebSession session, CancellationToken ct)
    {
        var account = session.Account;
        var results = new List<CheckinOutcome>();

        CheckinProgress.Report("正在读取阴阳师绑定角色");
        var (rolesResp, rolesRoot) = await WebPostWithRefreshAsync(session, RoleBindingListUrl, "{}", "读取阴阳师绑定角色", ct).ConfigureAwait(false);
        var rolesCode = NodeStr(rolesRoot, "code");
        if (rolesRoot == null || (rolesCode.Length > 0 && rolesCode != "200"))
        {
                results.Add(WelfareOutcome(account, "阴阳师", string.Empty, false, false,
                    "网易大神阴阳师福利签到失败：" + StepFailure("读取阴阳师绑定角色", rolesResp, rolesRoot),
                    failureKind: IsRiskRoot(rolesRoot, rolesResp.StatusCode) ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.None));
            return results;
        }

        var roles = (rolesRoot["result"] as JsonArray)?.OfType<JsonObject>()
            .Where(r => NodeStr(r, "appKey") == OnmyojiAppKey)
            .ToList() ?? new List<JsonObject>();
        if (roles.Count == 0)
        {
            results.Add(WelfareOutcome(account, "阴阳师", string.Empty, false, false,
                "网易大神阴阳师福利签到失败：未绑定阴阳师角色，请先在网易大神中绑定角色"));
            return results;
        }

        foreach (var role in roles)
        {
            var roleId = NodeStr(role, "roleId");
            var server = NodeStr(role, "server");
            var nick = NodeStr(role, "nick");
            var game = FirstNonEmpty(NodeStr(role, "game"), "阴阳师");
            if (roleId.Length == 0 || server.Length == 0)
            {
                results.Add(WelfareOutcome(account, game, nick, false, false, "网易大神阴阳师福利签到失败：角色信息缺少 roleId / server"));
                continue;
            }

            // 1) 拉取该角色的阴阳师福利奖励袋。
            CheckinProgress.Report(string.IsNullOrWhiteSpace(nick) ? "正在拉取阴阳师福利列表" : $"正在拉取阴阳师福利列表（{nick}）");
            var bagBody = "{\"appKey\":\"" + OnmyojiAppKey + "\",\"roleId\":" + JsonString(roleId) + ",\"server\":" + JsonString(server) + "}";
            var (bagResp, bagRoot) = await WebPostWithRefreshAsync(
                session, RewardBagListUrl, bagBody, string.IsNullOrWhiteSpace(nick) ? "拉取阴阳师福利列表" : $"拉取阴阳师福利列表（{nick}）", ct).ConfigureAwait(false);
            var bagCode = NodeStr(bagRoot, "code");
            if (bagRoot == null || (bagCode.Length > 0 && bagCode != "200"))
            {
                var bagKind = IsRiskRoot(bagRoot, bagResp.StatusCode) ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.None;
                results.Add(WelfareOutcome(account, game, nick, false, false,
                    "网易大神阴阳师福利签到失败：" + StepFailure("拉取阴阳师福利列表", bagResp, bagRoot), failureKind: bagKind));
                if (IsTerminalFailure(bagKind)) return results;
                continue;
            }

            var bags = (bagRoot["result"]?["rewardBags"] as JsonArray)?.OfType<JsonObject>().ToList();
            if (bags == null)
            {
                results.Add(WelfareOutcome(account, game, nick, false, false, "网易大神阴阳师福利签到失败：奖励列表返回格式异常"));
                continue;
            }

            var eligible = bags.Where(b => IsTrue(b["completed"]) && !IsTrue(b["hasApplay"])).ToList();
            var anyApplied = bags.Any(b => IsTrue(b["hasApplay"]));
            if (eligible.Count == 0)
            {
                results.Add(WelfareOutcome(account, game, nick, true, true,
                    anyApplied ? "阴阳师福利今日已领取" : "暂无可领取的阴阳师福利奖励"));
                continue;
            }

            // 2) 领取已完成且未领取的奖励（与网页端「一键领取」相同）：每次并行最多 WelfareClaimConcurrency 个。
            var claimedTitles = new List<string>();
            var failures = new List<string>();
            var alreadyTitles = new List<string>();
            var inGameTitles = new List<string>();
            var stopReward = false;
            var rewardRisk = false;
            for (var offset = 0; offset < eligible.Count && !stopReward; offset += WelfareClaimConcurrency)
            {
                var chunk = eligible.Skip(offset).Take(WelfareClaimConcurrency).ToList();
                var from = offset + 1;
                var to = offset + chunk.Count;
                CheckinProgress.Report(from == to ? $"正在领取阴阳师福利 {from}/{eligible.Count}" : $"正在领取阴阳师福利 {from}-{to}/{eligible.Count}");

                var tasks = chunk.Select(bag => ApplyWelfareBagAsync(session, roleId, server, bag, ct)).ToArray();
                var applied = await Task.WhenAll(tasks).ConfigureAwait(false);
                foreach (var item in applied)
                {
                    if (item.MissingId)
                    {
                        failures.Add(item.Title + "：奖励缺少 id");
                        continue;
                    }
                    if (item.Root != null && item.Code == "200")
                    {
                        claimedTitles.Add(item.Title);
                    }
                    else if (item.Message.Contains("已领取") || item.Message.Contains("已领") || item.Message.Contains("重复") || item.Message.Contains("已签到"))
                    {
                        alreadyTitles.Add(item.Title);
                    }
                    else if (item.Code == "843")
                    {
                        // 843 = 该奖励需要在游戏内查看进度并领取，网页端无法代领；不算签到失败。
                        inGameTitles.Add(item.Title);
                    }
                    else
                    {
                        failures.Add($"步骤「领取阴阳师福利「{item.Title}」」返回 code={(item.Code.Length > 0 ? item.Code : $"HTTP {item.StatusCode}")}："
                                     + (item.Root == null ? $"HTTP {item.StatusCode}" : DescribeVipError(item.Root)));
                        if (IsRiskRoot(item.Root, item.StatusCode))
                        {
                            rewardRisk = true;
                            stopReward = true;
                            break;
                        }
                        if (item.Code.Length > 0 && StopRewardCodes.Contains(item.Code))
                        {
                            stopReward = true;
                            break;
                        }
                    }
                }
            }

            if (failures.Count == 0)
            {
                var inGameNote = inGameTitles.Count > 0
                    ? $"；另 {inGameTitles.Count} 项需在游戏内领取：{string.Join("、", inGameTitles)}"
                    : string.Empty;
                if (claimedTitles.Count > 0)
                {
                    results.Add(WelfareOutcome(account, game, nick, true, false,
                        $"成功领取 {claimedTitles.Count} 项阴阳师福利{inGameNote}",
                        rewards: string.Join("、", claimedTitles)));
                }
                else if (inGameTitles.Count > 0)
                {
                    var prefix = anyApplied || alreadyTitles.Count > 0 ? "今日阴阳师福利已领取" : "暂无可由大神网页领取的阴阳师福利";
                    results.Add(WelfareOutcome(account, game, nick, true, true,
                        $"{prefix}；{inGameTitles.Count} 项需在游戏内领取：{string.Join("、", inGameTitles)}"));
                }
                else
                {
                    results.Add(WelfareOutcome(account, game, nick, true, true, "阴阳师福利今日已领取"));
                }
            }
            else
            {
                var claimedNote = claimedTitles.Count > 0
                    ? $"已领取 {claimedTitles.Count} 项（{string.Join("、", claimedTitles)}），"
                    : string.Empty;
                var alreadyNote = alreadyTitles.Count > 0
                    ? $"{alreadyTitles.Count} 项此前已领取，"
                    : string.Empty;
                results.Add(WelfareOutcome(account, game, nick, false, false,
                    $"领取阴阳师福利：{claimedNote}{alreadyNote}{failures.Count} 项失败：{string.Join("；", failures)}"
                    + (rewardRisk ? "。平台已触发安全验证或频率限制，剩余奖励已停止领取，请人工处理后再手动重试" : string.Empty),
                    rewards: string.Empty, failureKind: rewardRisk ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.None));
            }
        }

        return results;
    }

    private readonly record struct WelfareApplyResult(
        string Title, bool MissingId, int StatusCode, JsonObject? Root, string Code, string Message);

    private static async Task<WelfareApplyResult> ApplyWelfareBagAsync(
        WebSession session, string roleId, string server, JsonObject bag, CancellationToken ct)
    {
        var rewardBagId = NodeStr(bag, "id");
        var title = NodeStr(bag, "title").Trim();
        if (title.Length == 0)
            title = "未命名奖励";
        if (rewardBagId.Length == 0)
            return new WelfareApplyResult(title, true, 0, null, string.Empty, string.Empty);

        var applyBody = "{\"appKey\":\"" + OnmyojiAppKey + "\",\"roleId\":" + JsonString(roleId)
                        + ",\"server\":" + JsonString(server) + ",\"rewardBagId\":" + JsonString(rewardBagId)
                        + ",\"source\":\"hy_qyjhy\"}";
        var (applyResp, applyRoot) = await WebPostWithRefreshAsync(
            session, ApplyRewardUrl, applyBody, $"领取阴阳师福利「{title}」", ct).ConfigureAwait(false);
        var applyCode = NodeStr(applyRoot, "code");
        var applyMsg = FirstNonEmpty(NodeStr(applyRoot, "errmsg"), NodeStr(applyRoot, "message"), NodeStr(applyRoot, "msg"));
        return new WelfareApplyResult(title, false, applyResp.StatusCode, applyRoot, applyCode, applyMsg);
    }

    // ---------------- 游戏内实时数据（网易大神福利任务） ----------------

    public async Task<IReadOnlyList<GameInfoSnapshot>> QueryGameInfoAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var snapshots = new List<GameInfoSnapshot>();
        var cookies = ParseCookieHeader(account.Secret("cookies"));
        if (cookies.Count == 0)
        {
            snapshots.Add(InfoFailure(account, "阴阳师", "", InfoState.AuthExpired, "缺少网易登录会话（cookies），请重新登录"));
            return snapshots;
        }

        var xsrf = cookies.TryGetValue("GL-XSRF-TOKEN", out var xsrfValue) ? xsrfValue : string.Empty;
        if (xsrf.Length == 0)
        {
            snapshots.Add(InfoFailure(account, "阴阳师", "", InfoState.AuthExpired, "登录会话缺少 GL-XSRF-TOKEN，请重新登录"));
            return snapshots;
        }

        var deviceId = account.Meta.TryGetValue("deviceId", out var metaDeviceId) && !string.IsNullOrWhiteSpace(metaDeviceId)
            ? metaDeviceId
            : Guid.NewGuid().ToString();
        var session = new WebSession(account, cookies, deviceId);
        var ct = cancellationToken;

        try
        {
            var (rolesResp, rolesRoot) = await WebPostWithRefreshAsync(
                session, RoleBindingListUrl, "{}", "读取阴阳师绑定角色", ct).ConfigureAwait(false);
            var rolesCode = NodeStr(rolesRoot, "code");
            if (rolesRoot == null || (rolesCode.Length > 0 && rolesCode != "200"))
            {
                var expired = rolesCode is "873" or "873.0";
                snapshots.Add(InfoFailure(account, "阴阳师", "",
                    expired ? InfoState.AuthExpired : InfoState.Error,
                    expired
                        ? "步骤「读取阴阳师绑定角色」返回 code=873：网易大神会话已过期，请重新登录"
                        : "读取阴阳师绑定角色失败：" + StepFailure("读取阴阳师绑定角色", rolesResp, rolesRoot)));
                return snapshots;
            }

            var roles = (rolesRoot["result"] as JsonArray)?.OfType<JsonObject>()
                .Where(r => NodeStr(r, "appKey") == OnmyojiAppKey)
                .ToList() ?? new List<JsonObject>();
            if (roles.Count == 0)
            {
                snapshots.Add(InfoFailure(account, "阴阳师", "", InfoState.Error,
                    "未绑定阴阳师角色，请先在网易大神中绑定角色"));
                return snapshots;
            }

            foreach (var role in roles)
            {
                var roleId = NodeStr(role, "roleId");
                var server = NodeStr(role, "server");
                var nick = NodeStr(role, "nick");
                var serverName = FirstNonEmpty(NodeStr(role, "serverName"), server);
                var game = FirstNonEmpty(NodeStr(role, "game"), "阴阳师");
                if (roleId.Length == 0 || server.Length == 0)
                {
                    snapshots.Add(InfoFailure(account, game, nick, InfoState.Error, "阴阳师角色信息缺少 roleId / server"));
                    continue;
                }

                var snapshot = new GameInfoSnapshot
                {
                    AccountId = account.Id,
                    Community = Community,
                    AccountName = account.DisplayName,
                    Game = game,
                    GameKey = "onmyoji",
                    RoleName = nick,
                    Uid = roleId,
                    Server = serverName,
                    FetchedAt = DateTimeOffset.Now,
                };

                var bagBody = "{\"appKey\":\"" + OnmyojiAppKey + "\",\"roleId\":" + JsonString(roleId)
                              + ",\"server\":" + JsonString(server) + "}";
                var (bagResp, bagRoot) = await WebPostWithRefreshAsync(
                    session, RewardBagListUrl, bagBody, "拉取阴阳师福利列表", ct).ConfigureAwait(false);
                var bagCode = NodeStr(bagRoot, "code");
                if (bagRoot == null || (bagCode.Length > 0 && bagCode != "200"))
                {
                    var expired = bagCode is "873" or "873.0";
                    snapshot.State = expired ? InfoState.AuthExpired : InfoState.Error;
                    snapshot.Error = expired
                        ? "步骤「拉取阴阳师福利列表」返回 code=873：网易大神会话已过期，请重新登录"
                        : "读取阴阳师福利列表失败：" + StepFailure("拉取阴阳师福利列表", bagResp, bagRoot);
                    snapshots.Add(snapshot);
                    continue;
                }

                var bags = (bagRoot["result"]?["rewardBags"] as JsonArray)?.OfType<JsonObject>().ToList();
                if (bags == null || bags.Count == 0)
                {
                    snapshot.State = InfoState.Error;
                    snapshot.Error = "阴阳师福利列表为空，请稍后在网易大神中确认角色绑定";
                    snapshots.Add(snapshot);
                    continue;
                }

                var index = 0;
                foreach (var bag in bags)
                {
                    index++;
                    snapshot.Activities.Add(DescribeRewardBag(bag));
                }

                snapshot.Activities = snapshot.Activities
                    .Select((activity, order) => (activity, order))
                    .OrderBy(x => PeriodOrder(x.activity.Period))
                    .ThenBy(x => x.order)
                    .Select(x => x.activity)
                    .ToList();
                snapshot.State = InfoState.Ok;
                snapshot.Error = string.Empty;
                snapshots.Add(snapshot);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (NeteaseStepTimeoutException ex)
        {
            snapshots.Add(InfoFailure(account, "阴阳师", "", InfoState.Error,
                $"读取网易大神福利数据超时：{ex.Message}，请稍后重试"));
        }
        catch (HttpRequestException ex)
        {
            snapshots.Add(InfoFailure(account, "阴阳师", "", InfoState.Error,
                "读取网易大神福利数据失败：" + ex.Message));
        }
        catch (OperationCanceledException)
        {
            snapshots.Add(InfoFailure(account, "阴阳师", "", InfoState.Error,
                "读取网易大神福利数据超时，请稍后重试"));
        }

        return snapshots;
    }

    /// <summary>把网易大神福利袋映射为奖励状态：completed=达标待领，hasApplay/hasApply=已领取；两者缺一不推断。</summary>
    public static ProgressStat DescribeRewardBag(JsonObject bag)
    {
                var title = NodeStr(bag, "title").Trim();
                if (title.Length == 0)
                    title = "福利任务";
                var periodRaw = NodeStr(bag, "rewardBagPeriodLimitType");
                var period = periodRaw switch
                {
                    "DAY" => "每日",
                    "WEEK" => "每周",
                    "MONTH" => "每月",
                    "ONCE" => "长期",
                    _ => "福利",
                };
                var completed = IsTrue(bag["completed"]);
                var applied = IsTrue(bag["hasApplay"]) || IsTrue(bag["hasApply"]);
                var tasks = bag["taskResults"] as JsonArray;
                var firstTask = tasks?.OfType<JsonObject>().FirstOrDefault();
                var desc = firstTask == null ? string.Empty : NodeStr(firstTask, "desc").Trim();
                var actual = firstTask == null ? 0 : ReadIntValue(firstTask["actual"]);
                var target = firstTask == null ? 0 : ReadIntValue(firstTask["target"]);
                // completed 是任务达标；hasApplay/hasApply 才是奖励领取标志。二者不可合并为同一布尔。
                var stateText = applied ? "奖励已领取" : completed ? "奖励待领取" : "进行中";

        return new ProgressStat
        {
            Label = desc.Length > 0 ? desc : title,
                    Current = firstTask == null ? (completed || applied ? 1 : 0) : actual,
                    Max = firstTask == null ? 1 : Math.Max(target, 0),
                    Period = period,
                    Kind = ProgressKind.Reward,
                    Reward = applied ? RewardClaim.Claimed : completed ? RewardClaim.Claimable : RewardClaim.Unknown,
                    Completed = completed,
                    Claimed = applied,
            Detail = desc.Length > 0 && desc != title ? $"{title} · {stateText}" : stateText,
        };
    }

    private static int PeriodOrder(string period) => period switch
    {
        "每日" => 0,
        "每周" => 1,
        "每月" => 2,
        "长期" => 3,
        _ => 4,
    };

    private static int ReadIntValue(JsonNode? node)
    {
        var text = Scalar(node);
        return int.TryParse(text, out var value) ? value : 0;
    }

    private static GameInfoSnapshot InfoFailure(
        AccountRecord account, string game, string role, InfoState state, string error)
        => new()
        {
            AccountId = account.Id,
            Community = Community.Netease,
            AccountName = account.DisplayName,
            Game = string.IsNullOrWhiteSpace(game) ? "阴阳师" : game,
            GameKey = "onmyoji",
            RoleName = role,
            Uid = account.Identity,
            FetchedAt = DateTimeOffset.Now,
            State = state,
            Error = error,
        };

    private static readonly HashSet<string> StopRewardCodes = new(StringComparer.Ordinal)
    {
        "844", "863", "20002", "20014", "846", "20016", "20006",
    };

    private const string OnmyojiAppKey = "g37";
    private const string WebOrigin = "https://inf.ds.163.com";
    private const string RoleBindingListUrl = WebOrigin + "/v1/web/role-web/list/getRoleBindingList";
    private const string RewardBagListUrl = WebOrigin + "/v1/web/welfare/reward-bag/app-reward-bag-list";
    private const string ApplyRewardUrl = WebOrigin + "/v1/web/welfare/reward/applyReward";
    private const string WebBaseLoginUrl = WebOrigin + "/v1/web/base/login";

    /// <summary>当前一次签到使用的网页会话：Cookie 字典、GL 设备号与对应账号。</summary>
    private sealed class WebSession
    {
        public WebSession(AccountRecord account, Dictionary<string, string> cookies, string deviceId)
        {
            Account = account;
            Cookies = cookies;
            DeviceId = deviceId;
        }

        public AccountRecord Account { get; }

        public Dictionary<string, string> Cookies { get; }

        public string DeviceId { get; }

        public string Xsrf => Cookies.TryGetValue("GL-XSRF-TOKEN", out var value) ? value : string.Empty;

        public string Uid => Cookies.TryGetValue("GOD_UUID", out var value) && value.Length > 0 ? value : Account.Secret("uid");

        public object Gate { get; } = new();

        public SemaphoreSlim RefreshGate { get; } = new(1, 1);

        public DateTimeOffset LastRefreshAt { get; set; }
    }

    /// <summary>网页端 GL 客户端签名 POST：GL-CheckSum = SHA1(原始 JSON body + GL-X-XSRF-TOKEN) 小写 hex。</summary>
    private static async Task<(ApiResponse Response, JsonObject? Root)> WebPostAsync(
        WebSession session, string url, string json, string stepName, CancellationToken ct)
    {
        string cookieHeader;
        string uid;
        string xsrf;
        lock (session.Gate)
        {
            cookieHeader = CookieHeader(session.Cookies);
            uid = session.Uid;
            xsrf = session.Xsrf;
        }

        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = HttpUtil.BrowserUserAgent,
            ["Accept"] = "application/json, text/plain, */*",
            ["Accept-Language"] = "zh-CN,zh;q=0.9",
            ["Origin"] = VipOrigin,
            ["Referer"] = VipReferer,
            ["Cookie"] = cookieHeader,
            ["GL-ClientType"] = "60",
            ["GL-DeviceId"] = session.DeviceId,
            ["GL-Uid"] = uid,
            ["GL-X-XSRF-TOKEN"] = xsrf,
            ["GL-CheckSum"] = Sha1Hex(json + xsrf),
        };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(StepTimeout);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        ApiResponse response;
        try
        {
            response = await HttpUtil.PostJsonAsync(url, json, headers, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            LogStep(stepName, stopwatch.ElapsedMilliseconds, "TIMEOUT", $"超过 {StepTimeoutSeconds} 秒未返回");
            throw new NeteaseStepTimeoutException(stepName, StepTimeoutSeconds);
        }
        catch (HttpRequestException ex)
        {
            LogStep(stepName, stopwatch.ElapsedMilliseconds, "ERROR", ex.Message);
            throw new HttpRequestException($"步骤「{stepName}」请求失败：{ex.Message}", ex);
        }

        var root = response.Json as JsonObject;
        var stepCode = NodeStr(root, "code");
        var stepMessage = FirstNonEmpty(NodeStr(root, "errmsg"), NodeStr(root, "message"), NodeStr(root, "msg"));
        LogStep(stepName, stopwatch.ElapsedMilliseconds,
            stepCode.Length > 0 ? stepCode : $"HTTP {response.StatusCode}", stepMessage);

        // 873 等过期响应里的 Set-Cookie 可能把刚刷新好的会话覆盖掉，过期响应不合并 Cookie。
        if (!IsSessionExpired(root))
            MergeWebCookies(session, response);
        return (response, root);
    }

    /// <summary>合并响应里的 Set-Cookie（删除标记则移除），并把最新 Cookie 写回账号凭据。</summary>
    private static void MergeWebCookies(WebSession session, ApiResponse response)
    {
        if (response.Cookies.Count == 0)
            return;
        lock (session.Gate)
        {
            var changed = false;
            foreach (var (name, value) in response.Cookies)
            {
                if (string.IsNullOrEmpty(value) || value.Equals("deleted", StringComparison.OrdinalIgnoreCase))
                {
                    changed |= session.Cookies.Remove(name);
                }
                else
                {
                    session.Cookies[name] = value;
                    changed = true;
                }
            }

            if (!changed)
                return;
            session.Account.Secrets["cookies"] = CookieHeader(session.Cookies);
            if (session.Cookies.TryGetValue("GOD_UUID", out var uid) && uid.Length > 0)
                session.Account.Secrets["uid"] = uid;
        }
    }

    /// <summary>
    /// 网页会话保鲜：与 ds.163.com 前端一致，POST /v1/web/base/login 空对象即可轮换 JSESSIONID。
    /// 返回 true 表示拿到了新的会话。
    /// </summary>
    private static async Task<bool> RefreshWebSessionAsync(WebSession session, CancellationToken ct)
    {
        bool hasXsrf;
        lock (session.Gate)
            hasXsrf = session.Xsrf.Length > 0;
        if (!hasXsrf)
            return false;
        var (_, root) = await WebPostAsync(session, WebBaseLoginUrl, "{}", "刷新网易大神会话", ct).ConfigureAwait(false);
        var code = NodeStr(root, "code");
        return root != null && (code.Length == 0 || code == "200");
    }

    private static async Task<bool> RefreshWebSessionOnceAsync(WebSession session, CancellationToken ct)
    {
        await session.RefreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (DateTimeOffset.UtcNow - session.LastRefreshAt < TimeSpan.FromSeconds(3))
                return true;
            var ok = await RefreshWebSessionAsync(session, ct).ConfigureAwait(false);
            if (ok)
                session.LastRefreshAt = DateTimeOffset.UtcNow;
            return ok;
        }
        finally
        {
            session.RefreshGate.Release();
        }
    }

    /// <summary>带「过期（code 873）→ 刷新会话 → 重试一次」的网页端 POST；并发命中 873 时只刷新一次。</summary>
    private static async Task<(ApiResponse Response, JsonObject? Root)> WebPostWithRefreshAsync(
        WebSession session, string url, string json, string stepName, CancellationToken ct)
    {
        var first = await WebPostAsync(session, url, json, stepName, ct).ConfigureAwait(false);
        if (IsRiskRoot(first.Root, first.Response.StatusCode))
            return first;
        if (!IsSessionExpired(first.Root))
            return first;
        if (!await RefreshWebSessionOnceAsync(session, ct).ConfigureAwait(false))
            return first;
        return await WebPostAsync(session, url, json, stepName, ct).ConfigureAwait(false);
    }

    private static bool IsSessionExpired(JsonNode? root)
        => NodeStr(root, "code") is "873" or "873.0";

    /// <summary>网易大神网页接口的风控/限流信号；必须在 873 会话刷新之前判断，避免把风控当过期反复换取会话。</summary>
    private static bool IsRiskRoot(JsonObject? root, int statusCode = 0)
    {
        if (statusCode is 403 or 429) return true;
        var code = NodeStr(root, "code");
        if (code is "403" or "429" or ".403" or "403.0" or "429.0" or "1034" or "10035" or "5003" or "10041" or "-110") return true;
        var message = FirstNonEmpty(NodeStr(root, "errmsg"), NodeStr(root, "message"), NodeStr(root, "msg"));
        return RefreshHealthLedger.ClassifyMessage(message + " " + (statusCode > 0 ? "HTTP " + statusCode : string.Empty)) == RefreshFailureKind.PlatformVerificationOrRateLimit;
    }

    private static bool IsTerminalFailure(RefreshFailureKind kind)
        => kind is RefreshFailureKind.PlatformVerificationOrRateLimit or RefreshFailureKind.LoginExpired;

    private static bool IsTrue(JsonNode? node)
    {
        var text = Scalar(node);
        return text.Equals("true", StringComparison.OrdinalIgnoreCase) || text == "1";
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

    private static CheckinOutcome Outcome(AccountRecord account, bool success, bool already, string message,
        string step = "大神每日签到", string game = "网易大神", string role = "",
        string rewards = "", string progress = "", RefreshFailureKind failureKind = RefreshFailureKind.None)
    {
        var kind = success ? RefreshFailureKind.None : failureKind != RefreshFailureKind.None ? failureKind : RefreshHealthLedger.ClassifyMessage(message);
        if (!success && kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
        return new()
        {
            AccountId = account.Id,
            Community = Community.Netease,
            AccountName = account.DisplayName,
            Step = step,
            Game = game,
            Role = role,
            Success = success,
            AlreadySigned = already,
            RequiresVerification = !success && kind == RefreshFailureKind.PlatformVerificationOrRateLimit,
            FailureKind = kind,
            Message = message,
            Rewards = rewards,
            Progress = progress,
        };
    }

    private static CheckinOutcome WelfareOutcome(AccountRecord account, string game, string role,
        bool success, bool already, string message, string rewards = "", RefreshFailureKind failureKind = RefreshFailureKind.None)
        => Outcome(account, success, already, message, "阴阳师福利签到", game, role, rewards, failureKind: failureKind);

    private static CheckinOutcome Fail(AccountRecord account, string message, RefreshFailureKind failureKind = RefreshFailureKind.None) => Outcome(account, false, false, message, failureKind: failureKind);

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
