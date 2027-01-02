using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 米游社（原神 / 崩坏：星穹铁道 / 绝区零 等）。
/// 登录：
///   · 手机号：原生接口 createLoginCaptcha → loginByMobileCaptcha（RSA 加密手机号，必要时按 X-Rpc-Aigis 完成极验滑块），
///     与开源项目 TeyvatGuide / MHY_Scanner 的实现一致；拿到 stoken 后走 V2 换票取得 cookie_token。
///   · 扫码：米游社 App 扫码（app/createQRLogin + app/queryQRLoginStatus）。
///   · 手动导入 Cookie。
/// 签到：米游社社区打卡（bbs signIn）+ 游戏签到福利（api-takumi luna info/sign，需 DS + x-rpc-signgame）。
/// </summary>
public sealed class MiHoYoAdapter : ICommunityAdapter, IPhoneLoginAdapter, IPasswordLoginAdapter, IGameInfoProvider, IBattleRecordProvider
{
    private const string BbsVersion = "2.106.2";
    private const string RecordBase = "https://api-takumi-record.mihoyo.com";
    private const string RecordSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string RecordAppVersion = "2.11.1";
    private const string QrVersion = "2.90.1";
    private const string AppId = "bll8iq97cem8";

    // 签到请求画像必须成组匹配，不能拿登录页的 UA、旧版本号和另一套 salt 拼在一起。
    // 来源：Womsxd/MihoyoBBSTools master（2026-12，mihoyobbs_version=2.117.0、setting.py/gamecheckin.py/mihoyobbs.py）。
    // 网页端游戏福利：手机网页 UA + client_type=5 + mihoyobbs_salt_web；社区 App：okhttp UA + client_type=2 + x6 DS2。
    // 这些字段会随官方客户端更新；服务端以 -10001 拒绝时应停用旧画像并更新版本，而不是重试或换随机 UA。
    private const string CheckinProfileVersion = "2.117.0";
    private const string CheckinGameSalt = "4751cb5557bfad5e249e58462c39fb0a";
    private const string CheckinBbsUserAgent = "okhttp/4.9.3";
    private const string CheckinGameUserAgent =
        "Mozilla/5.0 (Linux; Android 12; Unspecified Device) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Version/4.0 Chrome/103.0.5060.129 Mobile Safari/537.36 miHoYoBBS/2.117.0";
    private const string PassportSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string PassportExchangeSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";
    /// <summary>网页端账号密码登录专用 DS salt（与短信登录、游戏记录 salt 不同）。</summary>
    private const string PasswordLoginSalt = "LyD1rXqMv2GJhnwdvCBjFOKGiKuLY3aO";
    private const string ExchangeAppVersion = "2.119.0";
    private const string ExchangeSdkVersion = "2.44.0";
    private const string LoginAppVersion = "2.119.0";
    private const string LoginUserAgent = "Mozilla/5.0 (Linux; Android 12) Mobile miHoYoBBS/2.119.0";
    private const string BbsSalt = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";
    private const string BbsBase = "https://bbs-api.miyoushe.com";
    private const string DeviceFpApi = "https://public-data-api.mihoyo.com/device-fp/api/getFp";
    private const string MiscCreateVerificationUrl = BbsBase + "/misc/api/createVerification?is_high=true";
    private const string MiscVerifyVerificationUrl = BbsBase + "/misc/api/verifyVerification";
    private const string MiscBbsVersion = "2.121.0";

    // 预防优先：签到的每一次真实网络请求（不只写请求）都经过同一个随机节拍器，
    // 间隔 2.2–6.0 秒；进程内跨账号串行，绝不固定整点/固定毫秒节奏或并发突发。
    // 只有用户主动关闭稳健模式才会请求社区签到；默认只读游戏签到状态并提交一次游戏签到。
    private const int SignWriteSpacingMs = 2200;
    private const int SignWriteJitterMaxMs = 3800;
    private static readonly SemaphoreSlim CheckinPacingGate = new(1, 1);

    private static readonly TimeSpan NoteChallengeReuseWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan NoteVerifiedSuppressWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan NotePromptCooldown = TimeSpan.FromMinutes(3);
    private const string PassportRsaPublicKey =
        "MIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDDvekdPMHN3AYhm/vktJT+YJr7cI5DcsNKqdsx5DZX0gDuWFuIjzdwButrIYPNmRJ1G8ybDIF7oDW2eEpm5sMbL9zs9ExXCdvqrn51qELbqj0XxtMTIpaCHFSI50PfPpTFV9Xt/hmyVwokoOXFlAEgCn+QCgGs52bFoYMtyi+xEQIDAQAB";

    private const string MobileUserAgent =
        "Mozilla/5.0 (Linux; Android 12; Unspecified Device) AppleWebKit/537.36 (KHTML, like Gecko) " +
        "Version/4.0 Chrome/103.0.5060.129 Mobile Safari/537.36 miHoYoBBS/2.106.2";

    private const string QrUserAgent = "Mozilla/5.0 miHoYoBBS/2.90.1 Capture/2.2.0";

    private static readonly string[] PassportHosts =
    {
        "https://passport-api.mihoyo.com",
        "https://passport-api.miyoushe.com",
    };

    private static readonly string[] TakumiHosts =
    {
        "https://api-takumi.mihoyo.com",
        "https://api-takumi.miyoushe.com",
    };

    private static readonly GameDef[] Games =
    {
        new("原神", "hk4e_cn", "e202311201442471", "hk4e", "luna", "2"),
        new("崩坏：星穹铁道", "hkrpg_cn", "e202304121516551", "hkrpg", "luna", "6"),
        new("绝区零", "nap_cn", "e202406242138391", "zzz", "lunazzz", "8"),
        new("崩坏3", "bh3_cn", "e202306201626331", "bh3", "luna", "1"),
        new("未定事件簿", "nxx_cn", "e202202251749321", "nxx", "luna", "4"),
        new("崩坏学园2", "bh2_cn", "e202203291431091", "bh2", "luna", "3"),
        new("星布谷地", "hyg_cn", "e202611241658231", "hyg", "luna/hyg", "950"),
    };

    private readonly Func<string> _deviceIdProvider;
    private readonly ConcurrentDictionary<string, NoteVerificationState> _noteVerifyStates = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _notePromptByAccount = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _captchaGate = new(1, 1);
    private string? _loginDeviceId;
    private string? _loginDeviceFp;
    private string? _loginDeviceName;
    private string? _loginDeviceModel;

    private sealed class NoteVerificationState
    {
        public string Challenge = string.Empty;
        public DateTimeOffset ChallengeExpires;
        public DateTimeOffset SuppressUntil;
    }

    private enum NoteVerifyOutcome
    {
        None,
        Verified,
        Cancelled,
        Failed,
        Cooldown,
        StillBlocked,
    }

    private readonly record struct NoteRequestResult(ApiResponse Response, NoteVerifyOutcome Outcome);

    public MiHoYoAdapter(Func<string> deviceIdProvider)
    {
        _deviceIdProvider = deviceIdProvider;
    }

    public Community Community => Community.MiHoYo;

    public bool SupportsQrLogin => true;

    public bool RequiresCaptcha => false;

    public bool SupportsPasswordLogin => true;

    /// <summary>默认稳健模式：只领游戏内签到奖励，跳过社区打卡、积分探测、奖励日历补全与每日重复角色查询。用户显式关闭后才增加社区奖励请求。</summary>
    public bool SafeCheckinMode { get; set; } = true;

    /// <summary>
    /// 米游社在触发风控时会在响应头返回 X-Rpc-Aigis，需要界面弹出极验组件并把验证结果 JSON 返回。
    /// 返回 null 表示用户取消验证。
    /// </summary>
    public Func<PhoneCaptchaChallenge, CancellationToken, Task<string?>>? CaptchaSolver { get; set; }

    /// <summary>便笺读取遇到验证时是否允许弹出并复用应用内人机验证。默认关闭；需要验证时只提示用户主动到官方 App 处理，之后由用户手动重试一次。此开关不影响用户主动登录时的官方滑块。</summary>
    public bool AllowInteractiveNoteVerification { get; set; } = false;

    public string ImportHint =>
        "粘贴米游社的 Cookie（需包含 cookie_token / cookie_token_v2）。\n" +
        "如需同时完成社区打卡，建议包含 stoken / stoken_v2，或直接使用手机号 / 扫码登录。";

    public bool IsGameSupported(string gameKey, string gameName)
    {
        var key = gameKey ?? string.Empty;
        if (Games.Any(g => g.Biz == key))
            return true;
        return Games.Any(g => g.Name == gameName);
    }

    // ---------------- 扫码登录（米游社 App） ----------------

    public async Task<QrLoginSession> BeginQrLoginAsync(CancellationToken cancellationToken)
    {
        var deviceId = _deviceIdProvider();
        if (string.IsNullOrWhiteSpace(deviceId))
            deviceId = Guid.NewGuid().ToString();
        var deviceFp = NewDeviceFp();
        var headers = QrHeaders(deviceId, deviceFp, "{}");

        var response = await WithHostFailoverAsync(PassportHosts, host => HttpUtil.PostJsonAsync(
            $"{host}/account/ma-cn-passport/app/createQRLogin", "{}", headers, cancellationToken));

        var data = response.Json?["data"];
        var url = Str(data?["url"]);
        var ticket = Str(data?["ticket"]);

        if (response.RetCode != 0 || string.IsNullOrEmpty(url) || string.IsNullOrEmpty(ticket))
            throw new InvalidOperationException($"二维码创建失败：{Describe(response)}");

        return new QrLoginSession
        {
            Id = ticket,
            QrContent = url,
            Hint = "打开「米游社」App → 右上角扫一扫 → 确认登录",
            State = new QrState(ticket, deviceId, deviceFp),
        };
    }

    public async Task<QrPollResult> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken)
    {
        var state = (QrState)session.State!;
        var body = JsonSerializer.Serialize(new { ticket = state.Ticket });
        var headers = QrHeaders(state.DeviceId, state.DeviceFp, body);

        var response = await WithHostFailoverAsync(PassportHosts, host => HttpUtil.PostJsonAsync(
            $"{host}/account/ma-cn-passport/app/queryQRLoginStatus", body, headers, cancellationToken));

        if (response.RetCode == -3501)
            return QrPollResult.Of(QrPollState.Expired, "二维码已失效，请刷新");
        if (response.RetCode == -3505)
            return QrPollResult.Of(QrPollState.Cancelled, "已在手机上取消登录");
        if (response.RetCode != 0)
            return QrPollResult.Of(QrPollState.Failed, Describe(response));

        var data = response.Json?["data"];
        var status = Str(data?["status"]);
        switch (status)
        {
            case "Init":
            case "Created":
            case "Pending":
                return QrPollResult.Of(QrPollState.Pending, "等待扫码…");
            case "Scanned":
                return QrPollResult.Of(QrPollState.Scanned, "已扫码，请在手机上确认登录");
            case "Confirmed":
            {
                var tokens = data?["tokens"] as JsonArray;
                var stoken = tokens?
                    .Where(t => ReadInt(t?["token_type"]) == 1)
                    .Select(t => Str(t?["token"]))
                    .FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? string.Empty;
                if (string.IsNullOrEmpty(stoken))
                    stoken = tokens?.FirstOrDefault()?["token"]?.ToString() ?? string.Empty;
                if (string.IsNullOrEmpty(stoken))
                    stoken = Str(data?["token"]);
                if (string.IsNullOrEmpty(stoken))
                    return QrPollResult.Of(QrPollState.Failed, "登录确认成功，但未返回会话凭据");
                var info = data?["user_info"];
                var mid = Str(info?["mid"]);
                var aid = Str(info?["aid"]);
                if (string.IsNullOrEmpty(aid))
                    aid = Str(info?["uid"]);
                return QrPollResult.Of(QrPollState.Confirmed, "登录成功",
                    new QrPayload(stoken, mid, aid, state.DeviceId, state.DeviceFp));
            }
            case "Canceled":
            case "Cancelled":
                return QrPollResult.Of(QrPollState.Cancelled, "已在手机上取消登录");
            case "Expired":
                return QrPollResult.Of(QrPollState.Expired, "二维码已失效，请刷新");
            default:
                return QrPollResult.Of(QrPollState.Pending, "等待扫码…");
        }
    }

    public async Task<AccountRecord> CompleteQrLoginAsync(
        QrLoginSession session, QrPollResult result, CancellationToken cancellationToken)
    {
        var payload = (QrPayload)result.Payload!;
        return await BuildAccountFromStokenAsync(
            payload.DeviceId, payload.DeviceFp, payload.Stoken, payload.Aid, payload.Mid, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// 抽卡专用：刚由官方 App 扫码确认的会话只换取角色列表，并立即用 stoken 签发只读 authkey。
    /// 不保存新账号、不把 stoken 写入抽卡记录；原神与绝区零支持，其余游戏如实返回不支持。
    /// </summary>
    public async Task<GachaIssuedAuthorization> AuthorizeGachaFromQrAsync(
        QrLoginSession session, QrPollResult result, string gameKey, CancellationToken cancellationToken)
    {
        if (!GachaLoginService.SupportsDirectLogin(gameKey))
            return new GachaIssuedAuthorization { GameKey = gameKey, Error = "当前游戏暂不支持用登录态自动签发抽卡授权；请使用官方分享链接或 UIGF/SRGF 文件导入。" };
        if (result.State != QrPollState.Confirmed || result.Payload is not QrPayload payload || session.State is not QrState state)
            return new GachaIssuedAuthorization { GameKey = gameKey, Error = "扫码登录尚未确认，请重新扫码。" };
        try
        {
            var transient = await BuildAccountFromStokenAsync(
                state.DeviceId, state.DeviceFp, payload.Stoken, payload.Aid, payload.Mid, cancellationToken).ConfigureAwait(false);
            var role = transient.Roles.FirstOrDefault(r => GachaGameCatalog.GameKeyFromBiz(r.GameKey) == gameKey);
            if (role == null)
            {
                var name = GachaGameCatalog.Get(gameKey)?.DisplayName ?? gameKey;
                return new GachaIssuedAuthorization { GameKey = gameKey, Error = $"这个米游社账号下没有查到{name}角色，请确认账号或切换游戏后再试。" };
            }
            return await GachaLoginService.IssueAuthKeyAsync(
                gameKey, role.Uid, role.Region, payload.Stoken, payload.Mid, payload.Aid,
                state.DeviceId, state.DeviceFp, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new GachaIssuedAuthorization { GameKey = gameKey, Error = "扫码已确认，但读取角色或签发只读授权失败：" + ex.Message };
        }
    }

    // ---------------- 手机号 + 短信验证码登录（原生接口） ----------------

    public async Task<PhoneLoginSession> SendPhoneCodeAsync(string phone, string? captchaJson, CancellationToken cancellationToken)
    {
        var mobile = (phone ?? string.Empty).Trim();
        if (!Regex.IsMatch(mobile, @"^1[3-9]\d{9}$"))
            throw new InvalidOperationException("请输入正确的 11 位手机号");

        EnsureLoginDevice();
        var body = JsonSerializer.Serialize(new
        {
            area_code = RsaEncrypt("+86"),
            mobile = RsaEncrypt(mobile),
        });
        var response = await PostLoginApiAsync(
            "/account/ma-cn-verifier/verifier/createLoginCaptcha", body, includeGameBiz: true, cancellationToken).ConfigureAwait(false);
        if (response.RetCode != 0)
            throw new InvalidOperationException(DescribeLoginError(response, "发送验证码"));

        var actionType = Str(response.Json?["data"]?["action_type"]);
        if (string.IsNullOrEmpty(actionType))
            throw new InvalidOperationException("发送验证码失败：响应缺少 action_type");

        return new PhoneLoginSession
        {
            Phone = mobile,
            DeviceCode = _loginDeviceId ?? string.Empty,
            ActionType = actionType,
            ExpiresAt = DateTimeOffset.Now.AddMinutes(10),
        };
    }

    public async Task<AccountRecord> LoginByPhoneAsync(PhoneLoginSession session, string code, CancellationToken cancellationToken)
    {
        var mobile = (session.Phone ?? string.Empty).Trim();
        var smsCode = (code ?? string.Empty).Trim();
        if (!Regex.IsMatch(mobile, @"^1[3-9]\d{9}$"))
            throw new InvalidOperationException("手机号格式错误，请重新获取验证码");
        if (!Regex.IsMatch(smsCode, @"^\d{4,8}$"))
            throw new InvalidOperationException("请输入短信中的数字验证码");
        if (session.ExpiresAt <= DateTimeOffset.Now)
            throw new InvalidOperationException("本次验证码已超时，请重新获取");

        EnsureLoginDevice();
        var actionType = string.IsNullOrEmpty(session.ActionType) ? "login_by_mobile_captcha" : session.ActionType;
        var body = JsonSerializer.Serialize(new
        {
            area_code = RsaEncrypt("+86"),
            mobile = RsaEncrypt(mobile),
            action_type = actionType,
            captcha = smsCode,
        });
        var response = await PostLoginApiAsync(
            "/account/ma-cn-passport/app/loginByMobileCaptcha", body, includeGameBiz: false, cancellationToken).ConfigureAwait(false);
        if (response.RetCode != 0)
        {
            if (response.RetCode == -3205)
                throw new InvalidOperationException("短信验证码错误，请检查后重试");
            throw new InvalidOperationException(DescribeLoginError(response, "验证码登录"));
        }

        var data = response.Json?["data"];
        var stoken = Str(data?["token"]?["token"]);
        var aid = Str(data?["user_info"]?["aid"]);
        var mid = Str(data?["user_info"]?["mid"]);
        if (string.IsNullOrEmpty(stoken))
            throw new InvalidOperationException("登录成功但未返回会话凭据，请重试");

        return await BuildAccountFromStokenAsync(
            _loginDeviceId ?? string.Empty, _loginDeviceFp ?? string.Empty, stoken, aid, mid, cancellationToken).ConfigureAwait(false);
    }

    // ---------------- 账号 / 手机号 / 邮箱 + 密码（官方网页通行证） ----------------

    /// <summary>
    /// 官方网页通行证 loginByPassword：账号与密码都做 RSA PKCS#1 v1.5 加密，DS 使用登录专用 salt。
    /// 成功响应直接通过 Set-Cookie 下发 ltoken_v2 / cookie_token_v2 会话，不依赖短信或扫码。
    /// 密码只存在于本次请求内存，不写入日志、异常文本或账号记录。
    /// </summary>
    public async Task<AccountRecord> LoginByPasswordAsync(string account, string password, CancellationToken cancellationToken)
    {
        var loginName = (account ?? string.Empty).Trim();
        var secret = password ?? string.Empty;
        if (loginName.Length == 0)
            throw new InvalidOperationException("请输入米游社账号、手机号或邮箱");
        if (secret.Length == 0)
            throw new InvalidOperationException("请输入通行证密码");
        if (loginName.Length > 128 || secret.Length > 128)
            throw new InvalidOperationException("账号或密码过长，请检查后重试");

        EnsureLoginDevice();
        var body = JsonSerializer.Serialize(new
        {
            account = RsaEncrypt(loginName),
            password = RsaEncrypt(secret),
        });

        var response = await PostWebPasswordAsync(body, null, cancellationToken).ConfigureAwait(false);
        if (response.RetCode != 0)
        {
            var aigisHeader = response.Header("x-rpc-aigis");
            if (string.IsNullOrEmpty(aigisHeader))
                throw new InvalidOperationException(DescribePasswordLoginError(response));

            var aigis = await SolveAigisAsync(aigisHeader, cancellationToken).ConfigureAwait(false);
            response = await PostWebPasswordAsync(body, aigis, cancellationToken).ConfigureAwait(false);
            if (response.RetCode != 0)
                throw new InvalidOperationException(DescribePasswordLoginError(response));
        }

        return await BuildAccountFromWebCookiesAsync(response, cancellationToken).ConfigureAwait(false);
    }

    private Task<ApiResponse> PostWebPasswordAsync(string body, string? aigis, CancellationToken cancellationToken)
    {
        EnsureLoginDevice();
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Content-Type"] = "application/json",
            ["User-Agent"] = LoginUserAgent,
            ["x-rpc-device_id"] = _loginDeviceId ?? string.Empty,
            ["x-rpc-device_fp"] = _loginDeviceFp ?? string.Empty,
            ["x-rpc-device_name"] = _loginDeviceName ?? string.Empty,
            ["x-rpc-device_model"] = _loginDeviceModel ?? string.Empty,
            ["x-rpc-platform"] = "4",
            ["x-rpc-app_id"] = AppId,
            ["x-rpc-client_type"] = "4",
            ["x-rpc-source"] = "v2.webLogin",
            ["x-rpc-game_biz"] = "bbs_cn",
            ["x-rpc-sdk_version"] = "2.31.0",
            ["ds"] = PasswordLoginDs(),
        };
        if (!string.IsNullOrEmpty(aigis))
            headers["x-rpc-aigis"] = aigis;
        return WithHostFailoverAsync(PassportHosts, host => HttpUtil.PostJsonAsync(
            host + "/account/ma-cn-passport/web/loginByPassword", body, headers, cancellationToken));
    }

    /// <summary>网页登录 DS：md5(salt=...&t=...&r=...)；r 为 6 位小写十六进制。</summary>
    private static string PasswordLoginDs()
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
        var raw = $"salt={PasswordLoginSalt}&t={t}&r={r}";
        var digest = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(raw))).ToLowerInvariant();
        return $"{t},{r},{digest}";
    }

    private static string DescribePasswordLoginError(ApiResponse response)
    {
        var message = response.Message;
        var detail = string.IsNullOrEmpty(message) ? $"retcode {response.RetCode}" : $"{message}（{response.RetCode}）";
        return response.RetCode switch
        {
            -3102 => "安全验证未通过，请重新点击登录并完成滑块验证",
            -3101 => $"需要完成安全验证（{detail}），请重试",
            -3006 => $"请求过于频繁（{detail}），请稍后再试",
            -3235 => "账号存在安全风险，请先到米游社官方 App 处理后再登录",
            -3201 or -3254 => "账号已被限制登录，请先到米游社官方 App 查看处理",
            -4400 => "账号已锁定，请稍后再试或到米游社官方 App 查看",
            _ => $"米游社账号密码登录失败：{detail}",
        };
    }

    private async Task<AccountRecord> BuildAccountFromWebCookiesAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in response.Cookies)
        {
            if (!string.IsNullOrWhiteSpace(pair.Key) && !string.IsNullOrWhiteSpace(pair.Value))
                dict[pair.Key.Trim()] = pair.Value.Trim();
        }

        var cookieToken = Pick(dict, "cookie_token_v2", "cookie_token");
        var ltoken = Pick(dict, "ltoken_v2", "ltoken");
        var stoken = Pick(dict, "stoken_v2", "stoken");
        if (cookieToken.Length == 0 || ltoken.Length == 0)
            throw new InvalidOperationException("登录成功，但官方没有返回完整的会话 Cookie（cookie_token_v2 / ltoken_v2）。请重试，或改用手机号登录 / 扫码登录。");

        var data = response.Json?["data"];
        var mid = Pick(dict, "mid_v2", "ltmid_v2", "account_mid_v2", "mid");
        var uid = Pick(dict, "stuid_v2", "stuid", "ltuid_v2", "ltuid", "account_id_v2", "account_id", "login_uid");
        if (uid.Length == 0) uid = Str(data?["user_info"]?["aid"]);
        if (uid.Length == 0) uid = Str(data?["user_info"]?["uid"]);
        if (mid.Length == 0) mid = Str(data?["user_info"]?["mid"]);

        var full = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase)
        {
            ["cookie_token"] = cookieToken,
            ["ltoken_v2"] = ltoken,
        };
        if (stoken.Length > 0) full["stoken"] = stoken;
        if (mid.Length > 0) full["mid"] = mid;
        if (uid.Length > 0) full["uid"] = uid;
        var cookie = BuildCookie(full);

        var deviceId = _loginDeviceId ?? string.Empty;
        var deviceFp = _loginDeviceFp ?? string.Empty;
        var account = new AccountRecord
        {
            Community = Community,
            DisplayName = "米游社账号",
            Identity = uid,
            Secrets =
            {
                ["cookie"] = cookie,
                ["stoken"] = stoken,
                ["mid"] = mid,
                ["uid"] = uid,
                ["cookie_token"] = cookieToken,
                ["ltoken_v2"] = ltoken,
            },
            Meta =
            {
                ["deviceId"] = deviceId,
                ["deviceFp"] = deviceFp,
                ["loginMethod"] = "password",
            },
        };

        var (retcode, message, roles) = await GetRolesAsync(cookie, null, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (retcode == 0 && roles.Count > 0)
        {
            account.DisplayName = roles[0].Nickname;
            account.Roles = MapRoles(roles);
            if (string.IsNullOrEmpty(account.Identity))
                account.Identity = roles[0].Uid;
        }
        else if (retcode != 0 && IsAuthError(retcode))
        {
            throw new InvalidOperationException($"密码验证成功，但读取角色失败：{(string.IsNullOrEmpty(message) ? $"retcode {retcode}" : message)}。请稍后重试。");
        }
        else if (retcode != 0)
        {
            account.Meta["roleError"] = message;
        }

        return account;
    }

    private void EnsureLoginDevice()
    {
        if (!string.IsNullOrEmpty(_loginDeviceId))
            return;
        var deviceId = _deviceIdProvider();
        _loginDeviceId = string.IsNullOrWhiteSpace(deviceId) ? Guid.NewGuid().ToString() : deviceId;
        _loginDeviceFp = NewDeviceFp();
        _loginDeviceName = RandomUpper(12);
        _loginDeviceModel = RandomUpper(6);
    }

    private async Task<ApiResponse> PostLoginApiAsync(
        string path, string body, bool includeGameBiz, CancellationToken cancellationToken)
    {
        var response = await PostWithLoginHeadersAsync(path, body, null, includeGameBiz, cancellationToken).ConfigureAwait(false);
        var aigisHeader = response.Header("x-rpc-aigis");
        if (response.RetCode == 0 || string.IsNullOrEmpty(aigisHeader))
            return response;

        // 服务端要求人机验证：解析 X-Rpc-Aigis，调用界面极验组件，带 aigis 重试一次。
        var aigis = await SolveAigisAsync(aigisHeader, cancellationToken).ConfigureAwait(false);
        return await PostWithLoginHeadersAsync(path, body, aigis, includeGameBiz, cancellationToken).ConfigureAwait(false);
    }

    private Task<ApiResponse> PostWithLoginHeadersAsync(
        string path, string body, string? aigis, bool includeGameBiz, CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Content-Type"] = "application/json",
            ["User-Agent"] = LoginUserAgent,
            ["Referer"] = "https://user.miyoushe.com/",
            ["x-rpc-app_version"] = LoginAppVersion,
            ["x-rpc-client_type"] = "2",
            ["x-rpc-app_id"] = AppId,
            ["x-rpc-device_id"] = _loginDeviceId ?? string.Empty,
            ["x-rpc-device_fp"] = _loginDeviceFp ?? string.Empty,
            ["x-rpc-device_name"] = _loginDeviceName ?? string.Empty,
            ["x-rpc-device_model"] = _loginDeviceModel ?? string.Empty,
            ["DS"] = PassportDs(BbsSalt, string.Empty, body),
        };
        if (includeGameBiz)
            headers["x-rpc-game_biz"] = "hk4e_cn";
        if (!string.IsNullOrEmpty(aigis))
            headers["x-rpc-aigis"] = aigis;

        return WithHostFailoverAsync(PassportHosts, host => HttpUtil.PostJsonAsync(host + path, body, headers, cancellationToken));
    }

    private async Task<string> SolveAigisAsync(string aigisHeader, CancellationToken cancellationToken)
    {
        if (CaptchaSolver == null)
            throw new InvalidOperationException("需要完成安全验证，但当前环境不支持验证组件");

        JsonNode? root;
        try
        {
            root = JsonNode.Parse(aigisHeader);
        }
        catch
        {
            throw new InvalidOperationException("安全验证数据解析失败，请重试");
        }

        var sessionId = Str(root?["session_id"]);
        var mmtType = ReadInt(root?["mmt_type"]);
        var dataNode = root?["data"];
        var dataJson = dataNode is JsonValue value && value.TryGetValue<string>(out var dataText)
            ? dataText
            : dataNode?.ToJsonString() ?? "{}";
        if (string.IsNullOrEmpty(sessionId))
            throw new InvalidOperationException("安全验证会话缺失，请重试");

        var solved = await CaptchaSolver(new PhoneCaptchaChallenge
        {
            SessionId = sessionId,
            MmtType = mmtType,
            DataJson = dataJson,
            Provider = "miHoYo",
        }, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(solved))
            throw new InvalidOperationException("已取消安全验证");

        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(solved));
        return $"{sessionId};{encoded}";
    }

    private static string DescribeLoginError(ApiResponse response, string action)
    {
        var message = response.Message;
        var detail = string.IsNullOrEmpty(message) ? $"retcode {response.RetCode}" : $"{message}（{response.RetCode}）";
        return response.RetCode switch
        {
            -3008 => $"手机号错误：{detail}",
            -3101 => $"触发安全验证（{detail}），请重试",
            -3006 => $"请求过于频繁（{detail}），请稍后再试",
            -3205 => $"短信验证码错误：{detail}",
            _ => $"米游社{action}失败：{detail}",
        };
    }

    private static string RsaEncrypt(string plainText)
    {
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PassportRsaPublicKey), out _);
        var encrypted = rsa.Encrypt(Encoding.UTF8.GetBytes(plainText), RSAEncryptionPadding.Pkcs1);
        return Convert.ToBase64String(encrypted);
    }

    private static string RandomUpper(int length)
    {
        const string chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        var buffer = new char[length];
        for (var i = 0; i < length; i++)
            buffer[i] = chars[Random.Shared.Next(chars.Length)];
        return new string(buffer);
    }

    private async Task<AccountRecord> BuildAccountFromStokenAsync(
        string deviceId, string deviceFp, string stoken, string aid, string mid, CancellationToken cancellationToken)
    {
        var candidates = new List<string>();
        foreach (var value in new[] { aid, mid })
        {
            if (!string.IsNullOrWhiteSpace(value) && !candidates.Contains(value))
                candidates.Add(value);
        }

        var derived = await DeriveCookieByStokenAsync(
            deviceId, deviceFp, stoken, mid, candidates, cancellationToken).ConfigureAwait(false);
        if (!derived.ok)
            throw new InvalidOperationException(derived.error);

        var uid = !string.IsNullOrEmpty(derived.uid) ? derived.uid : (candidates.FirstOrDefault() ?? string.Empty);
        var finalMid = !string.IsNullOrEmpty(mid) ? mid : (candidates.Skip(1).FirstOrDefault() ?? uid);

        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["stoken"] = stoken,
            ["cookie_token"] = derived.cookieToken,
        };
        if (!string.IsNullOrEmpty(derived.ltoken))
            dict["ltoken_v2"] = derived.ltoken;
        if (!string.IsNullOrEmpty(finalMid))
            dict["mid"] = finalMid;
        if (!string.IsNullOrEmpty(uid))
            dict["uid"] = uid;
        var cookie = BuildCookie(dict);

        var account = new AccountRecord
        {
            Community = Community,
            DisplayName = "米游社账号",
            Identity = uid,
            Secrets =
            {
                ["cookie"] = cookie,
                ["stoken"] = stoken,
                ["mid"] = finalMid,
                ["uid"] = uid,
                ["cookie_token"] = derived.cookieToken,
                ["ltoken_v2"] = derived.ltoken,
            },
            Meta = { ["deviceId"] = deviceId, ["deviceFp"] = deviceFp },
        };

        var (retcode, message, roles) = await GetRolesAsync(cookie, null, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (retcode == 0 && roles.Count > 0)
        {
            account.DisplayName = roles[0].Nickname;
            account.Roles = MapRoles(roles);
            if (string.IsNullOrEmpty(account.Identity))
                account.Identity = roles[0].Uid;
        }
        else if (retcode != 0)
        {
            account.Meta["roleError"] = IsAuthError(retcode) ? "登录状态无效：" + message : message;
        }

        return account;
    }

    // ---------------- 手动导入 ----------------

    public async Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken)
    {
        var cookie = NormalizeCookie(rawText);
        if (string.IsNullOrWhiteSpace(cookie))
            return null;

        var dict = ParseCookie(cookie);
        var cookieToken = Pick(dict, "cookie_token_v2", "cookie_token");
        var stoken = Pick(dict, "stoken_v2", "stoken");
        var mid = Pick(dict, "mid_v2", "ltmid_v2", "account_mid_v2", "mid");
        var uid = Pick(dict, "stuid_v2", "stuid", "ltuid_v2", "ltuid", "account_id_v2", "account_id", "login_uid");

        if (string.IsNullOrEmpty(cookieToken) && string.IsNullOrEmpty(stoken) && string.IsNullOrEmpty(Pick(dict, "ltoken_v2", "ltoken")))
            return null;

        var deviceId = _deviceIdProvider();
        if (string.IsNullOrWhiteSpace(deviceId))
            deviceId = Guid.NewGuid().ToString();
        var deviceFp = NewDeviceFp();

        var ltoken = Pick(dict, "ltoken_v2", "ltoken");
        if (!string.IsNullOrEmpty(stoken) && (string.IsNullOrEmpty(cookieToken) || string.IsNullOrEmpty(ltoken)))
        {
            var candidates = new List<string>();
            foreach (var value in new[] { uid, mid })
            {
                if (!string.IsNullOrWhiteSpace(value) && !candidates.Contains(value))
                    candidates.Add(value);
            }

            var derived = await DeriveCookieByStokenAsync(deviceId, deviceFp, stoken, mid, candidates, cancellationToken);
            if (derived.ok)
            {
                if (!string.IsNullOrEmpty(derived.cookieToken))
                    cookieToken = derived.cookieToken;
                if (!string.IsNullOrEmpty(derived.ltoken))
                    ltoken = derived.ltoken;
                if (!string.IsNullOrEmpty(derived.uid))
                    uid = derived.uid;
            }
        }

        var fullDict = new Dictionary<string, string>(dict, StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(cookieToken))
            fullDict["cookie_token"] = cookieToken;
        if (!string.IsNullOrEmpty(ltoken))
            fullDict["ltoken_v2"] = ltoken;
        if (!string.IsNullOrEmpty(stoken))
            fullDict["stoken"] = stoken;
        if (!string.IsNullOrEmpty(mid))
            fullDict["mid"] = mid;
        if (!string.IsNullOrEmpty(uid))
            fullDict["uid"] = uid;

        var fullCookie = BuildCookie(fullDict);
        var account = new AccountRecord
        {
            Community = Community,
            DisplayName = "米游社账号",
            Identity = uid,
            Secrets =
            {
                ["cookie"] = fullCookie,
                ["stoken"] = stoken,
                ["mid"] = mid,
                ["uid"] = uid,
                ["cookie_token"] = cookieToken,
                ["ltoken_v2"] = ltoken,
            },
            Meta = { ["deviceId"] = deviceId, ["deviceFp"] = deviceFp },
        };

        var (retcode, message, roles) = await GetRolesAsync(fullCookie, null, deviceId, deviceFp, cancellationToken);
        if (retcode != 0)
            throw new InvalidOperationException($"Cookie 无效：{(IsAuthError(retcode) ? "登录状态已过期" : message)}（{retcode}）");

        if (roles.Count > 0)
        {
            account.DisplayName = roles[0].Nickname;
            if (string.IsNullOrEmpty(account.Identity))
                account.Identity = roles[0].Uid;
            account.Roles = MapRoles(roles);
        }

        return account;
    }

    private static string NormalizeCookie(string rawText)
    {
        var text = (rawText ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;

        var cookieLine = text.Split('\n')
            .Select(l => l.Trim())
            .FirstOrDefault(l => l.StartsWith("cookie", StringComparison.OrdinalIgnoreCase));
        if (cookieLine != null)
        {
            var idx = cookieLine.IndexOf(':');
            if (idx >= 0)
                text = cookieLine[(idx + 1)..].Trim();
        }

        return text.Replace("\r", string.Empty).Replace("\n", " ");
    }

    private static Dictionary<string, string> ParseCookie(string text)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in text.Split(';'))
        {
            var item = part.Trim();
            if (item.Length == 0)
                continue;
            var idx = item.IndexOf('=');
            if (idx <= 0)
                continue;
            dict[item[..idx].Trim()] = item[(idx + 1)..].Trim();
        }

        return dict;
    }

    private static string Pick(Dictionary<string, string> dict, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (dict.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                return value;
        }

        return string.Empty;
    }

    private static string BuildCookie(Dictionary<string, string> d)
    {
        var outDict = new Dictionary<string, string>(d, StringComparer.OrdinalIgnoreCase);

        var cookieToken = Pick(d, "cookie_token_v2", "cookie_token");
        if (cookieToken.Length > 0)
        {
            outDict["cookie_token"] = cookieToken;
            outDict["cookie_token_v2"] = cookieToken;
        }

        var stoken = Pick(d, "stoken_v2", "stoken");
        if (stoken.Length > 0)
        {
            outDict["stoken"] = stoken;
            outDict["stoken_v2"] = stoken;
        }

        var ltoken = Pick(d, "ltoken_v2", "ltoken");
        if (ltoken.Length > 0)
        {
            outDict["ltoken"] = ltoken;
            outDict["ltoken_v2"] = ltoken;
        }

        var mid = Pick(d, "mid_v2", "ltmid_v2", "account_mid_v2", "mid");
        if (mid.Length > 0)
        {
            outDict["mid_v2"] = mid;
            outDict["ltmid_v2"] = mid;
            outDict["account_mid_v2"] = mid;
        }

        var uid = Pick(d, "stuid_v2", "stuid", "ltuid_v2", "ltuid", "account_id_v2", "account_id", "login_uid");
        if (uid.Length > 0)
        {
            outDict["stuid"] = uid;
            outDict["stuid_v2"] = uid;
            outDict["ltuid"] = uid;
            outDict["ltuid_v2"] = uid;
            outDict["account_id"] = uid;
            outDict["account_id_v2"] = uid;
            outDict["login_uid"] = uid;
        }

        return string.Join("; ", outDict.Select(kv => $"{kv.Key}={kv.Value}"));
    }

    // ---------------- 登录态校验与角色 ----------------

    public async Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        await EnsureCookieAsync(account, cancellationToken);
        var deviceId = EnsureDeviceId(account);
        var deviceFp = await EnsureServerDeviceFpAsync(account, deviceId, cancellationToken).ConfigureAwait(false);

        var (retcode, message, roles) = await GetRolesAsync(account.Secret("cookie"), null, deviceId, deviceFp, cancellationToken);
        if (retcode != 0)
        {
            if (RefreshHealthLedger.ClassifyMessage($"{message} retcode {retcode}") == RefreshFailureKind.PlatformVerificationOrRateLimit)
                return SessionCheck.Fail($"平台要求安全验证或频率限制（retcode {retcode}）。登录凭据不一定失效，无需反复重新登录；自动任务已暂停，请按官方提示人工处理后再手动重试。", RefreshFailureKind.PlatformVerificationOrRateLimit);
            if (IsAuthError(retcode))
                return SessionCheck.Fail("登录状态已过期，需要重新登录", RefreshFailureKind.LoginExpired);
            return SessionCheck.Fail($"登录态校验失败：{message}（{retcode}）", RefreshFailureKind.Other);
        }

        if (roles.Count == 0)
            return SessionCheck.Ok(account.DisplayName, account.Identity, account.Roles);

        return SessionCheck.Ok(
            string.IsNullOrEmpty(roles[0].Nickname) ? account.DisplayName : roles[0].Nickname,
            string.IsNullOrEmpty(account.Identity) ? roles[0].Uid : account.Identity,
            MapRoles(roles));
    }

    private List<RoleInfo> MapRoles(IEnumerable<GameRole> roles) => roles
        .Select(r => new RoleInfo
        {
            Game = r.GameName,
            GameKey = r.GameBiz,
            Name = string.IsNullOrEmpty(r.Nickname) ? "未命名角色" : r.Nickname,
            Uid = r.Uid,
            Server = RegionName(r.Region),
            Region = r.Region,
            Selected = IsGameSupported(r.GameBiz, r.GameName),
        })
        .ToList();

    private static string RegionName(string region) => region switch
    {
        "cn_gf01" => "官服",
        "cn_qd01" => "B服",
        "prod_gf_cn" => "官服",
        "prod_qd_cn" => "B服",
        _ => region,
    };

    // ---------------- 签到 ----------------

    /// <summary>所有米游社签到请求共用的节拍器：每次发送前至少等待随机 2.2–6.0 秒，跨账号串行；取消时立即结束，不用于重试。</summary>
    private static async Task SignWriteSpacingAsync(CancellationToken cancellationToken)
    {
        await CheckinPacingGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await Task.Delay(SignWriteSpacingMs + Random.Shared.Next(SignWriteJitterMaxMs + 1), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            CheckinPacingGate.Release();
        }
    }

    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var outcomes = new List<CheckinOutcome>();
        // 稳健模式不为了签到自动换票：缺 ltoken 只影响本模式已跳过的社区打卡，却会让每次签到额外发出数次换票写请求。
        // 游戏签到直接使用登录/校验后已有的 Cookie；凭据不完整时让用户主动重新登录，不在后台悄悄刷新。
        if (!SafeCheckinMode)
            await EnsureCookieAsync(account, cancellationToken);

        var cookie = account.Secret("cookie");
        if (string.IsNullOrWhiteSpace(cookie))
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, "未找到登录凭据，请重新登录"));
            return outcomes;
        }

        var deviceId = EnsureDeviceId(account);
        // 签到画像与已保存的设备指纹来源并不匹配（历史值可能是 iOS 指纹），且公开客户端签到只要求稳定的 device_id。
        // 签到不再申请/携带 device_fp，避免同一请求自称 Android Mi 6、指纹却来自另一平台。
        var deviceFp = string.Empty;

        // 稳健模式使用登录/校验时已保存的角色，省去每次签到前的全量角色查询；只有旧数据或未勾选时才向官方刷新。
        var freshRoles = new List<GameRole>();
        var reuseStoredRoles = SafeCheckinMode && account.Roles.Any(r => r.Selected &&
            !string.IsNullOrWhiteSpace(r.GameKey) && !string.IsNullOrWhiteSpace(r.Uid) && !string.IsNullOrWhiteSpace(r.Region));
        if (reuseStoredRoles)
        {
            freshRoles.AddRange(account.Roles.Where(r => r.Selected).Select(r => new GameRole(
                r.GameKey, string.IsNullOrWhiteSpace(r.Game) ? GameNameOf(r.GameKey) : r.Game, r.Uid, r.Region, r.Name, 0)));
        }

        var retcode = 0;
        var message = string.Empty;
        if (!reuseStoredRoles)
        {
            await SignWriteSpacingAsync(cancellationToken).ConfigureAwait(false);
            (retcode, message, freshRoles) = await GetRolesAsync(cookie, null, deviceId, deviceFp, cancellationToken);
        }
        if (retcode != 0)
        {
            var kind = RefreshHealthLedger.ClassifyMessage($"{message} retcode {retcode}");
            if (IsAuthError(retcode)) kind = RefreshFailureKind.LoginExpired;
            var failureMessage = kind == RefreshFailureKind.PlatformVerificationOrRateLimit
                ? (retcode == -10001
                    ? $"未完成 · 客户端请求未被接受（retcode {retcode}），登录不一定失效。本次已停止自动请求，请稍后重试或更新版本。"
                    : $"未完成 · 平台安全验证或频率限制（retcode {retcode}），登录不一定失效。本次已停止自动请求，请按官方提示人工处理后再手动重试。")
                : kind == RefreshFailureKind.LoginExpired
                    ? "登录状态已过期，需要重新登录"
                    : $"查询角色失败：{message}（{retcode}）";
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, failureMessage, failureKind: kind, needsVerification: kind == RefreshFailureKind.PlatformVerificationOrRateLimit));
            return outcomes;
        }

        // 根据用户在账号里勾选的角色确定本次要签到的游戏
        var selectedFresh = new List<GameRole>();
        if (account.Roles.Count == 0)
        {
            selectedFresh.AddRange(freshRoles.Where(r => IsGameSupported(r.GameBiz, r.GameName)));
        }
        else
        {
            foreach (var stored in account.Roles.Where(r => r.Selected))
            {
                var fresh = freshRoles.FirstOrDefault(f =>
                                f.Uid == stored.Uid &&
                                (string.IsNullOrEmpty(stored.GameKey) || stored.GameKey == f.GameBiz))
                            ?? freshRoles.FirstOrDefault(f =>
                                string.IsNullOrEmpty(stored.Uid) &&
                                (stored.GameKey == f.GameBiz || stored.Game == f.GameName));

                if (fresh == null)
                {
                    outcomes.Add(Outcome(account, "游戏签到", stored.Game, stored.Name, false, false,
                        "账号下未找到该角色（可能已换绑），请重新校验登录态"));
                    continue;
                }

                if (!selectedFresh.Any(x => x.Uid == fresh.Uid && x.GameBiz == fresh.GameBiz))
                    selectedFresh.Add(fresh);
            }
        }

        if (selectedFresh.Count == 0 && outcomes.Count == 0)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false,
                "未选择要签到的游戏（请右键账号或点击「选择游戏」勾选）"));
            return outcomes;
        }

        // 第一步：米游社社区打卡（每个已选游戏的社区版块各一次）
        var selectedGames = selectedFresh
            .Select(f => Games.FirstOrDefault(g => g.Biz == f.GameBiz))
            .Where(g => g != null)
            .Cast<GameDef>()
            .GroupBy(g => g.Biz)
            .Select(g => g.First())
            .ToList();

        // 第一步：米游社社区签到（每个已选游戏的社区版块各一次）
        var verificationBlocked = false;
        var authBlocked = false;
        var bbsGames = selectedGames.Where(g => !string.IsNullOrEmpty(g.BbsId)).ToList();
        // 稳健模式默认不做社区打卡：每个版块都是一次写请求，而且是否已签只能靠再次写 signIn 才知道。
        // 用户明确关闭稳健模式后才执行；无论哪种模式，游戏签到都只对官方状态 is_sign=false 的角色提交一次。
        if (!SafeCheckinMode && bbsGames.Count > 0)
        {
            var bbsCookie = BuildBbsCookie(account, cookie);
            var stoken = Pick(ParseCookie(bbsCookie), "stoken_v2", "stoken");
            var pointsBefore = await ReadBbsPointsAsync(bbsCookie, deviceId, deviceFp, cancellationToken);
            var results = new List<(GameDef Game, bool Ok, bool Already, string Message, string Rewards, bool NeedsVerify)>();

            async Task<(bool Ok, bool Already, string Message, string Rewards, bool NeedsVerify)> TryBbsSignAsync(GameDef game)
            {
                try
                {
                    var anySucceeded = results.Count > 0 && results.Any(r => r.Ok);
                    return await BbsSignAsync(bbsCookie, game.BbsId, stoken, deviceId, deviceFp,
                        anySucceeded, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    return (false, false, $"社区签到请求失败：{ex.Message}", string.Empty, false);
                }
            }

            // 每个已选游戏的社区版块独立判断；只有尚未提交的后续版块会被熔断，已完成/已签到的结果保留。
            foreach (var game in bbsGames)
            {
                if (verificationBlocked)
                {
                    results.Add((game, false, false,
                        "未完成 · 未自动尝试：本账号前面的版块已触发安全验证，为避免继续提交加重风控，本次未请求此版块。请先在米游社 App 完成验证并手动签到；这只影响尚未提交的社区打卡，已完成的游戏签到与奖励保留。",
                        string.Empty, false));
                    continue;
                }
                var result = await TryBbsSignAsync(game);
                results.Add((game, result.Ok, result.Already, result.Message, result.Rewards, result.NeedsVerify));
                if (result.NeedsVerify)
                    verificationBlocked = true;
            }

            if (pointsBefore.HasValue && results.Any(r => r.Ok && !r.Already) && !verificationBlocked)
            {
                var pointsAfter = await ReadBbsPointsAsync(bbsCookie, deviceId, deviceFp, cancellationToken);
                if (pointsAfter.HasValue && pointsAfter.Value > pointsBefore.Value)
                {
                    var delta = pointsAfter.Value - pointsBefore.Value;
                    var firstIndex = results.FindIndex(r => r.Ok && !r.Already);
                    if (firstIndex >= 0)
                    {
                        var first = results[firstIndex];
                        var rewardText = first.Rewards.Length > 0
                            ? $"{first.Rewards}、米游币 ×{delta}"
                            : $"米游币 ×{delta}";
                        results[firstIndex] = (first.Game, first.Ok, first.Already, first.Message, rewardText, first.NeedsVerify);
                    }
                }
            }

            foreach (var result in results)
                outcomes.Add(Outcome(account, "社区签到", result.Game.Name, string.Empty,
                    result.Ok, result.Already, result.Message, result.Rewards, needsVerification: result.NeedsVerify));
        }

        // 第二步：游戏签到福利
        foreach (var role in selectedFresh)
        {
            if (verificationBlocked || authBlocked)
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, role.Nickname, false, false,
                    verificationBlocked
                        ? "未完成 · 未自动尝试：本账号前面的请求已触发平台安全验证或频率限制，为避免继续请求加重风控，本次未再请求此角色。请按官方提示人工处理后再手动重试。"
                        : "未完成 · 未自动尝试：本账号登录已失效，继续请求其他角色也会失败，本次已停止。请重新登录后再手动重试。",
                    failureKind: verificationBlocked ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.LoginExpired));
                continue;
            }
            var game = Games.FirstOrDefault(g => g.Biz == role.GameBiz);
            if (game == null)
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, role.Nickname, false, false,
                    $"暂不支持「{role.GameName}」自动签到，请在「选择游戏」中取消勾选"));
                continue;
            }

            if (string.IsNullOrEmpty(role.Region) || string.IsNullOrEmpty(role.Uid))
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    "角色信息不完整，请先点击「校验登录态」刷新角色"));
                continue;
            }

            var info = await LunaAsync(
                HttpMethod.Get, game, "info",
                $"act_id={game.ActId}&lang=zh-cn&region={Uri.EscapeDataString(role.Region)}&uid={Uri.EscapeDataString(role.Uid)}",
                null, cookie, deviceId, deviceFp, cancellationToken);

            if (info.RetCode != 0)
            {
                var infoKind = RefreshHealthLedger.ClassifyMessage($"{info.Message} retcode {info.RetCode}");
                if (infoKind == RefreshFailureKind.PlatformVerificationOrRateLimit)
                {
                    verificationBlocked = true;
                    var infoStop = info.RetCode == -10001
                        ? $"未完成 · 客户端请求未被接受（retcode {info.RetCode}），无法确认今日状态。已停止自动请求，请稍后重试或更新版本。"
                        : $"未完成 · 需要安全验证或请求受限（retcode {info.RetCode}），无法确认今日状态。已停止自动请求，请按米游社官方提示处理后再手动重试。";
                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false, infoStop,
                        needsVerification: true, failureKind: infoKind));
                }
                else
                {
                    if (IsAuthError(info.RetCode))
                        authBlocked = true;
                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                        IsAuthError(info.RetCode)
                            ? "未完成 · 登录状态已过期，需要重新登录"
                            : $"未完成 · 查询签到状态失败：{Describe(info)}",
                        failureKind: IsAuthError(info.RetCode) ? RefreshFailureKind.LoginExpired : infoKind));
                }
                continue;
            }

            var infoData = info.Json?["data"];
            var isSign = ReadBool(infoData?["is_sign"]);
            var total = ReadInt(infoData?["total_sign_day"]);
            if (!isSign && ReadBool(infoData?["first_bind"]))
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    "首次绑定该游戏，请先在米游社 App 中手动签到一次后再使用自动签到"));
                continue;
            }

            if (isSign)
            {
                // 只有签到状态接口明确返回 is_sign=true 才算已签到。奖励日历为今日已到账奖励提供名称，不参与成功判定。
                // awards 下标 = 本月第 N 天 - 1（与 MihoyoBBSTools 的 sign_days - 1 一致）。
                var reward = !SafeCheckinMode && !verificationBlocked && total > 0
                    ? await TodayGameRewardAsync(game, total - 1, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false)
                    : string.Empty;
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, true, true,
                    "游戏签到：服务端确认今日已签到",
                    rewards: reward,
                    progress: total > 0 ? $"本月第 {total} 天" : string.Empty,
                    rewardIsCalendar: reward.Length > 0));
                continue;
            }

            if (verificationBlocked || authBlocked)
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    verificationBlocked
                        ? "未完成 · 未自动尝试：本账号前面的步骤已要求安全验证，本次未再提交游戏签到。请先在米游社 App 完成验证并手动签到。"
                        : "未完成 · 未自动尝试：本账号登录已失效，本次未再提交游戏签到。请重新登录后再手动重试。",
                    failureKind: verificationBlocked ? RefreshFailureKind.PlatformVerificationOrRateLimit : RefreshFailureKind.LoginExpired));
                continue;
            }

            var sign = await LunaAsync(
                HttpMethod.Post, game, "sign", string.Empty,
                new SignBody(game.ActId, role.Region, role.Uid), cookie, deviceId, deviceFp, cancellationToken);

            if (sign.RetCode == 0)
            {
                var signData = sign.Json?["data"];
                // 米游社游戏签到：retcode==0 且 data.success 为真（通常是数字 1，也可能是布尔 true）
                // 表示触发验证码/风控，本次没有签到成功。v1.0.23 修复：旧 ReadBool 只认同 bool/字符串 true，
                // 数字 1 被误读成 false，导致风控未完成被显示为“成功”并附上奖励日历里的道具。
                // 只有明确识别为 false/0 才可记为成功；缺失或未知标记必须报告无法确认，不能默认为成功。
                var challengeMarker = ReadOptionalBool(signData?["success"]);
                if (challengeMarker == true)
                {
                    verificationBlocked = true;
                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                        "未完成 · 需要安全验证：米游社要求完成验证码/人机校验，本次没有签到成功。请先在米游社 App 完成验证并手动签到。",
                        needsVerification: true));
                }
                else if (challengeMarker == false)
                {
                    var reward = ReadReward(signData);
                    var rewardFromCalendar = false;
                    if (!SafeCheckinMode && reward.Length == 0 && total > 0)
                    {
                        // 仅稳健模式关闭时补全：已确认签到成功后读取奖励日历；成功状态始终由明确 success=false 确认，日历不参与判定。
                        reward = await TodayGameRewardAsync(game, total, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
                        rewardFromCalendar = reward.Length > 0;
                    }

                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, true, false,
                        "游戏签到成功",
                        rewards: reward,
                        progress: total > 0 ? $"本月第 {total + 1} 天" : string.Empty,
                        rewardIsCalendar: rewardFromCalendar));
                }
                else
                {
                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                        "未完成 · 无法确认签到成功：服务端响应缺少可识别的 success 标记，本次不计为成功。请到米游社或游戏内核对是否已领取。"));
                }
            }
            else if (sign.RetCode == -5003 || LooksAlreadySigned(sign.Message))
            {
                var reward = !SafeCheckinMode && total > 0
                    ? await TodayGameRewardAsync(game, total - 1, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false)
                    : string.Empty;
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, true, true,
                    "游戏签到：服务端确认今日已签到",
                    rewards: reward,
                    progress: total > 0 ? $"本月第 {total} 天" : string.Empty,
                    rewardIsCalendar: reward.Length > 0));
            }
            else if (IsAuthError(sign.RetCode))
            {
                authBlocked = true;
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    "未完成 · 登录状态已过期，需要重新登录后再签到", failureKind: RefreshFailureKind.LoginExpired));
            }
            else if (sign.Json?["data"]?["gt"] != null || sign.Json?["data"]?["challenge"] != null)
            {
                verificationBlocked = true;
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    "未完成 · 需要安全验证：服务端返回了验证码/风控挑战，本次没有签到成功。请先在米游社 App 完成验证并手动签到。",
                    needsVerification: true));
            }
            else if (RefreshHealthLedger.ClassifyMessage($"{sign.Message} retcode {sign.RetCode}") == RefreshFailureKind.PlatformVerificationOrRateLimit)
            {
                verificationBlocked = true;
                var signStop = sign.RetCode == -10001
                    ? $"未完成 · 客户端请求未被接受（retcode {sign.RetCode}），本次没有签到。已停止自动请求，请稍后重试或更新版本。"
                    : $"未完成 · 需要安全验证或请求受限（retcode {sign.RetCode}），本次没有签到。已停止自动请求，请按米游社官方提示处理后再手动重试。";
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false, signStop,
                    needsVerification: true, failureKind: RefreshFailureKind.PlatformVerificationOrRateLimit));
            }
            else
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    $"未完成 · 游戏签到失败：{Describe(sign)}"));
            }
        }

        return outcomes;
    }

    // ---------------- 游戏内实时数据（便笺 / 活动日历） ----------------

    public async Task<IReadOnlyList<GameInfoSnapshot>> QueryGameInfoAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var snapshots = new List<GameInfoSnapshot>();
        await EnsureCookieAsync(account, cancellationToken).ConfigureAwait(false);
        var cookie = account.Secret("cookie");
        var deviceId = EnsureDeviceId(account);
        var deviceFp = await EnsureServerDeviceFpAsync(account, deviceId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(cookie))
            return snapshots;

        var roles = account.Roles
            .Where(role => ResolveInfoBiz(role) is { } biz && biz is "hk4e_cn" or "hkrpg_cn" or "nap_cn" or "bh3_cn")
            .ToList();
        foreach (var role in roles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var biz = ResolveInfoBiz(role)!;
            var game = Games.FirstOrDefault(g => g.Biz == biz);
            var snapshot = new GameInfoSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = string.IsNullOrWhiteSpace(role.Game) ? game?.Name ?? biz : role.Game,
                GameKey = biz,
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
            };

            var noteQuery = $"lang=zh-cn&role_id={Uri.EscapeDataString(role.Uid)}&server={Uri.EscapeDataString(role.Region)}";
            var notePath = biz switch
            {
                "hk4e_cn" => "/game_record/app/genshin/api/dailyNote",
                "hkrpg_cn" => "/game_record/app/hkrpg/api/note",
                "nap_cn" => "/event/game_record_zzz/api/zzz/note",
                _ => "/game_record/app/honkai3rd/api/note",
            };

            (InfoState State, string Error) noteResult;
            try
            {
                var noteOutcome = await QueryNoteWithVerificationAsync(
                    account, role, biz, notePath, noteQuery, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
                var note = noteOutcome.Response;
                if (note.RetCode == 0)
                {
                    noteResult = biz switch
                    {
                        "hk4e_cn" => ParseGenshinNote(note.Json?["data"], snapshot),
                        "hkrpg_cn" => ParseStarRailNote(note.Json?["data"], snapshot),
                        "nap_cn" => ParseZzzNote(note.Json?["data"], snapshot),
                        _ => ParseHonkai3Note(note.Json?["data"], snapshot),
                    };
                }
                else
                {
                    noteResult = DescribeNoteFailure(note, noteOutcome.Outcome);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                noteResult = (InfoState.Error, "查询失败：" + ex.Message);
            }

            snapshot.State = noteResult.State;
            snapshot.Error = noteResult.Error;

            // 活动日历与便笺相互独立：便笺被风控时仍尽量展示可用的活动信息。
            try
            {
                var events = biz switch
                {
                    "hk4e_cn" => await QueryGenshinEventsAsync(role, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false),
                    "hkrpg_cn" => await QueryStarRailEventsAsync(role, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false),
                    "nap_cn" => await QueryZzzEventsAsync(role, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false),
                    _ => new List<ProgressStat>(),
                };
                if (events.Count > 0)
                    snapshot.Events.AddRange(events);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 活动日历失败不影响便笺结果
            }

            if (snapshot.State != InfoState.Ok && snapshot.Events.Count > 0)
                snapshot.State = InfoState.Partial;
            snapshots.Add(snapshot);

            if (role != roles[^1])
                await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        return snapshots;
    }

    // ---------------- 终局战绩（深渊 / 混沌回忆 / 虚构叙事 / 末日幻影 / 式舆防卫战） ----------------

    public async Task<IReadOnlyList<BattleRecordSnapshot>> QueryBattleRecordsAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        var snapshots = new List<BattleRecordSnapshot>();
        await EnsureCookieAsync(account, cancellationToken).ConfigureAwait(false);
        var cookie = account.Secret("cookie");
        var deviceId = EnsureDeviceId(account);
        var deviceFp = await EnsureServerDeviceFpAsync(account, deviceId, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(cookie))
            return snapshots;

        var roles = account.Roles
            .Where(role => ResolveInfoBiz(role) is { } biz && biz is "hk4e_cn" or "hkrpg_cn" or "nap_cn")
            .ToList();
        foreach (var role in roles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var biz = ResolveInfoBiz(role)!;
            var game = Games.FirstOrDefault(g => g.Biz == biz);
            var snapshot = new BattleRecordSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = string.IsNullOrWhiteSpace(role.Game) ? game?.Name ?? biz : role.Game,
                GameKey = biz,
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
            };

            try
            {
                switch (biz)
                {
                    case "hk4e_cn":
                        await FillGenshinBattleAsync(role, snapshot, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
                        break;
                    case "hkrpg_cn":
                        await FillStarRailBattleAsync(role, snapshot, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
                        break;
                    case "nap_cn":
                        await FillZzzBattleAsync(role, snapshot, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
                        break;
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                snapshot.State = InfoState.Error;
                snapshot.Error = "查询战绩失败：" + ex.Message;
            }

            snapshots.Add(snapshot);
            if (role != roles[^1])
                await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }

        return snapshots;
    }

    /// <summary>
    /// 卡池自身不总有封面字段：官方日历把当期 UP 的图片放在 avatars / weapon / avatar_list / equip_list 的条目里。
    /// 只读取显式图片字段或官方图片 URL，不按标题/物品名拼图，也不拿奖励物品图标冒充卡池立绘。
    /// </summary>
    private static string FindCardPoolArtwork(JsonObject pool)
    {
        var direct = FindActivityImage(pool);
        if (direct.Length > 0) return direct;
        foreach (var key in new[] { "avatars", "weapon", "avatar_list", "equip_list" })
        {
            if (pool[key] is not JsonArray items) continue;
            foreach (var node in items)
            {
                if (node is not JsonObject item) continue;
                foreach (var field in new[]
                         {
                             "item_avatar_icon_path", "item_url", "icon_url", "icon", "image_url", "imageUrl",
                             "item_pic_url", "itemPicUrl", "poster", "cover", "picUrl",
                         })
                {
                    var url = InfoText.NormalizeImageUrl(Str(item[field]));
                    if (url.Length > 0) return url;
                }
            }
        }
        return string.Empty;
    }

    /// <summary>补全原神日历里官方显式分区的角色/武器/集录池；不猜类型，不从卡池名推断。</summary>
    public static void ApplyGenshinCardPools(JsonNode? data, List<ProgressStat> events, long now)
    {
        AddGenshinPools(data?["avatar_card_pool_list"], events, now, BannerPoolType.Character, "角色卡池");
        AddGenshinPools(data?["weapon_card_pool_list"], events, now, BannerPoolType.Weapon, "武器卡池");
        AddGenshinPools(data?["mixed_card_pool_list"], events, now, BannerPoolType.Chronicled, "集录卡池");
    }

    private static void AddGenshinPools(JsonNode? node, List<ProgressStat> events, long now, BannerPoolType type, string period)
    {
        if (node is not JsonArray pools) return;
        foreach (var item in pools)
        {
            if (item is not JsonObject obj) continue;
            var name = Str(obj["pool_name"]);
            if (name.Length == 0) name = Str(obj["name"]);
            if (name.Length == 0) continue;
            var start = ReadLong(obj["start_timestamp"]);
            if (start <= 0) start = ReadLong(obj["start_ts"]);
            var end = ReadLong(obj["end_timestamp"]);
            if (end <= 0) end = ReadLong(obj["end_ts"]);
            // 已明确结束的旧卡池不进当前卡池；不把结束未知当已结束。
            if (end > 0 && end <= now) continue;
            // 官方日历的 avatars / weapon 是完整的当期列表（含低星陪跑）。先保留显式条目，
            // 再只取最高稀有度作为 UP 主视觉：原神武器池由此拿到两把五星，而不是永远只显示第一把。
            var featured = ReadGenshinFeaturedArtworks(obj, type);
            var nameEntries = ReadGenshinFeaturedNameEntries(obj, type);
            var featuredNames = nameEntries.Select(e => e.Name).Distinct(StringComparer.Ordinal).ToList();
            events.Add(new ProgressStat
            {
                Label = name,
                Period = period,
                Section = ProgressSection.Banner,
                BannerType = type,
                Kind = ProgressKind.Status,
                Detail = start > now ? "即将开始" : end > 0 || start > 0 ? "开放中" : "时间待确认",
                StartTimestamp = start,
                EndTimestamp = end,
                IconUrl = featured.Count > 0 ? featured[0].IconUrl : FindCardPoolArtwork(obj),
                FeaturedArtworks = featured,
                FeaturedNames = featuredNames,
                FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(nameEntries),
            });
        }
    }

    private static List<BannerArtworkItem> ReadGenshinFeaturedArtworks(JsonObject obj, BannerPoolType type)
    {
        var all = new List<BannerArtworkItem>();
        var groups = type switch
        {
            BannerPoolType.Character => new[] { "avatars" },
            BannerPoolType.Weapon => new[] { "weapon" },
            BannerPoolType.Chronicled => new[] { "avatars", "weapon" },
            _ => Array.Empty<string>(),
        };
        foreach (var key in groups)
        {
            if (obj[key] is not JsonArray items) continue;
            var itemType = key == "avatars" ? BannerPoolType.Character : BannerPoolType.Weapon;
            foreach (var node in items)
            {
                if (node is not JsonObject item) continue;
                var url = ReadCalendarArtworkUrl(item);
                if (url.Length == 0 || all.Any(a => string.Equals(a.IconUrl, url, StringComparison.Ordinal))) continue;
                var rarity = (int)Math.Clamp(ReadLong(item["rarity"]), 0, 5);
                all.Add(new BannerArtworkItem
                {
                    Name = Str(item["name"]).Trim(),
                    IconUrl = url,
                    Rarity = rarity,
                    BannerType = itemType,
                });
            }
        }
        if (all.Count == 0) return all;
        var topRarity = all.Max(a => a.Rarity);
        // 有星级字段时只展示最高稀有度 UP（4 星陪跑不占主视觉）；旧夹具或字段缺失时保留所有显式图。
        return topRarity >= 5 ? all.Where(a => a.Rarity == topRarity).ToList() : all;
    }

    /// <summary>
    /// 原神官方日历在同一 avatars / weapon 数组里显式给出完整 UP 名单（含陪跑）及每个条目的 rarity。
    /// 同时保留原始顺序与类型：角色数组是 Character，武器数组是 Weapon（集录池可混合）；不按名字猜星级。
    /// </summary>
    private static List<(string Name, int Rarity, BannerPoolType ItemType)> ReadGenshinFeaturedNameEntries(JsonObject obj, BannerPoolType type)
    {
        var entries = new List<(string Name, int Rarity, BannerPoolType ItemType)>();
        var groups = type switch
        {
            BannerPoolType.Character => new[] { "avatars" },
            BannerPoolType.Weapon => new[] { "weapon" },
            BannerPoolType.Chronicled => new[] { "avatars", "weapon" },
            _ => Array.Empty<string>(),
        };
        foreach (var key in groups)
        {
            if (obj[key] is not JsonArray items) continue;
            var itemType = key == "avatars" ? BannerPoolType.Character : BannerPoolType.Weapon;
            foreach (var node in items)
            {
                if (node is not JsonObject item) continue;
                var name = Str(item["name"]).Trim();
                if (name.Length == 0) continue;
                // 不用 Clamp：越界值应保持越界并由分组层拒绝，不能悄悄当五星。
                var rawRarity = ReadLong(item["rarity"]);
                var rarity = rawRarity is >= int.MinValue and <= int.MaxValue ? (int)rawRarity : 0;
                entries.Add((name, rarity, itemType));
            }
        }
        return entries;
    }

    private static string ReadCalendarArtworkUrl(JsonObject item)
    {
        foreach (var field in new[]
                 {
                     "item_avatar_icon_path", "item_url", "icon_url", "icon", "image_url", "imageUrl",
                     "item_pic_url", "itemPicUrl", "poster", "cover", "picUrl",
                 })
        {
            var url = InfoText.NormalizeImageUrl(Str(item[field]));
            if (url.Length > 0) return url;
        }
        return string.Empty;
    }
    private static string FindActivityImage(JsonNode? node)
    {
        if (node is not JsonObject obj)
            return string.Empty;
        foreach (var key in new[]
                 {
                     "icon", "icon_url", "iconUrl", "poster", "poster_url", "posterUrl",
                     "cover", "cover_url", "coverUrl", "banner", "banner_url", "bannerUrl",
                     "image", "image_url", "imageUrl", "img", "img_url", "imgUrl", "pic", "picUrl", "pic_url",
                     "title_image", "titleImage", "title_img", "titleImg", "background", "background_url",
                     "banner_img", "bannerImg", "cover_img", "coverImg", "activity_icon", "activityIcon",
                     "icon_image", "iconImage", "picture", "picture_url", "pictureUrl",
                 })
        {
            var direct = InfoText.NormalizeImageUrl(Str(obj[key]));
            if (direct.Length > 0)
                return direct;
            if (obj[key] is JsonObject nestedObj)
            {
                var nestedUrl = InfoText.NormalizeImageUrl(Str(nestedObj["url"]));
                if (nestedUrl.Length == 0)
                    nestedUrl = InfoText.NormalizeImageUrl(FirstNonEmpty(
                        Str(nestedObj["img"]), Str(nestedObj["image"]), Str(nestedObj["picUrl"])));
                if (nestedUrl.Length > 0)
                    return nestedUrl;
            }
        }

        foreach (var key in new[] { "images", "image_list", "img_list", "banners", "icons", "act_images" })
        {
            if (obj[key] is not JsonArray array)
                continue;
            foreach (var child in array)
            {
                if (child is JsonObject childObj)
                {
                    var found = FindActivityImage(childObj);
                    if (found.Length > 0)
                        return found;
                }
                else
                {
                    var raw = InfoText.NormalizeImageUrl(Str(child));
                    if (raw.Length > 0)
                        return raw;
                }
            }
        }

        foreach (var key in new[]
                 {
                     "hard_challenge_detail", "detail", "act_detail", "activity_detail",
                     "strategy_detail", "cover_info", "poster_info", "header",
                 })
        {
            if (obj[key] is JsonObject nested)
            {
                var found = FindActivityImage(nested);
                if (found.Length > 0)
                    return found;
            }
        }

        // 个别活动把封面地址写在 strategy / panel_desc 文本里；只提取明确的图片 URL，避免抓成奖励物品图标。
        foreach (var key in new[] { "strategy", "panel_desc", "desc" })
        {
            var text = Str(obj[key]);
            if (text.Length == 0)
                continue;
            var match = Regex.Match(text, @"https?://[^\s""'<>]+\.(?:png|jpg|jpeg|webp)(?:\?[^\s""'<>]*)?",
                RegexOptions.IgnoreCase);
            if (match.Success)
                return InfoText.NormalizeImageUrl(match.Value);
        }

        return string.Empty;
    }

    private static string SortedQuery(params (string Key, string Value)[] pairs)
        => string.Join("&", pairs
            .OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => $"{p.Key}={Uri.EscapeDataString(p.Value ?? string.Empty)}"));

    private static (InfoState State, string Error) DescribeBattleFailure(string modeName, ApiResponse response)
    {
        var code = response.RetCode;
        if (IsAuthError(code))
            return (InfoState.AuthExpired, "登录状态已过期，请重新登录");
        if (code == 1034)
            return (InfoState.VerificationRequired,
                $"{modeName}被米游社验证系统阻挡（retcode 1034）。请回到应用内刷新便笺，按提示完成官方极验验证后再查战绩");
        if (code is 10035 or 5003 or 10041)
            return (InfoState.VerificationRequired,
                $"触发米游社安全验证（retcode {code}）。请回到应用内刷新便笺按提示完成验证，或稍后重试");
        if (code == 10102)
            return (InfoState.VerificationRequired,
                $"该账号尚未开启实时便笺（retcode 10102），请在米游社 App 的「实时便笺」中开启后重试");
        var message = string.IsNullOrWhiteSpace(response.Message) ? $"retcode {code}" : $"{response.Message}（retcode {code}）";
        return (InfoState.Error, $"{modeName}查询失败：{message}");
    }

    private async Task FillGenshinBattleAsync(
        RoleInfo role, BattleRecordSnapshot snapshot, string cookie, string deviceId, string deviceFp, CancellationToken ct)
    {
        var query = SortedQuery(
            ("lang", "zh-cn"), ("role_id", role.Uid), ("schedule_type", "1"), ("server", role.Region));
        var response = await RecordGetAsync("/game_record/app/genshin/api/spiralAbyss", query, cookie, deviceId, deviceFp, ct).ConfigureAwait(false);
        var mode = new EndgameMode { Key = "spiral_abyss", Name = "深境螺旋" };
        if (response.RetCode != 0)
        {
            var (state, error) = DescribeBattleFailure("深境螺旋", response);
            snapshot.State = state;
            snapshot.Error = error;
            mode.HasData = false;
            mode.EmptyText = error;
            snapshot.Modes.Add(mode);
            return;
        }

        var data = response.Json?["data"];
        var unlocked = data?["is_unlock"] == null || ReadBool(data["is_unlock"]);
        var stars = ReadInt(data?["total_star"]);
        var maxFloor = Str(data?["max_floor"]);
        if (data == null || (!unlocked) || (stars == 0 && maxFloor.Length == 0))
        {
            mode.HasData = false;
            mode.EmptyText = "本期暂无深境螺旋记录";
        }
        else
        {
            var scheduleId = ReadInt(data["schedule_id"]);
            mode.HasData = true;
            mode.PeriodName = scheduleId > 0 ? $"第 {scheduleId} 期" : "本期";
            mode.Stars = stars;
            mode.MaxStars = 36;
            mode.Detail = maxFloor.Length > 0
                ? $"最高 {maxFloor} · 战斗 {ReadInt(data["total_battle_times"])} 次"
                : $"战斗 {ReadInt(data["total_battle_times"])} 次";
            mode.StartTimestamp = ParseMiHoYoTime(data["start_time"]);
            mode.EndTimestamp = ParseMiHoYoTime(data["end_time"]);
        }

        snapshot.Modes.Add(mode);
        snapshot.State = InfoState.Ok;
        await FillGenshinTheaterAsync(role, snapshot, cookie, deviceId, deviceFp, ct).ConfigureAwait(false);
    }

    /// <summary>幻想真境剧诗是与深境螺旋并行的第二项官方终局战绩，使用独立 role_combat 接口；无本期数据时仍保留卡片说明。</summary>
    private async Task FillGenshinTheaterAsync(
        RoleInfo role, BattleRecordSnapshot snapshot, string cookie, string deviceId, string deviceFp, CancellationToken ct)
    {
        await Task.Delay(180, ct).ConfigureAwait(false);
        var query = SortedQuery(
            ("lang", "zh-cn"), ("role_id", role.Uid), ("schedule_type", "1"), ("server", role.Region));
        var response = await RecordGetAsync("/game_record/app/genshin/api/role_combat", query, cookie, deviceId, deviceFp, ct).ConfigureAwait(false);
        var mode = new EndgameMode { Key = "imaginarium_theater", Name = "幻想真境剧诗" };
        if (response.RetCode != 0)
        {
            var (_, error) = DescribeBattleFailure("幻想真境剧诗", response);
            mode.HasData = false;
            mode.EmptyText = error;
            snapshot.Modes.Add(mode);
            return;
        }
        var data = response.Json?["data"];
        var hasData = data != null && (data["has_data"] == null || ReadBool(data["has_data"]));
        if (!hasData)
        {
            mode.HasData = false;
            mode.EmptyText = "本期暂无幻想真境剧诗记录";
            snapshot.Modes.Add(mode);
            return;
        }
        var medals = ReadInt(data?["medal_num"]);
        var scheduleId = ReadInt(data?["schedule_id"]);
        var maxRound = ReadInt(data?[ "stat"]?["max_round_id"]);
        mode.HasData = true;
        mode.PeriodName = scheduleId > 0 ? $"第 {scheduleId} 期" : "本期";
        mode.Stars = medals;
        mode.MaxStars = 12;
        mode.Detail = maxRound > 0 ? $"演出进度 {maxRound} 层 · 勋章 {medals}" : $"获得勋章 {medals}";
        mode.StartTimestamp = ParseMiHoYoTime(data?["start_time"]);
        mode.EndTimestamp = ParseMiHoYoTime(data?["end_time"]);
        snapshot.Modes.Add(mode);
    }

    private async Task FillStarRailBattleAsync(
        RoleInfo role, BattleRecordSnapshot snapshot, string cookie, string deviceId, string deviceFp, CancellationToken ct)
    {
        var defs = new (string Path, string Key, string Name, int MaxStars)[]
        {
            ("challenge", "memory_of_chaos", "混沌回忆", 36),
            ("challenge_story", "pure_fiction", "虚构叙事", 12),
            ("challenge_boss", "apocalyptic_shadow", "末日幻影", 12),
        };
        var errors = new List<string>();
        var failureState = InfoState.Ok;
        for (var i = 0; i < defs.Length; i++)
        {
            var def = defs[i];
            if (i > 0)
                await Task.Delay(180, ct).ConfigureAwait(false);
            var query = SortedQuery(
                ("lang", "zh-cn"), ("need_all", "true"), ("role_id", role.Uid),
                ("schedule_type", "1"), ("server", role.Region));
            var response = await RecordGetAsync("/game_record/app/hkrpg/api/" + def.Path, query, cookie, deviceId, deviceFp, ct).ConfigureAwait(false);
            var mode = new EndgameMode { Key = def.Key, Name = def.Name };
            if (response.RetCode != 0)
            {
                var (state, error) = DescribeBattleFailure(def.Name, response);
                mode.HasData = false;
                mode.EmptyText = error;
                errors.Add(error);
                if (failureState == InfoState.Ok || state == InfoState.AuthExpired)
                    failureState = state;
                snapshot.Modes.Add(mode);
                continue;
            }

            var data = response.Json?["data"];
            var hasData = data != null && (data["has_data"] == null || ReadBool(data["has_data"]));
            if (!hasData)
            {
                mode.HasData = false;
                mode.EmptyText = "本期暂无记录";
                snapshot.Modes.Add(mode);
                continue;
            }

            JsonObject? group = null;
            if (data!["groups"] is JsonArray groups && groups.Count > 0)
            {
                group = groups.OfType<JsonObject>().FirstOrDefault(g => Str(g["status"]).Equals("Running", StringComparison.OrdinalIgnoreCase))
                        ?? groups.OfType<JsonObject>().FirstOrDefault();
            }

            var scheduleId = ReadInt(group?["schedule_id"] ?? data["schedule_id"]);
            var groupName = Str(group?["name_mi18n"]);
            var maxFloor = Str(data["max_floor"]);
            mode.HasData = true;
            mode.PeriodName = groupName.Length > 0
                ? (scheduleId > 0 ? $"{groupName} · 第 {scheduleId} 期" : groupName)
                : (scheduleId > 0 ? $"第 {scheduleId} 期" : "本期");
            mode.Stars = ReadInt(data["star_num"]);
            mode.MaxStars = def.MaxStars;
            mode.Detail = maxFloor.Length > 0 ? maxFloor : $"战斗 {ReadInt(data["battle_num"])} 次";
            if (def.Key == "apocalyptic_shadow" && group != null)
            {
                var boss = Str(group["upper_boss"]?["name_mi18n"]);
                if (boss.Length > 0)
                    mode.Detail += " · 首领 " + boss;
            }
            mode.StartTimestamp = ParseMiHoYoTime(group?["begin_time"] ?? data["begin_time"]);
            mode.EndTimestamp = ParseMiHoYoTime(group?["end_time"] ?? data["end_time"]);
            snapshot.Modes.Add(mode);
        }

        if (errors.Count > 0)
        {
            snapshot.Error = errors[0];
            snapshot.State = snapshot.Modes.Any(m => m.HasData) ? InfoState.Partial : failureState;
        }
        else
        {
            snapshot.State = InfoState.Ok;
        }
    }

    private async Task FillZzzBattleAsync(
        RoleInfo role, BattleRecordSnapshot snapshot, string cookie, string deviceId, string deviceFp, CancellationToken ct)
    {
        var errors = new List<string>();
        var failureState = InfoState.Ok;

        // 式舆防卫战：实测必须使用 role_id/server（uid/region 会返回 -400005）。
        var shiyuQuery = SortedQuery(
            ("lang", "zh-cn"), ("role_id", role.Uid), ("schedule_type", "1"), ("server", role.Region));
        var shiyuResponse = await RecordGetAsync("/event/game_record_zzz/api/zzz/hadal_info_v2", shiyuQuery, cookie, deviceId, deviceFp, ct).ConfigureAwait(false);
        var shiyuMode = new EndgameMode { Key = "shiyu_defense", Name = "式舆防卫战" };
        if (shiyuResponse.RetCode != 0)
        {
            var (state, error) = DescribeBattleFailure("式舆防卫战", shiyuResponse);
            shiyuMode.HasData = false;
            shiyuMode.EmptyText = error;
            errors.Add(error);
            if (failureState == InfoState.Ok || state == InfoState.AuthExpired)
                failureState = state;
        }
        else
        {
            var data = shiyuResponse.Json?["data"];
            var ver = Str(data?["hadal_ver"]);
            var info = data?[ver == "v2" ? "hadal_info_v2" : "hadal_info_v1"] as JsonObject;
            if (info == null)
            {
                info = (data?["hadal_info_v2"] ?? data?["hadal_info_v1"]) as JsonObject;
            }

            var zoneId = ReadInt(info?["zone_id"] ?? info?["schedule_id"]);
            var brief = info?["brief"] as JsonObject;
            var floors = info?["all_floor_detail"] as JsonArray;
            var hasData = info != null && (zoneId > 0 || brief != null || (floors?.Count ?? 0) > 0);
            if (!hasData)
            {
                shiyuMode.HasData = false;
                shiyuMode.EmptyText = "本期暂无式舆防卫战记录";
            }
            else
            {
                shiyuMode.HasData = true;
                shiyuMode.PeriodName = zoneId > 0 ? $"第 {zoneId} 期" : "本期";
                shiyuMode.StartTimestamp = ParseMiHoYoTime(info!["hadal_begin_time"] ?? info["start_time"]);
                shiyuMode.EndTimestamp = ParseMiHoYoTime(info["hadal_end_time"] ?? info["end_time"]);
                if (brief != null)
                {
                    var rating = Str(brief["rating"]);
                    var score = ReadInt(brief["score"]);
                    var maxScore = ReadInt(brief["max_score"]);
                    shiyuMode.Score = score;
                    shiyuMode.MaxScore = maxScore;
                    var parts = new List<string>();
                    if (rating.Length > 0)
                        parts.Add("评级 " + rating);
                    if (maxScore > 0)
                        parts.Add($"{score}/{maxScore}");
                    else if (score > 0)
                        parts.Add("积分 " + score);
                    if (ReadBool(info!["pass_fifth_floor"]))
                        parts.Add("已过第五层");
                    shiyuMode.Detail = parts.Count > 0 ? string.Join(" · ", parts) : "已通关";
                }
                else
                {
                    var maxLayer = ReadInt(info!["max_layer"]);
                    var floorCount = floors?.Count ?? 0;
                    shiyuMode.Detail = $"最高层 {maxLayer}" + (floorCount > 0 ? $" · {floorCount} 层" : string.Empty);
                }
            }
        }
        snapshot.Modes.Add(shiyuMode);

        await Task.Delay(180, ct).ConfigureAwait(false);

        // 危局强袭战：接口使用 uid/region。
        var daQuery = SortedQuery(
            ("lang", "zh-cn"), ("region", role.Region), ("schedule_type", "1"), ("uid", role.Uid));
        var daResponse = await RecordGetAsync("/event/game_record_zzz/api/zzz/hadal_mem_detail_v2", daQuery, cookie, deviceId, deviceFp, ct).ConfigureAwait(false);
        var daMode = new EndgameMode { Key = "deadly_assault", Name = "危局强袭战" };
        if (daResponse.RetCode != 0)
        {
            var (state, error) = DescribeBattleFailure("危局强袭战", daResponse);
            daMode.HasData = false;
            daMode.EmptyText = error;
            errors.Add(error);
            if (failureState == InfoState.Ok || state == InfoState.AuthExpired)
                failureState = state;
        }
        else
        {
            var data = daResponse.Json?["data"];
            var hasData = data != null && ReadBool(data["has_data"]);
            if (!hasData)
            {
                daMode.HasData = false;
                daMode.EmptyText = "本期暂无锡局强袭战记录";
            }
            else
            {
                var zoneId = ReadInt(data!["zone_id"]);
                var stars = ReadInt(data["total_star"]);
                var score = ReadInt(data["total_score"]);
                var percent = ReadInt(data["rank_percent"]);
                daMode.HasData = true;
                daMode.PeriodName = zoneId > 0 ? $"第 {zoneId} 期" : "本期";
                daMode.Stars = stars;
                daMode.Score = score;
                daMode.Detail = $"积分 {score} · {stars} 星" + (percent > 0 ? $" · 前 {percent / 100.0:0.0}%" : string.Empty);
                daMode.StartTimestamp = ParseMiHoYoTime(data["start_time"]);
                daMode.EndTimestamp = ParseMiHoYoTime(data["end_time"]);
            }
        }
        snapshot.Modes.Add(daMode);

        if (errors.Count > 0)
        {
            snapshot.Error = errors[0];
            snapshot.State = snapshot.Modes.Any(m => m.HasData) ? InfoState.Partial : failureState;
        }
        else
        {
            snapshot.State = InfoState.Ok;
        }
    }

    private static long ParseMiHoYoTime(JsonNode? node)
    {
        if (node == null)
            return 0;
        if (node is JsonObject obj && obj["year"] != null)
        {
            try
            {
                var dt = new DateTimeOffset(
                    ReadInt(obj["year"]), ReadInt(obj["month"]), ReadInt(obj["day"]),
                    ReadInt(obj["hour"]), ReadInt(obj["minute"]), ReadInt(obj["second"]),
                    TimeSpan.FromHours(8));
                return dt.ToUnixTimeSeconds();
            }
            catch
            {
                return 0;
            }
        }

        var text = Str(node);
        if (long.TryParse(text, out var ts))
            return ts > 1_000_000_000_000L ? ts / 1000 : ts;
        if (DateTime.TryParse(text, out var parsed))
            return new DateTimeOffset(parsed, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        return 0;
    }

    private static string? ResolveInfoBiz(RoleInfo role)
    {
        var key = (role.GameKey ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(key))
            return key;
        var name = role.Game ?? string.Empty;
        if (name.Contains("原神", StringComparison.Ordinal)) return "hk4e_cn";
        if (name.Contains("星穹", StringComparison.Ordinal)) return "hkrpg_cn";
        if (name.Contains("绝区", StringComparison.Ordinal)) return "nap_cn";
        if (name.Contains("崩坏3", StringComparison.Ordinal) || name.Contains("崩坏三", StringComparison.Ordinal)) return "bh3_cn";
        return null;
    }

    private static Dictionary<string, string> RecordHeaders(
        string cookie, string body, string query, string deviceId, string deviceFp)
        => new()
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Accept-Language"] = "zh-CN,en-US;q=0.8",
            ["DS"] = Ds2(RecordSalt, body, query),
            ["Cookie"] = cookie,
            ["Origin"] = "https://act.mihoyo.com",
            ["Referer"] = "https://act.mihoyo.com/",
            ["User-Agent"] = MobileUserAgent,
            ["x-rpc-app_version"] = RecordAppVersion,
            ["x-rpc-client_type"] = "5",
            ["x-rpc-device_id"] = deviceId,
            ["x-rpc-device_fp"] = deviceFp,
            ["X-Requested-With"] = "com.mihoyo.hyperion",
        };

    private static Task<ApiResponse> RecordGetAsync(
        string path, string query, string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var url = RecordBase + path + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
        return HttpUtil.GetAsync(url, RecordHeaders(cookie, string.Empty, query, deviceId, deviceFp), cancellationToken);
    }

    private static Task<ApiResponse> RecordPostAsync(
        string path, string body, string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
        => HttpUtil.PostJsonAsync(RecordBase + path, body, RecordHeaders(cookie, body, string.Empty, deviceId, deviceFp), cancellationToken);

    private static Task<ApiResponse> RecordGetWithChallengeAsync(
        string path, string query, string cookie, string deviceId, string deviceFp, string challenge,
        CancellationToken cancellationToken)
    {
        var headers = RecordHeaders(cookie, string.Empty, query, deviceId, deviceFp);
        if (!string.IsNullOrEmpty(challenge))
            headers["x-rpc-challenge"] = challenge;
        var url = RecordBase + path + (string.IsNullOrEmpty(query) ? string.Empty : "?" + query);
        return HttpUtil.GetAsync(url, headers, cancellationToken);
    }

    /// <summary>
    /// 便笺请求：遇到 1034/10035 时按开源实现走官方极验验证，验证通过后带 x-rpc-challenge 重试。
    /// 参考 TeyvatGuide / Snap.Hutao / paimon-webext / loveMys / MiyoQian（见 docs/android-note-verification-research.md）。
    /// </summary>
    private async Task<NoteRequestResult> QueryNoteWithVerificationAsync(
        AccountRecord account, RoleInfo role, string biz, string path, string query,
        string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var first = await RecordGetAsync(path, query, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (first.RetCode is not (1034 or 10035))
            return new NoteRequestResult(first, NoteVerifyOutcome.None);
        // 数据刷新不自动弹验证、不复用旧挑战再试。官方 App 人工处理后的“重试一次”就是调用方下一次显式发起的一次普通请求。
        if (!AllowInteractiveNoteVerification)
            return new NoteRequestResult(first, NoteVerifyOutcome.None);

        var key = $"{account.Id}|{role.Uid}|{biz}";
        var state = _noteVerifyStates.GetOrAdd(key, _ => new NoteVerificationState());
        var now = DateTimeOffset.Now;
        var cachedChallenge = string.Empty;
        lock (state)
        {
            if (!string.IsNullOrEmpty(state.Challenge) && now < state.ChallengeExpires)
                cachedChallenge = state.Challenge;
        }

        if (cachedChallenge.Length > 0)
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            var reused = await RecordGetWithChallengeAsync(
                path, query, cookie, deviceId, deviceFp, cachedChallenge, cancellationToken).ConfigureAwait(false);
            if (reused.RetCode is not (1034 or 10035))
            {
                lock (state)
                {
                    state.Challenge = string.Empty;
                    state.SuppressUntil = DateTimeOffset.Now + NoteVerifiedSuppressWindow;
                }
                return new NoteRequestResult(reused, NoteVerifyOutcome.Verified);
            }

            lock (state)
                state.Challenge = string.Empty;
        }

        if (CaptchaSolver == null)
            return new NoteRequestResult(first, NoteVerifyOutcome.None);

        now = DateTimeOffset.Now;
        bool suppressed;
        lock (state)
            suppressed = now < state.SuppressUntil;
        var lastPrompt = _notePromptByAccount.GetOrAdd(account.Id, DateTimeOffset.MinValue);
        if (suppressed || now - lastPrompt < NotePromptCooldown)
            return new NoteRequestResult(first, NoteVerifyOutcome.Cooldown);

        _notePromptByAccount[account.Id] = now;
        lock (state)
        {
            state.SuppressUntil = now + NotePromptCooldown;
        }

        string? challenge;
        var cancelled = false;
        try
        {
            (challenge, cancelled) = await RequestNoteVerificationChallengeAsync(
                account, biz, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            challenge = null;
        }

        if (string.IsNullOrWhiteSpace(challenge))
        {
            lock (state)
                state.SuppressUntil = DateTimeOffset.Now + NotePromptCooldown;
            return new NoteRequestResult(first, cancelled ? NoteVerifyOutcome.Cancelled : NoteVerifyOutcome.Failed);
        }

        await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        var retried = await RecordGetWithChallengeAsync(
            path, query, cookie, deviceId, deviceFp, challenge, cancellationToken).ConfigureAwait(false);
        if (retried.RetCode is not (1034 or 10035))
        {
            lock (state)
            {
                state.Challenge = challenge;
                state.ChallengeExpires = DateTimeOffset.Now + NoteChallengeReuseWindow;
                state.SuppressUntil = DateTimeOffset.Now + NoteVerifiedSuppressWindow;
            }
            return new NoteRequestResult(retried, NoteVerifyOutcome.Verified);
        }

        lock (state)
        {
            state.Challenge = string.Empty;
            state.SuppressUntil = DateTimeOffset.Now + NotePromptCooldown;
        }
        return new NoteRequestResult(retried, NoteVerifyOutcome.StillBlocked);
    }

    private async Task<(string? Challenge, bool Cancelled)> RequestNoteVerificationChallengeAsync(
        AccountRecord account, string biz, string cookie, string deviceId, string deviceFp, CancellationToken ct)
    {
        var solver = CaptchaSolver;
        if (solver == null)
            return (null, false);

        // 1) card/wapi：Snap.Hutao / paimon-webext / loveMys 的做法（原神带 challenge_path）。
        try
        {
            var query = "is_high=true";
            var headers = RecordHeaders(cookie, string.Empty, query, deviceId, deviceFp);
            ApplyChallengeHeaders(headers, biz);
            var create = await HttpUtil.GetAsync(
                $"{RecordBase}/game_record/app/card/wapi/createVerification?{query}", headers, ct).ConfigureAwait(false);
            if (create.RetCode == 0 && TryNormalizeCaptchaData(create.Json?["data"], out var dataJson, out var isV4))
            {
                var result = await SolveAndVerifyNoteAsync(
                    solver, "card", account, biz, cookie, deviceId, deviceFp, dataJson, isV4, ct).ConfigureAwait(false);
                if (result.Challenge != null || result.Cancelled)
                    return result;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // card/wapi 失败时尝试 misc/api
        }

        // 2) bbs misc/api：TeyvatGuide / MiyoQian 的做法（签名 Cookie + BBS 请求头）。
        try
        {
            var signCookie = BuildSignCookie(account, cookie);
            if (signCookie.Length > 0)
            {
                var headers = BuildMiscVerificationHeaders(signCookie, deviceId, deviceFp, string.Empty);
                var create = await HttpUtil.GetAsync(MiscCreateVerificationUrl, headers, ct).ConfigureAwait(false);
                if (create.RetCode == 0 && TryNormalizeCaptchaData(create.Json?["data"], out var dataJson, out var isV4))
                {
                    return await SolveAndVerifyNoteAsync(
                        solver, "misc", account, biz, cookie, deviceId, deviceFp, dataJson, isV4, ct).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 验证初始化失败按未完成处理
        }

        return (null, false);
    }

    private async Task<(string? Challenge, bool Cancelled)> SolveAndVerifyNoteAsync(
        Func<PhoneCaptchaChallenge, CancellationToken, Task<string?>> solver,
        string channel, AccountRecord account, string biz, string cookie,
        string deviceId, string deviceFp, string dataJson, bool isV4, CancellationToken ct)
    {
        string? solvedJson;
        await _captchaGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            solvedJson = await solver(new PhoneCaptchaChallenge
            {
                SessionId = string.Empty,
                MmtType = 0,
                DataJson = dataJson,
                Provider = "miHoYo",
            }, ct).ConfigureAwait(false);
        }
        finally
        {
            _captchaGate.Release();
        }

        if (string.IsNullOrWhiteSpace(solvedJson))
            return (null, true);

        JsonNode? solved;
        try
        {
            solved = JsonNode.Parse(solvedJson);
        }
        catch
        {
            return (null, false);
        }
        var verifyBody = BuildVerificationBody(solved, isV4);
        if (verifyBody == null)
            return (null, false);
        var bodyText = verifyBody.ToJsonString();

        string? challenge = null;
        if (channel == "card")
        {
            var headers = RecordHeaders(cookie, bodyText, string.Empty, deviceId, deviceFp);
            ApplyChallengeHeaders(headers, biz);
            var verify = await HttpUtil.PostJsonAsync(
                $"{RecordBase}/game_record/app/card/wapi/verifyVerification", bodyText, headers, ct).ConfigureAwait(false);
            if (verify.RetCode == 0)
                challenge = Str(verify.Json?["data"]?["challenge"]);
        }
        else
        {
            var signCookie = BuildSignCookie(account, cookie);
            if (signCookie.Length > 0)
            {
                var headers = BuildMiscVerificationHeaders(signCookie, deviceId, deviceFp, bodyText);
                var verify = await HttpUtil.PostJsonAsync(MiscVerifyVerificationUrl, bodyText, headers, ct).ConfigureAwait(false);
                if (verify.RetCode == 0)
                    challenge = Str(verify.Json?["data"]?["challenge"]);
            }
        }

        if (string.IsNullOrEmpty(challenge))
        {
            // 主通道没拿到 challenge 时用另一通道再验一次（同一份极验回执，不重复弹窗）。
            if (channel == "card")
            {
                var signCookie = BuildSignCookie(account, cookie);
                if (signCookie.Length > 0)
                {
                    var headers = BuildMiscVerificationHeaders(signCookie, deviceId, deviceFp, bodyText);
                    var verify = await HttpUtil.PostJsonAsync(MiscVerifyVerificationUrl, bodyText, headers, ct).ConfigureAwait(false);
                    if (verify.RetCode == 0)
                        challenge = Str(verify.Json?["data"]?["challenge"]);
                }
            }
            else
            {
                var headers = RecordHeaders(cookie, bodyText, string.Empty, deviceId, deviceFp);
                ApplyChallengeHeaders(headers, biz);
                var verify = await HttpUtil.PostJsonAsync(
                    $"{RecordBase}/game_record/app/card/wapi/verifyVerification", bodyText, headers, ct).ConfigureAwait(false);
                if (verify.RetCode == 0)
                    challenge = Str(verify.Json?["data"]?["challenge"]);
            }
        }

        return (string.IsNullOrEmpty(challenge) ? null : challenge, false);
    }

    private static void ApplyChallengeHeaders(Dictionary<string, string> headers, string biz)
    {
        if (biz == "hk4e_cn")
        {
            headers["x-rpc-challenge_game"] = "2";
            headers["x-rpc-challenge_path"] = $"{RecordBase}/game_record/app/genshin/api/dailyNote";
        }
        else if (biz == "hkrpg_cn")
        {
            headers["x-rpc-challenge_game"] = "6";
        }
    }

    private static bool TryNormalizeCaptchaData(JsonNode? data, out string dataJson, out bool isV4)
    {
        dataJson = "{}";
        isV4 = false;
        if (data == null)
            return false;
        var gt = Str(data["gt"]);
        var challenge = Str(data["challenge"]);
        var captchaId = Str(data["captcha_id"]);
        var riskType = Str(data["risk_type"]);
        if (gt.Length > 0 && challenge.Length > 0)
        {
            var v3 = new JsonObject { ["gt"] = gt, ["challenge"] = challenge };
            if (riskType.Length > 0)
                v3["risk_type"] = riskType;
            dataJson = v3.ToJsonString();
            return true;
        }

        // v4 返回 captcha_id/risk_type（gt 和 challenge 为空），Android 层以"有 challenge"判断 v3。
        var id = captchaId.Length > 0 ? captchaId : (riskType.Length > 0 ? gt : string.Empty);
        if (id.Length == 0)
            return false;
        isV4 = true;
        var v4 = new JsonObject { ["gt"] = id };
        if (riskType.Length > 0)
            v4["risk_type"] = riskType;
        dataJson = v4.ToJsonString();
        return true;
    }

    private static JsonObject? BuildVerificationBody(JsonNode? solved, bool isV4)
    {
        if (solved == null)
            return null;
        if (isV4)
        {
            var lot = Str(solved["lot_number"]);
            var output = Str(solved["captcha_output"]);
            var pass = Str(solved["pass_token"]);
            var gen = Str(solved["gen_time"]);
            if (lot.Length == 0 || output.Length == 0 || pass.Length == 0 || gen.Length == 0)
                return null;
            return new JsonObject
            {
                ["captcha_version"] = "v4",
                ["lot_number"] = lot,
                ["captcha_output"] = output,
                ["pass_token"] = pass,
                ["gen_time"] = gen,
            };
        }

        var challenge = Str(solved["geetest_challenge"]);
        var validate = Str(solved["geetest_validate"]);
        var seccode = Str(solved["geetest_seccode"]);
        if (challenge.Length == 0 || validate.Length == 0)
            return null;
        if (seccode.Length == 0)
            seccode = validate + "|jordan";
        return new JsonObject
        {
            ["geetest_challenge"] = challenge,
            ["geetest_validate"] = validate,
            ["geetest_seccode"] = seccode,
        };
    }

    private static string BuildSignCookie(AccountRecord account, string cookie)
    {
        var dict = ParseCookie(cookie);
        var stoken = account.Secret("stoken");
        if (stoken.Length == 0)
            stoken = Pick(dict, "stoken_v2", "stoken");
        var uid = account.Secret("uid");
        if (uid.Length == 0)
            uid = Pick(dict, "stuid_v2", "stuid", "ltuid_v2", "ltuid", "account_id_v2", "account_id");
        var mid = account.Secret("mid");
        if (mid.Length == 0)
            mid = Pick(dict, "mid_v2", "ltmid_v2", "account_mid_v2", "mid");
        if (stoken.Length == 0 || uid.Length == 0)
            return string.Empty;
        var parts = new List<string> { $"stuid={uid}", $"stoken={stoken}" };
        if (mid.Length > 0)
            parts.Add($"mid={mid}");
        parts.Sort(StringComparer.Ordinal);
        return string.Join(";", parts) + ";";
    }

    private static Dictionary<string, string> BuildMiscVerificationHeaders(
        string signCookie, string deviceId, string deviceFp, string body)
    {
        // 与 TeyvatGuide getRequestHeader 保持一致：PC UA + X4 盐；create 用 sign 风格 DS，verify 用带 body 的 DS。
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Content-Type"] = "application/json",
            ["User-Agent"] = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) miHoYoBBS/{MiscBbsVersion}",
            ["x-rpc-app_version"] = MiscBbsVersion,
            ["x-rpc-client_type"] = "5",
            ["X-Requested-With"] = "com.mihoyo.hyperion",
            ["Referer"] = "https://webstatic.mihoyo.com",
            ["x-rpc-device_id"] = deviceId,
            ["Cookie"] = signCookie,
            ["DS"] = body.Length == 0 ? SignDs(RecordSalt) : Ds2(RecordSalt, body, string.Empty),
        };
        if (!string.IsNullOrEmpty(deviceFp))
            headers["x-rpc-device_fp"] = deviceFp;
        return headers;
    }

    private static string SignDs(string salt)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomString(6);
        var hash = Crypto.Md5Hex($"salt={salt}&t={t}&r={r}");
        return $"{t},{r},{hash}";
    }

    private static (InfoState State, string Error) DescribeNoteFailure(
        ApiResponse response, NoteVerifyOutcome outcome = NoteVerifyOutcome.None)
    {
        var code = response.RetCode;
        if (IsAuthError(code))
            return (InfoState.AuthExpired, "登录状态已过期，请重新登录");
        if (code is 1034 or 10035)
        {
            return (InfoState.VerificationRequired,
                $"平台要求完成安全验证或触发频率限制（retcode {code}）。本应用不会自动弹出或循环尝试验证；后台刷新已暂停。请主动到米游社官方 App 完成验证，返回后只手动重试一次。");
        }
        if (code is 5003 or 10041)
            return (InfoState.VerificationRequired,
                $"平台要求完成安全验证或触发频率限制（retcode {code}）。请主动到米游社官方 App 查看账号状态并完成验证；返回后只手动重试一次。");
        if (code == 10102)
            return (InfoState.VerificationRequired,
                "该账号尚未开启实时便笺（retcode 10102），请在米游社 App 的「实时便笺」中开启后重试");
        var message = string.IsNullOrWhiteSpace(response.Message) ? $"retcode {code}" : $"{response.Message}（retcode {code}）";
        return (InfoState.Error, $"查询实时数据失败：{message}");
    }

    private static (InfoState State, string Error) ParseGenshinNote(JsonNode? data, GameInfoSnapshot snapshot)
    {
        if (data == null)
            return (InfoState.Error, "实时便笺返回数据为空");
        var currentResin = ReadIntOrNull(data["current_resin"]);
        var maxResin = ReadIntOrNull(data["max_resin"]);
        snapshot.Resources.Add(new ResourceStat
        {
            Label = "原粹树脂",
            Current = currentResin,
            Max = maxResin,
            RecoverSeconds = currentResin.HasValue && maxResin.HasValue && maxResin.Value > 0 && currentResin.Value < maxResin.Value
                ? ReadInt(data["resin_recovery_time"]) : 0,
            Detail = currentResin.HasValue && maxResin.HasValue && maxResin.Value > 0 ? string.Empty : "接口未返回树脂字段（current_resin / max_resin）",
            IsPrimary = true,
        });

        var homeCoin = ReadIntOrNull(data["current_home_coin"]);
        var maxHomeCoin = ReadIntOrNull(data["max_home_coin"]);
        if (maxHomeCoin.HasValue || homeCoin.HasValue)
        {
            snapshot.Resources.Add(new ResourceStat
            {
                Label = "洞天宝钱",
                Current = homeCoin,
                Max = maxHomeCoin,
                RecoverSeconds = homeCoin.HasValue && maxHomeCoin.HasValue && maxHomeCoin.Value > 0 && homeCoin.Value < maxHomeCoin.Value
                    ? ReadInt(data["home_coin_recovery_time"]) : 0,
                Detail = homeCoin.HasValue && maxHomeCoin.HasValue ? string.Empty : "接口未返回洞天宝钱完整字段",
            });
        }

        var finishedTasks = ReadInt(data["finished_task_num"]);
        var totalTasks = ReadInt(data["total_task_num"]);
        if (totalTasks > 0)
        {
            var claimed = ReadBool(data["is_extra_task_reward_received"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "每日委托",
                Current = finishedTasks,
                Max = totalTasks,
                Period = "每日",
                Completed = finishedTasks >= totalTasks,
                Claimed = claimed,
                Kind = ProgressKind.Reward,
                Reward = claimed ? RewardClaim.Claimed : finishedTasks >= totalTasks ? RewardClaim.Claimable : RewardClaim.Unknown,
                Detail = claimed ? "奖励已领取" : finishedTasks >= totalTasks ? "奖励待领取" : string.Empty,
                IconKey = "gi_daily",
            });
        }

        var remainDiscount = ReadInt(data["remain_resin_discount_num"]);
        var maxDiscount = ReadInt(data["resin_discount_num_limit"]);
        if (maxDiscount > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "周本减半剩余",
                Current = remainDiscount,
                Max = maxDiscount,
                Period = "每周",
                Kind = ProgressKind.QuotaRemaining,
                Completed = false,
                Detail = remainDiscount > 0 ? $"本周还可享受减半 {remainDiscount} 次" : "本周减半次数已用完",
                IconKey = "gi_weekly",
            });
        }

        var maxExpeditions = ReadInt(data["max_expedition_num"]);
        var expeditions = data["expeditions"] as JsonArray;
        if (expeditions == null)
        {
            if (maxExpeditions > 0)
            {
                // 上限不是当前派遣结果：没有 expeditions 数组时不能合成“已完成 0 个”的分数。
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "探索派遣",
                    Period = "实时",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = "接口未返回派遣明细（expeditions）；无法确认各派遣状态与完成数量",
                    IconKey = "gi_expedition",
                });
            }
        }
        else if (expeditions.Count == 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "探索派遣",
                Period = "实时",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = maxExpeditions > 0
                    ? $"接口返回空派遣列表 expeditions=[]（0 条）；派遣上限 {maxExpeditions}，未据此推断实际进度"
                    : "接口返回空派遣列表 expeditions=[]（0 条），未据此推断实际进度",
                IconKey = "gi_expedition",
            });
        }
        else
        {
            var finished = 0;
            var ongoing = 0;
            var unrecognized = 0;
            long minRemain = 0;
            var position = 0;
            foreach (var node in expeditions)
            {
                position++;
                var item = node as JsonObject;
                var status = Str(item?["status"]).Trim();
                var remain = ReadLongOrNull(item?["remained_time"]);
                var avatar = InfoText.NormalizeImageUrl(Str(item?["avatar_side_icon"]));
                var isFinished = status.Equals("Finished", StringComparison.OrdinalIgnoreCase);
                var isOngoing = status.Equals("Ongoing", StringComparison.OrdinalIgnoreCase);
                string detail;
                var childKind = ProgressKind.Status;
                var childCompleted = false;
                if (isFinished)
                {
                    finished++;
                    childKind = ProgressKind.Finished;
                    childCompleted = true;
                    detail = remain.HasValue ? $"status=Finished · remained_time={remain.Value}" : "status=Finished";
                }
                else if (isOngoing)
                {
                    ongoing++;
                    if (!remain.HasValue)
                        detail = "status=Ongoing · 接口未返回 remained_time，预计完成时间未知";
                    else if (remain.Value > 0)
                    {
                        if (minRemain == 0 || remain.Value < minRemain)
                            minRemain = remain.Value;
                        var expected = snapshot.FetchedAt.ToUnixTimeSeconds() + remain.Value;
                        detail = $"status=Ongoing · 剩余 {InfoText.Duration(remain.Value)} · 预计 {InfoText.StartDisplayTime(expected)} 完成（按接口剩余秒数推算）";
                    }
                    else if (remain.Value == 0)
                        detail = "status=Ongoing · 剩余 0 秒（接口仍为进行中，待同步）";
                    else
                        detail = $"status=Ongoing · remained_time={remain.Value}（接口值无效，待同步）";
                }
                else
                {
                    unrecognized++;
                    detail = status.Length > 0
                        ? $"未知 status={status}，未推断完成状态"
                        : "接口未返回 status，未推断完成状态";
                    if (remain.HasValue)
                        detail += $" · remained_time={remain.Value}";
                }
                if (avatar.Length == 0)
                    detail += " · 头像未返回";
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = $"探索派遣 #{position}",
                    Period = "实时",
                    Kind = childKind,
                    Completed = childCompleted,
                    Detail = detail,
                    IconUrl = avatar,
                    IconKey = "gi_expedition",
                });
            }

            var total = Math.Max(maxExpeditions, expeditions.Count);
            if (unrecognized > 0)
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "探索派遣",
                    Period = "实时",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Reward = finished > 0 ? RewardClaim.Claimable : RewardClaim.NotApplicable,
                    Detail = $"接口列表共 {expeditions.Count} 条：Finished {finished} 条、Ongoing {ongoing} 条、状态未识别 {unrecognized} 条；不推断整体完成比例",
                    IconKey = "gi_expedition",
                });
            }
            else
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "探索派遣",
                    Current = finished,
                    Max = total,
                    Period = "实时",
                    // 已完成派遣的奖励尚待玩家领取；还有队伍在跑时也是进度，不是整个日常“已完成”。
                    Kind = ProgressKind.Accumulation,
                    Reward = finished > 0 ? RewardClaim.Claimable : RewardClaim.NotApplicable,
                    Completed = false,
                    Detail = finished > 0
                        ? "可领取奖励"
                        : minRemain > 0 ? $"最近 {InfoText.Duration(minRemain)}后完成"
                        : ongoing > 0 ? "已返回进行中的派遣，但暂无有效剩余时间" : string.Empty,
                    IconKey = "gi_expedition",
                });
            }
        }

        return (InfoState.Ok, string.Empty);
    }

    private static (InfoState State, string Error) ParseStarRailNote(JsonNode? data, GameInfoSnapshot snapshot)
    {
        if (data == null)
            return (InfoState.Error, "实时便笺返回数据为空");
        var current = ReadIntOrNull(data["current_stamina"]);
        var max = ReadIntOrNull(data["max_stamina"]);
        snapshot.Resources.Add(new ResourceStat
        {
            Label = "开拓力",
            Current = current,
            Max = max,
            RecoverSeconds = current.HasValue && max.HasValue && max.Value > 0 && current.Value < max.Value
                ? ReadInt(data["stamina_recover_time"]) : 0,
            Detail = current.HasValue && max.HasValue && max.Value > 0 ? string.Empty : "接口未返回体力字段（current_stamina / max_stamina）",
            IsPrimary = true,
        });

        if (data["current_reserve_stamina"] != null || data["is_reserve_stamina_full"] != null)
        {
            var reserve = ReadIntOrNull(data["current_reserve_stamina"]);
            var full = ReadBool(data["is_reserve_stamina_full"]);
            snapshot.Resources.Add(new ResourceStat
            {
                Label = "后备开拓力",
                Current = reserve,
                Text = reserve.HasValue ? reserve.Value.ToString() : "—",
                Detail = reserve.HasValue ? (full ? "已满" : "未满") : "接口未返回后备开拓力",
            });
        }

        var train = ReadInt(data["current_train_score"]);
        var maxTrain = ReadInt(data["max_train_score"]);
        if (maxTrain > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "每日实训",
                Current = train,
                Max = maxTrain,
                Period = "每日",
                Kind = ProgressKind.Accumulation,
                // 每日实训积分达到上限只表示目标达成，不能推断奖励领取。
                Completed = false,
                IconKey = "hsr_daily",
            });
        }

        var rogue = ReadInt(data["current_rogue_score"]);
        var maxRogue = ReadInt(data["max_rogue_score"]);
        if (maxRogue > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "模拟宇宙积分",
                Current = rogue,
                Max = maxRogue,
                Period = "每周",
                Kind = ProgressKind.Accumulation,
                // 积分/奖励进度达到上限不等于已完成或已领取。
                Completed = false,
                IconKey = "hsr_simulated",
            });
        }

        var tournMax = ReadInt(data["rogue_tourn_weekly_max"]);
        if (tournMax > 0)
        {
            var tourn = ReadInt(data["rogue_tourn_weekly_cur"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "差分宇宙积分",
                Current = tourn,
                Max = tournMax,
                Period = "每周",
                Kind = ProgressKind.Accumulation,
                // 积分/奖励进度达到上限不等于已完成或已领取。
                Completed = false,
                IconKey = "hsr_divergent",
            });
        }

        var cocoonLimit = ReadInt(data["weekly_cocoon_limit"]);
        if (cocoonLimit > 0)
        {
            // weekly_cocoon_cnt 是本周仍可获取的历战余响奖励次数（remaining），不是已领取次数。
            // 参考 genshin.py 的 Aliased("weekly_cocoon_cnt") remaining_weekly_discounts 与 Starward #1874：
            // 米游社便笺显示剩余 3/3 表示三次机会都还在。limit 是总次数，0 仅表示本期机会用完。
            var remaining = Math.Clamp(ReadInt(data["weekly_cocoon_cnt"]), 0, cocoonLimit);
            var remainingText = remaining > 0
                ? $"本周还可获取奖励 {remaining} 次"
                : "本周已无可领取奖励";
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "历战余响",
                Current = remaining,
                Max = cocoonLimit,
                Period = "每周",
                Kind = ProgressKind.RewardChancesRemaining,
                Completed = false,
                Detail = remainingText,
                IconKey = "hsr_cocoon",
            });
        }

        var accepted = ReadInt(data["accepted_epedition_num"]);
        var totalExp = ReadInt(data["total_expedition_num"]);
        var expeditionDetails = data["expeditions"] as JsonArray;
        if (totalExp > 0 || accepted > 0 || expeditionDetails != null)
        {
            if (expeditionDetails is { Count: > 0 })
            {
                var listedFinished = 0;
                var listedOngoing = 0;
                var listedUnknown = 0;
                long minRemain = 0;
                var position = 0;
                foreach (var node in expeditionDetails)
                {
                    position++;
                    var item = node as JsonObject;
                    var status = Str(item?["status"]).Trim();
                    var name = Str(item?["name"]).Trim();
                    var remain = ReadLongOrNull(item?["remaining_time"]);
                    var iconUrl = string.Empty;
                    var avatarCount = 0;
                    if (item?["avatars"] is JsonArray avatars)
                    {
                        foreach (var avatarNode in avatars)
                        {
                            var url = InfoText.NormalizeImageUrl(Str(avatarNode));
                            if (url.Length == 0) continue;
                            avatarCount++;
                            if (iconUrl.Length == 0) iconUrl = url;
                        }
                    }
                    var finished = status.Equals("Finished", StringComparison.OrdinalIgnoreCase);
                    var ongoing = status.Equals("Ongoing", StringComparison.OrdinalIgnoreCase);
                    string detail;
                    var kind = ProgressKind.Status;
                    var completed = false;
                    if (finished)
                    {
                        listedFinished++;
                        kind = ProgressKind.Finished;
                        completed = true;
                        detail = remain.HasValue ? $"status=Finished · remaining_time={remain.Value}" : "status=Finished";
                    }
                    else if (ongoing)
                    {
                        listedOngoing++;
                        if (!remain.HasValue)
                            detail = "status=Ongoing · 接口未返回 remaining_time，预计完成时间未知";
                        else if (remain.Value > 0)
                        {
                            if (minRemain == 0 || remain.Value < minRemain) minRemain = remain.Value;
                            var expected = snapshot.FetchedAt.ToUnixTimeSeconds() + remain.Value;
                            detail = $"status=Ongoing · 剩余 {InfoText.Duration(remain.Value)} · 预计 {InfoText.StartDisplayTime(expected)} 完成（按接口剩余秒数推算）";
                        }
                        else if (remain.Value == 0)
                            detail = "status=Ongoing · 剩余 0 秒（接口仍为进行中，待同步）";
                        else
                            detail = $"status=Ongoing · remaining_time={remain.Value}（接口值无效，待同步）";
                    }
                    else
                    {
                        listedUnknown++;
                        detail = status.Length > 0
                            ? $"未知 status={status}，未推断完成状态"
                            : "接口未返回 status，未推断完成状态";
                        if (remain.HasValue) detail += $" · remaining_time={remain.Value}";
                    }
                    if (avatarCount == 0) detail += " · avatars 未返回可用头像";
                    else if (avatarCount > 1) detail += $" · avatars {avatarCount} 个";
                    snapshot.Activities.Add(new ProgressStat
                    {
                        Label = name.Length > 0 ? $"探索派遣 · {name}" : $"探索派遣 #{position}",
                        Period = "实时",
                        Kind = kind,
                        Completed = completed,
                        Detail = detail,
                        IconUrl = iconUrl,
                        IconKey = "hsr_assignment",
                    });
                }

                // accepted_epedition_num / total_expedition_num 的计数方向在公开资料中存在矛盾，
                // 不把 accepted>=total 当成完成。仅按 expeditions 每条明确的 status 判断。
                if (listedUnknown > 0)
                {
                    snapshot.Activities.Add(new ProgressStat
                    {
                        Label = "探索派遣",
                        Period = "实时",
                        Kind = ProgressKind.Status,
                        Completed = false,
                        Reward = listedFinished > 0 ? RewardClaim.Claimable : RewardClaim.NotApplicable,
                        Detail = $"接口列表共 {expeditionDetails.Count} 条：Finished {listedFinished} 条、Ongoing {listedOngoing} 条、状态未识别 {listedUnknown} 条；不推断整体完成比例",
                        IconKey = "hsr_assignment",
                    });
                }
                else
                {
                    snapshot.Activities.Add(new ProgressStat
                    {
                        Label = "探索派遣",
                        Current = listedFinished,
                        Max = expeditionDetails.Count,
                        Period = "实时",
                        Kind = ProgressKind.Accumulation,
                        Reward = listedFinished > 0 ? RewardClaim.Claimable : RewardClaim.NotApplicable,
                        Completed = false,
                        Detail = listedFinished > 0 ? "可领取奖励"
                            : minRemain > 0 ? $"最近 {InfoText.Duration(minRemain)}后完成"
                            : listedOngoing > 0 ? "已返回进行中的派遣，但暂无有效剩余时间" : string.Empty,
                        IconKey = "hsr_assignment",
                    });
                }
            }
            else
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "探索派遣",
                    Period = "实时",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = expeditionDetails != null
                        ? $"当前暂无法读取派遣明细：官方便笺返回空派遣列表 expeditions=[]（0 条）；计数 accepted={accepted}、total={totalExp}，无逐条状态可展示；不据此推断具体状态或领取资格"
                        : $"当前暂无法读取派遣明细：接口仅返回派遣计数（accepted={accepted}、total={totalExp}）；完成与领取状态未确认",
                    IconKey = "hsr_assignment",
                });
            }
        }

        return (InfoState.Ok, string.Empty);
    }

    private static (InfoState State, string Error) ParseZzzNote(JsonNode? data, GameInfoSnapshot snapshot)
    {
        if (data == null)
            return (InfoState.Error, "实时便笺返回数据为空");

        var energy = data["energy"] ?? data["battery_charge"];
        var energyCurrent = ReadNestedIntOrNull(energy, "current");
        var energyMax = ReadNestedIntOrNull(energy, "max");
        var restore = ReadInt(energy?["restore"]);
        snapshot.Resources.Add(new ResourceStat
        {
            Label = "电量",
            Current = energyCurrent,
            Max = energyMax,
            RecoverSeconds = energyCurrent.HasValue && energyMax.HasValue && energyMax.Value > 0 && energyCurrent.Value < energyMax.Value
                ? restore : 0,
            Detail = energyCurrent.HasValue && energyMax.HasValue && energyMax.Value > 0 ? string.Empty : "接口未返回电量字段（energy.current / energy.max）",
            IsPrimary = true,
        });

        var vitality = data["vitality"] ?? data["engagement"];
        var vitalityCurrent = ReadNestedInt(vitality, "current");
        var vitalityMax = ReadNestedInt(vitality, "max");
        if (vitalityMax > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "每日活跃度",
                Current = vitalityCurrent,
                Max = vitalityMax,
                Period = "每日",
                // 活跃度是目标进度；达标不代表奖励已领取。
                Kind = ProgressKind.Accumulation,
                Completed = false,
            });
        }

        var weekly = data["weekly_task"];
        if (weekly != null)
        {
            var curPoint = ReadInt(weekly["cur_point"]);
            var maxPoint = ReadInt(weekly["max_point"]);
            if (maxPoint > 0)
            {
                var refresh = ReadLongOrNull(weekly["refresh_time"]);
                snapshot.Activities.Add(new ProgressStat
                {
                    // UIGF 绝区零便笺：weekly_task 是丽都周纪的获取积分进度，不是泛指周常。
                    Label = "丽都周纪",
                    Current = curPoint,
                    Max = maxPoint,
                    Period = "每周",
                    Kind = ProgressKind.Accumulation,
                    Completed = false,
                    Detail = refresh is > 0 ? $"距积分刷新约 {InfoText.Duration(refresh.Value)}（refresh_time）" : string.Empty,
                });
            }
        }

        var cardSign = data["card_sign"];
        if (cardSign != null)
        {
            bool? done = null;
            if (cardSign is JsonValue cardValue && cardValue.TryGetValue<bool>(out var cardBool))
                done = cardBool;
            else
            {
                var marker = Str(cardSign).Trim();
                if (marker.Equals("CardSignDone", StringComparison.OrdinalIgnoreCase)) done = true;
                else if (marker.Equals("CardSignNo", StringComparison.OrdinalIgnoreCase)) done = false;
                else if (bool.TryParse(marker, out var parsedBool)) done = parsedBool;
            }
            if (done.HasValue)
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "刮刮乐",
                    Current = done.Value ? 1 : 0,
                    Max = 1,
                    Period = "每日",
                    Kind = ProgressKind.Finished,
                    Completed = done.Value,
                    Detail = done.Value ? "今日已完成" : "今日未完成",
                });
            }
            else
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "刮刮乐",
                    Period = "每日",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = $"CardSign 状态未识别（{Str(cardSign)}），未推断是否完成",
                });
            }
        }

        var saleState = Str(data["vhs_sale"]?["sale_state"] ?? data["video_store_state"]);
        if (!string.IsNullOrEmpty(saleState))
        {
            // UIGF 枚举：No=等待营业、Doing=正在营业、Done=待结算；接口没有返回“可领取”字段。
            var detail = saleState switch
            {
                "SaleStateDone" => "待结算（SaleStateDone）；是否可领取未确认",
                "SaleStateDoing" => "正在营业（SaleStateDoing）",
                "SaleStateNo" => "等待营业（SaleStateNo）",
                _ => $"未知经营状态：{saleState}",
            };
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "录像店经营",
                Period = "每日",
                // 公开枚举只描述经营阶段：不把待结算推断为可领取，也不当作经营已完成。
                Kind = ProgressKind.Status,
                Reward = RewardClaim.NotApplicable,
                Completed = false,
                Detail = detail,
            });
        }

        // UIGF 固定 commit 的绝区零样例：bounty_commission / survey_points 是 data 的直接子项，
        // 不在 hollow_zero 下。保留旧嵌套仅作为向后兼容回退，不把它当成当前契约。
        var hasRootBounty = data is JsonObject zzzRoot && zzzRoot.ContainsKey("bounty_commission");
        var bounty = hasRootBounty ? data["bounty_commission"] : data["hollow_zero"]?["bounty_commission"];
        if (bounty is JsonObject bountyObj)
        {
            // 缺失、null、非数字、分数、负数或越界不能被 ReadInt 静默当成真实 0。
            var rawNum = ReadIntegralNumberOrNull(bountyObj["num"]);
            var rawTotal = ReadIntegralNumberOrNull(bountyObj["total"]);
            if (rawNum is >= 0 and <= int.MaxValue && rawTotal is > 0 and <= int.MaxValue)
            {
                var num = (int)rawNum.Value;
                var total = (int)rawTotal.Value;
                var bountyDetails = new List<string>();
                var refresh = ReadLongOrNull(bountyObj["refresh_time"]);
                if (refresh is > 0) bountyDetails.Add($"距刷新约 {InfoText.Duration(refresh.Value)}（refresh_time）");
                if (ReadBoolOrNull(bountyObj["unlock"]) == false) bountyDetails.Add("接口标记未解锁");
                if (ReadBoolOrNull(bountyObj["hide"]) == true) bountyDetails.Add("接口标记隐藏");
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "零号空洞悬赏",
                    Current = num,
                    Max = total,
                    Period = "每周",
                    Kind = ProgressKind.Accumulation,
                    Completed = false,
                    Detail = string.Join(" · ", bountyDetails),
                });
            }
            else
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "零号空洞悬赏",
                    Period = "每周",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = "接口返回 bounty_commission，但 num/total 不可用；未推断悬赏进度",
                });
            }
        }
        else if (hasRootBounty)
        {
            // 公开采集注明悬赏委托可为 null；null 是“不可用”，不是真实 0 个。
            // 其他非对象形状同样不可用，但不能把数组/字符串/数字/布尔误报成 null。
            var bountyShape = bounty == null ? "null" : bounty.GetValueKind() switch
            {
                JsonValueKind.Array => "array",
                JsonValueKind.String => "string",
                JsonValueKind.Number => "number",
                JsonValueKind.True or JsonValueKind.False => "boolean",
                _ => "非对象",
            };
            var bountyDetail = bounty == null
                ? "接口返回 bounty_commission=null（不可用），未推断悬赏进度"
                : $"接口返回 bounty_commission，但实际为 {bountyShape} 而非对象（不可用）；未推断悬赏进度";
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "零号空洞悬赏",
                Period = "每周",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = bountyDetail,
            });
        }

        var hasRootSurvey = data is JsonObject zzzSurveyRoot && zzzSurveyRoot.ContainsKey("survey_points");
        var survey = hasRootSurvey ? data["survey_points"] : data["hollow_zero"]?["survey_points"];
        if (hasRootSurvey)
        {
            // UIGF 固定 commit 只证实根级 survey_points 存在、类型可为 null/object，未给出非 null
            // 对象的子字段契约。即便是对象也不从旧版假设的 num/total/is_max_level 猜进度。
            string surveyShape;
            if (survey == null) surveyShape = "null";
            else if (survey is JsonObject rootSurveyObj)
                surveyShape = rootSurveyObj.Count == 0 ? "{}" : "对象（顶层键：" + string.Join("、", rootSurveyObj.Select(kv => kv.Key)) + "）";
            else surveyShape = "非对象/非 null 值";
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "调查点数",
                Period = "长期",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = survey == null
                    ? "接口返回 survey_points=null（不可用），未推断调查点数"
                    : $"接口返回未验证的 survey_points 非 null 形状：{surveyShape}；公开样例未证实其子字段语义，不推断调查点数进度",
                IconKey = "zzz_survey",
            });
        }
        else if (survey is JsonObject surveyObj)
        {
            // 仅为旧版 hollow_zero 嵌套兼容保留，不作为当前 UIGF 根级对象的字段断言。
            var num = ReadInt(surveyObj["num"]);
            var total = ReadInt(surveyObj["total"]);
            if (total > 0)
            {
                var maxLevel = ReadBoolOrNull(surveyObj["is_max_level"]);
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "调查点数",
                    Current = num,
                    Max = total,
                    Period = "长期",
                    Kind = ProgressKind.Accumulation,
                    Completed = false,
                    Detail = maxLevel == true ? "已达最高等级" : string.Empty,
                    IconKey = "zzz_survey",
                });
            }
            else
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "调查点数",
                    Period = "长期",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = "旧版嵌套 survey_points 对象的 num/total 不可用；未推断调查点数进度",
                    IconKey = "zzz_survey",
                });
            }
        }

        var memberCard = data["member_card"];
        if (memberCard is JsonObject memberObj)
        {
            var cardDetails = new List<string>();
            var open = ReadBoolOrNull(memberObj["is_open"]);
            cardDetails.Add(open.HasValue ? (open.Value ? "已开通" : "未开通") : "接口未返回可识别的 is_open，无法确认开通状态");
            var cardState = Str(memberObj["member_card_state"]).Trim();
            if (cardState.Length > 0) cardDetails.Add($"member_card_state={cardState}（枚举含义未确认）");
            var expiryNode = memberObj["exp_time"];
            if (expiryNode != null)
            {
                var expiry = ReadLongOrNull(expiryNode);
                cardDetails.Add(expiry.HasValue
                    ? $"exp_time={expiry.Value}（接口原始值，不以本地时间猜测到期日）"
                    : $"exp_time 值无法解析（{Str(expiryNode)}）");
            }
            else cardDetails.Add("接口未返回 exp_time");
            snapshot.Activities.Add(new ProgressStat
            {
                // UIGF：member_card 是绳网会员，不是“丽都城募”（后者是游戏内独立系统）。
                Label = "绳网会员",
                Period = "长期",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = string.Join(" · ", cardDetails),
                IconKey = "zzz_fund",
            });
        }
        else if (memberCard != null)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "绳网会员",
                Period = "长期",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = "接口返回未验证的 member_card 形状，未推断会员状态或到期时间",
                IconKey = "zzz_fund",
            });
        }

        if (snapshot.Resources.Count == 0 && snapshot.Activities.Count == 0)
            return (InfoState.Error, "实时便笺未返回可识别字段");
        return (InfoState.Ok, string.Empty);
    }

    private static (InfoState State, string Error) ParseHonkai3Note(JsonNode? data, GameInfoSnapshot snapshot)
    {
        if (data == null)
            return (InfoState.Error, "实时便笺返回数据为空");
        var current = ReadInt(data["current_stamina"]);
        var max = ReadInt(data["max_stamina"]);
        if (max <= 0)
            return (InfoState.Error, "实时便笺缺少体力数据");

        snapshot.Resources.Add(new ResourceStat
        {
            Label = "体力",
            Current = current,
            Max = max,
            RecoverSeconds = current >= max ? 0 : ReadInt(data["stamina_recover_time"]),
            IsPrimary = true,
        });

        var train = ReadInt(data["current_train_score"]);
        var maxTrain = ReadInt(data["max_train_score"]);
        if (maxTrain > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "每日训练",
                Current = train,
                Max = maxTrain,
                Period = "每日",
                Kind = ProgressKind.Accumulation,
                Completed = false,
            });
        }

        var greedy = data["greedy_endless"];
        if (greedy != null)
        {
            var cur = ReadInt(greedy["cur_reward"]);
            var limit = ReadInt(greedy["max_reward"]);
            var open = ReadBool(greedy["is_open"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "往世乐土",
                Current = cur,
                Max = limit,
                Period = "每周",
                Kind = open ? ProgressKind.Accumulation : ProgressKind.Status,
                Completed = false,
                Detail = !open ? "未开放" : limit > 0 && cur >= limit ? "奖励进度已达标（领取状态以游戏内为准）" : string.Empty,
                IconKey = "bh3_elysian",
            });
        }

        var ultra = data["ultra_endless"];
        if (ultra != null)
        {
            var level = ReadInt(ultra["group_level"]);
            var score = ReadInt(ultra["challenge_score"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "超弦空间",
                Period = "每周",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = $"组别 {level} · 得分 {score}",
            });
        }

        var battlefield = data["battle_field"];
        if (battlefield != null)
        {
            var cur = ReadInt(battlefield["cur_reward"]);
            var limit = ReadInt(battlefield["max_reward"]);
            var sssCur = ReadInt(battlefield["cur_sss_reward"]);
            var sssMax = ReadInt(battlefield["max_sss_reward"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "记忆战场",
                Current = cur,
                Max = limit,
                Period = "每周",
                Kind = ProgressKind.Accumulation,
                Completed = false,
                Detail = sssMax > 0 ? $"SSS {sssCur}/{sssMax}" : string.Empty,
            });
        }

        var godWar = data["god_war"];
        if (godWar != null)
        {
            var cur = ReadInt(godWar["cur_reward"]);
            var limit = ReadInt(godWar["max_reward"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "万象虚境",
                Current = cur,
                Max = limit,
                Period = "每周",
                Kind = ProgressKind.Accumulation,
                Completed = false,
            });
        }

        return (InfoState.Ok, string.Empty);
    }

    private async Task<List<ProgressStat>> QueryGenshinEventsAsync(
        RoleInfo role, string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var events = new List<ProgressStat>();
        var body = long.TryParse(role.Uid, out var uidValue)
            ? HttpUtil.CompactJson(new { role_id = uidValue, server = role.Region })
            : HttpUtil.CompactJson(new { role_id = role.Uid, server = role.Region });
        var response = await RecordPostAsync(
            "/game_record/app/genshin/api/act_calendar", body, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (response.RetCode != 0)
            return events;

        var data = response.Json?["data"];
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (data?["act_list"] is JsonArray acts)
        {
            foreach (var item in acts)
            {
                if (item is not JsonObject obj)
                    continue;
                var name = Str(obj["name"]);
                if (name.Length == 0 || ReadBool(obj["is_finished"]))
                    continue;
                var end = ReadLong(obj["end_timestamp"]);
                if (end <= 0)
                    end = now + ReadLong(obj["countdown_seconds"]);
                if (end <= now)
                    continue;

                var detail = "进行中";
                var doubleCurrent = 0;
                var doubleMax = 0;
                var doubleDetail = obj["double_detail"];
                if (doubleDetail != null)
                {
                    var left = ReadInt(doubleDetail["left"]);
                    var total = ReadInt(doubleDetail["total"]);
                    if (total > 0)
                    {
                        doubleCurrent = left;
                        doubleMax = total;
                        detail = "双倍剩余";
                    }
                }
                else if (obj["explore_detail"] is JsonObject explore)
                {
                    var percent = ReadDouble(explore["explore_percent"]);
                    if (percent >= 0)
                        detail = $"探索 {percent:0.#}%";
                }

                events.Add(new ProgressStat
                {
                    Label = name,
                    Current = doubleCurrent,
                    Max = doubleMax,
                    Period = "活动",
                    // 双倍剩余次数是配额计数；探索百分比是说明，二者都不标记目标完成或奖励领取。
                    Kind = doubleMax > 0 ? ProgressKind.Counter : ProgressKind.Status,
                    Detail = detail,
                    StartTimestamp = ReadLong(obj["start_timestamp"]),
                    EndTimestamp = end,
                    IconUrl = FindActivityImage(obj),
                    IconKey = GenshinFixedActivityIconKey(name),
                });
            }
        }

        if (data?["fixed_act_list"] is JsonArray fixedActs)
        {
            foreach (var item in fixedActs)
            {
                if (item is not JsonObject obj)
                    continue;
                var name = Str(obj["name"]);
                if (name.Length == 0)
                    continue;
                var end = ReadLong(obj["end_timestamp"]);
                if (end <= 0)
                    end = now + ReadLong(obj["countdown_seconds"]);
                if (end <= now)
                    continue;
                var finished = ReadBool(obj["is_finished"]);
                events.Add(new ProgressStat
                {
                    Label = name,
                    Period = "挑战",
                    Kind = finished ? ProgressKind.Finished : ProgressKind.Status,
                    Completed = finished,
                    Detail = finished ? "本期已完成" : "进行中",
                    StartTimestamp = ReadLong(obj["start_timestamp"]),
                    EndTimestamp = end,
                    IconUrl = FindActivityImage(obj),
                    IconKey = GenshinFixedActivityIconKey(name),
                });
            }
        }

        ApplyGenshinCardPools(data, events, now);
        return events;
    }

    private async Task<List<ProgressStat>> QueryStarRailEventsAsync(
        RoleInfo role, string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var events = new List<ProgressStat>();
        var query = $"lang=zh-cn&role_id={Uri.EscapeDataString(role.Uid)}&server={Uri.EscapeDataString(role.Region)}";
        var response = await RecordGetAsync(
            "/game_record/app/hkrpg/api/get_act_calender", query, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (response.RetCode != 0)
        {
            // 日历读取失败不等于“当前没有卡池”：仍尝试免登录的官方 wiki 当期卡池。
            await EnrichOfficialBannerArtworkAsync("hsr", events, cancellationToken).ConfigureAwait(false);
            return events;
        }

        var data = response.Json?["data"];
        ApplyStarRailEvents(data, events, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        await EnrichOfficialBannerArtworkAsync("hsr", events, cancellationToken).ConfigureAwait(false);
        return events;
    }

    /// <summary>补充官方 wiki 当前卡池插画；失败/超时只影响图片，不改变已取得的卡池名称与时间。</summary>
    private static async Task EnrichOfficialBannerArtworkAsync(string gameKey, List<ProgressStat> events, CancellationToken cancellationToken)
    {
        var appSn = gameKey == "zzz" ? "zzz_wiki" : "sr_wiki";
        var url = $"https://act-api-takumi.mihoyo.com/common/blackboard/{appSn}/v1/gacha_pool?app_sn={appSn}";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(14));
            var headers = new Dictionary<string, string>
            {
                ["Accept"] = "application/json",
                ["User-Agent"] = "Mozilla/5.0 (Linux; Android 14) Mobile miHoYoBBS/2.119.0",
            };
            var wiki = await HttpUtil.GetAsync(url, headers, timeout.Token).ConfigureAwait(false);
            if (!wiki.HttpOk || wiki.RetCode != 0)
                return;
            var wikiList = wiki.Json?["data"]?["list"];
            OfficialBannerArtwork.Apply(gameKey, wikiList, events, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            if (gameKey == "hsr")
            {
                var entries = await FetchHsrWikiEntriesAsync(wikiList, timeout.Token, cancellationToken).ConfigureAwait(false);
                OfficialBannerArtwork.ApplyWikiDetails("hsr", wikiList, entries, events);
            }
            else if (gameKey == "zzz")
            {
                var names = await FetchZzzWikiNamesAsync(wikiList, timeout.Token, cancellationToken).ConfigureAwait(false);
                OfficialBannerArtwork.ApplyZzzNames(wikiList, names, events);
                var announced = await FetchZzzAnnouncementNamesAsync(wikiList, timeout.Token, cancellationToken).ConfigureAwait(false);
                OfficialBannerArtwork.ApplyZzzAnnouncementNames(wikiList, announced, events);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // 官方 wiki 超时：保留日历卡池，不用假图替代。
        }
        catch
        {
            // 图片补充属于非关键路径，不能拖垮整个游戏信息读取。
        }
    }

    /// <summary>
    /// 读取官方 wiki 条目详情，核对 HSR pool[] 中每个 entryId 的正式全名，并取得主 UP 的无星标透明立绘。
    /// 只访问 act-api-takumi.mihoyo.com 官方接口；最多 4 路并发、共享 14 秒预算，失败仅保留已有日历/图标，不用假名假图。
    /// 公开字段依据：data.content.title、data.content.rpg_new_tmp_content.base.userInfo.figurePath。
    /// </summary>
    private static async Task<Dictionary<string, OfficialWikiEntry>> FetchHsrWikiEntriesAsync(
        JsonNode? wikiList, CancellationToken operationToken, CancellationToken callerToken)
    {
        var ids = new List<string>();
        if (wikiList is JsonArray pools)
        {
            foreach (var node in pools)
            {
                if (node is not JsonObject obj || obj["pool"] is not JsonArray items) continue;
                foreach (var item in items)
                {
                    if (item is not JsonObject link) continue;
                    var match = Regex.Match(Str(link["url"]), @"/content/(\d+)(?:/|$)");
                    if (match.Success && !ids.Contains(match.Groups[1].Value, StringComparer.Ordinal))
                        ids.Add(match.Groups[1].Value);
                }
            }
        }
        var entries = new Dictionary<string, OfficialWikiEntry>(StringComparer.Ordinal);
        if (ids.Count == 0) return entries;
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json",
            ["User-Agent"] = "Mozilla/5.0 (Linux; Android 14) Mobile miHoYoBBS/2.119.0",
        };
        using var gate = new SemaphoreSlim(4, 4);
        var tasks = ids.Select(async id =>
        {
            await gate.WaitAsync(operationToken).ConfigureAwait(false);
            try
            {
                var url = "https://act-api-takumi.mihoyo.com/common/blackboard/sr_wiki/v1/content/info?app_sn=sr_wiki&content_id=" + Uri.EscapeDataString(id);
                var response = await HttpUtil.GetAsync(url, headers, operationToken).ConfigureAwait(false);
                if (!response.HttpOk || response.RetCode != 0) return;
                var entry = OfficialBannerArtwork.ParseWikiEntry(response.Json);
                if (entry == null) return;
                lock (entries) entries[id] = entry;
            }
            catch (Exception) when (!callerToken.IsCancellationRequested)
            {
                // 单条或共享预算超时：保留已成功解析的条目，主流程继续。
            }
            finally
            {
                gate.Release();
            }
        }).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return entries;
    }

    /// <summary>
    /// 绝区零官方 gacha_pool 只有宣传标题和图鉴链接；同一官方图鉴 entry_page 的 data.page.name 给代理人/音擎正式名。
    /// 只访问 act-api-takumi.mihoyo.com；独立条目的失败不影响其他名单，保留标题和官方封面。
    /// </summary>
    private static async Task<Dictionary<string, string>> FetchZzzWikiNamesAsync(
        JsonNode? wikiList, CancellationToken operationToken, CancellationToken callerToken)
    {
        var ids = new List<string>();
        if (wikiList is JsonArray pools)
        {
            foreach (var node in pools)
            {
                if (node is not JsonObject obj || obj["pool"] is not JsonArray items) continue;
                if (items.FirstOrDefault() is not JsonObject first) continue;
                var match = Regex.Match(Str(first["url"]), @"/content/(\d+)(?:/|$)");
                if (match.Success && !ids.Contains(match.Groups[1].Value, StringComparer.Ordinal)) ids.Add(match.Groups[1].Value);
            }
        }
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ids.Count == 0) return names;
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json",
            ["User-Agent"] = "Mozilla/5.0 (Linux; Android 14) Mobile miHoYoBBS/2.119.0",
            ["x-rpc-wiki_app"] = "zzz",
        };
        using var gate = new SemaphoreSlim(4, 4);
        var tasks = ids.Select(async id =>
        {
            await gate.WaitAsync(operationToken).ConfigureAwait(false);
            try
            {
                var url = "https://act-api-takumi.mihoyo.com/hoyowiki/zzz/wapi/entry_page?entry_page_id=" + Uri.EscapeDataString(id);
                var response = await HttpUtil.GetAsync(url, headers, operationToken).ConfigureAwait(false);
                if (!response.HttpOk || response.RetCode != 0) return;
                var name = ZzzOfficialWiki.ReadEntryName(response.Json);
                if (name.Length == 0) return;
                lock (names) names[id] = name;
            }
            catch (Exception) when (!callerToken.IsCancellationRequested)
            {
                // 单条或共享预算超时：保留已成功解析的名称，主流程继续。
            }
            finally
            {
                gate.Release();
            }
        }).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return names;
    }

    /// <summary>
    /// 读取 gacha_pool.activity_url 指向的官方米游社调频公告，按公告展示口径核对 S 级代理人/音擎名。
    /// 仅匿名 GET bbs-api.miyoushe.com；失败返回空，不改动已取得的官方图鉴名与标题。
    /// </summary>
    private static async Task<Dictionary<string, string>> FetchZzzAnnouncementNamesAsync(
        JsonNode? wikiList, CancellationToken operationToken, CancellationToken callerToken)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (wikiList is not JsonArray pools) return names;
        var postIds = new List<string>();
        foreach (var node in pools)
        {
            if (node is not JsonObject obj) continue;
            var match = Regex.Match(Str(obj["activity_url"]), @"/(?:article|post)/(\d+)");
            if (match.Success && !postIds.Contains(match.Groups[1].Value, StringComparer.Ordinal)) postIds.Add(match.Groups[1].Value);
        }
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json",
            ["User-Agent"] = "Mozilla/5.0 (Linux; Android 14) Mobile miHoYoBBS/2.119.0",
            ["x-rpc-client_type"] = "1",
            ["Referer"] = "https://www.miyoushe.com/",
            ["Origin"] = "https://www.miyoushe.com",
        };
        foreach (var id in postIds.Take(2))
        {
            try
            {
                var url = "https://bbs-api.miyoushe.com/post/wapi/getPostFull?gids=8&post_id=" + Uri.EscapeDataString(id);
                var response = await HttpUtil.GetAsync(url, headers, operationToken).ConfigureAwait(false);
                if (!response.HttpOk || response.RetCode != 0) continue;
                foreach (var pair in ZzzOfficialWiki.ReadAnnouncementNames(response.Json)) names[pair.Key] = pair.Value;
            }
            catch (Exception) when (!callerToken.IsCancellationRequested)
            {
                // 公告不可用：图鉴名仍是可核对的官方名称，主流程继续。
            }
        }
        return names;
    }

    /// <summary>纯映射官方活动/挑战列表；不请求网络，便于离线回归。调用方决定数据来源与时钟。</summary>
    public static void ApplyStarRailEvents(JsonNode? data, List<ProgressStat> events, long now)
    {
        if (data?["act_list"] is JsonArray acts)
        {
            foreach (var item in acts)
            {
                if (item is not JsonObject obj)
                    continue;
                var name = Str(obj["name"]);
                if (name.Length == 0)
                    continue;
                var start = ReadLong(obj["time_info"]?["start_ts"]);
                var end = ReadLong(obj["time_info"]?["end_ts"]);
                if (end <= now)
                    continue;
                if (ReadBool(obj["all_finished"]))
                    continue;

                var type = Str(obj["act_type"]);
                var status = Str(obj["act_status"]);
                var detail = type switch
                {
                    "ActivityTypeSign" => status switch
                    {
                        "SignStatusSignedToday" => "今日已签到",
                        "SignStatusUnSignedToday" => "今日未签到",
                        "SignStatusUnclaimed" => "有待领取奖励",
                        "SignStatusFinish" => "已完成",
                        _ => "进行中",
                    },
                    "ActivityTypeDouble" => status switch
                    {
                        "DoubleRewardActStatusProgress" => "双倍进行中",
                        "DoubleRewardActStatusUnopened" => "即将开启",
                        _ => "进行中",
                    },
                    _ => start > now ? "即将开始" : "进行中",
                };

                // 签到未领奖励才是明确可领取；不把当日已签到、活动结束或积分上限解读为奖励已领。
                var (actKind, actReward, actCompleted) = type == "ActivityTypeSign"
                    ? status switch
                    {
                        "SignStatusUnclaimed" => (ProgressKind.Reward, RewardClaim.Claimable, false),
                        "SignStatusSignedToday" => (ProgressKind.Finished, RewardClaim.NotApplicable, true),
                        "SignStatusFinish" => (ProgressKind.Finished, RewardClaim.NotApplicable, true),
                        _ => (ProgressKind.Status, RewardClaim.NotApplicable, false),
                    }
                    : type == "ActivityTypeDouble"
                        ? (ProgressKind.Status, RewardClaim.NotApplicable, false)
                        : (ProgressKind.Counter, RewardClaim.NotApplicable, false);
                events.Add(new ProgressStat
                {
                    Label = name,
                    Current = actKind == ProgressKind.Counter ? ReadInt(obj["current_progress"]) : 0,
                    Max = actKind == ProgressKind.Counter ? ReadInt(obj["total_progress"]) : 0,
                    Period = "活动",
                    Kind = actKind,
                    Reward = actReward,
                    Completed = actCompleted,
                    Detail = detail,
                    NotYetOpen = (type == "ActivityTypeDouble" && status == "DoubleRewardActStatusUnopened"),
                    StartTimestamp = start,
                    EndTimestamp = end,
                    IconUrl = FindActivityImage(obj),
                    IconKey = StarRailEventIconKey(name),
                });
            }
        }

        if (data?["challenge_list"] is JsonArray challenges)
        {
            foreach (var item in challenges)
            {
                if (item is not JsonObject obj)
                    continue;
                var name = Str(obj["name_mi18n"]);
                if (name.Length == 0)
                    continue;
                var end = ReadLong(obj["time_info"]?["end_ts"]);
                if (end <= now)
                    continue;
                var status = Str(obj["status"]);
                var finished = status == "challengeStatusFinish";
                var challengeType = Str(obj["challenge_type"]);
                var challengeStart = ReadLong(obj["time_info"]?["start_ts"]);
                var challengeCurrent = ReadInt(obj["current_progress"]);
                var challengeMax = ReadInt(obj["total_progress"]);
                events.Add(new ProgressStat
                {
                    Label = name,
                    Current = challengeCurrent,
                    Max = challengeMax,
                    Period = "挑战",
                    Kind = finished ? ProgressKind.Finished
                        : challengeStart > now || status == "challengeStatusUnopened" ? ProgressKind.Status
                        : ProgressKind.Counter,
                    Completed = finished,
                    Detail = finished ? "本期已完成"
                        : challengeStart > now ? "即将开始"
                        : status == "challengeStatusUnopened" ? "尚未开启" : "进行中",
                    NotYetOpen = challengeStart > now || status == "challengeStatusUnopened",
                    StartTimestamp = challengeStart,
                    EndTimestamp = end,
                    IconUrl = FindActivityImage(obj),
                    IconKey = StarRailChallengeIconKey(challengeType, name),
                });
            }
        }

        // 星穹铁道：角色池与装备池是 act_calendar 响应中的两个独立数组。
        // equip_card_pool_list 在游戏内是「光锥」卡池，而不是武器池；类型以字段契约赋值，永不按名称判断。
        AddStarRailCardPools(data, events, now, "avatar_card_pool_list", BannerPoolType.Character, "角色卡池");
        AddStarRailCardPools(data, events, now, "equip_card_pool_list", BannerPoolType.LightCone, "光锥卡池");
    }

    private static void AddStarRailCardPools(JsonNode? data, List<ProgressStat> events, long now,
        string fieldName, BannerPoolType bannerType, string period)
    {
        if (data?[fieldName] is not JsonArray pools)
            return;
        foreach (var item in pools)
        {
            if (item is not JsonObject obj)
                continue;
            var name = Str(obj["name"]);
            if (name.Length == 0)
                name = Str(obj["name_mi18n"]);
            if (name.Length == 0)
                continue;
            var start = ReadLong(obj["time_info"]?["start_ts"]);
            var end = ReadLong(obj["time_info"]?["end_ts"]);
            // 明确已过期才跳过；接口漏给结束时间时保留为「时间待确认」，不伪造到期时间。
            if (end > 0 && end <= now)
                continue;
            var nameEntries = ReadStarRailCalendarNameEntries(obj, bannerType);
            events.Add(new ProgressStat
            {
                Label = name,
                Period = period,
                Section = ProgressSection.Banner,
                BannerType = bannerType,
                Kind = ProgressKind.Status,
                Detail = start > now ? "即将开始" : end > 0 || start > 0 ? "开放中" : "时间待确认",
                StartTimestamp = start,
                EndTimestamp = end,
                IconUrl = FindCardPoolArtwork(obj),
                // 官方日历的 avatar_list / equip_list 条目带 item_name（genshin.py EventWarpCharacter / EventWarpLightCone 字段契约）。
                // 角色池随后由官方 wiki 详情再次核对并补无星标原画；光锥池直接用这里的正式名称。
                FeaturedNames = nameEntries.Select(e => e.Name).Distinct(StringComparer.Ordinal).ToList(),
                FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(nameEntries),
            });
        }
    }

    /// <summary>官方日历 item_name 给全名，rarity 给显式数值（genshin.py 的 EventWarpCharacter / EventWarpLightCone.rarity）。</summary>
    private static List<(string Name, int Rarity, BannerPoolType ItemType)> ReadStarRailCalendarNameEntries(JsonObject obj, BannerPoolType bannerType)
    {
        var entries = new List<(string Name, int Rarity, BannerPoolType ItemType)>();
        var listField = bannerType == BannerPoolType.LightCone ? "equip_list" : bannerType == BannerPoolType.Character ? "avatar_list" : string.Empty;
        if (listField.Length == 0 || obj[listField] is not JsonArray items) return entries;
        foreach (var node in items)
        {
            if (node is not JsonObject item) continue;
            var name = Str(item["item_name"]).Trim();
            if (name.Length == 0) continue;
            // 不用 Clamp：越界值应保持越界并由分组层拒绝，不能悄悄当五星。
            var rawRarity = ReadLong(item["rarity"]);
            var rarity = rawRarity is >= int.MinValue and <= int.MaxValue ? (int)rawRarity : 0;
            entries.Add((name, rarity, bannerType));
        }
        return entries;
    }

    private static string StarRailEventIconKey(string name)
    {
        if (name.Contains("模拟宇宙", StringComparison.Ordinal))
            return "hsr_simulated";
        if (name.Contains("差分宇宙", StringComparison.Ordinal))
            return "hsr_divergent";
        return StarRailChallengeIconKey(string.Empty, name);
    }

    private static string StarRailChallengeIconKey(string challengeType, string name)
    {
        if (challengeType == "ChallengeTypeChasm" || name.Contains("混沌回忆", StringComparison.Ordinal))
            return "hsr_moc";
        if (challengeType == "ChallengeTypeStory" || name.Contains("虚构叙事", StringComparison.Ordinal))
            return "hsr_pf";
        if (challengeType == "ChallengeTypeBoss" || name.Contains("末日幻影", StringComparison.Ordinal))
            return "hsr_apc";
        if (challengeType == "ChallengeTypePeak" || name.Contains("异相仲裁", StringComparison.Ordinal))
            return "hsr_peak";
        return string.Empty;
    }

    private static string GenshinFixedActivityIconKey(string name)
    {
        if (name.Contains("深境螺旋", StringComparison.Ordinal) || name.Contains("渊月螺旋", StringComparison.Ordinal))
            return "gi_abyss";
        if (name.Contains("幻想真境剧诗", StringComparison.Ordinal) || name.Contains("真境剧诗", StringComparison.Ordinal))
            return "gi_rolecombat";
        return string.Empty;
    }

    private async Task<List<ProgressStat>> QueryZzzEventsAsync(
        RoleInfo role, string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var events = new List<ProgressStat>();
        var query = $"region={Uri.EscapeDataString(role.Region)}&uid={Uri.EscapeDataString(role.Uid)}";
        var response = await RecordGetAsync(
            "/event/game_record_zzz/api/zzz/activity_calendar", query, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (response.RetCode != 0)
        {
            await EnrichOfficialBannerArtworkAsync("zzz", events, cancellationToken).ConfigureAwait(false);
            return events;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (response.Json?["data"]?["activity_list"] is not JsonArray list)
            return events;
        foreach (var item in list)
        {
            if (item is not JsonObject obj)
                continue;
            var name = Str(obj["name"]);
            if (name.Length == 0)
                continue;
            var state = Str(obj["state"]);
            var start = ReadLong(obj["start_ts"]);
            var end = ReadLong(obj["end_ts"]);
            if (end <= now || state == "STATE_COMPLETED")
                continue;

            var max = ReadInt(obj["monochrome_cnt"]);
            var got = ReadInt(obj["monochrome_got_cnt"]);
            events.Add(new ProgressStat
            {
                Label = name,
                Current = got,
                Max = max,
                Period = "活动",
                // 已获得/可获得的菲林数量是奖励货币计数，不是玩家目标完成度，更不代表已领取到账。
                Kind = ProgressKind.Counter,
                Completed = false,
                Detail = start > now ? "即将开始"
                    : max > 0 ? (got > 0 ? $"已获得 {got}/{max} 菲林" : $"可得 {max} 菲林") : "进行中",
                StartTimestamp = start,
                EndTimestamp = end,
                IconUrl = FindActivityImage(obj),
            });
        }

        await EnrichOfficialBannerArtworkAsync("zzz", events, cancellationToken).ConfigureAwait(false);
        return events;
    }

    /// <summary>读取可空整数：字段缺失、null、非数字或不安全浮点值返回 null，不能用 0 冒充真实值。</summary>
    private static long? ReadLongOrNull(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        try
        {
            if (value.TryGetValue<long>(out var l))
                return l;
            if (value.TryGetValue<int>(out var i))
                return i;
            if (value.TryGetValue<double>(out var d))
                return double.IsFinite(d) && d >= long.MinValue && d <= long.MaxValue ? (long)d : null;
            if (value.TryGetValue<string>(out var s) && long.TryParse(s.Trim(), out var parsed))
                return parsed;
        }
        catch
        {
            // 形状不合约时按“不可用”处理。
        }
        return null;
    }

    /// <summary>悬赏计数必须是可完整表示的整数；缺失、分数和越界返回 null，不截断成原始值。</summary>
    private static long? ReadIntegralNumberOrNull(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        try
        {
            if (value.TryGetValue<long>(out var l))
                return l;
            if (value.TryGetValue<int>(out var i))
                return i;
            if (value.TryGetValue<double>(out var d))
                return double.IsFinite(d) && d >= int.MinValue && d <= int.MaxValue && Math.Truncate(d) == d ? (long)d : null;
            if (value.TryGetValue<string>(out var s) && long.TryParse(s.Trim(), out var parsed))
                return parsed;
        }
        catch
        {
            // 形状不合约时按“不可用”处理。
        }
        return null;
    }

    private static bool? ReadBoolOrNull(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        try
        {
            if (value.TryGetValue<bool>(out var b))
                return b;
            if (value.TryGetValue<string>(out var s) && bool.TryParse(s.Trim(), out var parsed))
                return parsed;
        }
        catch
        {
            // 非布尔值按未知处理。
        }
        return null;
    }

    private static long ReadLong(JsonNode? node)
    {
        if (node == null)
            return 0;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<long>(out var l))
                    return l;
                if (value.TryGetValue<int>(out var i))
                    return i;
                if (value.TryGetValue<double>(out var d))
                    return (long)d;
                if (value.TryGetValue<string>(out var s) && long.TryParse(s, out var parsed))
                    return parsed;
            }
        }
        catch
        {
            // 忽略无法解析的时间戳
        }

        return 0;
    }

    private static double ReadDouble(JsonNode? node)
    {
        if (node == null)
            return -1;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<double>(out var d))
                    return d;
                if (value.TryGetValue<int>(out var i))
                    return i;
                if (value.TryGetValue<string>(out var s) && double.TryParse(s, out var parsed))
                    return parsed;
            }
        }
        catch
        {
            // 忽略无法解析的数值
        }

        return -1;
    }

    private static int ReadNestedInt(JsonNode? node, string key)
        => ReadNestedIntOrNull(node, key) ?? 0;

    private static int? ReadNestedIntOrNull(JsonNode? node, string key)
        => ReadIntOrNull(node?[key] ?? node?["progress"]?[key]);

    private static int? ReadIntOrNull(JsonNode? node)
    {
        if (node == null)
            return null;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<int>(out var i))
                    return i;
                if (value.TryGetValue<long>(out var l))
                    return (int)l;
                if (value.TryGetValue<double>(out var d))
                    return (int)d;
                if (value.TryGetValue<string>(out var s) && int.TryParse(s, out var parsed))
                    return parsed;
            }
        }
        catch
        {
            // 忽略无法解析的数字
        }

        return null;
    }

    /// <summary>查询当日游戏签到奖励：awards 数组按本月日期排列（下标 = 日期 - 1）。</summary>
    private async Task<string> TodayGameRewardAsync(
        GameDef game, int index, string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        if (index < 0)
            return string.Empty;
        try
        {
            var home = await LunaAsync(
                HttpMethod.Get, game, "home", $"lang=zh-cn&act_id={game.ActId}", null,
                cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
            if (home.RetCode != 0)
                return string.Empty;
            if (home.Json?["data"]?["awards"] is JsonArray awards && index < awards.Count)
            {
                var item = awards[index];
                return FormatReward(Str(item?["name"]), ReadInt(item?["cnt"]));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 奖励明细查询失败不影响签到结果
        }

        return string.Empty;
    }

    private CheckinOutcome Outcome(AccountRecord account, string step, string game, string role,
        bool success, bool already, string message, string rewards = "", string progress = "",
        bool needsVerification = false, bool rewardIsCalendar = false, RefreshFailureKind failureKind = RefreshFailureKind.None) => new()
    {
        AccountId = account.Id,
        Community = Community,
        AccountName = account.DisplayName,
        Step = step,
        Game = game,
        Role = role,
        Success = success,
        AlreadySigned = already,
        RequiresVerification = !success && (needsVerification || failureKind == RefreshFailureKind.PlatformVerificationOrRateLimit),
        UpstreamVerificationBlocked = !success && message.StartsWith("未完成 · 未自动尝试：", StringComparison.Ordinal),
        FailureKind = success ? RefreshFailureKind.None : failureKind != RefreshFailureKind.None ? failureKind : RefreshHealthLedger.ClassifyMessage(message),
        Message = message,
        Rewards = rewards,
        RewardIsCalendar = rewardIsCalendar,
        Progress = progress,
    };

    // ---------------- 内部 ----------------

    private async Task<(int retcode, string message, List<GameRole> roles)> GetRolesAsync(
        string cookie, string? gameBiz, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var headers = GameHeaders(cookie, string.Empty, deviceId, deviceFp);
        var url = "/binding/api/getUserGameRolesByCookie";
        if (!string.IsNullOrEmpty(gameBiz))
            url += $"?game_biz={gameBiz}";

        var response = await WithHostFailoverAsync(
            TakumiHosts, host => HttpUtil.GetAsync(host + url, headers, cancellationToken));
        var roles = new List<GameRole>();
        if (response.RetCode != 0)
            return (response.RetCode, response.Message, roles);

        var list = response.Json?["data"]?["list"] as JsonArray;
        if (list != null)
        {
            foreach (var node in list)
            {
                if (node == null)
                    continue;

                var nested = node["list"] as JsonArray;
                if (nested != null)
                {
                    foreach (var sub in nested)
                        AddRole(sub, roles);
                }
                else
                {
                    AddRole(node, roles);
                }
            }
        }

        return (0, response.Message, roles);
    }

    private static void AddRole(JsonNode? node, List<GameRole> roles)
    {
        if (node == null)
            return;
        var biz = Str(node["game_biz"]);
        var uid = Str(node["game_uid"]);
        if (string.IsNullOrEmpty(uid))
            uid = Str(node["uid"]);
        if (string.IsNullOrEmpty(biz) && string.IsNullOrEmpty(uid))
            return;
        var role = new GameRole(
            biz,
            GameNameOf(biz),
            uid,
            Str(node["region"]),
            Str(node["nickname"]),
            ReadInt(node["level"]));
        if (!roles.Any(r => r.GameBiz == role.GameBiz && r.Uid == role.Uid))
            roles.Add(role);
    }

    private static string GameNameOf(string gameBiz) => gameBiz switch
    {
        "hk4e_cn" => "原神",
        "hkrpg_cn" => "崩坏：星穹铁道",
        "nap_cn" => "绝区零",
        "bh3_cn" => "崩坏3",
        "nxx_cn" => "未定事件簿",
        "bh2_cn" => "崩坏学园2",
        "hyg_cn" => "星布谷地",
        _ => string.IsNullOrEmpty(gameBiz) ? "未知游戏" : gameBiz,
    };

    private Dictionary<string, string> GameHeaders(string cookie, string signGame, string deviceId, string deviceFp)
    {
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Accept-Language"] = "zh-CN,en-US;q=0.8",
            ["DS"] = WebDs(CheckinGameSalt),
            ["Origin"] = "https://webstatic.mihoyo.com",
            ["Referer"] = "https://act.mihoyo.com/",
            ["User-Agent"] = CheckinGameUserAgent,
            ["Cookie"] = cookie,
            ["x-rpc-app_version"] = CheckinProfileVersion,
            ["x-rpc-client_type"] = "5",
            ["x-rpc-channel"] = "miyousheluodi",
            ["x-rpc-device_id"] = deviceId,
            ["X-Requested-With"] = "com.mihoyo.hyperion",
        };
        // 公开参考客户端的游戏福利请求只带稳定 device_id；只有调用方确有匹配来源的指纹时才附加，不能把 iOS 指纹塞进 Android 头。
        if (!string.IsNullOrEmpty(deviceFp))
            headers["x-rpc-device_fp"] = deviceFp;
        if (!string.IsNullOrEmpty(signGame))
            headers["x-rpc-signgame"] = signGame;
        return headers;
    }

    private Dictionary<string, string> BbsHeaders(string cookie, string body, string deviceId, string deviceFp)
    {
        // 与 Womsxd/MihoyoBBSTools 当前客户端一致的社区 App 画像：2.117.0 + okhttp + client_type=2。
        // signIn 的 DS 必须用 X6 规则对实际发送的紧凑 JSON 重新计算；不能混用登录页 UA、旧版本与 X6 盐。
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Accept-Language"] = "zh-CN,en-US;q=0.8",
            ["Content-Type"] = "application/json; charset=UTF-8",
            ["DS"] = Ds2(BbsSalt, body, string.Empty),
            ["Cookie"] = cookie,
            ["Origin"] = "https://webstatic.mihoyo.com",
            ["Referer"] = "https://app.mihoyo.com",
            ["User-Agent"] = CheckinBbsUserAgent,
            ["x-rpc-app_version"] = CheckinProfileVersion,
            ["x-rpc-client_type"] = "2",
            ["x-rpc-device_id"] = deviceId,
            ["x-rpc-sys_version"] = "12",
            ["x-rpc-channel"] = "miyousheluodi",
            ["x-rpc-h265_supported"] = "1",
            ["x-rpc-verify_key"] = AppId,
            ["x-rpc-csm_source"] = "discussion",
        };
        if (!string.IsNullOrEmpty(deviceFp))
            headers["x-rpc-device_fp"] = deviceFp;
        return headers;
    }

    private Dictionary<string, string> QrHeaders(string deviceId, string deviceFp, string body)
    {
        return new Dictionary<string, string>
        {
            ["Accept"] = "*/*",
            ["Accept-Language"] = "zh-CN,zh;q=0.9",
            ["Content-Type"] = "application/json; charset=UTF-8",
            ["User-Agent"] = QrUserAgent,
            ["x-rpc-client_type"] = "3",
            ["x-rpc-app_version"] = QrVersion,
            ["x-rpc-app_id"] = AppId,
            ["x-rpc-sdk_version"] = QrVersion,
            ["x-rpc-game_biz"] = "bbs_cn",
            ["x-rpc-device_id"] = deviceId,
            ["x-rpc-device_fp"] = deviceFp,
            ["x-rpc-device_model"] = "Mi 14",
            ["x-rpc-device_name"] = "Mihoyo Capture",
            ["x-rpc-account_version"] = QrVersion,
            ["DS"] = PassportDs(PassportSalt, string.Empty, body),
        };
    }

    private async Task<(bool ok, bool already, string message, string rewards, bool needsVerification)> BbsSignAsync(
        string cookie, string gids, string stoken, string deviceId, string deviceFp,
        bool anyBoardSucceeded, CancellationToken cancellationToken)
    {
        await SignWriteSpacingAsync(cancellationToken).ConfigureAwait(false);
        object gidValue = int.TryParse(gids, out var gidNumber) ? gidNumber : gids;
        var body = JsonSerializer.Serialize(new { gids = gidValue });
        var headers = BbsHeaders(cookie, body, deviceId, deviceFp);
        var response = await HttpUtil.PostJsonAsync($"{BbsBase}/apihub/app/api/signIn", body, headers, cancellationToken);

        var code = response.RetCode;
        var msg = response.Message;
        if (code == 0)
        {
            var reward = ReadReward(response.Json?["data"]);
            return (true, false, "社区签到成功", reward, false);
        }
        if (code == 1008 || code == -5003 || LooksAlreadySigned(msg))
            return (true, true, "服务端确认今日已签到", string.Empty, false);
        if (IsAuthError(code))
        {
            // 只按本次真实返回码报告本版块未完成，不推断其它版块，也不把鉴权失败一律归因于缺少 stoken。
            var detail = string.IsNullOrEmpty(msg) ? $"retcode {code}" : $"{msg}（retcode {code}）";
            if (string.IsNullOrEmpty(stoken))
                return (false, false, $"未完成 · 本版块社区签到未完成：{detail}；可重新登录获取完整社区凭据后再试", string.Empty, false);
            if (anyBoardSucceeded)
                return (false, false, $"未完成 · 本版块社区签到未完成：{detail}；此前已成功/已签到的版块仍有效", string.Empty, false);
            return (false, false, $"未完成 · 本版块社区签到未完成：{detail}；可稍后重试", string.Empty, false);
        }
        // 不只检查两个验证码常量：HTTP 403/429、访问过频与请求头被拒同样必须熔断，不能把后续版块继续提交一遍。
        var riskKind = RefreshHealthLedger.ClassifyMessage($"{msg} retcode {code} http {(int)response.StatusCode}");
        if (code is 1034 or 10035 || riskKind == RefreshFailureKind.PlatformVerificationOrRateLimit)
        {
            var profileRejected = code == -10001;
            var reason = profileRejected
                ? $"客户端请求未被接受（retcode {code}），可能需更新版本"
                : code is 1034 or 10035
                    ? $"需要安全验证（retcode {code}）"
                    : $"请求受限或过于频繁（retcode {code}）";
            return (false, false, $"未完成 · {reason}。已停止后续自动请求，请按米游社官方提示处理后再手动重试。", string.Empty, true);
        }
        return (false, false, $"未完成 · 社区签到失败：{(string.IsNullOrEmpty(msg) ? $"HTTP {response.StatusCode}" : msg)}（{code}）", string.Empty, false);
    }

    private static string BuildBbsCookie(AccountRecord account, string cookie)
    {
        var dict = ParseCookie(cookie);
        var stoken = Pick(dict, "stoken_v2", "stoken");
        if (string.IsNullOrEmpty(stoken))
            stoken = account.Secret("stoken");
        if (!string.IsNullOrEmpty(stoken))
            dict["stoken"] = stoken;

        var ltoken = Pick(dict, "ltoken_v2", "ltoken");
        if (string.IsNullOrEmpty(ltoken))
            ltoken = account.Secret("ltoken_v2");
        if (!string.IsNullOrEmpty(ltoken))
            dict["ltoken_v2"] = ltoken;

        var mid = Pick(dict, "mid_v2", "ltmid_v2", "account_mid_v2", "mid");
        if (string.IsNullOrEmpty(mid))
            mid = account.Secret("mid");
        if (!string.IsNullOrEmpty(mid))
            dict["mid"] = mid;

        var uid = Pick(dict, "stuid_v2", "stuid", "ltuid_v2", "ltuid", "account_id_v2", "account_id", "login_uid");
        if (string.IsNullOrEmpty(uid))
            uid = account.Secret("uid");
        if (!string.IsNullOrEmpty(uid))
            dict["uid"] = uid;

        return BuildCookie(dict);
    }

    private async Task<int?> ReadBbsPointsAsync(
        string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        await SignWriteSpacingAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var headers = new Dictionary<string, string>
            {
                ["Accept"] = "application/json, text/plain, */*",
                ["Accept-Language"] = "zh-CN,en-US;q=0.8",
                ["Origin"] = "https://webstatic.mihoyo.com",
                ["Referer"] = "https://webstatic.mihoyo.com",
                ["User-Agent"] = CheckinGameUserAgent,
                ["Cookie"] = cookie,
                ["X-Requested-With"] = "com.mihoyo.hyperion",
            };
            var response = await HttpUtil.GetAsync(
                $"{BbsBase}/apihub/wapi/getUserMissionsState?point_sn=myb", headers, cancellationToken);
            if (response.RetCode != 0)
                return null;
            var node = response.Json?["data"]?["already_received_points"];
            return node == null ? null : ReadInt(node);
        }
        catch
        {
            return null;
        }
    }

    private async Task<ApiResponse> LunaAsync(
        HttpMethod method, GameDef game, string verb, string query, object? body,
        string cookie, string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        await SignWriteSpacingAsync(cancellationToken).ConfigureAwait(false);
        var jsonBody = body == null ? null : HttpUtil.CompactJson(body);
        var headers = GameHeaders(cookie, game.SignGame, deviceId, deviceFp);
        var path = $"/event/{game.Path}/{verb}";
        if (!string.IsNullOrEmpty(query))
            path += "?" + query;

        var response = await SendGameAsync(method, TakumiHosts, path, jsonBody, headers, cancellationToken);

        // 绝区零历史上同时存在 api-takumi lunazzz 与 act-nap-api luna/zzz 两套入口，前者异常时只对只读查询回退。
        // 写请求绝不因 404、空 retcode 或网络异常换域名重发：第一次请求可能已在服务端生效，重发就是重复签到。
        if (method == HttpMethod.Get && game.Biz == "nap_cn" && (response.StatusCode == 404 ||
            (response.RetCode == -1 && string.IsNullOrEmpty(response.Message))))
        {
            await SignWriteSpacingAsync(cancellationToken).ConfigureAwait(false);
            var legacyHeaders = GameHeaders(cookie, game.SignGame, deviceId, deviceFp);
            var legacyPath = $"/event/luna/zzz/{verb}";
            if (!string.IsNullOrEmpty(query))
                legacyPath += "?" + query;
            response = await SendGameAsync(
                HttpMethod.Get, new[] { "https://act-nap-api.mihoyo.com" }, legacyPath, null, legacyHeaders, cancellationToken);
        }

        return response;
    }

    private static Task<ApiResponse> SendGameAsync(
        HttpMethod method, string[] hosts, string path, string? jsonBody,
        Dictionary<string, string> headers, CancellationToken cancellationToken)
        // GET 无副作用，网络失败时可换镜像主机；POST 只发送一次，超时或断连后状态未知也必须停止，不能自动换主机重放。
        => method == HttpMethod.Get
            ? WithHostFailoverAsync(hosts, host => HttpUtil.GetAsync(host + path, headers, cancellationToken))
            : HttpUtil.PostJsonAsync(hosts[0] + path, jsonBody ?? "{}", headers, cancellationToken);

    private static string WebDs(string salt)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomString(6);
        var hash = Crypto.Md5Hex($"salt={salt}&t={t}&r={r}");
        return $"{t},{r},{hash}";
    }

    private static string Ds2(string salt, string body, string query)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = Random.Shared.Next(100001, 200001);
        var hash = Crypto.Md5Hex($"salt={salt}&t={t}&r={r}&b={body}&q={query}");
        return $"{t},{r},{hash}";
    }

    private static string PassportDs(string salt, string query, string body)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = Random.Shared.Next(100000, 200001);
        var hash = Crypto.Md5Hex($"salt={salt}&t={t}&r={r}&b={body}&q={query}");
        return $"{t},{r},{hash}";
    }

    // Passport 的 V2 换票接口用 6 位字母数字随机串作 nonce。
    private static string PassportExchangeDs(string body)
    {
        var t = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var r = RandomString(6);
        var hash = Crypto.Md5Hex($"salt={PassportExchangeSalt}&t={t}&r={r}&b={body}&q=");
        return $"{t},{r},{hash}";
    }

    private static string RandomString(int length)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        var buffer = new char[length];
        for (var i = 0; i < length; i++)
            buffer[i] = chars[Random.Shared.Next(chars.Length)];
        return new string(buffer);
    }

    private static string NewDeviceFp()
    {
        var hex = Convert.ToHexString(RandomNumberGenerator.GetBytes(7)).ToLowerInvariant();
        return hex[..13];
    }

    private string EnsureDeviceId(AccountRecord account)
    {
        var deviceId = account.MetaValue("deviceId");
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            deviceId = _deviceIdProvider();
            if (string.IsNullOrWhiteSpace(deviceId))
                deviceId = Guid.NewGuid().ToString();
            account.Meta["deviceId"] = deviceId;
        }

        return deviceId;
    }

    private static string EnsureDeviceFp(AccountRecord account)
    {
        var fp = account.MetaValue("deviceFp");
        if (string.IsNullOrWhiteSpace(fp))
        {
            fp = NewDeviceFp();
            account.Meta["deviceFp"] = fp;
        }

        return fp;
    }

    /// <summary>
    /// 账号的权威设备指纹只解析一次，之后校验、签到、便笺、战绩、Cookie 换取全部复用同一值：
    /// 已有指纹（无论历史本地生成还是服务端下发）原样沿用，绝不因场景切换而覆盖或轮换；
    /// 只有全新账号尚无指纹时才向官方指纹接口申请一次，失败才本地生成。这样避免旧版在便笺路径
    /// 把本地指纹替换成服务端指纹，导致同一账号前后的 device_fp 不一致。
    /// 设备指纹来源仅记录在 Meta["deviceFpServer"]，便于审计，不参与选择逻辑。
    /// </summary>
    private async Task<string> EnsureServerDeviceFpAsync(
        AccountRecord account, string deviceId, CancellationToken cancellationToken)
    {
        var existing = account.MetaValue("deviceFp");
        if (!string.IsNullOrWhiteSpace(existing))
            return existing;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            var upperDevice = deviceId.ToUpperInvariant();
            var ext = "{\"proxyStatus\":\"0\",\"accelerometer\":\"-0.159515x-0.830887x-0.682495\",\"ramCapacity\":\"3746\",\"IDFV\":\""
                      + upperDevice
                      + "\",\"gyroscope\":\"-0.191951x-0.112927x0.632637\",\"isJailBreak\":\"0\",\"model\":\"iPhone12,5\",\"ramRemain\":\"115\",\"chargeStatus\":\"1\",\"networkType\":\"WIFI\",\"vendor\":\"--\",\"osVersion\":\"17.0.2\",\"batteryStatus\":\"50\",\"screenSize\":\"414x896\",\"cpuCores\":\"6\",\"appMemory\":\"55\",\"romCapacity\":\"488153\",\"romRemain\":\"157348\",\"cpuType\":\"CPU_TYPE_ARM64\",\"magnetometer\":\"-84.426331x-89.708435x-37.117889\"}";
            var body = "{\"seed_id\":" + JsonSerializer.Serialize(Guid.NewGuid().ToString())
                       + ",\"device_id\":" + JsonSerializer.Serialize(upperDevice)
                       + ",\"platform\":\"1\",\"seed_time\":"
                       + JsonSerializer.Serialize(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString())
                       + ",\"ext_fields\":" + JsonSerializer.Serialize(ext)
                       + ",\"app_name\":\"bbs_cn\",\"device_fp\":\"38d7ee834d1e9\"}";
            var headers = new Dictionary<string, string>
            {
                ["User-Agent"] = "okhttp/4.9.3",
                ["Accept"] = "application/json",
            };
            var response = await HttpUtil.PostJsonAsync(DeviceFpApi, body, headers, timeout.Token).ConfigureAwait(false);
            var serverFp = Str(response.Json?["data"]?["device_fp"]);
            if (serverFp.Length > 0)
            {
                account.Meta["deviceFp"] = serverFp;
                account.Meta["deviceFpServer"] = "1";
                return serverFp;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 取不到服务端指纹时继续用账号已有指纹，不阻断便笺
        }

        return EnsureDeviceFp(account);
    }

    private async Task EnsureCookieAsync(AccountRecord account, CancellationToken cancellationToken, bool force = false)
    {
        var cookie = account.Secret("cookie");
        var deviceId = EnsureDeviceId(account);
        if (string.IsNullOrEmpty(cookie))
            return;

        var dict = ParseCookie(cookie);
        var cookieToken = Pick(dict, "cookie_token_v2", "cookie_token");
        var ltoken = Pick(dict, "ltoken_v2", "ltoken");
        var stoken = Pick(dict, "stoken_v2", "stoken");
        if (string.IsNullOrEmpty(stoken) || (!force && !string.IsNullOrEmpty(cookieToken) && !string.IsNullOrEmpty(ltoken)))
            return;

        var deviceFp = await EnsureServerDeviceFpAsync(account, deviceId, cancellationToken).ConfigureAwait(false);

        var candidates = new List<string>();
        foreach (var value in new[]
                 {
                     Pick(dict, "stuid_v2", "stuid", "ltuid_v2", "ltuid", "account_id_v2", "account_id", "login_uid"),
                     Pick(dict, "mid_v2", "ltmid_v2", "account_mid_v2", "mid"),
                 })
        {
            if (!string.IsNullOrWhiteSpace(value) && !candidates.Contains(value))
                candidates.Add(value);
        }

        var mid = Pick(dict, "mid_v2", "ltmid_v2", "account_mid_v2", "mid");
        var derived = await DeriveCookieByStokenAsync(deviceId, deviceFp, stoken, mid, candidates, cancellationToken);
        if (!derived.ok)
            return;

        if (!string.IsNullOrEmpty(derived.cookieToken))
        {
            dict["cookie_token"] = derived.cookieToken;
            account.Secrets["cookie_token"] = derived.cookieToken;
        }

        if (!string.IsNullOrEmpty(derived.ltoken))
        {
            dict["ltoken_v2"] = derived.ltoken;
            account.Secrets["ltoken_v2"] = derived.ltoken;
        }

        if (!string.IsNullOrEmpty(derived.uid))
            dict["uid"] = derived.uid;
        var newCookie = BuildCookie(dict);
        account.Secrets["cookie"] = newCookie;
        if (!string.IsNullOrEmpty(stoken))
            account.Secrets["stoken"] = stoken;
        if (!string.IsNullOrEmpty(derived.uid))
            account.Secrets["uid"] = derived.uid;
    }

    /// <summary>星铁官方跃迁统计：只复用/补齐现有登录态，不发起账号登录；返回 Cookie 只在内存使用。</summary>
    public async Task<string> EnsureHsrWarpCookieAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        await EnsureCookieAsync(account, cancellationToken).ConfigureAwait(false);
        return account.Secret("cookie");
    }

    /// <summary>
    /// 星铁官方跃迁统计：仅当统计授权明确返回登录失效时调用，用已保存 stoken 续期一次 Cookie（不是重新登录账号）。
    /// 没有 stoken 或续期未产生新 Cookie 时返回空串，由调用方停止并请用户之后手动登录一次。
    /// </summary>
    public async Task<string> RefreshHsrWarpCookieAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(account.Secret("stoken"))) return string.Empty;
        var before = account.Secret("cookie");
        await EnsureCookieAsync(account, cancellationToken, force: true).ConfigureAwait(false);
        var after = account.Secret("cookie");
        return after.Length > 0 && after != before ? after : string.Empty;
    }

    private async Task<(bool ok, string cookieToken, string ltoken, string uid, string error)> DeriveCookieByStokenAsync(
        string deviceId, string deviceFp, string stoken, string mid, IReadOnlyList<string> candidates,
        CancellationToken cancellationToken)
    {
        if (candidates.Count == 0 && string.IsNullOrEmpty(mid))
            return (false, string.Empty, string.Empty, string.Empty, "无法获取账号 UID，换取 cookie_token 失败");

        var cookieExchange = await ExchangeTokenBySTokenAsync(
            deviceId, deviceFp, stoken, mid, 4, "cookie_token", candidates, cancellationToken).ConfigureAwait(false);
        if (!cookieExchange.ok)
            return (false, string.Empty, string.Empty, string.Empty, $"换取 cookie_token 失败：{cookieExchange.error}");

        // 参考 TeyvatGuide useLoginFlow.tryGetTokens：验证码登录后还需用 SToken 换 ltoken_v2，
        // 社区签到（bbs signIn）和部分社区接口依赖 ltoken_v2，缺失会返回鉴权失败。
        var ltokenExchange = await ExchangeTokenBySTokenAsync(
            deviceId, deviceFp, stoken, mid, 2, "ltoken", candidates, cancellationToken).ConfigureAwait(false);

        return (true, cookieExchange.token, ltokenExchange.ok ? ltokenExchange.token : string.Empty,
            cookieExchange.uid.Length > 0 ? cookieExchange.uid : ltokenExchange.uid, string.Empty);
    }

    private async Task<(bool ok, string token, string uid, string error)> ExchangeTokenBySTokenAsync(
        string deviceId, string deviceFp, string stoken, string mid, int dstTokenType, string tokenName,
        IReadOnlyList<string> candidates, CancellationToken cancellationToken)
    {
        var lastError = "未知错误";

        // 新版 App 登录态是 v2_ 开头的 stoken，需走 App 换票接口，并带上 mid。
        if (!string.IsNullOrEmpty(mid))
        {
            var body = JsonSerializer.Serialize(new
            {
                dst_token_type = dstTokenType,
                src_token = new { token = stoken, token_type = 1 },
                mid,
            });
            var headers = new Dictionary<string, string>
            {
                ["Accept"] = "application/json",
                ["Content-Type"] = "application/json",
                ["User-Agent"] = LoginUserAgent,
                ["x-rpc-app_id"] = AppId,
                ["x-rpc-client_type"] = "2",
                ["x-rpc-app_version"] = ExchangeAppVersion,
                ["x-rpc-game_biz"] = "bbs_cn",
                ["x-rpc-sys_version"] = "12",
                ["x-rpc-sdk_version"] = ExchangeSdkVersion,
                ["x-rpc-account_version"] = ExchangeSdkVersion,
                ["x-rpc-lifecycle_id"] = Guid.NewGuid().ToString(),
                ["x-rpc-device_id"] = deviceId,
                ["x-rpc-device_name"] = "Xiaomi MI 6",
                ["x-rpc-device_model"] = "Mi 6",
                ["x-rpc-device_fp"] = deviceFp,
                ["DS"] = PassportExchangeDs(body),
            };

            try
            {
                var response = await WithHostFailoverAsync(PassportHosts, host => HttpUtil.PostJsonAsync(
                    $"{host}/account/ma-cn-session/app/exchange", body, headers, cancellationToken));
                if (response.RetCode == 0)
                {
                    var token = Str(response.Json?["data"]?["token"]?["token"]);
                    if (!string.IsNullOrEmpty(token))
                    {
                        var exchangeUid = Str(response.Json?["data"]?["user_info"]?["aid"]);
                        if (string.IsNullOrEmpty(exchangeUid))
                            exchangeUid = Str(response.Json?["data"]?["user_info"]?["account_id"]);
                        return (true, token, exchangeUid, string.Empty);
                    }

                    lastError = $"接口未返回 {tokenName}";
                }
                else
                {
                    lastError = Describe(response);
                }
            }
            catch (HttpRequestException ex)
            {
                lastError = ex.Message;
            }
        }

        if (dstTokenType == 4)
        {
            // 回退：旧版换票接口（不签名，仅 Cookie 携带 stoken / stuid / mid）。
            foreach (var candidate in candidates)
            {
                var cookieParts = $"stoken={stoken}; stuid={candidate}";
                if (!string.IsNullOrEmpty(mid))
                    cookieParts += $"; mid={mid}";
                var headers = new Dictionary<string, string>
                {
                    ["Cookie"] = cookieParts,
                    ["User-Agent"] = MobileUserAgent,
                    ["x-rpc-app_version"] = BbsVersion,
                    ["x-rpc-client_type"] = "5",
                    ["x-rpc-device_id"] = deviceId,
                    ["x-rpc-device_fp"] = deviceFp,
                };

                try
                {
                    var response = await WithHostFailoverAsync(TakumiHosts, host => HttpUtil.GetAsync(
                        $"{host}/auth/api/getCookieAccountInfoBySToken", headers, cancellationToken));
                    if (response.RetCode == 0)
                    {
                        var token = Str(response.Json?["data"]?["cookie_token"]);
                        var uid = Str(response.Json?["data"]?["uid"]);
                        if (string.IsNullOrEmpty(uid))
                            uid = Str(response.Json?["data"]?["account_id"]);
                        if (!string.IsNullOrEmpty(token))
                            return (true, token, uid, string.Empty);
                    }

                    lastError = Describe(response);
                }
                catch (HttpRequestException ex)
                {
                    lastError = ex.Message;
                }
            }
        }

        return (false, string.Empty, string.Empty, $"换取 {tokenName} 失败：{lastError}");
    }

    private static async Task<ApiResponse> WithHostFailoverAsync(
        string[] hosts, Func<string, Task<ApiResponse>> send)
    {
        HttpRequestException? last = null;
        foreach (var host in hosts)
        {
            try
            {
                return await send(host);
            }
            catch (HttpRequestException ex)
            {
                last = ex;
            }
        }

        throw last ?? new HttpRequestException("网络请求失败，请检查网络连接");
    }

    private static bool LooksAlreadySigned(string message)
        => message.Contains("已签到", StringComparison.Ordinal)
           || message.Contains("已经签到", StringComparison.Ordinal)
           || message.Contains("请勿重复签到", StringComparison.Ordinal)
           || message.Contains("重复签到", StringComparison.Ordinal);

    private static bool IsAuthError(int code)
        => code is -100 or -1001 or -464 or -3235 or -10001 or 10001;

    private static string ReadReward(JsonNode? data)
    {
        if (data == null)
            return string.Empty;

        var award = data["award"];
        if (award != null)
        {
            var name = Str(award["name"]);
            var cnt = ReadInt(award["cnt"]);
            if (cnt <= 0)
                cnt = ReadInt(award["count"]);
            return FormatReward(name, cnt);
        }

        var awards = data["awards"] as JsonArray;
        if (awards != null)
        {
            var parts = new List<string>();
            foreach (var item in awards)
            {
                if (item == null)
                    continue;
                var name = Str(item["name"]);
                if (string.IsNullOrEmpty(name))
                    name = Str(item["resource"]?["name"]);
                var cnt = ReadInt(item["cnt"]);
                if (cnt <= 0)
                    cnt = ReadInt(item["count"]);
                var text = FormatReward(name, cnt);
                if (!string.IsNullOrEmpty(text))
                    parts.Add(text);
            }

            return string.Join("、", parts);
        }

        return string.Empty;
    }

    private static string FormatReward(string name, int count)
    {
        if (string.IsNullOrEmpty(name))
            return count > 0 ? $"×{count}" : string.Empty;
        return count > 0 ? $"{name} ×{count}" : name;
    }

    private static string Describe(ApiResponse response)
        => string.IsNullOrEmpty(response.Message) ? $"HTTP {response.StatusCode}" : $"{response.Message}（{response.RetCode}）";

    private static string FirstNonEmpty(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    private static string Str(JsonNode? node)
    {
        if (node == null)
            return string.Empty;
        try
        {
            return node.GetValue<string>();
        }
        catch
        {
            return node.ToString();
        }
    }

    /// <summary>读取布尔语义；明确返回 null 表示字段缺失或值无法识别，调用方不能把它当成 false（未触发）。</summary>
    private static bool? ReadOptionalBool(JsonNode? node)
    {
        if (node == null)
            return null;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<bool>(out var boolValue))
                    return boolValue;
                if (value.TryGetValue<int>(out var intValue))
                    return intValue != 0;
                if (value.TryGetValue<long>(out var longValue))
                    return longValue != 0;
                if (value.TryGetValue<double>(out var doubleValue))
                    return Math.Abs(doubleValue) > double.Epsilon;
                if (value.TryGetValue<string>(out var textValue))
                {
                    var normalized = textValue.Trim();
                    if (normalized.Equals("true", StringComparison.OrdinalIgnoreCase) || normalized == "1") return true;
                    if (normalized.Equals("false", StringComparison.OrdinalIgnoreCase) || normalized == "0") return false;
                }
            }
        }
        catch
        {
            // 非标量或无法转换的值由调用方按未知处理。
        }
        return null;
    }

    private static bool ReadBool(JsonNode? node) => ReadOptionalBool(node) ?? false;

    private static int ReadInt(JsonNode? node)
    {
        if (node == null)
            return 0;
        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            return int.TryParse(node.ToString(), out var value) ? value : 0;
        }
    }

    private sealed record GameDef(string Name, string Biz, string ActId, string SignGame, string Path, string BbsId);

    private sealed record GameRole(
        string GameBiz, string GameName, string Uid, string Region, string Nickname, int Level);

    private sealed record QrState(string Ticket, string DeviceId, string DeviceFp);

    private sealed record QrPayload(string Stoken, string Mid, string Aid, string DeviceId, string DeviceFp);

    private sealed record SignBody(string act_id, string region, string uid);
}