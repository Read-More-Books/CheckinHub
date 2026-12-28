using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v3.6.01：自动检查更新首次开启永久不到期的缺陷；深渊战绩头像可见边缘的光学对齐。</summary>
internal static class Round29UpdateScheduleAndBattleIconTests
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
        run("R40 update schedule: never checked is immediately due once explicitly enabled; success cache, rate limit and failure backoff throttle only automatic checks", () =>
        {
            const long now = 1_800_000_000L;
            const long hour = 3600L;
            Equal(12, UpdateSchedule.SuccessSkipHours, "successful checks skip automatic repeats for 12 hours");
            Check(UpdateSchedule.IsDue(now, 0, 0, 0, 0), "newly enabled auto update with no success/attempt timestamps must be due; both-zero must not mean never");
            Check(UpdateSchedule.IsDue(now, 0, now - 30 * 3600, 0, 0), "a stale attempt without success does not block a due check");
            Check(!UpdateSchedule.IsDue(now, now - 11 * hour - 3599, 0, 0, 0), "11h59m59s after a successful check stays cached");
            Check(UpdateSchedule.IsDue(now, now - 12 * hour, 0, 0, 0), "exactly 12 hours after success is due again");
            Check(UpdateSchedule.IsDue(now, now - 13 * hour, 0, 0, 0), "installed newer version with old persisted success is still checked when due");
            Check(!UpdateSchedule.IsDue(now, 0, now - 100, now + 61, 1), "persisted server rate-limit window blocks automatic retry");
            Check(UpdateSchedule.IsDue(now, 0, now - 100, now - 1, 0), "expired rate-limit window no longer blocks");
            Equal(TimeSpan.FromHours(6), UpdateSchedule.FailureBackoff(1), "first failure backs off 6h");
            Equal(TimeSpan.FromHours(12), UpdateSchedule.FailureBackoff(2), "second failure backs off 12h");
            Equal(TimeSpan.FromHours(24), UpdateSchedule.FailureBackoff(3), "third and later failures back off 24h");
            Check(!UpdateSchedule.IsDue(now, 0, now - 6 * hour + 1, 0, 1), "first failure stays in backoff just before 6h");
            Check(UpdateSchedule.IsDue(now, 0, now - 6 * hour, 0, 1), "first failure retries at 6h");
            Check(!UpdateSchedule.IsDue(now, 0, now - 12 * hour + 1, 0, 2), "second failure waits 12h");
            Check(UpdateSchedule.IsDue(now, 0, now - 12 * hour, 0, 2), "second failure retries at 12h");
            Check(!UpdateSchedule.IsDue(now, 0, now - 24 * hour + 1, 0, 9), "later failures wait 24h");
            Check(UpdateSchedule.IsDue(now, 0, now - 24 * hour, 0, 9), "later failures eventually retry once per day");
            Check(UpdateSchedule.IsDue(now, now + 7200, now + 7200, 0, 3), "future success/attempt markers from clock rollback never freeze auto updates");
            Check(UpdateSchedule.IsDue(now, now - 24 * hour, now + 7200, 0, 3), "a future attempt alone is discarded while old success stays expired");
        });

        run("R40 auto update wiring: opt-in checks immediately and startup/resume use the scheduler; manual stays exempt; no never-checked trap or hidden first-run write", () =>
        {
            var update = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(update, "return UpdateSchedule.IsDue(now,\n                _prefs.GetLong(PrefUpdateLastSuccess, 0),", "Android asks Core scheduler with persisted timestamps");
            Has(update, "_prefs.GetLong(PrefUpdateRateLimitUntil, 0),\n                _prefs.GetInt(PrefUpdateFailCount, 0));", "scheduler receives rate limit and failure count");
            HasNot(update, "lastSuccess <= 0 && lastAttempt <= 0", "first-run both-zero early return removed");
            var check = Between(update, "private async Task CheckForUpdatesAsync(bool manual)", "private bool IsAutoUpdateCheckDue()");
            Check(check.Contains("if (!manual && !IsAutoUpdateCheckDue())\n            return;", StringComparison.Ordinal), "only automatic mode is throttled before network");
            Check(check.IndexOf("IsAutoUpdateCheckDue()", StringComparison.Ordinal) < check.IndexOf("AutoUpdater.CheckAsync", StringComparison.Ordinal), "throttle check precedes the only update network call");
            Has(update, "RecordUpdateSuccess();", "a successful check still records its timestamp");
            Has(update, "RecordUpdateFailure(result);", "a failed check records backoff/rate-limit timestamp");
            var toggle = Between(pages, "updateSwitch.Toggled += (_, _) =>", "AddSettingRow(updateGroup, \"自动检查更新\"");
            Check(toggle.IndexOf("_autoUpdateEnabled = updateSwitch.IsOn;", StringComparison.Ordinal) < toggle.IndexOf("_ = CheckForUpdatesAsync(manual: false);", StringComparison.Ordinal), "enable path checks immediately after assigning the user's choice");
            Has(toggle, "PersistPrefs();", "choice is persisted before the immediate check");
            Has(toggle, "if (_autoUpdateEnabled)\n                _ = CheckForUpdatesAsync(manual: false);", "only enabling triggers immediate check; disabling does not");
            Has(pages, "AddSettingRow(updateGroup, \"自动检查更新\", \"启动或回到前台时检查；开启后立即检查一次。\", updateSwitch);", "UI explains startup/foreground checks and immediate opt-in check");
            Has(main, "if (_autoUpdateEnabled)\n            _ = CheckForUpdatesAsync(manual: false);", "startup/resume still only auto check when user opted in");
            Has(main, "_autoUpdateEnabled = _prefs.GetBoolean(\"auto_update\", false);", "default remains off; enabling is explicit user authorization");
            Has(update, "// 手动检查永远放行；冷却与退避只约束启动/回前台的自动检查。", "manual checks remain unconditional");
        });

        run("R40 battle avatar optical alignment: flush full-bounds paint removes the 2.25dp transparent inset and text remains on the 71dp icon-derived column", () =>
        {
            var ui = Source("src/CheckinHub.Android/Ui/Ui.cs");
            var icon = Between(ui, "public sealed class GameIconView : View", "public sealed class EmptyArtView : View");
            Has(icon, "private readonly bool _flushToBounds;", "view remembers opt-in flush mode");
            Has(icon, "bool flushToBounds = false", "other existing icon usages keep the legacy inset by default");
            Has(icon, "_flushToBounds = flushToBounds;", "constructor wires flush mode");
            Has(icon, "float inset = _flushToBounds ? 0f : s * 3f / 64f;", "flush mode uses zero bitmap inset; default still reserves 3/64 for transparent padding");
            Has(icon, "float left = (Width - s) / 2f;", "view remains square-centered");
            Has(icon, "var borderRect = new RectF(rect);\n            borderRect.Inset(border.StrokeWidth / 2f, border.StrokeWidth / 2f);", "full-bounds border is inset half stroke so neither side is clipped");
            Check(Math.Abs(48f * 3f / 64f - 2.25f) < 0.0001f, "legacy 48dp avatar visibly starts 2.25dp to the right of its viewport");
            Check(Math.Abs(48f * 15f / 64f - 11.25f) < 0.0001f, "flush avatar keeps the same proportional corner radius at full 48dp");
            var records = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs");
            var section = Between(records, "private View BuildBattleSection(BattleRecordSnapshot snapshot)", "private View BuildEndgameRow(EndgameMode mode)");
            Has(section, "new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), BattleIconSizeDp, flushToBounds: true)", "battle identity avatar paints its visible edge at the parent's left inset");
            Has(records, "private const int BattleTextInsetDp = BattleRowInsetDp + BattleIconSizeDp + BattleIconGapDp;", "text column still derives from the same 48dp + 11dp geometry");
            foreach (var name in new[] { "subLine", "readLine", "error", "warn" })
                Check(section.Contains(name + ".SetPadding(UiKit.Dp(BattleTextInsetDp),", StringComparison.Ordinal), name + " still shares the title text column");
            Has(section, "head.SetPadding(UiKit.Dp(BattleRowInsetDp), UiKit.Dp(9), UiKit.Dp(BattleRowInsetDp), UiKit.Dp(4));", "icon viewport left == content grid 12dp once flush");
            Has(section, "RightMargin = UiKit.Dp(BattleIconGapDp)", "flush icon keeps its 11dp gap to title");
        });
    }
}
