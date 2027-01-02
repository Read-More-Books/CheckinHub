namespace CheckinHub.Core.Models;

/// <summary>星铁官方跃迁统计（小程序/HoYoLAB 同源网页接口）的单个物品。</summary>
public sealed class HsrWarpItem
{
    public string ItemId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Icon { get; set; } = string.Empty;
    public string BigIcon { get; set; } = string.Empty;
    public string ItemType { get; set; } = string.Empty;
    public int Rarity { get; set; }
}

public sealed class HsrWarpBriefItem
{
    public HsrWarpItem Item { get; set; } = new();
    public int Count { get; set; }
}

public sealed class HsrWarpPoolStat
{
    public string GachaType { get; set; } = string.Empty;
    public string GachaId { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string PoolName { get; set; } = string.Empty;
    public int TotalCount { get; set; }
    public int UpCount { get; set; }
    public HsrWarpItem? UpItem { get; set; }
}

public sealed class HsrWarpFiveStar
{
    public string Id { get; set; } = string.Empty;
    public string Uuid { get; set; } = string.Empty;
    public string GachaType { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
    public HsrWarpItem Item { get; set; } = new();
    /// <summary>官方 is_up：true=UP，false=非 UP（歪），null=官方未返回该字段，不推断。</summary>
    public bool? IsUp { get; set; }
    /// <summary>官方 gacha_count：获得该五星时垫了多少抽。</summary>
    public int GachaCount { get; set; }
}

public sealed class HsrWarpTypeStats
{
    public string GachaType { get; set; } = string.Empty;
    /// <summary>官方 GachaType_* 键（如 GachaType_AvatarUp）。</summary>
    public string GachaTypeKey { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string VersionId { get; set; } = string.Empty;
    /// <summary>官方在途行 gacha_count；官方未返回在途行时保持 null，不用 0 冒充。</summary>
    public int? CurrentPity { get; set; }
    public bool PityReturned { get; set; }
    public List<HsrWarpFiveStar> FiveStars { get; set; } = new();
    public List<HsrWarpPoolStat> PoolStats { get; set; } = new();
}

/// <summary>官方跃迁统计的独立快照；只含统计，不含三四星逐抽、Cookie 或令牌。</summary>
public sealed class HsrWarpStatsSnapshot
{
    public int SchemaVersion { get; set; } = 1;
    public string GameKey { get; set; } = "hsr";
    public string Source { get; set; } = "official_warp_stats";
    public string Uid { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string GameBiz { get; set; } = string.Empty;
    public DateTimeOffset FetchedAt { get; set; }
    public string BriefVersionId { get; set; } = string.Empty;
    public List<HsrWarpBriefItem> BriefItems { get; set; } = new();
    public List<HsrWarpTypeStats> Types { get; set; } = new();

    public int FiveStarCount => Types.Sum(t => t.FiveStars.Count);
    public int PoolStatCount => Types.Sum(t => t.PoolStats.Count);
    public int OfficialTotalPulls => Types.Sum(t => t.PoolStats.Sum(p => p.TotalCount));
    private IEnumerable<HsrWarpFiveStar> VerdictEligibleHits => Types
        .Where(t => Services.HsrWarpStatsProtocol.SupportsUpVerdict(t.GachaType))
        .SelectMany(t => t.FiveStars);
    public int OfficialUpCount => VerdictEligibleHits.Count(f => f.IsUp == true);
    public int OfficialOffCount => VerdictEligibleHits.Count(f => f.IsUp == false);
    public int OfficialUnmarkedVerifiedCount => VerdictEligibleHits.Count(f => f.IsUp == null);
}

public enum HsrWarpStatsOutcome
{
    Ok,
    NotLoggedIn,
    SessionExpired,
    VerificationRequired,
    RateLimited,
    NetworkError,
    UnsupportedRegion,
    ProtocolError,
}

public sealed class HsrWarpStatsFetchResult
{
    public HsrWarpStatsOutcome Outcome { get; set; } = HsrWarpStatsOutcome.ProtocolError;
    public string Message { get; set; } = string.Empty;
    public HsrWarpStatsSnapshot? Snapshot { get; set; }
    /// <summary>本次读取发出的 badge 换取请求次数；复用已保存的统计凭证时为 0；整个过程最多 2 次，不会循环。</summary>
    public int BadgeRequestCount { get; set; }
    /// <summary>本次是否调用过 stoken→cookie 续期（最多 1 次）。</summary>
    public int CookieRefreshCount { get; set; }
    public int WarpRequestCount { get; set; }
    public bool ReusedSavedBadge { get; set; }
}
