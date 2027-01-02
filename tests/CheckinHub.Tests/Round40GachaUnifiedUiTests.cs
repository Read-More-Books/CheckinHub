using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.12：星铁并入记录与分析、逐游戏勾选与游戏显隐、低星真实美术、大 UP 图与右列逐卡池记录。</summary>
internal static class Round40GachaUnifiedUiTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static string Source(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root() { var r = AppContext.BaseDirectory; for (var i = 0; i < 12 && !Directory.Exists(Path.Combine(r, "src", "CheckinHub.Android")); i++) r = Path.GetDirectoryName(r) ?? r; return r; }
    private static void Has(string source, string token, string what) => Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string source, string token, string what) => Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string CodeOnly(string source) => string.Join("\n", source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    public static void Run(Action<string, Action> run)
    {
        run("R70 rank toggles are game-specific and old cross-game masks are repaired", () =>
        {
            Equal("6,5,4,3", string.Join(",", GachaDisplayRules.AvailableRanks("arknights")), "Arknights wish pool has three-star");
            Equal("6,5,4", string.Join(",", GachaDisplayRules.AvailableRanks("endfield")), "Endfield has no three-star wish rank");
            Equal("5,4,3", string.Join(",", GachaDisplayRules.AvailableRanks("genshin")), "Genshin offers five/four/three");
            Equal("4,3,2", string.Join(",", GachaDisplayRules.AvailableRanks("zzz")), "ZZZ offers S/A/B");
            var ef = GachaDisplayRules.Defaults("endfield");
            Equal(false, ef.IsRankVisible(3), "Endfield default never selects nonexistent three-star");
            Check(ef.IsRankVisible(6) && ef.IsRankVisible(5) && ef.IsRankVisible(4), "Endfield defaults show six/five/four");
            var repaired = GachaDisplayRules.SanitizeMask("endfield", (1 << 6) | (1 << 3));
            Equal(1 << 6, repaired, "stale three-star bit is removed without discarding valid six-star choice");
            Equal(GachaDisplayRules.DefaultRankMask("endfield"), GachaDisplayRules.SanitizeMask("endfield", 1 << 3), "only-invalid mask falls back to this game defaults");
            Equal((1 << 5) | (1 << 4) | (1 << 3), GachaDisplayRules.SanitizeMask("genshin", (1 << 6) | (1 << 5) | (1 << 4) | (1 << 3)), "Genshin never inherits six-star bit");
            var display = Source("src/CheckinHub.Android/MainActivity.GachaDisplay.cs");
            Has(display, "GachaDisplayRules.SanitizeMask(gameKey, savedMask, summary)", "loaded mask sanitized against actual game ranks and local records");
            Has(display, "check.Clickable = false;", "decorative checkbox square no longer swallows taps");
            Has(display, "check.Focusable = false;", "row owns accessibility focus and toggle");
            Has(display, "row.Click += (_, _) => { Toggle();", "tap anywhere on row toggles the same state");
            Has(display, "row.ContentDescription = (check.Checked", "row announces checked state after toggle");
        });

        run("R70 gacha selector hides unselected games by default and exposes a disclosure", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "private bool _gachaShowUnselectedGames;", "unselected game disclosure defaults closed");
            Has(gacha, "if (!role.Selected) continue;", "visibility comes from selected account roles");
            Has(gacha, "if (_gachaShowUnselectedGames) return GachaGameCatalog.GameKeys.ToList();", "only explicit disclosure expands all games");
            Has(gacha, "return selected;", "default visible set is selected roles only");
            Has(gacha, "var keys = GachaVisibleGameKeys();", "selector consumes filtered keys");
            Has(gacha, "已隐藏 {hiddenKeys.Count} 个未勾选游戏 · 点此显示 ▼", "hidden games count visible above selector");
            Has(gacha, "_gachaShowUnselectedGames = !_gachaShowUnselectedGames;", "disclosure toggles on tap");
            Has(gacha, "EnsureGachaSelectedGame();", "current game follows selection changes");
            Has(gacha, "抽卡记录只显示已勾选的游戏", "empty-selection guidance does not silently show all games");
            Has(gacha, "keys.Count % 3 != 0", "one/two selected games keep bookmark width");
        });

        run("R70 HSR stats live directly inside results, no standalone star tab, with frozen settings bar and folding", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var stats = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            Has(gacha, "private enum GachaInfoTab { Read, Results }", "only reading and record analysis tabs");
            HasNot(gacha, "GachaInfoTab.Official", "no standalone HSR official tab references");
            HasNot(stats, "GachaInfoTab.Official", "HSR reader returns to unified results");
            Has(gacha, "if (_hsrStatsSnapshot != null) return GachaInfoTab.Results;", "saved HSR stats open analysis tab");
            Has(gacha, "(rule.GameKey == \"hsr\" && _hsrStatsSnapshot != null)", "results branch accepts official-only HSR data");
            Has(gacha, "if (rule.GameKey == \"hsr\" && _hsrStatsSnapshot != null) AppendHsrOfficialStatsSections(content, displaySettings);", "HSR sections appended below shared display bar");
            Has(gacha, "AddWithTopMargin(content, BuildGachaDisplayBar(rule, hasFullSummary ? summary : null), 10);", "HSR official-only still gets record display adjustment");
            Has(stats, "_gachaInfoTab = GachaInfoTab.Results;", "successful HSR read lands in record analysis");
            Has(stats, "_hsrStatsCollapsedTypes", "HSR collapse state exists");
            Has(stats, "fold.Clickable = true; fold.Focusable = true;", "single bottom button toggles folding");
            HasNot(stats, "arrow.SetPadding(UiKit.Dp(9), UiKit.Dp(6), UiKit.Dp(2), UiKit.Dp(6));", "type header arrow removed so it cannot duplicate the bottom fold control");
            Has(stats, "head.AddView(UiKit.Icon(this, GachaKindIcon(kind), 24, kindTone)", "type title gets a leading character/weapon icon");
            Has(stats, "UiKit.Text(this, type.Label, 16.5f, Palette.Text, bold: true)", "type title enlarged");
            Has(stats, "var fold = UiKit.Text(this, isExpanded ? \"收起完整记录 ▲\" : $\"展开完整记录 · {typeTotal} 抽 ▼\", 11.5f, Palette.Violet, bold: true);", "single bottom fold control exists in both states");
            Has(stats, "fold.Click += (_, _) => { UiKit.Haptic(fold); ToggleCollapsed(); };", "bottom fold wired");
            Has(stats, "歪（非UP）", "HSR keeps explicit off-banner verdict");
            Has(stats, "UP {up} 次", "HSR type-level UP count");
        });

        run("R70 all pool cards use large UP art on the left and right-column stats with verdict labels", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var stats = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            Has(gacha, "TryGachaOfficialArt(gameKey, heroName, heroResourceId, 104, GachaKindIcon(kind), tone);", "generic pool hero uses actual UP art at large size");
            Has(gacha, "heroArt.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);", "hero artwork fills its entire display frame");
            Has(gacha, "body.AddView(leftHero, new LinearLayout.LayoutParams(UiKit.Dp(108)", "artwork is left column of media card");
            Has(gacha, "body.AddView(right, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));", "stats and records occupy right column");
            Has(gacha, "AppendGachaAllRecords(outer, pool, gameKey, displaySettings);", "full pull details stay full-width under the card");
            Has(gacha, "var featuredHit = pool.FiveStars.Where(hit => hit.IsFeatured == true)", "hero prefers actual featured hit over off-banner result");
            Has(gacha, "heroResourceId = featuredHit.ResourceId; heroTag = \"最近命中的 UP\";", "hero label stays honest about aggregated pool types");
            Has(gacha, "StatItem($\"UP 命中 {pool.UpCount}\", Palette.Success, Resource.Drawable.ic_check_circle, true);", "pool statistics include UP hits");
            Has(gacha, "StatItem($\"歪（非UP） {pool.OffBannerCount}\", Palette.Danger, Resource.Drawable.ic_alert_triangle, true);", "pool statistics include explicit off-banner count");
            Has(gacha, "var verdictCopy = off ? \"歪（非UP）\" : \"UP\";", "each judged top hit carries UP/off-banner badge");
            Has(gacha, "var hitArt = TryGachaOfficialArt(gameKey, hit.Name, hit.ResourceId, recentArtDp,", "right-column rows retain actual item art");
            HasNot(gacha, "歪了", "old vague off-banner wording removed");
            Has(stats, "TryGachaOfficialArt(\"hsr\", pool.UpItem.Name, pool.UpItem.ItemId, 104, GachaKindIcon(upKind), upTone);", "HSR per-pool UP art enlarged to 104dp");
            Has(stats, "art.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);", "HSR UP art fills its square display box");
            Has(stats, "StatRow(\"累计抽数\", $", "HSR right column shows per-pool total as a row");
            Has(stats, "StatRow(\"命中 UP\", $", "HSR right column shows per-pool UP hits as a row");
            Has(stats, "titleRow = UiKit.Text(this, poolTitle, 14.8f, Palette.Text, bold: true)", "HSR pool name enlarged to match other records");
        });

        run("R70 low-rarity real game art is bundled for all five catalog games and unknown identities still stay unresolved", () =>
        {
            var cases = new[] {
                ("genshin", "班尼特", ""), ("genshin", "白铁大剑", ""), ("genshin", "翡玉法球", ""),
                ("hsr", "米沙", ""), ("hsr", "锋镝", ""), ("hsr", "天倾", ""),
                ("zzz", "狛野真斗", ""), ("zzz", "「残响」-III型", ""), ("zzz", "「月相」-弦", ""),
                ("wuwa", "白芷", "1103"), ("wuwa", "远行者长刃·辟路", "21010043"), ("wuwa", "暗夜佩枪·暗星", "21030013"),
                ("arknights", "能天使", ""), ("endfield", "洁尔佩塔", ""),
            };
            foreach (var (game, name, rid) in cases)
            {
                var asset = GachaOfficialIconCatalog.AssetPath(game, name, rid);
                Check(!string.IsNullOrWhiteSpace(asset), "official low-rarity identity resolves: " + game + " / " + name);
                var path = Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", asset!.Replace('/', Path.DirectorySeparatorChar));
                Check(File.Exists(path) && new FileInfo(path).Length > 1000, "real bundled artwork exists: " + asset);
                var bytes = File.ReadAllBytes(path);
                Check(bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E', "valid WebP: " + asset);
            }
            Equal("wuwa_1103", GachaOfficialIconCatalog.Find("wuwa", "白芷", "1103"), "WuWa low-rarity lookup remains resourceId-authoritative");
            Check(GachaOfficialIconCatalog.Find("hsr", "白铁大剑") == null, "other game cannot borrow a Genshin weapon");
            Check(GachaOfficialIconCatalog.Find("genshin", "白铁") == null, "partial name never matched");
            Equal(1558, Directory.GetFiles(Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items"), "*.webp").Length, "complete packaged artwork count");
            Equal(195, GachaOfficialIconCatalog.WuwaCount, "WuWa full role/weapon snapshot");
            Equal(187, GachaOfficialIconCatalog.WuwaNameFallbackCount, "ambiguous Rover names remain excluded");
        });
    }
}
