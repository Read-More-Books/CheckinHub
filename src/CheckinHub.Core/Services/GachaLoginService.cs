using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Core.Services;

/// <summary>官方 genAuthKey 为抽卡记录签发的短期只读凭据，仅在内存中使用，不落盘。</summary>
public sealed class GachaIssuedAuthorization
{
    public bool Ok { get; init; }
    public string Error { get; init; } = string.Empty;
    public string AuthKey { get; init; } = string.Empty;
    public int AuthKeyVer { get; init; } = 1;
    public int SignType { get; init; } = 2;
    public string GameKey { get; init; } = string.Empty;
    public string GameBiz { get; init; } = string.Empty;
    public string Uid { get; init; } = string.Empty;
    public string Region { get; init; } = string.Empty;

    /// <summary>把服务端签发的 authkey 包装成现有只读分页客户端使用的参数；不是从用户输入解析的主机。</summary>
    public GachaLinkInfo ToLinkInfo()
    {
        var fields = new List<KeyValuePair<string, string>>
        {
            new("authkey", AuthKey),
            new("authkey_ver", AuthKeyVer.ToString()),
            new("sign_type", SignType.ToString()),
            new("auth_appid", "webview_gacha"),
            new("lang", "zh-cn"),
            new("game_biz", GameBiz),
            new("region", Region),
        };
        return new GachaLinkInfo
        {
            GameKey = GameKey,
            AuthKind = "mihoyo",
            AuthKey = AuthKey,
            Region = Region,
            Lang = "zh-cn",
            Overseas = false,
            Query = fields.Where(f => f.Value.Length > 0)
                .Select(f => new KeyValuePair<string, string>(Uri.EscapeDataString(f.Key), Uri.EscapeDataString(f.Value)))
                .ToList(),
        };
    }
}

/// <summary>已有登录态的一对账号角色，只存在内存中供「用已登录账号读取」选择。</summary>
public sealed class GachaStoredLogin
{
    public AccountRecord Account { get; init; } = null!;
    public RoleInfo Role { get; init; } = null!;
    public string GameKey { get; init; } = string.Empty;
    public string Label => $"{Account.DisplayName} · {Role.Name} · UID {Role.Uid}";
}

/// <summary>
/// 低门槛抽卡导入：复用 App 已登录的米游社会话（保存在应用加密配置中），或刚完成的官方扫码会话，
/// 在内存中调用米游社 App 的 binding/api/genAuthKey 为原神 / 绝区零签发 webview_gacha 只读 authkey，
/// 再交给现有 GachaService 拉取、合并、分析。token 与 authkey 不写日志、不写设置、不写抽卡 JSON。
/// 星穹铁道不在此路径：截至 v1.3 的社区实测，genAuthKey 不能为星铁标准跃迁签发有效记录链接；
/// 星铁保留官方链接手导与 UIGF/SRGF 文件导入，不把失败包装成登录即读。
/// </summary>
public static class GachaLoginService
{
    // 与成熟开源客户端 TeyvatGuide 当前客户端版本一致的签名参数（miHoYoBBS 2.121.0）。
    public const string AppVersion = "2.121.0";
    private const string Lk2Salt = "d07ea534b4de60624e6fdeaab893c2f6";
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) miHoYoBBS/2.121.0";
    private static readonly string[] TakumiHosts =
    {
        "https://api-takumi.mihoyo.com",
        "https://api-takumi.miyoushe.com",
    };
    private const string GenAuthKeyPath = "/binding/api/genAuthKey";

    /// <summary>只有原神、绝区零有经公开实现验证可用的 stoken→gacha authkey 签发路径。</summary>
    public static bool SupportsDirectLogin(string? gameKey) => gameKey is "genshin" or "zzz";

    public static string? GameBizFor(string? gameKey) => gameKey switch
    {
        "genshin" => "hk4e_cn",
        "zzz" => "nap_cn",
        _ => null,
    };

    /// <summary>从已保存账号中找可零额外登录直接签发只读凭据的角色；只读内存，不主动刷新或改写账号。</summary>
    public static IReadOnlyList<GachaStoredLogin> FindStoredLogins(AppProfile? profile, string gameKey)
    {
        if (profile == null || !SupportsDirectLogin(gameKey)) return Array.Empty<GachaStoredLogin>();
        var result = new List<GachaStoredLogin>();
        foreach (var account in profile.Accounts)
        {
            if (account.Community != Community.MiHoYo || string.IsNullOrWhiteSpace(account.Secret("stoken")))
                continue;
            foreach (var role in account.Roles)
            {
                if (GachaGameCatalog.GameKeyFromBiz(role.GameKey) != gameKey) continue;
                if (string.IsNullOrWhiteSpace(role.Uid) || string.IsNullOrWhiteSpace(role.Region)) continue;
                result.Add(new GachaStoredLogin { Account = account, Role = role, GameKey = gameKey });
            }
        }
        return result;
    }

    /// <summary>
    /// 星铁官方官方跃迁统计（路线 A）：复用已加密保存的米游社登录态与星铁角色，不重新扫码/登录。
    /// 只找有 cookie 或 stoken 的米游社账号；不发起网络请求，不改写账号。
    /// </summary>
    public static IReadOnlyList<GachaStoredLogin> FindHsrOfficialStatsLogins(AppProfile? profile)
    {
        if (profile == null) return Array.Empty<GachaStoredLogin>();
        var result = new List<GachaStoredLogin>();
        foreach (var account in profile.Accounts)
        {
            if (account.Community != Community.MiHoYo) continue;
            if (string.IsNullOrWhiteSpace(account.Secret("cookie")) && string.IsNullOrWhiteSpace(account.Secret("stoken"))) continue;
            foreach (var role in account.Roles)
            {
                var isHsr = GachaGameCatalog.GameKeyFromBiz(role.GameKey) == "hsr"
                    || string.Equals(role.GameKey, "hsr", StringComparison.OrdinalIgnoreCase)
                    || (string.IsNullOrEmpty(role.GameKey) && role.Game.Contains("星穹铁道", StringComparison.Ordinal));
                if (!isHsr || string.IsNullOrWhiteSpace(role.Uid)) continue;
                result.Add(new GachaStoredLogin { Account = account, Role = role, GameKey = "hsr" });
            }
        }
        return result;
    }

    /// <summary>
    /// v3.7：找出可免额外操作读取抽卡的森空岛账号与角色。只读已解锁的内存资料，不改账号、不联网、不索取新密码或 token。
    /// 登录原始 hgToken 是森空岛签到已在使用的同一份；派生读取凭据不会回写账号。
    /// </summary>
    public static IReadOnlyList<GachaStoredLogin> FindSklandLogins(AppProfile? profile, string gameKey)
    {
        if (profile == null || gameKey is not ("arknights" or "endfield")) return Array.Empty<GachaStoredLogin>();
        var result = new List<GachaStoredLogin>();
        foreach (var account in profile.Accounts)
        {
            if (account.Community != Community.Skland || string.IsNullOrWhiteSpace(account.Secret("hgToken")))
                continue;
            foreach (var role in account.Roles)
            {
                var key = (role.GameKey ?? string.Empty).Trim().ToLowerInvariant();
                var name = role.Game ?? string.Empty;
                var matches = gameKey == "arknights"
                    ? key == "arknights" || key.Length == 0 && name.Contains("明日方舟", StringComparison.Ordinal) && !name.Contains("终末地", StringComparison.Ordinal)
                    : key == "endfield" || key.Length == 0 && name.Contains("终末地", StringComparison.Ordinal);
                if (!matches || string.IsNullOrWhiteSpace(role.Uid)) continue;
                if (gameKey == "endfield" && (string.IsNullOrWhiteSpace(role.Region) || !role.Region.All(char.IsAsciiDigit))) continue;
                result.Add(new GachaStoredLogin { Account = account, Role = role, GameKey = gameKey });
            }
        }
        return result;
    }

    /// <summary>DS1：md5("salt={salt}&t={timestamp}&r={nonce}")；时间与 nonce 显式传入便于固定向量单测。</summary>
    public static string BuildAuthorizationHeader(string salt, long timestamp, string nonce)
    {
        var hash = Crypto.Md5Hex($"salt={salt}&t={timestamp}&r={nonce}");
        return $"{timestamp},{nonce},{hash}";
    }

    /// <summary>请求头只在调用期间存在，包含 stoken 与短期签名，不返回给调用者保存。</summary>
    internal static Dictionary<string, string> BuildIssueHeaders(
        string stoken, string mid, string uid, string deviceId, string deviceFp, string body, long timestamp, string nonce)
    {
        var cookie = new List<string>();
        if (uid.Length > 0)
        {
            cookie.Add("account_id=" + uid);
            cookie.Add("stuid=" + uid);
        }
        if (mid.Length > 0) cookie.Add("mid=" + mid);
        cookie.Add("stoken=" + stoken);
        var headers = new Dictionary<string, string>
        {
            ["Accept"] = "application/json",
            ["Content-Type"] = "application/json; charset=UTF-8",
            ["User-Agent"] = UserAgent,
            ["x-rpc-app_version"] = AppVersion,
            ["x-rpc-client_type"] = "5",
            ["x-requested-with"] = "com.mihoyo.hyperion",
            ["Referer"] = "https://webstatic.mihoyo.com",
            ["x-rpc-device_id"] = deviceId,
            ["DS"] = BuildAuthorizationHeader(Lk2Salt, timestamp, nonce),
            ["Cookie"] = string.Join("; ", cookie),
        };
        if (!string.IsNullOrWhiteSpace(deviceFp))
            headers["x-rpc-device_fp"] = deviceFp;
        return headers;
    }

    public static GachaIssuedAuthorization ParseIssueResponse(ApiResponse response, string gameKey, string uid, string region)
    {
        if (!response.HttpOk || response.Json == null)
        {
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid, Region = region,
                Error = $"读取官方授权时网络或服务异常（HTTP {response.StatusCode}），未更改本机记录。" };
        }
        var code = ReadInt(response.Json["retcode"]);
        var message = response.Json["message"]?.ToString() ?? string.Empty;
        if (code != 0)
        {
            var error = code switch
            {
                -100 or -101 => "米游社登录已失效，请重新扫码或重新登录后再读取。本次没有修改已有记录。",
                -10001 or -10002 or -10003 => $"官方授权接口未接受本次客户端签名（retcode {code}）。请保留现有记录，用官方分享链接或文件导入；这是客户端兼容问题，不是账号错误。",
                _ => $"官方没有签发只读抽卡授权（{message}，retcode {code}）。本次没有修改已有记录。",
            };
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid, Region = region, Error = error };
        }
        var data = response.Json["data"];
        var key = data?["authkey"]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
        {
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid, Region = region,
                Error = "官方返回成功但未包含只读抽卡授权；未修改已有记录。" };
        }
        var biz = GameBizFor(gameKey) ?? string.Empty;
        return new GachaIssuedAuthorization
        {
            Ok = true,
            AuthKey = key,
            AuthKeyVer = ReadInt(data?["authkey_ver"]) is var ver && ver > 0 ? ver : 1,
            SignType = ReadInt(data?["sign_type"]) is var sign && sign > 0 ? sign : 2,
            GameKey = gameKey,
            GameBiz = biz,
            Uid = uid,
            Region = region,
        };
    }

    /// <summary>向固定官方 Takumi 主机签发只读 authkey；成功后立即返回内存对象，不持久化。</summary>
    public static async Task<GachaIssuedAuthorization> IssueAuthKeyAsync(
        string gameKey, string uid, string region, string stoken, string mid, string accountId,
        string deviceId, string deviceFp, CancellationToken cancellationToken)
    {
        var biz = GameBizFor(gameKey);
        if (biz == null || !SupportsDirectLogin(gameKey))
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid, Region = region, Error = "该游戏的官方接口暂不支持用登录态自动签发抽卡记录授权；请用官方分享链接或 UIGF/SRGF 文件导入。" };
        if (string.IsNullOrWhiteSpace(stoken))
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid, Region = region, Error = "当前账号没有可用的米游社登录态，请重新扫码登录后再读取。" };
        if (!long.TryParse(uid?.Trim(), out var numericUid) || numericUid <= 0)
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid ?? string.Empty, Region = region, Error = "游戏 UID 格式不正确，无法签发只读授权。" };
        if (string.IsNullOrWhiteSpace(region))
            return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid ?? string.Empty, Region = region ?? string.Empty, Error = "缺少游戏区服信息，请重新读取角色列表后再试。" };
        var gid = string.IsNullOrWhiteSpace(deviceId) ? Guid.NewGuid().ToString() : deviceId;
        var body = JsonSerializer.Serialize(new
        {
            auth_appid = "webview_gacha",
            game_biz = biz,
            game_uid = numericUid,
            region = region,
        });
        var nonce = RandomString(6);
        var headers = BuildIssueHeaders(stoken, mid ?? string.Empty, string.IsNullOrWhiteSpace(accountId) ? uid! : accountId, gid, deviceFp ?? string.Empty, body, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), nonce);
        HttpRequestException? lastNetwork = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(18));
        foreach (var host in TakumiHosts)
        {
            try
            {
                var response = await HttpUtil.PostJsonAsync(host + GenAuthKeyPath, body, headers, timeout.Token).ConfigureAwait(false);
                return ParseIssueResponse(response, gameKey, uid!, region);
            }
            catch (HttpRequestException ex)
            {
                lastNetwork = ex;
                // 同一组官方主机备用域名；仅网络失败才重试，业务错误不反复请求。
            }
        }
        return new GachaIssuedAuthorization { GameKey = gameKey, Uid = uid!, Region = region,
            Error = "连接米游社官方授权接口失败：" + (lastNetwork?.Message ?? "网络不可用") + "。已保存的抽卡记录不受影响。" };
    }

    /// <summary>登录态（内存）→ 签发 → 现有分页客户端 → 本机合并分析的完整服务层入口。</summary>
    public static async Task<GachaFetchResult> FetchWithStoredCredentialsAsync(
        GachaService service, string gameKey, string uid, string region, string stoken, string mid, string accountId,
        string deviceId, string deviceFp, CancellationToken cancellationToken, IProgress<string>? progress = null)
    {
        progress?.Report("正在用米游社登录态签发只读抽卡授权…");
        var issued = await IssueAuthKeyAsync(gameKey, uid, region, stoken, mid, accountId, deviceId, deviceFp, cancellationToken).ConfigureAwait(false);
        if (!issued.Ok)
            return new GachaFetchResult { State = GachaFetchState.Error, Message = issued.Error };
        progress?.Report("官方只读授权已签发，正在读取抽卡记录（不消耗游戏资源）…");
        return await service.FetchWithLinkAsync(gameKey, issued.ToLinkInfo(), cancellationToken, progress).ConfigureAwait(false);
    }

    private static string RandomString(int length)
    {
        const string chars = "abcdefghijklmnopqrstuvwxyz0123456789";
        var bytes = RandomNumberGenerator.GetBytes(length);
        var buffer = new char[length];
        for (var i = 0; i < length; i++) buffer[i] = chars[bytes[i] % chars.Length];
        return new string(buffer);
    }

    private static int ReadInt(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        try
        {
            if (value.TryGetValue<int>(out var i)) return i;
            if (value.TryGetValue<long>(out var l)) return (int)l;
            if (value.TryGetValue<string>(out var s) && int.TryParse(s, out var parsed)) return parsed;
        }
        catch { }
        return 0;
    }
}