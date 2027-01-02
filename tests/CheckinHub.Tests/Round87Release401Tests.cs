using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v4.0.1 反馈：标准池不判歪、折叠入口唯一、官方游戏名、等宽两行指标、方舟等权多 UP 卡池与紧凑左右角色结构。</summary>
internal static class Round87Release401Tests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Contains(string text, string token, string what) => Check(text.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string text, string token, string what) => Check(!text.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null) { if (Directory.Exists(Path.Combine(d.FullName, "src", "CheckinHub.Core"))) return d.FullName; d = d.Parent; }
        throw new InvalidOperationException("找不到仓库根目录");
    }
    private static string Src(params string[] parts) => File.ReadAllText(Path.Combine(new[] { Root(), "src" }.Concat(parts).ToArray()));
    private static GachaRecord Hit(string game, string pool, string name, string id, string type, int rank, int pos)
        => new() { Id = "fixture" + pos, PoolType = pool, PoolName = pool, Name = name, ResourceId = id, ItemType = type, Rank = rank, Position = pos, OccurredAtMs = pos * 1000, Time = "2026-12-21 20:00:" + pos.ToString("00") };
    private static string Section(string source, string startToken, string endToken)
    {
        var a = source.IndexOf(startToken, StringComparison.Ordinal);
        var b = source.IndexOf(endToken, a + startToken.Length, StringComparison.Ordinal);
        Check(a >= 0 && b > a, "source section " + startToken);
        return source[a..b];
    }

    public static void Run(Action<string, Action> run)
    {
        run("R87 standard pools never produce UP/off-banner/unknown verdicts across all six games", () =>
        {
            // Genshin standard: both a character and a weapon stay plain five-stars.
            var gi = GachaAnalyzer.BuildSummary("genshin", new GachaStoredData { GameKey = "genshin", Uid = "100000001", Records = { Hit("genshin", "200", "琴", "10000032", "角色", 5, 1), Hit("genshin", "200", "天空之刃", "11509", "武器", 5, 2) } });
            Check(gi.Pools[0].FiveStars.All(h => h.IsFeatured == null), "Genshin permanent characters/weapons have no UP/off label");
            Check(gi.Pools[0].UpCount == 0 && gi.Pools[0].OffBannerCount == 0 && gi.Pools[0].VerdictUnknownCount == 0, "Genshin permanent pool excluded from every verdict bucket");
            // WuWa permanent character pool.
            var ww = GachaAnalyzer.BuildSummary("wuwa", new GachaStoredData { GameKey = "wuwa", Uid = "100000002", Records = { Hit("wuwa", "3", "维里奈", "1503", "角色", 5, 1) } });
            Check(ww.Pools[0].FiveStars.All(h => h.IsFeatured == null) && ww.OffBannerCount == 0 && ww.VerdictUnknownCount == 0, "WuWa permanent pool has no off-banner or unknown verdict");
            // Arknights standard family: a real static list must not turn a six-star into off-banner.
            var ak = GachaAnalyzer.BuildSummary("arknights", new GachaStoredData { GameKey = "arknights", Uid = "100000003", Records = { Hit("arknights", "NORM_0_1_1", "能天使", "char_1032_exusiai", "角色", 6, 1) } });
            Check(ak.Pools[0].TopCount == 1, "Arknights standard six-star still counted as six-star");
            Check(ak.Pools[0].FiveStars[0].IsFeatured == null && ak.OffBannerCount == 0 && ak.VerdictUnknownCount == 0, "Arknights standard rotation has no off-banner or unknown");
            Check(ak.Pools[0].FiveStars[0].VerdictBranch == "ark_standard_pool_no_off_banner", "Arknights standard diagnostic is not applicable");
            // Endfield permanent character pool.
            var ef = GachaAnalyzer.BuildSummary("endfield", new GachaStoredData { GameKey = "endfield", Uid = "100000004", Records = { Hit("endfield", "standard", "莱万汀", "chr_0016_laevat", "角色", 6, 1) } });
            Check(ef.Pools[0].FiveStars[0].IsFeatured == null && ef.OffBannerCount == 0 && ef.VerdictUnknownCount == 0, "Endfield standard pool excluded from verdicts");
            Check(ef.Pools[0].FiveStars[0].VerdictBranch == "ef_standard_pool_no_off_banner", "Endfield standard diagnostic is not applicable");
            // HSR official snapshot may contain stale is_up values for standard/newbie; only event types contribute.
            bool?[] stale = { true, false };
            var types = new List<HsrWarpTypeStats> {
                new() { GachaType = "11", FiveStars = { new HsrWarpFiveStar { IsUp = true }, new HsrWarpFiveStar { IsUp = false }, new HsrWarpFiveStar { IsUp = null } } },
                new() { GachaType = "1", FiveStars = { new HsrWarpFiveStar { IsUp = stale[0] }, new HsrWarpFiveStar { IsUp = stale[1] } } },
                new() { GachaType = "2", FiveStars = { new HsrWarpFiveStar { IsUp = false } } }
            };
            var snap = new HsrWarpStatsSnapshot { Uid = "100000005", Types = types };
            Check(snap.FiveStarCount == 6, "HSR all five-stars remain counted");
            Check(snap.OfficialUpCount == 1 && snap.OfficialOffCount == 1 && snap.OfficialUnmarkedVerifiedCount == 1, "HSR summary verdict only counts event types; permanent/newbie stale flags ignored");
            Check(HsrWarpStatsProtocol.SupportsUpVerdict("11") && !HsrWarpStatsProtocol.SupportsUpVerdict("1") && !HsrWarpStatsProtocol.SupportsUpVerdict("2"), "HSR verdict eligibility is by real gacha type");
            Contains(Src("CheckinHub.Core", "Services", "HsrWarpStatsService.cs"), "foreach (var hit in parsed.FiveStars) hit.IsUp = null;", "HSR fetch strips stale verdict flags before persistence");
            var hsrUi = Src("CheckinHub.Android", "MainActivity.GachaHsrStats.cs");
            Contains(hsrUi, "if (type.FiveStars.Count > 0 && HsrWarpStatsProtocol.SupportsUpVerdict(type.GachaType))", "HSR standard hides UP/off/unknown chips");
            Contains(hsrUi, "if (eligible) statItems.Add((\"命中 UP\", $\"{pool.UpCount} 次\", Palette.Success));", "HSR standard hides per-pool UP hits");
        });

        run("R87 every fold has one hit target and gacha cards use only bottom buttons", () =>
        {
            var sections = Src("CheckinHub.Android", "MainActivity.Sections.cs");
            var sec = Section(sections, "var wrap = new FrameLayout(this)", "void ToggleSection");
            HasNot(sec, "wrap.Clickable = true", "overview chevron is only an indicator");
            HasNot(sec, "wrap.Click +=", "overview chevron has no separate handler");
            Contains(sections, "header.Click += (_, _) => ToggleSection(header);", "whole overview header is the sole toggle");
            var accounts = Src("CheckinHub.Android", "MainActivity.Accounts.cs");
            HasNot(accounts, "chevronWrap.Clickable = true", "account chevron no longer handles clicks");
            HasNot(accounts, "chevronWrap.Click +=", "account chevron has no duplicate handler");
            Contains(accounts, "ToggleRoleCollapse(account, chevron, roleBody);", "account row toggles its role list");
            var scope = Src("CheckinHub.Android", "MainActivity.DisplayScope.cs");
            HasNot(scope, "parent.Click += (_, _) => ToggleGroup();", "checkbox glyph has no second group toggle");
            Contains(scope, "parent.Clickable = false;", "whole game row alone handles group selection");
            var g = Src("CheckinHub.Android", "MainActivity.Gacha.cs");
            var months = Section(g, "private View BuildGachaMonths(", "private View BuildGachaGoldLog(");
            var gold = Section(g, "private View BuildGachaGoldLog(", "private View BuildGachaStatGrid(");
            var cat = Src("CheckinHub.Android", "MainActivity.GachaCategories.cs");
            foreach (var pair in new[] { ("month chart", months), ("global gold", gold), ("category", cat) })
            {
                HasNot(pair.Item2, "head.Clickable = true; head.Focusable = true;", pair.Item1 + " header must not duplicate bottom toggle");
                HasNot(pair.Item2, "head.Click +=", pair.Item1 + " header has no independent handler");
            }
            var cBlock = Section(cat, "var header = new LinearLayout(this)", "AddWithTopMargin(content, header");
            HasNot(cBlock, "header.Clickable = true", "category box has no header toggle");
            HasNot(cBlock, "header.Click +=", "category box has no duplicate handler");
            Contains(cat, "BuildGachaFoldControl(!collapsed", "category only toggles from the bottom button");
            Contains(gold, "BuildGachaFoldControl(false, $\"展开{titleCopy}", "global gold renders only the bottom expand button when collapsed");
            Contains(gold, "BuildGachaFoldControl(true, $\"展开{titleCopy}", "global gold reuses the same bottom button when expanded");
            Contains(months, "BuildGachaFoldControl(false, $\"展开全部 {summary.Months.Count} 个月 ▼\"", "month chart uses bottom toggle only when collapsible");
            Contains(months, "if (!canFoldMonths || !_gachaShowAllMonths)", "six or fewer months never show a dangling toggle");
            var pool = Section(g, "private View BuildGachaPoolCard(", "private void AppendGachaAllRecords(");
            HasNot(pool, "poolgold|", "no second per-pool recent-gold toggle");
            HasNot(pool, "ToggleRecentPool", "per-pool recent preview does not collapse independently");
            Contains(pool, "var poolRecordsCanFold = displaySettings.ShowFullRecords && pool.Records.Count > 0;", "pool preview and details share the one records state");
            Contains(pool, "(!poolRecordsCanFold || poolRecordsExpanded)", "collapsed records also hide the recent preview");
            var append = Section(g, "private void AppendGachaAllRecords(", "private static string GachaDetailTime(");
            Check(append.Split("收起抽卡记录 ▲").Length - 1 == 1, "one bottom collapse label per pool records panel");
            Contains(append, "if (expanded) { Collapse(); return; }", "same bottom button collapses before expanding");
            HasNot(append, "head.Clickable = true", "records header never duplicates the bottom toggle");
        });
    }
}
