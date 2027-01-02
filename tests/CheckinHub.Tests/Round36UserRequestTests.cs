using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.8.01：抽卡美术可达性、逐池共享保底进度条、鸣潮歪/新池、首页返回、全游戏逐抽明细与方舟金星。</summary>
internal static class Round36UserRequestTests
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

    private static GachaRecord Ark(long at, int position, int rank, string pool, string resourceId = "char_test")
        => new()
        {
            Id = "ark:" + pool + ":" + at + ":" + position, PoolType = pool, PoolName = pool, Name = "测试干员" + at,
            ItemType = "角色", Rank = rank, ResourceId = resourceId, OccurredAtMs = at, Position = position,
            Time = SklandGachaParser.FormatChinaTime(at),
        };

    private static GachaRecord Ef(long at, int position, int rank, string pool, bool free = false, string itemType = "角色")
        => new()
        {
            Id = "ef:" + pool + ":" + at + ":" + position, PoolType = pool, PoolName = pool, Name = "测试物品" + at,
            ItemType = itemType, Rank = rank, ResourceId = "chr_test_" + at, OccurredAtMs = at, Position = position, IsFree = free,
            Time = SklandGachaParser.FormatChinaTime(at),
        };

    public static void Run(Action<string, Action> run)
    {
        run("R58 Skland art: real Arknights/Endfield assets resolve by official ID and unique official name without .webp.webp", () =>
        {
            var root = Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items");
            Equal("gacha-items/arknights_char_002_amiya.webp", GachaOfficialIconCatalog.AssetPath("arknights", null, "char_002_amiya"), "Arknights real character resolves by official ID");
            Check(File.Exists(Path.Combine(root, "arknights_char_002_amiya.webp")), "Arknights file exists in the APK asset directory");
            Equal("gacha-items/endfield_chr_0016_laevat.webp", GachaOfficialIconCatalog.AssetPath("endfield", null, "chr_0016_laevat"), "Endfield real character resolves by official ID");
            var arkName = GachaOfficialIconCatalog.AssetPath("arknights", "能天使", null);
            Check(arkName != null && arkName.EndsWith(".webp", StringComparison.Ordinal) && !arkName.EndsWith(".webp.webp", StringComparison.Ordinal), "Arknights old record with only a unique official name resolves by FindByName");
            Check(File.Exists(Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", arkName!.Replace('/', Path.DirectorySeparatorChar))), "name-resolved Arknights asset exists");
            var efName = GachaOfficialIconCatalog.AssetPath("endfield", "洁尔佩塔", null);
            Check(efName != null && File.Exists(Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", efName!.Replace('/', Path.DirectorySeparatorChar))), "Endfield old record with only a unique official name resolves to an existing asset");
            Equal(null, GachaOfficialIconCatalog.AssetPath("arknights", "完全不存在的干员XYZ", null), "unknown name never guesses an icon");
            Equal(null, GachaOfficialIconCatalog.AssetPath("endfield", null, "chr_unknown_xyz"), "unknown ID never guesses an icon");
            Check(GachaOfficialIconCatalog.AssetPath("arknights", "能天使", "unknown_id_xyz") != null, "old/renamed ID still falls back to the unique official name for Arknights");
        });

        run("R58 async art loader: no sync decode in constructor, instant fallback, bounded background decode and larger cache", () =>
        {
            var view = Source("src/CheckinHub.Android/Ui/OfficialItemIconView.cs");
            foreach (var token in new[] { "Task.Run(() => DecodeGated", "Post(() =>", "const int MaxEntries = 192", "new(MaxParallelDecodes, MaxParallelDecodes)", "canvas.DrawRoundRect(_rect, radius, radius, _fallbackBackground)", "_fallbackIcon.Draw(canvas)", "if (fallbackIconRes != 0)" })
                Has(view, token, "async fallback contract");
            HasNot(view, "_bitmap = Load(context, assetPath);", "constructor must not synchronously open/decode assets");
            HasNot(view, "return view.HasBitmap ? view : null;", "helper must not discard views waiting on background decode");
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "return new OfficialItemIconView(this, path, sizeDp, fallbackIconRes, fallbackTint);", "found path returns immediately with fallback icon/tone");
            Has(gacha, "TryGachaOfficialArt(gameKey, heroName, heroResourceId, heroArtDp, GachaKindIcon(kind), tone)", "pool compact hero uses async art");
            Has(gacha, "TryGachaOfficialArt(gameKey, record.Name, record.ResourceId, artSize, GachaKindIcon(kind), kindTone)", "all detail rows async art");
            Has(gacha, "TryGachaOfficialArt(gameKey, upName, upId, 92, GachaKindIcon(kind), tone)", "Arknights equal cast row uses real character art");
        });

        run("R58 Arknights pity groups: standard/classic shared 99, limited independent, unknown rule unmodeled", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var data = new GachaStoredData { GameKey = "arknights", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            data.Records.Add(Ark(at + 1000, 1, 3, "NORM_79_0_4"));
            data.Records.Add(Ark(at + 2000, 1, 6, "NORM_76_0_3"));
            data.Records.Add(Ark(at + 3000, 2, 4, "NORM_79_0_4"));
            data.Records.Add(Ark(at + 4000, 2, 3, "NORM_76_0_3"));
            data.Records.Add(Ark(at + 5000, 1, 4, "LIMITED_79_0_1"));
            data.Records.Add(Ark(at + 6000, 3, 3, "NORM_79_0_4"));
            data.Records.Add(Ark(at + 6500, 1, 3, "CLASSIC_58_0_1"));
            data.Records.Add(Ark(at + 7000, 3, 6, "NORM_76_0_3"));
            data.Records.Add(Ark(at + 8000, 4, 4, "NORM_79_0_4"));
            data.Records.Add(Ark(at + 9000, 1, 3, "NORM_79_0_3"));
            var summary = GachaAnalyzer.BuildSummary("arknights", data);
            var a = summary.Pools.Single(p => p.PoolType == "NORM_79_0_4");
            var b = summary.Pools.Single(p => p.PoolType == "NORM_76_0_3");
            Equal(99, a.HardPity, "standard real pool modeled hard pity");
            Equal(99, b.HardPity, "second standard pool same hard pity");
            Equal("ark:standard", a.PityGroup, "standard pool A group");
            Equal(a.PityGroup, b.PityGroup, "all standard-rule pools share one group");
            Equal(true, a.PitySharedAcrossPools, "standard group is shared");
            Equal(1, a.CurrentPity, "current pity after latest standard six includes low pulls in other standard pool");
            Equal(1, b.CurrentPity, "both standard pool cards show same shared water level");
            Equal(false, a.CurrentPityIsLowerBound, "seen a six in shared history so current is exact");
            Check(a.PityGroupLabel.Contains("99 抽必出六星", StringComparison.Ordinal), "rule label tells the hard pity");
            var secondSix = b.FiveStars.First(h => h.Pity == 4);
            Equal(true, secondSix.IntervalComplete, "shared interval 1 low + 2 lows in other standard pool + six = 4 is complete");
            var limited = summary.Pools.Single(p => p.PoolType == "LIMITED_79_0_1");
            Equal(99, limited.HardPity, "limited has its own 99 hard pity");
            Equal("ark:limited:LIMITED_79_0_1", limited.PityGroup, "limited pool is isolated by period");
            Equal(false, limited.PitySharedAcrossPools, "limited does not inherit");
            Equal(1, limited.CurrentPity, "limited counts only its own pull, not standard pulls");
            Equal(true, limited.CurrentPityIsLowerBound, "no six in limited history: lower bound");
            var classic = summary.Pools.Single(p => p.PoolType == "CLASSIC_58_0_1");
            Equal("ark:classic", classic.PityGroup, "classic uses its own shared group");
            Equal(1, classic.CurrentPity, "classic does not mix with standard");
            Equal(99, classic.HardPity, "classic hard pity");
            var unmodeled = summary.Pools.Single(p => p.PoolType == "NORM_79_0_3");
            Equal(0, unmodeled.HardPity, "unverified rule type 12 stays unmodeled");
            Equal("", unmodeled.PityGroup, "unmodeled pool has no group");
            Equal(1, a.CurrentPity, "unmodeled pool pulls never enter standard shared water");
        });

        run("R58 Endfield pity groups: special/rerun shared 80, joint/beginner/standard own, free excluded, weapon unmodeled", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var data = new GachaStoredData { GameKey = "endfield", Uid = "123456789", UpdatedAt = DateTimeOffset.Now };
            data.Records.Add(Ef(at + 1000, 1, 5, "special_1_0_1"));
            data.Records.Add(Ef(at + 2000, 1, 6, "special_1_0_2"));
            data.Records.Add(Ef(at + 3000, 2, 4, "special_1_0_1"));
            data.Records.Add(Ef(at + 4000, 2, 6, "special_1_0_2", free: true));
            data.Records.Add(Ef(at + 5000, 3, 3, "special_1_0_1"));
            data.Records.Add(Ef(at + 5500, 1, 4, "rerun_chr_aglina"));
            data.Records.Add(Ef(at + 6000, 3, 6, "special_1_0_2"));
            data.Records.Add(Ef(at + 7000, 4, 5, "special_1_0_1"));
            data.Records.Add(Ef(at + 8000, 1, 3, "joint_1_2_2"));
            data.Records.Add(Ef(at + 8500, 1, 3, "beginner"));
            data.Records.Add(Ef(at + 9000, 1, 3, "standard"));
            data.Records.Add(Ef(at + 9500, 1, 3, "weaponbox_1_7_1", itemType: "武器"));
            var summary = GachaAnalyzer.BuildSummary("endfield", data);
            var sp1 = summary.Pools.Single(p => p.PoolType == "special_1_0_1");
            var sp2 = summary.Pools.Single(p => p.PoolType == "special_1_0_2");
            Equal(80, sp1.HardPity, "special character pool official 80 hard pity");
            Equal("ef:special", sp1.PityGroup, "special group code");
            Equal(sp1.PityGroup, sp2.PityGroup, "all special pools share");
            Equal(true, sp1.PitySharedAcrossPools, "special shared");
            Equal(1, sp1.CurrentPity, "paid pulls after last paid six counted across special pools");
            Equal(1, sp2.CurrentPity, "same shared current pity on second special pool");
            Equal(false, sp1.CurrentPityIsLowerBound, "paid six seen in group: current exact");
            var paidSecond = sp2.FiveStars.First(h => !h.IsFree);
            Equal(3, paidSecond.Pity, "interval: low at 1, free six skipped, low paid 2 and 3, paid six at 4 = 3 paid pulls since reset");
            Equal(true, paidSecond.IntervalComplete, "paid interval complete across special pools despite free six between");
            var freeHit = sp2.FiveStars.Single(h => h.IsFree);
            Equal(0, freeHit.Pity, "free six has no paid pity");
            Equal(false, freeHit.IntervalComplete, "free six never counts as paid interval");
            var rerun = summary.Pools.Single(p => p.PoolType == "rerun_chr_aglina");
            Equal(80, rerun.HardPity, "rerun shared 80");
            Equal("ef:rerun", rerun.PityGroup, "rerun group separate from special");
            Equal(1, rerun.CurrentPity, "rerun counts only paid rerun pulls");
            Equal(true, rerun.CurrentPityIsLowerBound, "no paid six in rerun yet");
            var joint = summary.Pools.Single(p => p.PoolType == "joint_1_2_2");
            Equal(80, joint.HardPity, "joint independent 80");
            Equal("ef:joint:joint_1_2_2", joint.PityGroup, "joint isolated by pool");
            Equal(false, joint.PitySharedAcrossPools, "joint does not inherit");
            Equal(1, joint.CurrentPity, "joint own pull only");
            var beginner = summary.Pools.Single(p => p.PoolType == "beginner");
            Equal(40, beginner.HardPity, "beginner 40");
            Equal(false, beginner.PitySharedAcrossPools, "beginner independent");
            var standard = summary.Pools.Single(p => p.PoolType == "standard");
            Equal(80, standard.HardPity, "standard 80");
            Equal("ef:standard", standard.PityGroup, "standard own group");
            var weapon = summary.Pools.Single(p => p.PoolType == "weaponbox_1_7_1");
            Equal(0, weapon.HardPity, "weapon claim-count pity not modeled from single item records");
            Equal("", weapon.PityGroup, "weapon has no draw-count group");
        });

        run("R58 Wuwa verdict: only audited UP or verified standard permanent can be true/false; reverb standard off is false, other unknown", () =>
        {
            Equal(true, GachaOfficialVerdictCatalog.JudgeWuwa("1", "2026-12-21 20:00:00", "1108"), "audited UP in active window is not off-banner");
            Equal(false, GachaOfficialVerdictCatalog.JudgeWuwa("1", "2026-12-21 20:00:00", "1503"), "verified standard permanent outside UP list is off-banner");
            Equal(null, GachaOfficialVerdictCatalog.JudgeWuwa("1", "2026-12-21 20:00:00", "9999"), "unknown non-permanent identity is never falsely called off-banner");
            Equal(false, GachaOfficialVerdictCatalog.JudgeWuwa("12", "2026-12-21 20:00:00", "1503"), "reverb character pool: verified standard permanent is certainly off-banner");
            Equal(null, GachaOfficialVerdictCatalog.JudgeWuwa("12", "2026-12-21 20:00:00", "1304"), "reverb selected old limited target absent from record: unknown");
            Equal(null, GachaOfficialVerdictCatalog.JudgeWuwa("3", "2026-12-21 20:00:00", "1503"), "standard character pool has no event UP/off-banner");
            var rule = GachaGameCatalog.Get("wuwa")!;
            Equal(true, rule.Pools.Single(p => p.PoolType == "12").IsCharacterEvent, "reverb character pool routed to verdict path");
            Equal(false, rule.Pools.Single(p => p.PoolType == "3").IsCharacterEvent, "standard pool not routed to event UP verdict");
        });

        run("R58 Wuwa protocol/UI: query+body same fields, probes 1..20 optional, new-type/standard notes visible", () =>
        {
            var link = new GachaLinkInfo { GameKey = "wuwa", AuthKind = "wuwa", PlayerId = "100000005", ServerId = "7654321_abc", RecordId = "ABCDEFGHIJKLMNOPQRSTUVWX", ResourcesId = "5c13a63f85465e9fcc0f24d6efb15083", Lang = "zh-Hans" };
            var query = WuwaGachaProtocol.BuildQueryString(link, "14");
            foreach (var token in new[] { "playerId=100000005", "serverId=7654321_abc", "recordId=ABCDEFGHIJKLMNOPQRSTUVWX", "cardPoolId=5c13a63f85465e9fcc0f24d6efb15083", "cardPoolType=14", "languageCode=zh-Hans" })
                Check(query.Contains(token, StringComparison.Ordinal), "query string carries " + token);
            var body = JsonNode.Parse(WuwaGachaProtocol.BuildQueryJson(link, "14"))!.AsObject();
            Equal("100000005", body["playerId"]!.GetValue<string>(), "body playerId");
            Equal(14, body["cardPoolType"]!.GetValue<int>(), "body numeric pool type");
            Equal("ABCDEFGHIJKLMNOPQRSTUVWX", body["recordId"]!.GetValue<string>(), "body recordId");
            Equal(20, WuwaGachaProtocol.ProbePoolTypes.Length, "probe types 1..20");
            var client = Source("src/CheckinHub.Core/Services/GachaClient.cs");
            Has(client, "var requestUrl = url + \"?\" + WuwaGachaProtocol.BuildQueryString(link, target.PoolType, cfg);", "POST URL includes query string on first request");
            Has(client, "for (var probe = 14; probe <= 20; probe++)", "new pool types probed");
            Has(client, "if (!target.Known) break;", "optional probe never fails the whole sync");
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "新卡池仅展示记录，暂不判断 UP／歪。", "unknown new Wuwa pool is visibly reported as read but unmodeled");
            Has(gacha, "常驻池不判断 UP／歪。", "Wuwa standard pool explanation is concise");
            Has(gacha, "仅常驻五星可判为歪，其余暂不判断。", "Wuwa reverb/pool 1 off-banner scope explained");
        });

        run("R58 all-game detailed records: analyzer keeps low ranks, UI exposes all pulls paginated and Arknights five-star stars are gold", () =>
        {
            var gen = new GachaStoredData { GameKey = "genshin", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            void G(string id, string name, int rank, string type, string time) => gen.Records.Add(new GachaRecord { Id = id, PoolType = "301", Name = name, ItemType = type, Rank = rank, Time = time, ResourceId = "1000000" + id });
            G("1", "五星角色", 5, "角色", "2026-12-01 10:00:01");
            G("2", "四星角色", 4, "角色", "2026-12-01 10:00:02");
            G("3", "三星武器", 3, "武器", "2026-12-01 10:00:03");
            var gs = GachaAnalyzer.BuildSummary("genshin", gen);
            Equal(3, gs.Pools.Single().Records.Count, "Genshin pool records include 5/4/3 stars");
            Equal("五星角色,四星角色,三星武器", string.Join(",", gs.Pools.Single().Records.Select(r => r.Name)), "all Genshin pull records kept in chronological order");

            var wu = new GachaStoredData { GameKey = "wuwa", Uid = "100000005", UpdatedAt = DateTimeOffset.Now };
            void W(string id, string name, int rank, string type, string time) => wu.Records.Add(new GachaRecord { Id = id, PoolType = "1", Name = name, ItemType = type, Rank = rank, Time = time, ResourceId = "1" + id });
            W("1", "五星角色", 5, "角色", "2026-12-01 10:00:01");
            W("2", "四星武器", 4, "武器", "2026-12-01 10:00:02");
            W("3", "三星武器", 3, "武器", "2026-12-01 10:00:03");
            var ws = GachaAnalyzer.BuildSummary("wuwa", wu);
            Equal(3, ws.Pools.Single().Records.Count, "Wuwa pool records include 5/4/3 stars");
            Equal("五星角色,四星武器,三星武器", string.Join(",", ws.Pools.Single().Records.Select(r => r.Name)), "all Wuwa pull records kept in chronological order");

            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "if (pool.Records.Count > 0 && displaySettings.ShowFullRecords) AppendGachaAllRecords(outer, pool, gameKey, displaySettings);", "all six games wire the detailed record list with per-game settings");
            Has(gacha, "var ordered = allNewest.Where(record => displaySettings.IsRankVisible(record.Rank)).ToList();", "details filter newest-first records by selected ranks");
            Has(gacha, "全部抽卡记录 {ordered.Count} 条", "details header states all pulls");
            Has(gacha, "再显示 {Math.Min(GachaRecordPageSize, ordered.Count - visible.Count)} 条", "large histories are paged");
            Has(gacha, "private const int GachaRecordPageSize = 60;", "detail page size 60");
            Has(gacha, "gameKey == \"arknights\" && record.Rank >= 5", "Arknights six and five star rows highlighted");
            Has(gacha, "var rankTone = GachaRankTone(gameKey, record.Rank);", "detail stars use shared rank tone"); var rankUi = Source("src/CheckinHub.Android/MainActivity.GachaDisplay.cs"); Has(rankUi, "if (gameKey == \"arknights\" && rank >= 5) return Palette.Amber;", "Arknights five-star stars use gold Amber");
            Has(gacha, "GachaRankCopy(gameKey, record.Rank)", "rank label has real star count per game");
            HasNot(gacha, "官方顺序", "internal sequence removed from visible rows"); Has(gacha, "GachaDetailTime(record.Time)", "detail time uses clean minute precision");
            HasNot(gacha, "pool.Records.Where(r => r.Rank is 5 or 4", "no old filter dropping low ranks from details");
        });

        run("R58 home back navigation and labels: any page back to 首页, first home back toast, second within 2s exits", () =>
        {
            var main = Source("src/CheckinHub.Android/MainActivity.cs");
            Has(main, "private long _lastHomeBackAt;", "home back timestamp field");
            Has(main, "if (_page != AppPage.Overview)", "non-home page returns to home");
            Has(main, "_lastHomeBackAt = 0;\n            SelectPage(AppPage.Overview);", "non-home back selects overview and clears guard");
            Has(main, "if (now - _lastHomeBackAt is > 0 and <= 2000)", "second back within two seconds exits");
            Has(main, "ShowToast(\"再按一次返回键退出应用\");", "first home back shows exit reminder");
            Has(main, "base.OnBackPressed();", "second home back delegates to system exit");
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            Has(shell, "(AppPage.Overview, Resource.Drawable.ic_overview, \"首页\"),", "bottom tab renamed to home");
            Has(shell, "if (_page == AppPage.Overview) return \"首页\";", "page title renamed to home");
            Has(shell, "brand.ContentDescription = \"CheckinHub 首页\";", "brand description renamed");
            HasNot(shell, "\"总览\"", "no visible old overview label remains in shell");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            Has(pages, "compactHeader ? \"签到首页\" : \"首页\"", "home header renamed");
            HasNot(pages, "\"签到总览\"", "old compact header removed");
            var scope = Source("src/CheckinHub.Android/MainActivity.DisplayScope.cs");
            HasNot(scope, "总览只显示", "visible display-scope copy renamed to home");
        });
    }
}
