using System;
using System.Collections.Generic;
using System.Linq;

namespace CheckinHub.Core.Models;

/// <summary>“显示未开放活动”偏好的纯过滤规则：只排除明确的未来/未开放项，不猜测未知状态。</summary>
public static class ProgressVisibility
{
    public const bool DefaultShowUnopened = true;

    /// <summary>Shared by the activity page, settings switch and notification candidates.</summary>
    public const string PreferenceKey = "show_unopened_activities";

    public static bool IsUnopened(ProgressStat stat, long nowUnix)
        => stat.NotYetOpen || (stat.StartTimestamp > 0 && stat.StartTimestamp > nowUnix);

    public static bool Accepts(ProgressStat stat, bool showUnopened, long nowUnix)
        => showUnopened || !IsUnopened(stat, nowUnix);

    public static List<ProgressStat> Filter(IEnumerable<ProgressStat> stats, bool showUnopened, long nowUnix)
        => stats.Where(stat => Accepts(stat, showUnopened, nowUnix)).ToList();

    public static bool AcceptsAll(IEnumerable<ProgressStat> stats, bool showUnopened, long nowUnix)
        => stats.Any(stat => Accepts(stat, showUnopened, nowUnix));

    /// <summary>
    /// Candidate prefilter for activity-ending reminders. Does not decide urgency or reclassify expired items:
    /// ActivityExpiry still owns date tiers, and stamina reminders never use this rule.
    /// </summary>
    public static bool ShouldEvaluateActivityExpiry(ProgressStat stat, bool showUnopened, long nowUnix)
        => stat.EndTimestamp > 0
           && !ProgressStatusPresenter.IsFinished(stat)
           && Accepts(stat, showUnopened, nowUnix);
}
