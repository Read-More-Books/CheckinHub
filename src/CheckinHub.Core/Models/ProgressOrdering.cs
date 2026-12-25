using System;
using System.Collections.Generic;
using System.Linq;

namespace CheckinHub.Core.Models;

/// <summary>
/// R12：只把显式未开始/时间在未来的条目放到所属列表末尾；不按标题猜、不改归属、不改变组内稳定顺序。
/// </summary>
public static class ProgressOrdering
{
    public static List<ProgressStat> OrderActivities(IEnumerable<ProgressStat> stats, DateTimeOffset now)
    {
        var nowUnix = now.ToUnixTimeSeconds();
        var active = stats.Where(s => !ProgressVisibility.IsUnopened(s, nowUnix))
            .OrderBy(s => ActivityExpiry.IsActivityLike(s) ? 1 : 0)
            .ThenBy(s => ActivityExpiry.SortRank(ActivityExpiry.Evaluate(s, now).Urgency))
            .ToList();
        var upcoming = stats.Where(s => ProgressVisibility.IsUnopened(s, nowUnix))
            .OrderBy(s => s.StartTimestamp > 0 ? s.StartTimestamp : long.MaxValue)
            .ToList();
        active.AddRange(upcoming);
        return active;
    }

    public static List<ProgressStat> OrderEvents(IEnumerable<ProgressStat> stats, DateTimeOffset now)
    {
        var nowUnix = now.ToUnixTimeSeconds();
        var active = stats.Where(s => !ProgressVisibility.IsUnopened(s, nowUnix))
            .OrderBy(s =>
            {
                var d = ActivityExpiry.Evaluate(s, now);
                return ActivityExpiry.SortRank(d.Urgency);
            })
            .ThenBy(s =>
            {
                var d = ActivityExpiry.Evaluate(s, now);
                return d.Urgency == ActivityUrgency.Unknown ? 0 : d.RemainingSeconds;
            })
            .ToList();
        var upcoming = stats.Where(s => ProgressVisibility.IsUnopened(s, nowUnix))
            .OrderBy(s => s.StartTimestamp > 0 ? s.StartTimestamp : long.MaxValue)
            .ToList();
        active.AddRange(upcoming);
        return active;
    }

    /// <summary>对已经按业务优先级排好的卡池/提醒条目做一次稳定分区：未开始全部后置，其余相对次序不变。</summary>
    public static List<T> UpcomingLast<T>(IEnumerable<T> items, Func<T, ProgressStat> selector, long nowUnix)
        => items.OrderBy(item => ProgressVisibility.IsUnopened(selector(item), nowUnix) ? 1 : 0).ToList();
}
