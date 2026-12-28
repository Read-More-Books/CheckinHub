namespace CheckinHub.Core.Models;

/// <summary>游戏内实时数据的获取结果状态。</summary>
public enum InfoState
{
    Ok,
    /// <summary>部分数据获取失败（例如便笺被风控，但活动日历可用）。</summary>
    Partial,
    AuthExpired,
    VerificationRequired,
    Unsupported,
    Error,
}

/// <summary>一条资源数据（体力 / 货币 / 次数等）。</summary>
public sealed class ResourceStat
{
    public string Label { get; set; } = string.Empty;

    /// <summary>当前值；null 表示接口未返回（区别于真实为 0）。</summary>
    public int? Current { get; set; }

    /// <summary>上限；null 表示接口未返回（区别于真实为 0）。</summary>
    public int? Max { get; set; }

    /// <summary>是否为主资源（卡片大号显示）。</summary>
    public bool IsPrimary { get; set; }

    /// <summary>接口只给当前值、没有天然上限时使用的显示文本（如后备开拓力）。</summary>
    public string Text { get; set; } = string.Empty;

    public string Detail { get; set; } = string.Empty;

    /// <summary>距离回满的剩余秒数（0 表示已满或接口未提供）。</summary>
    public int RecoverSeconds { get; set; }
}

/// <summary>官方日历显式给出的当期 UP 角色 / 武器（只供展示与配色，不参与保底推断）。</summary>
public sealed class BannerArtworkItem
{
    public string Name { get; set; } = string.Empty;

    public string IconUrl { get; set; } = string.Empty;

    public int Rarity { get; set; }

    /// <summary>Character 表示角色，Weapon 表示武器类；来自官方分组，不从名字猜。</summary>
    public BannerPoolType BannerType { get; set; } = BannerPoolType.Unspecified;
}

/// <summary>
/// 官方 UP 名单中同一稀有度、同一物品类型的名字组。稀有度与类型必须来自官方字段，不能从名字猜；
/// 例如五星角色：[艾莲]，四星角色：[娜塔莎、佩拉、寒鸦]。旧缓存没有此字段时为空，界面不回退到未分级的单行。
/// </summary>
public sealed class FeaturedNameGroup
{
    /// <summary>官方稀有度：5=五星、4=四星（绝区零官方 S/A 级按同义映射）。</summary>
    public int Rarity { get; set; }

    /// <summary>该组物品类型：Character/Weapon/LightCone/WEngine；集录池可同时含角色与武器组。</summary>
    public BannerPoolType ItemType { get; set; } = BannerPoolType.Unspecified;

    public List<string> Names { get; set; } = new();
}

/// <summary>一项日常 / 周常 / 活动进度。</summary>
public sealed class ProgressStat
{
    public string Label { get; set; } = string.Empty;

    public int Current { get; set; }

    public int Max { get; set; }

    public string Detail { get; set; } = string.Empty;

    /// <summary>周期标签：每日 / 每周 / 定期 / 活动 / 光锥卡池 等。只作展示；分类以 Section / BannerType 为准。</summary>
    public string Period { get; set; } = string.Empty;

    /// <summary>
    /// 信息架构中的一级分区，由数据来源的字段契约在适配器摄入时显式赋值。
    /// 旧数据默认归入 Activity；展示层不得再根据 Label / Period / Detail 猜测卡池。
    /// </summary>
    public ProgressSection Section { get; set; } = ProgressSection.Activity;

    /// <summary>卡池类型。仅当 Section == Banner 时有意义；未知/非卡池使用 Unspecified，绝不按名称猜。</summary>
    public BannerPoolType BannerType { get; set; } = BannerPoolType.Unspecified;

    public bool Completed { get; set; }

    public bool Claimed { get; set; }

    /// <summary>业务语义：由适配器按字段明确标注，界面不凭 Completed/Claimed 猜奖励状态。</summary>
    public ProgressKind Kind { get; set; } = ProgressKind.Unknown;
    public RewardClaim Reward { get; set; } = RewardClaim.NotApplicable;

    /// <summary>活动 / 卡池开始时间（Unix 秒，0 表示未提供）。</summary>
    public long StartTimestamp { get; set; }

    /// <summary>接口明确给出“未开放/尚未开启”状态（即使没有未来开始时间，也仍是未开放）。</summary>
    public bool NotYetOpen { get; set; }

    /// <summary>活动 / 卡池结束时间（Unix 秒，0 表示未提供）。</summary>
    public long EndTimestamp { get; set; }

    /// <summary>官方活动图标地址（空表示平台未提供）。</summary>
    public string IconUrl { get; set; } = string.Empty;

    /// <summary>一张卡同时展示的多个官方 UP 对象（原神武器池通常为 2 把五星）。旧来源为空时仍用 IconUrl。</summary>
    public List<BannerArtworkItem> FeaturedArtworks { get; set; } = new();

    /// <summary>
    /// 官方卡池条目列出的完整 UP 名单（角色全名 / 光锥 / 武器 / 音擎名称，含官方列出的低星陪跑）。
    /// 只由各游戏官方字段或其链接的官方 wiki 条目解析；未核对时为空，不从宣传标题猜名。
    /// </summary>
    public List<string> FeaturedNames { get; set; } = new();

    /// <summary>
    /// 经官方稀有度字段核实的名单分组，供界面按「五星角色／四星角色」等逐组换行展示。
    /// 只有每个显式名字都取得有效官方星级时才写入；任何缺失都不拿名字或常识补星级。
    /// </summary>
    public List<FeaturedNameGroup> FeaturedNameGroups { get; set; } = new();

    /// <summary>固定玩法本地官方图标键（接口未提供活动图时由界面映射到官方素材，空表示无官方图）。</summary>
    public string IconKey { get; set; } = string.Empty;
}

/// <summary>某个角色（或账号级功能）的一次游戏内数据快照。</summary>
public sealed class GameInfoSnapshot
{
    public string AccountId { get; set; } = string.Empty;

    public Community Community { get; set; }

    public string AccountName { get; set; } = string.Empty;

    public string Game { get; set; } = string.Empty;

    /// <summary>游戏内部标识，用于选择图标（米游社 game_biz / 库街区 gameId / 森空岛 appCode 等）。</summary>
    public string GameKey { get; set; } = string.Empty;

    public string RoleName { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public string Server { get; set; } = string.Empty;

    public DateTimeOffset FetchedAt { get; set; } = DateTimeOffset.Now;

    public InfoState State { get; set; } = InfoState.Ok;

    public string Error { get; set; } = string.Empty;

    /// <summary>本次没有刷新成功，当前展示的是上一次成功读取的缓存；FetchedAt 仍是原始读取时间。</summary>
    public bool IsStale { get; set; }

    /// <summary>本次刷新失败的原因（仅展示层填充，不写入缓存）。</summary>
    public string StaleReason { get; set; } = string.Empty;

    public List<ResourceStat> Resources { get; set; } = new();

    public List<ProgressStat> Activities { get; set; } = new();

    public List<ProgressStat> Events { get; set; } = new();

    public bool HasData => Resources.Count > 0 || Activities.Count > 0 || Events.Count > 0;
}

/// <summary>游戏内数据提供方：由各社区适配器按平台实现。</summary>
public interface IGameInfoProvider
{
    Task<IReadOnlyList<GameInfoSnapshot>> QueryGameInfoAsync(AccountRecord account, CancellationToken cancellationToken);
}

public static class InfoText
{
    /// <summary>把平台返回的图片地址规范为 http(s) 地址；非法/非图片协议直接忽略。</summary>
    public static string NormalizeImageUrl(string? raw)
    {
        var url = (raw ?? string.Empty).Trim();
        if (url.Length == 0)
            return string.Empty;
        if (url.StartsWith("//", StringComparison.Ordinal))
            url = "https:" + url;
        return url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
               || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? url
            : string.Empty;
    }

    /// <summary>未来活动开放时间：有具体时刻显示到分钟，只有日期（零点）时仅显示日期。</summary>
    public static string StartDisplayTime(long timestamp)
    {
        if (timestamp <= 0)
            return string.Empty;
        var local = DateTimeOffset.FromUnixTimeSeconds(timestamp).ToLocalTime();
        var dateOnly = local.TimeOfDay == TimeSpan.Zero || timestamp % 86400 == 0;
        return dateOnly
            ? local.ToString("yyyy-MM-dd")
            : local.ToString("yyyy-MM-dd HH:mm");
    }

    /// <summary>把秒数格式化为「X 天 Y 小时」「X 小时 Y 分」「Y 分钟」等简短中文。</summary>
    public static string Duration(long seconds)
    {
        if (seconds <= 0)
            return "0 分钟";
        var minutes = seconds / 60;
        if (minutes < 1)
            return "不足 1 分钟";
        var days = minutes / 1440;
        var hours = minutes % 1440 / 60;
        var mins = minutes % 60;
        if (days > 0)
            return hours > 0 ? $"{days} 天 {hours} 小时" : $"{days} 天";
        if (hours > 0)
            return mins > 0 ? $"{hours} 小时 {mins} 分" : $"{hours} 小时";
        return $"{mins} 分钟";
    }
}
