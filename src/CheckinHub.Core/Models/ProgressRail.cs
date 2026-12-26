namespace CheckinHub.Core.Models;

/// <summary>进度轨的呈现方式。None 表示没有可诚实画出的比例；分段只由纯展示层决定，不改原始 ProgressStat。</summary>
public enum ProgressRailStyle
{
    None,
    Segmented,
    Continuous,
}

public enum ProgressRailState
{
    Active,
    Reached,
    Claimable,
    Claimed,
    Remaining,
}

/// <summary>
/// A · 分段打卡轨的纯绘制计划。Segmented 的 Units 是接口真实分母，FilledUnits 是已计入目标（或仍剩余）的单位数；
/// Continuous 的 Fraction 是夹在 0..1 的真实比例。计划不添加接口没有的任务名、中间奖励或里程碑。
/// </summary>
public sealed record ProgressRailPlan
{
    public ProgressRailStyle Style { get; init; } = ProgressRailStyle.None;
    public ProgressRailState State { get; init; } = ProgressRailState.Active;
    public int Units { get; init; }
    public int FilledUnits { get; init; }
    public float Fraction { get; init; }
    public bool IsRemaining { get; init; }
    public bool ShowCheckmarks { get; init; }
    public bool ShowEndpoint { get; init; }
    public ProgressTone Tone { get; init; } = ProgressTone.Neutral;
    public bool Visible => Style != ProgressRailStyle.None;
}

/// <summary>
/// 用户选定的 A 分段打卡轨规则。只读既有 Kind / Current / Max / Reward，不按标题猜状态：
/// 可计数的 Reward / Finished / Cleared / Accumulation 小分母逐格画，Counter 永不画完成勾，
/// 剩余额度反向表达剩余可用数，Unknown / Status / 缺分母不画假轨道；max &gt; 6 一律连续渐变。
/// </summary>
public static class ProgressRailPresenter
{
    public const int MaxSegmentedUnits = 6;

    public static ProgressRailPlan Build(ProgressStat? stat, ProgressPresentation? presentation = null, bool isEvent = false, bool upcoming = false)
    {
        if (stat == null)
            return new ProgressRailPlan();
        var view = presentation ?? ProgressStatusPresenter.Describe(stat, isEvent, upcoming);
        var max = stat.Max;
        if (max <= 0)
            return new ProgressRailPlan { Tone = view.BarTone };
        var cur = Math.Clamp(stat.Current, 0, max);
        var remaining = stat.Kind is ProgressKind.QuotaRemaining or ProgressKind.RewardChancesRemaining;
        var countable = stat.Kind is ProgressKind.Reward or ProgressKind.Accumulation or ProgressKind.Finished or ProgressKind.Cleared or ProgressKind.Counter;
        if (remaining)
        {
            // Current 是「还可用的剩余值」，不是已完成数：0 只意味着机会用完。
            var style = max <= MaxSegmentedUnits ? ProgressRailStyle.Segmented : ProgressRailStyle.Continuous;
            return new ProgressRailPlan
            {
                Style = style,
                State = ProgressRailState.Remaining,
                Units = max,
                FilledUnits = cur,
                Fraction = (float)cur / max,
                IsRemaining = true,
                ShowCheckmarks = false,
                ShowEndpoint = false,
                Tone = view.BarTone,
            };
        }
        if (!countable)
            return new ProgressRailPlan { Tone = view.BarTone };

        var filled = cur;
        if ((stat.Kind is ProgressKind.Finished or ProgressKind.Cleared) && (stat.Completed || cur >= max))
            filled = max;

        var state = ProgressRailState.Active;
        if (stat.Kind == ProgressKind.Reward && stat.Reward == RewardClaim.Claimed)
            state = ProgressRailState.Claimed;
        else if (stat.Reward == RewardClaim.Claimable && (stat.Kind is ProgressKind.Reward or ProgressKind.Accumulation))
            state = ProgressRailState.Claimable;
        else if (stat.Reward == RewardClaim.Claimed && stat.Kind == ProgressKind.Accumulation)
            state = ProgressRailState.Claimed;
        else if (view.BarTone == ProgressTone.Success && (stat.Kind is ProgressKind.Accumulation or ProgressKind.Finished or ProgressKind.Cleared))
            state = ProgressRailState.Reached;

        // Counter 是计量不是目标：无论 max 多小都只用连续条，不产生勾/奖励终点。
        var segmented = stat.Kind != ProgressKind.Counter && max <= MaxSegmentedUnits;
        var fraction = (float)filled / max;
        return new ProgressRailPlan
        {
            Style = segmented ? ProgressRailStyle.Segmented : ProgressRailStyle.Continuous,
            State = state,
            Units = segmented ? max : 0,
            FilledUnits = filled,
            Fraction = fraction,
            IsRemaining = false,
            ShowCheckmarks = segmented,
            ShowEndpoint = !segmented && stat.Kind != ProgressKind.Counter && filled >= max
                           && (state is ProgressRailState.Reached or ProgressRailState.Claimable or ProgressRailState.Claimed),
            Tone = view.BarTone,
        };
    }

    /// <summary>整根轨道给 TalkBack 的一句话；不逐格朗读，也不把填格说成奖励到账。</summary>
    public static string AccessibilityText(ProgressStat stat, ProgressPresentation? presentation = null, bool isEvent = false, bool upcoming = false)
    {
        var view = presentation ?? ProgressStatusPresenter.Describe(stat, isEvent, upcoming);
        var plan = Build(stat, view, isEvent, upcoming);
        var label = string.IsNullOrWhiteSpace(stat.Label) ? "进度" : stat.Label.Trim();
        var shown = !string.IsNullOrWhiteSpace(view.RightText) ? view.RightText : view.DetailSuffix;
        if (!plan.Visible || string.IsNullOrWhiteSpace(shown))
            return label;
        var scope = plan.IsRemaining ? "剩余额度" : "进度";
        var text = label + "，" + scope + " " + shown;
        if (plan.Style == ProgressRailStyle.Segmented)
            text += plan.IsRemaining ? "，仍可用 " + plan.FilledUnits + " 格，共 " + plan.Units + " 格" : "，已填 " + plan.FilledUnits + " 格，共 " + plan.Units + " 格";
        if (!string.IsNullOrWhiteSpace(view.DetailSuffix) && !string.Equals(view.DetailSuffix, shown, StringComparison.Ordinal))
            text += "，" + view.DetailSuffix;
        return text;
    }
}
