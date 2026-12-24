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
        _ => "类型未注明",
    };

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
        banners.Sort((a, b) => CompareBanners(a, b, now));
        return new ProgressPartition(activities, banners);
    }

    private static int Rank(BannerPhase phase) => phase switch
    {
        BannerPhase.Open => 0,
        BannerPhase.Upcoming => 1,
        BannerPhase.Unknown => 2,
        _ => 3,
    };

    private static int CompareBanners(ProgressStat a, ProgressStat b, DateTimeOffset now)
    {
        var pa = Describe(a, now).Phase;
        var pb = Describe(b, now).Phase;
        var rank = Rank(pa).CompareTo(Rank(pb));
        if (rank != 0)
            return rank;
        // 开放中的先看最早结束；即将开始的先看最早开始；已结束的最近结束在前。
        var ta = pa == BannerPhase.Upcoming ? a.StartTimestamp : a.EndTimestamp;
        var tb = pb == BannerPhase.Upcoming ? b.StartTimestamp : b.EndTimestamp;
        var time = pa == BannerPhase.Ended ? tb.CompareTo(ta) : SafeTime(ta).CompareTo(SafeTime(tb));
        if (time != 0)
            return time;
        return 0;
    }

    private static long SafeTime(long t) => t > 0 ? t : long.MaxValue;
}

/// <summary>归属结果：Activities 可直接交给现有进度行；Banners 只交给专用卡池区。</summary>
public sealed record ProgressPartition(IReadOnlyList<ProgressStat> Activities, IReadOnlyList<ProgressStat> Banners);
