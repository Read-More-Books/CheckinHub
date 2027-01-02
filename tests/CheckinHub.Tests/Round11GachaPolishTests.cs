using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>R17 / v1.4：游戏优先的抽卡页、图形化详情、双色物品语义、原神双 UP 武器、简洁文案与设置页导航。纯离线。</summary>
internal static class Round11GachaPolishTests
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

    private static string SourceRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) root = Directory.GetParent(root)?.FullName ?? string.Empty;
        if (root.Length == 0) throw new InvalidOperationException("source root not found");
        return root;
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(SourceRoot(), relative));

    public static void Run(Action<string, Action> run)
    {
        run("R17 Genshin weapon calendar: official weapon array keeps both featured five-star weapons and drops only lower-rarity companions", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var data = System.Text.Json.Nodes.JsonNode.Parse("""
              {
                "weapon_card_pool_list":[{
                  "pool_name":"神铸赋形","start_timestamp":1798243100,"end_timestamp":1798243700,
                  "weapon":[
                    {"name":"单手剑·甲","icon":"https://act-webstatic.mihoyo.com/gi/sword-a.png","rarity":5},
                    {"name":"长柄武器·乙","icon":"https://act-webstatic.mihoyo.com/gi/polearm-b.png","rarity":5},
                    {"name":"四星弓·陪跑","icon":"https://act-webstatic.mihoyo.com/gi/bow-four.png","rarity":4},
                    {"name":"法器·甲","icon":"https://act-webstatic.mihoyo.com/gi/sword-a.png","rarity":5},
                    {"icon":"https://act-webstatic.mihoyo.com/gi/claymore-four.png","rarity":4}
                  ]
                }],
                "avatar_card_pool_list":[{
                  "pool_name":"角色活动示例","start_timestamp":1798243100,"end_timestamp":1798243700,
                  "avatars":[
                    {"name":"UP 角色","icon":"https://act-webstatic.mihoyo.com/gi/role-five.png","rarity":5},
                    {"name":"四星陪跑","icon":"https://act-webstatic.mihoyo.com/gi/role-four.png","rarity":4}
                  ]
                }],
                "mixed_card_pool_list":[{
                  "pool_name":"集录示例","start_timestamp":1798243100,"end_timestamp":1798243700,
                  "avatars":[{"name":"集录角色","icon":"https://act-webstatic.mihoyo.com/gi/chronicled-role.png","rarity":5}],
                  "weapon":[
                    {"name":"集录武器甲","icon":"https://act-webstatic.mihoyo.com/gi/chronicled-a.png","rarity":5},
                    {"name":"集录武器乙","icon":"https://act-webstatic.mihoyo.com/gi/chronicled-b.png","rarity":5},
                    {"name":"四星武器","icon":"https://act-webstatic.mihoyo.com/gi/chronicled-four.png","rarity":4}
                  ]
                }]
              }
              """);
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyGenshinCardPools(data, events, now);
            Equal(3, events.Count, "three explicit official pools");
            var weapon = events.Single(e => e.BannerType == BannerPoolType.Weapon);
            Equal(2, weapon.FeaturedArtworks.Count, "exactly two five-star featured weapons retained, duplicate icon removed, four-star companions excluded");
            Equal("单手剑·甲", weapon.FeaturedArtworks[0].Name, "first UP name");
            Equal("长柄武器·乙", weapon.FeaturedArtworks[1].Name, "second UP name retained rather than dropped");
            Equal("https://act-webstatic.mihoyo.com/gi/polearm-b.png", weapon.FeaturedArtworks[1].IconUrl, "second weapon uses its own official art");
            Equal("https://act-webstatic.mihoyo.com/gi/sword-a.png", weapon.IconUrl, "legacy primary cover still first featured weapon");
            Check(weapon.FeaturedArtworks.All(a => a.Rarity == 5 && a.BannerType == BannerPoolType.Weapon), "featured metadata explicit: rarity 5, weapon kind");
            Check(weapon.FeaturedArtworks.All(a => !a.IconUrl.Contains("four", StringComparison.Ordinal)), "four-star art never shown as featured UP");
            var role = events.Single(e => e.BannerType == BannerPoolType.Character);
            Equal(1, role.FeaturedArtworks.Count, "single five-star character kept, four-star companion not promoted");
            Equal("UP 角色", role.FeaturedArtworks[0].Name, "role name explicit");
            Equal(BannerPoolType.Character, role.FeaturedArtworks[0].BannerType, "role kind drives blue title/name");
            var mixed = events.Single(e => e.BannerType == BannerPoolType.Chronicled);
            Equal(3, mixed.FeaturedArtworks.Count, "mixed official arrays keep every highest-rarity explicit UP item");
            Equal(1, mixed.FeaturedArtworks.Count(a => a.BannerType == BannerPoolType.Character), "one featured character in mixed");
            Equal(2, mixed.FeaturedArtworks.Count(a => a.BannerType == BannerPoolType.Weapon), "two featured weapons in mixed");
            Check(mixed.FeaturedArtworks.All(a => a.Rarity == 5), "mixed lower rarity companions excluded");
        });

        run("R17 artwork signature: all featured items are display-relevant; changing only the second weapon refreshes cached progress", () =>
        {
            var stat = new ProgressStat { Label = "双武器池", Section = ProgressSection.Banner, BannerType = BannerPoolType.Weapon };
            stat.FeaturedArtworks.Add(new BannerArtworkItem { Name = "甲", IconUrl = "https://a/one.png", Rarity = 5, BannerType = BannerPoolType.Weapon });
            stat.FeaturedArtworks.Add(new BannerArtworkItem { Name = "乙", IconUrl = "https://a/two.png", Rarity = 5, BannerType = BannerPoolType.Weapon });
            string Sig() { var sb = new StringBuilder(); ProgressSignature.AppendStats(sb, new[] { stat }); return sb.ToString(); }
            var baseline = Sig();
            stat.FeaturedArtworks[1].IconUrl = "https://a/two-new.png";
            var changed = Sig();
            Check(baseline != changed, "second artwork URL affects progress signature");
            stat.FeaturedArtworks[1].IconUrl = "https://a/two.png";
            stat.FeaturedArtworks.RemoveAt(1);
            Check(baseline != Sig(), "removing one of two weapons affects signature (no stale single-art cache)");
            Check(Sig().Contains("甲", StringComparison.Ordinal), "remaining featured metadata serialized into signature");
        });

        run("R17 gold record semantics: ItemType survives analysis so role and weapon names can be colored differently even in mixed pools", () =>
        {
            var data = new GachaStoredData { GameKey = "genshin", Uid = "100000001", Records = {
                new GachaRecord { Id = "1", PoolType = "200", Name = "某角色", ItemType = "角色", Rank = 5, Time = "2026-12-01 10:00:00" },
                new GachaRecord { Id = "2", PoolType = "200", Name = "某武器", ItemType = "武器", Rank = 5, Time = "2026-12-02 10:00:00" },
                new GachaRecord { Id = "3", PoolType = "301", Name = "限定角色", ItemType = "角色", Rank = 5, Time = "2026-12-03 10:00:00" },
            }};
            var summary = GachaAnalyzer.BuildSummary("genshin", data);
            Equal(3, summary.RecentFiveStars.Count, "three gold records");
            Equal("武器", summary.RecentFiveStars.Single(h => h.Name == "某武器").ItemType, "mixed-pool weapon item type carried to recent log");
            Equal("角色", summary.RecentFiveStars.Single(h => h.Name == "某角色").ItemType, "mixed-pool role item type carried");
            Equal("角色", summary.RecentFiveStars.Single(h => h.Name == "限定角色").ItemType, "event role type carried too");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromRecord("genshin", "200", summary.RecentFiveStars.Single(h => h.Name == "某武器").ItemType), "standard-pool weapon classified warm gold");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromRecord("genshin", "200", summary.RecentFiveStars.Single(h => h.Name == "某角色").ItemType), "standard-pool role classified cool blue");
        });

        run("R17 color semantics: characters are one category, weapons/light cones/w-engines another; pool IDs come from explicit official rules only", () =>
        {
            Equal(BannerPoolType.Character, GachaItemClassifier.FromPool("genshin", "301"), "Genshin character event");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromPool("genshin", "302"), "Genshin weapon event");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromPool("genshin", "400"), "Genshin raw 400 normalizes to character event");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromPool("hsr", "11"), "HSR character event");
            Equal(BannerPoolType.LightCone, GachaItemClassifier.FromPool("hsr", "12"), "HSR light cone");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromPool("zzz", "2"), "ZZZ short alias 2 normalizes to character 2001");
            Equal(BannerPoolType.WEngine, GachaItemClassifier.FromPool("zzz", "3"), "ZZZ short alias 3 normalizes to W-engine 3001");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromPool("wuwa", "1"), "Wuwa character");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromPool("wuwa", "2"), "Wuwa weapon");
            Check(new[] { BannerPoolType.Weapon, BannerPoolType.LightCone, BannerPoolType.WEngine }.All(GachaItemClassifier.IsWeapon), "all weapon families use the weapon color/icon family");
            Check(GachaItemClassifier.IsCharacter(BannerPoolType.Character) && !GachaItemClassifier.IsCharacter(BannerPoolType.Weapon), "role and weapon predicates disjoint");
            Check(GachaItemClassifier.FromPool("genshin", "999") == BannerPoolType.Unspecified, "unknown pool is not guessed from name");
            Check(GachaItemClassifier.FromPool("zzz", "5001") == BannerPoolType.Unspecified, "bangboo pool is neither role nor weapon");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromRecord("genshin", "200", "角色"), "mixed role from official item_type");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromRecord("genshin", "200", "武器"), "mixed weapon from official item_type");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromRecord("zzz", "1001", "音擎"), "ZZZ W-engine from item_type");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromRecord("zzz", "1001", "代理人"), "ZZZ agent from item_type");
            Equal(BannerPoolType.Weapon, GachaItemClassifier.FromRecord("hsr", "1", "光锥"), "HSR light cone from item_type");
            Equal(BannerPoolType.Character, GachaItemClassifier.FromRecord("hsr", "1", "Character"), "case-insensitive English item type");
            Check(GachaItemClassifier.FromRecord("wuwa", "5", "unknown") == BannerPoolType.Unspecified, "unknown item stays neutral");
        });

        run("R17 gacha page structure: pastel bookmarks are the first control; official app icon anchors the tab, import panel and analysis summary", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var selectorCall = gacha.IndexOf("AddWithTopMargin(content, BuildGachaGameSelector(), 2);", StringComparison.Ordinal);
            var login = gacha.IndexOf("AppendGachaLoginMethods(importPanel, rule);", StringComparison.Ordinal);
            Check(selectorCall > 0 && login > selectorCall, "game selector is rendered above the active game's '读取官方抽卡记录' panel");
            Contains(gacha, "var keys = GachaVisibleGameKeys();", "canonical game order filtered by selected roles drives tabs");
            Contains(gacha, "var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };", "six pastel bookmarks use an outer vertical two-row container");
            Contains(gacha, "if (index % 3 == 0)", "three bookmarks per row keeps the two new games readable");
            Contains(gacha, "for (var index = 0; index < keys.Count; index++)", "one bookmark per canonical game, still data-driven");
            Contains(gacha, "tile.SetMinimumHeight(UiKit.Dp(102));", "watercolor bookmarks remain visually dominant in the six-game grid");
            Contains(gacha, "tile.SetGravity(GravityFlags.CenterHorizontal);", "icon, name and record preview are centered like stationery bookmarks");
            Contains(gacha, "Palette.Alpha(tone, 0.17f), 20, Palette.Alpha(tone, 0.64f), 1.6f", "active bookmark strengthens both wash and outline");
            Contains(gacha, "tile.ContentDescription = $", "selected bookmark exposes full accessible description");
            Contains(gacha, "=> GachaGameCatalog.Get(key)?.DisplayName ?? key;", "bookmarks use each game's official full name");
            Contains(gacha, "var active = key == _gachaGame;", "selected state per game");
            Contains(gacha, "if (_gachaFetching || _gachaGame == key) return;", "tap switches active page only when idle");
            Contains(gacha, "tile.Click += (_, _) =>", "game is clickable");
            Contains(gacha, "tile.AddView(new GameIconView(this, key, 42), new LinearLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)));", "tab uses the bundled official game app icon as its largest object, not a hand-drawn approximation");
            Contains(gacha, "intro.AddView(new GameIconView(this, rule.GameKey, 44),", "reading header uses the active game official app icon");
            Contains(gacha, "top.AddView(new GameIconView(this, rule.GameKey, 62),", "analysis summary uses the official game app icon as its primary mark");
            NotContains(gacha, "UiKit.Icon(this, Resource.Drawable.ic_banner, 24, Palette.Violet)", "old generic banner icon removed from reading header");
            NotContains(gacha, "GachaGameIconRes", "four hand-drawn game marks are no longer referenced");
            var projectDir = Path.Combine(SourceRoot(), "src", "CheckinHub.Android");
            foreach (var k in new[] { "genshin", "hsr", "zzz", "wuwa" })
            {
                Check(!File.Exists(Path.Combine(projectDir, "Resources", "drawable", "ic_gacha_" + k + ".xml")), "unused stylized game mark removed: " + k);
                Check(File.Exists(Path.Combine(projectDir, "Resources", "drawable", "g_" + k + ".jpg")), "bundled official game app icon present: " + k);
            }
        });

        run("R17 unread empty state: game art is centered horizontally and the copy is a single helpful line", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Contains(gacha, "var largeIcon = new GameIconView(this, _gachaGame, 84);", "empty state still shows selected game icon");
            Contains(gacha, "var iconLp = new LinearLayout.LayoutParams(UiKit.Dp(84), UiKit.Dp(84)) { Gravity = GravityFlags.CenterHorizontal };", "icon layout is centered, not left packed");
            Contains(gacha, "empty.AddView(largeIcon, iconLp);", "centered LayoutParams actually applied");
            Contains(gacha, "title.Gravity = GravityFlags.CenterHorizontal;", "title centered");
            Contains(gacha, "new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(14) }", "title fills row so its centering works");
            Contains(gacha, "先读取一次，记录只保存在本机。", "one concise empty-results helper points to the separate reading tab");
            NotContains(gacha, "打开游戏 → 记录 / 历史 → 分享复制链接", "old forced share-link tutorial removed from empty state");
            NotContains(gacha, "不会消耗任何游戏资源", "resource consumption reassurance removed");
        });

        run("R17 direct login is primary and share link is demoted: no mandatory link chore, no expiring-link nag before choosing manual fallback", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var ui = Source("src/CheckinHub.Android/MainActivity.GachaLogin.cs");
            Contains(gacha, "private bool _gachaShowLinkImport;", "collapsed by default (bool default false)");
            Contains(gacha, "if (rule.AuthKind != \"wuwa\" && rule.GameKey != \"hsr\" && !sklandGacha)", "optional link toggle only for legacy login-direct games; HSR link reader stays primary; Skland games hide it");
            Contains(gacha, "_gachaShowLinkImport ? \"收起分享链接\" : \"使用分享链接\"", "secondary disclosure label");
            Contains(gacha, "if (!sklandGacha && (rule.AuthKind == \"wuwa\" || _gachaShowLinkImport))", "Wuwa keeps fallback open; old link games keep manual fallback collapsed; Skland games never show link entry");
            Contains(gacha, "var storedHint = rule.AuthKind == \"wuwa\"", "per-game expiry note lives only in manual-link area");
            Contains(gacha, "var hint = UiKit.Text(this, storedHint", "manual hint uses truthful per-game expiry");
            NotContains(gacha, "链接只读一次、不保存 authkey", "old repeated link/credential lecture removed");
            NotContains(gacha, "仅向官方记录域名发送请求", "old internal network explanation removed from page");
            Contains(ui, "\"登录直读\"", "direct login is the headline method");
            Contains(ui, "new AuroraButton(this, \"登录直读\", Resource.Drawable.ic_log_in, ButtonKind.Primary, small: true)", "peer-sized primary button itself is named 登录直读 for both Genshin and ZZZ");
            Contains(ui, "1 => \"登录直读，一键读取已登录账号\"", "existing session is one tap with accessible action");
            Contains(ui, "0 => \"登录直读，打开米游社登录\"", "missing login opens the full methods dialog under same primary action");
            Contains(ui, "ShowAddMethodDialog(Community.MiHoYo, null)", "gacha login delegates to the shared account login chooser");
            Contains(ui, "\"切换账号 / 重新授权\"", "stale or other account can refresh authorization without long copy");
            NotContains(ui, "星铁暂不支持登录直读", "HSR not given a dead or tiny login caption");
            var hsrGuide = Source("src/CheckinHub.Android/MainActivity.GachaGuide.cs");
            NotContains(hsrGuide, "云游戏自动读取", "rejected HSR cloud guidance removed");
            NotContains(hsrGuide, "米游社登录态不能为星铁代签这种授权", "old link-first limitation copy replaced by actual phone flow");
            NotContains(ui, "genAuthKey", "no developer protocol detail in user-visible UI");
            NotContains(ui, "社区客户端目前也无可用实现", "no community-implementation lecture");
            NotContains(ui, "签发的只读授权仅在本次内存中使用", "old verbose authority explanation removed");
            Contains(gacha, "var fileButton = new AuroraButton(this, \"从 UIGF / SRGF 备份导入\",", "file backup remains a named secondary method");
            NotContains(gacha, "var preferFile", "backup no longer masquerades as HSR primary reading");
        });

        run("R17 gacha detail visuals: icon metric tiles, rounded gradient meters for pity/UP/month, colored item badges and compact gold rows", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var meter = Source("src/CheckinHub.Android/Ui/GachaMeterView.cs");
            Check(Regex.Matches(gacha, "new GachaMeterView\\(").Count >= 5, "meters reused for reading, win rate, monthly bars, five-star pity and four-star pity");
            Contains(meter, "protected override void OnDraw(Canvas canvas)", "custom meter paints canvas");
            Contains(meter, "canvas.DrawRoundRect(", "rounded bar geometry");
            Contains(meter, "new LinearGradient(0, 0, right, 0, _start, _end,", "visible gradient fill");
            Contains(meter, "Math.Clamp(value / (float)max, 0f, 1f)", "meter fractions clamped");
            Contains(gacha, "private View BuildGachaMetricTile(string label, string value, int iconRes, Color tint)", "metric tiles with pictograms");
            Contains(gacha, "BuildGachaMetricTile(\"总抽数\"", "total pulls tile");
            Contains(gacha, "Resource.Drawable.ic_star_filled, Palette.Amber", "gold count uses star art");
            Contains(gacha, "Resource.Drawable.ic_bolt, Palette.Violet", "average uses bolt art");
            Contains(gacha, "private View BuildGachaGoldLog(GachaSummary summary)", "recent gold redesigned");
            Contains(gacha, "badge.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.13f), 12, Palette.Alpha(tone, 0.27f), 1);", "item badges are illustrated color medallions");
            Contains(gacha, "isUnknown ? Resource.Drawable.ic_star_filled : GachaKindIcon(kind)", "gold row uses role/weapon pictogram");
            Contains(gacha, "var bar = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(17), 10);", "monthly volume uses proportional horizontal bars rather than text-only tiles");
            Contains(gacha, "bar.SetValue(month.Total, maxTotal);", "month bar scales to visible max month");
            Contains(gacha, "meter.SetValue(Math.Min(pool.CurrentPity, pool.HardPity), pool.HardPity);", "pity meter uses hard pity denominator");
            Contains(gacha, "var fourMeter = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(15), 6);", "four-star pity has its own secondary meter");
            Contains(gacha, "winMeter.SetValue(summary.UpCount, judged);", "UP rate gets visual meter");
        });

        run("R17 role vs weapon: names/titles in gacha details and card pools receive two semantic colors; copper/gold only for weapons and cool blue only for characters", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var banners = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            Contains(gacha, "if (GachaItemClassifier.IsCharacter(kind)) return Palette.Info;", "character text uses cool blue token");
            Contains(gacha, "if (GachaItemClassifier.IsWeapon(kind)) return Palette.Amber;", "weapon family text uses warm gold token");
            Contains(gacha, "var tone = isUnknown ? Palette.Amber : GachaKindTone(kind);", "gold row tint separates role vs weapon");
            Contains(gacha, "var nameTone = isUnknown ? Palette.Text : tone;", "recent gold names are colored semantically");
            Contains(gacha, "UiKit.Icon(this, Resource.Drawable.ic_character, 16, Palette.Violet)", "UP rate explains its character-pool scope with character pictogram");
            Contains(gacha, "isUnknown ? Resource.Drawable.ic_star_filled : GachaKindIcon(kind)", "role silhouette / weapon sword glyphs");
            Contains(gacha, "var label = UiKit.Text(this, pool.Label, 15.8f, GachaKindTone(kind), bold: true);", "per-pool title colored role blue or weapon gold");
            Contains(gacha, "UiKit.Icon(this, hitKind == BannerPoolType.Unspecified ? Resource.Drawable.ic_star_filled : GachaKindIcon(hitKind), 32", "per-pool recent gold uses item-kind pictogram");
            Contains(gacha, ", 13.8f, hitTone, bold: true);", "per-pool recent gold names colored by kind");
            Contains(banners, "var title = UiKit.Text(this, stat.Label, 16.5f, GachaKindTone(stat.BannerType), bold: true);", "single-art banner title colored by pool category");
            Contains(banners, "var nameTone = itemKind == BannerPoolType.Unspecified ? Palette.Text2 : GachaKindTone(itemKind);", "multi-UP item names colored by explicit item kind");
            Contains(banners, "var titleTone = GachaKindTone(stat.BannerType);", "multi-art weapon pool title uses weapon tone");
        });

        run("R17 user copy audit: removed internal jargon and long defensive essays from gacha/banner/status surfaces; replacement strings are concise", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var ui = Source("src/CheckinHub.Android/MainActivity.GachaLogin.cs");
            var file = Source("src/CheckinHub.Android/MainActivity.GachaFile.cs");
            var banners = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var info = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            var allUi = string.Join("\n", Directory.GetFiles(Path.Combine(SourceRoot(), "src", "CheckinHub.Android"), "MainActivity*.cs").Select(File.ReadAllText));
            foreach (var banned in new[] { "无图不冒充", "官方立绘优先", "独立卡池页", "不消耗任何游戏资源", "不替你抽卡", "统计不是官方概率承诺", "不把它当完整垫抽", "避免拿截断的首金冒充", "仅代表已导入的部分", "可在上方「最近出金」展开查看", "该卡池未登记硬保底规则，仅统计实际抽数与出金，不套用其它卡池保底。", "图片未加载 · 暂以游戏图标代替", "暂无官方立绘 · 以游戏内卡池为准", "选择上方方式开始" })
                NotContains(allUi, banned, "internal/defensive copy removed: " + banned);
            Contains(shell, "return _infoLoading ? \"正在刷新卡池…\" : \"当前与即将开放\";", "banner app-bar subtitle is useful scope only");
            Contains(shell, "$\"{GachaShortGameName(_gachaGame)} · 本机抽卡分析\"", "gacha subtitle names selected game");
            Contains(banners, "BuildPageHeader(\"卡池\", \"当前与即将开放\", null)", "banner page heading concise");
            Contains(banners, "\"图片加载失败\" : \"暂无图片\"", "art fallback note short and factual");
            NotContains(gacha, "var foot = UiKit.Text", "old gacha disclaimer paragraph removed");
            NotContains(gacha, "scopeNote", "old recent-gold footnote block removed");
            NotContains(gacha, "该卡池未登记硬保底规则", "old pity disclaimer removed");
            NotContains(gacha, "UP/歪按已知常驻名单保守归类", "old long gold footnote removed");
            Contains(gacha, "「歪」＝本次最高品级不是当期 UP，不一定是常驻。", "verdict legend explains meaning in plain language");
            Contains(file, "读取文件失败，本机记录未改动：", "file errors concise and preserve data");
            NotContains(file, "备份只代表文件所含内容", "old backup disclaimer removed");
            NotContains(file, "本次联网读取时仍会向官方全量核对补齐", "old backup comparison removed");
            Contains(pages, "\"最近 90 天 · 保存在本机\"", "records subtitle trimmed");
            Contains(info, "部分实时数据未读到：", "partial-data warning plain");
            NotContains(info, "缺失不等于 0 或已完成", "old lecture removed from warning");
            NotContains(ui, "请继续用下方官方分享链接", "long HSR guidance removed");
        });

        run("R17 settings navigation: top category rail exposes six destinations and scrolls existing groups into view", () =>
        {
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var nav = Source("src/CheckinHub.Android/MainActivity.SettingsNav.cs");
            Contains(pages, "var settingsNavIndex = header != null ? 1 : 0;", "expanded header shifts insertion index; compact starts at zero");
            foreach (var tuple in new[] { "(\"签到\", Resource.Drawable.ic_checkin, signGroup)", "(\"刷新\", Resource.Drawable.ic_refresh, refreshGroup)", "(\"提醒\", Resource.Drawable.ic_alarm, reminderGroup)", "(\"外观\", Resource.Drawable.ic_moon, lookGroup)", "(\"更新\", Resource.Drawable.ic_download, updateGroup)", "(\"数据\", Resource.Drawable.ic_lock, dataGroup)" })
                Contains(pages, tuple, "settings destination wired: " + tuple);
            var navAdd = pages.IndexOf("content.AddView(settingsNav, Math.Min(settingsNavIndex, content.ChildCount),", StringComparison.Ordinal);
            var footerAdd = pages.IndexOf("var footer = new LinearLayout(this) { Orientation = Orientation.Horizontal };", pages.IndexOf("BuildSettingsQuickNav", StringComparison.Ordinal), StringComparison.Ordinal);
            Check(navAdd > 0 && footerAdd > navAdd, "navigation inserted at top (header offset) before footer");
            Contains(nav, "private View BuildSettingsQuickNav(params (string Label, int Icon, View Target)[] items)", "one reusable anchor rail");
            Contains(nav, "new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false }", "narrow screens can horizontally scroll all six categories");
            Contains(nav, "chip.SetMinimumHeight(UiKit.Dp(38));", "touch target sized chip");
            Contains(nav, "chip.Clickable = true;", "chips keyboard/accessibility clickable");
            Contains(nav, "UiKit.Haptic(chip);", "tap feedback");
            Contains(nav, "JumpToSettingsGroup(target);", "tap scrolls, does not mutate settings");
            Contains(nav, "var content = scroll.GetChildAt(0);", "target position resolved inside current page content");
            Contains(nav, "var y = Math.Clamp(target.Top - UiKit.Dp(8), 0, max);", "jump clamped to scroll range with breathing room");
            Contains(nav, "scroll.SmoothScrollTo(0, y);", "animated scroll when motion enabled");
            Contains(nav, "scroll.ScrollTo(0, y);", "instant reduced-motion fallback");
            Contains(pages, "签到、提醒、外观、更新与安全", "settings header now reflects full categories");
            NotContains(pages, "首次安装默认浅色「晨光纸」；可手动切换深色「极光墨」，或跟随系统。", "long theme explanation removed");
            NotContains(pages, "开启入场、按压与状态过渡；系统减少动态时保留短透明度，低端机停用装饰动画。关闭后全部即时切换。", "long motion implementation note removed");
        });
    }
}
