namespace CheckinHub.Core.Models;

public enum ActivityUrgency
{
    Today,
    WithinOneDay,
    Soon,
    Normal,
    Unknown,
    Expired,
}

public sealed record ActivityDeadline(ActivityUrgency Urgency, long RemainingSeconds, string Label)
{
    public bool IsSoon => Urgency is ActivityUrgency.Today or ActivityUrgency.WithinOneDay or ActivityUrgency.Soon;

    public bool HasEndTime => Urgency != ActivityUrgency.Unknown;
}

/// <summary>
/// 活动到期判定：只信任服务端返回的 EndTimestamp，不用本地日历瞎猜；
/// 没结束时间的统一标记为 Unknown（「未提供结束时间」）。
/// </summary>
public static class ActivityExpiry
{
    public const long OneDaySeconds = 24 * 60 * 60;
    public const long ThreeDaySeconds = 3 * OneDaySeconds;

    public static ActivityDeadline Evaluate(ProgressStat stat, DateTimeOffset now)
        => Evaluate(stat.EndTimestamp, now);

    public static ActivityDeadline Evaluate(long endTimestamp, DateTimeOffset now)
    {
        if (endTimestamp <= 0)
            return new ActivityDeadline(ActivityUrgency.Unknown, 0, "未提供结束时间");

        var remaining = endTimestamp - now.ToUnixTimeSeconds();
        if (remaining <= 0)
            return new ActivityDeadline(ActivityUrgency.Expired, remaining, "已结束");

        var endLocal = DateTimeOffset.FromUnixTimeSeconds(endTimestamp).ToLocalTime();
        if (endLocal.Date == now.ToLocalTime().Date)
            return new ActivityDeadline(ActivityUrgency.Today, remaining, "今天结束");

        if (remaining <= OneDaySeconds)
            return new ActivityDeadline(ActivityUrgency.WithinOneDay, remaining, "剩余不足 1 天");

        if (remaining <= ThreeDaySeconds)
        {
            var days = (int)Math.Ceiling(remaining / (double)OneDaySeconds);
            return new ActivityDeadline(ActivityUrgency.Soon, remaining, $"剩余 {Math.Max(1, days)} 天");
        }

        var normalDays = (int)Math.Ceiling(remaining / (double)OneDaySeconds);
        return new ActivityDeadline(ActivityUrgency.Normal, remaining, $"剩余 {Math.Max(4, normalDays)} 天");
    }

    /// <summary>总览活动区排序：今天 → 1 天内 → 3 天内 → 普通 → 无结束时间 → 已结束。</summary>
    public static int SortRank(ActivityUrgency urgency) => urgency switch
    {
        ActivityUrgency.Today => 0,
        ActivityUrgency.WithinOneDay => 1,
        ActivityUrgency.Soon => 2,
        ActivityUrgency.Normal => 3,
        ActivityUrgency.Unknown => 4,
        _ => 5,
    };

    public static bool IsActivityLike(ProgressStat stat)
    {
        if (stat.Section == ProgressSection.Banner)
            return true;
        if (stat.EndTimestamp > 0)
            return true;
        var period = stat.Period ?? string.Empty;
        return period.Contains("活动", StringComparison.Ordinal)
               || period.Contains("卡池", StringComparison.Ordinal)
               || period.Contains("复刻", StringComparison.Ordinal)
               || period.Contains("插曲", StringComparison.Ordinal);
    }
}
