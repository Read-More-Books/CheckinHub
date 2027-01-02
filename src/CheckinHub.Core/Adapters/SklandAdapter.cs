using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 森空岛（明日方舟 / 明日方舟：终末地）。
/// 登录：
///   · 扫码：hypergryph 扫码（gen_scan/login → scan_status → token_by_scan_code → oauth2/grant → generate_cred_by_code）
///   · 手机号：send_phone_code → token_by_phone_code → oauth2/grant → generate_cred_by_code
///   所有登录方式最后都落到同一套鹰角 login token + 森空岛 cred；cred/token 过期时用保存的鹰角 token 自动重新换取。
/// 签到：
///   · 明日方舟：POST /api/v1/game/attendance  body {"uid":角色uid,"gameId":区服/渠道id}
///   · 终末地：POST /web/v1/game/endfield/attendance（空 JSON，header sk-game-role: 3_{roleId}_{serverId}）；
///     已签到时用 GET 同地址 ?gameId=3&roleId=..&serverId=.. 读当日奖励。
///   · 登岛检票（账号级、每个版面每天一次，与是否绑定角色无关）：
///     GET /api/v1/score/ischeckin?gameIds=1&gameIds=3... 查各版面 checked；
///     未检票的版面 POST /api/v1/score/checkin body {"gameId":"<版面id>"}。
///     版面：1 明日方舟、2 来自星尘、3 明日方舟：终末地、4 泡姆泡姆、100 纳斯特港、101 开拓芯。
/// 签名：md5(hmac_sha256(token, path + query + body + timestamp + headerJson))，timestamp 用服务器 Date 头校准。
/// </summary>
public sealed class SklandAdapter : ICommunityAdapter, IPhoneLoginAdapter, IGameInfoProvider
{
    private const string AsBase = "https://as.hypergryph.com";
    private const string ZonaiBase = "https://zonai.skland.com";
    private const string AppCode = "4ca99fa6b56cc2ba";

    private const string SignVersion = "1.0.0";

    private const string UserAgent =
        "Skland/1.32.1 (com.hypergryph.skland; build:103201004; Android 33; ) Okhttp/4.11.0";

    private static readonly Regex AuthExpiredPattern = new(
        "用户未登录|登录(状态)?(已)?失效|token.*(无效|过期)|凭证.*(无效|过期)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly IDeviceIdSource? _deviceIds;

    private long _clockOffsetMs;

    public SklandAdapter(IDeviceIdSource? deviceIds = null)
    {
        _deviceIds = deviceIds;
    }

    public Community Community => Community.Skland;

    public bool SupportsQrLogin => true;

    public bool RequiresCaptcha => false;

    public string ImportHint =>
        "森空岛推荐直接「扫码登录」或「手机号登录」。\n" +
        "如需手动导入：粘贴森空岛登录返回的 JSON {\"cred\":\"...\",\"token\":\"...\"}（可选 did），\n" +
        "或只粘贴鹰角登录 token（32 位 hex / JWT），会自动换取森空岛凭据并补齐设备信息。";

    public bool IsGameSupported(string gameKey, string gameName)
    {
        if (gameKey is "arknights" or "endfield")
            return true;
        return gameName.Contains("终末地", StringComparison.Ordinal)
               || gameName.Contains("明日方舟", StringComparison.Ordinal);
    }

    // ---------------- 手机号登录 ----------------

    public async Task<PhoneLoginSession> SendPhoneCodeAsync(string phone, string? captchaJson, CancellationToken cancellationToken)
    {
        var mobile = (phone ?? string.Empty).Trim();
        if (!Regex.IsMatch(mobile, @"^1\d{10}$"))
            throw new InvalidOperationException("请输入正确的 11 位手机号");

        // 设备指纹超时或接口无响应都要在几秒内给出明确失败原因，方便用户直接重试。
        var dId = await AcquireDeviceIdAsync(cancellationToken, false, requireReal: true).ConfigureAwait(false);
        var body = JsonSerializer.Serialize(new { phone = mobile, type = 2 });
        var response = await WithTimeoutAsync(
            PostAsAsync($"{AsBase}/general/v1/send_phone_code", body, dId, cancellationToken),
            15, "发送短信超时，请检查网络后重试", cancellationToken).ConfigureAwait(false);
        if (IsInvalidDevice(response))
        {
            dId = await AcquireDeviceIdAsync(cancellationToken, true, requireReal: true).ConfigureAwait(false);
            response = await WithTimeoutAsync(
                PostAsAsync($"{AsBase}/general/v1/send_phone_code", body, dId, cancellationToken),
                15, "发送短信超时，请检查网络后重试", cancellationToken).ConfigureAwait(false);
        }

        if (ReadInt(response.Json?["status"]) != 0)
        {
            var detail = Describe(response);
            if (detail.Contains("人机验证", StringComparison.Ordinal) || ReadInt(response.Json?["status"]) == 1)
                throw new InvalidOperationException($"短信发送失败：{detail}。请稍后重试，或在森空岛 App 内完成验证后再试");
            throw new InvalidOperationException($"短信发送失败：{detail}");
        }

        return new PhoneLoginSession
        {
            Phone = mobile,
            DeviceCode = dId,
            ExpiresAt = DateTimeOffset.Now.AddMinutes(10),
        };
    }

    public async Task<AccountRecord> LoginByPhoneAsync(PhoneLoginSession session, string code, CancellationToken cancellationToken)
    {
        var mobile = (session.Phone ?? string.Empty).Trim();
        var smsCode = (code ?? string.Empty).Trim();
        if (!Regex.IsMatch(mobile, @"^1\d{10}$"))
            throw new InvalidOperationException("手机号格式错误，请重新获取验证码");
        if (!Regex.IsMatch(smsCode, @"^\d{4,8}$"))
            throw new InvalidOperationException("验证码格式错误，请输入短信中的数字验证码");
        if (session.ExpiresAt <= DateTimeOffset.Now)
            throw new InvalidOperationException("本次验证码已超时，请重新获取");

        var dId = string.IsNullOrEmpty(session.DeviceCode)
            ? await AcquireDeviceIdAsync(cancellationToken, false, requireReal: true).ConfigureAwait(false)
            : session.DeviceCode;
        var body = JsonSerializer.Serialize(new { phone = mobile, code = smsCode });
        var response = await WithTimeoutAsync(
            PostAsAsync($"{AsBase}/user/auth/v2/token_by_phone_code", body, dId, cancellationToken),
            15, "登录超时，请检查网络后重试", cancellationToken).ConfigureAwait(false);
        if (IsInvalidDevice(response))
        {
            dId = await AcquireDeviceIdAsync(cancellationToken, true, requireReal: true).ConfigureAwait(false);
            response = await WithTimeoutAsync(
                PostAsAsync($"{AsBase}/user/auth/v2/token_by_phone_code", body, dId, cancellationToken),
                15, "登录超时，请检查网络后重试", cancellationToken).ConfigureAwait(false);
        }

        var token = Str(response.Json?["data"]?["token"]);
        if (ReadInt(response.Json?["status"]) != 0 || token.Length == 0)
            throw new InvalidOperationException($"验证码登录失败：{Describe(response)}");

        return await WithTimeoutAsync(
            ExchangeTokenAsync(token, dId, cancellationToken),
            20, "登录超时，请检查网络后重试", cancellationToken).ConfigureAwait(false);
    }

    // ---------------- 扫码登录 ----------------

    public async Task<QrLoginSession> BeginQrLoginAsync(CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>
        {
            ["Origin"] = "https://user.hypergryph.com",
            ["Referer"] = "https://user.hypergryph.com/",
            ["User-Agent"] = HttpUtil.BrowserUserAgent,
        };

        var response = await HttpUtil.PostJsonAsync(
            $"{AsBase}/general/v1/gen_scan/login",
            JsonSerializer.Serialize(new { appCode = AppCode }),
            headers,
            cancellationToken);

        var status = ReadInt(response.Json?["status"]);
        var scanId = Str(response.Json?["data"]?["scanId"]);
        var scanUrl = Str(response.Json?["data"]?["scanUrl"]);

        if (status != 0 || string.IsNullOrEmpty(scanId))
            throw new InvalidOperationException($"二维码创建失败：{Describe(response)}");

        return new QrLoginSession
        {
            Id = scanId,
            QrContent = string.IsNullOrEmpty(scanUrl)
                ? $"hypergryph://scan_login?scanId={Uri.EscapeDataString(scanId)}"
                : scanUrl,
            Hint = "打开「森空岛」App → 扫一扫 → 确认登录",
            State = scanId,
        };
    }

    public async Task<QrPollResult> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken)
    {
        var scanId = (string)session.State!;
        var headers = new Dictionary<string, string>
        {
            ["Origin"] = "https://user.hypergryph.com",
            ["Referer"] = "https://user.hypergryph.com/",
            ["User-Agent"] = HttpUtil.BrowserUserAgent,
        };

        var response = await HttpUtil.GetAsync(
            $"{AsBase}/general/v1/scan_status?scanId={Uri.EscapeDataString(scanId)}", headers, cancellationToken);

        var status = ReadInt(response.Json?["status"]);
        switch (status)
        {
            case 100:
                return QrPollResult.Of(QrPollState.Pending, "等待扫码…");
            case 101:
                return QrPollResult.Of(QrPollState.Scanned, "已扫码，请在手机上确认登录");
            case 102:
                return QrPollResult.Of(QrPollState.Expired, "二维码已失效，请刷新");
            case 0:
                var scanCode = Str(response.Json?["data"]?["scanCode"]);
                if (string.IsNullOrEmpty(scanCode))
                    return QrPollResult.Of(QrPollState.Failed, "登录确认成功，但未返回授权码");
                return QrPollResult.Of(QrPollState.Confirmed, "登录成功", scanCode);
            default:
                return QrPollResult.Of(QrPollState.Pending, response.Json?["msg"]?.ToString() ?? "等待扫码…");
        }
    }

    public async Task<AccountRecord> CompleteQrLoginAsync(
        QrLoginSession session, QrPollResult result, CancellationToken cancellationToken)
    {
        var scanCode = (string)result.Payload!;

        var tokenResponse = await HttpUtil.PostJsonAsync(
            $"{AsBase}/user/auth/v1/token_by_scan_code",
            JsonSerializer.Serialize(new { scanCode }),
            JsonHeaders(),
            cancellationToken);
        var token = Str(tokenResponse.Json?["data"]?["token"]);
        if (string.IsNullOrEmpty(token))
            throw new InvalidOperationException($"扫码授权失败：{Describe(tokenResponse)}");

        return await ExchangeTokenAsync(token, null, cancellationToken).ConfigureAwait(false);
    }

    // ---------------- 鹰角 token → 森空岛 cred ----------------

    private async Task<bool> TryRefreshCredAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        try
        {
            var headers = DeviceHeaders(account.Secret("did"));
            headers["cred"] = account.Secret("cred");
            var response = await HttpUtil.GetAsync($"{ZonaiBase}/web/v1/auth/refresh", headers, cancellationToken).ConfigureAwait(false);
            var code = ReadInt(response.Json?["code"]);
            var cred = Str(response.Json?["data"]?["cred"]);
            var token = Str(response.Json?["data"]?["token"]);
            if (code == 0 && token.Length > 0)
            {
                account.Secrets["token"] = token;
                if (cred.Length > 0)
                    account.Secrets["cred"] = cred;
                return true;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // 刷新失败时由上层用鹰角 token 重新换取
        }

        return false;
    }

    private async Task<AccountRecord> ExchangeTokenAsync(string hgToken, string? deviceId, CancellationToken cancellationToken)
    {
        var dId = string.IsNullOrEmpty(deviceId)
            ? await AcquireDeviceIdAsync(cancellationToken, false).ConfigureAwait(false)
            : deviceId!;

        var grantBody = JsonSerializer.Serialize(new { appCode = AppCode, token = hgToken, type = 0 });
        var grant = await PostAsAsync($"{AsBase}/user/oauth2/v2/grant", grantBody, dId, cancellationToken).ConfigureAwait(false);
        if (IsInvalidDevice(grant))
        {
            dId = await AcquireDeviceIdAsync(cancellationToken, true).ConfigureAwait(false);
            grant = await PostAsAsync($"{AsBase}/user/oauth2/v2/grant", grantBody, dId, cancellationToken).ConfigureAwait(false);
        }

        var grantCode = Str(grant.Json?["data"]?["code"]);
        if (ReadInt(grant.Json?["status"]) != 0 || string.IsNullOrEmpty(grantCode))
            throw new InvalidOperationException($"授权码换取失败：{Describe(grant)}");

        var credBody = JsonSerializer.Serialize(new { code = grantCode, kind = 1 });
        var credResponse = await PostAsAsync($"{ZonaiBase}/web/v1/user/auth/generate_cred_by_code", credBody, dId, cancellationToken).ConfigureAwait(false);
        if (IsInvalidDevice(credResponse))
        {
            dId = await AcquireDeviceIdAsync(cancellationToken, true).ConfigureAwait(false);
            credResponse = await PostAsAsync($"{ZonaiBase}/web/v1/user/auth/generate_cred_by_code", credBody, dId, cancellationToken).ConfigureAwait(false);
        }

        var code = ReadInt(credResponse.Json?["code"]);
        var cred = Str(credResponse.Json?["data"]?["cred"]);
        var credToken = Str(credResponse.Json?["data"]?["token"]);
        var userId = Str(credResponse.Json?["data"]?["userId"]);

        if (code != 0 || string.IsNullOrEmpty(cred))
            throw new InvalidOperationException($"凭据获取失败：{Describe(credResponse)}");

        var account = new AccountRecord
        {
            Community = Community.Skland,
            DisplayName = "森空岛账号",
            Identity = userId,
            Secrets = { ["cred"] = cred, ["token"] = credToken, ["did"] = dId, ["hgToken"] = hgToken },
        };

        if (credToken.Length == 0 || credToken == "invalid")
        {
            if (!await TryRefreshCredAsync(account, cancellationToken).ConfigureAwait(false))
                throw new InvalidOperationException("森空岛未返回登录凭证（token），请重试");
        }

        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken, allowReauth: false).ConfigureAwait(false);
        if (!ok)
        {
            account.Meta["roleError"] = message;
            return account;
        }

        if (bindings.Count > 0)
        {
            account.DisplayName = bindings[0].Nickname;
            account.Identity = string.IsNullOrEmpty(account.Identity) ? bindings[0].Uid : account.Identity;
            account.Roles = ToRoles(bindings);
        }

        return account;
    }

    /// <summary>森空岛 cred 过期时，用登录时保存的鹰角 token 重新换取并写回账号；成功返回 true。</summary>
    private async Task<bool> TryReauthenticateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var hgToken = account.Secret("hgToken");
        if (hgToken.Length == 0)
            return false;

        try
        {
            var fresh = await ExchangeTokenAsync(hgToken, account.Secret("did"), cancellationToken).ConfigureAwait(false);
            var cred = fresh.Secret("cred");
            var token = fresh.Secret("token");
            if (cred.Length == 0 || token.Length == 0 || token == "invalid")
                return false;

            account.Secrets["cred"] = cred;
            account.Secrets["token"] = token;
            if (fresh.Secret("did").Length > 0)
                account.Secrets["did"] = fresh.Secret("did");
            if (account.Identity.Length == 0)
                account.Identity = fresh.Identity;
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }

    // ---------------- 手动导入 ----------------

    public async Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken)
    {
        var text = (rawText ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;

        string? cred = null, token = null, did = null;
        try
        {
            var node = JsonNode.Parse(text);
            cred = Str(node?["cred"]);
            if (cred.Length == 0)
                cred = Str(node?["data"]?["cred"]);
            token = Str(node?["token"]);
            if (token.Length == 0)
                token = Str(node?["data"]?["token"]);
            did = Str(node?["did"]);
            if (did.Length == 0)
                did = Str(node?["data"]?["did"]);
        }
        catch
        {
            // 非 JSON，尝试 key=value 形式
        }

        if (string.IsNullOrEmpty(cred) || string.IsNullOrEmpty(token))
        {
            foreach (var part in text.Split(';', ',', '\n', ' '))
            {
                var idx = part.IndexOfAny(new[] { '=', ':' });
                if (idx <= 0)
                    continue;
                var key = part[..idx].Trim().ToLowerInvariant();
                var value = part[(idx + 1)..].Trim();
                if (key is "cred")
                    cred = value;
                else if (key is "token")
                    token = value;
                else if (key is "did")
                    did = value;
            }
        }

        if (string.IsNullOrEmpty(token))
            throw new InvalidOperationException("未能解析出 token，请检查粘贴内容（JSON 需要 cred 与 token）");

        if (string.IsNullOrEmpty(cred))
        {
            // 只给了鹰角登录 token：走一遍换取流程（同时会校验 token 是否有效）
            return await ExchangeTokenAsync(token, string.IsNullOrEmpty(did) ? null : did, cancellationToken).ConfigureAwait(false);
        }

        var account = new AccountRecord
        {
            Community = Community.Skland,
            DisplayName = "森空岛账号",
            Secrets =
            {
                ["cred"] = cred,
                ["token"] = token,
                ["did"] = string.IsNullOrEmpty(did) ? await AcquireDeviceIdAsync(cancellationToken, false).ConfigureAwait(false) : did!,
            },
        };

        if (token == "invalid")
            await TryRefreshCredAsync(account, cancellationToken).ConfigureAwait(false);

        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken).ConfigureAwait(false);
        if (!ok)
            throw new InvalidOperationException($"cred 校验失败：{message}");

        if (bindings.Count > 0)
        {
            account.DisplayName = bindings[0].Nickname;
            account.Identity = bindings[0].Uid;
            account.Roles = ToRoles(bindings);
        }

        return account;
    }

    // ---------------- 登录态校验 ----------------

    public async Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken).ConfigureAwait(false);
        if (!ok)
        {
            var kind = RefreshHealthLedger.ClassifyMessage(message);
            if (kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
            return SessionCheck.Fail(message, kind);
        }
        return bindings.Count > 0
            ? SessionCheck.Ok(bindings[0].Nickname, bindings[0].Uid, ToRoles(bindings))
            : SessionCheck.Ok(account.DisplayName, account.Identity, account.Roles);
    }

    private List<RoleInfo> ToRoles(IEnumerable<Binding> bindings) => bindings
        .Select(b => new RoleInfo
        {
            Game = b.AppName,
            GameKey = b.AppCode,
            Name = string.IsNullOrEmpty(b.Nickname) ? b.Uid : b.Nickname,
            Uid = b.Uid,
            Server = b.ServerName,
            Region = b.ServerId,
            Selected = IsGameSupported(b.AppCode, b.AppName),
        })
        .ToList();

    // ---------------- 签到 ----------------

    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var outcomes = new List<CheckinOutcome>();
        try
        {
            var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken).ConfigureAwait(false);
            if (!ok)
            {
                outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, message));
                account.LastCheckinSummary = message;
                return outcomes;
            }

            if (bindings.Count == 0)
            {
                outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, "该账号未绑定森空岛游戏角色"));
                account.LastCheckinSummary = Summarize(outcomes);
                return outcomes;
            }

            var outcomesBeforeSelect = outcomes.Count;
            var selected = await SelectBindingsAsync(account, bindings, outcomes, cancellationToken).ConfigureAwait(false);
            if (selected.Count == 0 && outcomes.Count == outcomesBeforeSelect)
            {
                const string none = "未选择要签到的游戏（请右键账号或点击「选择游戏」勾选）";
                outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, none));
                account.LastCheckinSummary = Summarize(outcomes);
                return outcomes;
            }

            // 登岛检票只针对本次勾选且支持的游戏版面执行；未勾选的游戏不查询、不检票。
            var boards = selected
                .Where(b => IsGameSupported(b.AppCode, b.AppName))
                .Select(TicketBoardFor)
                .Where(b => b != null)
                .Select(b => b!.Value)
                .Distinct()
                .ToList();
            if (boards.Count > 0)
            {
                try
                {
                    await CheckinTicketBoardsAsync(account, boards, outcomes, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    outcomes.Add(Outcome(account, "登岛检票", string.Join("、", boards.Select(b => b.Name)), string.Empty, false, false, "检票失败：" + ex.Message));
                }

                // 检票遇到风控/限流/登录失效后不再碰任何游戏签到接口；已完成检票仍保留。
                if (outcomes.Any(o => IsTerminalFailure(o.FailureKind)))
                {
                    account.LastCheckinSummary = Summarize(outcomes);
                    return outcomes;
                }
            }

            foreach (var binding in selected)
            {
                if (IsTerminalFailure(outcomes.LastOrDefault(o => !o.Success)?.FailureKind ?? RefreshFailureKind.None))
                {
                    outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                        "未完成 · 未自动尝试：本账号前面的请求已触发风控、限流或登录失效，本次已停止后续自动请求，请人工处理后再手动重试。"));
                    continue;
                }
                if (!IsGameSupported(binding.AppCode, binding.AppName))
                {
                    outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                        $"暂不支持「{binding.AppName}」自动签到，请在「选择游戏」中取消勾选"));
                    continue;
                }

                try
                {
                    outcomes.Add(binding.IsEndfield
                        ? await CheckinEndfieldAsync(account, binding, cancellationToken).ConfigureAwait(false)
                        : await CheckinArknightsAsync(account, binding, cancellationToken).ConfigureAwait(false));
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, "签到失败：" + ex.Message));
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, "签到失败：" + ex.Message));
        }

        account.LastCheckinSummary = Summarize(outcomes);
        return outcomes;
    }

    private async Task<List<Binding>> SelectBindingsAsync(
        AccountRecord account, List<Binding> bindings, List<CheckinOutcome> outcomes, CancellationToken cancellationToken)
    {
        // 兼容旧版本账号：用刚拉到的角色刷新保存的勾选状态（按 GameKey/Uid/Region 对齐，保留 Selected）
        if (account.Roles.Count > 0 && bindings.Count > 0)
        {
            var fresh = ToRoles(bindings);
            var merged = new List<RoleInfo>();
            foreach (var role in fresh)
            {
                var previous = account.Roles.FirstOrDefault(r =>
                    (r.Uid == role.Uid || (string.IsNullOrEmpty(r.Uid) && r.Name == role.Name))
                    && (string.IsNullOrEmpty(r.GameKey) || r.GameKey == role.GameKey)
                    && (string.IsNullOrEmpty(r.Region) || r.Region == role.Region));
                merged.Add(previous == null ? role : new RoleInfo
                {
                    Game = role.Game,
                    GameKey = role.GameKey,
                    Name = role.Name,
                    Uid = role.Uid,
                    Server = role.Server,
                    Region = role.Region,
                    Selected = previous.Selected,
                });
            }

            account.Roles = merged;
        }

        var selected = new List<Binding>();
        if (account.Roles.Count == 0)
        {
            selected.AddRange(bindings.Where(b => IsGameSupported(b.AppCode, b.AppName)));
            return selected;
        }

        foreach (var stored in account.Roles.Where(r => r.Selected))
        {
            var fresh = bindings.FirstOrDefault(b =>
                            b.Uid == stored.Uid &&
                            (string.IsNullOrEmpty(stored.GameKey) || stored.GameKey == b.AppCode) &&
                            (string.IsNullOrEmpty(stored.Region) || stored.Region == b.ServerId))
                        ?? bindings.FirstOrDefault(b =>
                            string.IsNullOrEmpty(stored.Uid) &&
                            (stored.GameKey == b.AppCode || stored.Game == b.AppName));
            if (fresh == null)
            {
                outcomes.Add(Outcome(account, "游戏签到", stored.Game, stored.Name, false, false,
                    "账号下未找到该角色（可能已换绑），请重新校验登录态"));
                continue;
            }

            if (!selected.Any(x => x.AppCode == fresh.AppCode && x.Uid == fresh.Uid && x.ServerId == fresh.ServerId))
                selected.Add(fresh);
        }

        return selected;
    }

    /// <summary>把勾选的游戏绑定映射到对应的森空岛检票版面：明日方舟 → 1，明日方舟：终末地 → 3。</summary>
    private static (string Id, string Name)? TicketBoardFor(Binding binding)
    {
        var code = binding.AppCode.ToLowerInvariant();
        if (binding.IsEndfield || code.Contains("endfield", StringComparison.Ordinal)
            || binding.AppName.Contains("终末地", StringComparison.Ordinal))
            return ("3", "明日方舟：终末地");
        if (code == "arknights" || binding.AppName.Contains("明日方舟", StringComparison.Ordinal))
            return ("1", "明日方舟");
        return null;
    }

    private async Task<CheckinOutcome> CheckinArknightsAsync(AccountRecord account, Binding binding, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(binding.ServerId) || string.IsNullOrEmpty(binding.Uid))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                "角色信息不完整（缺少区服/uid），请先校验登录态刷新角色");

        var body = HttpUtil.CompactJson(new { uid = binding.Uid, gameId = binding.ServerId });
        var response = await SendSignedWithRetryAsync(account, HttpMethod.Post, "/api/v1/game/attendance", body, null, cancellationToken).ConfigureAwait(false);
        var code = ReadInt(response.Json?["code"]);
        var msg = Str(response.Json?["message"]);

        if (code == 0)
        {
            var reward = ReadRewards(response.Json?["data"]);
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, true, false,
                "签到成功", rewards: reward);
        }

        if (code == 10001 || LooksAlreadySigned(msg))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, true, true, "今日已签到");

        if (IsRiskResponse(response))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, "签到触发平台风控或限流，已停止后续自动请求；请按官方提示人工处理后再手动重试", failureKind: RefreshFailureKind.PlatformVerificationOrRateLimit);

        if (IsAuthExpired(response))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, "登录状态已过期，需要重新登录");

        return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, $"签到失败：{Describe(response)}");
    }

    private async Task<CheckinOutcome> CheckinEndfieldAsync(AccountRecord account, Binding binding, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(binding.RoleId) || string.IsNullOrEmpty(binding.ServerId))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                "终末地角色信息不完整（缺少 roleId/serverId），请先校验登录态刷新角色");

        var extraHeaders = new Dictionary<string, string>
        {
            ["sk-game-role"] = $"3_{binding.RoleId}_{binding.ServerId}",
        };

        var response = await SendSignedWithRetryAsync(
            account, HttpMethod.Post, "/web/v1/game/endfield/attendance", "{}", extraHeaders, cancellationToken).ConfigureAwait(false);
        var code = ReadInt(response.Json?["code"]);
        var msg = Str(response.Json?["message"]);

        if (code == 0)
        {
            var reward = EndfieldRewards(response.Json?["data"]?["awardIds"], response.Json?["data"]?["resourceInfoMap"]);
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, true, false,
                "签到成功", rewards: reward);
        }

        if (code == 10001 || LooksAlreadySigned(msg))
        {
            var (alreadyMessage, alreadyRewards, alreadyProgress) =
                await TodayEndfieldRewardsAsync(account, binding, cancellationToken).ConfigureAwait(false);
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, true, true,
                alreadyMessage, rewards: alreadyRewards, progress: alreadyProgress);
        }

        if (IsRiskResponse(response))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, "签到触发平台风控或限流，已停止后续自动请求；请按官方提示人工处理后再手动重试", failureKind: RefreshFailureKind.PlatformVerificationOrRateLimit);

        if (IsAuthExpired(response))
            return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, "登录状态已过期，需要重新登录");

        return Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false, $"签到失败：{Describe(response)}");
    }

    /// <summary>登岛检票：只对本次勾选游戏对应的版面做每日检票（明日方舟 → 1，终末地 → 3）。</summary>
    private async Task CheckinTicketBoardsAsync(
        AccountRecord account,
        IReadOnlyList<(string Id, string Name)> boards,
        List<CheckinOutcome> outcomes,
        CancellationToken cancellationToken)
    {
        const string step = "登岛检票";
        var checkedBoards = new Dictionary<string, bool>();
        var query = string.Join("&", boards.Select(b => "gameIds=" + b.Id));
        var status = await SendSignedWithRetryAsync(account, HttpMethod.Get, "/api/v1/score/ischeckin?" + query, null, null, cancellationToken).ConfigureAwait(false);
        if (ReadInt(status.Json?["code"]) == 0 && status.Json?["data"]?["list"] is JsonArray list)
        {
            foreach (var item in list)
            {
                if (item == null)
                    continue;
                var id = Str(item["gameId"]);
                if (id.Length > 0)
                    checkedBoards[id] = ReadInt(item["checked"]) == 1 || IsTrue(item["checked"]);
            }
        }
        else if (IsRiskResponse(status) || IsAuthExpired(status))
        {
            outcomes.Add(IsRiskResponse(status)
                ? Outcome(account, step, "森空岛各版面", string.Empty, false, false, "检票状态查询触发平台风控或限流，本次已停止后续检票与签到", failureKind: RefreshFailureKind.PlatformVerificationOrRateLimit)
                : Outcome(account, step, "森空岛各版面", string.Empty, false, false, "登录状态已过期，需要重新登录", failureKind: RefreshFailureKind.LoginExpired));
            return;
        }
        // 状态查询失败时不做过滤，逐个 POST 让服务器判定（已检票的版面会返回对应提示）。

        for (var i = 0; i < boards.Count; i++)
        {
            var (id, name) = boards[i];
            if (checkedBoards.TryGetValue(id, out var done) && done)
            {
                outcomes.Add(Outcome(account, step, name, string.Empty, true, true, "今日已检票"));
                continue;
            }

            if (i > 0)
                await Task.Delay(2500, cancellationToken).ConfigureAwait(false);
            var body = HttpUtil.CompactJson(new { gameId = id });
            var response = await SendSignedWithRetryAsync(account, HttpMethod.Post, "/api/v1/score/checkin", body, null, cancellationToken).ConfigureAwait(false);
            var code = ReadInt(response.Json?["code"]);
            var msg = Str(response.Json?["message"]);
            if (code == 0)
                outcomes.Add(Outcome(account, step, name, string.Empty, true, false,
                    msg.Length == 0 || msg == "OK" ? "检票成功" : $"检票成功（{msg}）"));
            else if (LooksAlreadySigned(msg))
                outcomes.Add(Outcome(account, step, name, string.Empty, true, true, "今日已检票"));
            else if (IsRiskResponse(response) || IsAuthExpired(response))
            {
                outcomes.Add(IsRiskResponse(response)
                    ? Outcome(account, step, name, string.Empty, false, false, "检票触发平台风控或限流，已停止后续检票与签到", failureKind: RefreshFailureKind.PlatformVerificationOrRateLimit)
                    : Outcome(account, step, name, string.Empty, false, false, "登录状态已过期，需要重新登录", failureKind: RefreshFailureKind.LoginExpired));
                break;
            }
            else
                outcomes.Add(Outcome(account, step, name, string.Empty, false, false, "检票失败：" + Describe(response)));
        }
    }

    private async Task<(string Message, string Rewards, string Progress)> TodayEndfieldRewardsAsync(
        AccountRecord account, Binding binding, CancellationToken cancellationToken)
    {
        const string already = "今日已签到";
        try
        {
            var path = "/web/v1/game/endfield/attendance?gameId=3"
                       + $"&roleId={Uri.EscapeDataString(binding.RoleId)}&serverId={Uri.EscapeDataString(binding.ServerId)}";
            var headers = BuildSignedHeaders(account, HttpMethod.Get, path, null, new Dictionary<string, string>
            {
                ["sk-game-role"] = $"3_{binding.RoleId}_{binding.ServerId}",
            });
            var response = await HttpUtil.GetAsync(ZonaiBase + path, headers, cancellationToken).ConfigureAwait(false);
            if (ReadInt(response.Json?["code"]) != 0 || !IsTrue(response.Json?["data"]?["hasToday"]))
                return (already, string.Empty, string.Empty);
            var calendar = response.Json?["data"]?["calendar"] as JsonArray;
            JsonNode? latest = null;
            var doneCount = 0;
            if (calendar != null)
            {
                foreach (var node in calendar)
                {
                    if (node is not JsonObject item || !IsTrue(item["done"]))
                        continue;
                    doneCount++;
                    if (Str(item["awardId"]).Length > 0)
                        latest = item;
                }
            }

            var entries = new JsonArray();
            if (latest != null)
                entries.Add(latest.DeepClone());
            var reward = EndfieldRewards(entries, response.Json?["data"]?["resourceInfoMap"]);
            var progress = doneCount > 0 ? $"本月已签 {doneCount} 天" : string.Empty;
            return (already, reward, progress);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return (already, string.Empty, string.Empty);
        }
    }

    private CheckinOutcome Outcome(AccountRecord account, string step, string game, string role,
        bool success, bool already, string message, string rewards = "", string progress = "",
        RefreshFailureKind failureKind = RefreshFailureKind.None)
    {
        var kind = success ? RefreshFailureKind.None : failureKind != RefreshFailureKind.None ? failureKind : RefreshHealthLedger.ClassifyMessage(message);
        if (!success && kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
        return new()
        {
            AccountId = account.Id,
            Community = Community,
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

    private static bool IsTerminalFailure(RefreshFailureKind kind)
        => kind is RefreshFailureKind.PlatformVerificationOrRateLimit or RefreshFailureKind.LoginExpired;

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

    /// <summary>明日方舟：data.awards [{resource:{name},count}]；终末地：awardIds + resourceInfoMap。</summary>
    private static string ReadRewards(JsonNode? data)
    {
        if (data == null)
            return string.Empty;

        var parts = new List<string>();
        if (data["awards"] is JsonArray awards)
        {
            foreach (var item in awards)
            {
                if (item == null)
                    continue;
                var name = Str(item["resource"]?["name"]);
                if (string.IsNullOrEmpty(name))
                    name = Str(item["name"]);
                var count = ReadInt(item["count"]);
                if (count <= 0)
                    count = ReadInt(item["cnt"]);
                if (!string.IsNullOrEmpty(name))
                    parts.Add(count > 0 ? $"{name} ×{count}" : name);
            }
        }

        if (parts.Count == 0 && data["awardIds"] is JsonArray)
            return EndfieldRewards(data["awardIds"], data["resourceInfoMap"]);
        return string.Join("、", parts.Distinct());
    }

    private static string EndfieldRewards(JsonNode? entries, JsonNode? resourceInfoMap)
    {
        if (entries is not JsonArray list || resourceInfoMap is not JsonObject map)
            return string.Empty;

        var parts = new List<string>();
        foreach (var entry in list)
        {
            if (entry == null)
                continue;
            var id = entry is JsonObject obj
                ? FirstNonEmpty(obj, "id", "awardId")
                : Str(entry);
            if (id.Length == 0)
                continue;
            var info = map[id] as JsonObject
                       ?? map.Where(kv => kv.Value is JsonObject o && (Str(o["id"]) == id || Str(o["awardId"]) == id))
                           .Select(kv => kv.Value as JsonObject)
                           .FirstOrDefault(o => o != null);
            var name = Str(info?["name"]);
            if (name.Length == 0)
                continue;
            var count = 0;
            if (entry is JsonObject entryObject)
                count = ReadInt(entryObject["count"]);
            if (count <= 0)
                count = ReadInt(info?["count"]);
            if (count <= 0)
                count = ReadInt(info?["cnt"]);
            parts.Add(count > 0 ? $"{name} ×{count}" : name);
        }

        return string.Join("、", parts.Distinct());
    }

    // ---------------- 游戏内实时数据（明日方舟 / 终末地） ----------------

    public async Task<IReadOnlyList<GameInfoSnapshot>> QueryGameInfoAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var snapshots = new List<GameInfoSnapshot>();
        var roles = account.Roles
            .Where(r => IsArknightsRole(r) || IsEndfieldRole(r))
            .ToList();
        if (roles.Count == 0)
            return snapshots;

        foreach (var role in roles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var endfield = IsEndfieldRole(role);
            var snapshot = new GameInfoSnapshot
            {
                AccountId = account.Id,
                Community = Community,
                AccountName = account.DisplayName,
                Game = string.IsNullOrWhiteSpace(role.Game) ? (endfield ? "明日方舟：终末地" : "明日方舟") : role.Game,
                GameKey = endfield ? "endfield" : "arknights",
                RoleName = role.Name,
                Uid = role.Uid,
                Server = role.Server,
                FetchedAt = DateTimeOffset.Now,
            };

            try
            {
                if (endfield)
                {
                    if (string.IsNullOrWhiteSpace(role.Uid) || string.IsNullOrWhiteSpace(role.Region))
                    {
                        snapshot.State = InfoState.Error;
                        snapshot.Error = "终末地角色信息不完整（缺少 roleId/serverId），请先校验登录态";
                    }
                    else
                    {
                        var path = "/web/v1/game/endfield/card/detail"
                                   + $"?roleId={Uri.EscapeDataString(role.Uid)}&serverId={Uri.EscapeDataString(role.Region)}";
                        var response = await SendSignedWithRetryAsync(account, HttpMethod.Get, path, null, null, cancellationToken)
                            .ConfigureAwait(false);
                        ParseEndfieldDetail(response, snapshot);
                    }
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(role.Uid))
                    {
                        snapshot.State = InfoState.Error;
                        snapshot.Error = "明日方舟角色缺少 UID，请先校验登录态";
                    }
                    else
                    {
                        var path = "/api/v1/game/player/info?uid=" + Uri.EscapeDataString(role.Uid);
                        var response = await SendSignedWithRetryAsync(account, HttpMethod.Get, path, null, null, cancellationToken)
                            .ConfigureAwait(false);
                        ParseArknightsInfo(response, snapshot);
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                snapshot.State = InfoState.Error;
                snapshot.Error = "查询失败：" + ex.Message;
            }

            snapshots.Add(snapshot);
            if (role != roles[^1])
                await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        return snapshots;
    }

    private static bool IsArknightsRole(RoleInfo role)
    {
        var key = (role.GameKey ?? string.Empty).ToLowerInvariant();
        if (key == "arknights") return true;
        if (key == "endfield") return false;
        var name = role.Game ?? string.Empty;
        return name.Contains("明日方舟", StringComparison.Ordinal) && !name.Contains("终末地", StringComparison.Ordinal);
    }

    private static bool IsEndfieldRole(RoleInfo role)
    {
        var key = (role.GameKey ?? string.Empty).ToLowerInvariant();
        if (key.Contains("endfield", StringComparison.Ordinal)) return true;
        return (role.Game ?? string.Empty).Contains("终末地", StringComparison.Ordinal);
    }

    private static void ParseArknightsInfo(ApiResponse response, GameInfoSnapshot snapshot)
    {
        var code = ReadInt(response.Json?["code"]);
        if (code != 0)
        {
            snapshot.State = IsAuthExpired(response) ? InfoState.AuthExpired : InfoState.Error;
            snapshot.Error = IsAuthExpired(response)
                ? "登录状态已过期，需要重新登录"
                : $"查询失败：{Describe(response)}";
            return;
        }

        var data = response.Json?["data"];
        var status = data?["status"];
        var ap = status?["ap"] ?? data?["ap"];
        var rawCurrent = InfoIntOrNull(ap?["current"]);
        var max = InfoIntOrNull(ap?["max"]);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int? actualCurrent = null;
        var recoverSeconds = 0;
        var detail = string.Empty;
        if (rawCurrent.HasValue && max.HasValue && max.Value > 0)
        {
            // 只展示 ap.current 的接口原值。第三方实现会按 lastApAddTime 每 6 分钟外推，
            // 但那是计算值，不能覆盖接口读数冒充实测；倒计时只采用接口给出的回满时间。
            actualCurrent = rawCurrent;
            detail = "接口原值，未本地外推";
            if (rawCurrent.Value < max.Value)
            {
                var fullAt = InfoLong(ap?["completeRecoveryTime"]);
                if (fullAt > now)
                    recoverSeconds = (int)Math.Min(fullAt - now, int.MaxValue);
                else if (fullAt > 0)
                    detail += "；接口记录的 completeRecoveryTime 已过期，待重新同步";
                else
                    detail += "；接口未返回有效 completeRecoveryTime，无法确认回满时间";
            }
        }
        else
        {
            detail = "接口未返回理智字段（ap.current / ap.max）";
        }

        snapshot.Resources.Add(new ResourceStat
        {
            Label = "理智",
            Current = actualCurrent,
            Max = max,
            RecoverSeconds = recoverSeconds,
            Detail = detail,
            IsPrimary = true,
        });

        AddSklandProgress(snapshot, "每日任务", data?["routine"]?["daily"], "每日");
        AddSklandProgress(snapshot, "每周任务", data?["routine"]?["weekly"], "每周");
        AddSklandProgress(snapshot, "剿灭作战", data?["campaign"]?["reward"], "每周", "ak_annihilate");

        // 明日方舟公开招募：每个 recruit 栏位保留独立一行。字段依据 skland-api / skland-api 插件
        // 的公开结构：recruit[] {startTs, finishTs, state}；state==2 表示招募进行中。
        // state!=2 不推成“已完成/可领取”，因为空闲位和其他终态可能共用其他值。
        var recruit = data?["recruit"] as JsonArray;
        var hireObj = data?["building"]?["hire"] as JsonObject;
        // 两个字段来自同一份 player/info，但各自独立：不能因某一字段缺失而丢弃另一字段。
        if (recruit != null || hireObj != null)
        {
            var nowSec = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (recruit != null)
            {
            if (recruit.Count == 0)
            {
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "公开招募",
                    Period = "实时",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = "接口返回空招募栏位列表 recruit=[]（0 个栏位）",
                });
            }
            for (var i = 0; i < recruit.Count; i++)
            {
                var slotLabel = $"公开招募 · 栏位 {i + 1}";
                if (recruit[i] is not JsonObject slot)
                {
                    snapshot.Activities.Add(new ProgressStat
                    {
                        Label = slotLabel,
                        Period = "实时",
                        Kind = ProgressKind.Status,
                        Completed = false,
                        Detail = "接口未返回该栏位可识别数据（null 或非对象），未推断招募状态",
                    });
                    continue;
                }
                var rawState = slot["state"];
                var state = InfoIntOrNull(rawState);
                var startTs = InfoLong(slot["startTs"]);
                var finishTs = InfoLong(slot["finishTs"]);
                var slotDetail = new List<string>();
                if (state == 2)
                {
                    slotDetail.Add("招募中（state=2）");
                    if (startTs > 0) slotDetail.Add($"开始 {InfoText.StartDisplayTime(startTs)}");
                    if (finishTs > 0)
                    {
                        slotDetail.Add($"截止 {InfoText.StartDisplayTime(finishTs)}");
                        var remaining = finishTs - nowSec;
                        if (remaining > 0)
                            slotDetail.Add($"剩余 {InfoText.Duration(remaining)}");
                        else
                            slotDetail.Add("接口记录的 finishTs 已到/已过，但 state 仍为 2，待重新同步；不据过期时间判定结束");
                    }
                    else slotDetail.Add("接口未返回有效 finishTs，截止时间与剩余时间未知");
                }
                else if (state.HasValue)
                {
                    slotDetail.Add($"当前非招募中（state={state.Value}）；仅原始状态值，不推断奖励资格或终态");
                    if (startTs > 0) slotDetail.Add($"开始 {InfoText.StartDisplayTime(startTs)}");
                    if (finishTs > 0) slotDetail.Add($"finishTs {InfoText.StartDisplayTime(finishTs)}");
                }
                else
                {
                    var raw = rawState == null ? "缺失" : Str(rawState);
                    slotDetail.Add($"接口未返回可识别的 state（{raw}），未确认是否招募中");
                }
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = slotLabel,
                    Period = "实时",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Reward = RewardClaim.NotApplicable,
                    Detail = string.Join(" · ", slotDetail),
                });
            }

            }

            // data.building.hire：刷新次数独立于 recruit 栏位。字段依据公开 skland-api 插件
            // Hire {refreshCount, completeWorkTime, ...}；达到 3 次时第三方实现不提供下次刷新时间。
            if (hireObj is JsonObject hire)
            {
                var count = InfoIntOrNull(hire["refreshCount"]);
                var complete = InfoLong(hire["completeWorkTime"]);
                var refreshDetails = new List<string>();
                if (count is >= 0)
                {
                    refreshDetails.Add($"刷新次数 {count.Value}/3（refreshCount 接口原值；3 为第三方维护的常量）");
                    if (count.Value >= 3)
                        refreshDetails.Add("已达可刷新次数上限，无待获取的下次刷新次数");
                    else if (complete > 0)
                    {
                        refreshDetails.Add($"下次刷新 {InfoText.StartDisplayTime(complete)}");
                        if (complete > nowSec)
                            refreshDetails.Add($"剩余 {InfoText.Duration(complete - nowSec)}");
                        else
                            refreshDetails.Add("接口记录的 completeWorkTime 已过，待重新同步；未本地改写 refreshCount");
                    }
                    else refreshDetails.Add("接口未返回有效 completeWorkTime，无法确认下次刷新/倒计时");
                }
                else
                {
                    refreshDetails.Add("接口未返回有效 refreshCount，无法确认当前刷新次数");
                    if (complete > nowSec)
                        refreshDetails.Add($"接口的 completeWorkTime={InfoText.StartDisplayTime(complete)}，剩余 {InfoText.Duration(complete - nowSec)}；刷新次数未知");
                    else if (complete > 0)
                        refreshDetails.Add($"接口记录的 completeWorkTime={InfoText.StartDisplayTime(complete)} 已到/已过，待重新同步；无法确认下次刷新/倒计时");
                    else
                        refreshDetails.Add("接口未返回有效 completeWorkTime，无法确认下次刷新/倒计时");
                }
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "公开招募 · 标签刷新",
                    Period = "实时",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Reward = RewardClaim.NotApplicable,
                    Detail = string.Join(" · ", refreshDetails),
                });
            }
        }

        // 保全派驻奖励进度（tower.reward）
        var towerReward = data?["tower"]?["reward"];
        if (towerReward != null)
        {
            var higher = towerReward["higherItem"];
            var lower = towerReward["lowerItem"];
            var higherCurrent = InfoInt(higher?["current"]);
            var higherTotal = InfoInt(higher?["total"]);
            var lowerCurrent = InfoInt(lower?["current"]);
            var lowerTotal = InfoInt(lower?["total"]);
            if (higherTotal > 0 || lowerTotal > 0)
            {
                var tracks = new List<string>();
                if (higherTotal > 0)
                    tracks.Add($"高级奖励 {higherCurrent}/{higherTotal}");
                if (lowerTotal > 0)
                    tracks.Add($"基础奖励 {lowerCurrent}/{lowerTotal}");
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "保全派驻奖励",
                    Current = higherTotal > 0 ? higherCurrent : lowerCurrent,
                    Max = higherTotal > 0 ? higherTotal : lowerTotal,
                    Period = "定期",
                    // 两档奖励是独立轨道，达到其中一档的 Max 不能代表两档都完成或已领取。
                    Kind = ProgressKind.Counter,
                    Completed = false,
                    Detail = string.Join(" · ", tracks),
                    IconKey = "ak_stronghold",
                });
            }
        }

        // 活动关卡进度（player/info 的 activity + activityInfoMap，与森空岛 App「活动列表」同源）
        ParseArknightsActivities(data, snapshot);

        snapshot.State = InfoState.Ok;
        snapshot.Error = string.Empty;
    }

    private static void ParseArknightsActivities(JsonNode? data, GameInfoSnapshot snapshot)
    {
        if (data?["activity"] is not JsonArray activities || activities.Count == 0)
            return;
        var infoMap = data["activityInfoMap"] as JsonObject;
        var bannerMap = new Dictionary<string, string>(StringComparer.Ordinal);
        var bannerStartMap = new Dictionary<string, long>(StringComparer.Ordinal);
        var bannerEndMap = new Dictionary<string, long>(StringComparer.Ordinal);
        // 官方「当前展示的活动」清单：只有它仍列出的活动才视为真实存在；
        // player/info 的 activity/activityInfoMap 含全部历史活动（实测 78 条），不能凭残留条目硬塞。
        var activeIds = new HashSet<string>(StringComparer.Ordinal);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (data["activityBannerList"]?["list"] is JsonArray banners)
        {
            foreach (var b in banners.OfType<JsonObject>())
            {
                var id = FirstNonEmptyStr(Str(b["activityId"]), Str(b["actId"]), Str(b["id"]));
                if (id.Length == 0)
                    continue;
                var start = FirstNonZeroTime(b, "startTime", "startTs", "startTimestamp", "start_time", "start_ts");
                var end = FirstNonZeroTime(b, "endTime", "endTs", "endTimestamp", "end_time", "end_ts");
                if (end > 0 && end < now)
                    continue;
                activeIds.Add(id);
                if (start > 0)
                    bannerStartMap[id] = start;
                if (end > 0)
                    bannerEndMap[id] = end;
                var img = InfoText.NormalizeImageUrl(FirstNonEmptyStr(
                    Str(b["imgUrl"]), Str(b["imageUrl"]), Str(b["picUrl"]), Str(b["coverUrl"])));
                if (img.Length > 0)
                    bannerMap[id] = img;
            }
        }

        for (var i = activities.Count - 1; i >= 0; i--)
        {
            if (activities[i] is not JsonObject act)
                continue;
            var actId = Str(act["actId"]);
            if (actId.Length == 0)
                continue;
            var info = infoMap?[actId];
            var name = Str(info["name"]);
            var type = Str(info["type"]);
            if (name.Length == 0 || type.Equals("MINISTORY", StringComparison.OrdinalIgnoreCase))
                continue;

            var infoStart = FirstNonZeroTime(info, "startTime", "startTs", "startTimestamp", "start_time", "start_ts");
            var infoEnd = FirstNonZeroTime(info, "endTime", "endTs", "endTimestamp", "end_time", "end_ts");
            if (infoStart <= 0 && bannerStartMap.TryGetValue(actId, out var bannerStart))
                infoStart = bannerStart;
            if (infoEnd <= 0 && bannerEndMap.TryGetValue(actId, out var bannerEnd))
                infoEnd = bannerEnd;
            if (infoEnd > 0 && infoEnd < now)
                continue;
            if (activeIds.Count > 0)
            {
                if (!activeIds.Contains(actId))
                    continue;
            }
            else if (infoStart <= 0 && infoEnd <= 0)
            {
                // 既不在官方活动横幅清单里、又没有有效起止时间：视作历史残留，不再列出。
                continue;
            }

            var cleared = 0;
            var total = 0;
            if (act["zones"] is JsonArray zones)
            {
                foreach (var zone in zones)
                {
                    cleared += InfoInt(zone?["clearedStage"]);
                    total += InfoInt(zone?["totalStage"]);
                }
            }

            var upcoming = infoStart > now;
            if (total <= 0 && !upcoming)
                continue;

            var replicate = InfoBool(info["isReplicate"]);
            var period = replicate ? "复刻活动" : type.ToUpperInvariant() switch
            {
                "BRANCHLINE" => "插曲",
                _ => "活动",
            };
            var completed = total > 0 && cleared >= total;
            var banner = bannerMap.TryGetValue(actId, out var bannerUrl) ? bannerUrl : string.Empty;
            var pic = InfoText.NormalizeImageUrl(FirstNonEmptyStr(
                Str(info["picUrl"]), Str(info["pic_url"]), Str(info["image"]), Str(info["img"]), Str(info["cover"])));
            snapshot.Events.Add(new ProgressStat
            {
                Label = name,
                Current = cleared,
                Max = total,
                Period = period,
                Kind = ProgressKind.Cleared,
                Completed = completed,
                Detail = completed ? "已通关" : upcoming ? "即将开始" : "进行中",
                StartTimestamp = infoStart,
                EndTimestamp = infoEnd,
                IconUrl = banner.Length > 0 ? banner : pic,
            });
        }
    }

    private static string FirstNonEmptyStr(params string[] values)
        => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? string.Empty;

    /// <summary>读取活动时间字段并统一为 Unix 秒（兼容毫秒时间戳）。</summary>
    private static long FirstNonZeroTime(JsonNode? node, params string[] keys)
    {
        if (node is not JsonObject obj)
            return 0;
        foreach (var key in keys)
        {
            var raw = obj[key];
            if (raw == null)
                continue;
            long value = 0;
            try
            {
                if (raw is JsonValue jv)
                {
                    if (jv.TryGetValue<long>(out var l))
                        value = l;
                    else if (jv.TryGetValue<int>(out var i))
                        value = i;
                    else if (jv.TryGetValue<double>(out var d))
                        value = (long)d;
                    else if (jv.TryGetValue<string>(out var s))
                        long.TryParse(s, out value);
                }
            }
            catch
            {
                value = 0;
            }

            if (value > 0)
                return value > 10_000_000_000L ? value / 1000 : value;
        }

        return 0;
    }

    private static void ParseEndfieldDetail(ApiResponse response, GameInfoSnapshot snapshot)
    {
        var code = ReadInt(response.Json?["code"]);
        if (code != 0)
        {
            snapshot.State = IsAuthExpired(response) ? InfoState.AuthExpired : InfoState.Error;
            snapshot.Error = IsAuthExpired(response)
                ? "登录状态已过期，需要重新登录"
                : $"查询失败：{Describe(response)}";
            return;
        }

        var detail = response.Json?["data"]?["detail"];
        var dungeon = detail?["dungeon"];
        var current = InfoIntOrNull(dungeon?["curStamina"]);
        var max = InfoIntOrNull(dungeon?["maxStamina"]);
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var fullAt = InfoLong(dungeon?["maxTs"]);
        snapshot.Resources.Add(new ResourceStat
        {
            Label = "理智",
            Current = current,
            Max = max,
            RecoverSeconds = current.HasValue && max.HasValue && max.Value > 0 && current.Value < max.Value
                ? (int)Math.Max(0, fullAt - now) : 0,
            Detail = current.HasValue && max.HasValue && max.Value > 0 ? string.Empty : "接口未返回理智字段（curStamina / maxStamina）",
            IsPrimary = true,
        });

        var daily = detail?["dailyMission"];
        var dailyCurrent = InfoInt(daily?["dailyActivation"]);
        var dailyMax = InfoInt(daily?["maxDailyActivation"]);
        if (dailyMax > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "每日任务",
                Current = dailyCurrent,
                Max = dailyMax,
                Period = "每日",
                Kind = ProgressKind.Accumulation,
                Completed = false,
            });
        }

        var weekly = detail?["weeklyMission"];
        var weeklyCurrent = InfoInt(weekly?["score"]);
        var weeklyMax = InfoInt(weekly?["total"]);
        if (weeklyMax > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "每周任务",
                Current = weeklyCurrent,
                Max = weeklyMax,
                Period = "每周",
                Kind = ProgressKind.Accumulation,
                Completed = false,
            });
        }

        var bp = detail?["bpSystem"];
        var bpCurrent = InfoInt(bp?["curLevel"]);
        var bpMax = InfoInt(bp?["maxLevel"]);
        if (bpMax > 0)
        {
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "通行证等级",
                Current = bpCurrent,
                Max = bpMax,
                Period = "长期",
                Kind = ProgressKind.Accumulation,
                Completed = false,
            });
        }

        // 蚀像寻遗活动进度（card/detail 的 seekSuspicion，与森空岛 App 活动数据同源）
        var seek = detail?["seekSuspicion"];
        var seekCurrent = InfoInt(seek?["count"]);
        var seekTotal = InfoInt(seek?["total"]);
        if (seekTotal > 0)
        {
            var seekDone = seekCurrent >= seekTotal;
            snapshot.Activities.Add(new ProgressStat
            {
                Label = "蚀像寻遗",
                Current = seekCurrent,
                Max = seekTotal,
                Period = "活动",
                Kind = ProgressKind.Accumulation,
                Completed = false,
                Detail = seekDone ? string.Empty : "进行中",
                IconUrl = InfoText.NormalizeImageUrl(FirstNonEmptyStr(
                    Str(seek?["icon"]), Str(seek?["imgUrl"]), Str(seek?["picUrl"]), Str(seek?["cover"]))),
            });
        }

        // 战争回响：只展示接口原值（当前赛季/周的 stars、allPlusTasks）。
        // 社区插件 nonebot-plugin-skland 的 S+/S/A… 是它自己的阈值派生，并非官方评级；本项目不再计算，
        // 也不用“轮数×3”或默认 9 猜满星上限。只有 currentTs（缺失时本地时间）确实落在区间内才展示。
        var warEchoes = detail?["warEchoes"];
        if (warEchoes?["seasons"] is JsonArray seasons)
        {
            var nowTs = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var currentTs = InfoLong(detail?["currentTs"]);
            var reference = currentTs > 0 ? currentTs : nowTs;
            var timeBasis = currentTs > 0 ? "接口 currentTs" : "本地时间（未返回 currentTs）";
            JsonObject? activeSeason = null;
            foreach (var s in seasons.OfType<JsonObject>())
            {
                var start = InfoLong(s["startTs"]);
                var end = InfoLong(s["endTs"]);
                if (start > 0 && end > 0 && start <= reference && reference <= end)
                {
                    activeSeason = s;
                    break;
                }
            }

            if (activeSeason == null)
            {
                snapshot.Events.Add(new ProgressStat
                {
                    Label = "战争回响",
                    Period = "活动",
                    Kind = ProgressKind.Status,
                    Completed = false,
                    Detail = seasons.Count == 0
                        ? "接口返回空赛季列表 warEchoes.seasons=[]，未推断当前星级"
                        : $"依据{timeBasis}未匹配到进行中的赛季区间；不展示历史赛季或推算星级",
                });
            }
            else
            {
                var season = activeSeason;
                var seasonName = Str(season["name"]);
                var seasonIcon = Str(season["kvImage"]);
                if (seasonIcon.Length == 0) seasonIcon = Str(season["headerImage"]);
                JsonObject? week = null;
                if (season["weeks"] is JsonArray weeks)
                {
                    foreach (var w in weeks.OfType<JsonObject>())
                    {
                        var start = InfoLong(w["startTs"]);
                        var end = InfoLong(w["endTs"]);
                        if (start > 0 && end > 0 && start <= reference && reference <= end)
                        {
                            week = w;
                            break;
                        }
                    }
                }

                if (week == null)
                {
                    snapshot.Events.Add(new ProgressStat
                    {
                        Label = "战争回响",
                        Period = "活动",
                        Kind = ProgressKind.Status,
                        Completed = false,
                        Detail = string.Join(" · ", new[] { seasonName, $"依据{timeBasis}未匹配到进行中的周区间；不展示历史周次或推算星级" }.Where(x => !string.IsNullOrWhiteSpace(x))),
                        StartTimestamp = InfoLong(season["startTs"]),
                        EndTimestamp = InfoLong(season["endTs"]),
                        IconUrl = InfoText.NormalizeImageUrl(seasonIcon),
                    });
                }
                else
                {
                    var weekName = Str(week["name"]);
                    var starValue = week["stars"];
                    var stars = InfoIntOrNull(starValue);
                    var plusNode = week["allPlusTasks"] ?? week["all_plus_tasks"];
                    var plus = InfoBoolOrNull(plusNode);
                    var plusText = plus.HasValue
                        ? $"allPlusTasks={(plus.Value ? "true" : "false")}（接口原值）"
                        : plusNode == null ? "allPlusTasks 未返回" : $"allPlusTasks 值未识别（{Str(plusNode)}）";
                    var parts = new List<string> { seasonName, weekName };
                    if (stars.HasValue && stars.Value >= 0)
                        parts.Add($"本周星级 {stars.Value}（stars 接口原值）");
                    else
                        parts.Add(starValue == null ? "接口未返回 stars，无法确认本周星级" : $"stars 值不可识别（{Str(starValue)}）");
                    parts.Add(plusText);
                    snapshot.Events.Add(new ProgressStat
                    {
                        Label = "战争回响",
                        Period = "活动",
                        Kind = stars.HasValue && stars.Value >= 0 ? ProgressKind.Counter : ProgressKind.Status,
                        Current = stars is >= 0 ? stars.Value : 0,
                        Max = 0,
                        Completed = false,
                        Detail = string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x))),
                        StartTimestamp = InfoLong(week["startTs"]),
                        EndTimestamp = InfoLong(week["endTs"]),
                        IconUrl = InfoText.NormalizeImageUrl(seasonIcon),
                    });
                }
            }
        }

        // 凶行揭明（indieHard）：按小组统计已通关关卡数。
        var indieGroups = detail?["indieHard"]?["indieHardGroups"] as JsonArray;
        if (indieGroups != null)
        {
            foreach (var group in indieGroups.OfType<JsonObject>())
            {
                var passed = 0;
                var totalDungeons = 0;
                if (group["dungeonGroups"] is JsonArray dungeonGroups)
                {
                    foreach (var dg in dungeonGroups.OfType<JsonObject>())
                    {
                        if (dg["dungeons"] is not JsonArray dungeons)
                            continue;
                        foreach (var dungeonObj in dungeons.OfType<JsonObject>())
                        {
                            totalDungeons++;
                            if (InfoBool(dungeonObj["isPass"]))
                                passed++;
                        }
                    }
                }

                if (totalDungeons <= 0)
                    continue;
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = "凶行揭明",
                    Current = passed,
                    Max = totalDungeons,
                    Period = "活动",
                    Kind = ProgressKind.Cleared,
                    Completed = passed >= totalDungeons,
                    Detail = Str(group["name"]),
                    IconUrl = InfoText.NormalizeImageUrl(FirstNonEmptyStr(
                        Str(group["icon"]), Str(group["imgUrl"]), Str(group["picUrl"]), Str(group["cover"]))),
                });
            }
        }

        // 危机合约（官方 card/detail.crisisContract）：新活动独立于 seekSuspicion；只展示服务端区间内条目与实际任务计数，不猜最高评级。
        if (detail?["crisisContract"] is JsonArray contracts)
        {
            var contractNow = InfoLong(detail["currentTs"]);
            var contractReference = contractNow > 0 ? contractNow : DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var contract in contracts.OfType<JsonObject>())
            {
                var start = InfoLong(contract["startAtTs"]);
                var end = InfoLong(contract["endAtTs"]);
                if (start > 0 && end > 0 && contractReference > end) continue;
                if (start > 0 && contractReference < start) continue;
                var contractName = Str(contract["name"]);
                var progressCurrent = 0; var progressTotal = 0;
                foreach (var missionKey in new[] { "weeklyMission", "indicatorMission", "stageMission" })
                {
                    if (contract[missionKey] is not JsonObject mission) continue;
                    var count = InfoInt(mission["count"]); var total = InfoInt(mission["total"]);
                    if (total > 0) { progressCurrent += Math.Min(count, total); progressTotal += total; }
                }
                var highest = InfoInt(contract["highest"]);
                var challengeCount = InfoInt(contract["challengeCount"]);
                var cover = FirstNonEmptyStr(Str(contract["kvImage"]), Str(contract["headerImage"]));
                snapshot.Activities.Add(new ProgressStat
                {
                    Label = string.IsNullOrWhiteSpace(contractName) ? "危机合约" : $"危机合约 · {contractName}",
                    Current = progressCurrent, Max = progressTotal,
                    Period = "活动", Kind = progressTotal > 0 ? ProgressKind.Cleared : ProgressKind.Status,
                    Completed = progressTotal > 0 && progressCurrent >= progressTotal,
                    Detail = $"最高 {highest} · 已挑战 {challengeCount}",
                    StartTimestamp = start, EndTimestamp = end,
                    IconUrl = InfoText.NormalizeImageUrl(cover),
                });
            }
        }

        // v3.15：森空岛 card/detail 没有游戏内「进游戏签到领奖」这类登录活动的逐日进度，但官方已公告的活动区间仍应可见。
        // 用 card/detail 自带 currentTs（缺失才用本地时间）判断活动是否在进行；只展示公告事实，不伪造已签天数或已领奖励。
        var eventReference = InfoLong(detail?["currentTs"]);
        if (eventReference <= 0) eventReference = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var announced in EndfieldAnnouncementEventCatalog.ActiveAt(eventReference))
        {
            snapshot.Events.Add(new ProgressStat
            {
                Label = announced.Title,
                Period = "活动",
                Kind = ProgressKind.Status,
                Completed = false,
                Detail = announced.Detail,
                StartTimestamp = announced.StartUnix,
                EndTimestamp = announced.EndUnix,
            });
        }
        snapshot.State = InfoState.Ok;
        snapshot.Error = string.Empty;
    }

    /// <summary>读取可空布尔：缺失、null、空串或无法识别均返回 null，供保守展示使用。</summary>
    private static bool? InfoBoolOrNull(JsonNode? node)
    {
        if (node is not JsonValue value)
            return null;
        try
        {
            if (value.TryGetValue<bool>(out var b))
                return b;
            if (value.TryGetValue<int>(out var i))
                return i != 0;
            if (value.TryGetValue<long>(out var l))
                return l != 0;
            if (value.TryGetValue<string>(out var s))
            {
                var trimmed = s.Trim();
                if (trimmed.Equals("true", StringComparison.OrdinalIgnoreCase) || trimmed == "1") return true;
                if (trimmed.Equals("false", StringComparison.OrdinalIgnoreCase) || trimmed == "0") return false;
            }
        }
        catch
        {
            // 无法识别的布尔值按未知处理。
        }
        return null;
    }

    private static bool InfoBool(JsonNode? node)
    {
        if (node == null)
            return false;
        try
        {
            if (node is JsonValue value)
            {
                if (value.TryGetValue<bool>(out var b))
                    return b;
                if (value.TryGetValue<int>(out var i))
                    return i != 0;
                if (value.TryGetValue<long>(out var l))
                    return l != 0;
                if (value.TryGetValue<string>(out var s))
                    return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
            }
        }
        catch
        {
            // 忽略无法解析的布尔值
        }

        return false;
    }

    private static void AddSklandProgress(GameInfoSnapshot snapshot, string label, JsonNode? node, string period,
        string? iconKey = null)
    {
        if (node == null)
            return;
        var current = InfoInt(node["current"]);
        var total = InfoInt(node["total"]);
        if (total <= 0)
            return;
        snapshot.Activities.Add(new ProgressStat
        {
            Label = label,
            Current = current,
            Max = total,
            Period = period,
            // 森空岛仅给出当前/上限；达标可能只是可领奖，不据此写已完成/已领取。
            Kind = ProgressKind.Accumulation,
            Completed = false,
            IconKey = iconKey ?? string.Empty,
        });
    }

    private static int InfoInt(JsonNode? node) => InfoIntOrNull(node) ?? 0;

    private static int? InfoIntOrNull(JsonNode? node)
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

    private static long InfoLong(JsonNode? node)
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

    // ---------------- 内部 ----------------

    private async Task<(bool ok, string message, List<Binding> bindings)> QueryBindingsAsync(
        AccountRecord account, CancellationToken cancellationToken, bool allowReauth = true)
    {
        ApiResponse response;
        try
        {
            response = await SendSignedWithRetryAsync(
                account, HttpMethod.Get, "/api/v1/game/player/binding", null, null, cancellationToken, allowReauth).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (false, "查询角色失败：" + ex.Message, new List<Binding>());
        }

        var code = ReadInt(response.Json?["code"]);
        if (code != 0)
        {
            var msg = Str(response.Json?["message"]);
            var hint = IsAuthExpired(response)
                ? "登录状态已过期，需要重新登录"
                : $"查询角色失败：{msg}（{code}）";
            return (false, hint, new List<Binding>());
        }

        var bindings = new List<Binding>();
        var list = response.Json?["data"]?["list"] as JsonArray;
        if (list != null)
        {
            foreach (var app in list)
            {
                if (app == null)
                    continue;

                var appCode = FirstNonEmpty(app, "appCode", "app_code");
                if (appCode.Length == 0)
                    appCode = Str(app["gameId"]);
                var appCodeLower = appCode.ToLowerInvariant();
                var appName = AppDisplayName(appCodeLower);
                if (appName == appCode)
                    appName = FirstNonEmpty(app, "appName", "app_name");
                if (appName.Length == 0)
                    appName = appCode.Length == 0 ? "未知游戏" : appCode;

                var isEndfield = appCodeLower.Contains("endfield", StringComparison.OrdinalIgnoreCase);
                var bindingList = app["bindingList"] as JsonArray
                                  ?? app["binding_list"] as JsonArray
                                  ?? app["bindings"] as JsonArray;

                if (bindingList != null && bindingList.Count > 0)
                {
                    foreach (var bindingNode in bindingList)
                    {
                        if (bindingNode is not JsonObject bindingObject)
                            continue;
                        // 终末地：bindingList[].roles[] 才是真正的角色
                        var nestedRoles = bindingObject["roles"] as JsonArray;
                        if (nestedRoles is { Count: > 0 })
                        {
                            foreach (var role in nestedRoles)
                                AddBinding(appCode, appName, isEndfield, role, bindings);
                            continue;
                        }

                        AddBinding(appCode, appName, isEndfield, bindingObject, bindings);
                    }

                    continue;
                }

                var roles = app["roles"] as JsonArray;
                if (roles != null && roles.Count > 0)
                {
                    foreach (var role in roles)
                        AddBinding(appCode, appName, isEndfield, role, bindings);
                    continue;
                }

                // 少数返回结构把 uid / nickname 放在 app 层
                AddBinding(appCode, appName, isEndfield, app, bindings);
            }
        }

        return (true, string.Empty, bindings);
    }

    private static void AddBinding(string appCode, string appName, bool isEndfield, JsonNode? role, List<Binding> bindings)
    {
        if (role == null)
            return;

        if (isEndfield)
        {
            var roleId = FirstNonEmpty(role, "roleId", "role_id", "uid", "gameUid", "id");
            if (roleId.Length == 0)
                return;
            var serverId = FirstNonEmpty(role, "serverId", "server_id", "channelMasterId", "channelId");
            var nickname = FirstNonEmpty(role, "nickname", "nickName", "roleName", "name");
            var serverName = FirstNonEmpty(role, "serverName", "channelName", "server");
            var binding = new Binding(
                appCode, appName, roleId,
                nickname.Length > 0 ? nickname : appName,
                serverName, serverId, roleId, true);
            if (!bindings.Any(b => b.AppCode == binding.AppCode && b.Uid == binding.Uid && b.ServerId == binding.ServerId))
                bindings.Add(binding);
            return;
        }

        var uid = FirstNonEmpty(role, "uid", "gameUid", "roleId", "id");
        if (uid.Length == 0)
            return;
        var channelId = FirstNonEmpty(role, "channelMasterId", "gameId", "serverId", "channelId");
        var nick = FirstNonEmpty(role, "nickName", "nickname", "roleName", "name");
        var server = FirstNonEmpty(role, "channelName", "serverName", "server");
        var item = new Binding(
            appCode, appName, uid,
            nick.Length > 0 ? nick : appName,
            server, channelId, uid, false);
        if (!bindings.Any(b => b.AppCode == item.AppCode && b.Uid == item.Uid && b.ServerId == item.ServerId))
            bindings.Add(item);
    }

    private static string AppDisplayName(string appCode) => appCode switch
    {
        "arknights" => "明日方舟",
        "endfield" => "明日方舟：终末地",
        _ => appCode,
    };

    private static bool LooksAlreadySigned(string message)
        => message.Contains("已签到", StringComparison.Ordinal)
           || message.Contains("已经签到", StringComparison.Ordinal)
           || message.Contains("请勿重复签到", StringComparison.Ordinal)
           || message.Contains("重复签到", StringComparison.Ordinal)
           || message.Contains("已检票", StringComparison.Ordinal)
           || message.Contains("已经检票", StringComparison.Ordinal)
           || message.Contains("Please do not sign in again", StringComparison.OrdinalIgnoreCase);

    private static bool IsAuthExpired(ApiResponse response)
    {
        var code = ReadInt(response.Json?["code"]);
        var msg = Str(response.Json?["message"]);
        if (msg.Length == 0)
            msg = Str(response.Json?["msg"]);
        return code is 10000 or 10002 || AuthExpiredPattern.IsMatch(msg);
    }

    /// <summary>风控/限流与登录失效分开：风险优先，命中后绝不尝试刷新凭据或用原请求重放。</summary>
    private static bool IsRiskResponse(ApiResponse response)
    {
        var code = ReadInt(response.Json?["code"]);
        if (code is 403 or 429 or 5003 or 10035 or 10041 or 1034) return true;
        var msg = Str(response.Json?["message"]);
        if (msg.Length == 0) msg = Str(response.Json?["msg"]);
        return RefreshHealthLedger.ClassifyMessage($"{msg} HTTP {response.StatusCode}") == RefreshFailureKind.PlatformVerificationOrRateLimit;
    }

    private static bool IsInvalidDevice(ApiResponse response)
    {
        var msg = Str(response.Json?["message"]);
        if (msg.Length == 0)
            msg = Str(response.Json?["msg"]);
        return msg.Contains("设备信息无效", StringComparison.Ordinal);
    }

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

    private static string Str(JsonNode? node, string key) => node is JsonObject obj ? Str(obj[key]) : string.Empty;

    private static bool IsTrue(JsonNode? node)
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

    private static string FirstNonEmpty(JsonNode node, params string[] keys)
    {
        foreach (var key in keys)
        {
            var value = Str(node[key]);
            if (!string.IsNullOrWhiteSpace(value) && value != "null")
                return value;
        }

        return string.Empty;
    }

    private sealed record Binding(
        string AppCode,
        string AppName,
        string Uid,
        string Nickname,
        string ServerName,
        string ServerId,
        string RoleId,
        bool IsEndfield);

    private Task<ApiResponse> SendSignedWithRetryAsync(
        AccountRecord account, HttpMethod method, string pathAndQuery, string? jsonBody,
        Dictionary<string, string>? extraHeaders, CancellationToken cancellationToken, bool allowReauth = true)
    {
        return SendSignedCoreAsync(account, method, pathAndQuery, jsonBody, extraHeaders, cancellationToken, allowReauth);
    }

    private async Task<ApiResponse> SendSignedCoreAsync(
        AccountRecord account, HttpMethod method, string pathAndQuery, string? jsonBody,
        Dictionary<string, string>? extraHeaders, CancellationToken cancellationToken, bool allowReauth)
    {
        var response = await SendOnceAsync(account, method, pathAndQuery, jsonBody, extraHeaders, cancellationToken).ConfigureAwait(false);

        if (IsRiskResponse(response))
            return response;

        if (allowReauth && IsAuthExpired(response))
        {
            var renewed = await TryReauthenticateAsync(account, cancellationToken).ConfigureAwait(false);
            if (renewed)
                response = await SendOnceAsync(account, method, pathAndQuery, jsonBody, extraHeaders, cancellationToken).ConfigureAwait(false);
        }

        return response;
    }

    private async Task<ApiResponse> SendOnceAsync(
        AccountRecord account, HttpMethod method, string pathAndQuery, string? jsonBody,
        Dictionary<string, string>? extraHeaders, CancellationToken cancellationToken)
    {
        ApiResponse? last = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var headers = BuildSignedHeaders(account, method, pathAndQuery, jsonBody, extraHeaders);
            var started = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var url = ZonaiBase + pathAndQuery;
            ApiResponse response;
            if (method == HttpMethod.Get)
                response = await HttpUtil.GetAsync(url, headers, cancellationToken).ConfigureAwait(false);
            else if (jsonBody != null)
                response = await HttpUtil.PostJsonAsync(url, jsonBody, headers, cancellationToken).ConfigureAwait(false);
            else
                response = await HttpUtil.SendAsync(HttpMethod.Post, url, headers, cancellationToken: cancellationToken).ConfigureAwait(false);
            var finished = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            ObserveServerDate(response, started, finished);
            last = response;

            // 设备时间偏差过大时签名会被拒绝：第一次失败后用服务器 Date 校准再重试一次
            if (attempt == 0 && LooksLikeClockError(response))
                continue;
            return response;
        }

        return last!;
    }

    private static bool LooksLikeClockError(ApiResponse response)
    {
        if (ReadInt(response.Json?["code"]) == 0)
            return false;
        var msg = Str(response.Json?["message"]);
        return msg.Contains("时间", StringComparison.Ordinal)
               || msg.Contains("timestamp", StringComparison.OrdinalIgnoreCase)
               || msg.Contains("签名", StringComparison.Ordinal);
    }

    private void ObserveServerDate(ApiResponse response, long startedMs, long finishedMs)
    {
        if (response.ServerDate is not { } serverDate)
            return;
        var estimate = serverDate.ToUniversalTime().ToUnixTimeMilliseconds() + 500;
        var offset = estimate - finishedMs;
        var previous = Interlocked.Read(ref _clockOffsetMs);
        // 初始（已知）或偏差超过 5 秒才更新，避免单次抖动把校准值带偏
        if (previous == 0 || Math.Abs(offset - previous) > 5000)
            Interlocked.Exchange(ref _clockOffsetMs, offset);
    }

    private string ServerNowSeconds()
    {
        var offset = Interlocked.Read(ref _clockOffsetMs);
        // 参考实现：用 (now + offset) 的整秒再减 1 秒
        var seconds = (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + offset) / 1000 - 1;
        return seconds.ToString();
    }

    private Dictionary<string, string> BuildSignedHeaders(
        AccountRecord account, HttpMethod method, string pathAndQuery, string? jsonBody, Dictionary<string, string>? extraHeaders)
    {
        var token = account.Secret("token");
        var did = account.Secret("did");
        var timestamp = ServerNowSeconds();
        const string platform = "3";
        const string vName = SignVersion;
        var headerJson = $"{{\"platform\":\"{platform}\",\"timestamp\":\"{timestamp}\",\"dId\":\"{did}\",\"vName\":\"{vName}\"}}";

        string path, query;
        var q = pathAndQuery.IndexOf('?');
        if (q >= 0)
        {
            path = pathAndQuery[..q];
            query = pathAndQuery[(q + 1)..];
        }
        else
        {
            path = pathAndQuery;
            query = string.Empty;
        }

        var body = method == HttpMethod.Get ? string.Empty : jsonBody ?? string.Empty;
        var payload = path + query + body + timestamp + headerJson;
        var hmac = Crypto.HmacSha256Hex(token, payload);
        var sign = Crypto.Md5Hex(hmac);

        var headers = new Dictionary<string, string>
        {
            ["cred"] = account.Secret("cred"),
            ["sign"] = sign,
            ["platform"] = platform,
            ["timestamp"] = timestamp,
            ["dId"] = did,
            ["vName"] = vName,
            ["User-Agent"] = UserAgent,
            ["Accept-Encoding"] = "gzip",
            ["Connection"] = "close",
        };

        if (extraHeaders != null)
        {
            foreach (var (key, value) in extraHeaders)
                headers[key] = value;
        }

        return headers;
    }

    private Dictionary<string, string> DeviceHeaders(string dId) => new()
    {
        ["dId"] = dId,
        ["X-Requested-With"] = "com.hypergryph.skland",
        ["User-Agent"] = UserAgent,
    };

    private Task<ApiResponse> PostAsAsync(string url, string jsonBody, string dId, CancellationToken cancellationToken)
        => HttpUtil.PostJsonAsync(url, jsonBody, DeviceHeaders(dId), cancellationToken);

    private static Dictionary<string, string> JsonHeaders() => new()
    {
        ["Origin"] = "https://user.hypergryph.com",
        ["Referer"] = "https://user.hypergryph.com/",
        ["User-Agent"] = UserAgent,
    };

    private async Task<string> AcquireDeviceIdAsync(CancellationToken cancellationToken, bool forceRefresh, bool requireReal = false)
    {
        if (_deviceIds != null)
        {
            if (forceRefresh)
                _deviceIds.Invalidate();
            try
            {
                var provided = await _deviceIds.GetAsync(cancellationToken).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(provided) && provided!.Trim().Length >= 16)
                    return provided.Trim();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 设备指纹获取失败时按调用场景决定是否退回随机 GUID
            }
        }

        if (requireReal)
            throw new InvalidOperationException("设备指纹获取失败或超时，请检查网络后重试");
        return Guid.NewGuid().ToString();
    }

    private static async Task<T> WithTimeoutAsync<T>(Task<T> task, int seconds, string timeoutMessage, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(seconds));
        try
        {
            return await task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException(timeoutMessage);
        }
    }

    private static string Describe(ApiResponse response)
    {
        var msg = response.Json?["msg"]?.ToString() ?? response.Json?["message"]?.ToString();
        var status = response.Json?["status"] ?? response.Json?["code"];
        return string.IsNullOrEmpty(msg) ? $"HTTP {response.StatusCode}" : $"{msg}（{status}）";
    }

    private static int ReadInt(JsonNode? node)
    {
        if (node == null)
            return -1;
        try
        {
            return node.GetValue<int>();
        }
        catch
        {
            return int.TryParse(node.ToString(), out var value) ? value : -1;
        }
    }
}