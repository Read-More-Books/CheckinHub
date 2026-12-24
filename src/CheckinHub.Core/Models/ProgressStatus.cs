namespace CheckinHub.Core.Models;

/// <summary>界面如何解释进度；达到上限不自动等于领奖或整个玩法完成。</summary>
public enum ProgressKind
{
    Unknown,
    /// <summary>朝目标累积的积分/活跃度等；达标只说明目标达成，不推断奖励已领。</summary>
    Accumulation,
    /// <summary>仅展示计数/预算（例如已获得数量），达到 Max 不自动推断目标达成。</summary>
    Counter,
    /// <summary>奖励领取进度；必须由明确的 claim 字段决定 Claimable/Claimed。</summary>
    Reward,
    /// <summary>Current 是还可用次数，Max 是总次数；0 表示用完，不是已完成。</summary>
    QuotaRemaining,
    /// <summary>周本等奖励的剩余可获取次数（Current=剩余，Max=总次数）；0 仅表示本期已无可领取奖励，不表示已领取或已完成。</summary>
    RewardChancesRemaining,
    /// <summary>二元/日常动作已经做完（不等同于奖励已领）。</summary>
    Finished,
    /// <summary>关卡/挑战已通关（不推断奖励领取）。</summary>
    Cleared,
    /// <summary>只有说明文字/未知状态，不根据数字推断完成。</summary>
    Status,
}

public enum RewardClaim
{
    NotApplicable,
    Unknown,
    Claimable,
    Claimed,
}

public enum ProgressTone
{
    Neutral,
    Accent,
    Success,
    Muted,
}

public sealed record ProgressPresentation(string RightText, string DetailSuffix, ProgressTone TextTone, ProgressTone BarTone);

/// <summary>纯状态展示规则，供 Android 行组件与离线测试共用；不访问平台 API。</summary>
public static class ProgressStatusPresenter
{
    /// <summary>是否已无需关注该条目（真正领完或已结束的挑战）；积分达标、次数用尽不在此列。</summary>
    public static bool IsFinished(ProgressStat stat) => stat.Kind switch
    {
        ProgressKind.Reward => stat.Reward == RewardClaim.Claimed,
        ProgressKind.Finished => stat.Completed,
        ProgressKind.Cleared => stat.Completed,
        ProgressKind.Unknown => stat.Completed,
        _ => false,
    };

    public static ProgressPresentation Describe(ProgressStat stat, bool isEvent = false, bool upcoming = false)
    {
        var kind = stat.Kind;
        var cur = Math.Max(0, stat.Current);
        var max = Math.Max(0, stat.Max);
        var ratio = max > 0 ? $"{cur}/{max}" : string.Empty;
        var neutral = new ProgressPresentation(string.Empty, string.Empty, ProgressTone.Neutral, ProgressTone.Accent);
        if (kind == ProgressKind.Unknown)
            return neutral with { RightText = !isEvent && stat.Claimed ? "已领取" : ratio };

        switch (kind)
        {
            case ProgressKind.Reward:
                if (stat.Reward == RewardClaim.Claimed)
                    return new("已领取", upcoming ? string.Empty : "奖励已领取", ProgressTone.Success, ProgressTone.Muted);
                if (stat.Reward == RewardClaim.Claimable)
                    return new("可领取", upcoming ? string.Empty : "奖励待领取", ProgressTone.Accent, ProgressTone.Accent);
                return new(ratio, string.Empty, ProgressTone.Accent, ProgressTone.Accent);

            case ProgressKind.RewardChancesRemaining:
            {
                // 这是“还可获取多少次奖励”，不是已领取记录。独立模板不与树脂减半额度混用；
                // 即使为 0 或旧数据带 Completed/Claimed，也只表达剩余机会，不升级为完成/已领。
                var remaining = Math.Min(cur, max);
                if (max <= 0)
                    return new(string.Empty, string.Empty, ProgressTone.Neutral, ProgressTone.Accent);
                var text = remaining > 0
                    ? $"本周还可获取奖励 {remaining} 次"
                    : "本周已无可领取奖励";
                return new($"剩余 {remaining}/{max}", upcoming ? string.Empty : text, ProgressTone.Neutral, ProgressTone.Accent);
            }
            case ProgressKind.QuotaRemaining:
            {
                var remain = Math.Min(cur, max);
                var text = max > 0 && remain <= 0
                    ? "本周减半次数已用完"
                    : max > 0 ? $"本周还可享受减半 {remain} 次" : string.Empty;
                return new(ratio, upcoming ? string.Empty : text, ProgressTone.Neutral, ProgressTone.Accent);
            }
            case ProgressKind.Accumulation:
            {
                var reached = max > 0 && cur >= max;
                if (upcoming)
                    return new(ratio, string.Empty, ProgressTone.Neutral, ProgressTone.Accent);
                if (stat.Reward == RewardClaim.Claimable)
                    return new(ratio, "已有可领取奖励", ProgressTone.Accent, ProgressTone.Accent);
                if (stat.Reward == RewardClaim.Claimed)
                    return new(ratio, "奖励已领取", ProgressTone.Muted, ProgressTone.Muted);
                return new(ratio, reached ? "已达标" : string.Empty,
                    reached ? ProgressTone.Success : ProgressTone.Accent, reached ? ProgressTone.Success : ProgressTone.Accent);
            }
            case ProgressKind.Counter:
                return new(ratio, string.Empty, ProgressTone.Neutral, ProgressTone.Accent);
            case ProgressKind.Finished:
            {
                var done = stat.Completed || (max > 0 && cur >= max);
                return new(done ? "已完成" : ratio, upcoming || !done ? string.Empty : "已完成",
                    done ? ProgressTone.Success : ProgressTone.Neutral, done ? ProgressTone.Success : ProgressTone.Accent);
            }
            case ProgressKind.Cleared:
            {
                var cleared = stat.Completed || (max > 0 && cur >= max);
                return new(cleared ? "已通关" : ratio, upcoming || !cleared ? string.Empty : "已通关",
                    cleared ? ProgressTone.Success : ProgressTone.Accent, cleared ? ProgressTone.Success : ProgressTone.Accent);
            }
            case ProgressKind.Status:
                return new(string.Empty, string.Empty, ProgressTone.Neutral, ProgressTone.Accent);
            default:
                return neutral;
        }
    }
}
