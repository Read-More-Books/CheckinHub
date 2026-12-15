using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Adapters;

/// <summary>
/// 森空岛（明日方舟 / 明日方舟：终末地）。
/// 登录：hypergryph 扫码（gen_scan/login → scan_status → token_by_scan_code → oauth2/grant → generate_cred_by_code）。
/// 签到分两步：
///   1) 检票：POST /api/v1/score/checkin（body {"gameId": 板块 id}，明日方舟=1、终末地=3）
///   2) 游戏签到：明日方舟 POST /api/v1/game/attendance（gameId=区服/渠道 id，uid=角色 uid）；
///      终末地 POST /web/v1/game/endfield/attendance（空 body，header sk-game-role: 3_{roleId}_{serverId}）
/// 所有请求需 HMAC-SHA256 + MD5 签名：md5(hmac_sha256(token, pathAndQuery + body + timestamp + headerJson))。
/// </summary>
public sealed class SklandAdapter : ICommunityAdapter
{
    private const string AsBase = "https://as.hypergryph.com";
    private const string ZonaiBase = "https://zonai.skland.com";
    private const string AppCode = "4ca99fa6b56cc2ba";

    private const string SignVersion = "1.21.0";

    private const string UserAgent =
        "Skland/1.21.0 (com.hypergryph.skland; build:102100065; Android 34; ) Okhttp/4.11.0";

    private const string GrantUserAgent =
        "Skland/1.5.1 (com.hypergryph.skland; build:100501001; Android 34; ) Okhttp/4.11.0";

    public Community Community => Community.Skland;

    public bool SupportsQrLogin => true;

    public string ImportHint =>
        "森空岛可通过扫码登录。若需手动导入，请粘贴 JSON：{\"cred\":\"...\",\"token\":\"...\"}。";

    public bool IsGameSupported(string gameKey, string gameName)
    {
        if (gameKey is "arknights" or "endfield")
            return true;
        return gameName.Contains("终末地", StringComparison.Ordinal)
               || gameName.Contains("明日方舟", StringComparison.Ordinal);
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

        return await ExchangeTokenAsync(token, cancellationToken);
    }

    private async Task<AccountRecord> ExchangeTokenAsync(string token, CancellationToken cancellationToken)
    {
        var grantResponse = await HttpUtil.PostJsonAsync(
            $"{AsBase}/user/oauth2/v2/grant",
            JsonSerializer.Serialize(new { appCode = AppCode, type = 0, token }),
            new Dictionary<string, string>
            {
                ["User-Agent"] = GrantUserAgent,
                ["Connection"] = "close",
            },
            cancellationToken);

        var grantCode = Str(grantResponse.Json?["data"]?["code"]);
        if (string.IsNullOrEmpty(grantCode))
            throw new InvalidOperationException($"授权码换取失败：{Describe(grantResponse)}");

        var did = NewDeviceId();
        var credHeaders = new Dictionary<string, string>
        {
            ["referer"] = "https://www.skland.com/",
            ["origin"] = "https://www.skland.com",
            ["dId"] = did,
            ["platform"] = "3",
            ["timestamp"] = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(),
            ["vName"] = "1.0.0",
        };

        var credResponse = await HttpUtil.PostJsonAsync(
            $"{ZonaiBase}/web/v1/user/auth/generate_cred_by_code",
            JsonSerializer.Serialize(new { code = grantCode, kind = 1 }),
            credHeaders,
            cancellationToken);

        var code = ReadInt(credResponse.Json?["code"]);
        var cred = Str(credResponse.Json?["data"]?["cred"]);
        var credToken = Str(credResponse.Json?["data"]?["token"]);
        var userId = Str(credResponse.Json?["data"]?["userId"]);

        if (code != 0 || string.IsNullOrEmpty(cred) || string.IsNullOrEmpty(credToken))
            throw new InvalidOperationException($"凭据获取失败：{Describe(credResponse)}");

        var account = new AccountRecord
        {
            Community = Community.Skland,
            DisplayName = "森空岛账号",
            Identity = userId,
            Secrets = { ["cred"] = cred, ["token"] = credToken, ["did"] = did },
        };

        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken);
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

    // ---------------- 手动导入 ----------------

    public async Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken)
    {
        var text = (rawText ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;

        string? cred = null, token = null;
        try
        {
            var node = JsonNode.Parse(text);
            cred = Str(node?["cred"]);
            if (cred.Length == 0)
                cred = Str(node?["data"]?["cred"]);
            token = Str(node?["token"]);
            if (token.Length == 0)
                token = Str(node?["data"]?["token"]);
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
            }
        }

        if (string.IsNullOrEmpty(cred) || string.IsNullOrEmpty(token))
            throw new InvalidOperationException("未能解析出 cred / token，请检查粘贴内容");

        var account = new AccountRecord
        {
            Community = Community.Skland,
            DisplayName = "森空岛账号",
            Secrets = { ["cred"] = cred, ["token"] = token, ["did"] = NewDeviceId() },
        };

        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken);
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
        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken);
        if (!ok)
            return SessionCheck.Fail(message);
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
        var (ok, message, bindings) = await QueryBindingsAsync(account, cancellationToken);
        if (!ok)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, message));
            return outcomes;
        }

        if (bindings.Count == 0)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false, "该账号未绑定森空岛游戏角色"));
            return outcomes;
        }

        // 按账号里勾选的角色筛选
        var selected = new List<Binding>();
        if (account.Roles.Count == 0)
        {
            selected.AddRange(bindings.Where(b => IsGameSupported(b.AppCode, b.AppName)));
        }
        else
        {
            foreach (var stored in account.Roles.Where(r => r.Selected))
            {
                var fresh = bindings.FirstOrDefault(b =>
                                b.Uid == stored.Uid &&
                                (string.IsNullOrEmpty(stored.GameKey) || stored.GameKey == b.AppCode))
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
        }

        if (selected.Count == 0 && outcomes.Count == 0)
        {
            outcomes.Add(Outcome(account, "游戏签到", string.Empty, string.Empty, false, false,
                "未选择要签到的游戏（请右键账号或点击「选择游戏」勾选）"));
            return outcomes;
        }

        foreach (var binding in selected)
        {
            if (!IsGameSupported(binding.AppCode, binding.AppName))
            {
                outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                    $"暂不支持「{binding.AppName}」自动签到，请在「选择游戏」中取消勾选"));
                continue;
            }

            // 第一步：检票（社区/游戏内签到）
            var boardId = binding.IsEndfield ? "3" : "1";
            var boardBody = HttpUtil.CompactJson(new { gameId = boardId });
            var board = await SendSignedAsync(
                account, HttpMethod.Post, "/api/v1/score/checkin", boardBody, null, cancellationToken);
            var boardCode = ReadInt(board.Json?["code"]);
            var boardMsg = Str(board.Json?["message"]);
            var boardAlready = LooksAlreadySigned(boardMsg) || boardCode == 10001;

            if (boardCode == 0)
            {
                var boardReward = ReadReward(board.Json?["data"]);
                outcomes.Add(Outcome(account, "检票", binding.AppName, binding.Nickname, true, false,
                    string.IsNullOrEmpty(boardReward) ? "检票成功" : $"检票成功，获得 {boardReward}"));
            }
            else if (boardAlready)
            {
                outcomes.Add(Outcome(account, "检票", binding.AppName, binding.Nickname, true, true, "今日已检票"));
            }
            else if (boardCode is 10000 or 10002)
            {
                outcomes.Add(Outcome(account, "检票", binding.AppName, binding.Nickname, false, false,
                    "登录状态已过期，需要重新登录"));
            }
            else
            {
                outcomes.Add(Outcome(account, "检票", binding.AppName, binding.Nickname, false, false,
                    $"检票失败：{Describe(board)}"));
            }

            // 第二步：游戏签到奖励
            string attendancePath;
            string attendanceBody;
            Dictionary<string, string>? extraHeaders = null;
            if (binding.IsEndfield)
            {
                if (string.IsNullOrEmpty(binding.RoleId) || string.IsNullOrEmpty(binding.ServerId))
                {
                    outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                        "终末地角色信息不完整（缺少 roleId/serverId），请先校验登录态刷新角色"));
                    continue;
                }

                attendancePath = "/web/v1/game/endfield/attendance";
                attendanceBody = "{}";
                extraHeaders = new Dictionary<string, string>
                {
                    ["sk-game-role"] = $"3_{binding.RoleId}_{binding.ServerId}",
                };
            }
            else
            {
                if (string.IsNullOrEmpty(binding.ServerId) || string.IsNullOrEmpty(binding.Uid))
                {
                    outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                        "角色信息不完整（缺少区服/uid），请先校验登录态刷新角色"));
                    continue;
                }

                attendancePath = "/api/v1/game/attendance";
                attendanceBody = HttpUtil.CompactJson(new { gameId = binding.ServerId, uid = binding.Uid });
            }

            var attendance = await SendSignedAsync(
                account, HttpMethod.Post, attendancePath, attendanceBody, extraHeaders, cancellationToken);
            var code = ReadInt(attendance.Json?["code"]);
            var msg = Str(attendance.Json?["message"]);
            var already = code == 10001 || LooksAlreadySigned(msg);

            if (code == 0)
            {
                var reward = ReadReward(attendance.Json?["data"]);
                outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, true, false,
                    string.IsNullOrEmpty(reward) ? "签到成功" : $"签到成功，获得 {reward}"));
            }
            else if (already)
            {
                outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, true, true, "今日已签到"));
            }
            else if (code is 10000 or 10002)
            {
                outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                    "登录状态已过期，需要重新登录"));
            }
            else
            {
                outcomes.Add(Outcome(account, "游戏签到", binding.AppName, binding.Nickname, false, false,
                    $"签到失败：{Describe(attendance)}"));
            }
        }

        return outcomes;
    }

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

    private static string ReadReward(JsonNode? data)
    {
        if (data == null)
            return string.Empty;

        // 明日方舟：data.awards [{resource:{name}, count}]
        if (data["awards"] is JsonArray awards && awards.Count > 0)
        {
            var parts = new List<string>();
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

            if (parts.Count > 0)
                return string.Join("、", parts);
        }

        // 终末地：data.awardIds + data.resourceInfoMap {id:{name,count}}
        if (data["awardIds"] is JsonArray awardIds && data["resourceInfoMap"] is JsonObject map)
        {
            var parts = new List<string>();
            foreach (var idNode in awardIds)
            {
                var id = idNode is JsonObject idObject
                    ? FirstNonEmpty(idObject, "id", "awardId", "award_id", "itemId", "resourceId")
                    : Str(idNode);
                if (string.IsNullOrEmpty(id))
                    continue;
                var info = map[id] as JsonObject;
                if (info == null)
                {
                    info = map
                        .Where(kv => kv.Value is JsonObject value &&
                                     (Str(value["id"]) == id || Str(value["awardId"]) == id))
                        .Select(kv => kv.Value as JsonObject)
                        .FirstOrDefault();
                }
                if (info == null)
                    continue;
                var name = Str(info["name"]);
                var count = ReadInt(info["count"]);
                if (count <= 0)
                    count = ReadInt(info["cnt"]);
                if (string.IsNullOrEmpty(name))
                    name = id;
                parts.Add(count > 0 ? $"{name} ×{count}" : name);
            }

            if (parts.Count > 0)
                return string.Join("、", parts);
        }

        return string.Empty;
    }

    // ---------------- 内部 ----------------

    private async Task<(bool ok, string message, List<Binding> bindings)> QueryBindingsAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        var response = await SendSignedAsync(
            account, HttpMethod.Get, "/api/v1/game/player/binding", null, null, cancellationToken);
        var code = ReadInt(response.Json?["code"]);
        if (code != 0)
        {
            var msg = Str(response.Json?["message"]);
            var hint = code is 10000 or 10002 || msg.Contains("登录", StringComparison.Ordinal)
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
                    foreach (var role in bindingList)
                        AddBinding(appCode, appName, isEndfield, role, bindings);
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

    private async Task<ApiResponse> SendSignedAsync(
        AccountRecord account, HttpMethod method, string pathAndQuery, string? jsonBody,
        Dictionary<string, string>? extraHeaders, CancellationToken cancellationToken)
    {
        var headers = BuildSignedHeaders(account, pathAndQuery, jsonBody, extraHeaders);
        var url = ZonaiBase + pathAndQuery;
        return method == HttpMethod.Get
            ? await HttpUtil.GetAsync(url, headers, cancellationToken)
            : await HttpUtil.PostJsonAsync(url, jsonBody ?? string.Empty, headers, cancellationToken);
    }

    private static Dictionary<string, string> BuildSignedHeaders(
        AccountRecord account, string pathAndQuery, string? jsonBody, Dictionary<string, string>? extraHeaders)
    {
        var token = account.Secret("token");
        var did = account.Secret("did");
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        var headerJson =
            $"{{\"platform\":\"1\",\"timestamp\":\"{timestamp}\",\"dId\":\"{did}\",\"vName\":\"{SignVersion}\"}}";
        var payload = pathAndQuery + (jsonBody ?? string.Empty) + timestamp + headerJson;
        var hmac = Crypto.HmacSha256Hex(token, payload);
        var sign = Crypto.Md5Hex(hmac);

        var headers = new Dictionary<string, string>
        {
            ["Cred"] = account.Secret("cred"),
            ["Sign"] = sign,
            ["Did"] = did,
            ["Platform"] = "1",
            ["Timestamp"] = timestamp,
            ["Vname"] = SignVersion,
            ["User-Agent"] = UserAgent,
            ["Origin"] = "https://game.skland.com",
            ["Referer"] = "https://game.skland.com/",
            ["Accept-Encoding"] = "gzip",
        };

        if (extraHeaders != null)
        {
            foreach (var (key, value) in extraHeaders)
                headers[key] = value;
        }

        return headers;
    }

    private static Dictionary<string, string> JsonHeaders() => new()
    {
        ["Origin"] = "https://user.hypergryph.com",
        ["Referer"] = "https://user.hypergryph.com/",
        ["User-Agent"] = UserAgent,
    };

    private static string NewDeviceId() => Guid.NewGuid().ToString().ToUpperInvariant();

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
