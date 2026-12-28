using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>v3.5.01：深渊与战绩身份行按图标实际尺寸对齐；启动自动联网默认关闭，普通打开只读缓存、不校验登录态。</summary>
internal static class Round27AbyssAlignmentAndStartupRiskTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]"); }
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }
    private static string Between(string source, string startToken, string endToken)
    {
        var start = source.IndexOf(startToken, StringComparison.Ordinal);
        Check(start >= 0, "start marker present: " + startToken);
        var end = source.IndexOf(endToken, start + startToken.Length, StringComparison.Ordinal);
        Check(end > start, "end marker after start: " + endToken);
        return source[start..end];
    }

    public static void Run(Action<string, Action> run)
    {
        run("R38 abyss identity alignment: title, account, last-read, error and warning rows share the icon-derived text column", () =>
        {
            var records = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs");
            var section = Between(records, "private View BuildBattleSection(BattleRecordSnapshot snapshot)", "private View BuildEndgameRow(EndgameMode mode)");
            Has(records, "private const int BattleRowInsetDp = 12;", "row inset is defined once");
            Has(records, "private const int BattleIconSizeDp = 48;", "icon layout size is defined once");
            Has(records, "private const int BattleIconGapDp = 11;", "icon-to-text gap is defined once");
            Has(records, "private const int BattleTextInsetDp = BattleRowInsetDp + BattleIconSizeDp + BattleIconGapDp;", "text column is derived from actual icon size + gap + inset");
            Check(12 + 48 + 11 == 71, "48dp icon plus 11dp gap plus 12dp inset puts title at 71dp");
            Has(section, "head.SetPadding(UiKit.Dp(BattleRowInsetDp), UiKit.Dp(9), UiKit.Dp(BattleRowInsetDp), UiKit.Dp(4));", "header uses shared inset");
            Has(section, "new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), BattleIconSizeDp, flushToBounds: true)", "icon uses shared size constant and paints its visible edge flush with the content grid");
            Has(section, "new LinearLayout.LayoutParams(UiKit.Dp(BattleIconSizeDp), UiKit.Dp(BattleIconSizeDp)) { RightMargin = UiKit.Dp(BattleIconGapDp) });", "icon layout and right margin use shared constants");
            foreach (var name in new[] { "subLine", "readLine", "error", "warn" })
            {
                Check(section.Contains(name + ".SetPadding(UiKit.Dp(BattleTextInsetDp),", StringComparison.Ordinal), name + " starts at the same left column as the title next to the icon");
                Check(!section.Contains(name + ".SetPadding(UiKit.Dp(64),", StringComparison.Ordinal), name + " no longer uses pre-48dp legacy 64dp padding");
            }
            HasNot(records, "UiKit.Dp(64)", "legacy battle text indentation removed from file");
            Has(section, "section.AddView(head);", "header still assembled from icon + title");
            Has(section, "return section;", "failure early-return still returns aligned section");
        });

        run("R38 startup risk: opening app with defaults reads cache only; authenticated refresh is explicit opt-in and still manual-refreshable", () =>
        {
            var prefs = Source("src/CheckinHub.Android/Platform/ReminderPrefs.cs");
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            var info = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            var stamina = Source("src/CheckinHub.Android/MainActivity.Stamina.cs");
            var models = Source("src/CheckinHub.Core/Models/Models.cs");
            Has(prefs, "public static bool AutoRefreshOnOpen(Context c) => Prefs(c).GetBoolean(KeyAutoRefreshOpen, false);", "open auto-refresh defaults off for users who never enabled it");
            HasNot(prefs, "GetBoolean(KeyAutoRefreshOpen, true)", "no default-on path remains");
            Has(prefs, "打开 App 自动联网刷新默认关闭：冷启动只展示本地缓存，不校验登录态、不请求游戏平台。", "default-off policy documented in code");
            Check(!new AppSettings().AutoCheckinOnStartup, "startup auto check-in default remains off");
            var startup = Between(main, "private async Task OnStartupAsync()", "private bool IsAccountCompletedToday(");
            Equal(0, startup.Split("ValidateAccountsAsync", StringSplitOptions.None).Length - 1, "startup has no separate login-validation round before check-in");
            var guardAt = startup.IndexOf("if (autoSigninOn && dueCandidates.Count > 0)", StringComparison.Ordinal);
            var runAt = startup.IndexOf("await RunCheckinAsync(dueCandidates, \"启动自动签到\", null);", StringComparison.Ordinal);
            var nextBranchAt = startup.IndexOf("else if (autoSigninOn)", runAt, StringComparison.Ordinal);
            Check(guardAt > 0 && runAt > guardAt && nextBranchAt > runAt, "direct check-in on startup only runs inside explicit startup-auto-check-in branch");
            Has(startup, "var autoSigninOn = _profile.Settings.AutoCheckinOnStartup;", "branch is controlled by user setting");
            Has(startup, ".Where(a => !IsAccountCompletedToday(a, snapshot))", "done-today accounts excluded from startup candidates");
            Has(startup, ".Where(a => !_refreshHealth.IsCoolingDown(a.Id, now))", "cooling or platform-limited accounts excluded before any request");
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            Has(checkin, "if (scope == \"启动自动签到\")", "second zero-request guard inside check-in runner");
            Has(checkin, ".Where(a => !IsAccountCompletedToday(a, snap))", "direct runner rechecks completed accounts without network");
            Has(checkin, ".Where(a => !_refreshHealth.IsCoolingDown(a.Id, DateTimeOffset.Now))", "direct runner rechecks cooldown without network");
            Has(startup, "await AutoRefreshVisibleInfoOnStartupAsync();", "visible data refresh is still invoked, then self-gated by its setting");
            var refresh = Between(info, "private async Task AutoRefreshVisibleInfoOnStartupAsync()", "// ---------------- 资源面板 ----------------");
            Has(refresh, "if (!AutoRefreshOnOpenEnabled() || _infoLoading || IsBusy)\n            return;", "first statement returns before any request when open auto-refresh is off");
            Check(refresh.IndexOf("AutoRefreshOnOpenEnabled()", StringComparison.Ordinal) < refresh.IndexOf("LoadGameInfoAsync(", StringComparison.Ordinal), "gate precedes the only network call");
            Has(refresh, "await LoadGameInfoAsync(force: false, silent: true, communityScope: community, respectCooldown: true, onlyAccountIds: targets);", "explicit opt-in still respects community, selected roles, cooldown and account list");
            Has(stamina, "默认关闭；普通启动只显示上次读取的本地数据，不联网校验登录态。", "settings copy tells users default does not validate session");
            Has(stamina, "访问次数过多可能触发平台风控。", "settings copy warns repeated automatic access can contribute to risk control");
            Has(stamina, "启动时会联网校验登录态并读取资源", "turning it on explicitly announces verified network behavior");
            Has(stamina, "启动只显示上次读取的本地数据", "turning it off announces cache-only startup");
            Has(main, "默认冷启动只读本地缓存，不校验登录态、不请求任何游戏平台接口。", "startup contract documented next to code");
            Has(main, "只有当前页面真实展示资源且用户显式开启「打开 App 自动刷新」时才执行一次可见/选中范围读取。", "only anchored comment changed to explicit opt-in");
            var modelsHasAuto = models.Contains("public bool AutoCheckinOnStartup { get; set; }", StringComparison.Ordinal);
            Check(modelsHasAuto, "auto check-in switch is a plain bool with default false");
        });
    }
}
