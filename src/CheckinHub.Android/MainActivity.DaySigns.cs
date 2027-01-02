using CheckinHub.Android.Ui;

namespace CheckinHub.Android;

public partial class MainActivity
{
    /// <summary>
    /// 按签到记录按天聚合最近七日（含今天）的完成情况，返回顺序：最旧 → 今天。
    /// 无记录 = Empty；有失败 / 停止 / 空运行 = Incomplete；记录均成功 = Complete。
    /// </summary>
    private IReadOnlyList<DaySignState> ComputeSevenDayStates()
    {
        var states = new DaySignState[7];
        if (_history == null)
            return states;

        var today = DateTime.Today;
        // 今天与卡面计数共用同一份完成台账判定。旧历史可能还留着应用升级前的失败运行，
        // 或缺少升级当天已确认的签到；重新签到拿到「已签到」后才补进历史，不能作为唯一依据。
        var todayState = EvaluateTodaySignState(ComputePulseStats());
        // 七格按自然周排列（周一第 1 格 … 周日第 7 格），“今天”落在实际星期位置。
        var todayIndex = ((int)today.DayOfWeek + 6) % 7;
        var start = today.AddDays(-todayIndex);
        // 昨日及更早不仅看聊天式运行历史，还优先看跨日保留的完成台账（含手动确认、已签到和重试后的最终状态）。
        var archivedLedger = _todayCheckins.LoadRecentDays();
        var runsByDay = new Dictionary<DateTime, List<CheckinRun>>();
        foreach (var run in _history.Runs)
        {
            var day = run.StartedAt.LocalDateTime.Date;
            if (day < start || day > today)
                continue;
            if (!runsByDay.TryGetValue(day, out var list))
            {
                list = new List<CheckinRun>();
                runsByDay[day] = list;
            }

            list.Add(run);
        }

        for (var i = 0; i < 7; i++)
        {
            var day = start.AddDays(i);
            states[i] = day > today
                ? DaySignState.Empty
                : day == today
                    ? todayState
                    : EvaluateArchivedLedgerDay(day, archivedLedger)
                      ?? EvaluateDayRuns(runsByDay.TryGetValue(day, out var runs) ? runs : null);
        }

        return states;
    }

    /// <summary>前一格的完成状态优先读取当天已落盘的台账；有证据但任一必需目标未确认，就不能靠旧摘要或运行结果猜成完成。</summary>
    private DaySignState? EvaluateArchivedLedgerDay(DateTime day, IReadOnlyDictionary<string, TodayAccountRecord> archived)
    {
        if (archived.Count == 0 || _profile.Accounts.Count == 0) return null;
        var key = day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var anyEvidence = false;
        foreach (var account in _profile.Accounts)
        {
            archived.TryGetValue(account.Id + "\u001f" + key, out var record);
            var status = TodayCheckinStore.GetTodayStatus(account, record, key);
            if (!status.HasEvidence) continue;
            anyEvidence = true;
            if (!status.IsComplete) return DaySignState.Incomplete;
        }
        return anyEvidence ? DaySignState.Complete : null;
    }

    private static DaySignState EvaluateTodaySignState(PulseStats stats)
    {
        if (stats.Total <= 0)
            return DaySignState.Empty;
        if (stats.Settled >= stats.Total)
            return DaySignState.Complete;
        // 有失败/未确认或已有部分账号落定时是未完成；全部尚未签到时保留「待签到」。
        return stats.Failed > 0 || stats.Settled > 0 ? DaySignState.Incomplete : DaySignState.Empty;
    }

    private readonly record struct HistoryAccountDayState(bool Success, bool AllAlreadySigned);

    /// <summary>没有当天台账时，从结构化历史取该账号最后一次有结果的运行；无法确认的状态不作为完成。</summary>
    private HistoryAccountDayState? GetLatestTodayHistoryAccountState(string accountId)
    {
        if (_history == null)
            return null;
        var today = DateTime.Today;
        HistoryAccountDayState? latest = null;
        foreach (var run in _history.Runs
                     .Where(r => r.StartedAt.LocalDateTime.Date == today)
                     .OrderBy(r => r.StartedAt))
        {
            var outcomes = run.Outcomes.Where(o => o.AccountId == accountId).ToList();
            if (outcomes.Count == 0)
            {
                if (run.Stopped)
                    latest = new HistoryAccountDayState(false, false);
                continue;
            }
            if (run.Stopped)
            {
                latest = new HistoryAccountDayState(false, false);
                continue;
            }
            var allSuccess = outcomes.All(o => o.Success);
            latest = new HistoryAccountDayState(allSuccess, allSuccess && outcomes.All(o => o.AlreadySigned));
        }
        return latest;
    }

    private static DaySignState EvaluateDayRuns(List<CheckinRun>? runs)
    {
        if (runs == null || runs.Count == 0)
            return DaySignState.Empty;

        // 按运行时间顺序聚合：同一账号当天后续重试的成功会覆盖先前失败；
        // 当天最后一次运行如果被停止，则当天记为未完成。
        var accountFailed = new Dictionary<string, bool>();
        var hasOutcome = false;
        var lastStopped = false;
        foreach (var run in runs.OrderBy(r => r.StartedAt))
        {
            lastStopped = run.Stopped;
            if (run.Outcomes.Count == 0)
                continue;
            hasOutcome = true;
            foreach (var group in run.Outcomes.GroupBy(o => o.AccountId))
                accountFailed[group.Key] = group.Any(o => !o.Success);
        }

        if (!hasOutcome || lastStopped)
            return DaySignState.Incomplete;
        return accountFailed.Values.Any(failed => failed)
            ? DaySignState.Incomplete
            : DaySignState.Complete;
    }
}
