using System.Net;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v1.3：官网图去水印/去重、独立侧栏、Wi-Fi 跳转、登录直读签发边界、UIGF/SRGF 离线导入。全部离线。</summary>
internal static class Round10ReleaseTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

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

    private static ApiResponse Resp(string body, int status = 200) => new() { StatusCode = status, Body = body };

    public static void Run(Action<string, Action> run)
    {
        run("R16 login authkey: only Genshin/ZZZ are offered; issued key becomes encoded read-only query on fixed official rules", () =>
        {
            Check(GachaLoginService.SupportsDirectLogin("genshin"), "Genshin direct login supported");
            Check(GachaLoginService.SupportsDirectLogin("zzz"), "ZZZ direct login supported");
            Check(!GachaLoginService.SupportsDirectLogin("hsr"), "HSR never advertised as direct login while genAuthKey is known incompatible");
            Check(!GachaLoginService.SupportsDirectLogin("wuwa"), "Wuwa not advertised as MiHoYo stoken login");
            Equal("hk4e_cn", GachaLoginService.GameBizFor("genshin"), "Genshin official biz");
            Equal("nap_cn", GachaLoginService.GameBizFor("zzz"), "ZZZ official biz");
            Equal<string?>(null, GachaLoginService.GameBizFor("hsr"), "no guessed signing biz for HSR");
            var issued = new GachaIssuedAuthorization { Ok = true, AuthKey = "a+b/c==", AuthKeyVer = 1, SignType = 2, GameKey = "genshin", GameBiz = "hk4e_cn", Uid = "100000001", Region = "cn_gf01" };
            var link = issued.ToLinkInfo();
            var query = string.Join("&", link.Query.Select(k => k.Key + "=" + k.Value));
            Contains(query, "authkey=" + Uri.EscapeDataString("a+b/c=="), "generated authkey percent-encoded once for query");
            Contains(query, "authkey_ver=1&sign_type=2&auth_appid=webview_gacha&lang=zh-cn&game_biz=hk4e_cn&region=cn_gf01", "official readonly query fields");
            Check(!query.Contains("page=") && !query.Contains("end_id=") && !query.Contains("gacha_type="), "caller keeps pagination and enumerates pools itself");
            Equal("a+b/c==", link.AuthKey, "raw key only stays in memory object");
            Equal("cn_gf01", link.Region, "region comes from selected role, not guessed");
            Check(!link.Overseas, "CN genAuthKey flow never selects overseas endpoint");
        });

        run("R16 login authkey: response parser accepts only HTTP-ok retcode 0 with nonempty authkey; errors are actionable and never echo credentials", () =>
        {
            var good = GachaLoginService.ParseIssueResponse(Resp("""{"retcode":0,"message":"OK","data":{"authkey":"SECRET_PROBE_KEY","authkey_ver":1,"sign_type":2}}"""), "genshin", "100000001", "cn_gf01");
            Check(good.Ok, "valid response accepted");
            Equal("SECRET_PROBE_KEY", good.AuthKey, "key kept for current memory flow");
            Equal("hk4e_cn", good.GameBiz, "biz derived from fixed game map");
            var invalid = GachaLoginService.ParseIssueResponse(Resp("""{"retcode":-100,"message":"登录状态失效，请重新登录"}"""), "genshin", "100000001", "cn_gf01");
            Check(!invalid.Ok && invalid.AuthKey.Length == 0, "invalid login has no key");
            Contains(invalid.Error, "登录已失效", "invalid login tells user to sign in again");
            var sign = GachaLoginService.ParseIssueResponse(Resp("""{"retcode":-10001,"message":"Invalid request"}"""), "zzz", "100000001", "prod_gf_cn");
            Check(!sign.Ok && sign.Error.Contains("签名", StringComparison.Ordinal), "signature/client mismatch explained as compatibility, not blamed on user's account");
            Check(!GachaLoginService.ParseIssueResponse(Resp("""{"retcode":0,"data":{}}"""), "genshin", "1", "cn_gf01").Ok, "success without key rejected");
            Check(!GachaLoginService.ParseIssueResponse(Resp("oops", 502), "genshin", "1", "cn_gf01").Ok, "HTTP failure rejected");
            Check(GachaLoginService.ParseIssueResponse(Resp("""{"retcode":0,"data":{"authkey":"k"}}"""), "hsr", "1", "prod_gf_cn").Ok, "response parser is pure mapping; service gates unsupported games before any network request");
        });

        run("R16 login authkey: signing helper matches fixed DS1 vector and source uses current official client version, no authkey persistence", () =>
        {
            var ds = GachaLoginService.BuildAuthorizationHeader("d07ea534b4de60624e6fdeaab893c2f6", 1700000000, "a1b2c3");
            Equal("1700000000,a1b2c3,3b626f3d7ffa0207d407edec9ed93e1f", ds, "DS1 = md5(salt&t&r)");
            var svc = Source("src/CheckinHub.Core/Services/GachaLoginService.cs");
            Contains(svc, "AppVersion = \"2.121.0\"", "current community-verified BBS version");
            Contains(svc, "d07ea534b4de60624e6fdeaab893c2f6", "current LK2 salt");
            Contains(svc, "https://api-takumi.mihoyo.com", "fixed official primary host");
            Contains(svc, "https://api-takumi.miyoushe.com", "fixed official fallback host");
            Contains(svc, "/binding/api/genAuthKey", "official App authkey issuance endpoint");
            Contains(svc, "auth_appid = \"webview_gacha\"", "gacha-only auth app id");
            Check(!svc.Contains("File.", StringComparison.Ordinal) && !svc.Contains("WriteAll", StringComparison.Ordinal) && !svc.Contains("Console.", StringComparison.Ordinal) && !svc.Contains("Log.", StringComparison.Ordinal), "issuer does not persist or log tokens");
            var gs = Source("src/CheckinHub.Core/Services/GachaService.cs");
            Check(!Regex.IsMatch(gs, "AuthKey.*(Save|Serialize)|(Save|Serialize).*AuthKey"), "GachaStoredData never includes authkey fields");
        });

        run("R16 stored login candidates: only MiHoYo encrypted session with stoken and matching Genshin/ZZZ role; HSR/Wuwa and stale accounts excluded", () =>
        {
            var profile = new AppProfile();
            var full = new AccountRecord { Community = Community.MiHoYo, DisplayName = "多多看书", Secrets = { ["stoken"] = "SENSITIVE_SESSION" }, Roles = {
                new() { GameKey = "hk4e_cn", Uid = "100000001", Region = "cn_gf01", Name = "旅行者" },
                new() { GameKey = "nap_cn", Uid = "100000002", Region = "prod_gf_cn", Name = "绳匠" },
                new() { GameKey = "hkrpg_cn", Uid = "100000003", Region = "prod_gf_cn", Name = "开拓者" },
            }};
            profile.Accounts.Add(full);
            profile.Accounts.Add(new AccountRecord { Community = Community.MiHoYo, DisplayName = "无会话", Roles = { new() { GameKey = "hk4e_cn", Uid = "100000004", Region = "cn_gf01" } } });
            profile.Accounts.Add(new AccountRecord { Community = Community.Kuro, DisplayName = "其他社区", Secrets = { ["stoken"] = "x" }, Roles = { new() { GameKey = "nap_cn", Uid = "100000005", Region = "x" } } });
            var g = GachaLoginService.FindStoredLogins(profile, "genshin");
            Equal(1, g.Count, "one Genshin role"); Equal("100000001", g[0].Role.Uid, "Genshin UID"); Equal("cn_gf01", g[0].Role.Region, "role region"); Equal("多多看书 · 旅行者 · UID 100000001", g[0].Label, "chooser label");
            Equal(1, GachaLoginService.FindStoredLogins(profile, "zzz").Count, "ZZZ role found");
            Equal(1, GachaLoginService.FindStoredLogins(profile, "zzz")[0].Role.Uid == "100000002" ? 1 : 0, "ZZZ picks right role");
            Equal(0, GachaLoginService.FindStoredLogins(profile, "hsr").Count, "HSR never exposes a dead login button");
            Equal(0, GachaLoginService.FindStoredLogins(profile, "wuwa").Count, "Wuwa not listed");
            full.Secrets["stoken"] = "";
            Equal(0, GachaLoginService.FindStoredLogins(profile, "genshin").Count, "missing stoken excluded");
        });

        run("R16 login fetch failure paths stay local and explain limits: unsupported game/missing session/bad UID never create records", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-login-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var service = new GachaService(new GachaRecordStore(dir));
                var hs = GachaLoginService.FetchWithStoredCredentialsAsync(service, "hsr", "100000001", "prod_gf_cn", "SENSITIVE", "mid", "aid", "device", "fp", CancellationToken.None).GetAwaiter().GetResult();
                Equal(GachaFetchState.Error, hs.State, "HSR direct login rejected before network");
                Check(!Directory.Exists(dir) || Directory.GetFiles(dir).Length == 0, "no records written on rejected HSR path");
                var empty = GachaLoginService.IssueAuthKeyAsync("genshin", "100000001", "cn_gf01", "", "mid", "aid", "device", "fp", CancellationToken.None).GetAwaiter().GetResult();
                Check(!empty.Ok && empty.Error.Contains("登录", StringComparison.Ordinal), "missing session asks for re-login");
                var badUid = GachaLoginService.IssueAuthKeyAsync("zzz", "not-a-uid", "prod_gf_cn", "SENSITIVE", "mid", "aid", "device", "fp", CancellationToken.None).GetAwaiter().GetResult();
                Check(!badUid.Ok && badUid.Error.Contains("UID", StringComparison.Ordinal), "non-numeric UID rejected before signing");
                var missingAuth = service.FetchWithLinkAsync("genshin", new GachaLinkInfo(), CancellationToken.None).GetAwaiter().GetResult();
                Equal(GachaFetchState.InvalidLink, missingAuth.State, "empty generated link cannot hit network");
                var noRegion = GachaLoginService.IssueAuthKeyAsync("genshin", "100000001", "", "SENSITIVE", "mid", "aid", "device", "fp", CancellationToken.None).GetAwaiter().GetResult();
                Check(!noRegion.Ok && noRegion.Error.Contains("区服", StringComparison.Ordinal), "missing region rejected");
                Check(!Directory.Exists(dir) || Directory.GetFiles(dir).Length == 0, "failed issuance never saves credentials or records");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        run("R16 UIGF v4.2: reads multi-game partitions, numeric/string UID, maps Genshin 400 and ZZZ short pools, skips malformed rows instead of crashing", () =>
        {
            var json = """
            {"info":{"export_timestamp":1798243200,"export_app":"example-exporter","export_app_version":"1.2.3","version":"v4.2"},
             "hk4e":[{"uid":100000001,"timezone":8,"lang":"zh-cn","list":[
               {"uigf_gacha_type":"301","gacha_type":"400","item_id":"10000077","count":"1","time":"2026-12-01 10:00:00","name":"限定角色","item_type":"角色","rank_type":"5","id":"1111111111111111111"},
               {"uigf_gacha_type":"301","gacha_type":"301","item_id":"10000078","count":"1","time":"2026-12-01 10:01:00","name":"四星角色","item_type":"角色","rank_type":"4","id":"1111111111111111112"},
               {"uigf_gacha_type":"301","gacha_type":"301","item_id":"10000078","count":"1","time":"not-a-time","name":"坏时间","item_type":"角色","rank_type":"4","id":"1111111111111111113"},
               {"uigf_gacha_type":"301","gacha_type":"301","item_id":"10000078","count":"1","time":"2026-12-01 10:02:00","name":"坏稀有度","item_type":"角色","rank_type":"x","id":"1111111111111111114"}
             ]}],
             "hkrpg":[{"uid":"100000002","timezone":8,"lang":"zh-cn","list":[
               {"gacha_type":"11","item_id":"1308","count":"1","time":"2026-12-01 11:00:00","name":"限定角色","item_type":"角色","rank_type":"5","id":"2222222222222222221"},
               {"gacha_type":"12","item_id":"23000","count":"1","time":"2026-12-01 11:01:00","name":"四星光锥","item_type":"光锥","rank_type":"4","id":"2222222222222222222"}
             ]}],
             "nap":[{"uid":"100000003","timezone":8,"lang":"zh-cn","list":[
               {"gacha_type":"2","item_id":"1191","count":"1","time":"2026-12-01 12:00:00","name":"限定S","item_type":"代理人","rank_type":"4","id":"3333333333333333331"},
               {"gacha_type":"1","item_id":"1192","count":"1","time":"2026-12-01 12:01:00","name":"常驻S","item_type":"代理人","rank_type":"4","id":"3333333333333333332"}
             ]}],"hk4e_ugc":[{"uid":"999","list":[{"ignored":"not standard gacha"}]}]}
            """;
            var p = GachaFileImport.Parse(json);
            Check(p.Ok, "UIGF v4.2 accepted: " + p.Error);
            Equal("UIGF v4.2", p.Format, "format read from info.version");
            Equal(3, p.Sets.Count, "three supported games; hk4e_ugc ignored");
            Equal(2, p.SkippedRecords, "malformed Genshin rows skipped individually");
            var g = p.Sets.Single(s => s.GameKey == "genshin");
            Equal("100000001", g.Uid, "numeric UID normalized to string");
            Equal(2, g.Records.Count, "two valid Genshin records");
            Equal("301", g.Records[0].PoolType, "official raw 400 normalized to character pity rule");
            Equal(5, g.Records[0].Rank, "rank string parsed");
            Equal("限定角色", g.Records[0].Name, "name kept");
            Equal("1111111111111111111", g.Records[0].Id, "snowflake ID kept as string");
            var h = p.Sets.Single(s => s.GameKey == "hsr");
            Equal("100000002", h.Uid, "HSR UID from string");
            Equal("12", h.Records[1].PoolType, "HSR light cone pool");
            var z = p.Sets.Single(s => s.GameKey == "zzz");
            Equal("2001", z.Records[0].PoolType, "UIGF ZZZ short exclusive 2 -> official 2001");
            Equal("1001", z.Records[1].PoolType, "UIGF ZZZ short standard 1 -> official 1001");
        });

        run("R16 SRGF v1.0 and invalid formats: HSR legacy export imported; corrupt/legacy/unsupported files rejected with clear message", () =>
        {
            var srgf = """{"info":{"uid":"100000002","lang":"zh-cn","region_time_zone":8,"export_timestamp":1684124992,"export_app":"example","export_app_version":"1","srgf_version":"v1.0"},"list":[{"gacha_id":"2003","gacha_type":"11","item_id":"1308","count":"1","time":"2026-12-01 11:00:00","name":"限定角色","item_type":"角色","rank_type":"5","id":"2222222222222222221"},{"gacha_id":"2004","gacha_type":"12","item_id":"23000","count":"1","time":"2026-12-01 11:01:00","name":"四星光锥","item_type":"光锥","rank_type":"4","id":"bad-id"}]}""";
            var p = GachaFileImport.Parse(srgf);
            Check(p.Ok, "SRGF valid record imported: " + p.Error);
            Equal("SRGF v1.0", p.Format, "SRGF version");
            Equal(1, p.Sets.Count, "one HSR set");
            Equal("hsr", p.Sets[0].GameKey, "SRGF maps to HSR only");
            Equal(1, p.Sets[0].Records.Count, "valid row kept");
            Equal(1, p.SkippedRecords, "non-numeric record ID skipped, not turned into fake key");
            Check(!GachaFileImport.Parse("{not json").Ok, "invalid JSON rejected");
            Check(!GachaFileImport.Parse("").Ok, "empty rejected");
            var old = GachaFileImport.Parse("""{"info":{"uid":"100000001","lang":"zh-cn","uigf_version":"v2.3"},"list":[]}""");
            Check(!old.Ok && old.Error.Contains("旧版 UIGF", StringComparison.Ordinal), "legacy flat UIGF explicitly not guessed");
            Check(!GachaFileImport.Parse(srgf.Replace("\"uid\":\"100000002\"", "\"uid\":\"bad\"")).Ok, "invalid SRGF UID rejected");
            var wrongType = GachaFileImport.Parse("""{"info":{"version":"v4.2"},"hk4e":[{"uid":"100000001","list":[{"id":"1","time":"2026-12-01 10:00:00","rank_type":"5","gacha_type":"301"}]}],"hkrpg":"bad"}""");
            Check(wrongType.Ok && wrongType.Sets.Count == 1 && wrongType.SkippedRecords == 1, "valid partition survives a malformed other partition, reported as skipped");
        });

        run("R16 external backup merge: assigned UID, official normalization, dedupe, additive re-import and incomplete checkpoint never forged", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-import-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new GachaRecordStore(dir);
                var service = new GachaService(store);
                var parsed = GachaFileImport.Parse("""{"info":{"version":"v4.2","export_timestamp":1,"export_app":"x","export_app_version":"1"},"hk4e":[{"uid":"100000001","timezone":8,"lang":"zh-cn","list":[{"uigf_gacha_type":"301","gacha_type":"301","item_id":"1","count":"1","time":"2026-12-01 10:00:00","name":"甲","item_type":"角色","rank_type":"5","id":"100"},{"gacha_type":"301","item_id":"2","count":"1","time":"2026-12-01 10:01:00","name":"乙","item_type":"角色","rank_type":"3","id":"101"}]}],"nap":[{"uid":"100000009","timezone":8,"lang":"zh-cn","list":[{"gacha_type":"2","item_id":"10","count":"1","time":"2026-12-02 10:00:00","name":"S级","item_type":"代理人","rank_type":"4","id":"200"},{"gacha_type":"2","item_id":"11","count":"1","time":"2026-12-02 10:01:00","name":"A级","item_type":"代理人","rank_type":"3","id":"201"}]}]}""");
                Check(parsed.Ok, "fixture parsed");
                var first = service.ImportExternal(parsed);
                Equal(2, first.Count, "two game/UID collections applied");
                var g = first.Single(o => o.GameKey == "genshin");
                Equal(2, g.AddedCount, "two Genshin added"); Equal(2, g.TotalCount, "Genshin total");
                Equal("100000001", g.Uid, "Genshin UID");
                var z = first.Single(o => o.GameKey == "zzz");
                Equal(1, z.Summary!.TopCount, "ZZZ S rank counted as gold");
                Equal(1, z.Summary.Pools.Single().FourCount, "ZZZ A rank counted as four-star tier");
                var saved = store.Load("genshin", "100000001")!;
                Check(!saved.Complete, "imported backup never claims official completeness");
                Check(saved.Records.All(r => r.Uid == "100000001"), "outer UID assigned to records");
                Equal("101", saved.Records[1].Id, "records in numeric id order");
                Equal("2001", store.Load("zzz", "100000009")!.Records[0].PoolType, "stored normalized ZZZ pool");
                var second = service.ImportExternal(parsed);
                Check(second.All(o => o.AddedCount == 0), "same backup twice adds nothing");
                Equal(2, store.Load("genshin", "100000001")!.Records.Count, "dedupe by source ID keeps exactly two");
                var existing = store.Load("genshin", "100000001")!;
                existing.Complete = true;
                store.Save(existing);
                var extra = new GachaFileParseResult { Ok = true, Format = "test", Sets = { new GachaImportSet { GameKey = "genshin", Uid = "100000001", Records = { new GachaRecord { Id = "102", PoolType = "301", Name = "丙", Rank = 3, Time = "2026-12-01 10:02:00" } } } } };
                var third = service.ImportExternal(extra);
                Equal(1, third[0].AddedCount, "new backup record merges additively");
                Equal(3, store.Load("genshin", "100000001")!.Records.Count, "existing records preserved");
                Check(store.Load("genshin", "100000001")!.Complete, "an existing official completeness marker is not weakened by additive import");
                var raw = string.Join("\n", Directory.GetFiles(dir).Select(File.ReadAllText));
                Check(!raw.Contains("authkey", StringComparison.OrdinalIgnoreCase) && !raw.Contains("http", StringComparison.OrdinalIgnoreCase) && !raw.Contains("export_app", StringComparison.OrdinalIgnoreCase), "only record bodies stored; no source metadata, paths or URLs");
                Check(!service.ImportExternal(new GachaFileParseResult { Ok = false }).Any(), "failed parse cannot write anything");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        run("R16 wiring: art cannot leave fallback watermark behind; HSR combined calendar titles suppress wiki duplicates", () =>
        {
            var view = Source("src/CheckinHub.Android/Ui/ActivityIconView.cs");
            Contains(view, "public event Action<bool>? LoadStateChanged", "image view reports real load state");
            Contains(view, "NotifyLoadState(false)", "failure path reports fallback needed");
            Contains(view, "NotifyLoadState(true)", "success path reported");
            var banner = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            Contains(banner, "art.LoadStateChanged += loaded =>", "card listens for loaded/fallback");
            Contains(banner, "fallbackIcon.Visibility = loaded ? ViewStates.Gone : ViewStates.Visible", "opaque or transparent official art hides fallback game icon after load");
            Check(!banner.Contains("底层始终保留", StringComparison.Ordinal), "old permanent underlay removed");
            Contains(banner, "图片加载失败", "failed remote art has a concise status");
            Contains(banner, "暂无图片", "genuinely artless pool keeps concise note");
            var art = Source("src/CheckinHub.Core/Models/OfficialBannerArt.cs");
            Contains(art, "if (hasCalendarCharacterBanners) continue;", "wiki never adds individual current pools after calendar gave any role banner");
            Contains(art, "if (string.IsNullOrWhiteSpace(banner.IconUrl)) banner.IconUrl = icon;", "missing-only fill preserves calendar's star-free art");
            Contains(art, "IconUrl = icon,", "empty-calendar official wiki fallback retained");
        });

        run("R16 wiring: dedicated Banners + Gacha sidebar entries are prominent and drawer scrolls; overview/community no longer embed pools", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Contains(main, "Banners,", "Banners page enum");
            Contains(main, "AppPage.Records, AppPage.Banners, AppPage.Gacha, AppPage.Settings,", "nav order includes both");
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            foreach (var variant in new[] { "Sidebar", "Rail", "Drawer" })
            {
                Contains(shell, "BuildNavItem(AppPage.Banners, SideNavVariant." + variant + ")", "Banners in " + variant);
                Contains(shell, "BuildNavItem(AppPage.Gacha, SideNavVariant." + variant + ")", "Gacha in " + variant);
            }
            Contains(shell, "var navScroll = new ScrollView(this)", "compact nav is scrollable so bottom entries are not clipped");
            Contains(shell, "_drawer.AddView(navScroll", "drawer hosts scrollable nav");
            Contains(shell, "vectorIcon = Resource.Drawable.ic_gacha;", "gacha has distinct star icon");
            Contains(shell, "if (_page == AppPage.Banners) return \"卡池\";", "Banners title");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            Contains(pages, "case AppPage.Banners:", "Banners render switch");
            Contains(pages, "BuildBannersPage(content);", "dedicated builder called");
            NotContains(pages, "BuildBannerPanel(", "overview/community no longer embed card-pool panel");
            NotContains(Source("src/CheckinHub.Android/MainActivity.OverviewLive.cs"), "ContainsKey(\"banners\")", "stale overview banner host removed");
            var sections = Source("src/CheckinHub.Android/MainActivity.Sections.cs");
            Contains(sections, "AddChip(\"卡池\", Resource.Drawable.ic_banner, Palette.Accent, () => SelectPage(AppPage.Banners))", "overview shortcut to dedicated Banners page");
            Contains(sections, "AddChip(\"抽卡记录\", Resource.Drawable.ic_gacha, Palette.Violet, () => SelectPage(AppPage.Gacha))", "overview shortcut to Gacha page");
            var banners = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            Contains(banners, "private void BuildBannersPage(LinearLayout content)", "dedicated page implementation");
            Contains(banners, "RegisterSection(key, panel, header, body, quickNav: false);", "dedicated panel does not pollute overview registry");
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Contains(gacha, "AppendGachaLoginMethods(importPanel, rule);", "login options shown on gacha page");
            Contains(gacha, "OpenGachaImportFilePicker", "file import button wired");
        });

        run("R16 wiring: remaining module headers all enlarged via shared renderer (abyss included), not another one-page patch", () =>
        {
            var hierarchy = Source("src/CheckinHub.Android/Ui/Hierarchy.cs");
            Contains(hierarchy, "UiKit.Icon(context, iconRes, 26, accent)", "settings group glyph enlarged");
            Contains(hierarchy, "new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44))", "settings group tile enlarged");
            Contains(hierarchy, "UiKit.Icon(context, iconRes, sectionGlyphDp, accent)", "section header glyph uses optically resolved size");
            Contains(hierarchy, "iconRes == Resource.Drawable.ic_gamepad ? 38 : 28", "wide gamepad silhouette enlarged beyond ordinary 28dp icons");
            Contains(hierarchy, "new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(10) }", "section tile enlarged");
            Contains(hierarchy, "SectionTitleSize = 14.5f", "section title rebalanced");
            Check(!hierarchy.Contains("UiKit.Icon(context, iconRes, 14, accent)", StringComparison.Ordinal), "old 14px section glyph gone");
            Check(!hierarchy.Contains("UiKit.Icon(context, iconRes, 18, accent)", StringComparison.Ordinal), "old 18px settings glyph gone");
            var records = Source("src/CheckinHub.Android/MainActivity.GameRecords.cs");
            Contains(records, "BuildSectionHeader(\"深渊与战绩\", Resource.Drawable.ic_gamepad", "abyss panel uses shared enlarged header");
            var dialogs = Source("src/CheckinHub.Android/MainActivity.Dialogs.cs");
            Contains(dialogs, "var icon = UiKit.Icon(this, iconRes.Value, 26, iconColor ?? Palette.Accent);", "modal identity icon enlarged too");
        });

        run("R16 wiring: Wi-Fi-only update gives direct system Wi-Fi jump and one-time mobile opt-in without changing preference", () =>
        {
            var update = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            Contains(update, "ShowWifiRequiredDialog(info);", "blocked download opens actionable dialog");
            Contains(update, "去连接 Wi-Fi", "direct Wi-Fi action label");
            Contains(update, "ReminderPermissions.TryOpenWifiSettings(this)", "action calls observed helper, not dead-end notice");
            Contains(update, "本次使用移动网络更新", "explicit one-time mobile option");
            Contains(update, "DownloadAndInstallAsync(info, allowMobileDataThisTime: true)", "only dialog's explicit opt-in bypasses current check");
            Contains(update, "不会关闭「仅 Wi-Fi 下载」设置", "copy clearly scopes temporary choice");
            Contains(update, "if (!allowMobileDataThisTime && ReminderPrefs.UpdateWifiOnly(this) && !ReminderPermissions.IsWifiConnected(this))", "setting remains enforced by default");
            Check(!update.Contains("SaveBool(this, ReminderPrefs.KeyUpdateWifiOnly, false)", StringComparison.Ordinal), "dialog never silently turns off Wi-Fi-only setting");
            var permissions = Source("src/CheckinHub.Android/Platform/ReminderPermissions.cs");
            Contains(permissions, "public static bool TryOpenWifiSettings(Context context)", "helper present");
            Contains(permissions, "android.settings.panel.action.WIFI", "Android 10+ direct Wi-Fi panel");
            Contains(permissions, "Settings.ActionWifiSettings!", "standard Wi-Fi settings fallback");
            Contains(permissions, "Settings.ActionWirelessSettings!", "wireless settings final fallback");
            Contains(Source("src/CheckinHub.Android/MainActivity.Pages.cs"), "移动网络下先确认；可去连 Wi-Fi，或仅本次用流量。", "setting row explains new recovery in plain language");
        });

        run("R16 wiring: gacha direct login reuses saved full accounts and missing login opens the same persisted full login chooser as account page", () =>
        {
            var ui = Source("src/CheckinHub.Android/MainActivity.GachaLogin.cs");
            Contains(ui, "FindStoredLogins(_profile, rule.GameKey)", "reuses already-saved encrypted MiHoYo login");
            Contains(ui, "if (candidates.Count > 0)", "QR button changes primary label when session exists");
            Contains(ui, "ShowGachaStoredLoginChooser", "multi-account choice entry");
            Contains(ui, "ShowAddMethodDialog(Community.MiHoYo, null)", "no stored session opens the same full login chooser as account page");
            Contains(ui, "ShowAddMethodDialog(Community.MiHoYo, candidates.Count == 1 ? candidates[0].Account : null)", "relogin uses the same chooser and targets the existing account");
            Contains(ui, "保存完整账号", "gacha page explains full persisted login");
            NotContains(ui, "ShowGachaQrLoginDialog", "obsolete transient QR-only dialog removed");
            NotContains(ui, "AuthorizeGachaFromQrAsync", "gacha page no longer mints an unsaved gacha-only authorization");
            NotContains(ui, "com.mihoyo.hyperion", "no separate gallery QR flow remains");
            NotContains(ui, "星铁暂不支持登录直读", "HSR limitation is no longer a tiny caption beside the main buttons");
            var hsrGuide = Source("src/CheckinHub.Android/MainActivity.GachaGuide.cs");
            NotContains(hsrGuide, "云游戏自动读取", "removed HSR cloud guide no longer reaches users");
            NotContains(hsrGuide, "云·星穹铁道", "no cloud queue recommendation remains in guidance");
            Check(!ui.Contains("PutString", StringComparison.Ordinal), "UI never writes credentials directly into preferences");
            var dialogs = Source("src/CheckinHub.Android/MainActivity.Dialogs.cs");
            Contains(dialogs, "await SaveNewAccountAsync(account, target);", "shared login saves through the encrypted account store with relogin target");
            var gana = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Contains(gana, "RunGachaFetchAsync(gameKey,", "manual link shares same fetch runner");
            Contains(gana, "clearLinkInputOnSuccess: true", "manual link still cleared from memory after success");
            NotContains(gana, "authkey = ", "UI never writes authkey to setting fields");
            var adapter = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs");
            Contains(adapter, "public async Task<GachaIssuedAuthorization> AuthorizeGachaFromQrAsync(", "adapter bridge present");
            Contains(adapter, "var transient = await BuildAccountFromStokenAsync(", "uses existing login role lookup without saving account");
            Check(!adapter.Contains("Add(transient)", StringComparison.Ordinal), "transient authorized account is not added to profile");
            var service = Source("src/CheckinHub.Core/Services/GachaService.cs");
            Contains(service, "public async Task<GachaFetchResult> FetchWithLinkAsync(", "existing fetch pipeline reusable for issued links");
            Contains(service, "stored.Complete = outcome.State == GachaFetchState.Ok;", "completion still only true after clean network full pass");
        });

        run("R16 wiring: offline import uses SAF/document picker, 32MB limit, UTF-8 JSON only and no network; documented format scope honest", () =>
        {
            var ui = Source("src/CheckinHub.Android/MainActivity.GachaFile.cs");
            Contains(ui, "GachaImportFileRequestCode", "file-pick request owned by feature");
            Contains(ui, "new Intent(Intent.ActionOpenDocument)", "system document picker, no broad storage permission");
            Contains(ui, "OpenInputStream(uri)", "reads only user-selected document stream");
            Contains(ui, "GachaFileImport.MaxFileBytes", "bounded read uses parser limit");
            Contains(ui, "var (files, combined, problem) = await Task.Run(() =>", "file reading and validation off UI thread"); Contains(ui, "PreviewExternal(combined)", "preview uses same merge logic before writing");
            Contains(ui, "GachaFileImport.Parse(Encoding.UTF8.GetString(bytes))", "strict parser used");
            Contains(ui, "_gachaService!.ImportExternal(f)", "only parsed records go to local store");
            Check(!ui.Contains("Http", StringComparison.Ordinal) && !ui.Contains("StartActivity(", StringComparison.Ordinal) && !ui.Contains("Delete(", StringComparison.Ordinal), "importer opens no network and never deletes files");
            var parser = Source("src/CheckinHub.Core/Services/GachaFileImport.cs");
            Contains(parser, "MaxFileBytes = 32 * 1024 * 1024", "32MB cap");
            Check(!parser.Contains("HttpClient", StringComparison.Ordinal) && !parser.Contains("File.", StringComparison.Ordinal) && !parser.Contains("Process.", StringComparison.Ordinal), "parser pure in-memory, no file/network/process execution");
            Contains(parser, "\"hk4e\", \"genshin\"", "UIGF Genshin section");
            Contains(parser, "\"hkrpg\", \"hsr\"", "UIGF HSR section");
            Contains(parser, "\"nap\", \"zzz\"", "UIGF ZZZ section");
            var gana = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Contains(gana, "支持 UIGF v4（原神 / 星铁 / 绝区零）与 SRGF（星铁）", "file formats explained on page without version essays");
            Check(!gana.Contains("鸣潮暂无通用互换格式", StringComparison.Ordinal), "Wuwa page no longer shows an irrelevant file-import disclaimer");
            Contains(gana, "if (!sklandGacha && (rule.AuthKind == \"wuwa\" || _gachaShowLinkImport))", "Wuwa always opens fallback; old link-based games keep manual fallback collapsed; Skland new games never ask for links");
            Contains(gana, "else if (_gachaShowLinkImport) AppendGachaRecordLinkInput(importPanel, rule);", "HSR manual input opens only after explicit fallback disclosure");
        });
    }
}
