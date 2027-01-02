using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.15 用户反馈回归：持久折叠、确认后跳转、吴 Wa 临时 341、跨日台账、终末地签到活动、活动筛选排版。</summary>
internal static class Round80FeedbackTests
{
    private static string Source(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root() { var r = AppContext.BaseDirectory; for (var i = 0; i < 12 && !Directory.Exists(Path.Combine(r, "src", "CheckinHub.Android")); i++) r = Path.GetDirectoryName(r) ?? r; return r; }
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Has(string text, string token, string what) => Check(text.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");

    public static void Run(Action<string, Action> run)
    {
        run("R80 fold choices persist and all recent-gold variants have whole-header toggles", () =>
        {
            var prefs = Source("src/CheckinHub.Android/MainActivity.GachaPreferences.cs");
            foreach (var name in new[] { "expanded_records", "collapsed_categories", "collapsed_recent", "hsr_expanded_types", "hsr_collapsed_types" })
                Has(prefs, "\"" + name + "\"", "persisted fold set " + name);
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "_gachaCollapsedRecent = new(StringComparer.Ordinal)", "recent-panel collapse memory");
            Has(gacha, "head.Clickable = true; head.Focusable = true;", "whole global recent-gold header receives touch");
            Has(gacha, "poolgold|{gameKey}|{pool.PoolType}|{pool.Label}", "per-pool recent fold key");
            Has(gacha, "if (!recentCollapsed)", "collapsed pool recent rows stay hidden");
            Has(gacha, "PersistGachaUiSet(\"collapsed_recent\", _gachaCollapsedRecent);", "recent fold persists");
            var hsr = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            Has(hsr, "briefFoldKey = \"hsr|brief\"", "HSR recent five-stars fold");
            Check(!hsr.Contains("_hsrStatsCollapsedTypes.Clear();", StringComparison.Ordinal), "fetch must not discard user's collapsed HSR pools");
            Has(hsr, "PersistGachaUiSet(\"hsr_collapsed_types\", _hsrStatsCollapsedTypes);", "HSR pool fold persists");
        });

        run("R80 gacha read success waits for confirmation before analysis; HSR saved total feeds game tile", () =>
        {
            var confirm = Source("src/CheckinHub.Android/MainActivity.GachaConfirmation.cs");
            Has(confirm, ".SetNegativeButton(\"稍后再看\"", "user may dismiss the result confirmation");
            Has(confirm, ".SetPositiveButton(\"确认并查看分析\"", "positive confirmation enters analysis");
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "ShowGachaReadResultConfirmation(gameKey, result.Message, result.AddedCount, () =>", "direct read shows confirmation");
            Has(gacha, "GachaDisplaySavedPulls", "tile uses saved HSR official total");
            Has(gacha, "Math.Max(saved, _hsrStatsSnapshot.OfficialTotalPulls)", "HSR official pull count is not shadowed by empty full-record store");
            var hsr = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            Has(hsr, "ShowGachaReadResultConfirmation(\"hsr\"", "HSR stats read shows confirmation");
        });

        run("R80 Arknights multiple rate-up artwork has equal 104dp frames and matching title/tag sizes", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "TryGachaOfficialArt(gameKey, upName, upId, 104, GachaKindIcon(kind), tone)", "extra UP art matches hero size");
            Has(gacha, "new LinearLayout.LayoutParams(UiKit.Dp(104), UiKit.Dp(104))", "extra UP frame matches hero");
            Has(gacha, "string.IsNullOrWhiteSpace(upName) ? \"本期\" : upName, 13.2f", "extra UP name matches hero");
            Has(gacha, "\"本期 UP\", 10.2f", "extra UP tag matches hero");
        });

        run("R80 WuWa code 341 is transient, retried before classification, with friendly final copy", () =>
        {
            var client = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            Has(client, "code == 341 || string.Equals(message.Trim(), \"341\", StringComparison.Ordinal)", "341 recognized as transient");
            Has(client, "busyRetries.GetValueOrDefault(target.PoolType) < 2", "bounded retry count");
            Has(client, "i--;\n                    continue;", "retries same pool instead of skipping it");
            Has(client, "var expired = !rateLimited && !transientBusy", "341 never misdiagnosed as expired authorization");
            Has(client, "官方记录接口暂时繁忙，已自动重试仍未恢复", "friendly non-numeric final message");
            var ui = Source("src/CheckinHub.Android/MainActivity.WuwaCloud.cs");
            Has(ui, "new GameIconView(owner, \"wuwa\", 30)", "header game icon explicitly visible");
            Has(ui, "new AuroraButton(owner, \"关闭\", Resource.Drawable.ic_close, ButtonKind.Secondary, small: true)", "close icon uses visible secondary style");
        });

        run("R80 persisted daily ledger archives yesterday evidence and wins over stale history", () =>
        {
            var store = Source("src/CheckinHub.Android/TodayCheckinStore.cs");
            Has(store, "Dictionary<string, TodayAccountRecord> History", "recent daily snapshots persisted");
            Has(store, "ArchiveCurrentDay(document, today);", "every saved day archived before midnight rollover");
            Has(store, "document.History[ArchiveKey(pair.Key, record.LocalDate)] = CloneArchived(record);", "old date archived before prune");
            Has(store, "clone.ActiveRun = null;", "stale run lease never carried into evidence");
            var days = Source("src/CheckinHub.Android/MainActivity.DaySigns.cs");
            Has(days, "_todayCheckins.LoadRecentDays()", "week strip reads persisted day snapshots");
            Has(days, "EvaluateArchivedLedgerDay(day, archivedLedger)", "archived ledger preferred for past weekday");
            Has(days, "TodayCheckinStore.GetTodayStatus(account, record, key)", "requested date honored");
        });

        run("R80 Endfield announced sign-in activity is visible only in its official window", () =>
        {
            Check(EndfieldAnnouncementEventCatalog.ActiveAt(1798689600L).Any(e => e.Id == "pale-signin-20261231"), "activity visible at start");
            Check(EndfieldAnnouncementEventCatalog.ActiveAt(1799180000L).Any(e => e.Title.Contains("苍白异动")), "activity visible during window");
            Check(!EndfieldAnnouncementEventCatalog.ActiveAt(1799272801L).Any(), "activity hidden after conservative end");
            var adapter = Source("src/CheckinHub.Core/Adapters/SklandAdapter.cs");
            Has(adapter, "EndfieldAnnouncementEventCatalog.ActiveAt(eventReference)", "adapter merges announced sign-in activity");
            Has(Source("src/CheckinHub.Core/Services/EndfieldAnnouncementEventCatalog.cs"), "进度以游戏内为准", "copy does not fabricate completion");
            var fmt = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            Has(fmt, "var filterRow = new FlowLayout(this);", "activity filters wrap instead of cramped horizontal scroll");
            Has(fmt, "12.5f, active ? Palette.OnAccent : Palette.Text2", "larger high-contrast filter labels");
        });
    }
}
