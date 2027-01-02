using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>v3.15.01 米游社预防回归：请求画像一致、默认减少流量、统一随机节拍、写请求绝不换主机重放。</summary>
internal static class Round85RiskPreventionTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + $" (expected {expected}, got {actual})"); }
    private static void Contains(string text, string token, string what) => Check(text.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string text, string token, string what) => Check(!text.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null) { if (Directory.Exists(Path.Combine(d.FullName, "src", "CheckinHub.Core"))) return d.FullName; d = d.Parent; }
        throw new InvalidOperationException("找不到仓库根目录");
    }
    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root(), "src" }.Concat(parts).ToArray()));
    private static string Between(string text, string start, string end)
    {
        var a = text.IndexOf(start, StringComparison.Ordinal); Check(a >= 0, "missing start: " + start);
        var b = text.IndexOf(end, a + start.Length, StringComparison.Ordinal); Check(b > a, "missing end: " + end);
        return text[a..b];
    }
    private static string Md5(string text) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    public static void Run(Action<string, Action> run)
    {
        run("R85 prevention profile: game and BBS requests use coherent current version, UA, client type and matching salt", () =>
        {
            var adapter = new MiHoYoAdapter(() => "stable-device-fixture");
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var gameMethod = typeof(MiHoYoAdapter).GetMethod("GameHeaders", flags);
            var bbsMethod = typeof(MiHoYoAdapter).GetMethod("BbsHeaders", flags);
            Check(gameMethod != null && bbsMethod != null, "header builders inspectable");
            var game = (Dictionary<string, string>)gameMethod!.Invoke(adapter, new object[] { "cookie=fixture", "hk4e", "stable-device-fixture", string.Empty })!;
            Equal("2.117.0", game["x-rpc-app_version"], "game profile version");
            Equal("5", game["x-rpc-client_type"], "game profile is mobile web client");
            Check(game["User-Agent"].EndsWith("miHoYoBBS/2.117.0", StringComparison.Ordinal), "game UA version matches app version");
            Check(game.ContainsKey("DS") && game.ContainsKey("Cookie") && game.ContainsKey("x-rpc-device_id"), "game request keeps required signing, auth and persistent device");
            Check(!game.ContainsKey("x-rpc-device_fp"), "check-in profile never sends unrelated fingerprint");
            var gp = game["DS"].Split(','); Equal(3, gp.Length, "DS1 shape");
            Equal(Md5($"salt=4751cb5557bfad5e249e58462c39fb0a&t={gp[0]}&r={gp[1]}"), gp[2], "game DS1 is computed with the web salt paired to profile 2.117.0");
            var body = "{\"gids\":2}";
            var bbs = (Dictionary<string, string>)bbsMethod!.Invoke(adapter, new object[] { "cookie=fixture", body, "stable-device-fixture", string.Empty })!;
            Equal("2.117.0", bbs["x-rpc-app_version"], "BBS app profile version");
            Equal("2", bbs["x-rpc-client_type"], "BBS app client type");
            Equal("okhttp/4.9.3", bbs["User-Agent"], "BBS app UA matches the mobile app profile, not the login page UA");
            Check(!bbs.ContainsKey("x-rpc-device_fp") && !bbs.ContainsKey("x-rpc-device_model"), "no synthetic iPhone fingerprint or unmatched model header is sent");
            var bp = bbs["DS"].Split(','); Equal(3, bp.Length, "DS2 shape");
            Check(int.TryParse(bp[1], out var nonce) && nonce >= 100001 && nonce <= 200000, "DS2 random nonce range matches reference client");
            Equal(Md5($"salt=t0qEgfub6cvueAPgR5m9aQWWVciEer7v&t={bp[0]}&r={bp[1]}&b={body}&q="), bp[2], "BBS sign DS2 covers the exact compact JSON body with the x6 salt");
        });

        run("R85 prevention defaults: safe mode is on and removes avoidable community writes, points probes, calendar follow-ups and role refresh", () =>
        {
            Check(new AppSettings().SafeCheckinMode, "new profiles default to safe mode");
            Check(new MiHoYoAdapter(() => "device-fixture").SafeCheckinMode, "new adapters default to safe mode");
            var m = Src("CheckinHub.Core", "Adapters", "MiHoYoAdapter.cs");
            var flow = Between(m, "public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(", "// ---------------- 游戏内实时数据");
            Contains(flow, "var deviceFp = string.Empty;", "check-in does not request or send a mismatched device fingerprint");
            HasNot(flow, "EnsureServerDeviceFpAsync(", "no fingerprint bootstrap during check-in");
            Contains(flow, "if (!SafeCheckinMode)\n            await EnsureCookieAsync(account, cancellationToken);", "safe mode sends no implicit token-refresh writes at check-in start");
            Contains(flow, "var reuseStoredRoles = SafeCheckinMode && account.Roles.Any", "safe mode prefers roles saved at login/validation");
            Contains(flow, "if (!reuseStoredRoles)\n        {\n            await SignWriteSpacingAsync(cancellationToken).ConfigureAwait(false);\n            (retcode, message, freshRoles) = await GetRolesAsync", "only missing/legacy roles trigger a paced official role query");
            Contains(flow, "if (!SafeCheckinMode && bbsGames.Count > 0)", "community signIn is skipped in safe mode");
            Contains(flow, "var reward = !SafeCheckinMode && !verificationBlocked && total > 0", "already-signed reward calendar enrichment is skipped in safe mode");
            Contains(flow, "if (!SafeCheckinMode && reward.Length == 0 && total > 0)", "post-success reward calendar probe is skipped in safe mode");
            Contains(flow, "var reward = !SafeCheckinMode && total > 0", "already-signed fallback calendar probe is skipped in safe mode");
            Equal(3, Regex.Matches(flow, Regex.Escape("await TodayGameRewardAsync(")).Count, "all calendar lookups remain guarded behind opt-out");
            Equal(1, Regex.Matches(flow, Regex.Escape("await SignWriteSpacingAsync(cancellationToken)")).Count, "check-in flow only paces its own optional role lookup; helpers pace their requests");
            var pages = Src("CheckinHub.Android", "MainActivity.Pages.cs");
            Contains(pages, "safeSignSwitch.SetOn(_profile.Settings.SafeCheckinMode);", "settings shows persisted safe mode");
            Contains(pages, "mi.SafeCheckinMode = safeSignSwitch.IsOn;", "toggle applies to the live adapter, not just storage");
            Contains(pages, "稳健签到模式", "user-facing prevention setting named");
            Contains(pages, "只领游戏内奖励，减少请求；关闭后同时领米游社社区奖励。", "setting explains benefit and opt-out cost");
            var shell = Src("CheckinHub.Android", "MainActivity.Shell.cs");
            Contains(shell, "SafeCheckinMode = _profile.Settings.SafeCheckinMode,", "startup adapter receives saved prevention preference");
        });

        run("R85 prevention pacing: one shared randomized gate covers every check-in request and serializes across accounts", () =>
        {
            var m = Src("CheckinHub.Core", "Adapters", "MiHoYoAdapter.cs");
            Contains(m, "private const int SignWriteSpacingMs = 2200;", "minimum spacing raised to 2.2 seconds");
            Contains(m, "private const int SignWriteJitterMaxMs = 3800;", "random ceiling gives 2.2 to 6.0 seconds");
            Contains(m, "private static readonly SemaphoreSlim CheckinPacingGate = new(1, 1);", "one process-wide gate, not per-account or per-call");
            Contains(m, "await CheckinPacingGate.WaitAsync(cancellationToken).ConfigureAwait(false);", "wait is cancellable");
            Contains(m, "await Task.Delay(SignWriteSpacingMs + Random.Shared.Next(SignWriteJitterMaxMs + 1), cancellationToken).ConfigureAwait(false);", "delay is random and bounded below by 2.2 seconds");
            Equal(5, Regex.Matches(m, Regex.Escape("await SignWriteSpacingAsync(cancellationToken)")).Count, "role lookup, BBS sign, points read, game request and legacy read are paced");
            var bbs = Between(m, "private async Task<(bool ok, bool already, string message, string rewards, bool needsVerification)> BbsSignAsync(", "private static string BuildBbsCookie(");
            var bbsBody = bbs[bbs.IndexOf("{", StringComparison.Ordinal)..];
            Check(bbsBody.IndexOf("await SignWriteSpacingAsync(cancellationToken)", StringComparison.Ordinal) < bbsBody.IndexOf("HttpUtil.PostJsonAsync", StringComparison.Ordinal), "pacing occurs before the BBS POST is sent");
            var luna = Between(m, "private async Task<ApiResponse> LunaAsync(", "private static Task<ApiResponse> SendGameAsync(");
            Check(luna.IndexOf("await SignWriteSpacingAsync(cancellationToken)", StringComparison.Ordinal) < luna.IndexOf("SendGameAsync(method", StringComparison.Ordinal), "pacing occurs before the game INFO/GET or SIGN/POST is sent");
            var retry = luna[luna.IndexOf("if (method == HttpMethod.Get && game.Biz == \"nap_cn\"", StringComparison.Ordinal)..];
            Check(retry.IndexOf("await SignWriteSpacingAsync(cancellationToken)", StringComparison.Ordinal) >= 0, "even a read-only legacy-host retry must wait again");
        });

        run("R85 prevention no replayed writes: POST never fails over, ZZZ fallback is read-only, and uncertain network failures cannot double-submit", () =>
        {
            var m = Src("CheckinHub.Core", "Adapters", "MiHoYoAdapter.cs");
            var send = Between(m, "private static Task<ApiResponse> SendGameAsync(", "private static string WebDs(");
            Contains(send, ": HttpUtil.PostJsonAsync(hosts[0] + path, jsonBody ?? \"{}\", headers, cancellationToken);", "POST uses exactly the first host once");
            HasNot(send, "HttpUtil.PostJsonAsync(host + path", "no host loop for writes");
            var luna = Between(m, "private async Task<ApiResponse> LunaAsync(", "private static Task<ApiResponse> SendGameAsync(");
            Contains(luna, "if (method == HttpMethod.Get && game.Biz == \"nap_cn\"", "ZZZ legacy fallback only applies to reads");
            Contains(luna, "HttpMethod.Get, new[] { \"https://act-nap-api.mihoyo.com\" }, legacyPath, null, legacyHeaders, cancellationToken);", "fallback cannot carry a sign body or POST");
            HasNot(luna, "SendGameAsync(\n                method, new[] { \"https://act-nap-api.mihoyo.com\"", "no write is replayed through the legacy endpoint");
            var http = Src("CheckinHub.Core", "Net", "HttpUtil.cs");
            HasNot(http, "async Task<ApiResponse> Post.*for (", "HTTP utility contains no hidden write retry loop");
            var flow = Between(m, "public async Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(", "// ---------------- 游戏内实时数据");
            var submit = flow[flow.IndexOf("var sign = await LunaAsync(", StringComparison.Ordinal)..];
            HasNot(submit[..submit.IndexOf("if (sign.RetCode == 0)", StringComparison.Ordinal)], "catch", "game-sign transport failure is not caught and resent inside the adapter");
            var bbs = Between(m, "private async Task<(bool ok, bool already, string message, string rewards, bool needsVerification)> BbsSignAsync(", "private static string BuildBbsCookie(");
            HasNot(bbs, "WithHostFailoverAsync", "BBS sign never uses host failover");
            HasNot(bbs, "while (", "BBS sign has no retry loop");
        });
    }
}
