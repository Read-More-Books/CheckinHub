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

    /// <summary>奖励胶囊文字：MiHoYo 的历史/成功回退只给出日历排期，必须与真正的本次奖励区分。</summary>
    public static string RewardBadge(CheckinOutcome outcome)
    {
        if (!outcome.Success || string.IsNullOrWhiteSpace(outcome.Rewards)) return string.Empty;
        var calendarOnly = outcome.RewardIsCalendar || (outcome.AlreadySigned && outcome.Community == Community.MiHoYo);
        return calendarOnly ? "奖励日历 · " + outcome.Rewards + "（仅排期预览）" : "本次奖励 · " + outcome.Rewards;
    }
}
