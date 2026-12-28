using System.Text.Json;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.2：后台刷新显式开启、账号/角色范围、分账号健康与冷却、独立手动缓存、安全重签和平台/网络失败区分。</summary>
internal static class Round17RefreshSafetyTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected " + expected + ", got " + actual); }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }

    private static GameInfoSnapshot Info(string account, InfoState state, string error = "", bool withData = false) => new()
    {
        AccountId = account,
        Community = Community.MiHoYo,
        State = state,
        Error = error,
        Resources = withData || state == InfoState.Ok ? new List<ResourceStat> { new() { Label = "resin", Current = 10, Max = 200 } } : new List<ResourceStat>(),
        Events = state == InfoState.Partial && withData ? new List<ProgressStat> { new() { Label = "calendar" } } : new List<ProgressStat>(),
    };

    private static BattleRecordSnapshot Battle(string account, InfoState state, string error = "") => new()
    {
        AccountId = account,
        Community = Community.MiHoYo,
        State = state,
        Error = error,
        Modes = state is InfoState.Ok or InfoState.Partial ? new List<EndgameMode> { new() { Name = "abyss", HasData = true } } : new List<EndgameMode>(),
    };

    public static void Run(Action<string, Action> run)
    {
        run("R24 refresh classification: network timeout is not platform verification/rate limit or login expiry", () =>
        {
            Equal(RefreshFailureKind.Network, RefreshHealthLedger.ClassifyMessage("读取失败：socket refused by peer"), "socket");
            Equal(RefreshFailureKind.Network, RefreshHealthLedger.ClassifyMessage("请求超时，请稍后重试"), "timeout");
            Equal(RefreshFailureKind.Network, RefreshHealthLedger.ClassifyMessage("DNS host not found"), "dns");
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, RefreshHealthLedger.ClassifyMessage("平台要求完成安全验证（retcode 1034）"), "challenge");
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, RefreshHealthLedger.ClassifyMessage("操作频繁，触发频率限制 HTTP 429"), "rate limit");
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, RefreshHealthLedger.Classify(InfoState.VerificationRequired, "米游社仍要求人机验证"), "typed state");
            Equal(RefreshFailureKind.LoginExpired, RefreshHealthLedger.Classify(InfoState.AuthExpired, "登录状态已过期"), "auth typed");
            Equal(RefreshFailureKind.LoginExpired, RefreshHealthLedger.ClassifyMessage("缺少库街区 Token，请重新登录"), "login text");
            Equal(RefreshFailureKind.Network, RefreshHealthLedger.Classify(InfoState.Error, "读取超时"), "typed network error");
            Equal(RefreshFailureKind.Other, RefreshHealthLedger.Classify(InfoState.VerificationRequired, "该账号尚未开启实时便笺（retcode 10102）"), "feature disabled is not a challenge");
        });

        run("R24 refresh health: per-account success/failure, conservative cooldown, risk not masked by partial data", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.FromHours(8));
            var ledger = new RefreshHealthLedger();
            ledger.RecordInfo(new[]
            {
                Info("ok", InfoState.Ok),
                Info("verify", InfoState.VerificationRequired, "平台要求安全验证 retcode 1034"),
                Info("net", InfoState.Error, "读取超时：socket timeout"),
                Info("partial", InfoState.Partial, "米游社要求人机验证 retcode 10035", withData: true),
                Info("rate", InfoState.Error, "请求过于频繁，触发限流"),
            }, now);
            Check(ledger.TryGet("ok", out var a), "account kept"); Equal(now, a.LastInfoSuccessAt, "own info success"); Equal(RefreshFailureKind.None, a.LastFailureKind, "ok has no failure"); Check(!ledger.IsCoolingDown("ok", now), "ok no cooldown");
            Check(ledger.TryGet("verify", out var v), "verify kept"); Equal(now, v.LastFailureAt, "failure time recorded"); Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, v.LastFailureKind, "verify classified"); Equal("资源与活动", v.LastFailureStage, "stage recorded"); Equal(now.AddHours(6), v.CooldownUntil, "six hour local backoff"); Check(ledger.IsCoolingDown("verify", now.AddHours(5)), "still cooling"); Check(!ledger.IsCoolingDown("verify", now.AddHours(7)), "cooldown expires locally");
            Check(!ledger.IsCoolingDown("net", now.AddHours(1)), "network failure gets no platform cooldown"); Equal(RefreshFailureKind.Network, ledger.For("net").LastFailureKind, "network kept separate");
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, ledger.For("rate").LastFailureKind, "rate text classified platform");
            Check(ledger.TryGet("partial", out var p), "partial kept"); Equal(now, p.LastInfoSuccessAt, "partial can provide some usable data"); Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, p.LastFailureKind, "partial still records blocked note"); Check(ledger.IsCoolingDown("partial", now.AddMinutes(1)), "partial challenge still pauses account");
            var retryAt = now.AddMinutes(10);
            ledger.RecordInfo(new[] { Info("net", InfoState.Ok) }, retryAt);
            Equal(RefreshFailureKind.None, ledger.For("net").LastFailureKind, "successful retry clears own network failure"); Equal(retryAt, ledger.For("net").LastInfoSuccessAt, "success timestamp advances only for fetched account");
            Equal(now, ledger.For("ok").LastInfoSuccessAt, "other accounts untouched");
        });

        run("R24 independent caches and validation/checkin evidence: one success does not refresh or clear another stage", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.FromHours(8));
            var ledger = new RefreshHealthLedger();
            ledger.RecordInfo(new[] { Info("a", InfoState.Ok) }, now);
            ledger.RecordBattle(new[] { Battle("a", InfoState.Ok), Battle("b", InfoState.Ok) }, now.AddMinutes(5));
            Equal(now, ledger.For("a").LastInfoSuccessAt, "info success intact after battle refresh"); Equal(now.AddMinutes(5), ledger.For("a").LastBattleSuccessAt, "battle success independently timed"); Equal("战绩", ledger.For("a").LastSuccessStage, "latest overall action is battle");
            Check(ledger.For("b").LastInfoSuccessAt == null && ledger.For("b").LastBattleSuccessAt == now.AddMinutes(5), "battle-only cache does not imply info success");
            ledger.RecordValidation("a", true, false, null, now.AddMinutes(8));
            Equal(now, ledger.For("a").LastInfoSuccessAt, "validation does not wash info cache"); Equal(now.AddMinutes(5), ledger.For("a").LastBattleSuccessAt, "validation does not wash battle cache");
            ledger.RecordValidation("expired", false, true, "登录状态已过期，请重新登录", now);
            Equal(RefreshFailureKind.LoginExpired, ledger.For("expired").LastFailureKind, "expired typed"); Equal(now.AddHours(12), ledger.For("expired").CooldownUntil, "login expiry local backoff"); Check(ledger.IsCoolingDown("expired", now.AddHours(11)), "login cooldown active");
            ledger.RecordValidation("expired", true, false, null, now.AddHours(12));
            Equal(RefreshFailureKind.None, ledger.For("expired").LastFailureKind, "successful relogin validation clears own expiry"); Check(!ledger.IsCoolingDown("expired", now.AddHours(12)), "cooldown cleared by success");

            var directRisk = new CheckinOutcome { AccountId = "c", Success = false, RequiresVerification = true, Message = "未完成 · 需要安全验证（retcode 1034）" };
            var skipped = new CheckinOutcome { AccountId = "c", Success = false, UpstreamVerificationBlocked = true, Message = "未完成 · 未自动尝试：本账号前面的版块已触发安全验证" };
            var ok = new CheckinOutcome { AccountId = "c", Success = true, Message = "已签到" };
            ledger.RecordCheckin("c", new[] { ok, directRisk, skipped }, now);
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, ledger.For("c").LastFailureKind, "checkin risk persisted"); Equal("签到", ledger.For("c").LastFailureStage, "checkin stage"); Check(ledger.IsCoolingDown("c", now.AddHours(1)), "checkin risk enters cooldown"); Equal(now, ledger.For("c").LastSuccessAt, "partial success time preserved alongside failure");
            var netFail = new CheckinOutcome { AccountId = "d", Success = false, Message = "签到超时：网络连接中断" };
            ledger.RecordCheckin("d", new[] { netFail }, now);
            Equal(RefreshFailureKind.Network, ledger.For("d").LastFailureKind, "checkin network separate"); Check(!ledger.IsCoolingDown("d", now.AddHours(1)), "network no risk cooldown");
            ledger.RecordCheckin("c", new[] { ok }, now.AddHours(7));
            Equal(RefreshFailureKind.None, ledger.For("c").LastFailureKind, "confirmed manual retry later clears checkin risk"); Check(!ledger.IsCoolingDown("c", now.AddHours(7)), "manual success ends cooldown");
            Equal(false, new CheckinOutcome { Success = false, Message = "查询角色失败：普通错误" }.UpstreamVerificationBlocked, "direct failures not mislabeled upstream skipped");
            var json = JsonSerializer.Serialize(skipped); var back = JsonSerializer.Deserialize<CheckinOutcome>(json)!;
            Check(back.UpstreamVerificationBlocked && !back.RequiresVerification, "upstream flag round trips without changing direct pending semantics");
        });

        run("R24 ledger persistence: atomic file survives restart, removes with account, corrupt file falls back safely", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-r24-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new RefreshHealthStore(dir);
                var now = new DateTimeOffset(2026, 12, 26, 20, 0, 0, TimeSpan.FromHours(8));
                var ledger = store.Load(); Check(ledger.Accounts.Count == 0, "new store empty");
                ledger.RecordInfo(new[] { Info("acct-keep", InfoState.Error, "socket timeout"), Info("acct-risk", InfoState.VerificationRequired, "平台要求安全验证 retcode 1034") }, now);
                store.Save(ledger);
                var raw = File.ReadAllText(Path.Combine(dir, RefreshHealthStore.FileName));
                Check(raw.Contains("acct-keep", StringComparison.Ordinal) && raw.Contains("acct-risk", StringComparison.Ordinal), "ids persisted"); Check(!raw.Contains("cookie", StringComparison.OrdinalIgnoreCase) && !raw.Contains("token", StringComparison.OrdinalIgnoreCase) && !raw.Contains("authkey", StringComparison.OrdinalIgnoreCase), "only health metadata, no credential fields");
                var reopened = new RefreshHealthStore(dir).Load(); Equal(RefreshFailureKind.Network, reopened.For("acct-keep").LastFailureKind, "failure persisted"); Equal(now, reopened.For("acct-keep").LastFailureAt, "time persisted"); Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, reopened.For("acct-risk").LastFailureKind, "risk persisted"); Check(reopened.IsCoolingDown("acct-risk", now.AddHours(1)), "cooldown survives restart");
                reopened.Remove("acct-keep"); store.Save(reopened); Check(!store.Load().Accounts.ContainsKey("acct-keep"), "deleted account removed"); Check(store.Load().Accounts.ContainsKey("acct-risk"), "other records retained");
                File.WriteAllText(Path.Combine(dir, RefreshHealthStore.FileName), "{not-json"); Equal(0, store.Load().Accounts.Count, "corrupt ledger falls back empty without deleting account store");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        run("R24 scoped queries: only accounts with checked roles participate and providers receive just checked roles", () =>
        {
            var r1 = new RoleInfo { Game = "原神", GameKey = "hk4e_cn", Name = "A", Uid = "1", Selected = true };
            var r2 = new RoleInfo { Game = "星穹铁道", GameKey = "hkrpg_cn", Name = "B", Uid = "2", Selected = false };
            var r3 = new RoleInfo { Game = "原神", GameKey = "hk4e_cn", Name = "C", Uid = "3", Selected = true };
            var mi = new AccountRecord { Id = "mi", Community = Community.MiHoYo, Roles = new List<RoleInfo> { r1, r2 }, Secrets = new Dictionary<string, string> { ["cookie"] = "memory-only-placeholder" }, Meta = new Dictionary<string, string> { ["deviceId"] = "d" } };
            var none = new AccountRecord { Id = "none", Community = Community.MiHoYo, Roles = new List<RoleInfo> { new RoleInfo { Selected = false, Uid = "4" } } };
            var netease = new AccountRecord { Id = "ne", Community = Community.Netease, Roles = new List<RoleInfo> { new RoleInfo { Selected = true, Uid = "5" } } };
            var kuro = new AccountRecord { Id = "kuro", Community = Community.Kuro, Roles = new List<RoleInfo> { r3 } };
            var all = AccountRefreshScope.Select(new[] { mi, none, netease, kuro });
            Equal("mi,kuro", string.Join(",", all.Select(a => a.Id)), "checked accounts only; account-level Netease binding excluded from role-scoped automatic range");
            var scopedMi = all.Single(a => a.Id == "mi");
            Equal("1", string.Join(",", scopedMi.Roles.Select(r => r.Uid)), "unchecked role omitted from provider input"); Equal(0, scopedMi.Roles.Count(r => !r.Selected), "no unchecked roles remain"); Equal(2, mi.Roles.Count, "original selection list unchanged");
            Check(ReferenceEquals(mi.Secrets, scopedMi.Secrets) && ReferenceEquals(mi.Meta, scopedMi.Meta), "normal credential refresh/device metadata side effects still reach original account"); Check(ReferenceEquals(mi.Roles[0], scopedMi.Roles[0]), "same selected role object, no copied fake role");
            Equal("kuro", string.Join(",", AccountRefreshScope.Select(new[] { mi, kuro }, Community.Kuro).Select(a => a.Id)), "community page scope intersects selected roles");
            Equal(0, AccountRefreshScope.Select(new[] { none, netease }).Count, "nothing selected means no network target");
        });

        run("R24 Android wiring: refresh defaults closed, explicit reminder opt-in migrates safely, worker scopes and skips cooldown", () =>
        {
            var prefs = Source("src/CheckinHub.Android/Platform/ReminderPrefs.cs");
            Has(prefs, "GetBoolean(KeyBgRefreshEnabled, false)", "background default off"); Has(prefs, "GetBoolean(KeyStaminaReminderEnabled, false)", "stamina reminders default off"); Has(prefs, "GetBoolean(KeyActivityReminderEnabled, false)", "activity reminders default off"); Has(prefs, "AutoRefreshOnResume(Context c) => false;", "foreground auto refresh disabled at policy layer");
            Has(prefs, "EnableReminderWithBackground", "explicit user reminder action"); Has(prefs, "editor.PutBoolean(reminderKey, on);", "reminder value written"); Has(prefs, "editor.PutBoolean(KeyBgRefreshEnabled, true);", "background opened only from explicit enabling action"); Has(prefs, "MigrateDefaultsV32", "one-time upgrade migration"); Has(prefs, ".PutBoolean(KeyBgRefreshEnabled, false)", "migration closes old default"); Has(prefs, ".PutInt(KeyScheduledInterval, 0)", "old schedule marker reset as int");
            var scheduler = Source("src/CheckinHub.Android/Platform/StaminaReminderScheduler.cs"); Has(scheduler, "MigrateDefaultsV32(context);", "migration applied before scheduling"); Has(scheduler, "Reschedule(context);", "legacy periodic task cancelled even after marker reset");
            var worker = Source("src/CheckinHub.Android/Platform/StaminaReminderWorker.cs");
            Has(worker, "AccountRefreshScope.Select(profile.Accounts)", "worker selects checked accounts/roles before requests"); Has(worker, "ledger.IsCoolingDown(a.Id, now)", "worker skips account cooldown"); Has(worker, "service.QueryAllAsync(eligible, cts.Token)", "only eligible scoped accounts sent to provider"); HasNot(worker, "service.QueryAllAsync(profile.Accounts", "never asks provider for all accounts"); Has(worker, "ledger.RecordInfo(results, DateTimeOffset.Now)", "background records per-account health"); Has(worker, "store.Save(ledger)", "background health persisted");
            var stamina = Source("src/CheckinHub.Android/MainActivity.Stamina.cs");
            Has(stamina, "ReminderPrefs.EnableReminderWithBackground(this, ReminderPrefs.KeyStaminaReminderEnabled, staminaSwitch.IsOn)", "stamina toggle opt-in"); Has(stamina, "ReminderPrefs.EnableReminderWithBackground(this, ReminderPrefs.KeyActivityReminderEnabled, activitySwitch.IsOn)", "activity toggle opt-in"); HasNot(stamina, "resumeSwitch", "removed resume refresh UI"); HasNot(stamina, "AddSettingRow(group, \"回前台自动刷新\"", "removed foreground refresh row");
        });

        run("R24 Android wiring: no chained battle/all-info refreshes, startup visible scope only, typed display and no automatic captcha loops", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs"); var info = Source("src/CheckinHub.Android/MainActivity.Info.cs"); var battle = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs"); var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs"); var ui = Source("src/CheckinHub.Android/MainActivity.RefreshUi.cs");
            foreach (var name in new[] { "MaybeAutoRefreshInfo", "MaybeAutoRefreshGameRecords", "LoadBattleRecordsAsync" }) HasNot(info, name, "info refresh never calls/contains " + name);
            HasNot(battle, "MaybeAutoRefreshGameRecords", "no automatic battle refresh helper"); HasNot(battle, "LoadGameInfoAsync", "battle never triggers info refresh");
            HasNot(checkin, "LoadGameInfoAsync", "checkin end never forces resources refresh"); HasNot(checkin, "LoadBattleRecordsAsync", "checkin never triggers battle refresh"); HasNot(main, "MaybeAutoRefreshInfo", "lifecycle no auto refresh helper"); HasNot(main, "MaybeAutoRefreshGameRecords", "lifecycle no battle auto refresh helper");
            var resumeStart = main.IndexOf("protected override void OnResume()", StringComparison.Ordinal); var pauseStart = main.IndexOf("protected override void OnPause()", StringComparison.Ordinal); var resume = main.Substring(resumeStart, pauseStart - resumeStart);
            Has(resume, "OnAppForegroundForReminders();", "reminder bookkeeping retained"); HasNot(resume, "LoadGameInfo", "OnResume no info request"); HasNot(resume, "LoadBattle", "OnResume no battle request"); HasNot(resume, "Validate", "OnResume no account validation");
            var selectStart = main.IndexOf("private void SelectPage(", StringComparison.Ordinal); var select = main.Substring(selectStart, main.IndexOf("private void SetStatus(", StringComparison.Ordinal) - selectStart);
            HasNot(select, "LoadGameInfo", "page switch no info auto request"); HasNot(select, "LoadBattle", "page switch no battle auto request");
            Has(info, "AccountRefreshScope.Select(_profile.Accounts, communityScope)", "manual/scoped queries pass checked roles only"); Has(info, "if (_infoLoading)\n            return;", "reclick during loading ignored, not queued"); HasNot(info, "_infoRefreshQueued", "no queued second fetch"); Has(info, "communityScope: community, respectCooldown: true, onlyAccountIds: targets", "startup auto respects scope and cooldown"); Has(info, "now - health.LastInfoSuccessAt.Value >= InfoCacheWindow", "per-account info cache freshness"); Has(info, "!_infoSnapshots.Any(s => s.AccountId == a.Id)", "cold process without memory snapshots cannot suppress startup fetch forever"); Has(main, "await AutoRefreshVisibleInfoOnStartupAsync();", "startup uses visible-scope helper"); HasNot(main, "await ValidateAccountsAsync(pending, silent: true);", "no blanket validation of all pending accounts");
            var startupStart = main.IndexOf("private async Task OnStartupAsync()", StringComparison.Ordinal); var startup = main.Substring(startupStart, main.IndexOf("private bool IsAccountCompletedToday(", StringComparison.Ordinal) - startupStart);
            Has(startup, "var autoSigninOn = _profile.Settings.AutoCheckinOnStartup;", "auto check-in only when explicitly enabled"); Has(startup, "!_refreshHealth.IsCoolingDown(a.Id, now)", "startup due candidates skip cooldown"); Has(startup, ".Where(a => !IsAccountCompletedToday(a, snapshot))", "startup due candidates skip today completed"); Has(startup, "await RunCheckinAsync(dueCandidates, \"启动自动签到\", null);", "auto start directly runs check-in without a separate validation round"); HasNot(startup, "ValidateAccountsAsync", "startup never pre-validates login before signing in");
            Has(battle, "AccountRefreshScope.Select(_profile.Accounts)", "battle manual scope checked roles"); Has(battle, "ledger.RecordBattle(results, recordedAt)", "battle records independent success/failure"); Has(battle, "private async Task LoadBattleRecordsAsync(bool force = true, bool silent = false)", "battle loads only from manual calls"); Equal(3, battle.Split("LoadBattleRecordsAsync(force: true)", StringSplitOptions.None).Length - 1, "header refresh, per-snapshot retry and empty-state retry all invoke battle loader"); Has(battle, "retryAction: () => LoadBattleRecordsAsync(force: true)", "empty battle panel retry is not the generic resource refresh"); Has(battle, "retryAlreadyRunning: () => _battleLoading", "battle retry uses its own in-flight guard"); Has(info, "retryAction ??= () => LoadGameInfoAsync(force: true);", "resource/activity callers keep their resource refresh default"); Has(info, "if (alreadyRunning?.Invoke() ?? _infoLoading)", "custom retry guard is honored");
            foreach (var text in new[] { "网络失败：", "平台要求安全验证或触发频率限制", "请主动到官方 App 完成后，回来只手动重试一次", "自动刷新已暂停", "登录已失效，请重新登录" }) Has(ui, text, "typed user copy"); Has(Source("src/CheckinHub.Android/MainActivity.Accounts.cs"), "AccountRefreshHealthText(account.Id)", "per-account health is visible on account card");
            var adapter = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs"); Has(adapter, "AllowInteractiveNoteVerification { get; set; } = false;", "note verification interactive default off"); var gate = adapter.IndexOf("if (!AllowInteractiveNoteVerification)", StringComparison.Ordinal); var reuse = adapter.IndexOf("var key = $\"", gate, StringComparison.Ordinal); Check(gate > 0 && reuse > gate, "default-off returns immediately before cached challenge reuse or popup"); Has(adapter, "本应用不会自动弹出或循环尝试验证", "note challenge guidance is official App manual"); Has(Source("src/CheckinHub.Android/MainActivity.Shell.cs"), "AllowInteractiveNoteVerification = false", "Android explicitly disables interactive note verification"); Has(adapter, "UpstreamVerificationBlocked = !success && message.StartsWith", "upstream-skipped rows tagged separate");
        });

        run("R24 Android wiring: re-sign completed defaults to explicit skip, risk retries excluded, manual cooling attempt requires confirmation", () =>
        {
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            Has(checkin, "今天已完成，仍要重新签到？", "clear re-sign warning title"); Has(checkin, "默认跳过已完成账号和重复写请求", "default skip explained"); Has(checkin, "SetNegativeButton(remaining.Count > 0 ? $\"跳过已完成，只签其余 {remaining.Count} 个\" : \"跳过，不重新签到\"", "negative/default is skip"); Has(checkin, "SetPositiveButton(\"仍要重新签到已完成项\"", "override requires explicit choice"); Has(checkin, "allowCompletedResign: true", "override is one explicit call, never automatic"); Has(checkin, "IsAccountCompletedToday(a)", "guard uses confirmed completion only"); Has(checkin, "scope == \"启动自动签到\"", "automatic scope has hard filter"); Has(checkin, "PromptCooldownManualRetry(cooling[0])", "manual cooling retry prompt"); Has(checkin, "已到官方 App 处理，重试一次", "official App completed then one manual attempt"); Has(checkin, "allowCoolingRetry: true", "bypass only explicit manual confirmation"); Has(checkin, "o.RequiresVerification || o.UpstreamVerificationBlocked", "risk rows excluded from retry ids"); Has(checkin, "!_refreshHealth.IsCoolingDown(id, DateTimeOffset.Now)", "cooling accounts excluded from ordinary retry"); Has(checkin, "if (hasRetryableFailures)", "no retry button for risk-only results"); HasNot(checkin, "重试失败项", "old retry-all label removed");
        });
    }
}
