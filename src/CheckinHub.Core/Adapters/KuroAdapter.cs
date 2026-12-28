using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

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
public sealed class KuroAdapter : ICommunityAdapter, IPhoneLoginAdapter, IGameInfoProvider, IBattleRecordProvider
{
    private const string Base = "https://api.kurobbs.com";

    private const string AndroidUa = "okhttp/3.11.0";

    private const string InfoVersion = "3.5.0";
    private const string InfoIosUa =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_6 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko)  KuroGameBox/3.5.0";
    private const long EnergyStepMs = 6 * 60 * 1000;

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
        "Token 会加密保存在本机，不会上传。";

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
        {
            var kind = RefreshHealthLedger.ClassifyMessage(message);
            if (kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
            return SessionCheck.Fail(message, kind);
        }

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
                var (ok, userMessage, user) = await QueryUserAsync(account, cancellationToken).ConfigureAwait(false);
                if (ok)
                    userId = user.UserId;
                else if (IsTerminalFailure(RefreshHealthLedger.ClassifyMessage(userMessage)))
                {
                    outcomes.Add(Fail(account, "游戏签到", string.Empty, string.Empty, userMessage));
                    account.LastCheckinSummary = Summarize(outcomes);
                    return outcomes;
                }
            }

            // 社区签到（账号级，每天一次）：gameId=2 为旧版客户端写死的值，成功；其它值返回「参数错误」。
            var community = await CommunitySignInAsync(account, roles, cancellationToken).ConfigureAwait(false);
            outcomes.Add(community);
            if (IsTerminalFailure(community.FailureKind))
            {
                account.LastCheckinSummary = Summarize(outcomes);
                return outcomes;
            }

            var reqMonth = DateTime.UtcNow.AddHours(8).ToString("MM");
            foreach (var role in selected)
            {
                var roleOutcome = await CheckinRoleAsync(account, role, userId, reqMonth, cancellationToken).ConfigureAwait(false);
                outcomes.Add(roleOutcome);
                // 风控/限流/登录失效后停止剩余角色的自动请求；已完成结果保留。
                if (IsTerminalFailure(roleOutcome.FailureKind)) break;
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

    private static bool IsTerminalFailure(RefreshFailureKind kind)
        => kind is RefreshFailureKind.PlatformVerificationOrRateLimit or RefreshFailureKind.LoginExpired;

    private async Task<CheckinOutcome> CommunitySignInAsync(AccountRecord account, List<KuroRole> roles, CancellationToken cancellationToken)
    {
        CheckinOutcome Make(bool ok, bool already, string message, string rewards = "", string progress = "")
        {
            var kind = ok ? RefreshFailureKind.None : RefreshHealthLedger.ClassifyMessage(message);
            if (!ok && kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
            return new()
            {
                AccountId = account.Id,
                Community = Community.Kuro,
                AccountName = account.DisplayName,
                Step = "社区签到",
                Game = "库街区",
                Role = string.Empty,
                Success = ok,
                AlreadySigned = already,
                RequiresVerification = !ok && kind == RefreshFailureKind.PlatformVerificationOrRateLimit,
                FailureKind = kind,
                Message = message,
                Rewards = rewards,
                Progress = progress,
            };
        }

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

            // 滑块/风控挑战可能伴随 code=200：必须先判验证标记，不能把“要求验证”当成签到成功。
            if (response.Json?["data"]?["geeTest"] != null && ReadBool(response.Json?["data"]?["geeTest"]))
                return Make(false, false, "社区签到触发安全验证或风控，自动任务已停止；请在库街区 App 内人工处理后再手动重试");

            if (response.Code is 403 or 429)
                return Make(false, false, $"社区签到被限流或拒绝访问（{response.Code}），自动任务已停止，请稍后再手动重试");

            if (response.Code == 200)
            {
                var data = response.Json?["data"];
                var gains = ReadGains(data?["gainVoList"]);
                var days = ReadInt(data?["continueDays"]);
                var total = ReadInt(data?["totalSignInDay"]);
                var progressParts = new List<string>();
                if (days > 0)
                    progressParts.Add($"已连续签到 {days} 天");
                if (total > 0)
                    progressParts.Add($"累计 {total} 天");
                return Make(true, false, "社区签到成功", gains, string.Join("，", progressParts));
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

    private static int ReadInt(JsonNode? node) => ReadIntOrNull(node) ?? 0;

    /// <summary>读取可空 64 位整数；缺失、null 或非数字返回 null，不能静默变成 0。</summary>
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
            // 非数字按不可用处理。
        }
        return null;
    }

    private static int? ReadIntOrNull(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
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

        return null;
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
            return MakeRoleOutcome(account, role, already: true, "今日已签到", rewards);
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
            return MakeRoleOutcome(account, role, already: false, "签到成功", rewards);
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
            return MakeRoleOutcome(account, role, already: true, "今日已签到", rewards);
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

    private static CheckinOutcome MakeRoleOutcome(AccountRecord account, KuroRole role, bool already,
        string message, string rewards) => new()
    {
        AccountId = account.Id,
        Community = Community.Kuro,
        AccountName = account.DisplayName,
        Step = "游戏签到",
        Game = role.GameName,
        Role = role.Label,
        Success = true,
        AlreadySigned = already,
        Message = message,
        Rewards = rewards,
    };

    private static CheckinOutcome Fail(AccountRecord account, string step, string game, string role, string message)
    {
        var kind = RefreshHealthLedger.ClassifyMessage(message);
        if (kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
        return new()
        {
            AccountId = account.Id,
            Community = Community.Kuro,
            AccountName = account.DisplayName,
            Step = step,
            Game = game,
            Role = role,
            Success = false,
            AlreadySigned = false,
            RequiresVerification = kind == RefreshFailureKind.PlatformVerificationOrRateLimit,
            FailureKind = kind,
            Message = message,
        };
    }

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

    // ---------------- 游戏内实时数据（鸣潮 / 战双） ----------------

    public async Task<IReadOnlyList<GameInfoSnapshot>> QueryGameInfoAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var snapshots = new List<GameInfoSnapshot>();
        var wuwaRoles = account.Roles.Where(IsWuwaRole).ToList();
        var pgrRoles = account.Roles.Where(IsPgrRole).ToList();
        if (wuwaRoles.Count == 0 && pgrRoles.Count == 0)
            return snapshots;

        // 库街区 wiki 活动 / 卡池日历不需要登录，即使账号 token 过期也能展示。
        var wikiEvents = new List<ProgressStat>();
        if (wuwaRoles.Count > 0)
        {
            try
            {
                wikiEvents = await QueryWuwaEventsAsync(account, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                wikiEvents = new List<ProgressStat>();
            }
        }

        foreach (var role in wuwaRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = new GameInfoSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = string.IsNullOrWhiteSpace(role.Game) ? "鸣潮" : role.Game,
                GameKey = string.IsNullOrWhiteSpace(role.GameKey) ? "3" : role.GameKey,
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
            };

            var (state, error) = await FillWuwaInfoAsync(account, role, snapshot, cancellationToken).ConfigureAwait(false);
            snapshot.State = state;
            snapshot.Error = error;
            if (wikiEvents.Count > 0)
            {
                snapshot.Events.AddRange(wikiEvents);
                if (snapshot.State != InfoState.Ok)
                    snapshot.State = InfoState.Partial;
            }

            snapshots.Add(snapshot);
        }

        foreach (var role in pgrRoles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = new GameInfoSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = string.IsNullOrWhiteSpace(role.Game) ? "战双帕弥什" : role.Game,
                GameKey = string.IsNullOrWhiteSpace(role.GameKey) ? "2" : role.GameKey,
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
            };

            var (state, error) = await FillPgrInfoAsync(account, role, snapshot, cancellationToken).ConfigureAwait(false);
            snapshot.State = state;
            snapshot.Error = error;
            snapshots.Add(snapshot);
        }

        return snapshots;
    }

    // ---------------- 终局战绩（逆境深塔 / 冥歌海墟） ----------------

    public async Task<IReadOnlyList<BattleRecordSnapshot>> QueryBattleRecordsAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        var snapshots = new List<BattleRecordSnapshot>();
        var roles = account.Roles.Where(IsWuwaRole).ToList();
        foreach (var role in roles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var info = new GameInfoSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = string.IsNullOrWhiteSpace(role.Game) ? "鸣潮" : role.Game,
                GameKey = string.IsNullOrWhiteSpace(role.GameKey) ? "3" : role.GameKey,
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
            };
            var (state, error) = await FillWuwaInfoAsync(account, role, info, cancellationToken).ConfigureAwait(false);
            var snapshot = new BattleRecordSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = info.Game,
                GameKey = info.GameKey,
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
                State = state,
                Error = error,
            };

            // 便笺中 Period=周期 的塔类进度即本期战绩；weeklyRougeData（Period=每周）不重复计入。
            foreach (var act in info.Activities.Where(a => a.Period == "周期" &&
                        (a.Label.Contains("深塔", StringComparison.Ordinal) || a.Label.Contains("海墟", StringComparison.Ordinal))))
            {
                snapshot.Modes.Add(new EndgameMode
                {
                    Key = act.Label.Contains("深塔", StringComparison.Ordinal) ? "tower" : "slash_tower",
                    Name = act.Label,
                    PeriodName = "当前周期",
                    Detail = "当前周期星数进度",
                    Stars = act.Current,
                    MaxStars = act.Max,
                    HasData = act.Max > 0,
                    EmptyText = "本期暂无记录",
                });
            }

            if (state == InfoState.Ok && snapshot.Modes.Count == 0)
            {
                snapshot.Modes.Add(new EndgameMode { Key = "tower", Name = "逆境深塔", PeriodName = "当前周期", HasData = false, EmptyText = "本期暂无记录" });
                snapshot.Modes.Add(new EndgameMode { Key = "slash_tower", Name = "冥歌海墟", PeriodName = "当前周期", HasData = false, EmptyText = "本期暂无记录" });
            }

            snapshots.Add(snapshot);
        }

        return snapshots;
    }

    private static bool IsWuwaRole(RoleInfo role)
    {
        if (role.GameKey == "3") return true;
        if (role.GameKey == "2") return false;
        return (role.Game ?? string.Empty).Contains("鸣潮", StringComparison.Ordinal);
    }

    private static bool IsPgrRole(RoleInfo role)
    {
        if (role.GameKey == "2") return true;
        if (role.GameKey == "3") return false;
        return (role.Game ?? string.Empty).Contains("战双", StringComparison.Ordinal);
    }

    private async Task<(InfoState State, string Error)> FillWuwaInfoAsync(
        AccountRecord account, RoleInfo role, GameInfoSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(account.Secret("token")))
            return (InfoState.AuthExpired, "缺少库街区 Token，请重新登录");

        var did = account.MetaValue("kuroDid");
        if (string.IsNullOrWhiteSpace(did))
        {
            did = Guid.NewGuid().ToString().ToUpperInvariant();
            account.Meta["kuroDid"] = did;
        }

        var deviceCode = DeviceCodeOf(account);
        var token = account.Secret("token");
        var serverId = string.IsNullOrWhiteSpace(role.Region) ? "76402e5b20be2c39f095a152090afddc" : role.Region;
        var roleId = role.Uid;
        if (string.IsNullOrWhiteSpace(roleId))
            return (InfoState.Error, "角色信息不完整，请先校验登录态刷新角色");

        // 数据令牌（b-at）：部分接口要求带 did + b-at；失败时不阻塞后续请求。
        var bat = string.Empty;
        try
        {
            var tokenHeaders = InfoBaseHeaders(deviceCode, token, did, string.Empty);
            var tokenResponse = await HttpUtil.SendAsync(
                HttpMethod.Post,
                Base + "/aki/roleBox/requestToken",
                tokenHeaders,
                formBody: $"serverId={Uri.EscapeDataString(serverId)}&roleId={Uri.EscapeDataString(roleId)}",
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (tokenResponse.Code is 0 or 200)
                bat = Str(tokenResponse.Json?["data"], "accessToken");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 使用空 b-at 继续尝试
        }

        // 完整便笺布局：refresh 用 type=1&sizeType=2（可拿到活跃度/周本/深塔等），getData 仅作兜底。
        var fullForm = $"sizeType=2&type=1&gameId=3&serverId={Uri.EscapeDataString(serverId)}&roleId={Uri.EscapeDataString(roleId)}";
        var getForm = $"type=2&sizeType=1&gameId=3&serverId={Uri.EscapeDataString(serverId)}&roleId={Uri.EscapeDataString(roleId)}";
        var variants = new List<Dictionary<string, string>>();
        if (IsH5Account(account))
        {
            var h5 = H5Headers(account);
            h5["did"] = did;
            h5["b-at"] = bat;
            variants.Add(h5);
        }

        variants.Add(InfoBaseHeaders(deviceCode, token, did, bat));
        if (!IsH5Account(account))
        {
            var h5 = H5Headers(account);
            h5["did"] = did;
            h5["b-at"] = bat;
            variants.Add(h5);
        }

        ApiResponse? refreshedResponse = null;
        ApiResponse? fallbackResponse = null;
        var lastCode = -1;
        var lastMessage = string.Empty;
        foreach (var headers in variants)
        {
            try
            {
                var response = await HttpUtil.SendAsync(
                    HttpMethod.Post, Base + "/gamer/widget/game3/refresh", headers,
                    formBody: fullForm, cancellationToken: cancellationToken).ConfigureAwait(false);
                lastCode = response.Code;
                lastMessage = response.Message;
                var responseData = UnwrapData(response);
                if (response.Code is 0 or 200 && responseData?["energyData"] != null)
                {
                    refreshedResponse = response;
                    break;
                }

                if (response.Code == 220)
                    break;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // refresh 失败时退回 getData
            }
        }

        if (refreshedResponse == null)
        {
            foreach (var headers in variants)
            {
                var response = await HttpUtil.SendAsync(
                    HttpMethod.Post, Base + "/gamer/widget/game3/getData", headers,
                    formBody: getForm, cancellationToken: cancellationToken).ConfigureAwait(false);
                lastCode = response.Code;
                lastMessage = response.Message;
                if (response.Code is 0 or 200 && UnwrapData(response) != null)
                {
                    fallbackResponse = response;
                    break;
                }

                if (response.Code == 220)
                    break;
            }
        }

        var dataResponse = refreshedResponse ?? fallbackResponse;
        if (dataResponse == null)
        {
            if (lastCode == 220)
                return (InfoState.AuthExpired, "库街区登录已过期，请在库街区社区页重新登录");
            var detail = string.IsNullOrWhiteSpace(lastMessage) ? $"code {lastCode}" : $"{lastMessage}（code {lastCode}）";
            return (InfoState.Error, "读取鸣潮便笺失败：" + detail);
        }

        var data = UnwrapData(dataResponse);
        ParseWuwaWidget(data, snapshot);
        if (snapshot.Resources.Count == 0 && snapshot.Activities.Count == 0)
            return (InfoState.Error, "鸣潮便笺未返回可识别字段");
        return (InfoState.Ok, string.Empty);
    }

    private async Task<(InfoState State, string Error)> FillPgrInfoAsync(
        AccountRecord account, RoleInfo role, GameInfoSnapshot snapshot, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(account.Secret("token")))
            return (InfoState.AuthExpired, "缺少库街区 Token，请重新登录");

        var did = account.MetaValue("kuroDid");
        if (string.IsNullOrWhiteSpace(did))
        {
            did = Guid.NewGuid().ToString().ToUpperInvariant();
            account.Meta["kuroDid"] = did;
        }

        var deviceCode = DeviceCodeOf(account);
        var token = account.Secret("token");
        var serverId = role.Region;
        var roleId = role.Uid;
        if (string.IsNullOrWhiteSpace(roleId) || string.IsNullOrWhiteSpace(serverId))
            return (InfoState.Error, "角色信息不完整，请先校验登录态刷新角色");

        var form = $"gameId=2&type=2&serverId={Uri.EscapeDataString(serverId)}&roleId={Uri.EscapeDataString(roleId)}";
        var variants = new List<Dictionary<string, string>>();
        if (IsH5Account(account))
        {
            var h5 = H5Headers(account);
            h5["did"] = did;
            variants.Add(h5);
        }

        // 战双小组件参考实现使用 App 请求头（source=android, version=2.2.1），再兜底 iOS 3.5.0。
        variants.Add(AuthHeaders(account));
        variants.Add(InfoBaseHeaders(deviceCode, token, did, string.Empty));

        ApiResponse? dataResponse = null;
        var lastCode = -1;
        var lastMessage = string.Empty;
        foreach (var headers in variants)
        {
            var response = await HttpUtil.SendAsync(
                HttpMethod.Post, Base + "/gamer/widget/game2/getData", headers,
                formBody: form, cancellationToken: cancellationToken).ConfigureAwait(false);
            lastCode = response.Code;
            lastMessage = response.Message;
            if (response.Code is 0 or 200 && UnwrapData(response) != null)
            {
                dataResponse = response;
                break;
            }

            if (response.Code == 220)
                break;
        }

        if (dataResponse == null)
        {
            if (lastCode == 220)
                return (InfoState.AuthExpired, "库街区登录已过期，请在库街区社区页重新登录");
            var detail = string.IsNullOrWhiteSpace(lastMessage) ? $"code {lastCode}" : $"{lastMessage}（code {lastCode}）";
            return (InfoState.Error, "读取战双便笺失败：" + detail);
        }

        var data = UnwrapData(dataResponse);
        var action = data?["actionData"];
        if (action == null)
            return (InfoState.Error, "战双便笺未返回可识别字段");

        int? current = ReadIntOrNull(action["cur"]);
        int? total = ReadIntOrNull(action["total"]);
        if (!total.HasValue || total.Value <= 0)
        {
            var value = Str(action, "value");
            var slash = value.IndexOf('/');
            if (slash > 0 && int.TryParse(value[..slash].Trim(), out var curParsed) &&
                int.TryParse(value[(slash + 1)..].Trim(), out var totalParsed) && totalParsed > 0)
            {
                current = curParsed;
                total = totalParsed;
            }
        }

        if (!current.HasValue || !total.HasValue || total.Value <= 0)
        {
            snapshot.Resources.Add(new ResourceStat
            {
                Label = "血清",
                Current = current,
                Max = total,
                Detail = "接口未返回血清字段（actionData.cur / total）",
                IsPrimary = true,
            });
            return (InfoState.Partial, "战双便笺未返回可识别的血清数据");
        }

        var localNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var serverNow = (long)ReadInt(data["serverTime"]);
        var refreshAt = (long)ReadInt(action["refreshTimeStamp"]);
        if (serverNow > 0)
        {
            // 库街区服务器时间偶有偏差，与本地相差超过 10 分钟时按本地时间校正。
            var diff = localNow - serverNow;
            if (diff >= 600 || diff <= -600)
            {
                serverNow = localNow;
                refreshAt += diff;
            }
        }
        else
        {
            serverNow = localNow;
        }

        var recoverSeconds = current.Value >= total.Value ? 0 : (int)Math.Max(0, refreshAt - serverNow);
        snapshot.Resources.Add(new ResourceStat
        {
            Label = "血清",
            Current = Math.Max(0, current.Value),
            Max = total.Value,
            RecoverSeconds = recoverSeconds,
            IsPrimary = true,
        });

        snapshot.State = InfoState.Ok;
        snapshot.Error = string.Empty;
        return (InfoState.Ok, string.Empty);
    }

    private static Dictionary<string, string> InfoBaseHeaders(string deviceCode, string token, string did, string bat)
        => new()
        {
            ["Accept"] = "application/json, text/plain, */*",
            ["Content-Type"] = "application/x-www-form-urlencoded; charset=utf-8",
            ["User-Agent"] = InfoIosUa,
            ["source"] = "ios",
            ["version"] = InfoVersion,
            ["devCode"] = deviceCode,
            ["did"] = did,
            ["b-at"] = bat,
            ["token"] = token,
        };

    private static JsonNode? UnwrapData(ApiResponse response)
    {
        var data = response.Json?["data"];
        if (data is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text))
        {
            try
            {
                return JsonNode.Parse(text);
            }
            catch
            {
                return data;
            }
        }

        return data;
    }

    private static bool NeedsWuwaRefresh(JsonNode? data)
    {
        var energy = data?["energyData"];
        if (energy == null)
            return false;
        var cur = ReadInt(energy["cur"]);
        var total = ReadInt(energy["total"]);
        var refresh = ReadLongOrNull(energy["refreshTimeStamp"]) ?? 0;
        if (total <= 0 || refresh <= 0)
            return true;
        var snapAtMs = refresh * 1000 - (long)(total - cur) * EnergyStepMs;
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - snapAtMs > 5 * 60 * 1000;
    }

    private static void ParseWuwaWidget(JsonNode? data, GameInfoSnapshot snapshot)
    {
        if (data == null)
            return;

        var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        if (data["energyData"] is JsonObject energy)
        {
            var cur = ReadIntOrNull(energy["cur"]);
            var total = ReadIntOrNull(energy["total"]);
            var name = Str(energy, "name");
            var refresh = ReadLongOrNull(energy["refreshTimeStamp"]) ?? 0;
            if (cur.HasValue && total.HasValue && total.Value > 0)
            {
                // 只展示接口返回的 cur 原值。按 energyData/refreshTimeStamp 与 6 分钟一级外推
                // 只能在本地有明确“推算/约”标识且不冒充实测时展示；此处直接不外推。
                var recoverSeconds = 0;
                var detail = "接口原值，未本地外推";
                if (cur.Value < total.Value)
                {
                    if (refresh > nowSec)
                    {
                        var remaining = refresh - nowSec;
                        recoverSeconds = (int)Math.Min(remaining, int.MaxValue);
                    }
                    else if (refresh > 0)
                        detail += "；接口的 refreshTimeStamp 已过期，待重新同步";
                    else
                        detail += "；接口未返回有效 refreshTimeStamp，无法确认回满时间";
                }

                snapshot.Resources.Add(new ResourceStat
                {
                    Label = string.IsNullOrWhiteSpace(name) ? "结晶波片" : name,
                    Current = cur.Value,
                    Max = total.Value,
                    RecoverSeconds = recoverSeconds,
                    Detail = detail,
                    IsPrimary = true,
                });
            }
            else
            {
                snapshot.Resources.Add(new ResourceStat
                {
                    Label = string.IsNullOrWhiteSpace(name) ? "结晶波片" : name,
                    Current = cur,
                    Max = total,
                    Detail = "接口未返回结晶波片字段（energyData.cur / total）",
                    IsPrimary = true,
                });
            }
        }

        if (data["storeEnergyData"] is JsonObject store)
        {
            var total = ReadIntOrNull(store["total"]);
            if (total.HasValue && total.Value > 0)
            {
                var name = Str(store, "name");
                var storeCur = ReadIntOrNull(store["cur"]);
                snapshot.Resources.Add(new ResourceStat
                {
                    Label = string.IsNullOrWhiteSpace(name) ? "结晶波片存储" : name,
                    Current = storeCur,
                    Max = total.Value,
                    Detail = storeCur.HasValue ? string.Empty : "接口未返回存储波片当前值",
                });
            }
        }

        void AddProgress(string key, string defaultLabel, string period)
        {
            if (data[key] is not JsonObject node)
                return;
            var total = ReadInt(node["total"]);
            if (total <= 0)
                return;
            var cur = ReadInt(node["cur"]);
            var name = Str(node, "name");
            // 仅映射已核对过用途的图标；冥歌海墟暂无可靠图标，不添加图标位。
            var iconKey = key switch
            {
                "livenessData" => "ww_active",
                "towerData" => "ww_tower",
                "weeklyData" => "ww_weekly",
                _ => string.Empty,
            };
            snapshot.Activities.Add(new ProgressStat
            {
                Label = string.IsNullOrWhiteSpace(name) ? defaultLabel : name,
                Current = cur,
                Max = total,
                Period = period,
                // cur/total 是玩法进度或计数；达到上限只说明进度达标，公开接口未确认奖励领取。
                Kind = key is "weeklyData" or "weeklyRougeData" or "weeklyFrameData" or "slashTowerData"
                    ? ProgressKind.Counter : ProgressKind.Accumulation,
                Completed = false,
                IconKey = iconKey,
            });
        }

        AddProgress("livenessData", "日活跃度", "每日");
        AddProgress("weeklyData", "周本", "每周");
        AddProgress("weeklyRougeData", "冥歌海墟", "每周");
        AddProgress("weeklyFrameData", "周常挑战", "每周");
        AddProgress("towerData", "逆境深塔", "周期");
        AddProgress("slashTowerData", "冥歌海墟", "周期");

        if (data["battlePassData"] is JsonArray bp && bp.Count > 0)
        {
            var level = ReadInt(bp[0]?["cur"]);
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "通行证等级",
                Period = "长期",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = $"等级 {level}",
                IconKey = "ww_battlepass",
            });
            if (bp.Count > 1 && bp[1] is JsonObject exp)
            {
                var expTotal = ReadInt(exp["total"]);
                if (expTotal > 0)
                {
                    var expCur = ReadInt(exp["cur"]);
                    snapshot.Activities.Add(new ProgressStat
                    {
                        Label = "通行证经验",
                        Current = expCur,
                        Max = expTotal,
                        Period = "长期",
                        Kind = ProgressKind.Accumulation,
                        Completed = false,
                        IconKey = "ww_battlepass",
                    });
                }
            }
        }
    }

    private async Task<List<ProgressStat>> QueryWuwaEventsAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var events = new List<ProgressStat>();
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = "application/x-www-form-urlencoded;charset=UTF-8",
            ["User-Agent"] = InfoIosUa,
            ["source"] = "h5",
            ["version"] = InfoVersion,
            ["devCode"] = DeviceCodeOf(account),
            ["wiki_type"] = "9",
        };
        var response = await HttpUtil.SendAsync(
            HttpMethod.Post, Base + "/wiki/core/homepage/getPage", headers,
            formBody: string.Empty, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (response.Code is not (0 or 200))
            return events;

        if (response.Json?["data"]?["contentJson"]?["sideModules"] is not JsonArray modules)
            return events;

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var waBannerCandidates = new List<(ProgressStat Banner, string MainEntryId, List<string> EntryIds)>();
        foreach (var module in modules)
        {
            if (module is not JsonObject mod)
                continue;
            var title = Str(mod, "title");
            var type = Str(mod, "type");
            if (type == "events-side" && mod["content"] is JsonObject content && content["tabs"] is JsonArray tabs)
            {
                // 库街区主页只给 sideModule.type 与正式栏目名；用精确契约把官方唤取栏目映射为显式枚举。
                // 旧实现按标题是否含有角色/武器子串来归类，标题出现“角色养成”之类也会误收为卡池，已废弃。
                var bannerType = ResolveWuwaBannerType(type, title);
                var isBanner = bannerType != BannerPoolType.Unspecified;
                var period = bannerType switch
                {
                    BannerPoolType.Character => "角色卡池",
                    BannerPoolType.Weapon => "武器卡池",
                    _ => title,
                };
                foreach (var tab in tabs)
                {
                    if (tab is not JsonObject tabObj)
                        continue;
                    var name = Str(tabObj, "name");
                    var range = tabObj["countDown"]?["dateRange"] as JsonArray;
                    var start = ParseKuroTime(range?.ElementAtOrDefault(0)?.ToString());
                    var end = ParseKuroTime(range?.ElementAtOrDefault(1)?.ToString());
                    // 仅明确已过期才跳过；时间字段缺失的官方栏仍保留，由 BannerCatalog 标为「时间待确认」。
                    if (name.Length == 0 || (end > 0 && end <= now))
                        continue;
                    var banner = string.Empty;
                    var linkedEntryIds = new List<string>();
                    if (tabObj["imgs"] is JsonArray imgs && imgs.Count > 0)
                    {
                        var first = imgs[0];
                        banner = first is JsonObject imgObj
                            ? FirstNonEmptyStr(Str(imgObj, "img"), Str(imgObj, "url"), Str(imgObj, "image"), Str(imgObj, "picUrl"))
                            : first?.ToString() ?? string.Empty;
                        foreach (var imgNode in imgs)
                        {
                            if (imgNode is not JsonObject linkedImage) continue;
                            var entryId = linkedImage["linkConfig"] is JsonObject link
                                ? link["entryId"]?.ToString()?.Trim() ?? string.Empty
                                : string.Empty;
                            if (entryId.Length > 0 && !linkedEntryIds.Contains(entryId, StringComparer.Ordinal))
                                linkedEntryIds.Add(entryId);
                        }
                    }
                    if (banner.Length == 0)
                        banner = FirstNonEmptyStr(Str(tabObj, "img"), Str(tabObj, "icon"), Str(tabObj, "contentUrl"), Str(tabObj, "cover"));
                    var bannerStat = new ProgressStat
                    {
                        Label = name,
                        Period = period,
                        Section = isBanner ? ProgressSection.Banner : ProgressSection.Activity,
                        BannerType = bannerType,
                        Kind = ProgressKind.Status,
                        Detail = start > now ? "即将开始" : isBanner ? (end > 0 || start > 0 ? "开放中" : "时间待确认") : "进行中",
                        StartTimestamp = start,
                        EndTimestamp = end,
                        IconUrl = InfoText.NormalizeImageUrl(banner),
                    };
                    events.Add(bannerStat);
                    if (isBanner && linkedEntryIds.Count > 0)
                        waBannerCandidates.Add((bannerStat, linkedEntryIds[0], linkedEntryIds));
                }
            }
            else if (type == "hot-content-side" && mod["content"] is JsonArray items)
            {
                foreach (var item in items)
                {
                    if (item is not JsonObject obj)
                        continue;
                    var name = Str(obj, "title").Trim();
                    var range = obj["countDown"]?["dateRange"] as JsonArray;
                    var start = ParseKuroTime(range?.ElementAtOrDefault(0)?.ToString());
                    var end = ParseKuroTime(range?.ElementAtOrDefault(1)?.ToString());
                    if (name.Length == 0 || (end > 0 && end <= now))
                        continue;
                    var cover = FirstNonEmptyStr(
                        Str(obj, "contentUrl"), Str(obj, "img"), Str(obj, "image"), Str(obj, "cover"),
                        Str(obj, "coverUrl"), Str(obj, "picUrl"), Str(obj, "imgUrl"));
                    events.Add(new ProgressStat
                    {
                        Label = name,
                        Period = "活动",
                        Kind = ProgressKind.Status,
                        Detail = start > now ? "即将开始" : "进行中",
                        StartTimestamp = start,
                        EndTimestamp = end,
                        IconUrl = InfoText.NormalizeImageUrl(cover),
                    });
                }
            }
        }

        if (waBannerCandidates.Count > 0)
            await EnrichWuwaOfficialBannersAsync(waBannerCandidates, cancellationToken).ConfigureAwait(false);

        return events
            .OrderBy(e => e.EndTimestamp > 0 ? e.EndTimestamp : long.MaxValue)
            .ToList();
    }

    /// <summary>
    /// 库街区官方 wiki 补全：主页唤取轮播的每个图标 linkConfig.entryId 指向官方图鉴条目。
    /// 角色/武器目录（catalogueId 1105 / 1106）给出每条目的正式全名；角色/武器的条目详情再给无星级角标的官方立绘。
    /// 只解析官方 HTTPS 图片域，失败保留主页原有卡池名、时间与封面，名单为空不猜；不访问第三方站。
    /// </summary>
    private static async Task EnrichWuwaOfficialBannersAsync(
        List<(ProgressStat Banner, string MainEntryId, List<string> EntryIds)> candidates,
        CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>
        {
            ["User-Agent"] = DesktopUa,
            ["wiki_type"] = "9",
        };
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(18));
        var ct = budget.Token;
        async Task<ApiResponse?> FetchAsync(string path, string form)
        {
            try
            {
                var response = await HttpUtil.SendAsync(HttpMethod.Post, Base + path, headers, formBody: form,
                    cancellationToken: ct).ConfigureAwait(false);
                return response.Code is 0 or 200 ? response : null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return null;
            }
            catch
            {
                return null;
            }
        }

        try
        {
            var entriesById = new Dictionary<string, WuwaCatalogueEntry>(StringComparer.Ordinal);
            var wanted = candidates.Select(c => c.Banner.BannerType).Distinct().ToList();
            foreach (var type in wanted)
            {
                var catalogue = type == BannerPoolType.Character ? "1105" : type == BannerPoolType.Weapon ? "1106" : string.Empty;
                if (catalogue.Length == 0) continue;
                var listed = await FetchAsync("/wiki/core/catalogue/item/getPage",
                    $"catalogueId={catalogue}&page=1&limit=1000").ConfigureAwait(false);
                if (listed == null) continue;
                foreach (var official in WuwaOfficialWiki.ReadCatalogueEntries(listed.Json))
                    entriesById[official.EntryId] = official;
            }

            foreach (var candidate in candidates)
            {
                var resolved = candidate.EntryIds
                    .Select(id => entriesById.TryGetValue(id, out var value) ? value : null)
                    .OfType<WuwaCatalogueEntry>().ToList();
                var names = resolved.Select(e => e.Name)
                    .Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
                if (names.Count > 0)
                {
                    candidate.Banner.FeaturedNames = names;
                    // 同一轮 getPage 的官方 content.star；任一名字缺星级则 Builder 返回空，界面不显示未分级单行。
                    candidate.Banner.FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(resolved.Select(e =>
                        (e.Name, e.Rarity, candidate.Banner.BannerType)));
                }

                if (candidate.MainEntryId.Length == 0) continue;
                var detail = await FetchAsync("/wiki/core/catalogue/item/getEntryDetail",
                    "id=" + Uri.EscapeDataString(candidate.MainEntryId)).ConfigureAwait(false);
                if (detail == null) continue;
                var officialName = WuwaOfficialWiki.ReadEntryName(detail.Json);
                if (candidate.Banner.FeaturedNames.Count == 0 && officialName.Length > 0)
                {
                    candidate.Banner.FeaturedNames = new List<string> { officialName };
                    // 详情接口只用作单名兜底时尚未取得官方星级；不把唯一名字擅自标成五星。
                    candidate.Banner.FeaturedNameGroups = new List<FeaturedNameGroup>();
                }
                var cleanArt = WuwaOfficialWiki.ReadCleanArtwork(detail.Json, candidate.Banner.BannerType);
                if (cleanArt.Length > 0) candidate.Banner.IconUrl = cleanArt;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 官方 wiki 补全属于非关键路径：保留已经取得的主页卡池数据，不用占位名或假图替代。
        }
    }

    /// <summary>
    /// 鸣潮库街区 wiki 的显式卡池契约。只有 events-side 的官方「角色活动唤取 / 武器活动唤取」
    /// 两个完整栏目名才是卡池；不做子串/模糊匹配，未知栏目保留为普通活动（类型未注明）。
    /// 栏目名是接口目前唯一的语义字段，所以在摄入边界收敛；ProgressStat 之后的流转只看枚举。
    /// </summary>
    public static BannerPoolType ResolveWuwaBannerType(string moduleType, string? title)
    {
        if (!string.Equals(moduleType, "events-side", StringComparison.Ordinal))
            return BannerPoolType.Unspecified;
        return (title ?? string.Empty).Trim() switch
        {
            "角色活动唤取" => BannerPoolType.Character,
            "武器活动唤取" => BannerPoolType.Weapon,
            _ => BannerPoolType.Unspecified,
        };
    }

    private static long ParseKuroTime(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return 0;
        if (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var local))
            return new DateTimeOffset(local, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
        return 0;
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
                var roleError = $"{gameName}：{Describe(response, "角色列表查询失败")}";
                var roleKind = RefreshHealthLedger.ClassifyMessage($"{roleError} {response.Code}");
                // 风控/限流/鉴权失效时立即停止后续 gameId 查询，不能把一轮角色查询变成无效凭据或受限请求的连续探测。
                if (IsTerminalFailure(roleKind) || response.Code is 429 or 403)
                    return (false, roleError, new List<KuroRole>());
                errors.Add(roleError);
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

    private static string FirstNonEmptyStr(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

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
