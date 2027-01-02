using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.4：星铁独立跃迁读取、六池路由、严格分页/失败语义与登录方式同级布局。全部离线。</summary>
internal static class Round21HsrGachaTests
{
    private const string Uid = "100000002";
    private const string BaseId = "900000000000000000";
    private static readonly string[] PoolOrder = { "11", "12", "1", "2", "21", "22" };

    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Contains(string text, string value, string what)
        => Check(text.Contains(value, StringComparison.Ordinal), what + " (missing: " + value + ")");
    private static void NotContains(string text, string value, string what)
        => Check(!text.Contains(value, StringComparison.Ordinal), what + " (unexpected: " + value + ")");
    private static string Source(string relative)
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) root = Directory.GetParent(root)?.FullName ?? string.Empty;
        if (root.Length == 0) throw new InvalidOperationException("source root not found");
        return File.ReadAllText(Path.Combine(root, relative));
    }

    private static long IdFor(int poolIndex, int sequence) => long.Parse(BaseId, System.Globalization.CultureInfo.InvariantCulture) + poolIndex * 1000 + sequence;

    private static string Page(string pool, params (long Id, string Name, int Rank, string Type)[] rows)
    {
        var list = new JsonArray();
        foreach (var row in rows)
        {
            list.Add(new JsonObject
            {
                ["uid"] = Uid, ["gacha_id"] = "5001", ["gacha_type"] = pool, ["item_id"] = row.Type == "光锥" ? "23000" : "1308",
                ["count"] = "1", ["time"] = "2026-12-20 12:00:00", ["name"] = row.Name, ["lang"] = "zh-cn", ["item_type"] = row.Type,
                ["rank_type"] = row.Rank.ToString(System.Globalization.CultureInfo.InvariantCulture), ["id"] = row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
        }
        return new JsonObject
        {
            ["retcode"] = 0, ["message"] = "OK",
            ["data"] = new JsonObject { ["page"] = "1", ["size"] = "20", ["list"] = list, ["region"] = "prod_gf_cn", ["region_time_zone"] = 8 },
        }.ToJsonString();
    }

    private static (long Id, string Name, int Rank, string Type) Row(int poolIndex, int sequence)
    {
        var pool = PoolOrder[poolIndex];
        var type = pool is "12" or "22" ? "光锥" : "角色";
        var rank = sequence == 21 ? 5 : sequence % 3 == 0 ? 4 : sequence % 3 == 1 ? 3 : 4;
        var name = pool switch { "11" => "角色活动五星", "12" => "光锥活动五星", "1" => "常驻角色", "2" => "新手角色", "21" => "联动角色五星", _ => "联动光锥五星" };
        return (IdFor(poolIndex, sequence), name, rank, type);
    }

    private static GachaLinkInfo ParsedLink(string url)
    {
        Check(GachaShareLink.TryParse("hsr", url, out var link, out var error), "fixture HSR link parses: " + error);
        return link;
    }

    private static string TempDir() => Path.Combine(Path.GetTempPath(), "checkinhub-hsr-" + Guid.NewGuid().ToString("N"));
    private static void Cleanup(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

    private sealed record Captured(string RawUrl, string Path, Dictionary<string, string> Query);

    private sealed class MockHsr : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _loop;
        private readonly Func<Captured, string> _responder;
        public readonly List<Captured> Requests = new();
        public readonly string BaseUrl;
        public MockHsr(Func<Captured, string> responder)
        {
            _responder = responder;
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loop = Task.Run(LoopAsync);
        }
        private async Task LoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try { context = await _listener.GetContextAsync(); } catch { return; }
                try
                {
                    var raw = context.Request.RawUrl ?? string.Empty;
                    var query = ParseQuery(context.Request.Url?.Query ?? raw);
                    var captured = new Captured(raw, context.Request.Url?.AbsolutePath ?? string.Empty, query);
                    lock (Requests) Requests.Add(captured);
                    var bytes = Encoding.UTF8.GetBytes(_responder(captured));
                    context.Response.StatusCode = 200;
                    context.Response.ContentType = "application/json; charset=utf-8";
                    context.Response.ContentLength64 = bytes.Length;
                    await context.Response.OutputStream.WriteAsync(bytes);
                    context.Response.Close();
                }
                catch { try { context.Response.Abort(); } catch { } }
            }
        }
        private static Dictionary<string, string> ParseQuery(string raw)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var query = raw.StartsWith("?", StringComparison.Ordinal) ? raw[1..] : raw;
            foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var equal = part.IndexOf('=');
                var key = Uri.UnescapeDataString(equal >= 0 ? part[..equal] : part);
                var value = Uri.UnescapeDataString(equal >= 0 ? part[(equal + 1)..] : string.Empty);
                result[key] = value;
            }
            return result;
        }
        public void Dispose()
        {
            try { _listener.Stop(); _listener.Close(); } catch { }
            try { _loop.Wait(2000); } catch { }
        }
    }

    private static HsrGachaEndpointConfig Config(MockHsr server) => new() { ChinaBaseUrl = server.BaseUrl, OverseasBaseUrl = server.BaseUrl, PageSpacingMs = 0, PoolSpacingMs = 0 };

    public static void Run(Action<string, Action> run)
    {
        run("R29 HSR catalog/protocol: six official pools, only normal pools use normal endpoint, strict transport-independent URL rules", () =>
        {
            var rule = GachaGameCatalog.Get("hsr")!;
            Equal("11,12,1,2,21,22", string.Join(",", rule.Pools.Select(p => p.PoolType)), "six official core warp codes");
            foreach (var p in rule.Pools) Equal(p.PoolType, GachaGameCatalog.NormalizePoolType("hsr", p.PoolType), "HSR codes are canonical");
            Equal("角色活动跃迁", GachaGameCatalog.PoolLabel("hsr", "11"), "character label");
            Equal("光锥活动跃迁", GachaGameCatalog.PoolLabel("hsr", "12"), "light cone label");
            Equal("常驻跃迁", GachaGameCatalog.PoolLabel("hsr", "1"), "standard label");
            Equal("新手跃迁", GachaGameCatalog.PoolLabel("hsr", "2"), "departure label");
            Equal("角色联动跃迁", GachaGameCatalog.PoolLabel("hsr", "21"), "collaboration character label");
            Equal("光锥联动跃迁", GachaGameCatalog.PoolLabel("hsr", "22"), "collaboration light cone label");
            Equal(90, GachaGameCatalog.HardPity("hsr", "21"), "collaboration character ceiling");
            Equal(80, GachaGameCatalog.HardPity("hsr", "22"), "collaboration cone ceiling");
            Check(!rule.Pools.Single(p => p.PoolType == "21").IsCharacterEvent, "collab role never treated as ordinary 50/50 banner");
            Check(rule.Pools.Single(p => p.PoolType == "11").IsCharacterEvent, "ordinary character event still gets 50/50 analysis");
            foreach (var normal in new[] { "11", "12", "1", "2" }) Check(!HsrGachaProtocol.IsCollaborationPool(normal) && HsrGachaProtocol.ApiSuffix(normal) == "/common/hkrpg_gacha_record/api/getGachaLog", "regular pool uses regular API: " + normal);
            foreach (var collab in new[] { "21", "22" }) Check(HsrGachaProtocol.IsCollaborationPool(collab) && HsrGachaProtocol.ApiSuffix(collab) == "/common/hkrpg_gacha_record/api/getLdGachaLog", "collaboration uses dedicated link API: " + collab);
            Check(!GachaLoginService.SupportsDirectLogin("hsr") && GachaLoginService.GameBizFor("hsr") == null, "HSR is never routed through proven-incompatible stoken issuance");

            var cfg = new HsrGachaEndpointConfig();
            var link = new GachaLinkInfo { GameKey = "hsr", AuthKey = "a+b/c==", Query = { new("authkey", Uri.EscapeDataString("a+b/c==")), new("game_biz", "hkrpg_cn"), new("region", "prod_gf_cn"), new("page", "99"), new("gacha_type", "1") } };
            var cn = HsrGachaProtocol.BuildPageUrl(cfg, false, link, "21", 2, 20, "123456");
            Check(cn.StartsWith("https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getLdGachaLog?", StringComparison.Ordinal), "CN collab official endpoint");
            Contains(cn, "authkey=a%2Bb%2Fc%3D%3D", "authkey reencoded once");
            Contains(cn, "game_biz=hkrpg_cn", "verified game biz forwarded");
            Contains(cn, "&gacha_type=21&page=2&size=20&end_id=123456", "caller owns pool/page/size/cursor suffix");
            NotContains(cn, "page=99", "original pagination stripped");
            Equal(1, System.Text.RegularExpressions.Regex.Matches(cn, "gacha_type=").Count, "server input cannot inject extra pool");
            var os = HsrGachaProtocol.BuildPageUrl(cfg, true, link, "12", 1, 20, "0");
            Check(os.StartsWith("https://public-operation-hkrpg-sg.hoyoverse.com/common/hkrpg_gacha_record/api/getGachaLog?", StringComparison.Ordinal), "overseas uses sg official host");
            var collab22 = HsrGachaProtocol.BuildPageUrl(cfg, false, link, "22", 1, 20, "0");
            Check(collab22.StartsWith("https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getLdGachaLog?", StringComparison.Ordinal) && collab22.EndsWith("&gacha_type=22&page=1&size=20&end_id=0", StringComparison.Ordinal), "cone collab also dedicated entry");
        });

        run("R29 HSR share link: literal plus survives, HTML amp restored, pagination removed, HSR and global routing identified", () =>
        {
            var raw = "https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=abc+def/==&amp;authkey_ver=1&amp;sign_type=2&amp;auth_appid=webview_gacha&amp;lang=zh-cn&amp;game_biz=hkrpg_cn&amp;region=prod_gf_cn&amp;game_version=4.0&amp;gacha_id=abc123&amp;gacha_type=11&amp;page=9&amp;size=5&amp;end_id=stale";
            var link = ParsedLink(raw);
            Equal("abc+def/==", link.AuthKey, "raw base64 plus/slash/padding intact");
            var encoded = link.Query.ToDictionary(kv => kv.Key, kv => kv.Value);
            Equal(Uri.EscapeDataString("abc+def/=="), encoded["authkey"], "literal plus escapes as %2B not %20");
            Check(!encoded.ContainsKey("page") && !encoded.ContainsKey("end_id") && !encoded.ContainsKey("gacha_type") && !encoded.ContainsKey("size"), "stale pagination not inherited");
            Equal("abc123", encoded["gacha_id"], "HSR gacha_id forwarded for link endpoint");
            Check(!link.Overseas, "CN host stays CN");
            var os = ParsedLink("https://public-operation-hkrpg-sg.hoyoverse.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=" + Uri.EscapeDataString("abc+def/==") + "&game_biz=hkrpg_global&region=prod_gf_cn&lang=en-us");
            Check(os.Overseas && os.AuthKey == "abc+def/==", "hoyoverse host selects OS endpoint, encoded plus decoded once");
            Check(!GachaShareLink.TryParse("genshin", raw, out _, out var mismatch) && mismatch.Contains("星穹铁道"), "HSR link cannot be read under Genshin");
        });

        run("R29 HSR page parser: maps official row fields strictly, distinguishes empty from malformed, rejects any inconsistent page atomically", () =>
        {
            var good = Page("21", (123456789012345678, "联动角色甲", 5, "角色"), (123456789012345677, "四星光锥", 4, "光锥"), (123456789012345676, "三星光锥", 3, "光锥"));
            var parsed = HsrGachaProtocol.ParsePage(JsonNode.Parse(good), "21", Uid, "0", new HashSet<string> { "123456789012345677" });
            Check(parsed.Status == HsrPageParseStatus.Ok && parsed.Records.Count == 3 && parsed.HitExisting, "valid page mapped and existing boundary detected");
            Equal(Uid, parsed.Uid, "uid bound"); Equal("prod_gf_cn", parsed.Region, "region retained"); Equal("123456789012345676", parsed.LastId, "last numeric cursor");
            Equal("联动角色甲", parsed.Records[0].Name, "name"); Equal(5, parsed.Records[0].Rank, "rank"); Equal("角色", parsed.Records[0].ItemType, "item type");
            Equal("21", parsed.Records[0].PoolType, "pool forced from requested official pool"); Equal("21", parsed.Records[1].PoolType, "second row same pool");
            Equal("1308", parsed.Records[0].ResourceId, "item id retained for artwork"); Equal(Uid, parsed.Records[2].Uid, "row uid");
            var empty = HsrGachaProtocol.ParsePage(JsonNode.Parse(Page("22")), "22", null, "0");
            Check(empty.Status == HsrPageParseStatus.Empty && empty.Records.Count == 0, "retcode0 data.list[] is legitimate empty pool");
            var bad = new Dictionary<string, string>
            {
                ["retcode nonzero"] = """{"retcode":-1,"message":"bad","data":{"list":[]}}""",
                ["no data"] = """{"retcode":0,"message":"OK"}""",
                ["data null"] = """{"retcode":0,"data":null}""",
                ["list missing"] = """{"retcode":0,"data":{}}""",
                ["list wrong type"] = """{"retcode":0,"data":{"list":"bad"}}""",
                ["row not object"] = """{"retcode":0,"data":{"list":[1]}}""",
            };
            foreach (var pair in bad) Equal(HsrPageParseStatus.Malformed, HsrGachaProtocol.ParsePage(JsonNode.Parse(pair.Value), "11", null, "0").Status, "malformed: " + pair.Key);

            var mutations = new (string Label, Action<JsonObject> Mutate)[]
            {
                ("non-numeric id", r => r["id"] = "12x"),
                ("zero id", r => r["id"] = "0"),
                ("wrong gacha_type", r => r["gacha_type"] = "12"),
                ("non-digit gacha_type", r => r["gacha_type"] = "1x"),
                ("missing uid", r => r.Remove("uid")),
                ("bad rank", r => r["rank_type"] = "2"),
                ("non-digit rank", r => r["rank_type"] = "5x"),
                ("bad time", r => r["time"] = "2026/12/20"),
                ("empty name", r => r["name"] = " "),
                ("missing item_type", r => r.Remove("item_type")),
                ("missing item id", r => r.Remove("item_id")),
            };
            foreach (var mutation in mutations)
            {
                var root = JsonNode.Parse(Page("11", (500, "甲", 5, "角色")))!.AsObject();
                mutation.Mutate(root["data"]!.AsObject()["list"]!.AsArray()[0]!.AsObject());
                var wrong = HsrGachaProtocol.ParsePage(root, "11", null, "0");
                Check(wrong.Status == HsrPageParseStatus.Malformed && wrong.Records.Count == 0 && wrong.Error.Length > 0, "row validation: " + mutation.Label);
            }
            var mixed = JsonNode.Parse(Page("21", (500, "甲", 5, "角色"), (499, "乙", 4, "光锥")))!.AsObject();
            mixed["data"]!["list"]![1]!["uid"] = "999999999";
            Check(HsrGachaProtocol.ParsePage(mixed, "21", null, "0").Records.Count == 0, "mixed-uid page rejected whole");
            var duplicateId = JsonNode.Parse(Page("21", (500, "甲", 5, "角色"), (500, "乙", 4, "光锥")));
            Check(HsrGachaProtocol.ParsePage(duplicateId, "21", null, "0").Status == HsrPageParseStatus.Malformed, "duplicate/non-decreasing cursor rejected");
            var badSecond = JsonNode.Parse(Page("21", (501, "甲", 5, "角色"), (500, "乙", 4, "光锥")))!.AsObject();
            badSecond["data"]!["list"]![1]!["time"] = "not-a-time";
            Check(HsrGachaProtocol.ParsePage(badSecond, "21", null, "0").Records.Count == 0, "later bad row discards earlier rows of same page");
            var stale = HsrGachaProtocol.ParsePage(JsonNode.Parse(Page("21", (500, "甲", 5, "角色"))), "21", null, "500");
            Check(stale.Status == HsrPageParseStatus.Malformed, "cursor not strictly older rejected");
        });

        run("R29 HSR real HTTP client: all six pools sequentially fetched, regular/collab endpoints route correctly, 20-row pages follow official cursor", () =>
        {
            using var server = new MockHsr(req =>
            {
                var pool = req.Query.GetValueOrDefault("gacha_type", string.Empty);
                var page = int.TryParse(req.Query.GetValueOrDefault("page"), out var p) ? p : 0;
                var cursor = req.Query.GetValueOrDefault("end_id", string.Empty);
                var isCollab = pool is "21" or "22";
                if ((isCollab && req.Path != HsrGachaProtocol.CollaborationApiSuffix) || (!isCollab && req.Path != HsrGachaProtocol.RegularApiSuffix))
                    return Page(pool); // wrong endpoint pretends no records, so routing mistakes cannot pass
                var index = Array.IndexOf(PoolOrder, pool);
                if (index < 0) return """{"retcode":-2,"message":"unexpected pool"}""";
                if (pool == "11")
                {
                    if (page == 1) return Page(pool, Enumerable.Range(0, 20).Select(i => Row(index, 21 - i)).ToArray());
                    if (page == 2 && cursor == IdFor(index, 2).ToString()) return Page(pool, Row(index, 1));
                    return Page(pool);
                }
                return page == 1 ? Page(pool, Row(index, 1)) : Page(pool);
            });
            var url = "https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=abc+def/==&authkey_ver=1&sign_type=2&auth_appid=webview_gacha&lang=zh-cn&game_biz=hkrpg_cn&region=prod_gf_cn&gacha_id=grp-1&plat_type=pc&timestamp=1700000000&gacha_type=11&page=8&end_id=stale";
            var link = ParsedLink(url);
            var client = new GachaClient(hsr: Config(server));
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var first = client.FetchAsync("hsr", link, new HashSet<string>(), cts.Token).GetAwaiter().GetResult();
            Check(first.State == GachaFetchState.Ok && first.Records.Count == 26 && first.Uid == Uid, $"first fetch complete: state={first.State} count={first.Records.Count} msg={first.Message}");
            Equal(7, server.Requests.Count, "pool11 two pages + other five one page");
            Equal("11:1:0,11:2:" + IdFor(0, 2) + ",12:1:0,1:1:0,2:1:0,21:1:0,22:1:0", string.Join(",", server.Requests.Select(r => $"{r.Query["gacha_type"]}:{r.Query["page"]}:{r.Query["end_id"]}")), "client-owned order, pool codes and cursor chain");
            foreach (var request in server.Requests)
            {
                Equal("abc+def/==", request.Query["authkey"], "authkey survives wire roundtrip");
                Contains(request.RawUrl, "authkey=abc%2Bdef%2F%3D%3D", "literal plus encoded on wire");
                Equal("hkrpg_cn", request.Query["game_biz"], "official biz forwarded"); Equal("prod_gf_cn", request.Query["region"], "region forwarded");
                Equal("grp-1", request.Query["gacha_id"], "HSR auxiliary query forwarded"); Equal("20", request.Query["size"], "page size 20");
                Equal("webview_gacha", request.Query["auth_appid"], "official auth app id untouched");
                Equal("1", request.Query["authkey_ver"], "auth key version forwarded");
            }
            var counts = first.Records.GroupBy(r => r.PoolType).ToDictionary(g => g.Key, g => g.Count());
            Equal("11=21,12=1,1=1,2=1,21=1,22=1", string.Join(",", PoolOrder.Select(p => p + "=" + counts.GetValueOrDefault(p))), "records preserved under each requested pool");
            Check(first.Records.All(r => r.Uid == Uid && r.ResourceId.Length > 0), "all records bound to single account with item ids");
        });

        run("R29 HSR service persistence: six pools saved once, incremental stops at existing ids, new collab pull appends only the new record", () =>
        {
            var dir = TempDir();
            var withNew = false;
            try
            {
                using var server = new MockHsr(req =>
                {
                    var pool = req.Query.GetValueOrDefault("gacha_type", string.Empty);
                    var index = Array.IndexOf(PoolOrder, pool);
                    var expectedPath = pool is "21" or "22" ? HsrGachaProtocol.CollaborationApiSuffix : HsrGachaProtocol.RegularApiSuffix;
                    if (index < 0 || req.Path != expectedPath) return Page(pool);
                    if (pool == "22" && withNew) return Page(pool, Row(index, 2), Row(index, 1));
                    return Page(pool, Row(index, 1));
                });
                var link = ParsedLink("https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=" + Uri.EscapeDataString("abc+def/==") + "&game_biz=hkrpg_cn&region=prod_gf_cn");
                var service = new GachaService(new GachaRecordStore(dir), new GachaClient(hsr: Config(server)));
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var first = service.FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Check(first.State == GachaFetchState.Ok && first.AddedCount == 6 && first.TotalCount == 6 && first.Summary != null, $"confirmed full read: state={first.State} added={first.AddedCount} msg={first.Message}");
                Equal("11,12,1,2,21,22", string.Join(",", first.Summary!.Pools.Select(p => p.PoolType)), "all six pools visible in local analysis");
                Equal("角色联动跃迁", first.Summary.Pools.Single(p => p.PoolType == "21").Label, "collab role label persisted into summary");
                Equal(6, server.Requests.Count, "one request per pool");
                var stored = service.Store.Load("hsr", Uid)!;
                Check(stored.Complete && stored.Records.Count == 6 && stored.Records.All(r => r.Rank is >= 3 and <= 5), "full success stores records and marks complete");
                var rawSaved = string.Join("\n", Directory.GetFiles(dir).Select(File.ReadAllText));
                Check(!rawSaved.Contains("authkey", StringComparison.OrdinalIgnoreCase) && !rawSaved.Contains("http", StringComparison.OrdinalIgnoreCase) && !rawSaved.Contains("grp-", StringComparison.OrdinalIgnoreCase), "local record file never contains link/query secrets");

                var second = service.FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Check(second.State == GachaFetchState.Ok && second.AddedCount == 0 && second.TotalCount == 6, "repeat read is deduped by official record id");
                Equal(12, server.Requests.Count, "incremental complete checkpoint still checks each of six pools but stops on boundary");
                Check(service.Store.Load("hsr", Uid)!.Complete, "complete stays true after clean duplicate-only pass");

                withNew = true;
                var third = service.FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Check(third.State == GachaFetchState.Ok && third.AddedCount == 1 && third.TotalCount == 7, $"new collab cone appended: state={third.State} added={third.AddedCount} total={third.TotalCount} msg={third.Message}");
                stored = service.Store.Load("hsr", Uid)!;
                Check(stored.Complete && stored.Records.Any(r => r.PoolType == "22" && r.Id == IdFor(5, 2).ToString()) && stored.Records.Count(r => r.PoolType == "22") == 2, "new collab record stored under pool22; prior five-star/other records kept");
                Equal("光锥联动跃迁", GachaGameCatalog.PoolLabel("hsr", stored.Records.Single(r => r.Id == IdFor(5, 2).ToString()).PoolType), "new record appears in collab cone analysis pool");
            }
            finally { Cleanup(dir); }
        });

        run("R29 HSR failure semantics: per-pool error never looks empty/success; partial rows survive incomplete, retry fills gaps, malformed/auth failure never fabricates records", () =>
        {
            var dir = TempDir();
            var mode = "partial";
            try
            {
                using var server = new MockHsr(req =>
                {
                    var pool = req.Query.GetValueOrDefault("gacha_type", string.Empty);
                    var index = Array.IndexOf(PoolOrder, pool);
                    var expectedPath = pool is "21" or "22" ? HsrGachaProtocol.CollaborationApiSuffix : HsrGachaProtocol.RegularApiSuffix;
                    if (index < 0 || req.Path != expectedPath) return Page(pool);
                    if (mode == "partial" && pool == "22") return """{"retcode":-1,"message":"mock service unavailable"}""";
                    if (mode == "malformed" && pool == "11") return """{"retcode":0,"message":"OK","data":{"list":[{"id":"invalid"}]}}""";
                    return Page(pool, Row(index, 1));
                });
                var link = ParsedLink("https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=" + Uri.EscapeDataString("abc+def/==") + "&game_biz=hkrpg_cn&region=prod_gf_cn");
                var service = new GachaService(new GachaRecordStore(dir), new GachaClient(hsr: Config(server)));
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var partial = service.FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Check(partial.State == GachaFetchState.Error && partial.AddedCount == 5 && partial.TotalCount == 5, $"partial failure is Error, not Ok/Empty: state={partial.State} added={partial.AddedCount}");
                Contains(partial.Message, "光锥联动跃迁读取失败", "failed pool named"); Contains(partial.Message, "未完整同步", "not presented as all complete");
                Equal(6, server.Requests.Count, "failure of one pool is recorded but remaining pools still attempted");
                var stored = service.Store.Load("hsr", Uid)!;
                Check(!stored.Complete && stored.Records.Count == 5 && stored.Records.All(r => r.PoolType != "22"), "only real rows saved; completeness false; failed pool not filled with fake empty rows");

                mode = "all";
                var recovered = service.FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Check(recovered.State == GachaFetchState.Ok && recovered.AddedCount == 1 && recovered.TotalCount == 6, $"retry uses full history because prior partial, fills gap: state={recovered.State} added={recovered.AddedCount} msg={recovered.Message}");
                Check(service.Store.Load("hsr", Uid)!.Complete && server.Requests.Count == 12, "clean retry marks complete without duplicating prior five");
                var snapshotCount = service.Store.Load("hsr", Uid)!.Records.Count;

                mode = "malformed";
                var bad = service.FetchWithLinkAsync("hsr", link, cts.Token).GetAwaiter().GetResult();
                Check(bad.State == GachaFetchState.Error && bad.Summary != null, $"malformed pool is an explicit Error even though old local summary exists: state={bad.State}");
                Contains(bad.Message, "角色活动跃迁返回的数据无法校验", "malformed pool named");
                stored = service.Store.Load("hsr", Uid)!;
                Check(!stored.Complete && stored.Records.Count == snapshotCount, "existing six records kept intact, completeness withdrawn after unverifiable response");
            }
            finally { Cleanup(dir); }

            foreach (var (emptyMode, expectedState, expectedCopy) in new[] { ("empty", GachaFetchState.Empty, "未读取到跃迁记录"), ("expired", GachaFetchState.AuthKeyExpired, "过期或无效") })
            {
                var emptyDir = TempDir();
                try
                {
                    using var mock = new MockHsr(req => emptyMode == "expired" ? """{"retcode":-101,"message":"authkey timeout"}""" : Page(req.Query.GetValueOrDefault("gacha_type", "11")));
                    var service = new GachaService(new GachaRecordStore(emptyDir), new GachaClient(hsr: Config(mock)));
                    var link = ParsedLink("https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=k&game_biz=hkrpg_cn&region=prod_gf_cn");
                    var outcome = service.FetchWithLinkAsync("hsr", link, CancellationToken.None).GetAwaiter().GetResult();
                    Check(outcome.State == expectedState && outcome.Summary == null && outcome.TotalCount == 0, $"{emptyMode}: honest non-success state={outcome.State}");
                    Contains(outcome.Message, expectedCopy, "actionable explanation: " + emptyMode);
                    Check(!Directory.Exists(emptyDir) || Directory.GetFiles(emptyDir).Length == 0, $"{emptyMode}: no local record/complete marker fabricated");
                    if (emptyMode == "expired") Equal(1, mock.Requests.Count, "expired authorization stops further calls");
                }
                finally { Cleanup(emptyDir); }
            }
        });


        run("R33 gacha methods UI: Genshin and ZZZ login direct is a full-size primary peer method; HSR official link reader is prominent, honest and wired to dedicated protocol", () =>
        {
            var loginUi = Source("src/CheckinHub.Android/MainActivity.GachaLogin.cs");
            var gachaUi = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var guide = Source("src/CheckinHub.Android/MainActivity.GachaGuide.cs");
            Check(GachaLoginService.SupportsDirectLogin("genshin") && GachaLoginService.SupportsDirectLogin("zzz"), "both login methods backed by existing supported service");
            Contains(loginUi, """登录直读", Resource.Drawable.ic_log_in, ButtonKind.Primary, small: true)""", "full-width primary button carries 登录直读");
            Contains(loginUi, "new AuroraButton(this, ", "primary button constructed through shared AuroraButton");
            Contains(loginUi, "new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(10) }", "same full-row 42dp form as peer methods below");
            NotContains(loginUi, "caption", "no tiny caption/header treatment left");
            NotContains(loginUi, "扫码登录读取", "QR login is no longer hidden behind a differently named smaller header");
            NotContains(loginUi, "星铁暂不支持登录直读", "no stray small HSR limitation header");
            Contains(loginUi, "if (GachaLoginService.SupportsDirectLogin(rule.GameKey))", "generic shared implementation covers Genshin and ZZZ identically");
            Contains(loginUi, "已登录 · {candidates[0].Account.DisplayName} · UID {candidates[0].Role.Uid} · 点按直接读取", "saved session status secondary to main method");
            Contains(loginUi, "登录成功会加密保存完整账号", "no-session helper explains the shared persisted full login without competing as heading");
            Contains(loginUi, "ShowAddMethodDialog(Community.MiHoYo, null)", "missing login opens full shared chooser");
            Contains(loginUi, "登录成功会加密保存完整账号", "gacha login persists full credentials and refreshes roles");
            Check(!loginUi.Contains("AuthorizeGachaFromQrAsync", StringComparison.Ordinal) && !loginUi.Contains("PutString", StringComparison.Ordinal), "removed transient gacha-only authorization; UI never writes prefs directly");

            NotContains(gachaUi, "云游戏自动读取", "HSR cloud auto-read entry removed");
            NotContains(gachaUi, "StartHsrCloudImport", "HSR cloud session is not reachable from product UI");
            Contains(gachaUi, "AppendHsrOfficialReadMethods(importPanel, rule);", "HSR page offers official warp stats reusing saved login");
            Contains(gachaUi, "OpenHsrOfficialMiniProgramQuery()", "HSR page offers only explicit WeChat query handoff");
            var protocol = Source("src/CheckinHub.Core/Services/HsrGachaProtocol.cs");
            var client = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            Contains(protocol, "https://public-operation-hkrpg.mihoyo.com", "official CN host centralized");
            Contains(protocol, "https://public-operation-hkrpg-sg.hoyoverse.com", "official OS host centralized");
            Contains(protocol, "/common/hkrpg_gacha_record/api/getLdGachaLog", "verified dedicated collaboration path");
            Contains(client, "if (rule.GameKey == \"hsr\")\n            return await FetchHsrAsync", "GachaClient routes HSR to dedicated implementation");
            Contains(client, "HsrGachaProtocol.BuildPageUrl(_hsr, link.Overseas, link, pool.PoolType, page, PageSize, endId)", "official URL builder and cursor wired");
            Contains(client, "failed = true;\n                    if (firstError.Length == 0)", "failed pool marks overall incomplete");
            var fetchHead = client[..client.IndexOf("private static string MiHoYoGachaBase", StringComparison.Ordinal)];
            Check(fetchHead.IndexOf("FetchHsrAsync", StringComparison.Ordinal) < fetchHead.IndexOf("return await FetchMiHoYoAsync", StringComparison.Ordinal), "HSR branch returns before generic MiHoYo fetch");
        });
    }
}
