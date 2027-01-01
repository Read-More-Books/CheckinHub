using System.Net;
using System.Net.Sockets;
using System.Text;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.5：米游社账号密码登录、风控提示知道了/今日已手动签到、未刷新数据展示上次读取与阈值、鸣潮 403 分类与中断恢复。</summary>
internal static class Round26LoginFreshnessRiskTests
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

    public static void Run(Action<string, Action> run)
    {
        run("R37 MiHoYo password login: official web passport endpoint, RSA account+password, login DS salt and aigis retry wired", () =>
        {
            var adapter = new MiHoYoAdapter(() => "device-test");
            Check(adapter is IPasswordLoginAdapter, "MiHoYo adapter exposes official account/password capability");
            var passwordCap = (IPasswordLoginAdapter)adapter;
            Check(passwordCap.SupportsPasswordLogin, "password login advertised");
            var src = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs");
            Has(src, "IPasswordLoginAdapter", "interface implemented");
            Has(src, "/account/ma-cn-passport/web/loginByPassword", "documented official web password endpoint");
            Has(src, "account = RsaEncrypt(loginName)", "account RSA encrypted");
            Has(src, "password = RsaEncrypt(secret)", "password RSA encrypted");
            Has(src, "PasswordLoginSalt = \"LyD1rXqMv2GJhnwdvCBjFOKGiKuLY3aO\"", "login-specific DS salt");
            Has(src, "[\"x-rpc-client_type\"] = \"4\"", "web client type");
            Has(src, "[\"x-rpc-source\"] = \"v2.webLogin\"", "official web login source header");
            Has(src, "host + \"/account/ma-cn-passport/web/loginByPassword\"", "real request wired through host failover");
            Has(src, "response.Header(\"x-rpc-aigis\")", "reads risk challenge header");
            Has(src, "PostWebPasswordAsync(body, aigis, cancellationToken)", "retries once with aigis ticket");
            Has(src, "cookie_token_v2", "v2 cookie token handled");
            Has(src, "ltoken_v2", "v2 ltoken handled");
            var passwordMethod = src.IndexOf("public async Task<AccountRecord> LoginByPasswordAsync", StringComparison.Ordinal);
            var after = src.IndexOf("private Task<ApiResponse> PostWebPasswordAsync", passwordMethod, StringComparison.Ordinal);
            Check(passwordMethod > 0 && after > passwordMethod, "password login implementation present");
            var method = src[passwordMethod..after];
            HasNot(method, "Log(", "password never logged");
            HasNot(method, "Secrets =", "password method itself does not store the raw password in secrets");
            HasNot(src, "[\"password\"] =", "password never saved into account secrets");
        });

        run("R37 MiHoYo password login UI: menu entry, masked password input, no persistence, and cancel cancels request", () =>
        {
            var dialogs = Source("src/CheckinHub.Android/MainActivity.Dialogs.cs");
            var ui = Source("src/CheckinHub.Android/MainActivity.PasswordLogin.cs");
            Has(dialogs, "adapter is IPasswordLoginAdapter passwordAdapter && passwordAdapter.SupportsPasswordLogin", "menu only for capable adapters");
            Has(dialogs, "AddMethod(Resource.Drawable.ic_key, \"账号密码登录\"", "account/password method shown");
            Has(dialogs, "ShowPasswordLoginDialog(community, target)", "menu invokes dedicated dialog");
            Has(ui, "InputTypes.TextVariationPassword", "password input masked");
            Has(ui, "await adapter.LoginByPasswordAsync(accountName, password, cts.Token)", "real login call wired");
            Has(ui, "passwordInput.Text = string.Empty;", "password cleared from view after failure");
            Has(ui, "cts.Cancel();", "closing dialog cancels in-flight login");
            Has(ui, "SaveNewAccountAsync(account, target)", "successful login saves returned account and honors relogin target");
            HasNot(ui, "PutString", "password not written to preferences");
            HasNot(ui, "passwordInput.Text = password", "password never echoed into status or controls");
        });

        run("R37 risk alert: 知道了 hides only the current prompt; new failure reappears, cooldown stays, and manual-done today suppresses only today", () =>
        {
            // 取本机当地 23:50，保证 +5 分钟仍属当天、+20 分钟跨过当地零点且仍在 6 小时保守冷却内，可独立验证「今日」抑制到期。
            var localNearMidnight = DateTime.Today.AddHours(23).AddMinutes(50);
            var now = new DateTimeOffset(localNearMidnight, TimeZoneInfo.Local.GetUtcOffset(localNearMidnight));
            var ledger = new RefreshHealthLedger();
            ledger.RecordInfo(new[] { new GameInfoSnapshot { AccountId = "risk", Community = Community.MiHoYo, State = InfoState.VerificationRequired, Error = "米游社触发安全验证 retcode 1034" } }, now);
            Equal(1, ledger.ActivePlatformAlerts(now).Count, "risk alert active");
            Check(ledger.DismissAlert("risk", now.AddMinutes(1)), "dismiss acknowledged");
            Equal(0, ledger.ActivePlatformAlerts(now.AddMinutes(1)).Count, "ack hides banner");
            Check(ledger.IsCoolingDown("risk", now.AddMinutes(1)), "ack keeps auto pause");
            ledger.RecordInfo(new[] { new GameInfoSnapshot { AccountId = "risk", Community = Community.MiHoYo, State = InfoState.VerificationRequired, Error = "米游社触发安全验证 retcode 1034" } }, now.AddMinutes(2));
            Equal(1, ledger.ActivePlatformAlerts(now.AddMinutes(2)).Count, "new failure after ack shows again");
            Check(ledger.MarkManualResolvedToday("risk", now.AddMinutes(3)), "manual done recorded");
            Equal(0, ledger.ActivePlatformAlerts(now.AddMinutes(3)).Count, "manual done today suppresses prompt");
            Check(ledger.IsCoolingDown("risk", now.AddMinutes(3)), "manual done does not clear platform cooldown");
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, ledger.For("risk").LastFailureKind, "manual done never fakes server success");
            ledger.RecordInfo(new[] { new GameInfoSnapshot { AccountId = "risk", Community = Community.MiHoYo, State = InfoState.VerificationRequired, Error = "米游社触发安全验证 retcode 1034" } }, now.AddMinutes(4));
            Equal(1, ledger.ActivePlatformAlerts(now.AddMinutes(4)).Count, "new failure after manual resolution is shown");
            Check(ledger.MarkManualResolvedToday("risk", now.AddMinutes(5)), "manual done re-recorded");
            Equal(0, ledger.ActivePlatformAlerts(now.AddMinutes(5)).Count, "suppressed again for today");
            var nextDay = now.AddMinutes(20);
            Check(RefreshHealthLedger.LocalDateKey(nextDay) != RefreshHealthLedger.LocalDateKey(now.AddMinutes(5)), "test crosses local midnight");
            Check(ledger.IsCoolingDown("risk", nextDay), "cooldown still active on next local date for this test");
            Equal(1, ledger.ActivePlatformAlerts(nextDay).Count, "manual suppression expires with local date");
            ledger.RecordCheckin("risk", new[] { new CheckinOutcome { AccountId = "risk", Community = Community.MiHoYo, Success = true, Message = "签到成功" } }, nextDay.AddMinutes(1));
            Equal(0, ledger.ActivePlatformAlerts(nextDay.AddMinutes(1)).Count, "real success still clears risk and cooldown");
            Check(!ledger.IsCoolingDown("risk", nextDay.AddMinutes(1)), "real success clears cooldown");
        });

        run("R37 risk UI and today store: 知道了 button, manual-done action, no request sent, manual mark is not server confirmation", () =>
        {
            var risk = Source("src/CheckinHub.Android/MainActivity.RiskAlert.cs");
            Has(risk, "var dismiss = UiKit.Text(this, \"知道了\"", "dismiss pill added to persistent risk bar");
            Has(risk, "dismiss.Click += (_, _) => DismissRiskAlerts();", "dismiss hides the bar without retry");
            Has(risk, "foreach (var pair in active) ledger.DismissAlert(pair.Account.Id, now);", "ack persisted through ledger");
            Has(risk, "SetStatus(\"已收起风控提示；自动任务仍保持暂停，不会自动重试\");", "dismiss keeps auto pause and sends nothing");
            Has(risk, ".SetNeutralButton(\"今天已手动签到\", (_, _) => MarkAccountManuallyCompletedToday(account))", "already-manually-signed option in guide");
            Has(risk, "_todayCheckins.MarkManuallyCompletedToday(account)", "manual completion recorded for today");
            Has(risk, "ledger.MarkManualResolvedToday(account.Id, now)", "risk prompt suppressed for today");
            Has(risk, "SetNegativeButton(\"知道了\"", "guide also offers 知道了");
            Has(risk, "重新登录不会自动解除风控", "guide explains relogin does not clear platform risk");
            var today = Source("src/CheckinHub.Android/TodayCheckinStore.cs");
            Has(today, "public DateTimeOffset? ManuallyCompletedAt { get; set; }", "manual timestamp stored separately");
            Has(today, "public bool MarkManuallyCompletedToday(AccountRecord account)", "manual completion api exists");
            Has(today, "LocalDateKey(record.ManuallyCompletedAt) == record.LocalDate", "manual completion applies only to its local date");
            var start = today.IndexOf("public bool MarkManuallyCompletedToday", StringComparison.Ordinal);
            var end = today.IndexOf("public static bool IsAccountCompleteToday", start, StringComparison.Ordinal);
            Check(start > 0 && end > start, "manual method located");
            var manualMethod = today[start..end];
            HasNot(manualMethod, "Completed[", "manual action never fabricates server-confirmed items");
            HasNot(manualMethod, "Success = true", "manual action never fakes success evidence");
        });

        run("R37 stale data cache: content cache round-trips info and battle snapshots, corrupt file falls back safely", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-cache-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var now = new DateTimeOffset(2027, 1, 2, 9, 30, 0, TimeSpan.FromHours(8));
                var document = new ContentCacheDocument();
                document.Info.Add(new GameInfoSnapshot
                {
                    AccountId = "a1", Community = Community.MiHoYo, Game = "原神", GameKey = "hk4e", RoleName = "旅行者", Uid = "100", Server = "天空岛", FetchedAt = now, State = InfoState.Ok,
                    Resources = { new ResourceStat { Label = "原粹树脂", Current = 100, Max = 160, IsPrimary = true, RecoverSeconds = 3600 } },
                });
                document.Battle.Add(new BattleRecordSnapshot
                {
                    AccountId = "a1", Community = Community.MiHoYo, Game = "原神", GameKey = "hk4e", RoleName = "旅行者", Uid = "100", Server = "天空岛", FetchedAt = now, State = InfoState.Ok,
                    Modes = { new EndgameMode { Key = "abyss", Name = "深境螺旋", Stars = 36, MaxStars = 36, HasData = true } },
                });
                var store = new ContentCacheStore(dir);
                store.Save(document);
                var loaded = new ContentCacheStore(dir).Load();
                Equal(1, loaded.Info.Count, "info snapshot cached");
                Equal(now, loaded.Info[0].FetchedAt, "original read time preserved");
                Equal(100, loaded.Info[0].Resources[0].Current, "resource data preserved");
                Equal(3600, loaded.Info[0].Resources[0].RecoverSeconds, "recover time preserved for elapsed adjustment");
                Equal(1, loaded.Battle.Count, "battle snapshot cached");
                Equal(36, loaded.Battle[0].Modes[0].Stars, "battle data preserved");
                Equal(now, loaded.Battle[0].FetchedAt, "battle read time preserved");
                File.WriteAllText(Path.Combine(dir, ContentCacheStore.FileName), "{broken");
                var fallback = new ContentCacheStore(dir).Load();
                Equal(0, fallback.Info.Count + fallback.Battle.Count, "corrupt cache falls back empty");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        });

        run("R37 stale data wiring: startup cache, merge on failure, last-read time, default 6h threshold settable in refresh settings", () =>
        {
            var info = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            var battle = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs");
            var banners = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            var prefs = Source("src/CheckinHub.Android/Platform/ReminderPrefs.cs");
            var stamina = Source("src/CheckinHub.Android/MainActivity.Stamina.cs");
            Has(shell, "InitializeContentCache();", "cache loaded before first page render");
            Has(info, "private const string CachedDisplayReason = \"显示上次读取的本地缓存\";", "cache reason kept distinct from a real failed request");
            Has(info, "snapshot != null && snapshot.HasData && currentAccountIds.Contains(snapshot.AccountId)", "deleted accounts do not come back from cache");
            Has(info, "_infoSnapshots.AddRange(_infoCache.Values.Select(s => CopyInfo(s, true, CachedDisplayReason)));", "cached info shown on cold start");
            Has(info, "_battleSnapshots.AddRange(_battleCache.Values.Select(s => CopyBattle(s, true, CachedDisplayReason)));", "cached battle shown on cold start");
            Has(info, "_infoSnapshots = results.Select(ToDisplayInfo).ToList();", "failed refresh falls back to last successful snapshot per slot");
            Has(info, "_infoSnapshots.AddRange(snapshots.Select(ToDisplayInfo));", "incremental progress also merges cache");
            Has(info, "if (!_infoCache.TryGetValue(key, out var cached)) return incoming;", "no cached data means normal failure row");
            Has(info, "var display = CopyInfo(cached, true, reason);", "stale marker set only on fallback copy");
            Has(info, "private void SaveContentCache()", "cache saved atomically after results");
            Has(info, "SaveContentCache();", "save call wired");
            Has(battle, "_battleSnapshots.AddRange(results.Select(ToDisplayBattle));", "battle refresh also merges cache");
            Has(info, "本次刷新没有成功（", "notice reports a real failed refresh without pretending success");
            Has(info, "正在直接显示上次读取的数据（{range}），不是本次实时刷新结果。", "cold start shows cache honestly without claiming a failed request");
            Has(info, "已超过 {hours} 小时未更新，请点「刷新」及时更新。", "over-threshold update prompt");
            Has(info, "LastReadText(snapshot.FetchedAt)", "resource card shows last read time");
            Has(battle, "LastReadText(snapshot.FetchedAt)", "battle section shows last read time");
            Has(banners, "BuildFreshnessNotice(snapshots", "banner panel shows freshness notice");
            Has(prefs, "KeyInfoStaleHours = \"info_stale_hours\"", "preference key");
            Has(prefs, "GetInt(KeyInfoStaleHours, 6), 1, 72", "default 6 hours, clamped 1..72");
            Has(stamina, "ReminderPrefs.InfoStaleHours(this)", "setting reads current threshold");
            Has(stamina, "(6, \"6 小时\")", "six-hour option present");
            Has(stamina, "ReminderPrefs.SaveInt(this, ReminderPrefs.KeyInfoStaleHours, p.Hours);", "threshold persisted from settings");
            Has(stamina, "AddSettingContent(group, \"未刷新提醒阈值\"", "setting visible in refresh group");
            Has(Source("src/CheckinHub.Android/MainActivity.Pages.cs"), "\"未刷新提醒阈值\" => (Resource.Drawable.ic_history, Palette.Warning)", "setting has semantic glyph");
        });

        run("R37 WuWa 403: HTTP 403 is classified as rate/access block, not network error, and is not retried into more risk", () =>
        {
            foreach (var status in new[] { 403, 429 })
            {
                var portProbe = new TcpListener(IPAddress.Loopback, 0);
                portProbe.Start();
                var port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
                portProbe.Stop();
                using var listener = new HttpListener();
                listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                listener.Start();
                var hits = 0;
                var server = Task.Run(async () =>
                {
                    try
                    {
                        while (true)
                        {
                            var context = await listener.GetContextAsync();
                            using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) await reader.ReadToEndAsync();
                            Interlocked.Increment(ref hits);
                            context.Response.StatusCode = status;
                            context.Response.ContentType = "text/plain";
                            var bytes = Encoding.UTF8.GetBytes("blocked");
                            context.Response.ContentLength64 = bytes.Length;
                            await context.Response.OutputStream.WriteAsync(bytes);
                            context.Response.Close();
                        }
                    }
                    catch { }
                });
                try
                {
                    var link = new GachaLinkInfo
                    {
                        GameKey = "wuwa", AuthKind = "wuwa", PlayerId = "100000001",
                        ServerId = "0123456789abcdef0123456789abcdef", RecordId = "0123456789abcdef0123456789abcdef",
                        ResourcesId = "5c13a63f85465e9fcc0f24d6efb15083", Lang = "zh-Hans",
                    };
                    var cfg = new WuwaCloudEndpointConfig { ChinaApiUrl = $"http://127.0.0.1:{port}/gacha/record/query", PoolSpacingMs = 1 };
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    var result = new GachaClient(cfg).FetchAsync("wuwa", link, new HashSet<string>(), cts.Token).GetAwaiter().GetResult();
                    Equal(GachaFetchState.RateLimited, result.State, $"HTTP {status} maps to RateLimited");
                    Equal(1, Volatile.Read(ref hits), $"HTTP {status} is not retried");
                    Check(result.Message.Contains("HTTP " + status, StringComparison.Ordinal), $"HTTP {status} surfaced honestly");
                }
                finally
                {
                    try { listener.Stop(); } catch { }
                    try { server.Wait(TimeSpan.FromSeconds(2)); } catch { }
                }
            }
            var client = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            Has(client, "statusCode is 403 or 429", "403/429 branch exists");
            Has(client, "private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error, int StatusCode)> PostOnceAsync(", "gacha transport performs a single request, no status-based retry loop");
            HasNot(client, "RetryRateLimitAsync", "rate-limit auto retry removed");
            Has(client, "[\"Origin\"] = \"https://aki-gm-resources.aki-game.com\"", "same-origin header sent like official page");
            HasNot(client, "KuroGameBox/3.5.0", "no app-box UA for browser endpoint");
            var cfgSrc = Source("src/CheckinHub.Core/Services/WuwaCloud.cs");
            Has(cfgSrc, "public int PoolSpacingMs { get; init; } = 1200;", "slower pool pacing reduces burst risk");
        });

        run("R37 WuWa resilience: pending import resumes after system reclaim, bounded login reopen, no capture logging, main-frame 403 explained", () =>
        {
            var android = Source("src/CheckinHub.Android/MainActivity.WuwaCloud.cs");
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(android, "WuwaPendingImportPreference = \"wuwa_cloud_pending_import\"", "pending flag pref key");
            Has(android, "PutBoolean(WuwaPendingImportPreference, true)", "marked when flow starts");
            Has(android, "PutBoolean(WuwaPendingImportPreference, false)", "cleared on capture or explicit close");
            Has(android, "private void TryResumeInterruptedWuwaImport()", "resume helper exists");
            Has(main, "TryResumeInterruptedWuwaImport();", "resume called on startup");
            Has(android, "CloseInternal(cancelFetch: true, clearPending: true)", "explicit close clears pending, OnDestroy/dispose keeps it");
            Has(android, "public void Dispose() => CloseInternal(cancelFetch: true);", "destroy keeps pending for next launch");
            Has(android, "private const int MaxAutoClicks = 6;", "reopen cycles bounded");
            Has(android, "LoginAppearGraceMs = 15000", "do not spam official login() while iframe initializes");
            Has(android, "若官方登录窗口超时关闭会自动重新打开", "status explains automatic reopen");
            Has(android, "OnReceivedHttpError", "main-frame HTTP errors observed");
            Has(android, "官方页面返回 HTTP 403（拒绝访问）", "403 page explained actionably");
            Has(android, "官方记录接口返回 403/请求较多", "record API 403 explained actionably");
        });
    }
}
