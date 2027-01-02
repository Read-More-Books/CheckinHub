using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.11：抽卡记录清理内部术语、按游戏记住星级/完整记录开关、四五星默认显示、底部可折叠。</summary>
internal static class Round39GachaDisplaySettingsTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static string Source(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root() { var r = AppContext.BaseDirectory; for (var i = 0; i < 12 && !Directory.Exists(Path.Combine(r, "src", "CheckinHub.Android")); i++) r = Path.GetDirectoryName(r) ?? r; return r; }
    private static void Has(string source, string token, string what) => Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string source, string token, string what) => Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string CodeOnly(string source) => string.Join("\n", source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    public static void Run(Action<string, Action> run)
    {
        run("R62 display rank catalog: six stars only for games with six-star rarity; ZZZ uses S/A/B; lower observed ranks become selectable", () =>
        {
            Equal("6,5,4,3", string.Join(",", GachaDisplayRules.AvailableRanks("arknights")), "Arknights has six/five/four/three");
            Equal("6,5,4", string.Join(",", GachaDisplayRules.AvailableRanks("endfield")), "Endfield has six/five/four and no three-star wish rarity");
            Equal("5,4,3", string.Join(",", GachaDisplayRules.AvailableRanks("genshin")), "Genshin has no six-star option");
            Equal("5,4,3", string.Join(",", GachaDisplayRules.AvailableRanks("hsr")), "HSR has no six-star option");
            Equal("5,4,3", string.Join(",", GachaDisplayRules.AvailableRanks("wuwa")), "Wuwa has no six-star option");
            Equal("4,3,2", string.Join(",", GachaDisplayRules.AvailableRanks("zzz")), "ZZZ is S/A/B, not six/five-star");
            Check(!GachaDisplayRules.AvailableRanks("hsr").Contains(6), "HSR never offers a six-star toggle");
            Equal("S 级", GachaDisplayRules.RankName("zzz", 4), "ZZZ top rank label");
            Equal("A 级", GachaDisplayRules.RankName("zzz", 3), "ZZZ second rank label");
            Equal("B 级", GachaDisplayRules.RankName("zzz", 2), "ZZZ third rank label");
            Equal("六星", GachaDisplayRules.RankName("endfield", 6), "Endfield six-star label");
            Equal("五星", GachaDisplayRules.RankName("genshin", 5), "Genshin five-star label");
            Equal("★★★★★", GachaDisplayRules.RankStars(5), "five stars glyph");
            var ark = new GachaStoredData { GameKey = "arknights", Uid = "1", UpdatedAt = DateTimeOffset.Now };
            ark.Records.Add(new GachaRecord { Id = "a1", PoolType = "NORM_79_0_4", Name = "测试六星", Rank = 6, Time = "2026-12-01 10:00:00" });
            ark.Records.Add(new GachaRecord { Id = "a2", PoolType = "NORM_79_0_4", Name = "测试二星", Rank = 2, Time = "2026-12-01 10:00:01" });
            var arkSummary = GachaAnalyzer.BuildSummary("arknights", ark);
            Equal("6,5,4,3,2", string.Join(",", GachaDisplayRules.AvailableRanks("arknights", arkSummary)), "observed lower rarity joins selectable ranks");
        });

        run("R62 per-game defaults: four stars and above on, low stars off, complete records on; full record switch is independent", () =>
        {
            var gen = GachaDisplayRules.Defaults("genshin");
            Equal(true, gen.ShowFullRecords, "default keeps expandable details");
            Equal(true, gen.IsRankVisible(5), "default shows five-star");
            Equal(true, gen.IsRankVisible(4), "default shows four-star");
            Equal(false, gen.IsRankVisible(3), "default hides three-star");
            Equal(false, gen.IsRankVisible(6), "five-star game has no six-star visibility");
            var ark = GachaDisplayRules.Defaults("arknights");
            Equal(true, ark.IsRankVisible(6), "Arknights default shows six-star");
            Equal(true, ark.IsRankVisible(5), "Arknights default shows five-star");
            Equal(true, ark.IsRankVisible(4), "Arknights default shows four-star");
            Equal(false, ark.IsRankVisible(3), "Arknights default hides three-star");
            var zzz = GachaDisplayRules.Defaults("zzz");
            Equal(true, zzz.IsRankVisible(4), "ZZZ default shows S");
            Equal(true, zzz.IsRankVisible(3), "ZZZ default shows A");
            Equal(false, zzz.IsRankVisible(2), "ZZZ default hides B");
            Equal(false, zzz.IsRankVisible(5), "ZZZ never enables five-star toggle");
            var chosen = new GachaDisplaySettings { ShowFullRecords = true, RankMask = ark.RankMask | (1 << 3) };
            Check(chosen.IsRankVisible(3), "three-star can be turned on");
            chosen.ShowFullRecords = false;
            Check(!chosen.ShowFullRecords, "complete records can be turned off independently");
            Check(GachaDisplayRules.Defaults("arknights").IsRankVisible(3) == false, "changing one settings object never mutates defaults");
        });

        run("R62 detail filter keeps newest order, respects rank toggles and master switch, and counts per rank without touching stats", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var data = new GachaStoredData { GameKey = "arknights", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            void Add(long offsetSeconds, int pos, int rank, string name) => data.Records.Add(new GachaRecord
            {
                Id = "ark:" + offsetSeconds + ":" + pos, PoolType = "NORM_79_0_4", PoolName = "测试寻访", Name = name, ItemType = "角色", Rank = rank,
                OccurredAtMs = at + offsetSeconds * 1000, Position = pos, Time = SklandGachaParser.FormatChinaTime(at + offsetSeconds * 1000),
            });
            Add(1, 1, 6, "最新六星"); Add(2, 2, 4, "四星"); Add(3, 3, 3, "三星一"); Add(4, 4, 5, "五星"); Add(5, 5, 3, "三星二");
            var summary = GachaAnalyzer.BuildSummary("arknights", data);
            var pool = summary.Pools.Single();
            Equal(5, summary.TotalPulls, "all five pulls counted regardless of display settings");
            var newestFirst = pool.Records.AsEnumerable().Reverse().ToList();
            Equal("三星二,五星,三星一,四星,最新六星", string.Join(",", newestFirst.Select(r => r.Name)), "source order is newest first");
            var defaults = GachaDisplayRules.Defaults("arknights");
            var shown = GachaDisplayRules.FilterDetails(newestFirst, defaults);
            Equal("五星,四星,最新六星", string.Join(",", shown.Select(r => r.Name)), "default keeps only four stars and above, preserving newest-first order");
            Equal(3, GachaDisplayRules.CountRank(summary, 6) + GachaDisplayRules.CountRank(summary, 5) + GachaDisplayRules.CountRank(summary, 4), "high-rank counts from full records");
            Equal(2, GachaDisplayRules.CountRank(summary, 3), "three-star count still available to settings sheet");
            var all = defaults.Clone(); all.RankMask |= 1 << 3;
            Equal(5, GachaDisplayRules.FilterDetails(newestFirst, all).Count, "turning on three-star shows every pull");
            var onlySix = new GachaDisplaySettings { ShowFullRecords = true, RankMask = 1 << 6 };
            Equal("最新六星", string.Join(",", GachaDisplayRules.FilterDetails(newestFirst, onlySix).Select(r => r.Name)), "rank selection can narrow to six-star only");
            var off = all.Clone(); off.ShowFullRecords = false;
            Equal(0, GachaDisplayRules.FilterDetails(newestFirst, off).Count, "master off hides details even when ranks are selected");
            Equal(5, summary.TotalPulls, "display filtering never alters total pull statistics");
            Equal(1, GachaDisplayRules.CountRank(summary, 6), "top count still includes six-star when hidden by rank filter");
        });

        run("R63 UI wiring: per-game persisted settings, gear bar on every results page, rank checkboxes and full-record switch, filtered list with bottom collapse", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var display = Source("src/CheckinHub.Android/MainActivity.GachaDisplay.cs");
            var gachaCode = CodeOnly(gacha);
            var displayCode = CodeOnly(display);
            Has(gacha, "var displaySettings = GachaDisplay(hasFullSummary ? summary!.GameKey : \"hsr\");", "results and official-only HSR load per-game settings");
            Has(gacha, "AddWithTopMargin(content, BuildGachaDisplayBar(rule, hasFullSummary ? summary : null), 10);", "results toolbar sits above overview for all six games including HSR");
            Has(gacha, "var hasGold = summary.RecentFiveStars.Count > 0 && displaySettings.IsRankVisible(summary.TopRank);", "recent gold list respects top-rank visibility");
            Has(gacha, "var poolRecordsCanFold = displaySettings.ShowFullRecords && pool.Records.Count > 0;", "pool preview follows the single full-record fold state");
            Has(gacha, "if (pool.Records.Count > 0 && displaySettings.ShowFullRecords) AppendGachaAllRecords(outer, pool, gameKey, displaySettings);", "complete-record switch hides entire detail section");
            Has(gacha, "var ordered = allNewest.Where(record => displaySettings.IsRankVisible(record.Rank)).ToList();", "detail list uses selected ranks");
            Has(gacha, "var hiddenCount = allNewest.Count - ordered.Count;", "hidden count kept for transparent summary");
            Has(gacha, "已隐藏 {hiddenCount} 条未选星级", "header tells how many pulls are hidden by filter");
            Has(gacha, "GachaRankTone(gameKey, record.Rank)", "detail rows color-code rarity");
            Has(display, "private static Color GachaRankTone(string gameKey, int rank)", "shared rarity tone helper");
            Has(display, "if (gameKey == \"arknights\" && rank >= 5) return Palette.Amber;", "Arknights five-star remains gold");
            Has(display, "if (rank == 4 && gameKey != \"zzz\") return Palette.Violet;", "four-star is visibly distinguished");
            Has(gacha, "var toggle = UiKit.Text(this, expanded ? \"收起抽卡记录 ▲\" : $\"展开抽卡记录 · {ordered.Count} 条 ▼\"", "single bottom fold control exists in both states");
            Has(gacha, "if (expanded) { Collapse(); return; }", "bottom collapse wired");
            Has(gacha, "void Collapse()", "shared collapse helper");
            Has(gacha, "_gachaExpandedRecords.Remove(stateKey);", "collapse clears expanded state");
            Has(gacha, "_gachaRecordLimits.Remove(stateKey);", "collapse resets page limit");
            HasNot(gacha, "head.AddView(UiKit.Text(this, expanded ? \"收起 ▲\" : \"展开 ▼\"", "top header no longer duplicates the bottom toggle");
            Has(display, "private const int GachaDisplayPrefsVersion = 1;", "settings schema versioned");
            Has(display, "$\"gacha_display_v{GachaDisplayPrefsVersion}_{gameKey}_{suffix}\"", "preference key namespaced per game and suffix");
            Has(display, "private GachaDisplaySettings GachaDisplay(string gameKey)", "settings read per game");
            Has(display, "private void SaveGachaDisplay(string gameKey, GachaDisplaySettings settings)", "settings save per game");
            Has(display, "_prefs.GetInt(GachaDisplayPrefKey(gameKey, \"rank_mask\"), defaults.RankMask);", "rank mask loaded from preferences with defaults");
            Has(display, "_prefs.GetBoolean(GachaDisplayPrefKey(gameKey, \"show_full\"), defaults.ShowFullRecords);", "full-record switch loaded from preferences");
            Has(display, ".PutBoolean(GachaDisplayPrefKey(gameKey, \"show_full\"), settings.ShowFullRecords)", "full-record switch persisted");
            Has(display, ".PutInt(GachaDisplayPrefKey(gameKey, \"rank_mask\"), settings.RankMask)", "rank mask persisted");
            Has(display, "ShowGachaDisplaySettings(string gameKey)", "settings dialog method");
            Has(display, "BuildModalHeader(\"记录显示\"", "settings sheet title");
            Has(display, "fullText.AddView(UiKit.Text(this, \"显示完整记录\"", "complete-record toggle label");
            Has(display, "new ToggleSwitch(this)", "native app switch for complete records");
            Has(display, "new CheckBoxView(this)", "app checkbox for each rank");
            Has(display, "GachaDisplayRules.AvailableRanks(gameKey, summary).ToList()", "dialog lists only ranks the game has");
            Has(display, "foreach (var rank in ranks)", "one checkbox per available rank");
            Has(display, "ShowToast(\"至少保留一个星级\")", "guards against empty rank selection");
            Has(display, "new AuroraButton(this, \"恢复默认\"", "reset to defaults action");
            Has(display, "new AuroraButton(this, \"完成\"", "apply action");
            Has(display, "SaveGachaDisplay(gameKey, new GachaDisplaySettings { ShowFullRecords = showFull, RankMask = mask });", "apply saves both controls");
            Has(display, "ShowGachaDisplaySettings(rule.GameKey);", "adjust opens this game only");
            Has(display, "逐抽明细已关闭", "toolbar explains master off");
            // 可见界面不再出现内部术语；投影到界面的文字保持简洁。
            foreach (var banned in new[] { "官方", "UP 物品", "官方顺序", "官方池 ID", "官方池型", "官方分类", "cardPoolType=" })
                HasNot(gachaCode, banned, "gacha results UI has no internal jargon");
            foreach (var banned in new[] { "官方", "UP 物品", "ItemType", "is_up", "retcode", "gacha_count", "brief", "e_hkrpg_token" })
            {
                HasNot(displayCode, banned, "display settings UI has no internal jargon");
            }
        });

        run("R63 HSR stats UI copy: no official/internal field jargon; user-facing names for stars, UP verdict, pity and latest five-stars", () =>
        {
            var stats = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            var code = CodeOnly(stats);
            foreach (var token in new[] { "读取五星统计 · 免进游戏", "只读取五星记录、UP 标记、抽数与垫抽", "不含四星/三星逐抽", "记录总抽数", "五星总数", "命中 UP", "歪（非UP）",
                "最近五星", "本期 UP", "累计抽数", "第 {hit.GachaCount} 抽出金", "按时间倒序", "暂无垫抽数据" })
                Has(stats, token, "HSR stats clean copy");
            foreach (var banned in new[] { "官方", "UP 物品", "is_up", "retcode", "gacha_count", "e_hkrpg_token" })
                HasNot(code, banned, "HSR stats visible code has no internal jargon");
            HasNot(code, "hit.Item.ItemType}", "item type field is not interpolated into visible record rows");
            HasNot(code, "官方 brief", "brief field name is not shown in headings");
            Has(code, "歪（非 UP）", "HSR stats keeps explicit non-UP verdict");
            Has(code, "UP", "HSR stats keeps explicit UP verdict");
            Has(stats, "未标注", "HSR stats keeps unknown UP state instead of guessing");
            Has(stats, "private void AppendHsrOfficialStatsSections(LinearLayout content, GachaDisplaySettings displaySettings)", "HSR stats sections are appended inside unified results with the page display settings");
            HasNot(stats, "GachaInfoTab.Official", "no standalone HSR official tab remains");
            Has(stats, "var showFiveDetails = displaySettings.ShowFullRecords && displaySettings.IsRankVisible(5);", "HSR stats five-star details respect five-star and complete-record switches");
            Has(stats, "if (type.FiveStars.Count > 0 && showFiveDetails)", "HSR per-pool five-star list respects display settings");
            Has(stats, "if (snapshot.BriefItems.Count > 0 && displaySettings.IsRankVisible(5))", "HSR recent five-star summary respects five-star switch");
        });
    }
}
