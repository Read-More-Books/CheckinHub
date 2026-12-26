namespace CheckinHub.Core.Models;

/// <summary>签到结果的用户口径计数：成功与已签到都算已完成；待验证仍是未完成。</summary>
public sealed record CheckinResultTotals(int Completed, int Unfinished, int VerificationRequired);

public static class CheckinResultPresentation
{
    public static CheckinResultTotals Count(IReadOnlyList<CheckinOutcome>? outcomes)
    {
        var rows = outcomes ?? Array.Empty<CheckinOutcome>();
        var completed = rows.Count(o => o.Success);
        var unfinished = rows.Count - completed;
        var verify = rows.Count(o => !o.Success && o.RequiresVerification);
        return new CheckinResultTotals(completed, unfinished, verify);
    }

    /// <summary>本次结果标题。先讲数量和完成情况，再在必要时说有多少项需要本人验证。</summary>
    public static string Headline(IReadOnlyList<CheckinOutcome>? outcomes, DateTime startedAt, string scope, bool stopped)
    {
        var n = Count(outcomes);
        var head = $"{startedAt:HH:mm} · {scope}";
        if (stopped) head += " · 已停止";
        head += $" · 已完成 {n.Completed} 项 · 未完成 {n.Unfinished} 项";
        if (n.VerificationRequired > 0) head += $"（其中 {n.VerificationRequired} 项待安全验证）";
        return head;
    }

    /// <summary>账号分组标题上的状态，不让用户从红绿颜色或奖励胶囊自行猜是否完成。</summary>
    public static string AccountStatus(IEnumerable<CheckinOutcome> outcomes)
    {
        var rows = outcomes.ToList();
        var n = Count(rows);
        if (rows.Count == 0) return "暂无结果";
        if (n.Unfinished == 0) return $"全部完成 {n.Completed}/{rows.Count}";
        if (n.Completed == 0 && n.VerificationRequired == n.Unfinished)
            return $"未完成 · {n.VerificationRequired} 项待验证";
        if (n.VerificationRequired > 0)
            return $"已完成 {n.Completed} · 未完成 {n.Unfinished}（{n.VerificationRequired} 项待验证）";
        return n.Completed == 0 ? $"未完成 {n.Unfinished} 项" : $"已完成 {n.Completed} · 未完成 {n.Unfinished}";
    }

    /// <summary>
    /// 奖励胶囊只属于服务端确认已完成的条目，未完成/待验证即使残留奖励文字也不展示。
    /// 米游社游戏签到完成时，奖励名称取自当日奖励日历；日历只提供名称，不参与成功判定。
    /// 用户已确认完成游戏签到后奖励会入账，因此不能把已完成项的日历奖励标成“未领取的预览”。
    /// </summary>
    public static string RewardBadge(CheckinOutcome outcome)
    {
        if (!outcome.Success || string.IsNullOrWhiteSpace(outcome.Rewards)) return string.Empty;
        var mihoyoGameReward = outcome.Community == Community.MiHoYo
            && string.Equals(outcome.Step, "游戏签到", StringComparison.Ordinal);
        return mihoyoGameReward ? "今日签到奖励 · " + outcome.Rewards : "本次奖励 · " + outcome.Rewards;
    }
}
