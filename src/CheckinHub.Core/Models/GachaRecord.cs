namespace CheckinHub.Core.Models;

/// <summary>一条抽卡记录（米游社 / 鸣潮统一结构）。</summary>
public sealed class GachaRecord
{
    /// <summary>米游社雪花 ID（鸣潮为空）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>卡池类型 ID（原神 301/302/200/500/100；星铁 11/12/21/22/1/2；绝区零 2001/3001/...；鸣潮 1-13）。</summary>
    public string PoolType { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    /// <summary>接口原始稀有度：米游社为 rank_type（原/铁/鸣 5 为最高，绝区零 4 为 S）；鸣潮为 qualityLevel。</summary>
    public int Rank { get; set; }

    public string Time { get; set; } = string.Empty;

    public string ResourceId { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;
}

public sealed record GachaPoolRule(string PoolType, string Label, int HardPity)
{
    /// <summary>角色活动池：只有这类池的五星可做 UP / 常驻命中统计；其他池不套用 50:50。</summary>
    public bool IsCharacterEvent { get; init; }
}

public sealed class GachaGameRule
{
    public string GameKey { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    /// <summary>最高稀有度等级：原神/星铁/鸣潮 5，绝区零 S = 4。</summary>
    public int TopRank { get; init; } = 5;

    /// <summary>mihoyo 或 wuwa。</summary>
    public string AuthKind { get; init; } = "mihoyo";

    /// <summary>该游戏视为「四星」的等级（原神/星铁/鸣潮 4，绝区零 A = 3）。</summary>
    public int SecondRank { get; init; } = 4;

    public IReadOnlyList<GachaPoolRule> Pools { get; init; } = Array.Empty<GachaPoolRule>();

    public string AuthHint { get; init; } = string.Empty;
}

public static class GachaGameCatalog
{
    public static readonly IReadOnlyList<string> GameKeys = new[] { "genshin", "hsr", "zzz", "wuwa" };

    private static readonly Dictionary<string, GachaGameRule> Rules = new()
    {
        ["genshin"] = new GachaGameRule
        {
            GameKey = "genshin",
            DisplayName = "原神",
            AuthKind = "mihoyo",
            AuthHint = "米游社 App → 祈愿 → 历史记录 → 右上角分享复制链接（含 authkey）",
            Pools = new GachaPoolRule[]
            {
                new("301", "角色活动祈愿", 90) { IsCharacterEvent = true },
                new("302", "武器活动祈愿", 80),
                new("200", "常驻祈愿", 90),
                new("500", "集录祈愿", 90),
                new("100", "新手祈愿", 90),
            },
        },
        ["hsr"] = new GachaGameRule
        {
            GameKey = "hsr",
            DisplayName = "崩坏：星穹铁道",
            AuthKind = "mihoyo",
            AuthHint = "游戏内「跃迁」→「查看详情 / 历史记录」→ 复制官方记录链接（含 authkey）；也可从云·星穹铁道记录页取得",
            Pools = new GachaPoolRule[]
            {
                new("11", "角色活动跃迁", 90) { IsCharacterEvent = true },
                new("12", "光锥活动跃迁", 80),
                new("1", "常驻跃迁", 90),
                new("2", "新手跃迁", 50),
                // v3.4：联动池是独立官方记录入口。角色联动未 UP 的五星来自「星缘相邀」自选，
                // 仅凭记录不能套用普通角色池的常驻/UP 判定，所以 IsCharacterEvent 保持 false。
                new("21", "角色联动跃迁", 90),
                new("22", "光锥联动跃迁", 80),
            },
        },
        ["zzz"] = new GachaGameRule
        {
            GameKey = "zzz",
            DisplayName = "绝区零",
            TopRank = 4,
            SecondRank = 3,
            AuthKind = "mihoyo",
            AuthHint = "米游社/游戏内 → 调频 → 记录 → 分享复制链接（含 authkey）",
            Pools = new GachaPoolRule[]
            {
                new("2001", "独家频段", 90) { IsCharacterEvent = true },
                new("3001", "音擎频段", 80),
                new("1001", "常驻频段", 90),
                new("5001", "邦布频段", 80),
                new("12001", "独家重映频段", 90) { IsCharacterEvent = true },
                new("13001", "音擎重映频段", 80),
            },
        },
        ["wuwa"] = new GachaGameRule
        {
            GameKey = "wuwa",
            DisplayName = "鸣潮",
            AuthKind = "wuwa",
            AuthHint = "游戏内 → 唤取 → 唤取记录 → 分享复制链接（含 record_id / player_id）",
            Pools = new GachaPoolRule[]
            {
                // v3.4：标签对齐官方 gacha 1.0.0 前端的枚举 1–13（仅显示名；规则/分析仍按数字池号）。
                new("1", "角色活动唤取", 80) { IsCharacterEvent = true },
                new("2", "武器活动唤取", 80),
                new("3", "角色常驻唤取", 80),
                new("4", "武器常驻唤取", 80),
                new("5", "新手唤取", 50),
                new("6", "新手自选唤取", 80),
                new("7", "新手自选唤取（感恩定向唤取）", 80),
                new("8", "角色新旅唤取", 80),
                new("9", "武器新旅唤取", 80),
                new("10", "角色联动唤取", 80),
                new("11", "武器联动唤取", 80),
                new("12", "角色忆旅唤取", 80),
                new("13", "武器忆旅唤取", 80),
            },
        },
    };

    public static GachaGameRule? Get(string gameKey)
        => Rules.TryGetValue(gameKey ?? string.Empty, out var rule) ? rule : null;

    public static string? GameKeyFromBiz(string? biz) => biz switch
    {
        "hk4e_cn" => "genshin",
        "hkrpg_cn" => "hsr",
        "nap_cn" => "zzz",
        _ => null,
    };

    /// <summary>把接口返回的池子 ID 归一到当前游戏的标准池（如原神 400 → 301）。</summary>
    public static string NormalizePoolType(string gameKey, string rawType)
    {
        rawType = (rawType ?? string.Empty).Trim();
        if (gameKey == "genshin" && rawType == "400")
            return "301";
        // 绝区零公开 getGachaLog 通常返回 1001 等标准 ID；部分缓存/导出工具使用短别名。
        // 两者指向同一频段，统一后才套用正确的 S/A 概率规则，避免别名沦为“未知卡池”。
        if (gameKey == "zzz")
        {
            return rawType switch
            {
                "1" => "1001",
                "2" => "2001",
                "3" => "3001",
                "5" => "5001",
                "102" => "12001",
                "103" => "13001",
                _ => rawType,
            };
        }
        return rawType;
    }

    public static string PoolLabel(string gameKey, string poolType)
    {
        var rule = Get(gameKey);
        return rule?.Pools.FirstOrDefault(p => p.PoolType == poolType)?.Label ?? $"卡池 {poolType}";
    }

    public static int HardPity(string gameKey, string poolType)
    {
        var rule = Get(gameKey);
        return rule?.Pools.FirstOrDefault(p => p.PoolType == poolType)?.HardPity ?? 0;
    }
}

public enum GachaFetchState
{
    Ok,
    Empty,
    InvalidLink,
    AuthKeyExpired,
    RateLimited,
    NetworkError,
    Unsupported,
    Error,
}

public sealed class GachaFiveStarRecord
{
    public string Name { get; set; } = string.Empty;

    /// <summary>官方记录里的物品资源 ID（鸣潮为唤取 API 的 resourceId）；只用于稳定解析图鉴，旧摘要可为空。</summary>
    public string ResourceId { get; set; } = string.Empty;

    public string Time { get; set; } = string.Empty;

    public string PoolType { get; set; } = string.Empty;

    public string PoolLabel { get; set; } = string.Empty;

    /// <summary>官方记录中的物品类型（角色 / 武器 / 光锥 / 音擎等）；旧保存摘要重建时补齐，仅用于配色与类别图标。</summary>
    public string ItemType { get; set; } = string.Empty;

    /// <summary>从上一可见五星之后到本次出金消耗的抽数；首条可见五星的 IntervalComplete=false。</summary>
    public int Pity { get; set; }

    /// <summary>首个可见五星可能不是本周期起点（接口只保留有限历史），不把可见抽数冒充真实保底。</summary>
    public bool IntervalComplete { get; set; }

    /// <summary>仅角色活动池：true=UP/非常驻命中，false=命中已知常驻五星，null=不适用。</summary>
    public bool? IsFeatured { get; set; }
}

public sealed class GachaPoolStats
{
    public string PoolType { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    public int Total { get; set; }

    public int TopCount { get; set; }

    public int FourCount { get; set; }

    public int CurrentPity { get; set; }

    public int HardPity { get; set; }

    /// <summary>综合出金率（%）。</summary>
    public double TopRate { get; set; }

    /// <summary>完整区间的平均出金抽数；没有至少一个完整区间时为 null，不用首条可见五星伪造。</summary>
    public double? AverageTop { get; set; }

    public List<GachaFiveStarRecord> FiveStars { get; set; } = new();

    /// <summary>当前五星垫抽是否只是可见历史的下界（该池从未见五星，更早记录可能未取回）。</summary>
    public bool CurrentPityIsLowerBound { get; set; }

    /// <summary>当前四星或以上垫抽：最后一条 4★/5★ 之后的抽数，与五星保底独立计算。</summary>
    public int CurrentFourPity { get; set; }

    /// <summary>四星或以上硬保底；适用池为 10，未知/不适用为 0。</summary>
    public int FourHardPity { get; set; }

    public int CompleteIntervals { get; set; }

    public int UpCount { get; set; }

    public int OffBannerCount { get; set; }

    public int VerdictUnknownCount { get; set; }

    /// <summary>角色活动池 UP 命中 /（UP命中 + 已知常驻命中）；不适用或没有可判定记录为 null。</summary>
    public double? UpWinRate { get; set; }
}

public sealed class GachaSummary
{
    public string GameKey { get; set; } = string.Empty;

    public string GameName { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }

    public int TotalPulls { get; set; }

    public int TopRank { get; set; } = 5;

    public int TopCount { get; set; }

    public int FourCount { get; set; }

    public double TopRate { get; set; }

    public double? AverageTop { get; set; }

    public int CompleteIntervals { get; set; }

    public int UpCount { get; set; }

    public int OffBannerCount { get; set; }

    public int VerdictUnknownCount { get; set; }

    /// <summary>有记录的每个自然月（按原始记录本地时间分组），倒序；只用于本机可见记录，不代表完整消费。</summary>
    public List<GachaMonthStats> Months { get; set; } = new();

    /// <summary>最近五星，跨池按时间倒序。</summary>
    public List<GachaFiveStarRecord> RecentFiveStars { get; set; } = new();

    public List<GachaPoolStats> Pools { get; set; } = new();
}

public sealed class GachaMonthStats
{
    public string YearMonth { get; set; } = string.Empty;
    public int Total { get; set; }
    public int TopCount { get; set; }
}

public sealed class GachaStoredData
{
    public string GameKey { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }

    public List<GachaRecord> Records { get; set; } = new();

    /// <summary>上次拉取是否完整走完所有卡池（而非中途过期/断网/限频）。不完整时下次忽略增量边界、重新全量补齐。</summary>
    public bool Complete { get; set; }

    /// <summary>达到单次请求上限时的断点；只保存池序号、页码与官方分页游标，不保存 authkey、URL 或 Cookie。成功后清空。</summary>
    public GachaSyncCursor? NextCursor { get; set; }
}

/// <summary>可恢复的批量读取进度。它只是分页位置，不是平台授权。</summary>
public sealed class GachaSyncCursor
{
    public string GameKey { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public int PoolIndex { get; set; }

    public int Page { get; set; } = 1;

    public string EndId { get; set; } = "0";
}

public sealed class GachaFetchResult
{
    public GachaFetchState State { get; set; } = GachaFetchState.Ok;

    public string Message { get; set; } = string.Empty;

    public int AddedCount { get; set; }

    public int TotalCount { get; set; }

    public GachaSummary? Summary { get; set; }
}
