using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.4：鸣潮云工具页只读捕获、官方查询协议、预览确认、无损增量与隐私边界。</summary>
internal static class Round19WuwaCloudTests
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

    private const string Player = "123456789";
    private const string Record = "0123456789abcdef0123456789abcdef";
    private const string Server = "76402e5b20be2c39f095a152090afddc";
    private const string Resources = "5c13a63f85465e9fcc0f24d6efb15083";
    private static string RealUrl => $"https://aki-gm-resources.aki-game.com/aki/gacha/index.html?svr_id={Server}&player_id={Player}&record_id={Record}&resources_id={Resources}&gacha_type=1&lang=zh-Hans&svr_area=cn&packageId_cloud=A1493#/record?svr_id={Server}&player_id={Player}";

    private static GachaRecord Row(string pool, string time, string name, string resource, int rank = 5) => new()
    { PoolType = pool, Time = time, Name = name, ResourceId = resource, Rank = rank, ItemType = rank == 5 ? "角色" : "武器", Uid = Player };

    public static void Run(Action<string, Action> run)
    {
        run("R26 cloud capture: only the verified official HTTPS gacha page with all four in-memory fields is accepted", () =>
        {
            var cfg = WuwaCloudDefaults.Current;
            Equal("https://mc.kurogames.com/cloud/index.html#/tools", cfg.EntryUrl, "documented official entry");
            Equal("https://gmserver-api.aki-game2.com/gacha/record/query", cfg.ChinaApiUrl, "verified CN official query endpoint");
            Equal("https://gmserver-api.aki-game2.net/gacha/record/query", cfg.GlobalApiUrl, "verified global official query endpoint");
            Check(cfg.CaptureHosts.Contains("aki-gm-resources.aki-game.com") && cfg.CaptureHosts.Contains("aki-gm-resources-oversea.aki-game.net"), "observed CN/global resource hosts allowlisted");
            var ok = WuwaCloudCapturePolicy.TryCapture(RealUrl, out var c);
            Check(ok, "real-shape official URL captured");
            Equal(Player, c.PlayerId, "player id"); Equal(Record, c.RecordId, "record id memory only");
            Equal(Server, c.ServerId, "server id"); Equal(Resources, c.ResourcesId, "resources id maps to official cardPoolId");
            Equal("zh-Hans", c.LanguageCode, "language from URL"); Equal("cn", c.Area, "region from URL");
            var link = c.ToLinkInfo();
            Check(link.GameKey == "wuwa" && link.AuthKind == "wuwa" && !link.Overseas && link.PlayerId == Player && link.RecordId == Record, "capture converts only in memory");
            Check(!c.ToString().Contains(Record) && !c.ToString().Contains(Player) && c.ToString().Contains("redacted"), "capture ToString never leaks values");
            var desc = WuwaCloudCapturePolicy.DescribeRedacted(new Uri(RealUrl));
            Check(desc.Contains("aki-gm-resources.aki-game.com") && desc.Contains("record_id") && !desc.Contains(Record) && !desc.Contains(Player) && !desc.Contains(Resources) && !desc.Contains("zh-Hans"), "redacted log shape omits all values");

            foreach (var bad in new[]
            {
                RealUrl.Replace("https://", "http://"),
                RealUrl.Replace("aki-gm-resources.aki-game.com", "aki-gm-resources.aki-game.com.evil.test"),
                RealUrl.Replace("aki-gm-resources.aki-game.com", "evilaki-game.com"),
                RealUrl.Replace("aki-gm-resources.aki-game.com", "aki-gm-resources.aki-game.com@evil.test"),
                RealUrl.Replace("/aki/gacha/index.html", "/aki/gacha-evil/index.html"),
                RealUrl.Replace("&record_id=" + Record, ""),
                RealUrl.Replace("&resources_id=" + Resources, ""),
                RealUrl.Replace("&player_id=" + Player, "&player_id=" + Player + "&player_id=" + Player),
                RealUrl.Replace("record_id=" + Record, "record_id=%20"),
                "https://example.invalid/?record_id=" + Record + "&player_id=" + Player + "&svr_id=" + Server + "&resources_id=" + Resources,
                "weixin://dl/business/?t=0123456789abcdef#小程序://星穹铁道/x",
                "#小程序://星穹铁道/LISjIvWkaQIFzwg",
                "",
            })
                Check(!WuwaCloudCapturePolicy.TryCapture(bad, out _), "rejected non-authoritative capture: " + (bad.Length > 72 ? bad[..72] : bad));

            var links = Source("src/CheckinHub.Core/Services/GachaShareLink.cs");
            Has(links, "WuwaResourcesId", "manual fallback reads resources_id too");
            var parsed = GachaShareLink.TryParse("wuwa", RealUrl, out var input, out var error);
            Check(parsed && input.ResourcesId == Resources && input.Lang == "zh-Hans" && input.RecordId == Record, "manual parser shares verified shape: " + error);
            Check(GachaShareLink.TryParse("wuwa", "record_id=" + Record + " player_id=" + Player, out var old, out _) && old.ResourcesId == Resources && old.Lang == "zh-Hans", "older shared text gets published official cardPoolId fallback; token stays memory");
        });

        run("R26 official query protocol: current cardPoolId field and numeric cardPoolType match gacha 1.0.0; no invented pagination", () =>
        {
            WuwaCloudCapturePolicy.TryCapture(RealUrl, out var cap);
            var payload = JsonNode.Parse(WuwaGachaProtocol.BuildQueryJson(cap.ToLinkInfo(), "1"))!.AsObject();
            Equal(Player, payload["playerId"]!.GetValue<string>(), "playerId");
            Equal(Resources, payload["cardPoolId"]!.GetValue<string>(), "resources_id sent as cardPoolId");
            Equal(1, payload["cardPoolType"]!.GetValue<int>(), "numeric cardPoolType");
            Equal(Server, payload["serverId"]!.GetValue<string>(), "serverId");
            Equal("zh-Hans", payload["languageCode"]!.GetValue<string>(), "languageCode");
            Equal(Record, payload["recordId"]!.GetValue<string>(), "recordId");
            Equal(6, payload.Count, "exact six official request fields");
            Check(!payload.ContainsKey("page") && !payload.ContainsKey("size") && !payload.ContainsKey("pageSize"), "official API is not given guessed pagination");
            var old = new GachaLinkInfo { GameKey = "wuwa", AuthKind = "wuwa", PlayerId = Player, ServerId = Server, RecordId = Record, Lang = "zh-cn" };
            var fallback = JsonNode.Parse(WuwaGachaProtocol.BuildQueryJson(old, "13"))!.AsObject();
            Equal(Resources, fallback["cardPoolId"]!.GetValue<string>(), "legacy link uses non-secret published cloud cardPoolId");
            Equal("zh-Hans", fallback["languageCode"]!.GetValue<string>(), "legacy zh-cn normalized to official default");
            var rows = JsonNode.Parse("""[{"name":"忌炎","qualityLevel":5,"resourceType":"角色","resourceId":"1304","time":"2026-12-21 20:00:00"},{"name":"低等","qualityLevel":4,"resourceType":"武器","resourceId":"2101","time":"2026-12-21 19:59:00"},{"name":"坏行","qualityLevel":0}]""")!.AsArray();
            var records = WuwaGachaProtocol.MapRows(rows, "1", Player);
            Equal(2, records.Count, "invalid rows skipped");
            Equal("忌炎", records[0].Name, "name"); Equal(5, records[0].Rank, "quality maps to rank"); Equal(Player, records[0].Uid, "uid bound"); Equal("1", records[0].PoolType, "pool type forced by enumeration not server input");
            Check(WuwaGachaProtocol.IsSuccess(0, "") && WuwaGachaProtocol.IsSuccess(200, "成功") && !WuwaGachaProtocol.IsSuccess(-1, "bad"), "official success codes recognized");

            var client = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            Has(client, "WuwaGachaProtocol.BuildQueryJson(link, target.PoolType, cfg)", "real protocol builder wired");
            Has(client, "WuwaGachaProtocol.BuildQueryString(link, target.PoolType, cfg)", "official front-end also puts the same API fields in the query string; first request no longer omits them");
            Has(client, "await Task.Delay(cfg.PoolSpacingMs, ct)", "per-pool pacing wired");
            HasNot(client, "\"page\"", "no guessed API pagination fields in client");
            Has(client, "State = rateLimited ? GachaFetchState.RateLimited : expired ? GachaFetchState.AuthKeyExpired : GachaFetchState.Error", "non-zero pool result is not all-green and app-level rate limiting is not misreported as expired login");
            Has(client, "result.Records.AddRange(WuwaGachaProtocol.MapRows(rows, target.PoolType, link.PlayerId))", "all pools mapped to proper pool ids");
            HasNot(Source("src/CheckinHub.Core/Services/GachaShareLink.cs"), "Console.Write", "no link logging");
        });

        run("R26 loopback client: all 13 known pool codes plus optional probes 14–20 are posted sequentially to configured endpoint with verified query/body, parsed and never persisted", () =>
        {
            var portProbe = new TcpListener(IPAddress.Loopback, 0);
            portProbe.Start();
            var port = ((IPEndPoint)portProbe.LocalEndpoint).Port;
            portProbe.Stop();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            var bodies = new List<string>();
            var queries = new List<string>();
            var server = Task.Run(async () =>
            {
                while (bodies.Count < 20)
                {
                    var context = await listener.GetContextAsync();
                    using var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8);
                    var body = await reader.ReadToEndAsync();
                    var payload = JsonNode.Parse(body)!.AsObject();
                    var pool = payload["cardPoolType"]!.GetValue<int>();
                    bodies.Add(body);
                    queries.Add(context.Request.Url?.Query ?? string.Empty);
                    var json = pool == 1
                        ? "{\"code\":0,\"message\":\"成功\",\"data\":[{\"name\":\"忌炎\",\"qualityLevel\":5,\"resourceType\":\"角色\",\"resourceId\":\"1304\",\"time\":\"2026-12-21 20:00:00\"}]}"
                        : "{\"code\":200,\"message\":\"成功\",\"data\":[]}";
                    var bytes = Encoding.UTF8.GetBytes(json);
                    context.Response.StatusCode = 200;
                    context.Response.ContentType = "application/json; charset=utf-8";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes);
                    context.Response.Close();
                }
            });
            try
            {
                WuwaCloudCapturePolicy.TryCapture(RealUrl, out var cap);
                var cfg = new WuwaCloudEndpointConfig { ChinaApiUrl = $"http://127.0.0.1:{port}/gacha/record/query", PoolSpacingMs = 5 };
                var client = new GachaClient(cfg);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var result = client.FetchAsync("wuwa", cap.ToLinkInfo(), new HashSet<string>(), cts.Token).GetAwaiter().GetResult();
                Check(server.Wait(5000), "mock received all pool queries");
                Check(result.State == GachaFetchState.Ok && result.Uid == Player && result.Records.Count == 1, "success code0/200 parsed; state=" + result.State + " count=" + result.Records.Count);
                Equal("忌炎", result.Records[0].Name, "record parsed through real client network path");
                Equal(20, bodies.Count, "13 known pool codes plus 7 optional new-pool probes");
                for (var i = 0; i < bodies.Count; i++)
                {
                    var body = JsonNode.Parse(bodies[i])!.AsObject();
                    // 查询串与 body 必须同字段同值：首轮请求与官方 gacha 页面同构，避免网关把缺查询串的请求判成 403。
                    var query = queries[i].TrimStart('?');
                    var queryFields = query.Split('&', StringSplitOptions.RemoveEmptyEntries).Select(pair => pair.Split('=', 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
                    Equal(6, queryFields.Count, "query string carries exactly the six official API fields");
                    Equal(Player, queryFields["playerId"], "query playerId");
                    Equal(Server, queryFields["serverId"], "query serverId");
                    Equal(Record, queryFields["recordId"], "query recordId");
                    Equal(Resources, queryFields["cardPoolId"], "query cardPoolId");
                    Equal("zh-Hans", queryFields["languageCode"], "query languageCode");
                    Equal((i + 1).ToString(), queryFields["cardPoolType"], "query cardPoolType matches body");
                    Equal(i + 1, body["cardPoolType"]!.GetValue<int>(), "pool enumeration is client-owned 1..20 (1–13 known, 14–20 probes)");
                    Equal(Resources, body["cardPoolId"]!.GetValue<string>(), "resources id posted as cardPoolId");
                    Equal(Player, body["playerId"]!.GetValue<string>(), "playerId posted");
                    Equal(Server, body["serverId"]!.GetValue<string>(), "serverId posted");
                    Equal("zh-Hans", body["languageCode"]!.GetValue<string>(), "languageCode posted");
                    Equal(Record, body["recordId"]!.GetValue<string>(), "recordId posted in request body");
                    Equal(6, body.Count, "no invented pagination on wire");
                }
            }
            finally { try { listener.Stop(); } catch { } try { server.Wait(1000); } catch { } }
        });

        run("R26 preview/commit: fetch preview changes nothing; confirm appends only new multiplicity; repeat is idempotent and old records survive", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-wuwa-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new GachaRecordStore(dir);
                var oldOne = Row("1", "2026-12-01 10:00:00", "旧角色", "1001");
                var oldWeapon = Row("2", "2026-12-01 10:01:00", "旧武器", "2001", 4);
                store.Save(new GachaStoredData { GameKey = "wuwa", Uid = Player, Records = new List<GachaRecord> { oldOne, oldWeapon }, UpdatedAt = DateTimeOffset.Parse("2026-12-01T12:00:00+08:00"), Complete = true });
                var file = Directory.GetFiles(dir, "*.json").Single();
                var beforeBytes = File.ReadAllBytes(file);
                var incoming = new List<GachaRecord>
                {
                    Row("1", "2026-12-01 10:00:00", "旧角色", "1001"), // 本机已有相同一份 -> duplicate
                    Row("1", "2026-12-21 20:00:00", "忌炎", "1304"),
                    Row("2", "2026-12-21 20:05:00", "千古洑流", "2101", 4),
                    Row("3", "2026-12-21 21:00:00", "维里奈", "1502"),
                };
                var preview = WuwaGachaMerger.Preview(GachaFetchState.Ok, "读取 4 条记录", Player, incoming, store.Load("wuwa", Player));
                Check(preview.IsReady && preview.AddedCount == 3 && preview.SkippedCount == 1, "preview counts new vs skipped multiplicity");
                Equal(4, preview.Records.Count, "preview retains incoming rows in memory");
                Equal(13, preview.Pools.Count, "all current pools represented in summary");
                var p1 = preview.Pools.Single(p => p.PoolType == "1");
                Check(p1.IncomingCount == 2 && p1.AddedCount == 1 && p1.SkippedCount == 1 && p1.LatestTime == "2026-12-21 20:00:00", "per-pool latest/counters");
                Check(File.ReadAllBytes(file).SequenceEqual(beforeBytes), "preview did not touch persisted file");
                string? previewJson = System.Text.Json.JsonSerializer.Serialize(preview);
                Check(!previewJson.Contains(Record) && !previewJson.Contains(Server) && !previewJson.Contains(Resources) && !previewJson.Contains("record_id"), "preview object carries no temporary authorization");

                var svc = new GachaService(store);
                var previewCsv = svc.ExportWuwaCsv();
                Equal(3, previewCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length, "CSV contains only already-confirmed old rows while new batch is still preview-only");
                Check(!previewCsv.Contains("忌炎") && previewCsv.Contains("旧角色"), "unconfirmed incoming rows are never exported");
                var committed = svc.CommitWuwaPreview(preview);
                Check(committed.State == GachaFetchState.Ok && committed.AddedCount == 3 && committed.TotalCount == 5, "confirm adds exactly three");
                var stored = store.Load("wuwa", Player)!;
                Check(stored.Complete && stored.Records.Any(r => r.Name == "旧角色" && r.Time == oldOne.Time) && stored.Records.Any(r => r.Name == "千古洑流"), "old records survive confirm");
                Equal(5, stored.Records.Count, "total after confirm");
                var afterConfirm = File.ReadAllBytes(file);
                var again = svc.CommitWuwaPreview(preview);
                Check(again.AddedCount == 0 && again.TotalCount == 5 && File.ReadAllBytes(file).SequenceEqual(afterConfirm), "replaying same confirmed preview is idempotent");
                var fresh = WuwaGachaMerger.Preview(GachaFetchState.Ok, "读取 4 条记录", Player, incoming, store.Load("wuwa", Player));
                Check(fresh.AddedCount == 0 && fresh.SkippedCount == 4, "fresh duplicate-only preview adds none");
                var csv = svc.ExportWuwaCsv();
                var lines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
                Equal(6, lines.Length, "CSV header + five confirmed records only");
                Equal(WuwaGachaCsv.Header, lines[0], "CSV stable column order");
                Check(lines.Any(l => l.Contains(Player + ",1,角色活动唤取,忌炎,角色,5,2026-12-21 20:00:00,1304")), "CSV includes uid, current official pool label and confirmed values");
                Check(!csv.Contains(Record) && !csv.Contains(Server) && !csv.Contains(Resources) && !csv.Contains("https://") && !csv.Contains("Cookie", StringComparison.OrdinalIgnoreCase), "CSV carries no temporary URL/auth/session data");
                var utf8 = WuwaGachaCsv.ToUtf8Bytes(csv);
                Check(utf8.Length > 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF && Encoding.UTF8.GetString(utf8).Contains("忌炎"), "CSV bytes are UTF-8 BOM for spreadsheet Chinese names");
                var hostile = Row("1", "2026-12-22 00:00:00", "=HYPERLINK(\"x\"),evil", "+1+1", 4);
                var hostileCsv = WuwaGachaCsv.Build(new[] { new GachaStoredData { GameKey = "wuwa", Uid = Player, Records = new List<GachaRecord> { hostile } } });
                Check(hostileCsv.Contains("\"'=HYPERLINK(\"\"x\"\"),evil\""), "CSV formula-like item name is prefixed as text and quoted/doubled");
                Check(hostileCsv.Contains(",'+1+1)") || hostileCsv.Contains(",'+1+1\n") || hostileCsv.Contains(",'+1+1\r"), "spreadsheet-formula leading +/- payload neutralized without changing normal names");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        });

        run("R26 Android wiring: WuWa-only WebView pass-through capture, centralized selectors, timeout states, opt-in retention and explicit confirm", () =>
        {
            var asset = Source("src/CheckinHub.Android/Assets/wuwa-cloud-page-config.json");
            var pageConfig = JsonNode.Parse(asset)!.AsObject();
            Equal(1, pageConfig["schema"]!.GetValue<int>(), "config schema");
            Equal("https://mc.kurogames.com/cloud/index.html#/tools", pageConfig["entryUrl"]!.GetValue<string>(), "entry in page config");
            var targets = pageConfig["targetCandidates"]!.AsArray();
            Check(targets.Any(t => t!["containerSelector"]!.GetValue<string>() == "div.tool-item" && t["text"]!.GetValue<string>() == "唤取记录"), "observed official portrait card selector/text is centralized in JSON");
            Check(pageConfig["loginFrameSelectors"]!.AsArray().Any(t => t!.GetValue<string>() == ".kr-sdk-iframe"), "observed official login iframe selector centralized");
            Equal(30000, pageConfig["autoClickWindowMs"]!.GetValue<int>(), "30s auto click window");
            Check(pageConfig["pollIntervalMs"]!.GetValue<int>() is >= 500 and <= 5000, "bounded polling");
            var android = Source("src/CheckinHub.Android/MainActivity.WuwaCloud.cs");
            var scripts = Source("src/CheckinHub.Android/Platform/WuwaCloudPageConfig.cs");
            var gachaUi = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var guide = Source("src/CheckinHub.Android/MainActivity.GachaGuide.cs");
            Has(gachaUi, "if (rule.GameKey == \"wuwa\")", "automatic entry is scoped to WuWa only");
            Has(gachaUi, "StartWuwaCloudImport()", "primary button wired to flow");
            Has(gachaUi, "ClearWuwaCloudSavedLogin()", "clear retained login button wired");
            Has(android, "class CloudWebClient : WebViewClient", "native WebView client exists");
            var interceptStart = android.IndexOf("public override WebResourceResponse? ShouldInterceptRequest", StringComparison.Ordinal);
            var interceptEnd = android.IndexOf("public override void OnPageFinished", interceptStart, StringComparison.Ordinal);
            Check(interceptStart > 0 && interceptEnd > interceptStart, "read-only listener located");
            var intercept = android[interceptStart..interceptEnd];
            Has(intercept, "WuwaCloudCapturePolicy.TryCapture(requested, out var capture)", "capture only goes through strict official-host parser");
            Has(intercept, "return null;", "never forges, rewrites or blocks the real request");
            HasNot(intercept, "RequestHeaders", "does not modify request headers");
            HasNot(intercept, "SetCookie", "does not alter cookies from captured request");
            Has(android, "settings.JavaScriptEnabled = true;", "official SPA enabled");
            Has(android, "settings.DomStorageEnabled = true;", "official storage enabled");
            Has(android, "settings.AllowFileAccess = false;", "no local file access exposed");
            Has(android, "settings.AllowContentAccess = false;", "no content provider access exposed");
            Has(android, "cookies.SetAcceptThirdPartyCookies(_web, true);", "official cross-origin login iframe can use its own cookies");
            Has(android, "WuwaCloudPageConfig.Load(owner)", "selectors loaded from asset, not native hardcode");
            Has(android, "new JsValueCallback(raw =>", "only small probe/click result callbacks");
            Has(scripts, "clickable.click();return true;", "click script reports success only after clicking");
            Has(scripts, "location.hostname!=='mc.kurogames.com'", "probe/click restricted to official top-level host");
            HasNot(scripts, "cookie", "DOM script does not read cookies");
            HasNot(scripts, "querySelector('.kr-sdk-iframe').content", "never reads cross-origin login frame contents");
            Has(android, "_prefs.GetBoolean(WuwaKeepLoginPreference, false)", "login persistence defaults off");
            Has(android, "if (_keep) WuwaCloudWebData.Flush();", "opt-in only flushes official web storage");
            Has(android, "else WuwaCloudWebData.ClearEphemeral();", "session end clears ephemeral cookies and local web storage");
            Has(android, "manager?.RemoveAllCookies(null);", "clear-login/revoke actually removes WebView cookies");
            HasNot(android, "GetCookie", "never copies out session cookies");
            HasNot(android, "PutString", "never serializes credential/link into preferences");
            HasNot(android, "record_id", "user-facing native flow has no raw query keyword logs; parser owns naming")                                             ;
            // 上面的字面量只允许出现在解析器与注释；UI/日志代码不能拼入带授权值的 URL。
            Check(!android.Contains("AppDiagnostics", StringComparison.Ordinal) && !android.Contains("Android.Util.Log", StringComparison.Ordinal) && !android.Contains("Console.Write", StringComparison.Ordinal), "capture flow logs nothing");
            Has(android, "没有检测到唤取记录页面，请手动点击页面中的「唤取记录」卡片一次，其余由 App 完成。", "30s failure gives exact manual-card action");
            Has(android, "需要手动粘贴：", "last-resort manual paste is actionable, not silent");
            Has(android, "改用粘贴链接", "manual fallback reachable while browser open");
            Has(android, "重新加载", "page problem offers reload action");
            Has(android, "等待登录", "waiting-login state present");
            Has(android, "正在打开唤取记录", "opening-record state present");
            Has(android, "正在拉取记录", "fetching state present");
            Has(android, "同步完成", "sync-complete state present");
            Has(android, "官方登录窗口已关闭，正在继续打开「唤取记录」", "login-closed transition continues opening");
            Has(android, "_config.AutoClickWindowMs", "timeout read from config");
            Has(android, "if (_clickAttempts >= MaxAutoClicks", "auto-click attempts bounded, then falls back");
            Has(android, "private const int MaxAutoClicks = 6;", "bounded auto reopen/login cycles");
            Has(android, "LoginAppearGraceMs = 15000", "waits for official SDK login iframe before retrying click");
            Has(android, "官方记录接口返回 403/请求较多", "record API 403/429 classified honestly instead of reported as network failure");
            Has(android, "if (preview.AddedCount > 0)", "confirmation only offered for new records");
            Has(android, "builder.SetPositiveButton(\"确认保存到本机\", (_, _) => CommitWuwaCloudPreview(preview));", "only explicit positive action commits preview");
            Has(android, "这是保存前预览，本机记录还没有改动。", "preview clearly says local data untouched");
            Has(android, "本次同步失败，已有记录不受影响。", "fetch failure copy preserves local data");
            Has(android, "登录在官方页面完成，抽卡记录只保存在本机，临时链接不会上传。", "first-use sentence present");
            Has(android, "_web.SetWebViewClient(new WebViewClient());", "destroy path detaches capture/listeners");
            Has(android, "_web.Destroy();", "WebView destroyed after flow");
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(main, "_wuwaCloudSession?.Dispose();", "Activity destroy releases browser and cancels fetch");
            Has(guide, "鸣潮云工具页", "WuWa guide now documents primary automatic flow in a short heading");
            HasNot(guide, "云游戏自动读取", "HSR cloud guide removed; only Wuwa guide remains");
            var fileUi = Source("src/CheckinHub.Android/MainActivity.GachaFile.cs");
            Has(gachaUi, "导出鸣潮抽卡记录 CSV", "CSV export entry is visible for WuWa");
            Has(gachaUi, "StartWuwaCsvExport()", "CSV export button wired");
            Has(fileUi, "intent.SetType(\"text/csv\");", "CSV MIME chosen for SAF destination");
            Has(fileUi, "var bytes = WuwaGachaCsv.ToUtf8Bytes(csv);", "CSV writes exported text only");
            Has(fileUi, "WriteBytesToSelectedFile(uri, bytes)", "user-chosen file written through system content resolver");
            Check(fileUi.Contains("WuwaGachaCsv.ToUtf8Bytes(csv)") && !fileUi.Contains("record_id", StringComparison.OrdinalIgnoreCase), "export path never reads captured auth even by name");
            Equal("角色活动唤取", GachaGameCatalog.PoolLabel("wuwa", "1"), "labels aligned to actual official current front-end");
            Equal(13, GachaGameCatalog.Get("wuwa")!.Pools.Count, "all published pool codes 1–13 enumerated");
        });

        run("R26 failure and privacy boundaries: fetch errors are preview-only, legacy service accepts WuWa without fake authkey, logs never carry captured URL", () =>
        {
            var svc = Source("src/CheckinHub.Core/Services/GachaService.cs");
            Has(svc, "if (outcome.State != GachaFetchState.Ok)", "client failure never reaches preview commit path");
            Has(svc, "return WuwaGachaMerger.Preview(outcome.State, outcome.Message, uid, outcome.Records, existing)", "only successful full pass produces preview");
            Has(svc, "if (rule.AuthKind == \"wuwa\")", "WuWa does not get rejected for absent Hoyo authkey");
            Has(svc, "var merged = MergeWuwa(stored.Records, preview.Records.ToList())", "confirmed preview uses append/multiplicity merge, never replace");
            Has(svc, "public GachaFetchResult CommitWuwaPreview(WuwaSyncPreview preview)", "explicit user-confirmed commit boundary");
            var client = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            HasNot(client, "Console.Write", "client has no stdout link logging");
            Has(client, "public GachaClient(WuwaCloudEndpointConfig? wuwaCloud = null, HsrGachaEndpointConfig? hsr = null, GachaRequestPolicy? policy = null)", "Wuwa/HSR endpoints and request budget are injectable/configurable for verification");
            var merger = Source("src/CheckinHub.Core/Services/WuwaCloud.cs");
            Has(merger, "public override string ToString() => \"WuwaCloudCapture(redacted)\"", "capture object is redacted if formatted");
            HasNot(merger, "HttpClient", "capture parser itself has no network/upload behavior");
            Console.WriteLine("  info: WuWa live OAuth/login/intercept not exercised by this offline unit; device login acceptance remains open.");
        });
    }
}
