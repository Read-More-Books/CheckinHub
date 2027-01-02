using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.6 请求纪律与风控恢复：分类、互斥、熔断、设备指纹稳定、抽卡降速/预算/断点续读。全部离线。</summary>
internal static class Round28RiskGuardAndPacingTests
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
    private static string Between(string text, string start, string end)
    {
        var a = text.IndexOf(start, StringComparison.Ordinal); var b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal);
        if (a < 0 || b <= a) throw new InvalidOperationException("section not found: " + start);
        return text[a..b];
    }

    private sealed class ProbeAdapter : ICommunityAdapter, IGameInfoProvider, IBattleRecordProvider
    {
        private int _active, _max, _checkin, _info, _battle;
        public Community Community => Community.MiHoYo;
        public bool SupportsQrLogin => false;
        public string ImportHint => string.Empty;
        public int MaxActive => Volatile.Read(ref _max);
        public int CheckinCalls => Volatile.Read(ref _checkin);
        public int InfoCalls => Volatile.Read(ref _info);
        public int BattleCalls => Volatile.Read(ref _battle);
        private void Enter()
        {
            var now = Interlocked.Increment(ref _active); int prev;
            while (now > (prev = Volatile.Read(ref _max)) && Interlocked.CompareExchange(ref _max, now, prev) != prev) { }
        }
        private void Exit() => Interlocked.Decrement(ref _active);
        public Task<QrLoginSession> BeginQrLoginAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<QrPollResult> PollQrLoginAsync(QrLoginSession s, CancellationToken ct) => throw new NotSupportedException();
        public Task<AccountRecord> CompleteQrLoginAsync(QrLoginSession s, QrPollResult r, CancellationToken ct) => throw new NotSupportedException();
        public Task<AccountRecord?> ImportAsync(string raw, CancellationToken ct) => throw new NotSupportedException();
        public Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken ct) => Task.FromResult(SessionCheck.Ok());
        public bool IsGameSupported(string key, string name) => true;
        public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken ct)
        {
            Enter(); Interlocked.Increment(ref _checkin);
            try { await Task.Delay(180, ct); return new[] { new CheckinOutcome { AccountId = account.Id, Community = Community, AccountName = "probe", Step = "游戏签到", Success = true, Message = "签到成功" } }; }
            finally { Exit(); }
        }
        public async Task<IReadOnlyList<GameInfoSnapshot>> QueryGameInfoAsync(AccountRecord account, CancellationToken ct)
        {
            Enter(); Interlocked.Increment(ref _info);
            try { await Task.Delay(120, ct); return new[] { new GameInfoSnapshot { AccountId = account.Id, Community = Community, Uid = "100", RoleName = "probe", Game = "原神", GameKey = "hk4e", State = InfoState.Ok, FetchedAt = DateTimeOffset.Now } }; }
            finally { Exit(); }
        }
        public async Task<IReadOnlyList<BattleRecordSnapshot>> QueryBattleRecordsAsync(AccountRecord account, CancellationToken ct)
        {
            Enter(); Interlocked.Increment(ref _battle);
            try { await Task.Delay(110, ct); return new[] { new BattleRecordSnapshot { AccountId = account.Id, Community = Community, Uid = "100", RoleName = "probe", Game = "原神", GameKey = "hk4e", State = InfoState.Ok, FetchedAt = DateTimeOffset.Now } }; }
            finally { Exit(); }
        }
    }

    public static void Run(Action<string, Action> run)
    {
        run("R39 failure taxonomy: risk/limit wins over login text, stays structured and never becomes a 12h login cooldown", () =>
        {
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, RefreshHealthLedger.ClassifyMessage("登录态校验失败：需要安全验证，请重新登录 retcode 1034"), "risk words and login words together are risk first");
            foreach (var raw in new[] { "触发风控验证", "访问频繁，请稍后再试", "官方接口提示请求过于频繁 retcode -110", "HTTP 403 拒绝访问", "HTTP 429", "人机验证 captcha", "geetest challenge" })
                Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, RefreshHealthLedger.ClassifyMessage(raw), "risk/limit classified: " + raw);
            foreach (var raw in new[] { "登录状态已过期，需要重新登录", "缺少库街区 Token", "cookie_token 已失效", "HTTP 401 Unauthorized", "网易大神会话已过期 code 873" })
                Equal(RefreshFailureKind.LoginExpired, RefreshHealthLedger.ClassifyMessage(raw), "real auth expiry classified: " + raw);
            Equal(RefreshFailureKind.Network, RefreshHealthLedger.ClassifyMessage("读取超时：连接 timed out"), "network separate");
            Equal(RefreshFailureKind.Other, RefreshHealthLedger.ClassifyMessage("参数错误"), "generic error separate");
            var riskCheck = SessionCheck.Fail("平台安全验证", RefreshFailureKind.PlatformVerificationOrRateLimit);
            Check(!riskCheck.Valid && riskCheck.FailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit, "SessionCheck carries structured kind");
            var now = new DateTimeOffset(2027, 2, 3, 10, 0, 0, TimeSpan.FromHours(8));
            var ledger = new RefreshHealthLedger();
            ledger.RecordValidation("risk", false, false, riskCheck.Message, now, riskCheck.FailureKind);
            var state = ledger.For("risk");
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, state.LastFailureKind, "validation risk recorded as risk");
            Equal(now.AddHours(6), state.CooldownUntil, "risk uses 6h conservative pause, not 12h login expiry");
            ledger.RecordValidation("login", false, true, "登录已过期", now, RefreshFailureKind.LoginExpired);
            Equal(now.AddHours(12), ledger.For("login").CooldownUntil, "real login expiry still 12h");
            ledger.RecordCheckin("mixed", new[] {
                new CheckinOutcome { AccountId = "mixed", Success = false, FailureKind = RefreshFailureKind.PlatformVerificationOrRateLimit, Message = "被限流" },
                new CheckinOutcome { AccountId = "mixed", Success = false, FailureKind = RefreshFailureKind.LoginExpired, Message = "登录已过期" },
            }, now);
            Equal(RefreshFailureKind.PlatformVerificationOrRateLimit, ledger.For("mixed").LastFailureKind, "risk outranks other failures");
            ledger.RecordCheckin("explicit-login", new[] { new CheckinOutcome { AccountId = "explicit-login", Success = false, FailureKind = RefreshFailureKind.LoginExpired, Message = "登录失效（不是风控）" } }, now);
            Equal(RefreshFailureKind.LoginExpired, ledger.For("explicit-login").LastFailureKind, "explicit structured login kind is not overridden by substring");
        });

        run("R39 account gate: check-in, resources and battle for the same account never overlap; each runs once", () =>
        {
            var adapter = new ProbeAdapter();
            var registry = new AdapterRegistry(new ICommunityAdapter[] { adapter });
            var checkin = new CheckinService(registry);
            var info = new GameInfoService(registry);
            var battle = new BattleRecordService(registry);
            var account = new AccountRecord { Id = "gate-account-" + Guid.NewGuid().ToString("N"), Community = Community.MiHoYo, DisplayName = "probe" };
            var a = Task.Run(() => checkin.RunAccountAsync(account, CancellationToken.None));
            var b = Task.Run(() => info.QueryAllAsync(new[] { account }, CancellationToken.None));
            var c = Task.Run(() => battle.QueryAllAsync(new[] { account }, CancellationToken.None));
            Check(Task.WhenAll(a, b, c).Wait(TimeSpan.FromSeconds(10)), "all three operations finish");
            Equal(1, adapter.MaxActive, "same account max concurrent platform operations");
            Equal(1, adapter.CheckinCalls, "check-in once"); Equal(1, adapter.InfoCalls, "info once"); Equal(1, adapter.BattleCalls, "battle once");
            Equal(1, a.Result.Count, "checkin result produced");
            Check(b.Result.Count == 1 && b.Result[0].State == InfoState.Ok, "info result produced after waiting");
            Check(c.Result.Count == 1 && c.Result[0].State == InfoState.Ok, "battle result produced after waiting");
            Check(!AccountOperationGate.IsBusy(account.Id), "gate released after all operations");
        });

        run("R39 direct auto check-in and structured UI: no preflight validate, completed/cooldown zero requests, risk shown as platform-limited not expired", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            var startup = Between(main, "private async Task OnStartupAsync()", "private bool IsAccountCompletedToday(");
            Has(startup, ".Where(a => !IsAccountCompletedToday(a, snapshot))", "auto candidates exclude done today");
            Has(startup, ".Where(a => !_refreshHealth.IsCoolingDown(a.Id, now))", "auto candidates exclude cooling/paused");
            Has(startup, "await RunCheckinAsync(dueCandidates, \"启动自动签到\", null);", "auto candidates go directly to one check-in run");
            HasNot(startup, "ValidateAccountsAsync", "no preflight validation at startup");
            HasNot(startup, "正在恢复上次的登录状态", "old preflight status removed");
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            var runMethod = Between(checkin, "private async Task RunCheckinAsync(", "private void StopCheckin()");
            Has(runMethod, "if (scope == \"启动自动签到\")", "runner guards auto scope even if a new caller forgets");
            Has(runMethod, ".Where(a => !IsAccountCompletedToday(a, snap))", "runner rechecks completion before requests");
            Has(runMethod, ".Where(a => !_refreshHealth.IsCoolingDown(a.Id, DateTimeOffset.Now))", "runner rechecks cooldown before requests");
            Has(runMethod, "if (outcomeRisk)", "risk outcome has dedicated branch");
            var riskBranchAt = runMethod.IndexOf("if (outcomeRisk)", StringComparison.Ordinal);
            var riskBranch = runMethod[riskBranchAt..runMethod.IndexOf("else if (outcomeLogin)", riskBranchAt, StringComparison.Ordinal)];
            Has(riskBranch, "SessionPhase.PlatformLimited", "risk sets platform-limited state");
            HasNot(riskBranch, "SessionPhase.Expired", "risk never sets expired state");
            var validate = Between(checkin, "private async Task<(ValidationOutcome Outcome, string Detail)> ValidateAccountForDisplayAsync(", "private void RestoreOneSession(");
            Has(validate, "check.FailureKind != RefreshFailureKind.None ? check.FailureKind : RefreshHealthLedger.ClassifyMessage(check.Message)", "manual validation uses structured kind");
            Has(validate, "kind == RefreshFailureKind.PlatformVerificationOrRateLimit", "manual validation risk branch");
            Has(validate, "SessionPhase.PlatformLimited, \"平台限制 · 自动任务已暂停\"", "manual validation shows paused not expired");
            Has(validate, "RecordValidation(account.Id, false, kind == RefreshFailureKind.LoginExpired, check.Message, DateTimeOffset.Now, kind)", "only explicit login expiry persists expired=true");
            Has(validate, "await AccountOperationGate.EnterAsync(account.Id, linked.Token)", "manual validation shares account gate");
            foreach (var src in new[] { "src/CheckinHub.Core/Services/CheckinService.cs", "src/CheckinHub.Core/Services/GameInfoService.cs", "src/CheckinHub.Core/Services/BattleRecordService.cs" })
                Has(Source(src), "await AccountOperationGate.EnterAsync(account.Id, cancellationToken)", "background and foreground share gate: " + src);
            var worker = Source("src/CheckinHub.Android/Platform/StaminaReminderWorker.cs");
            Has(worker, "new GameInfoService(registry)", "background reminder uses gated info service");
            Has(worker, ".Where(a => !ledger.IsCoolingDown(a.Id, now))", "background reminder skips platform-paused accounts");
        });

        run("R39 local-first recovery UI: last confirmed online time, platform-limited chip, manual-done promoted and no retry on tap", () =>
        {
            var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            var session = Between(checkin, "private SensorStateForSession GetSession(", "private static string LastOnlineText(");
            Has(session, "SessionPhase.ManualCompleted, \"今日已手动签到\"", "manual completion shown without server claim");
            Has(session, "SessionPhase.PlatformLimited, \"平台限制 · 自动任务已暂停\"", "risk chip explains pause");
            Has(session, "$\"上次确认在线 · {LastOnlineText(health.LastSuccessAt.Value)}\"", "cached last online uses real success time");
            Has(session, "凭据已保存 · 尚未联网确认", "never-verified credentials do not claim online");
            Has(session, "SessionPhase.Expired, \"上次校验：登录已失效\"", "only recorded login failure shows expired");
            var accounts = Source("src/CheckinHub.Android/MainActivity.Accounts.cs");
            Has(accounts, "case SessionPhase.PlatformLimited:", "platform-limited has own chip icon/color");
            Has(accounts, "case SessionPhase.ManualCompleted:", "manual completion has own chip icon/color");
            var risk = Source("src/CheckinHub.Android/MainActivity.RiskAlert.cs");
            Has(risk, "平台限制了自动请求 · 登录不一定失效", "banner title separates platform limit from login");
            Has(risk, "登录不一定失效", "banner separates login validity from platform limit");
            Has(risk, "var action = UiKit.Text(this, \"今天已手动签到，不再提示\"", "already manually signed is the primary one-tap action");
            Has(risk, "action.Click += (_, _) => MarkActiveRiskManuallyCompleted();", "primary action records manual completion, does not retry");
            Has(risk, "private void MarkActiveRiskManuallyCompleted()", "multi-account manual completion chooser exists");
            var manual = Between(risk, "private void MarkAccountManuallyCompletedToday(", "private void MarkActiveRiskManuallyCompleted()");
            Has(manual, "SetSession(account.Id, SessionPhase.ManualCompleted, \"今日已手动签到\")", "manual completion updates chip immediately");
            Has(manual, "ledger.MarkManualResolvedToday(account.Id, now)", "suppresses today only");
            HasNot(manual, "RunCheckinAsync", "manual done never sends check-in request");
            HasNot(manual, "Validate", "manual done never probes login");
        });

        run("R39 gacha risk stop and pacing: HSR/API -110 and HTTP 403/429 issue exactly one request and do not continue pools", () =>
        {
            foreach (var mode in new[] { "-110", "403", "429" })
            {
                using var server = new MockHttp((req, _) => mode == "-110"
                    ? (200, "{\"retcode\":-110,\"message\":\"请求过于频繁，请稍后再试\"}")
                    : (int.Parse(mode), "blocked"));
                var link = HsrLink();
                var cfg = new HsrGachaEndpointConfig { ChinaBaseUrl = server.BaseUrl, OverseasBaseUrl = server.BaseUrl, PageSpacingMs = 0, PoolSpacingMs = 0 };
                var client = new GachaClient(hsr: cfg, policy: new GachaRequestPolicy { PageSpacingMs = 0, PoolSpacingMs = 0, MaxRequestsPerSync = 100 });
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                var result = client.FetchAsync("hsr", link, new HashSet<string>(), cts.Token).GetAwaiter().GetResult();
                Equal(GachaFetchState.RateLimited, result.State, mode + " maps to RateLimited");
                Equal(1, server.Requests, mode + " is never retried and remaining pools are not queried");
                Check(result.Message.Contains("不会自动重试", StringComparison.Ordinal), mode + " message promises no automatic retry");
            }
            var clientSrc = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            HasNot(clientSrc, "RetryRateLimitAsync", "rate-limit retry helper removed");
            HasNot(clientSrc, "for (var attempt = 0; attempt < 3; attempt++)", "no hidden 3-attempt loop in gacha transport");
            HasNot(clientSrc, "800 * (attempt + 1)", "no automatic backoff retry on gacha");
            Has(clientSrc, "private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error, int StatusCode)> GetOnceAsync(", "HSR/Genshin block GET is single attempt");
            Has(clientSrc, "private static async Task<(CheckinHub.Core.Net.ApiResponse? Response, string Error, int StatusCode)> PostOnceAsync(", "Wuwa POST is single attempt");
            var hsrCfg = Source("src/CheckinHub.Core/Services/HsrGachaProtocol.cs");
            Has(hsrCfg, "DefaultPageSpacingMs = 1000", "HSR default page spacing slowed to 1s");
            Has(hsrCfg, "DefaultPoolSpacingMs = 1500", "HSR default pool spacing slowed to 1.5s");
            Has(clientSrc, "public const int DefaultPageSpacingMs = 1000", "Genshin/ZZZ policy default page spacing 1s");
            Has(clientSrc, "public const int DefaultPoolSpacingMs = 1500", "Genshin/ZZZ policy default pool spacing 1.5s");
            Has(clientSrc, "DefaultMaxRequestsPerSync = 100", "default per-sync request budget");
        });

        run("R39 gacha budget/resume: a capped sync saves only non-secret cursor, next manual sync resumes to complete; partial failure clears stale cursor", () =>
        {
            var uid = "100000002";
            var pools = new[] { "11", "12", "1", "2", "21", "22" };
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-budget-" + Guid.NewGuid().ToString("N"));
            try
            {
                var failResume = false;
                using var server = new MockHttp((req, _) =>
                {
                    if (failResume)
                        return (403, "{\"retcode\":-110,\"message\":\"too many requests\"}");
                    var pool = QueryValue(req, "gacha_type", "11");
                    var page = int.TryParse(QueryValue(req, "page", "1"), out var p) ? p : 1;
                    var poolIndex = Array.IndexOf(pools, pool);
                    // 仅首个池的前两页满 20 条以触发分页；第一轮预算 2 次用完，第二轮从第 3 页续读后各池都在本页读完。
                    var count = pool == "11" && page <= 2 ? 20 : 5;
                    var list = new JsonArray();
                    for (var i = 1; i <= count; i++)
                    {
                        // 官方列表新→旧：同页及跨页 id 必须严格递减。
                        var id = (900000000000000000L + poolIndex * 10000 + 1000 - page * 100 - i).ToString(System.Globalization.CultureInfo.InvariantCulture);
                        list.Add(new JsonObject { ["uid"] = uid, ["gacha_type"] = pool, ["item_id"] = "1308", ["count"] = "1", ["time"] = "2026-12-20 12:00:00", ["name"] = "测试角色", ["lang"] = "zh-cn", ["item_type"] = "角色", ["rank_type"] = i == 1 ? "5" : "4", ["id"] = id });
                    }
                    var body = new JsonObject { ["retcode"] = 0, ["message"] = "OK", ["data"] = new JsonObject { ["page"] = page.ToString(), ["size"] = "20", ["list"] = list, ["region"] = "prod_gf_cn", ["region_time_zone"] = 8 } }.ToJsonString();
                    return (200, body);
                });
                var link = HsrLink();
                var cfg = new HsrGachaEndpointConfig { ChinaBaseUrl = server.BaseUrl, OverseasBaseUrl = server.BaseUrl, PageSpacingMs = 0, PoolSpacingMs = 0 };
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var store = new GachaRecordStore(dir);
                var firstClient = new GachaClient(hsr: cfg, policy: new GachaRequestPolicy { PageSpacingMs = 0, PoolSpacingMs = 0, MaxRequestsPerSync = 2 });
                var first = new GachaService(store, firstClient).FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Equal(GachaFetchState.Error, first.State, "budget pause is not all-green");
                Equal(2, server.Requests, "first run stops exactly at budget");
                Equal(40, first.TotalCount, "first two pages saved");
                Check(first.Message.Contains("单次请求上限", StringComparison.Ordinal), "user told why it paused");
                var stored = store.Load("hsr", uid)!;
                Check(!stored.Complete && stored.NextCursor != null, "incomplete snapshot keeps resume cursor");
                Equal(0, stored.NextCursor!.PoolIndex, "resume in first pool"); Equal(3, stored.NextCursor.Page, "resume at next page");
                Check(stored.NextCursor.EndId.Length > 0 && stored.NextCursor.Uid == uid, "cursor stores end id and same account only");
                var serialized = File.ReadAllText(Directory.EnumerateFiles(dir, "hsr-*.json").First());
                foreach (var secret in new[] { "authkey", "cookie", "stoken", "ltoken" })
                    Check(!serialized.Contains(secret, StringComparison.OrdinalIgnoreCase), "stored cursor/file never contains " + secret);
                var secondClient = new GachaClient(hsr: cfg, policy: new GachaRequestPolicy { PageSpacingMs = 0, PoolSpacingMs = 0, MaxRequestsPerSync = 100 });
                var second = new GachaService(store, secondClient).FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Equal(GachaFetchState.Ok, second.State, "resumed sync completes");
                Equal(70, second.TotalCount, "resumed pages fill exactly once with no gap/dup");
                Equal(30, second.AddedCount, "only remaining pages added");
                Equal(6, server.Requests - 2, "second run starts from page 3 and reads remaining pools");
                Equal(8, server.Requests, "total requests across two manual syncs");
                stored = store.Load("hsr", uid)!;
                Check(stored.Complete && stored.NextCursor == null, "success clears cursor and marks complete");
                Equal(6, stored.Records.Select(r => r.PoolType).Distinct().Count(), "all six pools present");
                Equal(70, stored.Records.Select(r => r.Id).Distinct().Count(), "no duplicate ids");
                var continuation = server.CapturedPages.Skip(2).ToArray();
                Check(continuation[0].Contains("gacha_type=11") && continuation[0].Contains("page=3") && continuation[0].Contains("end_id="), "first resumed request carries page/end_id cursor");

                // 再制造一次预算断点，然后让续读的首个请求直接 HTTP 403：即使本次没读到任何记录，也必须丢弃旧断点，下一次从头全量补齐。
                foreach (var file in Directory.EnumerateFiles(dir, "hsr-*.json")) File.Delete(file);
                var fresh = new GachaService(store, firstClient).FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Equal(GachaFetchState.Error, fresh.State, "budget pause again before failure scenario");
                Equal(40, fresh.TotalCount, "fresh budget snapshot has first two pages");
                stored = store.Load("hsr", uid)!;
                Check(!stored.Complete && stored.NextCursor is { Page: 3 }, "fresh cursor ready for resume");
                failResume = true;
                var limited = new GachaService(store, secondClient).FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Equal(GachaFetchState.RateLimited, limited.State, "resumed first request rate limited");
                Equal(40, store.Load("hsr", uid)!.Records.Count, "already saved records kept after limited resume");
                stored = store.Load("hsr", uid)!;
                Check(!stored.Complete && stored.NextCursor == null, "non-budget failure with zero new records clears stale cursor");
                Check(server.CapturedPages[^1].Contains("page=3"), "failed resume really attempted the saved cursor first");
                failResume = false;
                var fullAgain = new GachaService(store, secondClient).FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Equal(GachaFetchState.Ok, fullAgain.State, "manual retry after clearing cursor succeeds from scratch");
                Equal(70, fullAgain.TotalCount, "full retry has no gaps or duplicates");
                Check(server.CapturedPages[^8].Contains("page=1"), "retry after non-budget failure starts at page 1, not stale page 3");
                Equal(19, server.Requests, "two full budget runs + one failed resume add up to 19 requests");
                stored = store.Load("hsr", uid)!;
                Check(stored.Complete && stored.NextCursor == null, "completed full retry clears cursor");
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        });

        run("R39 MiHoYo device identity: existing local or server fingerprint is reused everywhere and never rotated by another scene", () =>
        {
            var adapter = new MiHoYoAdapter(() => "profile-device-id");
            var method = typeof(MiHoYoAdapter).GetMethod("EnsureServerDeviceFpAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Check(method != null, "canonical fingerprint helper exists");
            foreach (var (fp, origin) in new[] { ("historicallocal", ""), ("serversignedold", "1") })
            {
                var account = new AccountRecord { Id = "fp-" + fp, Community = Community.MiHoYo };
                account.Meta["deviceId"] = "existing-device-id"; account.Meta["deviceFp"] = fp; if (origin.Length > 0) account.Meta["deviceFpServer"] = origin;
                var task = (Task<string>)method.Invoke(adapter, new object[] { account, "existing-device-id", CancellationToken.None })!;
                Equal(fp, task.GetAwaiter().GetResult(), "existing fingerprint returned unchanged: " + fp);
                Equal(fp, account.Meta["deviceFp"], "stored fingerprint unchanged");
                Equal("existing-device-id", account.Meta["deviceId"], "deviceId unchanged");
            }
            var src = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs");
            var canonical = Between(src, "private async Task<string> EnsureServerDeviceFpAsync(", "private async Task EnsureCookieAsync(");
            Has(canonical, "var existing = account.MetaValue(\"deviceFp\");", "existing fingerprint inspected first");
            Has(canonical, "if (!string.IsNullOrWhiteSpace(existing))\n            return existing;", "any existing fingerprint is authoritative, no flag-based replacement");
            HasNot(canonical, "deviceFpServer\") == \"1\"", "local fingerprints are not replaced just because they were locally generated");
            var fpCalls = System.Text.RegularExpressions.Regex.Matches(src, System.Text.RegularExpressions.Regex.Escape("EnsureServerDeviceFpAsync(account, deviceId")).Count;
            Check(fpCalls >= 4, "login exchange, validation, info and battle still resolve one canonical fingerprint; calls=" + fpCalls);
            var checkinFlow = Between(src, "public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(", "// ---------------- 游戏内实时数据");
            HasNot(checkinFlow, "EnsureServerDeviceFpAsync(", "check-in never requests or sends a mismatched device fingerprint");
            Equal(1, System.Text.RegularExpressions.Regex.Matches(src, System.Text.RegularExpressions.Regex.Escape("EnsureDeviceFp(account)")).Count, "legacy random generator only as fallback inside canonical helper");
            var cookieMethod = Between(src, "private async Task EnsureCookieAsync(", "private async Task<(bool ok, string cookieToken");
            Has(cookieMethod, "await EnsureServerDeviceFpAsync(account, deviceId, cancellationToken)", "token exchange uses canonical fingerprint");
            HasNot(cookieMethod, "EnsureDeviceFp(account)", "token exchange no longer creates a different fingerprint");
        });

        run("R39 adapter circuit breakers: risk/auth stop remaining roles and pools; no auto reauth on risk; gacha -110 retry removed", () =>
        {
            var mihoyo = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs");
            var checkin = Between(mihoyo, "public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(", "// ---------------- 游戏内实时数据");
            Has(checkin, "if (verificationBlocked || authBlocked)", "MiHoYo halts remaining roles without sending requests");
            Has(checkin, "failureKind: RefreshFailureKind.LoginExpired", "auth halt is structured");
            Has(checkin, "var infoKind = RefreshHealthLedger.ClassifyMessage", "sign status risk uses shared classifier");
            Has(checkin, "if (IsAuthError(info.RetCode))\n                        authBlocked = true;", "auth failure stops later roles");
            var kuro = Source("src/CheckinHub.Core/Adapters/KuroAdapter.cs");
            Has(kuro, "if (IsTerminalFailure(roleOutcome.FailureKind)) break;", "Kuro stops remaining roles on risk/auth");
            Has(kuro, "if (IsTerminalFailure(roleKind) || response.Code is 429 or 403)", "Kuro role-list probing stops on terminal failure");
            Has(kuro, "// 滑块/风控挑战可能伴随 code=200", "Kuro checks geetest before success branch");
            var skland = Source("src/CheckinHub.Core/Adapters/SklandAdapter.cs");
            Has(skland, "if (IsRiskResponse(response))\n            return response;", "Skland risk never triggers reauth or replay");
            Has(skland, "if (outcomes.Any(o => IsTerminalFailure(o.FailureKind)))", "Skland stops games after ticket risk/auth");
            Has(skland, "private static bool IsRiskResponse(ApiResponse response)", "Skland structured risk response helper");
            var netease = Source("src/CheckinHub.Core/Adapters/NeteaseAdapter.cs");
            Has(netease, "if (IsTerminalFailure(vipOutcome.FailureKind))", "NetEase stops welfare after VIP risk/auth");
            Has(netease, "if (IsRiskRoot(first.Root, first.Response.StatusCode))\n            return first;", "NetEase never refreshes/retries on risk response");
            Has(netease, "failureKind: rewardRisk ? RefreshFailureKind.PlatformVerificationOrRateLimit", "NetEase welfare claim risk is structured");
            Has(netease, "rewardRisk = true;", "NetEase records risk during welfare claims");
            Has(netease, "stopReward = true;", "NetEase stops remaining reward chunks on risk");
        });
    }

    private static GachaLinkInfo HsrLink()
    {
        Check(GachaShareLink.TryParse("hsr", "https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=" + Uri.EscapeDataString("fixture-authkey-not-real") + "&game_biz=hkrpg_cn&region=prod_gf_cn&role_id=100000002", out var link, out var error), "fixture HSR link parses: " + error);
        link.Query.RemoveAll(k => k.Key == "role_id");
        link.Query.Add(new KeyValuePair<string, string>("role_id", "100000002"));
        return link;
    }

    private static string QueryValue(string rawUrl, string key, string fallback)
    {
        var q = rawUrl.IndexOf('?');
        if (q < 0) return fallback;
        foreach (var part in rawUrl[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var name = Uri.UnescapeDataString(eq >= 0 ? part[..eq] : part);
            if (name == key) return eq >= 0 ? Uri.UnescapeDataString(part[(eq + 1)..]) : string.Empty;
        }
        return fallback;
    }

    private sealed class MockHttp : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _loop;
        private readonly Func<string, int, (int Status, string Body)> _respond;
        public readonly string BaseUrl;
        public int Requests { get { lock (_pages) return _pages.Count; } }
        private readonly List<string> _pages = new();
        public string[] CapturedPages { get { lock (_pages) return _pages.ToArray(); } }
        public MockHttp(Func<string, int, (int Status, string Body)> respond)
        {
            _respond = respond;
            var probe = new TcpListener(IPAddress.Loopback, 0); probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/"); _listener.Start();
            _loop = Task.Run(LoopAsync);
        }
        private async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync(); } catch { return; }
                try
                {
                    var raw = ctx.Request.RawUrl ?? string.Empty;
                    int n; lock (_pages) { _pages.Add(raw); n = _pages.Count; }
                    var (status, body) = _respond(raw, n);
                    var bytes = Encoding.UTF8.GetBytes(body);
                    ctx.Response.StatusCode = status; ctx.Response.ContentType = "application/json; charset=utf-8"; ctx.Response.ContentLength64 = bytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(bytes); ctx.Response.Close();
                }
                catch { try { ctx.Response.Abort(); } catch { } }
            }
        }
        public void Dispose() { try { _listener.Stop(); _listener.Close(); } catch { } try { _loop.Wait(2000); } catch { } }
    }
}
