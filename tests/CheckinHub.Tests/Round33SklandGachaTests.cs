using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.7：森空岛两款游戏免额外授权读取、官方记录解析、只计六星/五星、免费抽语义与长期档案往返。</summary>
internal static class Round33SklandGachaTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }

    private sealed class FakeTransport : ISklandGachaTransport
    {
        public Func<HttpMethod, string, IReadOnlyDictionary<string, string>?, string?, ApiResponse> Handler { get; set; } = (_, _, _, _) => Resp(500, "{}");
        public List<(HttpMethod Method, string Url, IReadOnlyDictionary<string, string>? Headers, string? Body)> Calls { get; } = new();
        public Task<ApiResponse> SendAsync(HttpMethod method, string url, IReadOnlyDictionary<string, string>? headers = null, string? jsonBody = null, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls.Add((method, url, headers, jsonBody));
            return Task.FromResult(Handler(method, url, headers, jsonBody));
        }
    }

    private static ApiResponse Resp(int status, string json, Dictionary<string, string>? cookies = null)
        => new() { StatusCode = status, Body = json, Cookies = cookies ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) };
    private static ApiResponse SimpleAuth(HttpMethod method, string url)
    {
        if (url.EndsWith("/user/oauth2/v2/grant", StringComparison.Ordinal)) return Resp(200, "{\"status\":0,\"data\":{\"token\":\"WEB\"}}");
        if (url.EndsWith("/account/binding/v1/u8_token_by_uid", StringComparison.Ordinal)) return Resp(200, "{\"status\":0,\"data\":{\"token\":\"U8\"}}");
        if (url.EndsWith("/user/api/role/login", StringComparison.Ordinal)) return Resp(200, "{\"status\":0,\"data\":{}}", new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["ak-user-center"] = "AKCOOKIE" });
        if (url.Contains("/account/binding/v1/binding_list", StringComparison.Ordinal)) return Resp(200, "{\"status\":0,\"data\":{\"list\":[{\"appCode\":\"endfield\",\"bindingList\":[{\"uid\":\"999000111\",\"roles\":[{\"roleId\":\"123456789\",\"serverId\":\"3\"}]}]}]}}");
        return Resp(404, "{\"code\":404,\"msg\":\"no fake route\"}");
    }
    private static string ArkRecord(string ts, int pos, string poolId, string poolName, int rarity, string name, string id) =>
        $"{{\"poolId\":\"{poolId}\",\"poolName\":\"{poolName}\",\"charId\":\"{id}\",\"charName\":\"{name}\",\"rarity\":{rarity},\"isNew\":true,\"gachaTs\":\"{ts}\",\"pos\":{pos}}}";
    private static string ArkPage(IEnumerable<string> items, bool more) => "{\"code\":0,\"data\":{\"list\":[" + string.Join(",", items) + "],\"hasMore\":" + (more ? "true" : "false") + "}}";
    private static string EfChar(string seq, string ts, string poolId, string poolName, int rarity, string name, string id, bool free = false, string kind = "draw", int? version = null)
        => $"{{\"kind\":\"{kind}\",\"nameText\":\"{name}\",\"poolId\":\"{poolId}\",\"poolName\":\"{poolName}\",{(version.HasValue ? $"\"poolVersion\":{version.Value}," : string.Empty)}\"charId\":\"{id}\",\"charName\":\"{name}\",\"rarity\":{rarity},\"isFree\":{(free ? "true" : "false")},\"isNew\":false,\"gachaTs\":\"{ts}\",\"seqId\":\"{seq}\"}}";
    private static string EfWeapon(string seq, string ts, string poolId, string rarity, string name, string id, bool includeKind = true, string kind = "draw", bool free = false)
        => $"{{\"poolId\":\"{poolId}\",\"poolName\":\"武器池\",{(includeKind ? $"\"kind\":\"{kind}\",\"isFree\":{(free ? "true" : "false")}," : string.Empty)}\"weaponId\":\"{id}\",\"weaponName\":\"{name}\",\"weaponType\":\"wpn_sword\",\"rarity\":{rarity},\"isNew\":true,\"gachaTs\":\"{ts}\",\"seqId\":\"{seq}\"}}";
    private static string EfPage(IEnumerable<string> raw, bool more) => "{\"code\":0,\"data\":{\"list\":[" + string.Join(",", raw) + "],\"hasMore\":" + (more ? "true" : "false") + "}}";
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "checkinhub-r50-" + Guid.NewGuid().ToString("N"));

    public static void Run(Action<string, Action> run)
    {
        run("R43 catalog: Arknights/Endfield are six-star top, five-star second and reuse Skland login", () =>
        {
            Equal(6, GachaGameCatalog.GameKeys.Count, "six games exposed");
            Equal("arknights", GachaGameCatalog.GameKeys[4], "Arknights key");
            Equal("endfield", GachaGameCatalog.GameKeys[5], "Endfield key");
            foreach (var key in new[] { "arknights", "endfield" })
            {
                var rule = GachaGameCatalog.Get(key)!;
                Equal(6, rule.TopRank, key + " top rarity");
                Equal(5, rule.SecondRank, key + " second rarity");
                Equal("skland", rule.AuthKind, key + " auth kind");
            }
            Equal(5, GachaGameCatalog.Get("genshin")!.TopRank, "old rules untouched sanity");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromPool("arknights", "anything"), "Arknights pulls are operators");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromPool("endfield", "rerun_wpn_aglina"), "Endfield rerun weapon pool classified by official id prefix");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromRecord("endfield", "special_1_0_1", "角色"), "Endfield operator pool");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromRecord("endfield", "unknown_future_id", "武器"), "Endfield weapon item type fallback");
        });

        run("R43 Arknights parser: categories, official fields, ms time and same-second ten-pull positions preserved", () =>
        {
            var categories = SklandGachaParser.ParseArknightsCategories(JsonNode.Parse("{\"code\":0,\"data\":[{\"id\":\"normal\",\"name\":\"标准\\n寻访\"},{\"id\":\"normal\",\"name\":\"重复\"},{\"id\":\"limit\",\"name\":\"限定寻访\"}]}"));
            Equal(2, categories.Count, "category ids deduplicated");
            Equal("标准 寻访", categories[0].Name, "category newline cleaned");
            const string ts = "1794212808237";
            var page = SklandGachaParser.ParseArknightsHistory(JsonNode.Parse(ArkPage(new[]
            {
                ArkRecord(ts, 10, "normal_1", "标准寻访", 6, "银灰", "char_172_svrash"),
                ArkRecord(ts, 9, "normal_1", "标准寻访", 5, "白面鸮", "char_102_texas"),
                ArkRecord(ts, 8, "normal_1", "标准寻访", 4, "桃金娘", "char_151_myrtle"),
            }, false)), "normal");
            Equal(3, page.Records.Count, "all official entries parsed, including lower rarities for total pulls");
            Equal(3, page.Records.Select(r => r.Id).Distinct().Count(), "same timestamp entries have different identities");
            Equal(10L, page.Records[0].Position, "position retained");
            Equal(6, page.Records[0].Rank, "six star rank retained");
            Equal(5, page.Records[1].Rank, "five star rank retained");
            Equal("银灰", page.Records[0].Name, "operator name");
            Equal("normal_1", page.Records[0].PoolType, "pool id");
            Equal("标准寻访", page.Records[0].PoolName, "pool name");
            Equal("normal", page.Records[0].Category, "category provenance");
            Equal(SklandGachaParser.FormatChinaTime(long.Parse(ts, CultureInfo.InvariantCulture)), page.Records[0].Time, "time normalized from epoch ms");
            Equal("2026-", page.Records[0].Time[..5], "fixed CN server timezone date");
            Equal(ts, page.RawLastTimestamp, "raw pagination timestamp");
            Equal(8L, page.RawLastPosition, "raw pagination position from last row");
        });

        run("R43 Endfield operators: only explicit draw events stored; free/version retained; rewards still advance raw cursor", () =>
        {
            var raw = new[]
            {
                EfChar("205", "1794212809999", "special_1_1_1", "特许寻访", 6, "莱万汀", "chr_0016_laevat", version: 2),
                EfChar("204", "1794212809999", "special_1_1_1", "特许寻访", 6, "加急赠送", "gift", free: true, kind: "gift_char"),
                EfChar("203", "1794212800000", "special_1_1_1", "特许寻访", 5, "佩丽卡", "chr_0004_pelica", free: true),
                EfChar("202", "1794212799000", "special_1_1_1", "特许寻访", 6, "无kind奖励", "reward", kind: ""),
            };
            var page = SklandGachaParser.ParseEndfieldHistory(JsonNode.Parse(EfPage(raw, true)), false, "E_CharacterGachaPoolType_Special");
            Equal(2, page.Records.Count, "only explicit draws kept; missing/empty kind excluded as well as gift");
            Equal("莱万汀", page.Records[0].Name, "six star name");
            Equal(6, page.Records[0].Rank, "six star rank");
            Equal(2, page.Records[0].PoolVersion, "poolVersion retained");
            Equal(false, page.Records[0].IsFree, "paid draw");
            Equal("角色", page.Records[0].ItemType, "operator item type");
            Equal(true, page.Records[1].IsFree, "isFree retained even on five star");
            Equal("202", page.RawLastSequence, "cursor is last raw seqId including filtered reward");
            Equal(true, page.HasMore, "hasMore retained");
            var missingKind = raw[3].Replace("\"kind\":\"\"", "\"other\":1");
            var filtered = SklandGachaParser.ParseEndfieldHistory(JsonNode.Parse(EfPage(new[] { missingKind }, false)), false, "E_CharacterGachaPoolType_Special");
            Equal(0, filtered.Records.Count, "missing kind is never treated as operator draw");
            Equal("202", filtered.RawLastSequence, "filtered-only page still has raw seq boundary");
        });

        run("R43 Endfield weapons: legacy missing kind is a draw, gift_weapon metadata excluded and stays pagination boundary", () =>
        {
            var raw = new[]
            {
                EfWeapon("900", "1794212810000", "wpn_1", "6", "艺术暴君", "wpn_0001", includeKind: false),
                EfWeapon("899", "1794212809000", "wpn_1", "5", "赠礼武器", "wpn_0002", kind: "gift_weapon"),
                EfWeapon("898", "1794212808000", "wpn_1", "5", "赠礼盒", "wpn_0003", kind: "gift_weapon_box"),
                EfWeapon("897", "1794212807000", "wpn_1", "5", "旧格式武器", "wpn_0004", includeKind: false),
            };
            var page = SklandGachaParser.ParseEndfieldHistory(JsonNode.Parse(EfPage(raw, true)), true, string.Empty);
            Equal(2, page.Records.Count, "legacy draws kept; gifts excluded");
            Equal("艺术暴君", page.Records[0].Name, "weapon name");
            Equal("wpn_1", page.Records[0].PoolType, "weapon pool id");
            Equal("武器", page.Records[0].ItemType, "weapon item type");
            Equal("897", page.RawLastSequence, "raw last seq from final draw");
            var lastGift = SklandGachaParser.ParseEndfieldHistory(JsonNode.Parse(EfPage(raw.Take(2), true)), true, string.Empty);
            Equal(1, lastGift.Records.Count, "trailing gift not stored");
            Equal("899", lastGift.RawLastSequence, "trailing gift still defines next page cursor");
            var withFreeFlag = EfWeapon("896", "1794212806000", "wpn_1", "5", "旧格式", "wpn_0005", includeKind: false).Replace("\"rarity\":5", "\"rarity\":5,\"isFree\":true");
            Equal(false, SklandGachaParser.ParseEndfieldHistory(JsonNode.Parse(EfPage(new[] { withFreeFlag }, false)), true, string.Empty).Records[0].IsFree, "weapon draws are never marked free");
        });

        run("R43 Arknights client: stored login only; exchanges website/U8 token and cookie; walks every category and pagination", () =>
        {
            var fake = new FakeTransport();
            var pages = 0;
            fake.Handler = (method, url, headers, body) =>
            {
                if (!url.Contains("/inquiry/gacha/"))
                {
                    if (body != null && url.EndsWith("/user/oauth2/v2/grant", StringComparison.Ordinal))
                    {
                        using var doc = JsonDocument.Parse(body);
                        Equal("be36d44aa36bfb5b", doc.RootElement.GetProperty("appCode").GetString()!, "CN website app code");
                        Equal("hg-secret", doc.RootElement.GetProperty("token").GetString()!, "stored login token");
                        Equal(1, doc.RootElement.GetProperty("type").GetInt32(), "website grant type");
                    }
                    return SimpleAuth(method, url);
                }
                Equal("hg-secret", headers!["X-Account-Token"], "account token header");
                Equal("U8", headers["X-Role-Token"], "role token header");
                Equal("ak-user-center=AKCOOKIE", headers["Cookie"], "website cookie from Set-Cookie");
                if (url.Contains("/cate?")) return Resp(200, "{\"code\":0,\"data\":[{\"id\":\"normal\",\"name\":\"标准寻访\"},{\"id\":\"limit\",\"name\":\"限定寻访\"}]}");
                if (url.Contains("category=normal") && !url.Contains("gachaTs="))
                {
                    pages++;
                    return Resp(200, ArkPage(new[] { ArkRecord("1794212809000", 10, "normal_new", "标准寻访", 6, "银灰", "char_1"), ArkRecord("1794212809000", 9, "normal_new", "标准寻访", 4, "桃金娘", "char_2") }, true));
                }
                if (url.Contains("category=normal") && url.Contains("gachaTs=1794212809000&pos=9"))
                {
                    pages++;
                    return Resp(200, ArkPage(new[] { ArkRecord("1794212809000", 10, "normal_new", "标准寻访", 6, "银灰", "char_1"), ArkRecord("1794212798000", 20, "normal_new", "标准寻访", 5, "白面鸮", "char_3") }, false));
                }
                if (url.Contains("category=limit") && !url.Contains("gachaTs="))
                {
                    pages++;
                    return Resp(200, ArkPage(new[] { ArkRecord("1794212700000", 1, "limited_1", "限定寻访", 6, "限定干员", "char_4") }, false));
                }
                return Resp(400, "{\"code\":400,\"msg\":\"unexpected page\"}");
            };
            var result = new SklandGachaClient(fake, TimeSpan.Zero).FetchArknightsAsync("hg-secret", "100000001", CancellationToken.None).GetAwaiter().GetResult();
            Equal(GachaFetchState.Ok, result.State, "sync state: " + result.Message);
            Equal("100000001", result.Uid, "role uid kept");
            Equal(4, result.Records.Count, "deduplicated across repeated official page row");
            Equal(3, pages, "both categories plus second normal page fetched");
            Equal(3, result.Records.Count(r => r.Category == "normal"), "normal category merged");
            Equal(1, result.Records.Count(r => r.Category == "limit"), "limited category merged");
            Check(fake.Calls.Any(c => c.Url.Contains("/account/binding/v1/u8_token_by_uid")), "used existing Egret login to derive U8");
        });

        run("R43 Arknights client: stale repeated cursor fails closed and returns no partial records", () =>
        {
            var fake = new FakeTransport();
            fake.Handler = (method, url, headers, body) =>
            {
                if (!url.Contains("/inquiry/gacha/")) return SimpleAuth(method, url);
                if (url.Contains("/cate?")) return Resp(200, "{\"code\":0,\"data\":[{\"id\":\"normal\",\"name\":\"标准寻访\"}]}");
                return Resp(200, ArkPage(new[] { ArkRecord("1794212809000", 7, "normal_new", "标准寻访", 5, "白面鸮", "char_3") }, true));
            };
            var result = new SklandGachaClient(fake, TimeSpan.Zero).FetchArknightsAsync("hg", "100000001", CancellationToken.None).GetAwaiter().GetResult();
            Equal(GachaFetchState.Error, result.State, "stuck cursor is error");
            Has(result.Message, "没有前进", "stuck cursor explained");
            Equal(0, result.Records.Count, "no partial records handed back for saving");
            Check(fake.Calls.Count(c => c.Url.Contains("/history")) == 2, "same page fetched twice proves no progress then stop");
        });

        run("R43 Arknights client: expired grant is honest and error text never echoes token", () =>
        {
            var fake = new FakeTransport { Handler = (_, _, _, _) => Resp(401, "{\"status\":1,\"msg\":\"bad hg-secret WEB U8\"}") };
            var result = new SklandGachaClient(fake, TimeSpan.Zero).FetchArknightsAsync("hg-secret", "100000001", CancellationToken.None).GetAwaiter().GetResult();
            Equal(GachaFetchState.AuthKeyExpired, result.State, "expired login classified");
            Has(result.Message, "重新登录", "actionable relogin copy");
            HasNot(result.Message, "hg-secret", "account token not leaked");
        });

        run("R43 Endfield client: resolves account-level binding UID, derives U8 token, reads five operator types plus weapon channel", () =>
        {
            var fake = new FakeTransport();
            var charTypes = new List<string>();
            var chars = new[]
            {
                EfChar("501", "1794212805000", "special_1_1_1", "特许寻访", 6, "莱万汀", "chr_0016_laevat", version: 3),
                EfChar("500", "1794212804000", "special_1_1_1", "特许寻访", 5, "佩丽卡", "chr_0004_pelica"),
                EfChar("499", "1794212803000", "special_1_1_1", "特许寻访", 5, "弧光", "chr_0007_ikut"),
            };
            var weaponPage = new[]
            {
                EfWeapon("901", "1794212802000", "wpn_1", "6", "艺术暴君", "wpn_0001"),
                EfWeapon("900", "1794212801000", "wpn_1", "5", "赠礼武器", "wpn_0002", kind: "gift_weapon"),
                EfWeapon("899", "1794212800000", "wpn_1", "5", "旧格式武器", "wpn_0003", includeKind: false),
            };
            fake.Handler = (method, url, headers, body) =>
            {
                if (!url.Contains("/api/record/"))
                {
                    if (url.EndsWith("/u8_token_by_uid", StringComparison.Ordinal))
                    {
                        Check(body!.Contains("999000111", StringComparison.Ordinal), "u8 uses outer account binding uid, not Endfield roleId");
                        Check(!body.Contains("123456789", StringComparison.Ordinal), "roleId never substituted for binding uid");
                    }
                    return SimpleAuth(method, url);
                }
                Check(headers!["User-Agent"].StartsWith("Skland/", StringComparison.Ordinal), "official web client UA");
                if (url.Contains("/api/record/char"))
                {
                    Check(url.Contains("token=U8", StringComparison.Ordinal), "derived role token used, not hg token");
                    Check(url.Contains("server_id=3", StringComparison.Ordinal), "server id passed");
                    Check(url.Contains("lang=zh-cn", StringComparison.Ordinal), "zh-cn locale");
                    Check(!url.Contains("hg-secret", StringComparison.Ordinal), "stored token never sent to record endpoint");
                    var poolType = WebUtility.UrlDecode(url.Split("pool_type=")[1].Split('&')[0]);
                    charTypes.Add(poolType);
                    return poolType == "E_CharacterGachaPoolType_Special" ? Resp(200, EfPage(chars, false)) : Resp(200, EfPage(Array.Empty<string>(), false));
                }
                if (url.Contains("/api/record/weapon"))
                {
                    Check(!url.Contains("pool_type=", StringComparison.Ordinal), "weapon records fetched from weapon channel");
                    return Resp(200, EfPage(weaponPage, false));
                }
                return Resp(404, "{}");
            };
            var result = new SklandGachaClient(fake, TimeSpan.Zero).FetchEndfieldAsync("hg-secret", "123456789", "3", CancellationToken.None).GetAwaiter().GetResult();
            Equal(GachaFetchState.Ok, result.State, "sync state: " + result.Message);
            Equal("123456789", result.Uid, "gacha stored under game role id");
            Equal(5, charTypes.Count, "all five operator gacha types requested");
            Equal("E_CharacterGachaPoolType_Standard,E_CharacterGachaPoolType_Special,E_CharacterGachaPoolType_Beginner,E_CharacterGachaPoolType_Joint,E_CharacterGachaPoolType_Rerun", string.Join(",", charTypes), "operator type order set");
            Equal(5, result.Records.Count, "3 operator draws + 2 weapon draws after gift filtering");
            Equal(3, result.Records.Count(r => r.ItemType == "角色"), "operator records");
            Equal(2, result.Records.Count(r => r.ItemType == "武器"), "weapon records");
            Equal(3, result.Records.First(r => r.Name == "莱万汀").PoolVersion, "poolVersion preserved through client");
            Equal("wpn_1", result.Records.First(r => r.Name == "艺术暴君").PoolType, "weapon pool retained");
            Check(fake.Calls.Any(c => c.Url.Contains("/api/record/weapon?") && c.Url.Contains("token=U8")), "weapon uses official webview record endpoint");
        });

        run("R43 Endfield client: gift-only page still follows raw seqId to older draws; non-advancing cursor fails", () =>
        {
            var fake = new FakeTransport();
            var weaponCalls = 0;
            fake.Handler = (method, url, headers, body) =>
            {
                if (!url.Contains("/api/record/")) return SimpleAuth(method, url);
                if (url.Contains("/record/char")) return Resp(200, EfPage(Array.Empty<string>(), false));
                weaponCalls++;
                if (!url.Contains("seq_id=")) return Resp(200, EfPage(new[] { EfWeapon("200", "1794212802000", "wpn_1", "5", "盾牌", "gift", kind: "gift_weapon") }, true));
                if (url.Contains("seq_id=200")) return Resp(200, EfPage(new[] { EfWeapon("189", "1794212702000", "wpn_1", "6", "真实武器", "wpn_real", includeKind: false) }, false));
                return Resp(400, "{\"code\":400}");
            };
            var result = new SklandGachaClient(fake, TimeSpan.Zero).FetchEndfieldAsync("hg", "123456789", "3", CancellationToken.None).GetAwaiter().GetResult();
            Equal(GachaFetchState.Ok, result.State, "sync state: " + result.Message);
            Equal(1, result.Records.Count, "only real draw stored");
            Equal("真实武器", result.Records[0].Name, "older draw reached via gift cursor");
            Equal(2, weaponCalls, "gift page and next page fetched");

            var stuck = new FakeTransport();
            stuck.Handler = (method, url, headers, body) => !url.Contains("/api/record/") ? SimpleAuth(method, url) : Resp(200, url.Contains("/record/char") ? EfPage(Array.Empty<string>(), false) : EfPage(new[] { EfWeapon("200", "1794212802000", "wpn_1", "5", "盾牌", "gift", kind: "gift_weapon") }, true));
            var bad = new SklandGachaClient(stuck, TimeSpan.Zero).FetchEndfieldAsync("hg", "123456789", "3", CancellationToken.None).GetAwaiter().GetResult();
            Equal(GachaFetchState.Error, bad.State, "stuck Endfield cursor error");
            Equal(0, bad.Records.Count, "failed batch not offered for saving");
        });

        run("R43 service: login-only sync persists raw facts, reports only six/five counts, repeat adds zero and no secrets enter files", () =>
        {
            var dir = TempDir();
            try
            {
                var fake = new FakeTransport();
                fake.Handler = (method, url, headers, body) =>
                {
                    if (!url.Contains("/api/record/")) return SimpleAuth(method, url);
                    if (url.Contains("/record/char") && url.Contains("E_CharacterGachaPoolType_Special"))
                        return Resp(200, EfPage(new[]
                        {
                            EfChar("701", "1794212807000", "special_1_1_1", "特许寻访", 6, "莱万汀", "chr_0016_laevat", version: 1),
                            EfChar("700", "1794212806000", "special_1_1_1", "特许寻访", 6, "加急六星", "gift6", free: true),
                            EfChar("699", "1794212805000", "special_1_1_1", "特许寻访", 5, "佩丽卡", "chr_0004_pelica"),
                            EfChar("698", "1794212804000", "special_1_1_1", "特许寻访", 4, "低星", "chr_low"),
                        }, false));
                    return Resp(200, EfPage(Array.Empty<string>(), false));
                };
                var store = new GachaRecordStore(dir);
                var service = new GachaService(store, null, new SklandGachaClient(fake, TimeSpan.Zero));
                var account = new AccountRecord { Community = Community.Skland, DisplayName = "测试管理员", Secrets = { ["hgToken"] = "hg-secret", ["token"] = "cred-secret" } };
                var role = new RoleInfo { GameKey = "endfield", Game = "明日方舟：终末地", Name = "管理员", Uid = "123456789", Region = "3" };
                var progress = new List<string>();
                var first = service.FetchSklandAsync("endfield", account, role, CancellationToken.None, new SyncProgress(progress.Add)).GetAwaiter().GetResult();
                Equal(GachaFetchState.Ok, first.State, "first sync: " + first.Message);
                Equal(4, first.AddedCount, "four official draw events stored");
                Equal(4, first.TotalCount, "total raw draws");
                Equal(2, first.Summary!.TopCount, "two six stars incl free");
                Equal(1, first.Summary.FourCount, "one five star; lower rarity not counted");
                Equal(1, first.Summary.FreeCount, "one free draw");
                Equal(1, first.Summary.FreeTopCount, "one free six star");
                Has(first.Message, "六星 2", "message explicitly reports six stars");
                Has(first.Message, "五星 1", "message explicitly reports five stars");
                Check(progress.Count > 2, "progress callback drove visible sync stages");
                var saved = store.Load("endfield", "123456789")!;
                Equal(4, saved.Records.Count, "persisted under game role id");
                Equal(1, saved.Records.Where(r => r.IsFree).Count(), "free flag persisted");
                Equal(1, saved.Records.First(r => r.Name == "莱万汀").PoolVersion, "version persisted");
                var rawFile = File.ReadAllText(Path.Combine(dir, "endfield-123456789.json"));
                foreach (var secret in new[] { "hg-secret", "cred-secret", "WEB", "U8", "AKCOOKIE" })
                    HasNot(rawFile, secret, "gacha file never stores login/derived credential " + secret);
                var second = service.FetchSklandAsync("endfield", account, role).GetAwaiter().GetResult();
                Equal(GachaFetchState.Ok, second.State, "repeat sync succeeds");
                Equal(0, second.AddedCount, "repeat adds no duplicates");
                Equal(4, second.TotalCount, "existing records retained");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        });

        run("R43 service: auth/format/network failures never overwrite or clear existing archive", () =>
        {
            var dir = TempDir();
            try
            {
                var store = new GachaRecordStore(dir);
                var original = new GachaStoredData
                {
                    GameKey = "arknights", Uid = "100000001", Complete = true, UpdatedAt = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(8)),
                    Records = { new GachaRecord { Id = "ark:1:1", PoolType = "normal_old", PoolName = "旧池", Name = "旧干员", ItemType = "角色", Rank = 6, Time = "2026-12-01 12:00:00", ResourceId = "char_old", OccurredAtMs = 1, Position = 1 } },
                };
                store.Save(original);
                var account = new AccountRecord { Community = Community.Skland, Secrets = { ["hgToken"] = "hg" } };
                var role = new RoleInfo { GameKey = "arknights", Uid = "100000001" };
                var before = File.ReadAllText(Path.Combine(dir, "arknights-100000001.json"));
                foreach (var response in new[]
                {
                    Resp(503, "{\"code\":503,\"message\":\"maintenance\"}"),
                    Resp(200, "not json at all"),
                    Resp(200, "{\"code\":0,\"data\":{\"list\":\"wrong\",\"hasMore\":false}}"),
                })
                {
                    var fake = new FakeTransport { Handler = (m, u, h, b) => !u.Contains("/inquiry/gacha/") ? SimpleAuth(m, u) : u.Contains("/cate?") ? Resp(200, "{\"code\":0,\"data\":[{\"id\":\"normal\",\"name\":\"标准寻访\"}]}") : response };
                    var result = new GachaService(store, null, new SklandGachaClient(fake, TimeSpan.Zero)).FetchSklandAsync("arknights", account, role).GetAwaiter().GetResult();
                    Check(result.State != GachaFetchState.Ok, "corrupt/failed response must not be reported as success");
                    Equal(before, File.ReadAllText(Path.Combine(dir, "arknights-100000001.json")), "existing JSON byte-identical after failed sync");
                }
                var missing = new AccountRecord { Community = Community.Skland, Secrets = { ["cred"] = "only-cred" } };
                var noLogin = new GachaService(store, null, new SklandGachaClient(new FakeTransport(), TimeSpan.Zero)).FetchSklandAsync("arknights", missing, role).GetAwaiter().GetResult();
                Equal(GachaFetchState.AuthKeyExpired, noLogin.State, "cred-only legacy account asks relogin");
                Has(noLogin.Message, "重新登录", "relogin guidance");
                Equal(before, File.ReadAllText(Path.Combine(dir, "arknights-100000001.json")), "missing login leaves archive intact");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        });

        run("R43 Arknights analyzer: only six and five stars counted; observed same-pool intervals explicit and no invented average/UP", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var data = new GachaStoredData { GameKey = "arknights", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            void Add(long offset, int rank, string name, string pool, string poolName, long pos) => data.Records.Add(new GachaRecord
            {
                Id = "ark:" + (at + offset) + ":" + pos, PoolType = pool, PoolName = poolName, Name = name, ItemType = "角色", Rank = rank,
                ResourceId = "char_" + pos, OccurredAtMs = at + offset, Position = pos, Time = SklandGachaParser.FormatChinaTime(at + offset),
            });
            Add(1000, 3, "三星甲", "normal_a", "标准寻访 A", 1);
            Add(2000, 5, "五星甲", "normal_a", "标准寻访 A", 2);
            Add(3000, 6, "六星甲", "normal_a", "标准寻访 A", 3);
            Add(5000, 4, "四星甲", "normal_a", "标准寻访 A", 4);
            Add(6000, 6, "六星乙", "normal_a", "标准寻访 A", 5);
            Add(7000, 5, "五星乙", "normal_b", "标准寻访 B", 1);
            Add(8000, 6, "限定六星", "limited_c", "限定寻访", 1);
            var summary = GachaAnalyzer.BuildSummary("arknights", data);
            Equal(7, summary.TotalPulls, "all pulls in total");
            Equal(3, summary.TopCount, "only rank 6 counted as six stars");
            Equal(2, summary.FourCount, "only rank 5 counted as five stars");
            Equal(6, summary.TopRank, "six-star top rank");
            Equal(null, summary.AverageTop, "no single-pool average across shared pity");
            Equal(null, summary.Pools[0].UpWinRate, "Arknights verdicts require an official pool-id bound UP list; unverified pool ids stay unknown instead of being judged by date or name");
            Equal(1, summary.Pools[0].VerdictUnknownCount, "six star in an unverified Arknights pool id is counted as unknown");
            Equal(3, summary.VerdictUnknownCount, "all three six stars in unverified pool ids are counted as unknown");
            Equal("ark_pool_not_in_official_table", summary.Pools[0].FiveStars[0].VerdictBranch, "stable diagnostic branch explains why the verdict is unknown");
            Equal("限定寻访,标准寻访 B,标准寻访 A", string.Join(",", summary.Pools.Select(p => p.Label)), "official pool names used, newest active first");
            var normalA = summary.Pools.First(p => p.PoolType == "normal_a");
            Equal(5, normalA.Total, "normal A pulls");
            Equal(2, normalA.TopCount, "normal A six stars");
            Equal(1, normalA.FourCount, "normal A five stars");
            Equal(0, normalA.HardPity, "no fake hard-pity gauge for shared Arknights water");
            Equal("六星乙,六星甲", string.Join(",", normalA.FiveStars.Select(h => h.Name)), "latest six star first");
            Equal(2, normalA.FiveStars[0].Pity, "second observed in-pool interval counts pulls since prior in-pool hit including this hit");
            Equal(true, normalA.FiveStars[0].IntervalComplete, "second in-pool six star interval complete");
            Equal(3, normalA.FiveStars[1].Pity, "first visible interval counts pulls before first hit");
            Equal(false, normalA.FiveStars[1].IntervalComplete, "first visible interval cannot prove prior history");
            Equal(0, summary.Pools.First(p => p.PoolType == "normal_b").FiveStars.Count, "five-star-only pool has no fabricated six-star hit");
            Equal(1, summary.Pools.First(p => p.PoolType == "normal_b").FourCount, "separate standard banner keeps its own five-star count");
            Equal(1, summary.Months.Count, "month grouped");
            Equal(7, summary.Months[0].Total, "month total");
            Equal(3, summary.Months[0].TopCount, "month six stars");
        });

        run("R43 Endfield analyzer: free six stars counted but never reset or advance paid pity; only six/five counted", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var data = new GachaStoredData { GameKey = "endfield", Uid = "123456789", UpdatedAt = DateTimeOffset.Now };
            void Add(long pos, int rank, string name, bool free, string? version = null, string pool = "special_1_1_1", string poolName = "特许寻访") => data.Records.Add(new GachaRecord
            {
                Id = "ef:c:" + (at + pos * 1000) + ":" + pos, PoolType = pool, PoolName = poolName, Name = name, ItemType = "角色", Rank = rank,
                ResourceId = "chr_" + pos, OccurredAtMs = at + pos * 1000, Position = pos, IsFree = free,
                PoolVersion = version == null ? null : int.Parse(version, CultureInfo.InvariantCulture), Time = SklandGachaParser.FormatChinaTime(at + pos * 1000),
            });
            Add(1, 5, "五星付费", false, "1");
            Add(2, 6, "六星付费一", false, "1");
            Add(3, 4, "四星低稀有度", false, "1");
            Add(4, 6, "六星免费", true, "1");
            Add(5, 3, "免费三星", true, "1");
            Add(6, 6, "六星付费二", false, "1");
            Add(7, 5, "五星付费二", false, "1");
            var summary = GachaAnalyzer.BuildSummary("endfield", data);
            Equal(7, summary.TotalPulls, "all actual draw events incl free in total");
            Equal(3, summary.TopCount, "all six stars incl free");
            Equal(2, summary.FourCount, "only rank 5 counted as five-star; rank 4/3 not displayed");
            Equal(2, summary.FreeCount, "two free draws");
            Equal(1, summary.FreeTopCount, "one free six star");
            Equal(6, summary.TopRank, "six-star top");
            Equal(null, summary.AverageTop, "no naive all-pull average");
            var pool = summary.Pools.Single();
            Equal(2, pool.FreeCount, "pool free count");
            Equal(3, pool.FiveStars.Count, "all six hits listed incl free");
            var paidTwo = pool.FiveStars.First(h => h.Name == "六星付费二");
            Equal(2, paidTwo.Pity, "paid pity reset by first paid six: next paid sequence is one paid low then paid six = 2");
            Equal(true, paidTwo.IntervalComplete, "paid second six interval complete despite free six between");
            var freeHit = pool.FiveStars.First(h => h.IsFree);
            Equal(0, freeHit.Pity, "free six has no paid-pity count");
            Equal(false, freeHit.IntervalComplete, "free hit not treated as paid interval");
            Equal(1, pool.CurrentPity, "current paid pity ignores free pulls and counts the one paid five-star after latest paid six");
            Equal(80, pool.HardPity, "official special (特许寻访) shared 80-pull six-star hard pity applies to real special pool ids");
            Equal("ef:special", pool.PityGroup, "special pools share one official pity group");
            Equal(true, pool.PitySharedAcrossPools, "special pity carries across 特许寻访 pools");
            data.Records.Add(new GachaRecord { Id = "ef:w:1:90", PoolType = "wpn_1", PoolName = "武器申领", Name = "六星武器", ItemType = "武器", Rank = 6, OccurredAtMs = at + 9000, Position = 90, Time = SklandGachaParser.FormatChinaTime(at + 9000) });
            data.Records.Add(new GachaRecord { Id = "ef:w:1:89", PoolType = "wpn_1", PoolName = "武器申领", Name = "五星武器", ItemType = "武器", Rank = 5, OccurredAtMs = at + 8000, Position = 89, Time = SklandGachaParser.FormatChinaTime(at + 8000) });
            data.Records.Add(new GachaRecord { Id = "ef:w:1:88", PoolType = "wpn_1", PoolName = "武器申领", Name = "四星武器", ItemType = "武器", Rank = 4, OccurredAtMs = at + 7000, Position = 88, Time = SklandGachaParser.FormatChinaTime(at + 7000) });
            var both = GachaAnalyzer.BuildSummary("endfield", data);
            Equal("武器申领,特许寻访", string.Join(",", both.Pools.Select(p => p.Label)), "weapon pool separate from operator pool");
            Equal(4, both.TopCount, "global six count includes weapon six");
            Equal(3, both.Pools.First(p => p.PoolType == "special_1_1_1").TopCount, "operator pool sixes not changed by weapon channel");
            Equal(3, both.Pools[0].Total, "weapon actual records incl rank4 in total");
            Equal(1, both.Pools[0].FourCount, "weapon only rank5 counted as five star");
            Equal(1, both.Pools[0].TopCount, "weapon six star");
            Equal(false, both.Pools[0].FiveStars[0].IntervalComplete, "first weapon six visible interval not proven");
        });

        run("R43 merge/archive: same-millisecond ten pulls survive; extended fields round-trip; old v1 JSON still readable", () =>
        {
            const string at = "1794212800000";
            var existing = new List<GachaRecord>();
            for (var pos = 1; pos <= 10; pos++)
                existing.Add(new GachaRecord { Id = "ark:" + at + ":" + pos, PoolType = "normal_1", PoolName = "标准寻访", Name = pos == 1 ? "六星" : "四星" + pos, ItemType = "角色", Rank = pos == 1 ? 6 : 4, ResourceId = "c" + pos, Time = SklandGachaParser.FormatChinaTime(long.Parse(at, CultureInfo.InvariantCulture)), OccurredAtMs = long.Parse(at, CultureInfo.InvariantCulture), Position = pos });
            existing.Add(new GachaRecord { Id = "ark:" + at + ":1", PoolType = "normal_1", PoolName = "", Name = "六星", ItemType = "角色", Rank = 6, ResourceId = "c1", Time = "2026-12-01 00:00:00", Position = 1 });
            Equal(10, existing.DistinctBy(r => r.Id).Count(), "ten pulls same ms unique");
            var merged = GachaService.MergeSkland(new List<GachaRecord>(), existing);
            Equal(10, merged.Count, "merge retains all ten same-time records");
            Equal("1,2,3,4,5,6,7,8,9,10", string.Join(",", merged.Select(r => r.Position)), "position ascending");
            var dir = TempDir();
            try
            {
                var store = new GachaRecordStore(dir);
                var stored = new GachaStoredData
                {
                    GameKey = "endfield", Uid = "123456789", Complete = true, UpdatedAt = DateTimeOffset.Now,
                    Records =
                    {
                        new GachaRecord { Id = "ef:c:1794212800000:50", PoolType = "rerun_chr_aglina", PoolName = "致每一个飘游之愿", Name = "洁尔佩塔", ItemType = "角色", Rank = 6, Time = SklandGachaParser.FormatChinaTime(1794212800000), ResourceId = "chr_0013_aglina", OccurredAtMs = 1794212800000, Position = 50, PoolVersion = 4, IsFree = false, Category = "E_CharacterGachaPoolType_Rerun" },
                        new GachaRecord { Id = "ef:c:1794212801000:49", PoolType = "rerun_chr_aglina", PoolName = "致每一个飘游之愿", Name = "免费六星测试", ItemType = "角色", Rank = 6, Time = SklandGachaParser.FormatChinaTime(1794212801000), ResourceId = "chr_test", OccurredAtMs = 1794212801000, Position = 49, PoolVersion = 4, IsFree = true, Category = "E_CharacterGachaPoolType_Rerun" },
                        new GachaRecord { Id = "ef:w:1794212802000:41", PoolType = "rerun_wpn_aglina", PoolName = "武器重构池", Name = "测试武器", ItemType = "武器", Rank = 5, Time = SklandGachaParser.FormatChinaTime(1794212802000), ResourceId = "wpn_test", OccurredAtMs = 1794212802000, Position = 41, PoolVersion = 4, IsFree = false, Category = "weapon" },
                    },
                };
                store.Save(stored);
                var service = new GachaService(store);
                var json = service.ExportArchiveJson(DateTimeOffset.Now);
                Has(json, "\"poolVersion\":4", "archive includes pool version");
                Has(json, "\"isFree\":true", "archive includes free flag");
                Has(json, "\"occurredAtMs\":1794212800000", "archive includes raw epoch");
                var parsed = GachaFileImport.Parse(json);
                Check(parsed.Ok, "own archive accepted: " + parsed.Error);
                Equal(1, parsed.Sets.Count, "one Endfield UID set");
                Equal(3, parsed.Sets[0].Records.Count, "all records preserved");
                var restored = parsed.Sets[0].Records.First(r => r.Position == 49);
                Equal(true, restored.IsFree, "isFree restored");
                Equal(4, restored.PoolVersion, "pool version restored");
                Equal("rerun_chr_aglina", restored.PoolType, "pool id restored");
                Equal("致每一个飘游之愿", restored.PoolName, "operator pool name restored");
                Equal("武器重构池", parsed.Sets[0].Records.First(r => r.Position == 41).PoolName, "weapon pool name restored");
                Equal(1794212801000L, restored.OccurredAtMs, "raw occurrence restored");
                var preview = service.PreviewExternal(parsed);
                Equal(1, preview.Count, "preview supports Endfield");
                Equal(0, preview[0].AddedCount, "reimport into same store adds nothing");
                var freshStore = new GachaRecordStore(Path.Combine(dir, "fresh"));
                var outcome = new GachaService(freshStore).ImportExternal(parsed);
                Equal(3, outcome[0].TotalCount, "restore to fresh store writes all records");
                Equal(1, freshStore.Load("endfield", "123456789")!.Records.Count(r => r.IsFree), "free flag persisted after restore");
                var legacyJson = "{\"format\":\"checkinhub-gacha-archive\",\"schema\":1,\"sets\":[{\"gameKey\":\"genshin\",\"uid\":\"100000001\",\"records\":[{\"id\":\"1794212800000000001\",\"poolType\":\"301\",\"name\":\"旧角色\",\"itemType\":\"角色\",\"rank\":5,\"time\":\"2026-12-01 12:00:00\",\"resourceId\":\"10000001\",\"uid\":\"100000001\"}]}]}";
                var legacy = GachaFileImport.Parse(legacyJson);
                Check(legacy.Ok, "legacy v1 archive still accepted: " + legacy.Error);
                Equal(0L, legacy.Sets[0].Records[0].OccurredAtMs, "legacy new numeric defaults zero");
                Equal(false, legacy.Sets[0].Records[0].IsFree, "legacy free defaults false");
                Equal("", legacy.Sets[0].Records[0].PoolName, "legacy pool name default empty");
                var tampered = json.Replace("\"id\":\"ef:c:", "\"id\":\"ark:");
                var rejected = GachaFileImport.Parse(tampered);
                Check(rejected.SkippedRecords == 2 && rejected.Sets.Count == 1 && rejected.Sets[0].Records.Count == 1 && rejected.Sets[0].Records[0].Id == "ef:w:1794212802000:41", "both wrong-namespace operator IDs skipped; unrelated valid weapon record retained");
                Check(!File.Exists(Path.Combine(dir, "arknights-123456789.json")), "namespace mismatch cannot write into another game game store");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        });

        run("R43 login candidates: only existing Skland login with matching, complete roles; multi-role stays selectable and no extra secret requested", () =>
        {
            var profile = new AppProfile
            {
                Accounts =
                {
                    new AccountRecord { Community = Community.MiHoYo, DisplayName = "米游社", Secrets = { ["stoken"] = "m" }, Roles = { new RoleInfo { GameKey = "arknights", Game = "明日方舟", Name = "误配", Uid = "100000009" } } },
                    new AccountRecord { Community = Community.Skland, DisplayName = "仅校验凭据", Secrets = { ["cred"] = "legacy" }, Roles = { new RoleInfo { GameKey = "arknights", Name = "无登录", Uid = "100000008" } } },
                    new AccountRecord { Community = Community.Skland, DisplayName = "测试管理员", Secrets = { ["hgToken"] = "hg-private-one" }, Roles = {
                        new RoleInfo { GameKey = "arknights", Game = "明日方舟", Name = "博士", Uid = "100000001" },
                        new RoleInfo { GameKey = "endfield", Game = "明日方舟：终末地", Name = "管理员", Uid = "123456789", Region = "3" },
                        new RoleInfo { GameKey = "endfield", Game = "明日方舟：终末地", Name = "异常区服", Uid = "123456780", Region = "bad" },
                        new RoleInfo { GameKey = "endfield", Game = "明日方舟：终末地", Name = "无区服", Uid = "123456781", Region = "" },
                    } },
                    new AccountRecord { Community = Community.Skland, DisplayName = "旧绑定", Secrets = { ["hgToken"] = "hg-private-two" }, Roles = {
                        new RoleInfo { Game = "明日方舟", Name = "旧版名称回退", Uid = "100000002" },
                        new RoleInfo { Game = "明日方舟：终末地", Name = "终末地回退", Uid = "223456789", Region = "3" },
                    } },
                },
            };
            var ark = GachaLoginService.FindSklandLogins(profile, "arknights");
            Equal(2, ark.Count, "one Arknights role per logged-in Skland account; MiHoYo and cred-only skipped");
            Equal("100000001,100000002", string.Join(",", ark.Select(c => c.Role.Uid)), "Arknights candidates include explicit appCode and legacy empty key name fallback");
            Equal("arknights", ark[0].GameKey, "candidate game key");
            Equal("hg-private-one", ark[0].Account.Secret("hgToken"), "uses the already stored Skland login in memory");
            Check(!ark.Any(c => c.Label.Contains("hg-private", StringComparison.Ordinal)), "display labels never include credentials");
            var end = GachaLoginService.FindSklandLogins(profile, "endfield");
            Equal("123456789,223456789", string.Join(",", end.Select(c => c.Role.Uid)), "Endfield candidates are actual role ids with numeric region only");
            Equal("3", end[0].Role.Region, "server id retained for endfield");
            Equal(0, GachaLoginService.FindSklandLogins(profile, "genshin").Count, "not offered for legacy games");
            Equal(0, GachaLoginService.FindSklandLogins(null, "arknights").Count, "no profile no candidates");
        });

        run("R43 same-second recency and paid lower-bound semantics: free six never masquerades as paid pity anchor", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var ark = new GachaStoredData { GameKey = "arknights", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            GachaRecord Ark(long ts, int pos, int rank, string name) => new()
            {
                Id = "ark:" + ts + ":" + pos, PoolType = "normal_1", PoolName = "标准寻访", Name = name, ItemType = "角色", Rank = rank,
                ResourceId = "c" + pos, OccurredAtMs = ts, Position = pos, Time = SklandGachaParser.FormatChinaTime(ts),
            };
            ark.Records.Add(Ark(at, 10, 6, "同秒后位六星"));
            ark.Records.Add(Ark(at, 9, 6, "同秒前位六星"));
            var arkSummary = GachaAnalyzer.BuildSummary("arknights", ark);
            Equal("同秒后位六星,同秒前位六星", string.Join(",", arkSummary.RecentFiveStars.Select(h => h.Name)), "same-millisecond hits ordered by official position descending");
            var arkPool = arkSummary.Pools.Single();
            Equal("同秒后位六星,同秒前位六星", string.Join(",", arkPool.FiveStars.Select(h => h.Name)), "pool hit list also deterministic beyond display");
            Equal(true, arkPool.FiveStars[0].IntervalComplete, "later same-second position is a complete observed one-pull interval");
            Equal(false, arkPool.FiveStars[1].IntervalComplete, "earlier same-second position is the first observed hit");
            Equal(10L, arkPool.FiveStars[0].Position, "raw position carried on hit for recency");

            var ef = new GachaStoredData { GameKey = "endfield", Uid = "123456789", UpdatedAt = DateTimeOffset.Now };
            GachaRecord Ef(int pos, int rank, string name, bool free = false) => new()
            {
                Id = "ef:c:" + (at + pos) + ":" + pos, PoolType = "special_1_1_1", PoolName = "特许寻访", Name = name, ItemType = "角色", Rank = rank,
                ResourceId = "chr" + pos, OccurredAtMs = at + pos, Position = pos, IsFree = free, Time = SklandGachaParser.FormatChinaTime(at + pos),
            };
            ef.Records.Add(Ef(1, 5, "付费五星"));
            ef.Records.Add(Ef(2, 6, "免费六星", free: true));
            var freeOnly = GachaAnalyzer.BuildSummary("endfield", ef);
            var freePool = freeOnly.Pools.Single();
            Equal(1, freeOnly.TopCount, "free six counted in total six");
            Equal(1, freeOnly.FreeTopCount, "free six separately marked");
            Equal(1, freePool.CurrentPity, "paid five advanced paid pity; free six does not reset it");
            Equal(true, freePool.CurrentPityIsLowerBound, "no paid six anchor yet: current paid pity is only a lower bound");
            Equal(true, freePool.FiveStars.Single().IsFree, "free six hit explicitly marked");
            ef.Records.Add(Ef(3, 5, "再一付费五星"));
            ef.Records.Add(Ef(4, 6, "首个付费六星"));
            var anchored = GachaAnalyzer.BuildSummary("endfield", ef).Pools.Single();
            Equal(3, anchored.FiveStars.First(h => !h.IsFree).Pity, "paid pity counts only paid draws: five at 1, free at 2 ignored, five at 3, paid six at 4 = 3");
            Equal(false, anchored.FiveStars.First(h => !h.IsFree).IntervalComplete, "first visible paid six interval not asserted complete");
            Equal(0, anchored.CurrentPity, "paid six resets paid pity");
            Equal(false, anchored.CurrentPityIsLowerBound, "once a paid six is observed current paid pity is exact");
        });

        run("R43 Android wiring: two-row six selector, manual login-only button, no auto read, hidden link input and accurate six/five/free labels", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var login = Source("src/CheckinHub.Android/MainActivity.GachaLogin.cs");
            var skland = Source("src/CheckinHub.Android/MainActivity.GachaSkland.cs");
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(gacha, "private static string GachaShortGameName(string key)", "all bookmarks resolve through the official-name helper");
            Has(gacha, "=> GachaGameCatalog.Get(key)?.DisplayName ?? key;", "no short aliases remain for HSR, Arknights or Endfield");
            Has(gacha, "var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };", "two-row outer container");
            Has(gacha, "if (index % 3 == 0)", "three tiles per row");
            Has(gacha, "row!.AddView(tile, lp);", "tiles placed into row not narrow single line");
            HasNot(gacha, "TryAutoFetchSklandGacha", "selection never triggers automatic network read");
            HasNot(main, "TryAutoFetchSklandGacha", "entering gacha page never triggers automatic network read");
            Has(login, "if (rule.AuthKind == \"skland\")", "Skland games routed to reuse login");
            Has(login, "AppendSklandGachaLogin(panel, rule);", "Skland UI wired");
            Has(skland, "GachaLoginService.FindSklandLogins(_profile, rule.GameKey)", "reads candidates from existing unlocked profile only");
            HasNot(skland, "TryAutoFetchSklandGacha", "automatic read implementation removed, not merely disabled");
            HasNot(skland, "host.Post(", "no deferred automatic request scheduling");
            Has(skland, "点按上方按钮手动读取，不会消耗游戏资源。", "manual-only behavior explained concisely in panel");
            Has(skland, "_ = FetchGachaFromSklandAsync(fresh[0]);", "single candidate reads with one tap/manual retry");
            Has(skland, "ShowSklandGachaLoginChooser(fresh);", "multiple game roles remain user selectable");
            Has(skland, "ShowAddMethodDialog(Community.Skland, null);", "no login opens the full shared Skland login chooser in place");
            HasNot(skland, "SelectPage(AppPage.Skland);", "login no longer leaves the gacha page or shows a reduced method list");
            HasNot(skland, "EditText", "no manual UID/token/link input for Skland gacha");
            HasNot(skland, "hgToken", "UI never handles raw login token itself");
            Has(gacha, "var sklandGacha = rule.AuthKind == \"skland\";", "new games identified for read panel");
            Has(gacha, "if (!sklandGacha && (rule.AuthKind == \"wuwa\" || _gachaShowLinkImport))", "link input never shown for Skland games");
            Has(gacha, "if (rule.AuthKind != \"wuwa\" && rule.GameKey != \"hsr\" && !sklandGacha)", "link toggle never shown for Skland games");
            Has(gacha, "复用森空岛登录；读取结果长期保存在本机。", "read panel states derived credentials memory-only");
            Has(gacha, "可恢复本应用导出的长期档案。", "long-term restore advertised to new games");
            Has(gacha, "\"六星总数\"", "overview six-star total");
            HasNot(gacha, "不估算平均出金或共享保底", "overview no longer carries a long defensive paragraph");
            Has(gacha, "? $\"最近 {topName}\" : $\"最近{topName}\"", "history title uses the real top rank name");
            Has(gacha, "? (hit.IsFree ? \"免费抽\" : hit.IntervalComplete", "free six hit labelled explicitly");
            Has(gacha, "summary.GameKey == \"endfield\" ? $\"付费间隔 {hit.Pity} 抽\" : $\"本池间隔 {hit.Pity} 抽\"", "paid vs observed pool intervals accurately named");
            Has(gacha, "StatItem($\"{topName}数量\", pool.TopCount.ToString(), Palette.Amber);", "pool card reports top-rank count in an equal-width two-line metric using the game-appropriate name");
            Has(gacha, "StatItem($\"{secondName}数量\", pool.FourCount.ToString(), gameKey == \"arknights\" ? Palette.Amber : Palette.Info);", "pool card reports second-rank count in an equal-width metric using game-appropriate name");
            Has(gacha, "StatItem(rateLabel, $\"{pool.TopRate:0.00}%\"", "pool card top-rank rate uses two-line cells");
            Has(gacha, "武器申领不计入抽数保底。", "Endfield weapon/unmodeled pool explains why no single-item pity gauge is shown");
            Has(gacha, "保底规则未收录，暂只统计抽数。", "Arknights uncatalogued pool refuses unsupported hard-pity claim");
            Has(gacha, "该池可见记录中暂无{topName}", "empty top-rank state uses real rank name and is not invented");
        });
    }

    private sealed class SyncProgress : IProgress<string>
    {
        private readonly Action<string> _report;
        public SyncProgress(Action<string> report) { _report = report; }
        public void Report(string value) => _report(value);
    }
}
