using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 库街区（战双帕弥什 / 鸣潮）。
/// 登录：手机号 + 官方极验 v4 滑块 + 短信验证码（走网页端 H5 接口 /user/getSmsCodeForH5 + /user/sdkLoginForH5，
///       拿到的是 Web 端 token，与手机 App 的登录态互不影响，不会互相踢下线）；
///       也兼容导入 JSON {"userId","token"}、「用户ID Token」或纯 JWT。
/// 签到分两步：先做社区签到（POST /user/signIn，表单 gameId，成功返回 gainVoList / continueDays），
///       再对每个角色 POST /encourage/signIn/initSignInV2 查询 isSigIn，
///       最后 POST /encourage/signIn/v2（gameId/serverId/roleId/userId/reqMonth=MM），
///       奖励从 /encourage/signIn/queryRecordV2 当日记录读取。
/// </summary>
public sealed class KuroAdapter : ICommunityAdapter, IPhoneLoginAdapter
{
    private const string Base = "https://api.kurobbs.com";

    private const string AndroidUa = "okhttp/3.11.0";

    private const string BrowserUa =
        "Mozilla/5.0 (Linux; Android 14; wv) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Version/4.0 Chrome/126.0 Mobile Safari/537.36 " +
        "Kuro/2.2.1 KuroGameBox/2.2.1";

    /// <summary>网页端（H5）接口使用的桌面浏览器 UA。</summary>
    private const string DesktopUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";

    private const string H5Version = "3.0.1";

    /// <summary>账号 Secrets 里的登录模式标记：h5 表示网页端 token，缺省表示旧版 App token。</summary>
    private const string LoginModeKey = "loginMode";
    private const string H5LoginMode = "h5";

    private static readonly (string GameId, string Name)[] Games =
    {
        ("2", "战双帕弥什"),
        ("3", "鸣潮"),
    };

    public Community Community => Community.Kuro;

    public bool SupportsQrLogin => false;

    public bool RequiresCaptcha => true;

    public string ImportHint =>
        "推荐直接使用「手机号登录」。如需手动导入，可粘贴库街区登录返回的 JSON：{\"userId\":\"...\",\"token\":\"...\"}，\n" +
        "或「用户ID Token」两段（空格 / 冒号分隔），或单独粘贴 JWT（eyJ 开头，将自动查询用户 ID）。\n" +
        "Token 会以 DPAPI 加密形式保存在本机。";

    // ---------------- 能力声明 ----------------

    public bool IsGameSupported(string gameKey, string gameName)
        => gameKey is "2" or "3"
           || gameName.Contains("战双", StringComparison.Ordinal)
           || gameName.Contains("鸣潮", StringComparison.Ordinal)
           || gameName.Contains("Punishing", StringComparison.OrdinalIgnoreCase)
           || gameName.Contains("Wuthering", StringComparison.OrdinalIgnoreCase);

    public Task<QrLoginSession> BeginQrLoginAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException("库街区请使用手机号登录");

    public Task<QrPollResult> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken)
        => throw new NotSupportedException("库街区请使用手机号登录");

    public Task<AccountRecord> CompleteQrLoginAsync(QrLoginSession session, QrPollResult result, CancellationToken cancellationToken)
        => throw new NotSupportedException("库街区请使用手机号登录");

    // ---------------- 手机号登录 ----------------

    public async Task<PhoneLoginSession> SendPhoneCodeAsync(string phone, string? captchaJson, CancellationToken cancellationToken)
    {
        var mobile = NormalizePhone(phone);
        if (!Regex.IsMatch(mobile, @"^1[3-9]\d{9}$"))
            throw new InvalidOperationException("请输入正确的 11 位手机号");

        var geeTestData = NormalizeCaptcha(captchaJson);
        var deviceCode = RandomDeviceCode();
        var distinctId = NewDistinctId();

        var pairs = new (string, string)[]
        {
            ("mobile", mobile),
            ("geeTestData", geeTestData),
        };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        // 必须走网页端 H5 的发送接口：App 的 getSmsCode / sdkLogin 会挤掉手机 App 的登录态。
        var response = await PostH5AuthAsync("/user/getSmsCodeForH5", deviceCode, distinctId, pairs, cts.Token).ConfigureAwait(false);
        if (response.Code != 200)
            throw new InvalidOperationException(Describe(response, "短信发送失败"));

        // 库街区在滑块校验未通过时仍会返回 code=200，只有 data.geeTest=false 才代表短信真正发出。
        if ((response.Json?["data"]?["geeTest"] as JsonValue)?.TryGetValue<bool>(out var needCaptcha) == true && needCaptcha)
            throw new InvalidOperationException("滑块验证未通过或已失效，请重新完成滑块验证后再试");

        return new PhoneLoginSession
        {
            Phone = mobile,
            DeviceCode = deviceCode,
            DistinctId = distinctId,
            ExpiresAt = DateTimeOffset.Now.AddMinutes(10),
        };
    }

    public async Task<AccountRecord> LoginByPhoneAsync(PhoneLoginSession session, string code, CancellationToken cancellationToken)
    {
        var mobile = NormalizePhone(session.Phone);
        var smsCode = (code ?? string.Empty).Trim();
        if (!Regex.IsMatch(mobile, @"^1[3-9]\d{9}$"))
            throw new InvalidOperationException("手机号格式错误，请重新获取验证码");
        if (!Regex.IsMatch(smsCode, @"^\d{4,8}$"))
            throw new InvalidOperationException("验证码格式错误，请输入短信中的数字验证码");
        if (session.ExpiresAt <= DateTimeOffset.Now)
            throw new InvalidOperationException("本次验证码已超时，请重新获取");
        if (string.IsNullOrEmpty(session.DeviceCode))
            throw new InvalidOperationException("登录会话无效，请重新获取验证码");

        var deviceCode = session.DeviceCode;
        var distinctId = string.IsNullOrEmpty(session.DistinctId) ? deviceCode : session.DistinctId;
        // 网页端 H5 登录：只提交 mobile + code（字段名是 code，不是 App 接口的 devCode）。
        var response = await PostH5AuthAsync(
            "/user/sdkLoginForH5",
            deviceCode,
            distinctId,
            new[]
            {
                ("code", smsCode),
                ("mobile", mobile),
            },
            cancellationToken).ConfigureAwait(false);

        if (response.Code != 200)
            throw new InvalidOperationException(Describe(response, "验证码登录失败"));

        var data = response.Json?["data"];
        var token = Str(data, "token");
        if (token.Length == 0)
            throw new InvalidOperationException("登录成功，但库街区没有返回 token，请重试");

        var secrets = new Dictionary<string, string>
        {
            ["token"] = token,
            ["deviceCode"] = deviceCode,
            ["distinctId"] = distinctId,
            [LoginModeKey] = H5LoginMode,
        };

        var userId = Pick(data, "userId", "user_id", "uid");
        if (userId.Length == 0)
            userId = await ResolveLoginUserIdAsync(token, secrets, cancellationToken).ConfigureAwait(false);
        if (userId.Length == 0)
            throw new InvalidOperationException("登录成功，但没有找到该库街区账号下的游戏角色，请确认已在库街区创建角色");

        var account = new AccountRecord
        {
            Community = Community.Kuro,
            Identity = userId,
            DisplayName = "库街区账号",
            Secrets = secrets,
        };

        await PopulateAsync(account, cancellationToken).ConfigureAwait(false);
        return account;
    }

    private static string NormalizePhone(string? phone) => (phone ?? string.Empty).Trim();

    private static string NormalizeCaptcha(string? captchaJson)
    {
        JsonObject? node = null;
        try
        {
            node = JsonNode.Parse(captchaJson ?? string.Empty) as JsonObject;
        }
        catch
        {
            // 统一按「滑块结果无效」提示
        }

        if (node == null)
            throw new InvalidOperationException("滑块验证结果无效，请重新完成安全验证");

        var result = new JsonObject();
        // getSmsCodeForH5 的 geeTestData 必须原样带上极验的 captcha_id（与页面初始化的 captchaId 一致）。
        const string defaultCaptchaId = "ec4aa4174277d822d73f2442a165a2cd";
        var captchaId = (node["captcha_id"]?.ToString() ?? string.Empty).Trim();
        result["captcha_id"] = captchaId.Length > 0 ? captchaId : defaultCaptchaId;
        foreach (var key in new[] { "lot_number", "captcha_output", "pass_token", "gen_time" })
        {
            var value = (node[key]?.ToString() ?? string.Empty).Trim();
            if (value.Length == 0)
                throw new InvalidOperationException("滑块验证结果不完整，请重新完成安全验证");
            result[key] = value;
        }

        return result.ToJsonString();
    }

    // ---------------- 手动导入 ----------------

    public async Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken)
    {
        var text = (rawText ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;

        var token = string.Empty;
        var userId = string.Empty;
        var deviceCode = string.Empty;

        if (text.StartsWith('{'))
        {
            try
            {
                var node = JsonNode.Parse(text) as JsonObject;
                var data = node?["data"] as JsonObject ?? node;
                userId = Pick(data, "userId", "user_id", "uid");
                token = Pick(data, "token", "auth_token");
                deviceCode = Pick(data, "deviceCode", "devCode", "devcode");
            }
            catch
            {
                // 不是合法 JSON，继续按文本格式解析
            }
        }

        if (token.Length == 0)
        {
            var match = Regex.Match(text, @"^(\d+)\s*[:：,，\s]\s*(\S+)$");
            if (match.Success)
            {
                userId = match.Groups[1].Value;
                token = match.Groups[2].Value;
            }
            else
            {
                token = Regex.Replace(text, @"^token\s*[:=]\s*", string.Empty, RegexOptions.IgnoreCase).Trim();
            }
        }

        if (token.Length == 0)
            throw new InvalidOperationException("无法识别的凭据格式：请粘贴包含 userId 与 token 的 JSON，或「用户ID Token」两段");

        AccountRecord account;
        if (userId.Length > 0)
        {
            account = new AccountRecord
            {
                Community = Community.Kuro,
                Identity = userId,
                DisplayName = "库街区账号",
                Secrets = new Dictionary<string, string>
                {
                    ["token"] = token,
                    ["deviceCode"] = deviceCode.Length > 0 ? deviceCode : FixedDeviceCode(userId),
                },
            };
        }
        else
        {
            // 只有 JWT：先用临时设备码查询用户 ID，再把设备码固定为 sha256(userId) 前 40 位
            var probe = new AccountRecord
            {
                Community = Community.Kuro,
                Secrets = new Dictionary<string, string>
                {
                    ["token"] = token,
                    ["deviceCode"] = RandomDeviceCode(),
                },
            };
            var (ok, message, user) = await QueryUserAsync(probe, cancellationToken).ConfigureAwait(false);
            if (!ok)
                throw new InvalidOperationException(message);
            if (user.UserId.Length == 0)
                throw new InvalidOperationException("登录成功，但未能获取库街区用户 ID");

            account = new AccountRecord
            {
                Community = Community.Kuro,
                Identity = user.UserId,
                DisplayName = user.Name.Length > 0 ? user.Name : "库街区账号",
                Secrets = new Dictionary<string, string>
                {
                    ["token"] = token,
                    ["deviceCode"] = FixedDeviceCode(user.UserId),
                },
            };
        }

        await PopulateAsync(account, cancellationToken).ConfigureAwait(false);
        return account;
    }

    // ---------------- 登录态校验 ----------------

    public async Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var (ok, message, user) = await QueryUserAsync(account, cancellationToken).ConfigureAwait(false);
        if (!ok)
            return SessionCheck.Fail(message);

        var (rolesOk, _, fetched) = await QueryRolesAsync(account, cancellationToken).ConfigureAwait(false);
        var roles = account.Roles;
        if (rolesOk && fetched.Count > 0)
            roles = MergeSelection(account.Roles, fetched);

        var name = user.Name.Length > 0 ? user.Name : account.DisplayName;
        var identity = user.UserId.Length > 0 ? user.UserId : account.Identity;
        return SessionCheck.Ok(name, identity, roles);
    }

    // ---------------- 签到 ----------------

    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var outcomes = new List<CheckinOutcome>();
        try
        {
            var (rolesOk, roleMessage, roles) = await QueryRolesAsync(account, cancellationToken).ConfigureAwait(false);
            if (!rolesOk)
            {
                outcomes.Add(Fail(account, "游戏签到", string.Empty, string.Empty, roleMessage));
                account.LastCheckinSummary = roleMessage;
                return outcomes;
            }

            var selected = SelectRoles(account, roles);
            if (selected.Count == 0)
            {
                const string none = "没有可签到的游戏角色（请在「选择游戏」中勾选）";
                outcomes.Add(Fail(account, "游戏签到", string.Empty, string.Empty, none));
                account.LastCheckinSummary = none;
                return outcomes;
            }

            var userId = account.Identity;
            if (userId.Length == 0)
            {
                var (ok, _, user) = await QueryUserAsync(account, cancellationToken).ConfigureAwait(false);
                if (ok)
                    userId = user.UserId;
            }

            // 社区签到（账号级，每天一次）：gameId=2 为旧版客户端写死的值，成功；其它值返回「参数错误」。
            outcomes.Add(await CommunitySignInAsync(account, roles, cancellationToken).ConfigureAwait(false));

            var reqMonth = DateTime.UtcNow.AddHours(8).ToString("MM");
            foreach (var role in selected)
            {
                outcomes.Add(await CheckinRoleAsync(account, role, userId, reqMonth, cancellationToken).ConfigureAwait(false));
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            outcomes.Add(Fail(account, "游戏签到", string.Empty, string.Empty, "签到失败：" + ex.Message));
        }

        account.LastCheckinSummary = Summarize(outcomes);
        return outcomes;
    }

    private async Task<CheckinOutcome> CommunitySignInAsync(AccountRecord account, List<KuroRole> roles, CancellationToken cancellationToken)
    {
        CheckinOutcome Make(bool ok, bool already, string message) => new()
        {
            AccountId = account.Id,
            Community = Community.Kuro,
            AccountName = account.DisplayName,
            Step = "社区签到",
            Game = "库街区",
            Role = string.Empty,
            Success = ok,
            AlreadySigned = already,
            Message = message,
        };

        if (account.Secret("token").Length == 0)
            return Make(false, false, "缺少库街区 Token，请重新登录");

        // 先试旧版写死的 gameId=2，再试角色所属游戏，兼容只有其它游戏角色的账号。
        var candidates = new List<string> { "2" };
        foreach (var role in roles)
        {
            if (!candidates.Contains(role.GameId))
                candidates.Add(role.GameId);
        }

        if (!candidates.Contains("3"))
            candidates.Add("3");

        var lastMessage = "社区签到失败";
        foreach (var gameId in candidates)
        {
            ApiResponse response;
            try
            {
                response = await HttpUtil.SendAsync(
                    HttpMethod.Post,
                    Base + "/user/signIn",
                    IsH5Account(account) ? H5Headers(account) : CommunityHeaders(account),
                    formBody: "gameId=" + Uri.EscapeDataString(gameId),
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Make(false, false, "社区签到失败：" + ex.Message);
            }

            if (response.Code == 220)
                return Make(false, false, "库街区 Token 已失效，请重新登录");

            if (response.Code == 200)
            {
                var data = response.Json?["data"];
                var gains = ReadGains(data?["gainVoList"]);
                var days = ReadInt(data?["continueDays"]);
                var total = ReadInt(data?["totalSignInDay"]);
                var message = "社区签到成功";
                if (gains.Length > 0)
                    message += "，获得 " + gains;
                if (days > 0)
                    message += $"（已连续签到 {days} 天";
                if (total > 0)
                    message += days > 0 ? $"，累计 {total} 天）" : $"（累计签到 {total} 天）";
                else if (days > 0)
                    message += "）";
                return Make(true, false, message);
            }

            if (response.Code == 1511
                || response.Message.Contains("已签到", StringComparison.Ordinal)
                || response.Message.Contains("重复签到", StringComparison.Ordinal))
                return Make(true, true, "今日已参与社区签到");

            if (response.Code == 10000)
            {
                // 「参数错误」通常代表该 gameId 不被当前账号接受，换下一个候选再试。
                lastMessage = Describe(response, "社区签到失败");
                continue;
            }

            if (response.Json?["data"]?["geeTest"] != null && ReadBool(response.Json?["data"]?["geeTest"]))
                return Make(false, false, "社区签到触发安全验证，请稍后在库街区 App 内手动签到");

            return Make(false, false, Describe(response, "社区签到失败"));
        }

        return Make(false, false, lastMessage);
    }

    private static Dictionary<string, string> CommunityHeaders(AccountRecord account)
        => new()
        {
            ["osversion"] = "Android",
            ["devcode"] = DeviceCodeOf(account),
            ["countrycode"] = "CN",
            ["ip"] = "10.0.2.233",
            ["model"] = "2211133C",
            ["source"] = "android",
            ["lang"] = "zh-Hans",
            ["version"] = "1.0.9",
            ["versioncode"] = "1090",
            ["token"] = account.Secret("token"),
            ["Accept-Encoding"] = "gzip",
            ["User-Agent"] = "okhttp/3.10.0",
        };

    private static bool IsH5Account(AccountRecord account)
        => string.Equals(account.Secret(LoginModeKey), H5LoginMode, StringComparison.OrdinalIgnoreCase);

    /// <summary>网页端（H5）请求头：source=h5 + 固定的 devCode / distinct_id，Web token 与 App 登录态互不影响。</summary>
    private static Dictionary<string, string> H5Headers(string deviceCode, string token, string distinctId)
    {
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Content-Type"] = "application/x-www-form-urlencoded;charset=UTF-8",
            ["User-Agent"] = DesktopUa,
            ["Origin"] = "https://www.kurobbs.com",
            ["Referer"] = "https://www.kurobbs.com/",
            ["source"] = "h5",
            ["version"] = H5Version,
            ["devCode"] = deviceCode,
            ["distinct_id"] = distinctId.Length > 0 ? distinctId : deviceCode,
        };
        if (token.Length > 0)
            headers["token"] = token;
        return headers;
    }

    private static Dictionary<string, string> H5Headers(AccountRecord account)
    {
        var deviceCode = DeviceCodeOf(account);
        var distinctId = account.Secret("distinctId");
        return H5Headers(deviceCode, account.Secret("token"), distinctId.Length > 0 ? distinctId : deviceCode);
    }

    private static string NewDistinctId()
    {
        static string Hex(int count) => Convert.ToHexString(
            System.Security.Cryptography.RandomNumberGenerator.GetBytes(count)).ToLowerInvariant();

        return Hex(7) + "-" + Hex(7) + "-" + Hex(4) + "-"
               + System.Security.Cryptography.RandomNumberGenerator.GetInt32(1000000, 10000000) + "-" + Hex(7);
    }

    private static string ReadGains(JsonNode? gains)
    {
        if (gains is not JsonArray array)
            return string.Empty;
        var parts = new List<string>();
        foreach (var item in array)
        {
            if (item is not JsonObject gain)
                continue;
            var kind = ReadInt(gain["gainTyp"] ?? gain["gainType"]);
            var name = Pick(gain, "gainName", "name", "goodName", "title");
            if (name.Length == 0)
                name = kind switch { 2 => "库洛币", _ => "奖励" };
            var value = ReadInt(gain["gainValue"] ?? gain["gainNum"] ?? gain["cnt"] ?? gain["count"]);
            parts.Add(value > 0 ? $"{name} ×{value}" : name);
        }

        return string.Join("、", parts);
    }

    private static int ReadInt(JsonNode? node)
    {
        if (node is not JsonValue value)
            return 0;
        try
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
        catch
        {
            // 忽略无法解析的数字
        }

        return 0;
    }

    private async Task<CheckinOutcome> CheckinRoleAsync(
        AccountRecord account, KuroRole role, string userId, string reqMonth, CancellationToken cancellationToken)
    {
        var roleForm = new[]
        {
            ("gameId", role.GameId),
            ("serverId", role.ServerId),
            ("roleId", role.RoleId),
            ("userId", userId),
        };

        ApiResponse info;
        try
        {
            info = await PostAsync("/encourage/signIn/initSignInV2", account, roleForm, browser: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail(account, "游戏签到", role.GameName, role.Label, "签到失败：" + ex.Message);
        }

        if (info.Code == 220)
            return Fail(account, "游戏签到", role.GameName, role.Label, "登录状态已过期，请重新登录");
        if (info.Code != 200)
            return Fail(account, "游戏签到", role.GameName, role.Label, ClassifyFailure(info));

        var initData = info.Json?["data"];
        if (ReadBool(initData?["isSigIn"]) || ReadBool(initData?["isSignIn"]))
        {
            var rewards = await TodayRewardsAsync(account, role, userId, cancellationToken).ConfigureAwait(false);
            var message = rewards.Length > 0 ? $"今日已签到，今日奖励：{rewards}" : "今日已签到";
            return new CheckinOutcome
            {
                AccountId = account.Id,
                Community = Community.Kuro,
                AccountName = account.DisplayName,
                Step = "游戏签到",
                Game = role.GameName,
                Role = role.Label,
                Success = true,
                AlreadySigned = true,
                Message = message,
            };
        }

        ApiResponse sign;
        try
        {
            var form = roleForm.Concat(new[] { ("reqMonth", reqMonth) }).ToArray();
            sign = await PostAsync("/encourage/signIn/v2", account, form, browser: true, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Fail(account, "游戏签到", role.GameName, role.Label, "签到失败：" + ex.Message);
        }

        if (sign.Code == 200)
        {
            var rewards = await TodayRewardsAsync(account, role, userId, cancellationToken).ConfigureAwait(false);
            var message = rewards.Length > 0 ? $"签到成功，获得 {rewards}" : "签到成功";
            return new CheckinOutcome
            {
                AccountId = account.Id,
                Community = Community.Kuro,
                AccountName = account.DisplayName,
                Step = "游戏签到",
                Game = role.GameName,
                Role = role.Label,
                Success = true,
                AlreadySigned = false,
                Message = message,
            };
        }

        if (sign.Code == 220 && sign.Json is JsonObject signObject && signObject.ContainsKey("success"))
        {
            return Fail(account, "游戏签到", role.GameName, role.Label,
                $"触发库街区风控验证，请稍后再试（{sign.Message}）");
        }

        if (sign.Code == 220)
            return Fail(account, "游戏签到", role.GameName, role.Label, "登录状态已过期，请重新登录");

        if (sign.Code == 1511 || sign.Message.Contains("已签到", StringComparison.Ordinal))
        {
            var rewards = await TodayRewardsAsync(account, role, userId, cancellationToken).ConfigureAwait(false);
            var message = rewards.Length > 0 ? $"今日已签到，今日奖励：{rewards}" : "今日已签到";
            return new CheckinOutcome
            {
                AccountId = account.Id,
                Community = Community.Kuro,
                AccountName = account.DisplayName,
                Step = "游戏签到",
                Game = role.GameName,
                Role = role.Label,
                Success = true,
                AlreadySigned = true,
                Message = message,
            };
        }

        return Fail(account, "游戏签到", role.GameName, role.Label, ClassifyFailure(sign));
    }

    private async Task<string> TodayRewardsAsync(AccountRecord account, KuroRole role, string userId, CancellationToken cancellationToken)
    {
        try
        {
            var form = new[]
            {
                ("gameId", role.GameId),
                ("serverId", role.ServerId),
                ("roleId", role.RoleId),
                ("userId", userId),
            };
            var response = await PostAsync("/encourage/signIn/queryRecordV2", account, form, browser: true, cancellationToken).ConfigureAwait(false);
            if (response.Code != 200 || response.Json?["data"] is not JsonArray data)
                return string.Empty;

            var today = DateTime.UtcNow.AddHours(8).ToString("yyyy-MM-dd");
            var parts = new List<string>();
            foreach (var item in data)
            {
                if (item is not JsonObject entry)
                    continue;
                var date = Str(entry, "sigInDate");
                if (!date.StartsWith(today, StringComparison.Ordinal))
                    continue;
                var name = Str(entry, "goodsName");
                if (name.Length == 0)
                    continue;
                var count = Str(entry, "goodsNum");
                parts.Add(count.Length > 0 && count != "0" && count != "1" ? $"{name} ×{count}" : name);
            }

            return string.Join("、", parts);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ClassifyFailure(ApiResponse response, string prefix = "签到失败")
    {
        var reason = response.Message.Length > 0 ? response.Message : $"库街区返回错误 {response.Code}";
        if (Regex.IsMatch(reason, "没有开启中的签到活动|签到活动.*(未开启|未开始)"))
            return $"{prefix}：本月签到活动尚未开放（{reason}）";
        if (Regex.IsMatch(reason, "风控|验证|频繁"))
            return $"{prefix}：触发风控验证（{reason}），请稍后再试";
        if (response.Code is 429 or 500 or 502 or 503)
            return $"{prefix}：服务繁忙，请稍后再试（{reason}）";
        return $"{prefix}：{reason}（{response.Code}）";
    }

    private static string Describe(ApiResponse response, string fallback)
    {
        var reason = response.Message.Length > 0 ? response.Message : $"库街区返回错误 {response.Code}";
        return response.Code == 220 || reason.Contains("登录", StringComparison.Ordinal) || reason.Contains("token", StringComparison.OrdinalIgnoreCase)
            ? $"{fallback}：{reason}"
            : $"{fallback}：{reason}（{response.Code}）";
    }

    private static CheckinOutcome Fail(AccountRecord account, string step, string game, string role, string message)
        => new()
        {
            AccountId = account.Id,
            Community = Community.Kuro,
            AccountName = account.DisplayName,
            Step = step,
            Game = game,
            Role = role,
            Success = false,
            AlreadySigned = false,
            Message = message,
        };

    private static string Summarize(IReadOnlyList<CheckinOutcome> outcomes)
    {
        if (outcomes.Count == 0)
            return string.Empty;
        var success = outcomes.Count(o => o.Success && !o.AlreadySigned);
        var already = outcomes.Count(o => o.Success && o.AlreadySigned);
        var failed = outcomes.Count(o => !o.Success);
        var parts = new List<string>();
        if (success > 0)
            parts.Add($"{success} 个成功");
        if (already > 0)
            parts.Add($"{already} 个已签到");
        if (failed > 0)
            parts.Add($"{failed} 个失败");
        return string.Join("，", parts);
    }

    // ---------------- 账号信息 ----------------

    private readonly record struct KuroRole(
        string GameId, string GameName, string ServerId, string RoleId, string RoleName, bool Selected)
    {
        public string Label => RoleName.Length > 0 ? RoleName : RoleId;

        public RoleInfo ToRoleInfo() => new()
        {
            Game = GameName,
            GameKey = GameId,
            Name = Label,
            Uid = RoleId,
            Server = ServerId,
            Region = ServerId,
            Selected = Selected,
        };
    }

    private async Task PopulateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        // 拉取昵称与角色都是「尽力而为」：失败不阻止保存账号，只记录到 Meta 供界面提示
        try
        {
            var (ok, message, user) = await QueryUserAsync(account, cancellationToken).ConfigureAwait(false);
            if (ok)
            {
                if (user.Name.Length > 0)
                    account.DisplayName = user.Name;
                if (account.Identity.Length == 0 && user.UserId.Length > 0)
                    account.Identity = user.UserId;
            }
            else
            {
                account.Meta["infoError"] = message;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            account.Meta["infoError"] = ex.Message;
        }

        try
        {
            var (ok, _, fetched) = await QueryRolesAsync(account, cancellationToken).ConfigureAwait(false);
            if (ok && fetched.Count > 0)
            {
                account.Roles = MergeSelection(account.Roles, fetched);
                account.Meta.Remove("roleError");
            }
            else if (!ok)
            {
                account.Meta["roleError"] = "未能读取游戏角色，请稍后重试校验";
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            account.Meta["roleError"] = ex.Message;
        }
    }

    private static List<RoleInfo> MergeSelection(IReadOnlyList<RoleInfo> existing, IReadOnlyList<KuroRole> fresh)
    {
        var merged = new List<RoleInfo>();
        foreach (var role in fresh)
        {
            var previous = existing.FirstOrDefault(r =>
                r.GameKey == role.GameId && r.Uid == role.RoleId && r.Region == role.ServerId);
            merged.Add((previous == null ? role : role with { Selected = previous.Selected }).ToRoleInfo());
        }

        return merged;
    }

    private static List<KuroRole> SelectRoles(AccountRecord account, IReadOnlyList<KuroRole> fresh)
    {
        var supported = fresh.Where(r => IsSupportedGameId(r.GameId)).ToList();
        if (account.Roles.Count == 0)
            return supported;

        var matchedAny = false;
        var result = new List<KuroRole>();
        foreach (var role in supported)
        {
            var saved = account.Roles.FirstOrDefault(r =>
                r.GameKey == role.GameId && r.Uid == role.RoleId && r.Region == role.ServerId);
            if (saved == null)
                continue;
            matchedAny = true;
            if (saved.Selected)
                result.Add(role);
        }

        // 已保存的角色一个都匹配不上（例如角色列表整体变化）时，默认签到全部已识别的角色；
        // 只要匹配上就完全尊重用户的勾选（包括全部取消勾选）。
        return matchedAny ? result : supported;
    }

    private static bool IsSupportedGameId(string gameId) => gameId is "2" or "3";

    private readonly record struct KuroUser(string Name, string UserId);

    private async Task<(bool Ok, string Message, KuroUser User)> QueryUserCoreAsync(
        AccountRecord source, string otherUserId, CancellationToken cancellationToken)
    {
        var deviceCode = DeviceCodeOf(source);
        var headerAccount = new AccountRecord
        {
            Community = Community.Kuro,
            Identity = otherUserId,
            Secrets = new Dictionary<string, string>(source.Secrets)
            {
                ["token"] = source.Secret("token"),
                ["deviceCode"] = deviceCode,
            },
        };
        ApiResponse response;
        try
        {
            response = await PostAsync("/user/mineV2", headerAccount, new[] { ("otherUserId", otherUserId) }, browser: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (false, "查询账号信息失败：" + ex.Message, new KuroUser(string.Empty, string.Empty));
        }

        if (response.Code == 220)
            return (false, "库街区 Token 已失效，请重新登录", new KuroUser(string.Empty, string.Empty));
        if (response.Code != 200)
            return (false, $"查询账号信息失败：{Describe(response, "库街区接口返回错误")}", new KuroUser(string.Empty, string.Empty));

        var mine = response.Json?["data"]?["mine"];
        return (true, string.Empty, new KuroUser(Str(mine, "userName"), Pick(mine, "userId", "user_id", "uid")));
    }

    private async Task<(bool Ok, string Message, KuroUser User)> QueryUserAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var (ok, message, user) = await QueryUserCoreAsync(account, account.Identity, cancellationToken).ConfigureAwait(false);
        if (!ok)
            return (false, message, new KuroUser(string.Empty, string.Empty));

        var userId = string.IsNullOrEmpty(user.UserId) ? account.Identity : user.UserId;
        return (true, message, new KuroUser(user.Name ?? string.Empty, userId ?? string.Empty));
    }

    private async Task<(bool Ok, string Message, List<KuroRole> Roles)> QueryRolesAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var roles = new List<KuroRole>();
        var errors = new List<string>();
        foreach (var (gameId, gameName) in Games)
        {
            ApiResponse response;
            try
            {
                response = await PostAsync("/user/role/findRoleList", account,
                    new[] { ("gameId", gameId) }, browser: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                errors.Add($"{gameName}：{ex.Message}");
                continue;
            }

            if (response.Code == 220)
                return (false, "库街区 Token 已失效，请重新登录", new List<KuroRole>());
            if (response.Code != 200)
            {
                errors.Add($"{gameName}：{Describe(response, "角色列表查询失败")}");
                continue;
            }

            if (response.Json?["data"] is not JsonArray data)
                continue;

            foreach (var item in data)
            {
                if (item is not JsonObject role)
                    continue;
                var roleId = Str(role, "roleId");
                if (roleId.Length == 0)
                    continue;
                roles.Add(new KuroRole(
                    GameId: gameId,
                    GameName: gameName,
                    ServerId: Str(role, "serverId"),
                    RoleId: roleId,
                    RoleName: Str(role, "roleName"),
                    Selected: true));
            }
        }

        if (roles.Count == 0 && errors.Count > 0)
            return (false, string.Join("；", errors), roles);
        return (true, string.Empty, roles);
    }

    private async Task<string> ResolveLoginUserIdAsync(
        string token, IReadOnlyDictionary<string, string> templateSecrets, CancellationToken cancellationToken)
    {
        try
        {
            var account = new AccountRecord
            {
                Community = Community.Kuro,
                Secrets = new Dictionary<string, string>(templateSecrets) { ["token"] = token },
            };
            foreach (var (gameId, _) in Games)
            {
                var response = await PostAsync("/gamer/role/list", account,
                    new[] { ("gameId", gameId) }, browser: false, cancellationToken).ConfigureAwait(false);
                if (response.Code != 200 || response.Json?["data"] is not JsonArray data)
                    continue;
                foreach (var item in data)
                {
                    var userId = Pick(item, "userId", "user_id", "uid");
                    if (userId.Length > 0)
                        return userId;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 查不到用户 ID 时由上层给出明确提示
        }

        return string.Empty;
    }

    // ---------------- 请求与请求头 ----------------

    private static string DeviceCodeOf(AccountRecord account)
    {
        var deviceCode = account.Secret("deviceCode");
        if (deviceCode.Length > 0)
            return deviceCode;
        if (account.Identity.Length > 0)
        {
            deviceCode = FixedDeviceCode(account.Identity);
            account.Secrets["deviceCode"] = deviceCode;
            return deviceCode;
        }

        return RandomDeviceCode();
    }

    public static string FixedDeviceCode(string userId)
        => Crypto.Sha256Hex(userId ?? string.Empty)[..40].ToUpperInvariant();

    public static string RandomDeviceCode()
    {
        Span<byte> bytes = stackalloc byte[20];
        System.Security.Cryptography.RandomNumberGenerator.Fill(bytes);
        return Convert.ToHexString(bytes);
    }

    private static Dictionary<string, string> AuthHeaders(string deviceCode, string token)
    {
        var headers = new Dictionary<string, string>
        {
            ["devCode"] = deviceCode,
            ["source"] = "android",
            ["version"] = "2.2.1",
            ["versionCode"] = "2210",
            ["osVersion"] = "Android",
            ["countryCode"] = "CN",
            ["model"] = "23127PN0CC",
            ["lang"] = "zh-Hans",
            ["channelId"] = "2",
            ["Content-Type"] = "application/x-www-form-urlencoded; charset=utf-8",
            ["User-Agent"] = AndroidUa,
            ["token"] = token,
        };
        if (token.Length > 0)
            headers["Cookie"] = "user_token=" + token;
        return headers;
    }

    private static Dictionary<string, string> AuthHeaders(AccountRecord account) => AuthHeaders(DeviceCodeOf(account), account.Secret("token"));

    private static Dictionary<string, string> BrowserHeaders(AccountRecord account)
    {
        var deviceCode = DeviceCodeOf(account);
        return new Dictionary<string, string>
        {
            ["source"] = "android",
            ["User-Agent"] = BrowserUa,
            ["Content-Type"] = "application/x-www-form-urlencoded",
            ["accept"] = "application/json, text/plain, */*",
            ["devcode"] = deviceCode,
            ["token"] = account.Secret("token"),
            ["origin"] = "https://web-static.kurobbs.com",
        };
    }

    private static string Form(IEnumerable<(string Key, string Value)> pairs)
        => string.Join("&", pairs.Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value ?? string.Empty)}"));

    private static Task<ApiResponse> PostAsync(
        string path, AccountRecord account, IEnumerable<(string, string)> pairs, bool browser, CancellationToken cancellationToken)
    {
        // 网页端 token 必须搭配 H5 请求头；旧版 App / 导入的 App token 账号保持原有请求头。
        var headers = IsH5Account(account)
            ? H5Headers(account)
            : browser ? BrowserHeaders(account) : AuthHeaders(account);
        return HttpUtil.SendAsync(
            HttpMethod.Post,
            Base + path,
            headers,
            formBody: Form(pairs),
            cancellationToken: cancellationToken);
    }

    /// <summary>发送短信 / 验证码登录（未登录状态，网页端 H5 头，带本次会话的 devCode / distinct_id）。</summary>
    private static Task<ApiResponse> PostH5AuthAsync(
        string path, string deviceCode, string distinctId, IEnumerable<(string, string)> pairs, CancellationToken cancellationToken)
        => HttpUtil.SendAsync(
            HttpMethod.Post,
            Base + path,
            H5Headers(deviceCode, string.Empty, distinctId),
            formBody: Form(pairs),
            cancellationToken: cancellationToken);

    // ---------------- JSON 小工具 ----------------

    private static string Str(JsonNode? node, string key)
    {
        if (node is not JsonObject obj)
            return string.Empty;
        var value = obj[key];
        if (value == null)
            return string.Empty;
        try
        {
            return value is JsonValue v && v.TryGetValue<string>(out var s) ? s : value.ToJsonString().Trim('"');
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string Pick(JsonNode? node, params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = Str(node, key);
            if (value.Length > 0)
                return value;
        }

        return string.Empty;
    }

    private static bool ReadBool(JsonNode? node)
    {
        if (node is not JsonValue value)
            return false;
        try
        {
            if (value.TryGetValue<bool>(out var b))
                return b;
            if (value.TryGetValue<int>(out var i))
                return i != 0;
            if (value.TryGetValue<string>(out var s))
                return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
        }
        catch
        {
            // 忽略无法解析的布尔值
        }

        return false;
    }
}
