namespace CheckinHub.Core.Models;

public enum Community
{
    MiHoYo = 0,
    Kuro = 1,
    Skland = 2,
    Netease = 3,
}

public static class CommunityMeta
{
    public static string DisplayName(this Community community) => community switch
    {
        Community.MiHoYo => "米游社",
        Community.Kuro => "库街区",
        Community.Skland => "森空岛",
        Community.Netease => "网易大神",
        _ => community.ToString(),
    };

    public static string Subtitle(this Community community) => community switch
    {
        Community.MiHoYo => "原神 · 星穹铁道 · 绝区零 等",
        Community.Kuro => "战双帕弥什 · 鸣潮",
        Community.Skland => "明日方舟 · 终末地",
        Community.Netease => "阴阳师福利 · 大神 VIP 通宝",
        _ => string.Empty,
    };

    public static string AccentHex(this Community community) => community switch
    {
        Community.MiHoYo => "#0AA8FF",
        Community.Kuro => "#6C5CE7",
        Community.Skland => "#D89B1F",
        Community.Netease => "#D33A2C",
        _ => "#6B7280",
    };
}

/// <summary>账号下的游戏角色。</summary>
public sealed class RoleInfo
{
    public string Game { get; set; } = string.Empty;

    /// <summary>游戏内部标识（米游社 game_biz / 库街区 gameId / 森空岛 appCode）。</summary>
    public string GameKey { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public string Server { get; set; } = string.Empty;

    /// <summary>区服标识（米游社 region / 库街区 serverId / 森空岛 gameId）。</summary>
    public string Region { get; set; } = string.Empty;

    /// <summary>是否参与签到。用户可在「选择游戏」中勾选。</summary>
    public bool Selected { get; set; } = true;
}

/// <summary>一个已保存的社区账号。Secrets 只以 DPAPI 加密形式落盘。</summary>
public sealed class AccountRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public Community Community { get; set; }

    /// <summary>展示名（昵称）。</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>身份标识（UID / 用户 ID）。</summary>
    public string Identity { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;

    public DateTimeOffset? LastCheckinAt { get; set; }

    public string LastCheckinSummary { get; set; } = string.Empty;

    /// <summary>该账号绑定的游戏角色。</summary>
    public List<RoleInfo> Roles { get; set; } = new();

    /// <summary>敏感字段（cookie / token 等），不直接序列化。</summary>
    public Dictionary<string, string> Secrets { get; set; } = new();

    /// <summary>非敏感元数据（设备 ID 等）。</summary>
    public Dictionary<string, string> Meta { get; set; } = new();

    public string Secret(string key) => Secrets.TryGetValue(key, out var value) ? value : string.Empty;

    public string MetaValue(string key) => Meta.TryGetValue(key, out var value) ? value : string.Empty;

    public string RoleSummary => Roles.Count == 0
        ? string.Empty
        : string.Join("、", Roles.Select(r => $"{r.Game}·{r.Name}"));
}

public sealed class AppSettings
{
    /// <summary>启动后自动开始签到。默认关闭；只有用户主动开启才执行。</summary>
    public bool AutoCheckinOnStartup { get; set; }

    /// <summary>预防风控的稳健签到模式，默认开启：只领游戏内签到奖励，不做社区写请求、积分探测和奖励日历补全。关闭后才会同时领取米游社社区奖励。</summary>
    public bool SafeCheckinMode { get; set; } = true;

    /// <summary>v1.0.23 起一次性关闭旧版沿用的自动启动签到；完成后记住用户之后主动选择的值。</summary>
    public bool AutoStartDefaultsMigrated { get; set; }

    public string DeviceId { get; set; } = string.Empty;
}

public sealed class AppProfile
{
    public List<AccountRecord> Accounts { get; set; } = new();

    public AppSettings Settings { get; set; } = new();
}

/// <summary>扫码登录会话。</summary>
public sealed class QrLoginSession
{
    public string Id { get; init; } = string.Empty;

    /// <summary>需要编码进二维码的内容。</summary>
    public string QrContent { get; init; } = string.Empty;

    /// <summary>官方接口直接返回的二维码图片（PNG/JPEG）。为空时由界面用 QrContent 本地生成。</summary>
    public byte[]? ImageBytes { get; init; }

    public string Hint { get; init; } = string.Empty;

    public object? State { get; init; }
}

public enum QrPollState
{
    Pending,
    Scanned,
    Confirmed,
    Expired,
    Cancelled,
    Failed,
}

public sealed class QrPollResult
{
    public QrPollState State { get; init; }

    public string Message { get; init; } = string.Empty;

    public object? Payload { get; init; }

    public static QrPollResult Of(QrPollState state, string message = "", object? payload = null)
        => new() { State = state, Message = message, Payload = payload };
}

public sealed class SessionCheck
{
    public bool Valid { get; init; }

    public string Message { get; init; } = string.Empty;

    /// <summary>校验失败的结构化分类。风控/限流不是登录失效；None 时由界面按 Message 兼容分类。</summary>
    public CheckinHub.Core.Services.RefreshFailureKind FailureKind { get; init; } = CheckinHub.Core.Services.RefreshFailureKind.None;

    public string DisplayName { get; init; } = string.Empty;

    public string Identity { get; init; } = string.Empty;

    public IReadOnlyList<RoleInfo> Roles { get; init; } = Array.Empty<RoleInfo>();

    public static SessionCheck Ok(string displayName = "", string identity = "", IReadOnlyList<RoleInfo>? roles = null)
        => new()
        {
            Valid = true,
            DisplayName = displayName,
            Identity = identity,
            Roles = roles ?? Array.Empty<RoleInfo>(),
        };

    public static SessionCheck Fail(string message, CheckinHub.Core.Services.RefreshFailureKind kind = CheckinHub.Core.Services.RefreshFailureKind.None)
        => new() { Valid = false, Message = message, FailureKind = kind };
}

/// <summary>单条签到结果。</summary>
public sealed class CheckinOutcome
{
    public string AccountId { get; init; } = string.Empty;

    public Community Community { get; init; }

    public string AccountName { get; init; } = string.Empty;

    /// <summary>签到步骤：社区打卡 / 检票 / 游戏签到。</summary>
    public string Step { get; init; } = string.Empty;

    public string Game { get; init; } = string.Empty;

    public string Role { get; init; } = string.Empty;

    public bool Success { get; init; }

    public bool AlreadySigned { get; init; }

    /// <summary>服务端明确要求人机/安全验证；此时本次操作没有完成，不能当作成功或普通网络失败。</summary>
    public bool RequiresVerification { get; init; }

    /// <summary>结构化失败分类；风控/限流/登录失效/网络错误分开，None 表示成功或由旧字段推断。</summary>
    public CheckinHub.Core.Services.RefreshFailureKind FailureKind { get; init; } = CheckinHub.Core.Services.RefreshFailureKind.None;

    /// <summary>本步骤没有提交；同一账号前面的步骤已要求安全验证，当前处于保护性熔断。不是本步骤自己的失败。</summary>
    public bool UpstreamVerificationBlocked { get; init; }

    public string Message { get; init; } = string.Empty;

    /// <summary>奖励信息（道具名称 ×数量、通宝等）。米游社游戏签到的名称来自奖励日历，见 RewardIsCalendar；为空表示未提供。未完成项不得展示或导出奖励。</summary>
    public string Rewards { get; init; } = string.Empty;

    /// <summary>Rewards 的名称取自当日奖励日历，仅记录名称来源，不表示未领取，也不参与成功判定；成功/已签到只由服务端签状态 is_sign 或明确的签到结果确认。用户已确认真实完成游戏签到后奖励会到账。</summary>
    public bool RewardIsCalendar { get; init; }

    /// <summary>签到进度（如本月第 N 天、累计签到 N 天）；接口未提供时为空。</summary>
    public string Progress { get; init; } = string.Empty;

    public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;
}
