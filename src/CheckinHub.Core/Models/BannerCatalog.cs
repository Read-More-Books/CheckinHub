using System;
using System.Collections.Generic;
using System.Linq;

namespace CheckinHub.Core.Models;

/// <summary>数据模型的一级信息分区；用于把限时卡池从玩法/日常活动列表中分离。</summary>
public enum ProgressSection
{
    Activity = 0,
    Banner = 1,
}

/// <summary>卡池的商品类型。由来源字段映射，不从卡池名称或宣传语推断角色/武器。</summary>
public enum BannerPoolType
{
    Unspecified = 0,
    Character = 1,
    Weapon = 2,
    LightCone = 3,
    WEngine = 4,
    Chronicled = 5,
}

public enum BannerPhase
{
    Unknown,
    Upcoming,
    Open,
    Ended,
}

/// <summary>卡池的纯时间状态：只看接口时间与显式未开放标志，不把“已过期”当作“已完成”。</summary>
public sealed record BannerTiming(BannerPhase Phase, string StatusLabel, string TypeLabel);

/// <summary>
/// 卡池分区与状态规则的唯一实现（纯逻辑，无 Android 依赖）。
/// 调用方传入的 ProgressStat 已由适配器写好 Section / BannerType；这里绝不检查标题关键词。
/// </summary>
public static class BannerCatalog
{
    public static bool IsBanner(ProgressStat stat) => stat.Section == ProgressSection.Banner;

    public static string TypeLabel(BannerPoolType type) => type switch
    {
        BannerPoolType.Character => "角色",
        BannerPoolType.Weapon => "武器",
        BannerPoolType.LightCone => "光锥",
        BannerPoolType.WEngine => "音擎",
        BannerPoolType.Chronicled => "集录",
        _ => "类型未注明",
    };

    /// <summary>官方名单的说明前缀；名单只描述卡池实际 UP 内容，不参与稀有度或保底推断。</summary>
    public static string FeaturedNamesLabel(BannerPoolType type) => type switch
    {
        BannerPoolType.Character => "UP 角色",
        BannerPoolType.Weapon => "UP 武器",
        BannerPoolType.LightCone => "UP 光锥",
        BannerPoolType.WEngine => "UP 音擎",
        BannerPoolType.Chronicled => "当期角色与武器",
        _ => "官方名单",
    };

    /// <summary>官方稀有度的展示名。只展示官方数值，不参与概率或保底推断。</summary>
    public static string FeaturedRarityLabel(int rarity) => rarity switch
    {
        6 => "六星",
        5 => "五星",
        4 => "四星",
        3 => "三星",
        _ => $"{rarity}星",
    };

    /// <summary>单个名单组的类别标题，例如「五星角色」「四星光锥」。</summary>
    public static string FeaturedGroupLabel(int rarity, BannerPoolType itemType)
    {
        var kind = itemType switch
        {
            BannerPoolType.Character => "角色",
            BannerPoolType.Weapon => "武器",
            BannerPoolType.LightCone => "光锥",
            BannerPoolType.WEngine => "音擎",
            _ => "物品",
        };
        return FeaturedRarityLabel(rarity) + kind;
    }

    /// <summary>
    /// 把带官方稀有度的显式名单整理为稳定分组：五星在前、四星在后；同星级按角色/武器/光锥/音擎顺序。
    /// 空名字忽略；只要任一非空名字缺有效星级、类型不明或同名却给出矛盾星级，就返回空，界面宁可不显示也不贴错标签。
    /// 组内去重保序，同名同组重复不会重复显示，也不改变来源的原始 FeaturedNames 顺序。
    /// </summary>
    public static List<FeaturedNameGroup> BuildFeaturedNameGroups(
        IEnumerable<(string Name, int Rarity, BannerPoolType ItemType)>? entries)
    {
        var result = new List<FeaturedNameGroup>();
        if (entries == null) return result;
        var cleaned = entries
            .Select(e => (Name: (e.Name ?? string.Empty).Trim(), e.Rarity, e.ItemType))
            .Where(e => e.Name.Length > 0)
            .ToList();
        if (cleaned.Count == 0) return result;
        if (cleaned.Any(e => e.Rarity is < 3 or > 5 || e.ItemType is BannerPoolType.Unspecified or BannerPoolType.Chronicled))
            return result;
        foreach (var sameName in cleaned.GroupBy(e => e.Name, StringComparer.Ordinal))
        {
            if (sameName.Select(e => (e.Rarity, e.ItemType)).Distinct().Count() > 1) return result;
        }
        foreach (var group in cleaned.GroupBy(e => (e.Rarity, e.ItemType))
                     .OrderByDescending(g => g.Key.Rarity).ThenBy(g => (int)g.Key.ItemType))
        {
            result.Add(new FeaturedNameGroup
            {
                Rarity = group.Key.Rarity,
                ItemType = group.Key.ItemType,
                Names = group.Select(e => e.Name).Distinct(StringComparer.Ordinal).ToList(),
            });
        }
        return result;
    }

    public static BannerTiming Describe(ProgressStat stat, DateTimeOffset now)
        => Describe(stat, now.ToUnixTimeSeconds());

    public static BannerTiming Describe(ProgressStat stat, long nowUnix)
    {
        var type = TypeLabel(stat.BannerType);
        if (stat.NotYetOpen || (stat.StartTimestamp > 0 && stat.StartTimestamp > nowUnix))
            return new(BannerPhase.Upcoming, "即将开始", type);
        if (stat.EndTimestamp > 0 && stat.EndTimestamp <= nowUnix)
            return new(BannerPhase.Ended, "已结束", type);
        if (stat.EndTimestamp > 0 || stat.StartTimestamp > 0)
            return new(BannerPhase.Open, "开放中", type);
        return new(BannerPhase.Unknown, "时间待确认", type);
    }

    /// <summary>
    /// 一次稳定的归属切分：只把显式标记为 Banner 的条目放入卡池集合，其余（含旧缓存）原序留在活动集合。
    /// 同一批数据里完全相同的卡池行（类型/名称/起止时间一致）只展示一次；不合并不同时间或不同卡池类型的复刻。
    /// </summary>
    public static ProgressPartition Partition(IEnumerable<ProgressStat> stats, long nowUnix)
        => Partition(stats, DateTimeOffset.FromUnixTimeSeconds(nowUnix));

    public static ProgressPartition Partition(IEnumerable<ProgressStat> stats, DateTimeOffset now)
    {
        var activities = new List<ProgressStat>();
        var banners = new List<ProgressStat>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stat in stats)
        {
            if (!IsBanner(stat))
            {
                activities.Add(stat);
                continue;
            }
            var key = string.Join("\u001f", stat.Label, ((int)stat.BannerType).ToString(), stat.StartTimestamp.ToString(), stat.EndTimestamp.ToString());
            if (seen.Add(key))
                banners.Add(stat);
        }
        // LINQ OrderBy 是稳定排序：未知/缺失时间的卡池不靠猜测改变相对次序。
        var ordered = banners
            .Select((banner, index) => (Banner: banner, Index: index))
            .OrderBy(item => Rank(Describe(item.Banner, now).Phase))
            .ThenBy(item =>
            {
                var phase = Describe(item.Banner, now).Phase;
                if (phase == BannerPhase.Ended)
                    return -item.Banner.EndTimestamp;
                return phase == BannerPhase.Upcoming
                    ? SafeTime(item.Banner.StartTimestamp)
                    : SafeTime(item.Banner.EndTimestamp);
            })
            .ThenBy(item => item.Index)
            .Select(item => item.Banner)
            .ToList();
        return new ProgressPartition(activities, ordered);
    }

    // R12：即将开始的卡池统一后置；其余保持既有业务优先级与时间边界。
    private static int Rank(BannerPhase phase) => phase switch
    {
        BannerPhase.Open => 0,
        BannerPhase.Unknown => 1,
        BannerPhase.Ended => 2,
        _ => 3,
    };

    private static long SafeTime(long t) => t > 0 ? t : long.MaxValue;
}

/// <summary>归属结果：Activities 可直接交给现有进度行；Banners 只交给专用卡池区。</summary>
public sealed record ProgressPartition(IReadOnlyList<ProgressStat> Activities, IReadOnlyList<ProgressStat> Banners);
