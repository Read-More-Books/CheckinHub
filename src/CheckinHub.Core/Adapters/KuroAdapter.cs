using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 库街区（战双帕弥什 / 鸣潮）。
/// 登录：官方网页手机号登录（App 层 KuroWebLoginForm）或直接粘贴 token。
/// 签到分两步：
///   1) 社区打卡：POST /user/signIn（form gameId，2=战双、3=鸣潮）
///   2) 游戏签到：POST /encourage/signIn/initSignInV2 查询 isSigIn，
///      再 POST /encourage/signIn/v2（form gameId/serverId/roleId/userId/reqMonth=MM）
/// </summary>
public sealed class KuroAdapter : ICommunityAdapter
{
    private const string Base = "https://api.kurobbs.com";

    private const string UserAgent =
        "Mozilla/5.0 (Linux; Android 14; 23127PN0CC Build/UKQ1.230804.001; wv) AppleWebKit/537.36 " +
        "(KHTML, like Gecko) Version/4.0 Chrome/127.0.6533.15 Mobile Safari/537.36 Kuro/2.2.0 KuroGameBox/2.2.0";

    public Community Community => Community.Kuro;

    public bool SupportsQrLogin => false;

    public string ImportHint =>
        "库街区请使用「网页登录（手机号 + 短信）」在官方页面内完成登录，验证码会自动保存。\n" +
        "也可以直接粘贴库街区 App 的 token（JWT，eyJ 开头）。";

    public bool IsGameSupported(string gameKey, string gameName)
    {
        if (gameKey is "2" or "3")
            return true;
        return gameName.Contains("战双", StringComparison.Ordinal)
               || gameName.Contains("鸣潮", StringComparison.Ordinal);
    }

    public Task<QrLoginSession> BeginQrLoginAsync(CancellationToken cancellationToken)
        => throw new NotSupportedException("库街区不支持扫码登录");

    public Task<QrPollResult> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken)
        => throw new NotSupportedException("库街区不支持扫码登录");

    public Task<AccountRecord> CompleteQrLoginAsync(
        QrLoginSession session, QrPollResult result, CancellationToken cancellationToken)
        => throw new NotSupportedException("库街区不支持扫码登录");

    // ---------------- 手动导入 ----------------

    public async Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken)
    {
        var token = NormalizeToken(rawText);
        if (string.IsNullOrWhiteSpace(token))
            return null;

        return await CreateAccountFromTokenAsync(token, cancellationToken);
    }

    private async Task<AccountRecord> CreateAccountFromTokenAsync(string token, CancellationToken cancellationToken)
    {
        var (ok, message, user) = await QueryUserAsync(token, cancellationToken);
        if (!ok)
            throw new InvalidOperationException(message);

        var account = new AccountRecord
        {
            Community = Community.Kuro,
            DisplayName = string.IsNullOrEmpty(user.Name) ? "库街区账号" : user.Name,
            Identity = user.UserId,
            Secrets = { ["token"] = token },
        };

        var (rolesOk, roleMessage, roles) = await QueryRolesAsync(account, cancellationToken);
        if (!rolesOk)
        {
            account.Meta["roleError"] = roleMessage;
            return account;
        }

        if (roles.Count > 0)
            account.Roles = roles.Select(ToRoleInfo).ToList();

        return account;
    }

    private static string NormalizeToken(string rawText)
    {
        var text = (rawText ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;

        if (text.StartsWith("eyJ", StringComparison.Ordinal))
            return text;

        foreach (var part in text.Split(';', '\n', '\r', ' '))
        {
            var item = part.Trim();
            if (item.StartsWith("token=", StringComparison.OrdinalIgnoreCase))
                return item[6..].Trim();
            var idx = item.IndexOf(':');
            if (idx > 0 && item[..idx].Trim().Equals("token", StringComparison.OrdinalIgnoreCase))
                return item[(idx + 1)..].Trim();
        }

        return text;
    }

    // ---------------- 登录态校验 ----------------

    public async Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var (ok, message, user) = await QueryUserAsync(account.Secret("token"), cancellationToken);
        if (!ok)
            return SessionCheck.Fail(message);

        var roles = account.Roles;
        var (rolesOk, _, fetched) = await QueryRolesAsync(account, cancellationToken);
        if (rolesOk && fetched.Count > 0)
            roles = fetched.Select(ToRoleInfo).ToList();

        var identity = string.IsNullOrEmpty(user.UserId) ? account.Identity : user.UserId;
        return SessionCheck.Ok(string.IsNullOrEmpty(user.Name) ? account.DisplayName : user.Name, identity, roles);
    }

    private RoleInfo ToRoleInfo(KuroRole role) => new()
    {
        Game = role.GameName,
        GameKey = role.GameId,
        Name = string.IsNullOrEmpty(role.RoleName) ? role.RoleId : role.RoleName,
        Uid = role.RoleId,
        Server = role.ServerName,
        Region = role.ServerId,
        Selected = IsGameSupported(role.GameId, role.GameName),
    };

    // ---------------- 签到 ----------------

    public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken)
    {
        var outcomes = new List<CheckinOutcome>();
        var (rolesOk, roleMessage, roles) = await QueryRolesAsync(account, cancellationToken);
        if (!rolesOk)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, roleMessage));
            return outcomes;
        }

        // 按账号里勾选的角色筛选（角色列表可能是旧数据，按 Uid+GameKey 匹配当前角色）
        var selected = new List<KuroRole>();
        if (account.Roles.Count == 0)
        {
            selected.AddRange(roles.Where(r => IsGameSupported(r.GameId, r.GameName)));
        }
        else
        {
            foreach (var fresh in roles)
            {
                var matched = account.Roles.Any(stored => stored.Selected
                    && (string.IsNullOrEmpty(stored.Uid)
                        ? stored.Game == fresh.GameName
                        : stored.Uid == fresh.RoleId
                          && (string.IsNullOrEmpty(stored.GameKey) || stored.GameKey == fresh.GameId)));
                if (matched && !selected.Any(r => r.GameId == fresh.GameId && r.RoleId == fresh.RoleId && r.ServerId == fresh.ServerId))
                    selected.Add(fresh);
            }
        }

        if (selected.Count == 0)
        {
            var hadSelection = account.Roles.Any(r => r.Selected);
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false,
                hadSelection
                    ? "账号下未找到已勾选的角色（可能已换绑），请先点击「校验登录态」刷新角色"
                    : "未选择要签到的游戏（请右键账号或点击「选择游戏」勾选）"));
            return outcomes;
        }

        // 第一步：社区打卡（每个已选游戏各一次）
        foreach (var game in selected
                     .GroupBy(r => r.GameId)
                     .Select(g => g.First()))
        {
            var res = await CommunitySignAsync(account, game, cancellationToken);
            outcomes.Add(Outcome(account, "社区签到", game.GameName, string.Empty, res.ok, res.already, res.message));
        }

        // 第二步：游戏签到福利
        var userId = account.Identity;
        if (string.IsNullOrEmpty(userId))
        {
            var (ok, _, user) = await QueryUserAsync(account.Secret("token"), cancellationToken);
            if (ok)
                userId = user.UserId;
        }

        var reqMonth = DateTime.Now.ToString("MM");

        foreach (var role in selected)
        {
            var initForm = Form(
                ("gameId", role.GameId),
                ("serverId", role.ServerId),
                ("roleId", role.RoleId),
                ("userId", userId));
            var init = await HttpUtil.SendAsync(
                HttpMethod.Post, $"{Base}/encourage/signIn/initSignInV2",
                BuildHeaders(account), formBody: initForm, cancellationToken: cancellationToken);

            if (init.Code == 220)
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), false, false,
                    "登录状态已过期，需要重新登录"));
                continue;
            }

            if (init.Code != 200)
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), false, false,
                    $"查询签到状态失败：{Describe(init)}"));
                continue;
            }

            var initData = init.Json?["data"];
            if (ReadBool(initData?["isSigIn"]) || ReadBool(initData?["isSignIn"]))
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), true, true, "今日已签到"));
                continue;
            }

            var signForm = Form(
                ("gameId", role.GameId),
                ("serverId", role.ServerId),
                ("roleId", role.RoleId),
                ("userId", userId),
                ("reqMonth", reqMonth));
            var response = await HttpUtil.SendAsync(
                HttpMethod.Post, $"{Base}/encourage/signIn/v2",
                BuildHeaders(account), formBody: signForm, cancellationToken: cancellationToken);

            var code = response.Code;
            var message = response.Message;
            var already = code == 1511 || LooksAlreadySigned(message);

            if (code == 200)
            {
                var dataText = response.Json?["data"]?.ToString() ?? string.Empty;
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), true, false,
                    string.IsNullOrEmpty(dataText) || dataText == "签到完成"
                        ? "签到成功"
                        : $"签到成功：{dataText}"));
            }
            else if (already)
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), true, true, "今日已签到"));
            }
            else if (code == 220)
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), false, false,
                    "登录状态已过期，需要重新登录"));
            }
            else
            {
                outcomes.Add(Outcome(account, "游戏签到", role.GameName, RoleLabel(role), false, false,
                    $"签到失败：{Describe(response)}"));
            }
        }

        return outcomes;
    }

    private async Task<(bool ok, bool already, string message)> CommunitySignAsync(
        AccountRecord account, KuroRole game, CancellationToken cancellationToken)
    {
        var form = Form(("gameId", game.GameId));
        var response = await HttpUtil.SendAsync(
            HttpMethod.Post, $"{Base}/user/signIn", BuildHeaders(account),
            formBody: form, cancellationToken: cancellationToken);

        var code = response.Code;
        var message = response.Message;
        if (code == 200)
        {
            var gains = ReadGains(response.Json?["data"]?["gainVoList"]);
            return (true, false, string.IsNullOrEmpty(gains) ? "社区签到成功" : $"社区签到成功，获得 {gains}");
        }

        if (code == 1511 || LooksAlreadySigned(message))
            return (true, true, "今日已签到");
        if (code == 220)
            return (false, false, "登录状态已过期，需要重新登录");
        if (code == 1505)
            return (false, false, $"社区签到活动已结束：{message}（1505）");
        return (false, false, $"社区签到失败：{Describe(response)}");
    }

    private static string ReadGains(JsonNode? gainVoList)
    {
        if (gainVoList is not JsonArray array || array.Count == 0)
            return string.Empty;

        var parts = new List<string>();
        foreach (var item in array)
        {
            if (item == null)
                continue;
            var type = item["gainType"]?.ToString() ?? string.Empty;
            var value = item["gainValue"]?.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(value))
                continue;
            parts.Add(string.IsNullOrEmpty(type) ? value : $"{type} ×{value}");
        }

        return string.Join("、", parts);
    }

    private static string RoleLabel(KuroRole role)
        => string.IsNullOrEmpty(role.ServerName)
            ? role.RoleName
            : $"{role.RoleName}（{role.ServerName}）";

    private CheckinOutcome Outcome(AccountRecord account, string step, string game, string role,
        bool success, bool already, string message) => new()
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
    };

    // ---------------- 内部 ----------------

    private static string Form(params (string key, string value)[] pairs)
        => string.Join("&", pairs.Select(p => $"{p.key}={Uri.EscapeDataString(p.value ?? string.Empty)}"));

    private async Task<(bool ok, string message, KuroUser user)> QueryUserAsync(
        string token, CancellationToken cancellationToken)
    {
        var response = await HttpUtil.SendAsync(
            HttpMethod.Post, $"{Base}/user/mineV2", BaseHeaders(token), formBody: string.Empty,
            cancellationToken: cancellationToken);

        var code = response.Code;
        if (code != 200)
        {
            var hint = code == 220 ? "token 无效或已过期，请重新导入" : $"账号信息查询失败：{Describe(response)}";
            return (false, hint, new KuroUser(string.Empty, string.Empty));
        }

        var data = response.Json?["data"];
        return (true, string.Empty, new KuroUser(
            data?["userId"]?.ToString() ?? string.Empty,
            data?["userName"]?.ToString() ?? string.Empty));
    }

    private async Task<(bool ok, string message, List<KuroRole> roles)> QueryRolesAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        foreach (var path in new[] { "/gamer/role/list", "/user/role/findRoleList" })
        {
            var response = await HttpUtil.SendAsync(
                HttpMethod.Post, Base + path, BuildHeaders(account), formBody: string.Empty,
                cancellationToken: cancellationToken);

            if (response.Code != 200)
            {
                if (response.Code == 220)
                    return (false, "登录状态已过期，需要重新导入 token", new List<KuroRole>());
                continue;
            }

            var roles = ParseRoles(response.Json?["data"]);
            if (roles.Count > 0)
                return (true, string.Empty, roles);
        }

        return (true, string.Empty, new List<KuroRole>());
    }

    private static List<KuroRole> ParseRoles(JsonNode? data)
    {
        var roles = new List<KuroRole>();
        if (data == null)
            return roles;

        var array = data as JsonArray ?? data["roleList"] as JsonArray ?? data["list"] as JsonArray;
        if (array == null)
            return roles;

        foreach (var node in array)
        {
            if (node == null)
                continue;
            var roleId = node["roleId"]?.ToString() ?? string.Empty;
            var gameId = node["gameId"]?.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(roleId) || string.IsNullOrEmpty(gameId))
                continue;

            var gameName = node["gameName"]?.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(gameName))
            {
                gameName = gameId switch
                {
                    "2" => "战双帕弥什",
                    "3" => "鸣潮",
                    _ => $"游戏 {gameId}",
                };
            }

            roles.Add(new KuroRole(
                gameId,
                node["serverId"]?.ToString() ?? string.Empty,
                roleId,
                node["roleName"]?.ToString() ?? node["nickName"]?.ToString() ?? string.Empty,
                node["serverName"]?.ToString() ?? string.Empty,
                gameName));
        }

        return roles;
    }

    private static Dictionary<string, string> BaseHeaders(string token) => new()
    {
        ["User-Agent"] = UserAgent,
        ["source"] = "android",
        ["version"] = "2.2.0",
        ["versionCode"] = "2200",
        ["osVersion"] = "Android",
        ["countryCode"] = "CN",
        ["lang"] = "zh-Hans",
        ["model"] = "23127PN0CC",
        ["channelId"] = "1",
        ["distinct_id"] = Guid.NewGuid().ToString(),
        ["devcode"] = $"127.0.0.1, {UserAgent}",
        ["token"] = token,
        ["Accept"] = "application/json, text/plain, */*",
        ["Origin"] = "https://web-static.kurobbs.com",
    };

    private static Dictionary<string, string> BuildHeaders(AccountRecord account)
        => BaseHeaders(account.Secret("token"));

    private static bool LooksAlreadySigned(string message)
        => message.Contains("已签到", StringComparison.Ordinal)
           || message.Contains("已经签到", StringComparison.Ordinal)
           || message.Contains("请勿重复签到", StringComparison.Ordinal)
           || message.Contains("重复签到", StringComparison.Ordinal);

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
            return node.ToString() is "true" or "True" or "1";
        }
    }

    private static string Describe(ApiResponse response)
        => string.IsNullOrEmpty(response.Message) ? $"HTTP {response.StatusCode}" : $"{response.Message}（{response.RetCode}）";

    private sealed record KuroUser(string UserId, string Name);

    private sealed record KuroRole(
        string GameId,
        string ServerId,
        string RoleId,
        string RoleName,
        string ServerName,
        string GameName);
}
