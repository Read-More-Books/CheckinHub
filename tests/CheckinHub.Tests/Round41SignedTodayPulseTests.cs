using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.11.01 修复：今天已经签到（含升级前的旧记录/旧摘要、手动完成）时首页日签与今日七格必须显示已完成，不能等重新签到补写历史。</summary>
internal static class Round41SignedTodayPulseTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]"); }
    private static void Has(string source, string token, string what) => Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string source, string token, string what) => Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static string Between(string source, string start, string end)
    {
        var a = source.IndexOf(start, StringComparison.Ordinal);
        var b = a < 0 ? -1 : source.IndexOf(end, a + start.Length, StringComparison.Ordinal);
        if (a < 0 || b <= a) throw new InvalidOperationException("section not found: " + start);
        return source[a..b];
    }

    public static void Run(Action<string, Action> run)
    {
        run("R68 persisted check-in summaries: canonical and legacy success/already/mixed/failure forms classify without turning unknown text into done", () =>
        {
            CheckinOutcome Row(bool success, bool already = false, string message = "") => new()
            {
                AccountId = "a", Community = Community.MiHoYo, AccountName = "a", Step = "游戏签到", Game = "原神", Role = "旅行者",
                Success = success, AlreadySigned = already, Message = message,
            };
            var alreadyOnly = CheckinService.Summarize(new[] { Row(true, true), Row(true, true) });
            var successOnly = CheckinService.Summarize(new[] { Row(true), Row(true) });
            var mixedNoFailure = CheckinService.Summarize(new[] { Row(true), Row(true, true) });
            var hasFailure = CheckinService.Summarize(new[] { Row(true), Row(false) });
            Equal("2 项已签到", alreadyOnly, "canonical all-already summary unchanged");
            Equal(PersistedCheckinState.AlreadySigned, CheckinDayStatus.ClassifyPersistedSummary(alreadyOnly), "new server confirmation that today was already signed is done");
            Equal(PersistedCheckinState.Success, CheckinDayStatus.ClassifyPersistedSummary(successOnly), "new confirmed sign-ins are done");
            Equal("2 项成功", mixedNoFailure, "canonical mixed fresh + already summary counts all as settled success");
            Equal(PersistedCheckinState.Success, CheckinDayStatus.ClassifyPersistedSummary(mixedNoFailure), "mixed fresh and already sign-ins are settled, not unfinished");
            Equal(PersistedCheckinState.Failed, CheckinDayStatus.ClassifyPersistedSummary(hasFailure), "canonical summary with any failure stays unfinished");

            // v3.6 及更早适配器曾写入「个」量词，升级后账号里可能仍是这些摘要。
            Equal(PersistedCheckinState.AlreadySigned, CheckinDayStatus.ClassifyPersistedSummary("2 个已签到"), "legacy all-already wording");
            Equal(PersistedCheckinState.Success, CheckinDayStatus.ClassifyPersistedSummary("1 个成功，1 个已签到"), "legacy mixed fresh + already wording is settled");
            Equal(PersistedCheckinState.Success, CheckinDayStatus.ClassifyPersistedSummary("2 个成功"), "legacy fresh-success wording");
            Equal(PersistedCheckinState.Failed, CheckinDayStatus.ClassifyPersistedSummary("1 个成功，1 个已签到，1 个失败"), "legacy mixed wording with a failure is not complete");
            Equal(PersistedCheckinState.Failed, CheckinDayStatus.ClassifyPersistedSummary("签到异常：网络不可达"), "exception summary is not treated as success");
            Equal(PersistedCheckinState.None, CheckinDayStatus.ClassifyPersistedSummary(""), "empty summary has no evidence");
            Equal(PersistedCheckinState.None, CheckinDayStatus.ClassifyPersistedSummary("请从游戏内打开参与活动"), "unrelated validation message is not guessed as completion");
        });

        run("R68 home pulse reads today's completion ledger first, then structured history, then legacy summary; current-run outcomes and failures keep priority", () =>
        {
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            var method = Between(checkin, "private PulseStats ComputePulseStats()", "// ---------------- 结果面板");
            var current = method.IndexOf("if (outcomes.Count > 0)", StringComparison.Ordinal);
            var ledger = method.IndexOf("var ledger = TodayCheckinStore.GetTodayStatus(account, stored);", StringComparison.Ordinal);
            var complete = method.IndexOf("if (ledger.IsComplete)", StringComparison.Ordinal);
            var history = method.IndexOf("var history = GetLatestTodayHistoryAccountState(account.Id);", StringComparison.Ordinal);
            var persisted = method.IndexOf("var persisted = CheckinDayStatus.ClassifyPersistedSummary(account.LastCheckinSummary);", StringComparison.Ordinal);
            Check(current >= 0 && current < ledger && ledger < complete && complete < history && history < persisted, "live outcomes -> atomic today ledger -> structured history -> old summary precedence");
            Has(method, "var todayLedger = _todayCheckins.LoadToday();", "pulse loads persisted today completion ledger");
            Has(method, "else if (ledger.HasFailure || ledger.HasProgress)", "ledger failures or partial progress remain unfinished");
            Has(method, "if (ledger.AllAlreadySigned)", "already-signed confirmation still counts in the already bucket");
            Has(method, "else if (history.Value.AllAlreadySigned)", "history fallback preserves already-signed bucket");
            HasNot(method, "summary.Contains(\"项已签到\"", "old narrow summary parsing removed");
            HasNot(method, "summary.Contains(\"项成功\"", "old narrow success parsing removed");
        });

        run("R68 today ledger summary: complete requires all required targets confirmed, failures stay unconfirmed, manual completion counts as already settled, and all-already is preserved", () =>
        {
            var store = Source("src/CheckinHub.Android/TodayCheckinStore.cs");
            var method = Between(store, "public static TodayAccountStatus GetTodayStatus(AccountRecord account, TodayAccountRecord? record, string? dateKey = null)", "private static List<(string Step, string Game, string Role)> BuildRequiredTargets");
            Has(method, "record.LocalDate != requestedDate", "other-day ledger never answers today's status");
            Has(method, "var manual = record.ManuallyCompletedAt.HasValue", "manual completion marker is read");
            Has(method, "record.Completed.TryGetValue(key, out var item) && !record.Unconfirmed.ContainsKey(key)", "confirmed items exclude explicit unconfirmed entries");
            Has(method, "var hasFailure = record.Unconfirmed.Count > 0;", "failures are carried even when not all required targets were reached");
            Has(method, "var complete = IsAccountCompleteToday(account, record, out _, out _);", "completion uses the same authoritative predicate as check-in skipping");
            Has(method, "complete && allAlready", "already bucket only for complete all-already or manual-only completion");
            Has(method, "hasFailure, confirmed.Count > 0", "failure and partial progress facts are exposed to the pulse");
        });

        run("R68 today's seven-day marker uses reconciled pulse state, not stale history; past days still come from history and future days stay empty", () =>
        {
            var days = Source("src/CheckinHub.Android/MainActivity.DaySigns.cs");
            var weekly = Between(days, "private IReadOnlyList<DaySignState> ComputeSevenDayStates()", "private static DaySignState EvaluateTodaySignState(PulseStats stats)");
            Has(weekly, "var todayState = EvaluateTodaySignState(ComputePulseStats());", "today cell reads the same reconciled pulse counts as the ring");
            Has(weekly, "? todayState", "today uses reconciled state");
            Has(weekly, "EvaluateArchivedLedgerDay(day, archivedLedger)", "earlier days prefer persisted confirmed ledger snapshots");
            Has(weekly, "?? EvaluateDayRuns(runsByDay.TryGetValue(day, out var runs) ? runs : null);", "older runs without ledger archive keep structured history evaluation");
            Has(weekly, "if (_history == null)\n            return states;", "history still required by existing weekly calendar contract");
            var todayEval = Between(days, "private static DaySignState EvaluateTodaySignState(PulseStats stats)", "private readonly record struct HistoryAccountDayState");
            Has(todayEval, "if (stats.Total <= 0)\n            return DaySignState.Empty;", "no accounts stays empty");
            Has(todayEval, "if (stats.Settled >= stats.Total)\n            return DaySignState.Complete;", "all accounts complete -> today complete even if history stale/missing");
            Has(todayEval, "return stats.Failed > 0 || stats.Settled > 0 ? DaySignState.Incomplete : DaySignState.Empty;", "failure or partial -> incomplete; untouched accounts -> empty/pending");
            Has(days, "private HistoryAccountDayState? GetLatestTodayHistoryAccountState(string accountId)", "structured history fallback only for accounts without ledger evidence");
            Has(days, "latest = new HistoryAccountDayState(false, false);", "stopped or failed history fallback never looks complete");
        });
    }
}
