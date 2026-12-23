namespace CheckinHub.Core.Models;

/// <summary>一条抽卡记录（米游社 / 鸣潮统一结构）。</summary>
public sealed class GachaRecord
{
    /// <summary>米游社雪花 ID（鸣潮为空）。</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>卡池类型 ID（原神 301/302/200/500/100；星铁 11/12/1/2；绝区零 2001/3001/...；鸣潮 1-13）。</summary>
    public string PoolType { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ItemType { get; set; } = string.Empty;

    /// <summary>接口原始稀有度：米游社为 rank_type（原/铁/鸣 5 为最高，绝区零 4 为 S）；鸣潮为 qualityLevel。</summary>
    public int Rank { get; set; }

    public string Time { get; set; } = string.Empty;

    public string ResourceId { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;
}

public sealed record GachaPoolRule(string PoolType, string Label, int HardPity);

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
                new("301", "角色活动祈愿", 90),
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
            AuthHint = "米游社 App → 跃迁 → 历史记录 → 右上角分享复制链接（含 authkey）",
            Pools = new GachaPoolRule[]
            {
                new("11", "角色活动跃迁", 90),
                new("12", "光锥活动跃迁", 80),
                new("1", "常驻跃迁", 90),
                new("2", "新手跃迁", 50),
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
                new("2001", "独家频段", 90),
                new("3001", "音擎频段", 80),
                new("1001", "常驻频段", 90),
                new("5001", "邦布频段", 80),
                new("12001", "独家重映频段", 90),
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
                new("1", "角色活动", 80),
                new("2", "武器活动", 80),
                new("3", "常驻角色", 80),
                new("4", "常驻武器", 80),
                new("5", "新手", 50),
                new("6", "新手自选", 80),
                new("7", "感恩自选", 80),
                new("8", "新旅角色", 80),
                new("9", "新旅武器", 80),
                new("10", "联动角色", 80),
                new("11", "联动武器", 80),
                new("12", "回响角色", 80),
                new("13", "回响武器", 80),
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
        if (gameKey == "genshin" && rawType == "400")
            return "301";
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

    public string Time { get; set; } = string.Empty;

    public string PoolType { get; set; } = string.Empty;

    public string PoolLabel { get; set; } = string.Empty;

    /// <summary>从上一金之后到本次出金消耗的抽数。</summary>
    public int Pity { get; set; }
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

    /// <summary>平均出金抽数。</summary>
    public double AverageTop { get; set; }

    public List<GachaFiveStarRecord> FiveStars { get; set; } = new();
}

public sealed class GachaSummary
{
    public string GameKey { get; set; } = string.Empty;

    public string GameName { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }

    public int TotalPulls { get; set; }

    public int TopRank { get; set; } = 5;

    public List<GachaPoolStats> Pools { get; set; } = new();
}

public sealed class GachaStoredData
{
    public string GameKey { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; }

    public List<GachaRecord> Records { get; set; } = new();
}

public sealed class GachaFetchResult
{
    public GachaFetchState State { get; set; } = GachaFetchState.Ok;

    public string Message { get; set; } = string.Empty;

    public int AddedCount { get; set; }

    public int TotalCount { get; set; }

    public GachaSummary? Summary { get; set; }
}
