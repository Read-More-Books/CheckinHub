using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>v3.6.04：账号布局回归、官方卡池全名与干净图源、检查更新反馈、HSR 派遣官方限制的透明展示。</summary>
internal static class Round31OfficialMetadataUiTests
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
    private static JsonNode Fixture() => JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "tests", "CheckinHub.Tests", "Fixtures", "round31-official-metadata.json")))!;

    public static void Run(Action<string, Action> run)
    {
        run("R41 account: long status/time lives inside identity column; no trailing block competes with weighted name/summary", () =>
        {
            var accounts = Source("src/CheckinHub.Android/MainActivity.Accounts.cs");
            Has(accounts, "var statusBlock = new LinearLayout(this) { Orientation = Orientation.Vertical };", "status gets own vertical block");
            Has(accounts, "statusBlock.AddView(BuildStatusChip(session));", "real status chip retained");
            Has(accounts, "statusBlock.AddView(timeView);", "check-in time retained under status");
            Has(accounts, "info.AddView(statusBlock, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));", "status block is part of info column, not right-side competitor");
            Has(accounts, "parent.AddView(info, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));", "identity keeps full remaining width");
            HasNot(accounts, "parent.AddView(trailing);", "old squeezed horizontal trailing layout removed");
            HasNot(accounts, "var trailing = new LinearLayout(this)", "no rival trailing column");
            Has(accounts, "parent.AddView(more);", "overflow action remains on row");
            var statusAt = accounts.IndexOf("info.AddView(statusBlock", StringComparison.Ordinal);
            var infoAt = accounts.IndexOf("parent.AddView(info, new LinearLayout.LayoutParams(0,", StringComparison.Ordinal);
            var moreAt = accounts.IndexOf("parent.AddView(more);", StringComparison.Ordinal);
            Check(statusAt > 0 && infoAt > statusAt && moreAt > infoAt, "identity column assembled before fixed-width actions");
        });

        run("R41 update: manual up-to-date is explicit inline, toast, dialog and status; failures never claim latest", () =>
        {
            var update = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            Has(update, "SetManualUpdateNotice(\"正在检查更新，正在核对 Gitee 与 GitHub 更新源…\", Palette.Info);", "manual click immediately shows it is checking both sources");
            Has(update, "SetManualUpdateNotice($\"目前已是最新版 · v{current} · {checkedAt} {(manual ? \"手动\" : \"自动\")}核对\", Palette.Success);", "persistent result contains exact requested wording, version and check time");
            Has(update, "SetStatus($\"目前已是最新版 v{current} · 今天 {checkedAt} 已核对\");", "status line confirms run");
            Has(update, "ShowToast(\"目前已是最新版\");", "toast confirms run");
            Has(update, "ShowMessageDialog(\"目前已是最新版\",", "dialog title confirms run");
            Has(update, "dismissLabel: \"知道了\")", "success info dialog has affirmative dismissal, not cancel");
            Has(update, "private void SetManualUpdateNotice(string message, Color color)", "inline state can update live");
            Has(pages, "_manualUpdateFeedback = UiKit.Text(this, _manualUpdateNotice, 11.5f, _manualUpdateNoticeColor, bold: true);", "feedback view rendered in update group");
            Has(pages, "updateGroup.AddView(_manualUpdateFeedback", "feedback remains under check update row");
            var errorStart = update.IndexOf("if (!string.IsNullOrEmpty(result.Error))", StringComparison.Ordinal);
            var successStart = update.IndexOf("RecordUpdateSuccess();", StringComparison.Ordinal);
            Check(errorStart > 0 && successStart > errorStart, "error/success branches located");
            var errorBranch = update.Substring(errorStart, successStart - errorStart);
            Has(errorBranch, "SetManualUpdateNotice($\"检查更新失败", "API error shows failure inline");
            HasNot(errorBranch, "目前已是最新版", "API error branch cannot claim up to date");
            HasNot(errorBranch, "ShowToast(\"目前已是最新版\")", "API error branch cannot toast latest");
            var catchStart = update.IndexOf("catch (Exception ex)", errorStart, StringComparison.Ordinal);
            var catchBlock = update.Substring(catchStart, update.IndexOf("finally", catchStart, StringComparison.Ordinal) - catchStart);
            Has(catchBlock, "SetManualUpdateNotice($\"检查更新失败", "network exception shows failure inline");
            HasNot(catchBlock, "目前已是最新版", "exception never claims up to date");
        });

        run("R41 names: Genshin official nested arrays expose complete character/weapon lists without guessing", () =>
        {
            var data = JsonNode.Parse("""
              {"avatar_card_pool_list":[{"pool_name":"角色活动甲","start_timestamp":1798243100,"end_timestamp":1798243700,"avatars":[{"name":"角色甲","rarity":5},{"name":"陪跑乙","rarity":4},{"name":"角色甲","rarity":5}]}],
               "weapon_card_pool_list":[{"pool_name":"武器活动乙","start_timestamp":1798243190,"end_timestamp":1798243250,"weapon":[{"name":"武器乙","rarity":5},{"name":"陪跑丙","rarity":4}]}],
               "mixed_card_pool_list":[{"pool_name":"集录丙","start_timestamp":1798243190,"end_timestamp":1798243250,"avatars":[{"name":"角色丙"}],"weapon":[{"name":"武器丁"}]}]}
              """);
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyGenshinCardPools(data, events, 1798243200);
            Equal("角色甲|陪跑乙", string.Join("|", events.Single(e => e.Label == "角色活动甲").FeaturedNames), "all official avatars, order/dedup");
            Equal("武器乙|陪跑丙", string.Join("|", events.Single(e => e.Label == "武器活动乙").FeaturedNames), "official weapon list includes accompanying 4-star");
            Equal("角色丙|武器丁", string.Join("|", events.Single(e => e.Label == "集录丙").FeaturedNames), "chronicled merges explicit arrays only");
            var character = events.Single(e => e.Label == "角色活动甲");
            Equal(2, character.FeaturedNameGroups.Count, "character rarity groups parsed from official rarity");
            Equal(5, character.FeaturedNameGroups[0].Rarity, "official 5-star characters first");
            Equal("角色甲", string.Join("|", character.FeaturedNameGroups[0].Names), "5-star character group");
            Equal(4, character.FeaturedNameGroups[1].Rarity, "official 4-star characters second");
            Equal("陪跑乙", string.Join("|", character.FeaturedNameGroups[1].Names), "4-star character group");
            Equal(BannerPoolType.Character, character.FeaturedNameGroups[1].ItemType, "character type retained inside mixed-capable model");
            var weapon = events.Single(e => e.Label == "武器活动乙");
            Equal("5:武器乙|4:陪跑丙", string.Join("|", weapon.FeaturedNameGroups.Select(g => g.Rarity + ":" + string.Join(",", g.Names))), "weapon and accompanying 4-star weapon grouped separately");
            Equal(BannerPoolType.Weapon, weapon.FeaturedNameGroups[0].ItemType, "weapon type retained, never inferred from name");
            Equal(0, events.Single(e => e.Label == "集录丙").FeaturedNameGroups.Count, "missing official rarity never guessed even when names exist");
            var malformed = JsonNode.Parse("{\"avatar_card_pool_list\":[{\"pool_name\":\"越界星级\",\"start_timestamp\":1798243100,\"end_timestamp\":1798243700,\"avatars\":[{\"name\":\"不可靠条目\",\"rarity\":6}]}]}");
            var rejectedEvents = new List<ProgressStat>();
            MiHoYoAdapter.ApplyGenshinCardPools(malformed, rejectedEvents, 1798243200);
            Equal(0, rejectedEvents.Single().FeaturedNameGroups.Count, "out-of-range calendar rarity is rejected, never clamped to five stars");
            Equal("UP 角色", BannerCatalog.FeaturedNamesLabel(BannerPoolType.Character), "role label");
            Equal("UP 光锥", BannerCatalog.FeaturedNamesLabel(BannerPoolType.LightCone), "light-cone label");
            Equal("UP 音擎", BannerCatalog.FeaturedNamesLabel(BannerPoolType.WEngine), "W-engine label");
            Equal("五星角色", BannerCatalog.FeaturedGroupLabel(5, BannerPoolType.Character), "group label says rarity and kind");
            Equal("四星武器", BannerCatalog.FeaturedGroupLabel(4, BannerPoolType.Weapon), "weapon group label says rarity and kind");
        });

        run("R41 names: HSR official calendar item_name yields character and light-cone rosters including accompanying items", () =>
        {
            var data = JsonNode.Parse("""
              {"act_list":[],"challenge_list":[],
               "avatar_card_pool_list":[{"name":"深海勿扰","time_info":{"start_ts":1798243100,"end_ts":1798243700},"avatar_list":[{"item_name":"艾莲","rarity":5,"item_avatar_icon_path":"https://act-webstatic.mihoyo.com/hsr/char.png"},{"item_name":"娜塔莎","rarity":4},{"item_name":"佩拉","rarity":4},{"item_name":"寒鸦","rarity":4}]}],
               "equip_card_pool_list":[{"name":"流光定影","time_info":{"start_ts":1798243100,"end_ts":1798243700},"equip_list":[{"item_name":"雨天请勿排班","rarity":5,"item_url":"https://act-webstatic.mihoyo.com/hsr/cone1.png"},{"item_name":"闪亮如她","rarity":5,"item_url":"https://act-webstatic.mihoyo.com/hsr/cone2.png"},{"item_name":"别让世界静下来","rarity":4}]}]}
              """);
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyStarRailEvents(data, events, 1798243200);
            var role = events.Single(e => e.Label == "深海勿扰");
            Equal("艾莲|娜塔莎|佩拉|寒鸦", string.Join("|", role.FeaturedNames), "official avatar_list.item_name full roster");
            Equal("5:艾莲|4:娜塔莎,佩拉,寒鸦", string.Join("|", role.FeaturedNameGroups.Select(g => g.Rarity + ":" + string.Join(",", g.Names))), "official avatar_list.rarity groups characters");
            Equal(BannerPoolType.Character, role.FeaturedNameGroups[0].ItemType, "character pool group type from explicit calendar array");
            var cone = events.Single(e => e.Label == "流光定影");
            Equal("雨天请勿排班|闪亮如她|别让世界静下来", string.Join("|", cone.FeaturedNames), "official equip_list.item_name full roster");
            Equal("5:雨天请勿排班,闪亮如她|4:别让世界静下来", string.Join("|", cone.FeaturedNameGroups.Select(g => g.Rarity + ":" + string.Join(",", g.Names))), "official equip_list.rarity groups light cones");
            Equal(BannerPoolType.LightCone, cone.FeaturedNameGroups[0].ItemType, "light-cone group keeps official type");
            Equal(ProgressSection.Banner, cone.Section, "light-cone remains banner");
            Equal(BannerPoolType.LightCone, cone.BannerType, "light-cone type not inferred from name");
        });

        run("R41 HSR official wiki: complete roster and clean illustration only from linked official entries; partial data never fabricates names", () =>
        {
            var fx = Fixture();
            var pools = JsonNode.Parse("""
              {"list":[{"title":"深海勿扰","start_time":"2026-12-23 10:00:00","end_time":"2027-02-01 03:59:00","pool":[
                {"icon":"https://act-upload.mihoyo.com/sr-wiki/starred.png","url":"https://bbs.mihoyo.com/sr/wiki/content/8174/detail?bbs_presentation_style=no_header"},
                {"icon":"https://act-upload.mihoyo.com/sr-wiki/natasha.png","url":"https://bbs.mihoyo.com/sr/wiki/content/46/detail"},
                {"icon":"https://act-upload.mihoyo.com/sr-wiki/pela.png","url":"https://bbs.mihoyo.com/sr/wiki/content/422/detail"},
                {"icon":"https://act-upload.mihoyo.com/sr-wiki/hanya.png","url":"https://bbs.mihoyo.com/sr/wiki/content/1717/detail"}]}]}
              """);
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var details = new Dictionary<string, OfficialWikiEntry>();
            foreach (var id in new[] { "8174", "46", "422", "1717" })
            {
                var entry = OfficialBannerArtwork.ParseWikiEntry(fx["hsrEntries"]![id]);
                Check(entry != null, "official entry parsed: " + id);
                details[id] = entry!;
            }
            Equal("艾莲", details["8174"].Title, "official wiki main title");
            Equal("娜塔莎", details["46"].Title, "official support title");
            Equal(5, details["8174"].Rarity, "official wiki userInfo.rarity 5 for main UP");
            Equal(4, details["46"].Rarity, "official wiki userInfo.rarity 4 for accompanying character");
            Check(details["8174"].CleanArtworkUrl.EndsWith("_5662084876711227058.png", StringComparison.Ordinal), "clean figurePath chosen");
            Check(!details["8174"].CleanArtworkUrl.Contains("star", StringComparison.OrdinalIgnoreCase), "no rating badge icon chosen");

            var events = new List<ProgressStat>();
            OfficialBannerArtwork.Apply("hsr", pools["list"], events, now);
            OfficialBannerArtwork.ApplyWikiDetails("hsr", pools["list"], details, events);
            var banner = events.Single(e => e.Label == "深海勿扰");
            Equal("艾莲|娜塔莎|佩拉|寒鸦", string.Join("|", banner.FeaturedNames), "full official roster from linked entry IDs");
            Equal("5:艾莲|4:娜塔莎,佩拉,寒鸦", string.Join("|", banner.FeaturedNameGroups.Select(g => g.Rarity + ":" + string.Join(",", g.Names))), "wiki official rarity groups resolved roster");
            Equal(details["8174"].CleanArtworkUrl, banner.IconUrl, "main art replaced with official clean figure, not starred gacha badge");

            var partialEvents = new List<ProgressStat>();
            OfficialBannerArtwork.Apply("hsr", pools["list"], partialEvents, now);
            var partial = new Dictionary<string, OfficialWikiEntry> { ["8174"] = details["8174"], ["46"] = details["46"] };
            OfficialBannerArtwork.ApplyWikiDetails("hsr", pools["list"], partial, partialEvents);
            var partialBanner = partialEvents.Single(e => e.Label == "深海勿扰");
            Equal(0, partialBanner.FeaturedNames.Count, "partial resolution does not pretend to be complete roster");
            Equal(0, partialBanner.FeaturedNameGroups.Count, "partial roster never gets partial rarity groups");
            Equal(details["8174"].CleanArtworkUrl, partialBanner.IconUrl, "main clean art still usable independently");

            var noRarity = fx["hsrEntries"]!["46"]!.DeepClone();
            noRarity["data"]!["content"]!["rpg_new_tmp_content"]!["base"]!["userInfo"]!.AsObject().Remove("rarity");
            Equal(0, OfficialBannerArtwork.ParseWikiEntry(noRarity)!.Rarity, "missing official rarity stays unknown");
            var unknownEvents = new List<ProgressStat>();
            OfficialBannerArtwork.Apply("hsr", pools["list"], unknownEvents, now);
            var incompleteRarity = new Dictionary<string, OfficialWikiEntry>(details);
            incompleteRarity["46"] = OfficialBannerArtwork.ParseWikiEntry(noRarity)!;
            OfficialBannerArtwork.ApplyWikiDetails("hsr", pools["list"], incompleteRarity, unknownEvents);
            Equal(0, unknownEvents.Single(e => e.Label == "深海勿扰").FeaturedNameGroups.Count, "one missing official rarity suppresses all grouping instead of guessing");

            var forged = fx["hsrEntries"]!["8174"]!.DeepClone();
            forged["data"]!["content"]!["rpg_new_tmp_content"]!["base"]!["userInfo"]!["figurePath"] = "https://evil.invalid/clean.png";
            Equal(string.Empty, OfficialBannerArtwork.ParseWikiEntry(forged)!.CleanArtworkUrl, "non-official image host rejected");
        });

        run("R41 WuWa official wiki: linked entryIds resolve full names (安娜/爱弥斯/莫宁 etc.), clean illustrations come from entry detail", () =>
        {
            var fx = Fixture();
            var map = WuwaOfficialWiki.ReadCatalogueNames(fx["wuwaCatalog"]).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            Equal(12, map.Count, "official catalogue fixture records include five-star leads and four-star supports");
            Equal("安娜", map["1575577675013586944"], "main UP 安娜");
            Equal("炽霞", map["1240039812638883840"], "support 炽霞");
            Equal("莫特斐", map["1240157802556833792"], "support 莫特斐");
            Equal("灯灯", map["1312376371368607744"], "support 灯灯");
            Equal("爱弥斯", map["1457744312692867072"], "main UP 爱弥斯");
            Equal("莫宁", map["1429461088674648064"], "main UP 莫宁");
            Equal("魇欲", map["1582828759345307648"], "weapon UP 魇欲");
            Equal("永远的启明星", map["1467166360379940864"], "weapon UP 永远的启明星");
            Equal("宙算仪轨", map["1449157687111086080"], "weapon UP 宙算仪轨");
            var official = WuwaOfficialWiki.ReadCatalogueEntries(fx["wuwaCatalog"]).ToDictionary(e => e.EntryId, StringComparer.Ordinal);
            Equal(5, official["1575577675013586944"].Rarity, "安娜 official content.star=5");
            Equal(5, official["1457744312692867072"].Rarity, "爱弥斯 official content.star=5");
            Equal(5, official["1429461088674648064"].Rarity, "莫宁 official content.star=5");
            Equal(4, official["1312376371368607744"].Rarity, "灯灯 official content.star=4");
            Equal(4, official["1240039812638883840"].Rarity, "炽霞 official content.star=4");
            Equal(4, official["1240157802556833792"].Rarity, "莫特斐 official content.star=4");
            Equal(5, official["1582828759345307648"].Rarity, "魇欲 official content.star=5");
            Equal(4, official["1234655249734369280"].Rarity, "异响空灵 official content.star=4");
            var charGroups = BannerCatalog.BuildFeaturedNameGroups(new[] { "安娜", "炽霞", "莫特斐", "灯灯" }.Select(n => (n, official.Values.Single(e => e.Name == n).Rarity, BannerPoolType.Character)));
            Equal("五星角色:安娜|四星角色:炽霞,莫特斐,灯灯", string.Join("|", charGroups.Select(g => BannerCatalog.FeaturedGroupLabel(g.Rarity, g.ItemType) + ":" + string.Join(",", g.Names))), "WuWa official star values split main and accompanying characters");
            var weaponGroups = BannerCatalog.BuildFeaturedNameGroups(new[] { "魇欲", "异响空灵", "不归孤军", "今州守望" }.Select(n => (n, official.Values.Single(e => e.Name == n).Rarity, BannerPoolType.Weapon)));
            Equal("五星武器:魇欲|四星武器:异响空灵,不归孤军,今州守望", string.Join("|", weaponGroups.Select(g => BannerCatalog.FeaturedGroupLabel(g.Rarity, g.ItemType) + ":" + string.Join(",", g.Names))), "WuWa official star values split main and accompanying weapons");
            Equal("安娜", WuwaOfficialWiki.ReadEntryName(fx["wuwaArt"]!["anna"]), "entry detail name agrees");
            var clean = WuwaOfficialWiki.ReadCleanArtwork(fx["wuwaArt"]!["anna"], BannerPoolType.Character);
            Equal("https://prod-alicdn-community.kurobbs.com/forum/8ecb2ea54e234f119d8985f8a0dd4b4820261126.png", clean, "clean official character figure, not 5-star marketing card");
            var weapon = WuwaOfficialWiki.ReadCleanArtwork(fx["wuwaArt"]!["wanyu"], BannerPoolType.Weapon);
            Equal("https://prod-alicdn-community.kurobbs.com/forum/3711697ad1f743b085a48dc8ed41ae0220261216.png", weapon, "clean official weapon art from detail");
            var bad = fx["wuwaArt"]!["wanyu"]!.DeepClone();
            bad["data"]!["content"]!["modules"]![0]!["components"]![0]!["content"] = "<img src=\"https://evil.invalid/fake.png\">";
            Equal(string.Empty, WuwaOfficialWiki.ReadCleanArtwork(bad, BannerPoolType.Weapon), "third-party art host rejected");
            var adapter = Source("src/CheckinHub.Core/Adapters/KuroAdapter.cs");
            Has(adapter, "\"/wiki/core/catalogue/item/getEntryDetail\"", "official detail endpoint used");
            Has(adapter, "limit=1000", "full official catalogue requested");
            Has(adapter, "WuwaOfficialWiki.ReadCatalogueEntries(listed.Json)", "enrichment retains official rarity from same catalogue response");
            Has(adapter, "candidate.Banner.FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(resolved.Select(e =>", "enrichment writes grouped roster");
            HasNot(adapter, "BuildCleanArtByErasingStars", "no fake local star erasing or image synthesis");
        });

        run("R41 ZZZ official pages: agents and W-Engines named from official sources; announcement display spelling overrides known wiki variance", () =>
        {
            var fx = Fixture();
            var names = new Dictionary<string, string>();
            foreach (var id in new[] { "2290", "2330", "2293", "2333" })
                names[id] = ZzzOfficialWiki.ReadEntryName(fx["zzzEntries"]![id]);
            Equal("挽昼", names["2290"], "agent 挽昼");
            Equal("蜃炎梦火", names["2330"], "W-Engine 蜃炎梦火");
            Equal("知更鸟", names["2293"], "agent 知更鸟, distinct from HSR 知更鸟•晴歌");
            Equal("星韵流转", names["2333"], "official wiki wording preserved internally");
            var announced = ZzzOfficialWiki.ReadAnnouncementNames(fx["zzzAnnouncement"]);
            Equal(4, announced.Count, "four current S-rank promotions parsed from official announcement");
            Equal("挽昼", announced["燃夜为昼"], "announcement agent 1");
            Equal("蜃炎梦火", announced["蜃炎梦火"], "announcement W-Engine 1");
            Equal("知更鸟", announced["璨光清音"], "announcement agent 2");
            Equal("星韵流彩", announced["星韵流彩"], "announcement is display authority for documented spelling conflict");
            Equal(5, ZzzOfficialWiki.ReadPoolRarity("{\"type\":\"people\",\"level\":\"s\"}"), "official S level maps to five-star tier");
            Equal(4, ZzzOfficialWiki.ReadPoolRarity("{\"type\":\"people\",\"level\":\"a\"}"), "official A level maps to four-star tier when present");
            Equal(0, ZzzOfficialWiki.ReadPoolRarity("not-json"), "malformed level never guessed");
            var wiki = JsonNode.Parse("""
              {"list":[
                {"title":"「燃夜为昼」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap/a.png","ext":"{\"type\":\"people\",\"level\":\"s\"}","url":"https://baike.mihoyo.com/zzz/wiki/content/2290/detail"}]},
                {"title":"「蜃炎梦火」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap/b.png","ext":"{\"type\":\"music\",\"level\":\"s\"}","url":"https://baike.mihoyo.com/zzz/wiki/content/2330/detail"}]},
                {"title":"「璨光清音」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap/c.png","ext":"{\"type\":\"people\",\"level\":\"s\"}","url":"https://baike.mihoyo.com/zzz/wiki/content/2293/detail"}]},
                {"title":"「星韵流彩」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap/d.png","ext":"{\"type\":\"music\",\"level\":\"s\"}","url":"https://baike.mihoyo.com/zzz/wiki/content/2333/detail"}]}]}
              """);
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var events = new List<ProgressStat>();
            OfficialBannerArtwork.Apply("zzz", wiki["list"], events, now);
            OfficialBannerArtwork.ApplyZzzNames(wiki["list"], names, events);
            Equal("星韵流转", events.Single(e => e.Label == "星韵流彩").FeaturedNames.Single(), "wiki fallback stored when only wiki available");
            Equal("五星音擎:星韵流转", string.Join("|", events.Single(e => e.Label == "星韵流彩").FeaturedNameGroups.Select(g => BannerCatalog.FeaturedGroupLabel(g.Rarity, g.ItemType) + ":" + string.Join(",", g.Names))), "wiki fallback uses official S-level ext for grouping");
            OfficialBannerArtwork.ApplyZzzAnnouncementNames(wiki["list"], announced, events);
            Equal("挽昼", events.Single(e => e.Label == "燃夜为昼").FeaturedNames.Single(), "agent mapped to correct creator pool");
            Equal("蜃炎梦火", events.Single(e => e.Label == "蜃炎梦火").FeaturedNames.Single(), "W-Engine mapped to its own pool");
            Equal("知更鸟", events.Single(e => e.Label == "璨光清音").FeaturedNames.Single(), "second agent mapped to correct pool");
            Equal("星韵流彩", events.Single(e => e.Label == "星韵流彩").FeaturedNames.Single(), "display uses official announcement wording");
            Equal("五星角色:挽昼", string.Join("|", events.Single(e => e.Label == "燃夜为昼").FeaturedNameGroups.Select(g => BannerCatalog.FeaturedGroupLabel(g.Rarity, g.ItemType) + ":" + string.Join(",", g.Names))), "official S-rank agent grouped as five-star character");
            Equal("五星音擎:星韵流彩", string.Join("|", events.Single(e => e.Label == "星韵流彩").FeaturedNameGroups.Select(g => BannerCatalog.FeaturedGroupLabel(g.Rarity, g.ItemType) + ":" + string.Join(",", g.Names))), "announcement overwrites roster and rarity group together");
            Equal(BannerPoolType.WEngine, events.Single(e => e.Label == "星韵流彩").BannerType, "W-Engine remains explicit type");
        });

        run("R41 presentation: featured names are styled under both single and multi-art cards and participate in refresh signature", () =>
        {
            var banners = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            Has(banners, "private void AddBannerFeaturedNames(LinearLayout content, ProgressStat stat, int topMarginDp)", "dedicated names line helper");
            var calls = System.Text.RegularExpressions.Regex.Matches(banners, "AddBannerFeaturedNames\\(card, stat, 12\\);").Count;
            Equal(2, calls, "single-art and multi-art cards both show names");
            Has(banners, "if (groups.Count == 0) return;", "no placeholder when graded official names unavailable");
            Has(banners, "var label = BannerCatalog.FeaturedGroupLabel(group.Rarity, group.ItemType);", "each label states official rarity and kind without colon clutter");
            Has(banners, "var labelView = UiKit.Text(this, label, 10.8f, GachaKindTone(group.ItemType), bold: true);", "character/weapon label uses existing semantic color on its own line");
            Has(banners, "entry.AddView(namesView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));", "names are applied below their label");
            var namesHelper = banners.Substring(banners.IndexOf("private void AddBannerFeaturedNames", StringComparison.Ordinal));
            namesHelper = namesHelper[..namesHelper.IndexOf("private LinearLayout BuildBannerCard", StringComparison.Ordinal)];
            HasNot(namesHelper, "stat.FeaturedNames", "legacy flat names are never rendered as an ungraded fallback");
            var a = new ProgressStat { Label = "沉溺猩红夜色", FeaturedNames = new List<string> { "安娜" } };
            var b = new ProgressStat { Label = "沉溺猩红夜色", FeaturedNames = new List<string> { "爱弥斯" } };
            var sa = new StringBuilder(); var sb = new StringBuilder();
            ProgressSignature.AppendStats(sa, new[] { a }); ProgressSignature.AppendStats(sb, new[] { b });
            Check(sa.ToString() != sb.ToString(), "name changes must refresh cached banner UI");
            var icon = Source("src/CheckinHub.Android/Ui/ActivityIconView.cs");
            Has(icon, "private const int MaxArtworkPayloadBytes = 8 * 1024 * 1024;", "official 3–5 MiB clean art accepted");
            Has(icon, "bytes.Length <= MaxArtworkPayloadBytes", "download bound uses shared explicit cap");
            Has(icon, "info.Length > MaxArtworkPayloadBytes", "disk cache guard uses same cap");
            Has(icon, "while (bounds.OutWidth / (sample * 2) >= DecodeTargetPx", "large official art still downsampled on decode");
        });

        run("R41 HSR dispatch: official empty detail is shown as unavailable, never zero progress; existing full-list parser retained for compatible responses", () =>
        {
            var data = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "hsr-note-counts-only.json")))!.AsObject();
            var snapshot = new GameInfoSnapshot();
            var method = typeof(MiHoYoAdapter).GetMethod("ParseStarRailNote", BindingFlags.Static | BindingFlags.NonPublic)!;
            method.Invoke(null, new object?[] { data, snapshot });
            var summary = snapshot.Activities.Single(a => a.Label == "探索派遣");
            Check(summary.Detail.StartsWith("当前暂无法读取派遣明细：", StringComparison.Ordinal), "limitation first, not buried in diagnostics");
            Check(summary.Detail.Contains("accepted=0") && summary.Detail.Contains("total=4"), "raw counts preserved as opaque diagnostics");
            Equal(ProgressKind.Status, summary.Kind, "not accumulation zero of capacity");
            Equal(RewardClaim.NotApplicable, summary.Reward, "no invented claimable or claimed state");
            Equal("官方实时便笺当前未返回逐条委托明细（新版本可能不再提供）；请在游戏内查看", UserCopy.ProgressDetail(summary, DateTimeOffset.Now), "user-facing copy names the upstream change and points to the game, not a retry loop");
            Check(!UserCopy.ProgressDetail(summary, DateTimeOffset.Now).Contains("请稍后刷新", StringComparison.Ordinal), "empty official response is not presented as a transient failure");
            Check(UserCopy.ProgressDetail("当前暂无法读取派遣明细：接口仅返回派遣计数（accepted=0、total=4）；完成与领取状态未确认", DateTimeOffset.Now).Contains("仅返回派遣计数", StringComparison.Ordinal), "counts-only response stays distinct without raw field dump");
            Equal(0, snapshot.Activities.Count(a => a.Label.StartsWith("探索派遣 · ", StringComparison.Ordinal)), "no fabricated squad rows from empty array");
            var adapter = Source("src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs");
            Has(adapter, "data[\"expeditions\"] as JsonArray", "still reads expeditions when official response includes it");
            Has(adapter, "status.Equals(\"Ongoing\", StringComparison.OrdinalIgnoreCase)", "per-entry status retained");
            Has(adapter, "remaining_time", "official remaining seconds field retained");
            Has(adapter, "accepted_epedition_num", "official misspelled count field retained");
        });
    }
}
