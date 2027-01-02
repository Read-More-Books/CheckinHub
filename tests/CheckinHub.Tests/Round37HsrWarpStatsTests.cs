using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.10：星铁官方跃迁统计（路线 A）协议、复用登录态不重复登录、有界重试与脱敏存储。</summary>
internal static class Round37HsrWarpStatsTests
{
    private const string Uid = "100000002";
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
    private static void Sync(Func<Task> test) => test().GetAwaiter().GetResult();

    private static AccountRecord Account(string cookie = "ltuid=100000002; cookie_token=base-token; ltoken=base-ltoken", string? stoken = "stoken-xyz")
    {
        var account = new AccountRecord { Community = Community.MiHoYo, DisplayName = "测试米游社账号", Identity = "100000002" };
        if (!string.IsNullOrEmpty(cookie)) account.Secrets["cookie"] = cookie;
        if (!string.IsNullOrEmpty(stoken)) account.Secrets["stoken"] = stoken!;
        account.Roles.Add(new RoleInfo { Game = "崩坏：星穹铁道", GameKey = "hkrpg_cn", Name = "测试开拓者", Uid = Uid, Region = "prod_gf_cn" });
        return account;
    }

    private static JsonObject Item(string id, string name, string type = "角色", int rarity = 5) => new()
    {
        ["item_id"] = id, ["name"] = name, ["icon"] = "icon.png", ["big_icon"] = "big.png", ["item_type"] = type, ["rarity"] = rarity,
    };

    private static JsonObject Envelope(JsonNode data) => new() { ["retcode"] = 0, ["message"] = "OK", ["data"] = data };

    private static string BriefJson() => Envelope(new JsonObject
    {
        ["version_id"] = 123,
        ["items"] = new JsonArray(
            new JsonObject { ["item"] = Item("1308", "测试UP角色"), ["count"] = 2 },
            new JsonObject { ["item"] = Item("23001", "测试联动光锥", "光锥"), ["count"] = 1 }),
    }).ToJsonString();

    private static string PoolStatJson(string gachaTypeKey)
    {
        var cards = new JsonArray();
        if (gachaTypeKey == "GachaType_AvatarUp")
        {
            cards.Add(new JsonObject
            {
                ["gacha_id"] = "2001", ["version"] = "3.0", ["pool_name"] = "测试角色活动池", ["total_count"] = 120, ["up_count"] = 1,
                ["up_item"] = Item("1308", "测试UP角色"),
            });
        }
        else if (gachaTypeKey == "GachaType_Standard")
        {
            cards.Add(new JsonObject
            {
                ["gacha_id"] = "1001", ["version"] = "1.0", ["pool_name"] = "常驻跃迁", ["total_count"] = 40, ["up_count"] = 0, ["up_item"] = null,
            });
        }
        return Envelope(new JsonObject { ["cards"] = cards }).ToJsonString();
    }

    private static JsonObject FiveRow(string id, string name, string type, bool? isUp, int count)
    {
        var row = new JsonObject { ["id"] = id, ["uuid"] = "uuid-" + id, ["item"] = Item("id-" + id, name, type), ["gacha_count"] = count };
        if (isUp.HasValue) row["is_up"] = isUp.Value;
        return row;
    }

    private static JsonObject PityRow(int count) => new() { ["got_item"] = false, ["gacha_count"] = count };

    private static string FiveStarJson(string gachaTypeKey, string? versionId, string? maxId)
    {
        var list = new JsonArray();
        bool hasMore = false;
        var nextMax = "0";
        if (gachaTypeKey == "GachaType_AvatarUp")
        {
            if (string.IsNullOrEmpty(versionId) && string.IsNullOrEmpty(maxId))
            {
                list.Add(FiveRow("9001", "新五星UP", "角色", true, 12));
                list.Add(PityRow(7));
                hasMore = true; nextMax = "100";
            }
            else if (versionId == "123" && maxId == "100")
            {
                list.Add(FiveRow("8001", "旧五星歪", "角色", false, 76));
            }
            else
            {
                return new JsonObject { ["retcode"] = -1, ["message"] = "unexpected cursor " + versionId + "/" + maxId, ["data"] = null }.ToJsonString();
            }
        }
        else if (gachaTypeKey == "GachaType_EquipmentUp")
        {
            list.Add(FiveRow("7001", "测试光锥", "光锥", true, 20));
            list.Add(PityRow(3));
        }
        else if (gachaTypeKey == "GachaType_Standard")
        {
            list.Add(PityRow(5));
        }
        return Envelope(new JsonObject { ["list"] = list, ["has_more"] = hasMore, ["version_id"] = 123, ["next_max_id"] = nextMax }).ToJsonString();
    }

    private sealed record Captured(string Method, string RawUrl, string Path, Dictionary<string, string> Query, Dictionary<string, string> Headers, string Body);
    private sealed record MockResponse(int Status, string Body, string[]? SetCookies = null);
    private sealed record MockBadge(string Token = "fresh-token", int Code = 0, string Message = "OK");

    private sealed class MockWarp : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly Task _loop;
        private readonly Func<Captured, MockResponse> _responder;
        public readonly List<Captured> Requests = new();
        public readonly string BaseUrl;
        public MockWarp(Func<Captured, MockResponse> responder)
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
                    string body;
                    using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) body = await reader.ReadToEndAsync();
                    var raw = context.Request.RawUrl ?? string.Empty;
                    var query = ParseQuery(context.Request.Url?.Query ?? raw);
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var key in context.Request.Headers.AllKeys) if (key != null) headers[key] = context.Request.Headers[key] ?? string.Empty;
                    var captured = new Captured(context.Request.HttpMethod, raw, context.Request.Url?.AbsolutePath ?? string.Empty, query, headers, body);
                    lock (Requests) Requests.Add(captured);
                    var response = _responder(captured);
                    context.Response.StatusCode = response.Status;
                    context.Response.ContentType = "application/json; charset=utf-8";
                    if (response.SetCookies != null) foreach (var cookie in response.SetCookies) context.Response.AppendHeader("Set-Cookie", cookie);
                    var bytes = Encoding.UTF8.GetBytes(response.Body);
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
        public int CountPath(string suffix) { lock (Requests) return Requests.Count(r => r.Path.EndsWith(suffix, StringComparison.Ordinal)); }
        public void Dispose()
        {
            try { _listener.Stop(); _listener.Close(); } catch { }
            try { _loop.Wait(2000); } catch { }
        }
    }

    private static HsrWarpStatsEndpointConfig Config(MockWarp server) => new()
    {
        BadgeChinaBaseUrl = server.BaseUrl, GachaChinaBaseUrl = server.BaseUrl, RequestSpacingMs = 0,
    };

    private static MockResponse DefaultResponse(Captured c, MockBadge? badge = null)
    {
        badge ??= new MockBadge();
        if (c.Path == HsrWarpStatsProtocol.BadgeLoginPath)
        {
            if (badge.Code != 0) return new MockResponse(200, new JsonObject { ["retcode"] = badge.Code, ["message"] = badge.Message, ["data"] = null }.ToJsonString());
            return new MockResponse(200, new JsonObject { ["retcode"] = 0, ["message"] = "OK", ["data"] = null }.ToJsonString(), new[]
            {
                $"e_hkrpg_token={badge.Token}; Path=/; HttpOnly", "e_lrsag=lrsag-value; Path=/", "SERVERID=srv-1; Path=/", "SERVERCORSID=cors-1; Path=/",
            });
        }
        if (c.Path == HsrWarpStatsProtocol.WarpRecordPath + "/brief") return new MockResponse(200, BriefJson());
        if (c.Path == HsrWarpStatsProtocol.WarpRecordPath + "/pool_stat")
        {
            c.Query.TryGetValue("gacha_type", out var type);
            return new MockResponse(200, PoolStatJson(type ?? string.Empty));
        }
        if (c.Path == HsrWarpStatsProtocol.WarpRecordPath + "/five_star_list")
        {
            c.Query.TryGetValue("gacha_type", out var type);
            c.Query.TryGetValue("version_id", out var version);
            c.Query.TryGetValue("max_id", out var max);
            return new MockResponse(200, FiveStarJson(type ?? string.Empty, version, max));
        }
        return new MockResponse(404, "{\"retcode\":-404,\"message\":\"not found\"}");
    }

    public static void Run(Action<string, Action> run)
    {
        run("R60 HSR official stats protocol: DS vectors, Python-style badge body, CN region mapping and strict pagination parsing", () =>
        {
            Equal("prod_gf_cn", HsrWarpStatsProtocol.ResolveChinaRegion("100000002"), "UID 1 -> official CN");
            Equal("prod_gf_cn", HsrWarpStatsProtocol.ResolveChinaRegion("200000002"), "UID 2 -> official CN");
            Equal("prod_qd_cn", HsrWarpStatsProtocol.ResolveChinaRegion("500000002"), "UID 5 -> bilibili CN");
            Equal(null, HsrWarpStatsProtocol.ResolveChinaRegion("600000002"), "overseas UID is not guessed as CN");
            Equal(null, HsrWarpStatsProtocol.ResolveChinaRegion("abc"), "invalid UID rejected");
            Equal("{\"game_biz\": \"hkrpg_cn\", \"lang\": \"zh-cn\", \"region\": \"prod_gf_cn\", \"uid\": \"100000002\"}", HsrWarpStatsProtocol.BuildBadgeLoginBody(Uid, "prod_gf_cn"), "badge body exact Python json.dumps spacing/order");
            Equal("1700000000,123456,9924653aef1afe8e87b93060ea8f5bdc", HsrWarpStatsProtocol.BuildChinaDynamicSecret(HsrWarpStatsProtocol.ChinaSalt, 1700000000, 123456, HsrWarpStatsProtocol.BuildBadgeLoginBody(Uid, "prod_gf_cn"), string.Empty), "POST DS vector");
            var query = new[] { new KeyValuePair<string, string>("uid", Uid), new KeyValuePair<string, string>("gacha_type", "GachaType_AvatarUp"), new KeyValuePair<string, string>("region", "prod_gf_cn"), new KeyValuePair<string, string>("game_biz", "hkrpg_cn") };
            Equal("gacha_type=GachaType_AvatarUp&game_biz=hkrpg_cn&region=prod_gf_cn&uid=" + Uid, HsrWarpStatsProtocol.BuildDsQuery(query), "DS query sorted by key");
            Equal("1700000000,123456,383e225addddbfb7370cd573bd60729f", HsrWarpStatsProtocol.BuildChinaDynamicSecret(HsrWarpStatsProtocol.ChinaSalt, 1700000000, 123456, string.Empty, HsrWarpStatsProtocol.BuildDsQuery(query)), "GET DS vector");

            var brief = HsrWarpStatsProtocol.ParseBrief(JsonNode.Parse(BriefJson()));
            Equal("123", brief.VersionId, "brief version");
            Equal(2, brief.Items.Count, "brief items");
            Equal("测试UP角色", brief.Items[0].Item.Name, "brief name");
            Equal("1308", brief.Items[0].Item.ItemId, "brief item id");
            Equal(2, brief.Items[0].Count, "brief count");

            var cards = HsrWarpStatsProtocol.ParsePoolStats(JsonNode.Parse(PoolStatJson("GachaType_AvatarUp")), "11");
            Equal(1, cards.Count, "pool stat parsed");
            Equal("2001", cards[0].GachaId, "pool gacha id");
            Equal(120, cards[0].TotalCount, "pool total");
            Equal(1, cards[0].UpCount, "pool up count");
            Equal("测试UP角色", cards[0].UpItem?.Name, "pool up item");
            var standardCards = HsrWarpStatsProtocol.ParsePoolStats(JsonNode.Parse(PoolStatJson("GachaType_Standard")), "1");
            Check(standardCards[0].UpItem == null, "null up_item is preserved as absent, not invented");

            var page1 = HsrWarpStatsProtocol.ParseFiveStarPage(JsonNode.Parse(FiveStarJson("GachaType_AvatarUp", null, null)), "11");
            Equal(1, page1.FiveStars.Count, "page1 one real five star");
            Equal(true, page1.FiveStars[0].IsUp, "official is_up true");
            Equal(12, page1.FiveStars[0].GachaCount, "official gacha_count");
            Equal(true, page1.PityReturned, "in-flight pity row parsed");
            Equal(7, page1.Pity, "in-flight pity count");
            Equal(true, page1.HasMore, "has_more");
            Equal("100", page1.NextMaxId, "next_max_id");
            var page2 = HsrWarpStatsProtocol.ParseFiveStarPage(JsonNode.Parse(FiveStarJson("GachaType_AvatarUp", "123", "100")), "11", "100");
            Equal(1, page2.FiveStars.Count, "page2 one older five star");
            Equal(false, page2.FiveStars[0].IsUp, "official is_up false");
            Equal(76, page2.FiveStars[0].GachaCount, "older gacha_count");
            Equal(false, page2.HasMore, "last page");
            Equal(false, page2.PityReturned, "no in-flight row on last page");

            var noUpRow = FiveStarRowWithoutIsUp();
            var unknownUp = HsrWarpStatsProtocol.ParseFiveStarPage(noUpRow, "11");
            Check(unknownUp.FiveStars[0].IsUp == null, "missing is_up stays unknown");
            Throws<HsrWarpProtocolException>(() => HsrWarpStatsProtocol.ParseFiveStarPage(JsonNode.Parse("{\"retcode\":0,\"data\":{\"list\":[],\"has_more\":true,\"version_id\":123,\"next_max_id\":\"0\"}}"), "11"), "has_more without valid cursor rejected");
            Throws<HsrWarpProtocolException>(() => HsrWarpStatsProtocol.ParseFiveStarPage(JsonNode.Parse("{\"retcode\":0,\"data\":{\"list\":[],\"version_id\":123}}"), "11"), "missing has_more rejected");
            Throws<HsrWarpProtocolException>(() => HsrWarpStatsProtocol.ParseFiveStarPage(JsonNode.Parse(FiveStarJson("GachaType_AvatarUp", null, null)), "11", "100"), "stuck cursor rejected");
            Throws<HsrWarpProtocolException>(() => HsrWarpStatsProtocol.ParseBrief(JsonNode.Parse("{\"retcode\":0,\"data\":{\"version_id\":1,\"items\":[{\"item\":{\"name\":\"x\"},\"count\":1}]}}")), "incomplete item rejected");
        });

        run("R60 HSR official stats service: first read reuses saved login once, persists encrypted badge cookie in account secrets, no repeated login", () => Sync(async () =>
        {
            using var server = new MockWarp(c => DefaultResponse(c));
            var account = Account();
            var ensureCalls = 0; var refreshCalls = 0;
            var service = new HsrWarpStatsService(Config(server));
            var first = await service.FetchAsync(account, Uid, "prod_gf_cn",
                (a, ct) => { ensureCalls++; return Task.FromResult(a.Secret("cookie")); },
                (a, ct) => { refreshCalls++; return Task.FromResult("never-used"); }, CancellationToken.None);
            Equal(HsrWarpStatsOutcome.Ok, first.Outcome, "first fetch ok: " + first.Message);
            Equal(1, first.BadgeRequestCount, "badge exchanged once on first read");
            Equal(0, first.CookieRefreshCount, "no stoken refresh needed");
            Equal(1, ensureCalls, "reused saved cookie through ensure delegate");
            Equal(0, refreshCalls, "never re-login or refresh proactively");
            Equal(1, server.CountPath("/common/badge/v1/login/account"), "one badge login request");
            Equal(14, first.WarpRequestCount, "brief + 6 pool_stat + 7 five_star_list pages");
            Equal(2, first.Snapshot!.BriefItems.Count, "brief items parsed");
            Equal("测试UP角色", first.Snapshot.BriefItems[0].Item.Name, "brief name");
            Equal(6, first.Snapshot.Types.Count, "six official pool types");
            Equal(2, first.Snapshot.Types.First(t => t.GachaType == "11").FiveStars.Count, "two pages of character five stars merged");
            Equal(7, first.Snapshot.Types.First(t => t.GachaType == "11").CurrentPity, "official current pity");
            Equal("新五星UP", first.Snapshot.Types.First(t => t.GachaType == "11").FiveStars[0].Item.Name, "newest first preserved");
            Equal(160, first.Snapshot.OfficialTotalPulls, "official total pulls from pool_stat");
            Equal(2, first.Snapshot.OfficialUpCount, "official is_up counted");
            Equal(1, first.Snapshot.OfficialOffCount, "official non-UP counted");
            Equal(3, first.Snapshot.Types.First(t => t.GachaType == "12").CurrentPity, "light cone pity");
            Equal(5, first.Snapshot.Types.First(t => t.GachaType == "1").CurrentPity, "standard pity");
            Check(first.Snapshot.Types.First(t => t.GachaType == "2").CurrentPity == null, "missing pity stays unknown, not zero");
            Check(account.Secrets.ContainsKey("hsrBadgeCookie") && account.Secret("hsrBadgeCookie").Contains("e_hkrpg_token=fresh-token"), "badge cookie cached in account secrets");
            Equal(Uid, account.Secret("hsrBadgeUid"), "badge cache bound to UID");
            Equal("prod_gf_cn", account.Secret("hsrBadgeRegion"), "badge cache bound to region");

            var badgeReq = server.Requests.First(r => r.Path.EndsWith("/common/badge/v1/login/account", StringComparison.Ordinal));
            Equal("POST", badgeReq.Method, "badge uses POST");
            Equal(HsrWarpStatsProtocol.BuildBadgeLoginBody(Uid, "prod_gf_cn"), badgeReq.Body, "badge body Python-style exact");
            var dsParts = badgeReq.Headers["DS"].Split(',');
            Equal(3, dsParts.Length, "DS three parts");
            Equal(HsrWarpStatsProtocol.BuildChinaDynamicSecret(HsrWarpStatsProtocol.ChinaSalt, long.Parse(dsParts[0]), int.Parse(dsParts[1]), badgeReq.Body, string.Empty), badgeReq.Headers["DS"], "badge DS matches sent body");
            Check(badgeReq.Headers["Cookie"].Contains("cookie_token=base-token"), "badge uses saved login cookie");
            Check(!badgeReq.Headers.ContainsKey("x-rpc-device_id"), "badge omits x-rpc-device_id");
            var statReq = server.Requests.First(r => r.Path.EndsWith("/event/rpg_gacha_record/brief", StringComparison.Ordinal));
            Check(statReq.Headers.ContainsKey("DS") && statReq.Headers.ContainsKey("x-rpc-language"), "stats carry DS and language headers");
            Check(statReq.Headers["Cookie"].Contains("e_hkrpg_token=fresh-token"), "stats use minted badge cookie");
            Check(statReq.Headers["Cookie"].Contains("cookie_token=base-token"), "stats also carry saved login cookie");
            Check(!statReq.Headers.ContainsKey("x-rpc-device_id"), "stats omit x-rpc-device_id");
            Equal("hkrpg_cn", statReq.Query["game_biz"], "stats game_biz");
            Equal("prod_gf_cn", statReq.Query["region"], "stats region");
            Equal(Uid, statReq.Query["uid"], "stats uid");
            Check(!statReq.Query.ContainsKey("lang"), "lang passed as header per genshin.py, not query");
            var poolPage = server.Requests.First(r => r.Path.EndsWith("/five_star_list", StringComparison.Ordinal) && r.Query["gacha_type"] == "GachaType_AvatarUp" && !r.Query.ContainsKey("version_id"));
            Equal("gacha_type=GachaType_AvatarUp&game_biz=hkrpg_cn&region=prod_gf_cn&uid=" + Uid, string.Join("&", poolPage.Query.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)), "first five_star page has only gacha_type extra");
            var dsGet = poolPage.Headers["DS"].Split(',');
            Equal(HsrWarpStatsProtocol.BuildChinaDynamicSecret(HsrWarpStatsProtocol.ChinaSalt, long.Parse(dsGet[0]), int.Parse(dsGet[1]), string.Empty, HsrWarpStatsProtocol.BuildDsQuery(poolPage.Query)), poolPage.Headers["DS"], "stats DS matches sorted query");

            // 第二次读取：直接复用已加密保存的统计凭证，不再请求 badge login。
            var second = await service.FetchAsync(account, Uid, "prod_gf_cn",
                (a, ct) => { ensureCalls++; return Task.FromResult(a.Secret("cookie")); },
                (a, ct) => { refreshCalls++; return Task.FromResult("never-used"); }, CancellationToken.None);
            Equal(HsrWarpStatsOutcome.Ok, second.Outcome, "second fetch ok");
            Equal(0, second.BadgeRequestCount, "second read reuses saved badge cookie without re-login");
            Equal(true, second.ReusedSavedBadge, "reuse flag visible");
            Equal(1, server.CountPath("/common/badge/v1/login/account"), "still only one badge request total");
            Equal(2, ensureCalls, "cookie delegate called per read, no account login");
            Equal(0, refreshCalls, "no refresh");
            Equal(2, server.CountPath("/event/rpg_gacha_record/brief"), "second read hit stats only");
            Check(second.Message.Contains("未重新登录", StringComparison.Ordinal), "message states no re-login");
        }));

        run("R60 HSR official stats failure bounds: stale badge re-exchanged once, invalid cookie refreshed once at most, rate/verification stop with no retry", () => Sync(async () =>
        {
            // A. 已缓存 badge 失效：只重新换取一次，然后重试当前请求一次，成功。
            using (var server = new MockWarp(c =>
            {
                if (c.Path == HsrWarpStatsProtocol.WarpRecordPath + "/brief" && c.Headers["Cookie"].Contains("e_hkrpg_token=stale-token"))
                    return new MockResponse(200, "{\"retcode\":-100,\"message\":\"未登录\",\"data\":null}");
                return DefaultResponse(c, new MockBadge("new-token"));
            }))
            {
                var account = Account();
                account.Secrets["hsrBadgeCookie"] = "e_hkrpg_token=stale-token; SERVERID=old";
                account.Secrets["hsrBadgeUid"] = Uid; account.Secrets["hsrBadgeRegion"] = "prod_gf_cn";
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn", (a, ct) => Task.FromResult(a.Secret("cookie")), null, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.Ok, result.Outcome, "stale badge recovered once");
                Equal(1, result.BadgeRequestCount, "one re-exchange");
                Equal(1, server.CountPath("/common/badge/v1/login/account"), "only one badge login");
                Equal(15, result.WarpRequestCount, "one failed brief + retried 14 successful requests = 15");
                Check(account.Secret("hsrBadgeCookie").Contains("new-token"), "new badge persisted");
            }

            // B. badge 返回未登录且 stoken 可续期：只续期一次并重试一次 badge，随后成功；不循环。
            using (var server = new MockWarp(c =>
            {
                if (c.Path == HsrWarpStatsProtocol.BadgeLoginPath)
                {
                    if (c.Headers["Cookie"].Contains("cookie_token=old-token")) return new MockResponse(200, "{\"retcode\":-100,\"message\":\"未登录\",\"data\":null}");
                    if (!c.Headers["Cookie"].Contains("cookie_token=new-token")) return new MockResponse(200, "{\"retcode\":-100,\"message\":\"未登录\",\"data\":null}");
                }
                if (c.Path.StartsWith(HsrWarpStatsProtocol.WarpRecordPath) && !c.Headers["Cookie"].Contains("e_hkrpg_token=fresh-token"))
                    return new MockResponse(200, "{\"retcode\":-100,\"message\":\"未登录\",\"data\":null}");
                return DefaultResponse(c);
            }))
            {
                var account = Account("ltuid=100000002; cookie_token=old-token; ltoken=base-ltoken");
                var refreshCalls = 0;
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn",
                    (a, ct) => Task.FromResult(a.Secret("cookie")),
                    (a, ct) => { refreshCalls++; a.Secrets["cookie"] = "ltuid=100000002; cookie_token=new-token; ltoken=new-ltoken"; return Task.FromResult(a.Secret("cookie")); }, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.Ok, result.Outcome, "cookie refresh once then badge success: " + result.Message);
                Equal(2, result.BadgeRequestCount, "initial rejected badge + one after cookie refresh");
                Equal(1, result.CookieRefreshCount, "stoken refresh used once");
                Equal(1, refreshCalls, "refresh delegate invoked once");
                Equal(2, server.CountPath("/common/badge/v1/login/account"), "two badge POSTs max");
                Check(account.Secret("cookie").Contains("cookie_token=new-token"), "refreshed cookie kept in account secrets for caller to persist");
            }

            // C. 续期后仍被拒：停止且只续期一次、badge 最多两次，不会继续请求统计。
            using (var server = new MockWarp(c => c.Path == HsrWarpStatsProtocol.BadgeLoginPath
                ? new MockResponse(200, "{\"retcode\":-100,\"message\":\"未登录\",\"data\":null}")
                : DefaultResponse(c)))
            {
                var account = Account("ltuid=100000002; cookie_token=old-token; ltoken=base-ltoken");
                var refreshCalls = 0;
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn",
                    (a, ct) => Task.FromResult(a.Secret("cookie")),
                    (a, ct) => { refreshCalls++; a.Secrets["cookie"] = "ltuid=100000002; cookie_token=new-token; ltoken=new-ltoken"; return Task.FromResult(a.Secret("cookie")); }, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.SessionExpired, result.Outcome, "still rejected -> session expired");
                Equal(1, refreshCalls, "refresh once only");
                Equal(2, result.BadgeRequestCount, "badge POST capped at 2");
                Equal(2, server.CountPath("/common/badge/v1/login/account"), "exactly two badge POSTs");
                Equal(0, result.WarpRequestCount, "no stats request after auth failed");
                Check(result.Snapshot == null, "no snapshot fabricated");
            }

            // D. 限流：立即停止、不重试、不继续其他池、不刷新 badge/cookie。
            using (var server = new MockWarp(c => c.Path.EndsWith("/brief", StringComparison.Ordinal)
                ? new MockResponse(429, "{\"retcode\":-110,\"message\":\"请求过于频繁\",\"data\":null}")
                : DefaultResponse(c)))
            {
                var account = Account(); account.Secrets["hsrBadgeCookie"] = "e_hkrpg_token=saved-token"; account.Secrets["hsrBadgeUid"] = Uid; account.Secrets["hsrBadgeRegion"] = "prod_gf_cn";
                var refreshCalls = 0;
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn", (a, ct) => Task.FromResult(a.Secret("cookie")), (a, ct) => { refreshCalls++; return Task.FromResult("x"); }, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.RateLimited, result.Outcome, "429 maps to rate limited");
                Equal(1, server.Requests.Count, "single request, no retry and no subsequent pools");
                Equal(0, refreshCalls, "rate limit never triggers refresh/login");
                Equal(0, server.CountPath("/common/badge/v1/login/account"), "no badge request");
            }

            // E. 安全验证：停止、不重试、不登录。
            using (var server = new MockWarp(c => c.Path.EndsWith("/brief", StringComparison.Ordinal)
                ? new MockResponse(200, "{\"retcode\":1034,\"message\":\"请完成验证\",\"data\":null}")
                : DefaultResponse(c)))
            {
                var account = Account(); account.Secrets["hsrBadgeCookie"] = "e_hkrpg_token=saved-token"; account.Secrets["hsrBadgeUid"] = Uid; account.Secrets["hsrBadgeRegion"] = "prod_gf_cn";
                var refreshCalls = 0;
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn", (a, ct) => Task.FromResult(a.Secret("cookie")), (a, ct) => { refreshCalls++; return Task.FromResult("x"); }, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.VerificationRequired, result.Outcome, "verification code classified");
                Equal(1, server.Requests.Count, "stops immediately");
                Equal(0, refreshCalls, "never logs in again on verification");
            }

            // F. 分页结构异常：报错且不返回半份快照，不触发登录。
            using (var server = new MockWarp(c => c.Path.EndsWith("/five_star_list", StringComparison.Ordinal) && c.Query["gacha_type"] == "GachaType_AvatarUp" && !c.Query.ContainsKey("version_id")
                ? new MockResponse(200, "{\"retcode\":0,\"message\":\"OK\",\"data\":{\"list\":[],\"has_more\":true,\"version_id\":123,\"next_max_id\":\"0\"}}")
                : DefaultResponse(c)))
            {
                var account = Account(); account.Secrets["hsrBadgeCookie"] = "e_hkrpg_token=saved-token"; account.Secrets["hsrBadgeUid"] = Uid; account.Secrets["hsrBadgeRegion"] = "prod_gf_cn";
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn", (a, ct) => Task.FromResult(a.Secret("cookie")), null, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.ProtocolError, result.Outcome, "bad pagination is protocol error");
                Check(result.Snapshot == null, "no partial snapshot returned");
                Equal(0, server.CountPath("/common/badge/v1/login/account"), "malformed data never triggers badge login");
                Check(result.Message.Contains("未覆盖上次成功统计", StringComparison.Ordinal), "message promises old snapshot kept");
            }

            // G. 无登录态：不猜测、不发请求。
            using (var server = new MockWarp(c => DefaultResponse(c)))
            {
                var account = Account(string.Empty, null);
                var result = await new HsrWarpStatsService(Config(server)).FetchAsync(account, Uid, "prod_gf_cn", null, null, CancellationToken.None);
                Equal(HsrWarpStatsOutcome.NotLoggedIn, result.Outcome, "missing cookie -> not logged in");
                Equal(0, server.Requests.Count, "no request without login state");
                Equal(HsrWarpStatsOutcome.UnsupportedRegion, (await new HsrWarpStatsService(Config(server)).FetchAsync(Account(), "600000002", "prod_official_usa", null, null, CancellationToken.None)).Outcome, "unsupported region");
                Equal(0, server.Requests.Count, "unsupported region sends nothing");
            }
        }));

        run("R60 HSR official stats storage/privacy/UI: snapshot survives offline with no credentials, candidate finder reuses saved accounts, UI copy and guide wired", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-hsr-stats-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new HsrWarpStatsStore(dir);
                var snapshot = new HsrWarpStatsSnapshot
                {
                    Uid = "100000002", Region = "prod_gf_cn", GameBiz = "hkrpg_cn", FetchedAt = new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero), BriefVersionId = "123",
                    BriefItems = new List<HsrWarpBriefItem> { new() { Item = new HsrWarpItem { ItemId = "1308", Name = "存档角色", ItemType = "角色", Rarity = 5 }, Count = 1 } },
                    Types = new List<HsrWarpTypeStats>
                    {
                        new() { GachaType = "11", GachaTypeKey = "GachaType_AvatarUp", Label = "角色活动跃迁", VersionId = "123", CurrentPity = 7, PityReturned = true,
                            FiveStars = new List<HsrWarpFiveStar> { new() { Id = "9001", Uuid = "u", GachaType = "11", VersionId = "123", IsUp = true, GachaCount = 12, Item = new HsrWarpItem { ItemId = "1308", Name = "存档角色", ItemType = "角色", Rarity = 5 } } },
                            PoolStats = new List<HsrWarpPoolStat> { new() { GachaType = "11", GachaId = "2001", Version = "3.0", PoolName = "测试池", TotalCount = 120, UpCount = 1 } } },
                    },
                };
                store.Save(snapshot);
                var loaded = store.Load("100000002");
                Check(loaded != null, "snapshot loads offline");
                Equal("100000002", loaded!.Uid, "uid kept");
                Equal(7, loaded.Types[0].CurrentPity, "pity kept offline");
                Equal(true, loaded.Types[0].FiveStars[0].IsUp, "official is_up kept offline");
                Equal("100000002", store.LoadLatest()!.Uid, "latest load");
                Equal(null, store.Load("999999999"), "other uid misses");
                var raw = File.ReadAllText(Path.Combine(dir, "hsr-official-100000002.json"));
                NotContains(raw, "e_hkrpg", "no badge token in snapshot");
                NotContains(raw, "cookie", "no cookie in snapshot");
                NotContains(raw, "stoken", "no stoken in snapshot");
                NotContains(raw, "authkey", "no authkey in snapshot");
                File.WriteAllText(Path.Combine(dir, "hsr-official-broken.json"), "{not json");
                Equal("100000002", store.LoadLatest()!.Uid, "corrupt file ignored");
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

            var profile = new AppProfile();
            var account = Account(); profile.Accounts.Add(account);
            var candidates = GachaLoginService.FindHsrOfficialStatsLogins(profile);
            Equal(1, candidates.Count, "stored MiHoYo account with HSR role is reusable");
            Equal("hsr", candidates[0].GameKey, "candidate game key");
            Equal("100000002", candidates[0].Role.Uid, "candidate role uid");
            var noCookie = Account(string.Empty, null);
            var profile2 = new AppProfile(); profile2.Accounts.Add(noCookie);
            Equal(0, GachaLoginService.FindHsrOfficialStatsLogins(profile2).Count, "accounts without saved login are not candidates");
            var kuroOnly = new AccountRecord { Community = Community.Kuro }; kuroOnly.Roles.Add(new RoleInfo { Game = "崩坏：星穹铁道", GameKey = "hkrpg_cn", Uid = Uid }); kuroOnly.Secrets["cookie"] = "x";
            var profile3 = new AppProfile(); profile3.Accounts.Add(kuroOnly);
            Equal(0, GachaLoginService.FindHsrOfficialStatsLogins(profile3).Count, "non-MiHoYo accounts are never reused");
            Equal(1, GachaLoginService.FindHsrOfficialStatsLogins(profile).Count, "no network or mutation needed");

            var statsUi = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            var gachaUi = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var guideUi = Source("src/CheckinHub.Android/MainActivity.GachaGuide.cs");
            var service = Source("src/CheckinHub.Core/Services/HsrWarpStatsService.cs");
            Contains(statsUi, "读取五星统计 · 免进游戏", "five-star stats primary action");
            Contains(statsUi, "复用已保存登录，不重新登录", "one-tap reuse copy");
            Contains(statsUi, "不用反复登录", "no repeated login explanation");
            Contains(statsUi, "不含四星/三星逐抽", "official scope explicitly disclosed");
            Contains(statsUi, "hit.IsUp == true ? \"UP\"", "UP tag");
            Contains(statsUi, "歪（非UP）", "non-UP tag");
            Contains(statsUi, "$\"已垫 {pity} 抽\"", "pity label");
            Contains(statsUi, "gacha_count", "pity source comment tied to official field");
            Contains(statsUi, "暂无垫抽数据", "missing pity is unknown");
            NotContains(gachaUi, "GachaInfoTab.Official", "standalone official tab removed in v3.12");
            Contains(gachaUi, "AppendHsrOfficialStatsSections(content, displaySettings)", "official HSR sections embedded in unified results");
            Contains(gachaUi, "(rule.GameKey == \"hsr\" && _hsrStatsSnapshot != null)", "results branch accepts official-only HSR snapshot");
            NotContains(gachaUi, "目前暂不支持通过米游社登录状态直接同步星铁抽卡记录", "old unsupported copy removed");
            Contains(guideUi, "BuildHsrFullHistoryGuide", "HSR full history guide wired");
            Contains(guideUi, "Ascent", "phone-only local capture recommendation");
            Contains(guideUi, "HoYoGet-Next", "Shizuku alternative named");
            Contains(service, "已停止且不会自动重试", "rate/verification boundaries disclosed without verbose guide copy");
            Contains(service, "if (_badgeRequests >= 2)", "badge request hard cap");
            Contains(service, "if (_cookieRefreshes == 0 && _refreshCookie != null)", "cookie refresh at most once");
            Contains(service, "if (attempt == 0 && _badgeRequests < 2)", "stats auth retry bounded once");
            NotContains(service, "task.Delay(\"", "no auto retry loop of HTTP error");
            Check(!service.Contains("x-rpc-device_id", StringComparison.Ordinal) && !statsUi.Contains("BeginQrLoginAsync", StringComparison.Ordinal), "stats path never re-opens QR login and never sends device id");
            Check(service.Contains("复用已保存登录，本次未重新登录", StringComparison.Ordinal), "success copy states reuse");
        });
    }

    private static JsonNode FiveStarRowWithoutIsUp()
    {
        var root = JsonNode.Parse("{\"retcode\":0,\"message\":\"OK\",\"data\":{\"list\":[{\"id\":\"1\",\"uuid\":\"u\",\"item\":{\"item_id\":\"1308\",\"name\":\"测试角色\",\"item_type\":\"角色\",\"rarity\":5},\"gacha_count\":12}],\"has_more\":false,\"version_id\":123,\"next_max_id\":\"0\"}}")!;
        return root;
    }

    private static void Throws<T>(Action action, string what) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        catch (Exception ex) { throw new InvalidOperationException($"{what}: expected {typeof(T).Name}, got {ex.GetType().Name}: {ex.Message}"); }
        throw new InvalidOperationException(what + ": expected exception " + typeof(T).Name);
    }
}
