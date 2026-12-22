using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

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
public sealed class MiHoYoAdapter : ICommunityAdapter, IPhoneLoginAdapter
{
    private const string BbsVersion = "2.106.2";
    private const string QrVersion = "2.90.1";
    private const string AppId = "bll8iq97cem8";
    private const string WebSalt = "G1ktdwFL4IyGkHuuWSmz0wUe9Db9scyK";
    private const string PassportSalt = "xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs";
    private const string PassportExchangeSalt = "JwYDpKvLj6MrMqqYU6jTKF17KNO2PXoS";
    private const string ExchangeAppVersion = "2.119.0";
    private const string ExchangeSdkVersion = "2.44.0";
    private const string LoginAppVersion = "2.119.0";
    private const string LoginUserAgent = "Mozilla/5.0 (Linux; Android 12) Mobile miHoYoBBS/2.119.0";
    private const string BbsSalt = "t0qEgfub6cvueAPgR5m9aQWWVciEer7v";
    private const string BbsBase = "https://bbs-api.miyoushe.com";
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
    private string? _loginDeviceId;
    private string? _loginDeviceFp;
    private string? _loginDeviceName;
    private string? _loginDeviceModel;

    public MiHoYoAdapter(Func<string> deviceIdProvider)
    {
        _deviceIdProvider = deviceIdProvider;
    }

    public Community Community => Community.MiHoYo;

    public bool SupportsQrLogin => true;

    public bool RequiresCaptcha => false;

    /// <summary>
    /// 米游社在触发风控时会在响应头返回 X-Rpc-Aigis，需要界面弹出极验组件并把验证结果 JSON 返回。
    /// 返回 null 表示用户取消验证。
    /// </summary>
    public Func<PhoneCaptchaChallenge, CancellationToken, Task<string?>>? CaptchaSolver { get; set; }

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
        var deviceFp = EnsureDeviceFp(account);

        var (retcode, message, roles) = await GetRolesAsync(account.Secret("cookie"), null, deviceId, deviceFp, cancellationToken);
        if (retcode != 0)
            return SessionCheck.Fail(IsAuthError(retcode)
                ? "登录状态已过期，需要重新登录"
                : $"登录态校验失败：{message}（{retcode}）");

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

    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var outcomes = new List<CheckinOutcome>();
        await EnsureCookieAsync(account, cancellationToken);

        var cookie = account.Secret("cookie");
        if (string.IsNullOrWhiteSpace(cookie))
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, "未找到登录凭据，请重新登录"));
            return outcomes;
        }

        var deviceId = EnsureDeviceId(account);
        var deviceFp = EnsureDeviceFp(account);

        var (retcode, message, freshRoles) = await GetRolesAsync(cookie, null, deviceId, deviceFp, cancellationToken);
        if (retcode != 0)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false,
                IsAuthError(retcode) ? "登录状态已过期，需要重新登录" : $"查询角色失败：{message}（{retcode}）"));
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
        var bbsGames = selectedGames.Where(g => !string.IsNullOrEmpty(g.BbsId)).ToList();
        if (bbsGames.Count > 0)
        {
            var bbsCookie = BuildBbsCookie(account, cookie);
            var stoken = Pick(ParseCookie(bbsCookie), "stoken_v2", "stoken");
            var pointsBefore = await ReadBbsPointsAsync(bbsCookie, deviceId, deviceFp, cancellationToken);
            var results = new List<(GameDef Game, bool Ok, bool Already, string Message, string Rewards)>();

            async Task<(bool Ok, bool Already, string Message, string Rewards)> TryBbsSignAsync(GameDef game)
            {
                try
                {
                    var anySucceeded = results.Count > 0 && results.Any(r => r.Ok);
                    return await BbsSignAsync(bbsCookie, game.BbsId, stoken, deviceId, deviceFp,
                        anySucceeded, cancellationToken);
                }
                catch (Exception ex)
                {
                    return (false, false, $"社区签到请求失败：{ex.Message}", string.Empty);
                }
            }

            // 每个已选游戏的社区版块独立签到、独立报告结果，不因某个版块的返回码推断其它版块状态。
            foreach (var game in bbsGames)
            {
                var result = await TryBbsSignAsync(game);
                results.Add((game, result.Ok, result.Already, result.Message, result.Rewards));
            }

            if (pointsBefore.HasValue && results.Any(r => r.Ok && !r.Already))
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
                        results[firstIndex] = (first.Game, first.Ok, first.Already, first.Message, rewardText);
                    }
                }
            }

            foreach (var result in results)
                outcomes.Add(Outcome(account, "社区签到", result.Game.Name, string.Empty,
                    result.Ok, result.Already, result.Message, result.Rewards));
        }

        // 第二步：游戏签到福利
        foreach (var role in selectedFresh)
        {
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
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    IsAuthError(info.RetCode)
                        ? "登录状态已过期，需要重新登录"
                        : $"查询签到状态失败：{Describe(info)}"));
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
                // 已签到：awards 下标 = 本月第 N 天 - 1（与 MihoyoBBSTools 的 sign_days - 1 一致）
                var reward = total > 0
                    ? await TodayGameRewardAsync(game, total - 1, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false)
                    : string.Empty;
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, true, true,
                    "游戏签到：今日已签到",
                    rewards: reward,
                    progress: total > 0 ? $"本月第 {total} 天" : string.Empty));
                continue;
            }

            var sign = await LunaAsync(
                HttpMethod.Post, game, "sign", string.Empty,
                new SignBody(game.ActId, role.Region, role.Uid), cookie, deviceId, deviceFp, cancellationToken);

            if (sign.RetCode == 0)
            {
                var signData = sign.Json?["data"];
                // 米游社游戏签到：retcode==0 且 data.success==1 表示触发验证码/风控（未签到成功），
                // 只有 data.success==0 才是真的签到成功（见 MihoyoBBSTools gamecheckin.py）。
                if (ReadBool(signData?["success"]))
                {
                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                        "游戏签到触发验证码/风控（success=1），今日未完成签到，请到米游社 App 手动签到"));
                }
                else
                {
                    var reward = ReadReward(signData);
                    if (reward.Length == 0 && total > 0)
                    {
                        // 新签到成功：今天对应的奖励下标 = 签到前的累计天数
                        reward = await TodayGameRewardAsync(game, total, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
                    }

                    outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, true, false,
                        "游戏签到成功",
                        rewards: reward,
                        progress: total > 0 ? $"本月第 {total + 1} 天" : string.Empty));
                }
            }
            else if (sign.RetCode == -5003 || LooksAlreadySigned(sign.Message))
            {
                var reward = total > 0
                    ? await TodayGameRewardAsync(game, total - 1, cookie, deviceId, deviceFp, cancellationToken).ConfigureAwait(false)
                    : string.Empty;
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, true, true,
                    "游戏签到：今日已签到",
                    rewards: reward,
                    progress: total > 0 ? $"本月第 {total} 天" : string.Empty));
            }
            else if (IsAuthError(sign.RetCode))
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    "登录状态已过期，需要重新登录"));
            }
            else if (sign.Json?["data"]?["gt"] != null || sign.Json?["data"]?["challenge"] != null)
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    "签到需要验证码/风控验证，暂不支持自动通过"));
            }
            else if (sign.RetCode == 1034)
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    $"触发风控限制：{Describe(sign)}"));
            }
            else
            {
                outcomes.Add(Outcome(account, "游戏签到", game.Name, role.Nickname, false, false,
                    $"签到失败：{Describe(sign)}"));
            }
        }

        return outcomes;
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
        bool success, bool already, string message, string rewards = "", string progress = "") => new()
    {
        AccountId = account.Id,
        Community = Community,
        AccountName = account.DisplayName,
        Step = step,
        Game = game,
        Role = role,
        Success = success,
        AlreadySigned = already,
        Message = message,
        Rewards = rewards,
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
            ["DS"] = WebDs(WebSalt),
            ["Origin"] = "https://act.mihoyo.com",
            ["Referer"] = "https://act.mihoyo.com/",
            ["User-Agent"] = MobileUserAgent,
            ["Cookie"] = cookie,
            ["x-rpc-app_version"] = BbsVersion,
            ["x-rpc-client_type"] = "5",
            ["x-rpc-channel"] = "miyousheluodi",
            ["x-rpc-device_id"] = deviceId,
            ["x-rpc-device_fp"] = deviceFp,
            ["X-Requested-With"] = "com.mihoyo.hyperion",
        };
        if (!string.IsNullOrEmpty(signGame))
            headers["x-rpc-signgame"] = signGame;
        return headers;
    }

    private Dictionary<string, string> BbsHeaders(string cookie, string body, string deviceId, string deviceFp)
    {
        // 与 TeyvatGuide apiHubReq.signIn 保持一致：App 2.119.0 的 UA / 版本号 + X6 盐 DS。
        return new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Accept-Language"] = "zh-CN,en-US;q=0.8",
            ["Content-Type"] = "application/json",
            ["DS"] = Ds2(BbsSalt, body, string.Empty),
            ["Cookie"] = cookie,
            ["Origin"] = "https://webstatic.mihoyo.com",
            ["Referer"] = "https://app.mihoyo.com",
            ["User-Agent"] = LoginUserAgent,
            ["x-rpc-app_version"] = LoginAppVersion,
            ["x-rpc-client_type"] = "2",
            ["x-rpc-device_id"] = deviceId,
            ["x-rpc-device_fp"] = deviceFp,
            ["x-rpc-device_model"] = "Mi 6",
            ["x-rpc-device_name"] = "Xiaomi MI 6",
            ["x-rpc-sys_version"] = "12",
            ["x-rpc-channel"] = "miyousheluodi",
            ["x-rpc-h265_supported"] = "1",
            ["x-rpc-verify_key"] = AppId,
            ["x-rpc-csm_source"] = "discussion",
            ["x-rpc-language"] = "zh-cn",
        };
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

    private async Task<(bool ok, bool already, string message, string rewards)> BbsSignAsync(
        string cookie, string gids, string stoken, string deviceId, string deviceFp,
        bool anyBoardSucceeded, CancellationToken cancellationToken)
    {
        object gidValue = int.TryParse(gids, out var gidNumber) ? gidNumber : gids;
        var body = JsonSerializer.Serialize(new { gids = gidValue });
        var headers = BbsHeaders(cookie, body, deviceId, deviceFp);
        var response = await HttpUtil.PostJsonAsync($"{BbsBase}/apihub/app/api/signIn", body, headers, cancellationToken);

        var code = response.RetCode;
        var msg = response.Message;
        if (code == 0)
        {
            var reward = ReadReward(response.Json?["data"]);
            return (true, false, "社区签到成功", reward);
        }
        if (code == 1008 || code == -5003 || LooksAlreadySigned(msg))
            return (true, true, "今日已打卡", string.Empty);
        if (IsAuthError(code))
        {
            // 只按本次真实返回码报告本版块未完成，不推断其它版块，也不把鉴权失败一律归因于缺少 stoken。
            var detail = string.IsNullOrEmpty(msg) ? $"retcode {code}" : $"{msg}（retcode {code}）";
            if (string.IsNullOrEmpty(stoken))
                return (false, false, $"本版块社区签到未完成：{detail}；可重新登录获取完整社区凭据后再试", string.Empty);
            if (anyBoardSucceeded)
                return (false, false, $"本版块社区签到未完成：{detail}；其余已完成版块与游戏签到不受影响", string.Empty);
            return (false, false, $"本版块社区签到未完成：{detail}；游戏签到不受影响", string.Empty);
        }
        if (code == 1034)
            return (false, false, $"触发风控/人机验证（1034）：{msg}，请在米游社 App 中手动完成签到或验证", string.Empty);
        return (false, false, $"社区签到失败：{(string.IsNullOrEmpty(msg) ? $"HTTP {response.StatusCode}" : msg)}（{code}）", string.Empty);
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
        try
        {
            var headers = new Dictionary<string, string>
            {
                ["Accept"] = "application/json, text/plain, */*",
                ["Accept-Language"] = "zh-CN,en-US;q=0.8",
                ["Origin"] = "https://webstatic.mihoyo.com",
                ["Referer"] = "https://webstatic.mihoyo.com",
                ["User-Agent"] = MobileUserAgent,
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
        var jsonBody = body == null ? null : HttpUtil.CompactJson(body);
        var headers = GameHeaders(cookie, game.SignGame, deviceId, deviceFp);
        var path = $"/event/{game.Path}/{verb}";
        if (!string.IsNullOrEmpty(query))
            path += "?" + query;

        var response = await SendGameAsync(method, TakumiHosts, path, jsonBody, headers, cancellationToken);

        // 绝区零历史上同时存在 api-takumi lunazzz 与 act-nap-api luna/zzz 两套入口，前者异常时回退
        if (game.Biz == "nap_cn" && (response.StatusCode == 404 ||
            (response.RetCode == -1 && string.IsNullOrEmpty(response.Message))))
        {
            var legacyHeaders = GameHeaders(cookie, game.SignGame, deviceId, deviceFp);
            var legacyPath = $"/event/luna/zzz/{verb}";
            if (!string.IsNullOrEmpty(query))
                legacyPath += "?" + query;
            response = await SendGameAsync(
                method, new[] { "https://act-nap-api.mihoyo.com" }, legacyPath, jsonBody, legacyHeaders, cancellationToken);
        }

        return response;
    }

    private static Task<ApiResponse> SendGameAsync(
        HttpMethod method, string[] hosts, string path, string? jsonBody,
        Dictionary<string, string> headers, CancellationToken cancellationToken)
        => method == HttpMethod.Get
            ? WithHostFailoverAsync(hosts, host => HttpUtil.GetAsync(host + path, headers, cancellationToken))
            : WithHostFailoverAsync(hosts, host => HttpUtil.PostJsonAsync(host + path, jsonBody ?? "{}", headers, cancellationToken));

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

    private async Task EnsureCookieAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var cookie = account.Secret("cookie");
        var deviceId = EnsureDeviceId(account);
        var deviceFp = EnsureDeviceFp(account);
        if (string.IsNullOrEmpty(cookie))
            return;

        var dict = ParseCookie(cookie);
        var cookieToken = Pick(dict, "cookie_token_v2", "cookie_token");
        var ltoken = Pick(dict, "ltoken_v2", "ltoken");
        var stoken = Pick(dict, "stoken_v2", "stoken");
        if (string.IsNullOrEmpty(stoken) || (!string.IsNullOrEmpty(cookieToken) && !string.IsNullOrEmpty(ltoken)))
            return;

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

    private static bool ReadBool(JsonNode? node)
    {
        if (node == null)
            return false;
        try
        {
            return node.GetValue<bool>();
        }
        catch
        {
            return node.ToString() is "true" or "True";
        }
    }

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
