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

    // ---- v3.7：森空岛两款游戏的原始事实。旧记录缺省为 0/空，不影响既有四游戏。 ----

    /// <summary>官方卡池显示名（方舟/终末地的 poolId 每期轮换，不能靠固定枚举还原名称）。</summary>
    public string PoolName { get; set; } = string.Empty;

    /// <summary>终末地重构池的期次；旧响应或普通池没有该字段时为 null，不按名称猜。</summary>
    public int? PoolVersion { get; set; }

    /// <summary>终末地加急招募等免费抽。免费抽既不算作付费保底次数，出了六星也不能重置付费垫抽。</summary>
    public bool IsFree { get; set; }

    /// <summary>抽卡发生的毫秒时间戳，用于同秒十连的稳定排序；旧记录为 0。</summary>
    public long OccurredAtMs { get; set; }

    /// <summary>同一次时间戳内的位置：方舟为 pos，终末地为 seqId。仅用于排序和去重，不冒充保底。</summary>
    public long Position { get; set; }

    /// <summary>官方分类 ID/枚举：方舟来自官网分类目录，终末地来自请求的 pool_type 或武器渠道。</summary>
    public string Category { get; set; } = string.Empty;

    /// <summary>官方分类的展示名（方舟取官网分类目录 name；终末地按官方 pool_type 对应名称），用于按官方分类展示。</summary>
    public string CategoryName { get; set; } = string.Empty;

    /// <summary>官方分类顺序（方舟取官网分类目录顺序，终末地取官方分类固定顺序）；0 表示旧记录未保存。</summary>
    public int CategoryOrder { get; set; }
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
    public static readonly IReadOnlyList<string> GameKeys = new[] { "genshin", "hsr", "zzz", "wuwa", "arknights", "endfield" };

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
            AuthHint = "用手机在本机星铁打开「跃迁」→「查看详情 / 历史记录」，由 Ascent / HoYoGet-Next 等开源工具读取本机日志并复制含 authkey 的完整链接，再粘贴到这里；无需电脑或云游戏",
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
                // 忆旅角色池可在范围内自选 1 名旧限定作为 UP；随机出的常驻五星可确定为歪，其余命中缺“所选 UP”证据保持未判定。
                new("12", "角色忆旅唤取", 80) { IsCharacterEvent = true },
                new("13", "武器忆旅唤取", 80),
            },
        },
        // v3.7：森空岛两款游戏直接使用 App 已保存的登录态；只展示官方记录中的六星与五星。
        ["arknights"] = new GachaGameRule
        {
            GameKey = "arknights",
            DisplayName = "明日方舟",
            TopRank = 6,
            SecondRank = 5,
            AuthKind = "skland",
            AuthHint = "使用 CheckinHub 已登录的森空岛账号直接读取，不需粘贴链接",
        },
        ["endfield"] = new GachaGameRule
        {
            GameKey = "endfield",
            DisplayName = "明日方舟：终末地",
            TopRank = 6,
            SecondRank = 5,
            AuthKind = "skland",
            AuthHint = "使用 CheckinHub 已登录的森空岛账号直接读取，不需粘贴链接",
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
        return rule?.Pools.FirstOrDefault(p => p.PoolType == poolType)?.Label
               ?? (gameKey == "wuwa" ? "未收录唤取" : "未收录卡池");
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

    /// <summary>仅角色活动池：true=UP/非常驻命中，false=命中已知常驻五星，null=不适用或证据不足。</summary>
    public bool? IsFeatured { get; set; }

    /// <summary>判定依据的稳定分支代码（随诊断导出）：例如 ark_up6_in_official_pool_list / ark_pool_not_in_official_table / mihy_no_audited_window；不参与界面文案。</summary>
    public string VerdictBranch { get; set; } = string.Empty;

    /// <summary>仅当已核验常驻身份目录明确包含该稳定角色 ID 且本次为非 UP 时为 true；其余 false，不按名字猜常驻。</summary>
    public bool IsVerifiedPermanentStandard { get; set; }

    /// <summary>终末地免费抽（加急招募等）命中六星；不推进也不重置付费保底。</summary>
    public bool IsFree { get; set; }

    /// <summary>森空岛官方位置/序号，仅用于同一秒多条记录的新近顺序；同一秒十连不能靠抽数或名字排先后。</summary>
    public long Position { get; set; }
}

public sealed class GachaPoolStats
{
    public string PoolType { get; set; } = string.Empty;

    public string Label { get; set; } = string.Empty;

    /// <summary>森空岛：所属官方寻访分类的键与显示名；旧四游戏为空。</summary>
    public string Category { get; set; } = string.Empty;
    public string CategoryName { get; set; } = string.Empty;
    public int CategoryOrder { get; set; }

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

    /// <summary>v3.7.02：该官网分类卡池中读取到的全部抽卡事件（含低星，按官方顺序）；用于逐抽展示，不仅展示最高稀有度。</summary>
    public List<GachaRecord> Records { get; set; } = new();

    /// <summary>终末地：本池免费抽数；付费抽数 = Total - FreeCount。其它游戏为 0。</summary>
    public int FreeCount { get; set; }

    /// <summary>终末地：本池免费六星命中数（仍包含在 TopCount 与 FiveStars 中）。</summary>
    public int FreeTopCount { get; set; }

    /// <summary>当前五星垫抽是否只是可见历史的下界（该池从未见五星，更早记录可能未取回）。</summary>
    public bool CurrentPityIsLowerBound { get; set; }

    /// <summary>保底共享组代码（如 ark:standard / ark:classic / ef:special / ef:rerun / ef:joint:&lt;poolId&gt;）；空表示未建模或只按本池观察。</summary>
    public string PityGroup { get; set; } = string.Empty;

    /// <summary>共享组的官方规则说明（用于卡片副标题）；空表示没有可核验规则。</summary>
    public string PityGroupLabel { get; set; } = string.Empty;

    /// <summary>true=同组多个卡池共享并继承水位；false=本池/本期独立；仅在 PityGroup 非空时有意义。</summary>
    public bool PitySharedAcrossPools { get; set; }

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

    /// <summary>终末地：全游戏免费抽总数；其它游戏为 0。</summary>
    public int FreeCount { get; set; }

    /// <summary>终末地：全游戏免费抽中出六星的次数。</summary>
    public int FreeTopCount { get; set; }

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
