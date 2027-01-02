using System.Text.RegularExpressions;
using System.Text.Json;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v1.2 抽卡记录：分享链接、三态保底区间、UP 边界、官方图源、隐私与 UI 接线。全部离线。</summary>
internal static class Round9GachaTests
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

    private static GachaRecord R(string id, string pool, int rank, string name, string time)
        => new() { Id = id, PoolType = pool, Rank = rank, Name = name, Time = time, Uid = "100000001", ItemType = rank >= 4 ? "角色" : "武器" };

    private static GachaStoredData Data(string game, params GachaRecord[] records)
        => new() { GameKey = game, Uid = "100000001", UpdatedAt = new DateTimeOffset(2026, 12, 26, 15, 0, 0, TimeSpan.FromHours(8)), Records = records.ToList() };

    private static string SourceRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) root = Directory.GetParent(root)?.FullName ?? string.Empty;
        return root;
    }

    public static void Run(Action<string, Action> run)
    {
        run("R15 link: only accepts matching game_biz + authkey; never treats arbitrary pasted bytes as URL host", () =>
        {
            var input = "分享记录 https://public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog?authkey=" + Uri.EscapeDataString("abc+def/==") + "&game_biz=hkrpg_cn&region=prod_gf_cn&authkey_ver=1&lang=zh-cn&gacha_type=12&page=99&end_id=junk 来试试";
            Check(GachaShareLink.TryParse("hsr", input, out var link, out var err), "HSR share text accepted: " + err);
            Equal("hsr", link.GameKey, "game from biz");
            Equal("abc+def/==", link.AuthKey, "authkey percent-decoded once in memory");
            var rebuilt = string.Join("&", link.Query.Select(kv => kv.Key + "=" + kv.Value));
            Check(rebuilt.Contains("authkey=" + Uri.EscapeDataString("abc+def/==")), "authkey must be re-encoded when sent");
            Check(!rebuilt.Contains("gacha_type=") && !rebuilt.Contains("page=") && !rebuilt.Contains("end_id="), "caller pagination/type cannot override client enumeration");
            Check(!GachaShareLink.TryParse("hsr", input.Replace("hkrpg_cn", "hk4e_cn"), out _, out var mismatch) || mismatch.Contains("原神"), "mismatched game_biz rejected with owning game");
            Check(!GachaShareLink.TryParse("genshin", "https://example.com/getGachaLog?page=1", out _, out _), "no authkey rejected");
            Check(!GachaShareLink.TryParse("not-a-game", "authkey=abc", out _, out _), "unknown game rejected");
            Check(!GachaShareLink.TryParse("genshin", "", out _, out _), "empty input rejected");
        });

        run("R15 link: Wuwa record_id/player_id parser stays scoped to known structure and default server", () =>
        {
            var text = "https://example.invalid/share?record_id=0123456789abcdef0123456789abcdef&player_id=123456789&svr_id=abcdef0123456789abcdef0123456789";
            Check(GachaShareLink.TryParse("wuwa", text, out var link, out var err), "wuwa link parsed: " + err);
            Equal("0123456789abcdef0123456789abcdef", link.RecordId, "record id");
            Equal("123456789", link.PlayerId, "player id");
            Check(!GachaShareLink.TryParse("wuwa", "player_id=123456789", out _, out _), "record_id required");
            var fallback = "record_id=0123456789abcdef0123456789abcdef player_id=123456789";
            Check(GachaShareLink.TryParse("wuwa", fallback, out var link2, out _), "plain share text allowed");
            Equal("76402e5b20be2c39f095a152090afddc", link2.ServerId, "documented default server id");
        });

        run("R15 catalog: hard pity and special-pool boundaries stay explicit", () =>
        {
            Equal(90, GachaGameCatalog.HardPity("genshin", "301"), "Genshin character");
            Equal(80, GachaGameCatalog.HardPity("genshin", "302"), "Genshin weapon");
            Equal("301", GachaGameCatalog.NormalizePoolType("genshin", "400"), "second character event maps to character rule");
            Equal(90, GachaGameCatalog.HardPity("hsr", "11"), "HSR character");
            Equal(80, GachaGameCatalog.HardPity("hsr", "12"), "HSR light cone");
            Equal(50, GachaGameCatalog.HardPity("hsr", "2"), "HSR novice");
            Equal(90, GachaGameCatalog.HardPity("zzz", "2001"), "ZZZ exclusive");
            Equal(80, GachaGameCatalog.HardPity("zzz", "3001"), "ZZZ W-engine");
            Equal(0, GachaGameCatalog.HardPity("genshin", "999"), "unknown pool not guessed");
            Equal("未收录卡池", GachaGameCatalog.PoolLabel("genshin", "999"), "unknown pool uses clean fallback label without raw internal id");
            Equal("音擎", BannerCatalog.TypeLabel(BannerPoolType.WEngine), "ZZZ W-engine explicit label");
            Equal("2001", GachaGameCatalog.NormalizePoolType("zzz", "2"), "ZZZ legacy exclusive alias maps to official id");
            Equal("12001", GachaGameCatalog.NormalizePoolType("zzz", "102"), "ZZZ legacy exclusive rerun alias maps to official id");
            Equal("13001", GachaGameCatalog.NormalizePoolType("zzz", "103"), "ZZZ legacy w-engine rerun alias maps to official id");
            Equal("1001", GachaGameCatalog.NormalizePoolType("zzz", "1"), "ZZZ legacy standard alias maps to official id");
            Equal(90, GachaGameCatalog.HardPity("zzz", GachaGameCatalog.NormalizePoolType("zzz", "102")), "rerun character phase gets S pity");
            // 之前版本可能把短别名原样保存；纯离线重算也要归一并得到相同统计，不需重新抓取。
            var legacySaved = Data("zzz", R("1", "102", 4, "猫又", "2026-12-01 10:00:00"), R("2", "102", 2, "B级", "2026-12-01 10:01:00"));
            var normalizedStats = GachaAnalyzer.BuildSummary("zzz", legacySaved).Pools.Single();
            Equal("12001", normalizedStats.PoolType, "saved alias analyzed as canonical pool");
        });

        run("R15 analyzer: first visible gold is censored, later intervals exact; average and UP rate use only verified data", () =>
        {
            var recs = new[]
            {
                R("1", "301", 4, "四星甲", "2026-12-01 10:00:00"),
                R("2", "301", 3, "三星", "2026-12-01 10:01:00"),
                R("3", "301", 3, "三星", "2026-12-01 10:02:00"),
                R("4", "301", 5, "迪卢克", "2026-12-01 10:03:00"),
                R("5", "301", 3, "三星", "2026-12-01 10:04:00"),
                R("6", "301", 4, "四星乙", "2026-12-01 10:05:00"),
                R("7", "301", 3, "三星", "2026-12-01 10:06:00"),
                R("8", "301", 5, "新限定甲", "2026-12-01 10:07:00"),
                R("9", "301", 3, "三星", "2026-12-01 10:08:00"),
                R("10", "301", 3, "三星", "2026-12-01 10:09:00"),
                R("11", "301", 3, "三星", "2026-12-01 10:10:00"),
                R("12", "301", 3, "三星", "2026-12-01 10:11:00"),
            };
            var s = GachaAnalyzer.BuildSummary("genshin", Data("genshin", recs));
            Equal(12, s.TotalPulls, "total");
            Equal(2, s.TopCount, "gold count");
            Equal(2, s.FourCount, "four count excludes gold");
            Equal(16.67, s.TopRate, "gold rate");
            Equal(1, s.CompleteIntervals, "one exact interval from second visible gold");
            Equal(4.0, s.AverageTop, "average exact interval is 4, not total/gold 6 or censored 4+4");
            Equal(0, s.UpCount, "non-standard name alone never fabricates official UP");
            Equal(2, s.OffBannerCount, "both hits fall inside audited official windows and are not featured");
            Equal(0, s.VerdictUnknownCount, "official time window resolves both hits");
            var p = s.Pools.Single();
            Equal(4, p.CurrentPity, "pity since latest gold");
            Check(!p.CurrentPityIsLowerBound, "a visible gold anchors current pity");
            Equal(4, p.CurrentFourPity, "four or above pity independent");
            Equal(10, p.FourHardPity, "four star hard ceiling");
            Equal(0.0, p.UpWinRate, "UP rate 0 of 2 from official roster");
            var latest = p.FiveStars[0];
            Equal("新限定甲", latest.Name, "newest gold first");
            Check(latest.IntervalComplete, "second gold interval anchored by first visible gold");
            Equal(4, latest.Pity, "exact 4 pulls after first gold");
            Equal(false, latest.IsFeatured, "name not featured in its official time window");
            var oldest = p.FiveStars[1];
            Check(!oldest.IntervalComplete, "first visible gold may be right-censored");
            Equal(4, oldest.Pity, "visible count before first gold still shown as observed");
            Equal(false, oldest.IsFeatured, "name not featured in audited official window");
            Equal("迪卢克", s.RecentFiveStars[^1].Name, "global recency lists oldest of two last");
            Equal(0, p.VerdictUnknownCount, "both hits resolved by official roster");
        });

        run("R15 analyzer: no gold never masquerades as zero pity; single gold has no average; weapon/non-character pools have no 50:50 verdict", () =>
        {
            var noGold = GachaAnalyzer.BuildSummary("genshin", Data("genshin", R("1", "301", 3, "三星", "2026-12-01 10:00:00"), R("2", "301", 3, "三星", "2026-12-01 10:01:00"))).Pools.Single();
            Check(noGold.CurrentPityIsLowerBound, "only visible history, lower bound");
            Equal(2, noGold.CurrentPity, "recorded pulls kept as lower bound");
            Check(!noGold.AverageTop.HasValue && !noGold.UpWinRate.HasValue, "no fake averages/rates");
            var oneGold = GachaAnalyzer.BuildSummary("genshin", Data("genshin", R("1", "301", 3, "三星", "2026-12-01 10:00:00"), R("2", "301", 5, "迪卢克", "2026-12-01 10:01:00"))).Pools.Single();
            Check(!oneGold.AverageTop.HasValue, "only censored first interval => average unavailable");
            Equal(1, oneGold.OffBannerCount, "Diluc is off-banner in audited time window");
            Equal(0.0, oneGold.UpWinRate, "0 of 1 featured");
            var weapon = GachaAnalyzer.BuildSummary("genshin", Data("genshin", R("1", "302", 5, "天空之翼", "2026-12-01 10:00:00"), R("2", "302", 5, "某限定武器", "2026-12-01 10:01:00"))).Pools.Single();
            Check(weapon.FiveStars.All(x => !x.IsFeatured.HasValue), "weapon banner must not be ranked as 50:50");
            Equal(0, weapon.UpCount + weapon.OffBannerCount, "no UP/off counts outside role event");
        });

        run("R15 analyzer: HSR standard list and ZZZ S/A ranks use their own top rank", () =>
        {
            var hsr = GachaAnalyzer.BuildSummary("hsr", Data("hsr", R("1", "11", 5, "姬子", "2026-12-01 10:00:00"), R("2", "11", 5, "白露", "2026-12-01 10:01:00"), R("3", "11", 5, "限定甲", "2026-12-01 10:02:00"))).Pools.Single();
            Equal(3, hsr.OffBannerCount, "three hits outside audited featured lists are off-banner");
            Equal(0, hsr.UpCount, "none featured in audited windows");
            Equal(0.0, hsr.UpWinRate, "0 of 3 featured");
            Equal(1.0, hsr.AverageTop, "exact intervals each one pull");
            var zzz = GachaAnalyzer.BuildSummary("zzz", Data("zzz", R("1", "2001", 3, "A级", "2026-12-01 10:00:00"), R("2", "2001", 3, "A级", "2026-12-01 10:01:00"), R("3", "2001", 4, "猫又", "2026-12-01 10:02:00"), R("4", "2001", 2, "B级", "2026-12-01 10:03:00"), R("5", "2001", 2, "B级", "2026-12-01 10:04:00"), R("6", "2001", 2, "B级", "2026-12-01 10:05:00")));
            var z = zzz.Pools.Single();
            Equal(4, zzz.TopRank, "S rank =4 in ZZZ raw records");
            Equal(1, z.TopCount, "rank4 is top not four-star");
            Equal(2, z.FourCount, "only A=3 counts as four-star tier, B and S excluded");
            Equal(3, z.CurrentPity, "S pity after latest top");
            Equal(3, z.CurrentFourPity, "A-or-above pity after latest A/top");
            Equal(1, z.OffBannerCount, "猫又 outside official featured in window");
            Equal(0, z.VerdictUnknownCount, "ZZZ hit resolved by official roster");
            Equal(3, z.FiveStars.Single().Pity, "visible count before first S includes two earlier A and S itself");
            Check(!z.FiveStars.Single().IntervalComplete, "first visible S is not treated as complete pity interval");
        });

        run("R15 analyzer: natural months come from record time only and are newest first", () =>
        {
            var s = GachaAnalyzer.BuildSummary("genshin", Data("genshin", R("1", "301", 5, "甲", "2026-11-30 23:59:59"), R("2", "301", 3, "三星", "2026-12-01 00:00:00"), R("3", "301", 5, "乙", "2026-12-02 08:00:00"), R("4", "301", 3, "坏时间不计月", "not-a-time")));
            Equal(2, s.Months.Count, "only valid months listed");
            Equal("2026-12", s.Months[0].YearMonth, "newest month first");
            Equal(2, s.Months[0].Total, "December total");
            Equal(1, s.Months[0].TopCount, "December gold");
            Equal("2026-11", s.Months[1].YearMonth, "previous month remains separate");
            Equal(4, s.TotalPulls, "unparseable timestamp still counts in overall total, never invented into month");
        });

        run("R15 store: record round trip keeps Completeness, no authkey/link fields exist in saved schema", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "checkinhub-gacha-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new GachaRecordStore(dir);
                var data = Data("genshin", R("1234567890123456789", "301", 5, "甲", "2026-12-01 10:00:00"));
                data.Complete = true;
                store.Save(data);
                var back = store.Load("genshin", data.Uid);
                Check(back != null, "stored record loads");
                Equal(1, back!.Records.Count, "record count round trip");
                Equal("1234567890123456789", back.Records[0].Id, "snowflake ID kept as string");
                Check(back.Complete, "Complete checkpoint persisted");
                var raw = File.ReadAllText(Directory.GetFiles(dir).Single());
                Check(!raw.Contains("authkey", StringComparison.OrdinalIgnoreCase) && !raw.Contains("record_id", StringComparison.OrdinalIgnoreCase), "files hold records only, never sharing credentials");
                Check(!Regex.IsMatch(raw, "https?://"), "no source URL persisted");
                store.Save(Data("../escape", R("1", "301", 3, "三星", "2026-12-01 10:00:00")));
                Check(Directory.GetFiles(dir).All(f => Path.GetDirectoryName(f) == dir), "sanitized game/UID file names cannot escape store directory");
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        run("R15 artwork: HSR merged calendar title splits into independent official named pools with matching art; unmatched titles stay intact", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var wiki = System.Text.Json.Nodes.JsonNode.Parse("""
              {"list":[
                {"title":"深海勿扰","start_time":"2026-12-23 10:00:00","end_time":"2027-02-01 03:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/sr-wiki/a.png"}]},
                {"title":"芳华绝耀","start_time":"2026-12-23 10:00:00","end_time":"2027-02-01 03:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/sr-wiki/b.png"}]},
                {"title":"过期池","start_time":"2026-11-01 10:00:00","end_time":"2026-12-01 10:00:00","pool":[{"icon":"https://act-upload.mihoyo.com/sr-wiki/old.png"}]},
                {"title":"坏域池","start_time":"2026-12-23 10:00:00","end_time":"2027-02-01 03:59:00","pool":[{"icon":"https://evil.invalid/c.png"}]}
              ]}
              """);
            // 日历返回合并标题 A/B，但官方 wiki 证明它们是两张独立跃迁：拆开，各自使用匹配的官方图。
            var combined = new List<ProgressStat>
            {
                new() { Label = "深海勿扰/芳华绝耀", Section = ProgressSection.Banner, BannerType = BannerPoolType.Character,
                        Period = "角色卡池", Kind = ProgressKind.Status, StartTimestamp = now - 10, EndTimestamp = now + 100,
                        IconUrl = "https://act-webstatic.mihoyo.com/hsr/char-large.png" },
                new() { Label = "角色活动跃迁·同名活动", Section = ProgressSection.Activity, IconUrl = "" },
            };
            OfficialBannerArtwork.Apply("hsr", wiki["list"], combined, now);
            Equal(3, combined.Count, "one merged card becomes two independent cards, activity untouched, no extra wiki copies");
            Equal("深海勿扰", combined[0].Label, "first concurrent pool keeps its own official title");
            Equal("https://act-upload.mihoyo.com/sr-wiki/a.png", combined[0].IconUrl, "first pool gets its matching official artwork");
            Equal("芳华绝耀", combined[1].Label, "second concurrent pool is named separately");
            Equal("https://act-upload.mihoyo.com/sr-wiki/b.png", combined[1].IconUrl, "second pool gets its own official artwork, never the combined image");
            Check(combined.All(e => !e.Label.Contains('/')), "no merged slash title remains");
            Equal("角色活动跃迁·同名活动", combined[2].Label, "unrelated activity remains last");
            Check(combined.Take(2).All(e => e.Period == "角色卡池" && e.Kind == ProgressKind.Status && e.Section == ProgressSection.Banner && e.BannerType == BannerPoolType.Character), "banner semantics survive splitting");
            Equal(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds(), combined[0].StartTimestamp, "each split pool gets the official wiki start");
            Equal(new DateTimeOffset(2027, 2, 1, 3, 59, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds(), combined[0].EndTimestamp, "each split pool gets the official wiki end");
            OfficialBannerArtwork.Apply("hsr", wiki["list"], combined, now);
            Equal(3, combined.Count, "already split independent pools are idempotent on refresh");
            Equal("芳华绝耀", combined[1].Label, "idempotent refresh does not append another pool");

            // 官方 wiki 只能证明其中一个名字时，不能拆出另一个没有核实官方图的池，保留日历原条目。
            var partialWiki = System.Text.Json.Nodes.JsonNode.Parse("""
              {"list":[{"title":"深海勿扰","start_time":"2026-12-23 10:00:00","end_time":"2027-02-01 03:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/sr-wiki/a.png"}]}]}
              """);
            var partial = new List<ProgressStat>
            {
                new() { Label = "深海勿扰／芳华绝耀", Section = ProgressSection.Banner, BannerType = BannerPoolType.Character, IconUrl = "https://act-webstatic.mihoyo.com/hsr/char-large.png" },
            };
            OfficialBannerArtwork.Apply("hsr", partialWiki["list"], partial, now);
            Equal(1, partial.Count, "missing official metadata never produces a guessed or artless split card");
            Equal("深海勿扰／芳华绝耀", partial[0].Label, "full-width slash unmatched group stays as official calendar reported it");
            Equal("https://act-webstatic.mihoyo.com/hsr/char-large.png", partial[0].IconUrl, "calendar art is not overwritten when group cannot be split");

            // 只有光锥同名时不会把角色图串到光锥；已有日历角色池时也不新增 wiki 条目。
            var mixed = new List<ProgressStat>
            {
                new() { Label = "深海勿扰", Section = ProgressSection.Banner, BannerType = BannerPoolType.LightCone, StartTimestamp = now - 10, EndTimestamp = now + 100 },
                new() { Label = "其它角色池", Section = ProgressSection.Banner, BannerType = BannerPoolType.Character, StartTimestamp = now - 10, EndTimestamp = now + 100, IconUrl = "https://act-webstatic.mihoyo.com/hsr/other.png" },
            };
            OfficialBannerArtwork.Apply("hsr", wiki["list"], mixed, now);
            Equal(2, mixed.Count, "calendar has character banner -> wiki only helps existing exact entries, never inserts extra cards");
            Check(string.IsNullOrEmpty(mixed[0].IconUrl), "same title on light-cone card is never painted with character art");
            Equal("https://act-webstatic.mihoyo.com/hsr/other.png", mixed[1].IconUrl, "existing official art untouched");

            // 日历接口失败/为空时才允许以 wiki 当期角色池兜底；过滤过期、非官方图片域并保持幂等。
            var fallback = new List<ProgressStat>();
            OfficialBannerArtwork.Apply("hsr", wiki["list"], fallback, now);
            Equal(2, fallback.Count, "empty calendar fallback adds two active valid character pools");
            var added = fallback.Single(e => e.Label == "芳华绝耀");
            Equal(ProgressSection.Banner, added.Section, "missing active role pool added as banner");
            Equal(BannerPoolType.Character, added.BannerType, "wiki gacha_pool character type explicit");
            Equal("https://act-upload.mihoyo.com/sr-wiki/b.png", added.IconUrl, "official artwork kept");
            Equal(new DateTimeOffset(2026, 12, 23, 10, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds(), added.StartTimestamp, "wiki time parsed as Beijing fixed offset");
            Check(fallback.All(e => e.Label != "过期池"), "expired wiki pool not added");
            Check(fallback.All(e => e.Label != "坏域池"), "non-official image host rejected, no artless active pool added");
            OfficialBannerArtwork.Apply("hsr", wiki["list"], fallback, now);
            Equal(2, fallback.Count, "second enrichment is idempotent");
        });

        run("R15 artwork: HSR existing character card gets missing icon; ZZZ adds explicit people/music pools with real art and W-Engine type", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var hsrWiki = System.Text.Json.Nodes.JsonNode.Parse("""
              {"list":[{"title":"角色池甲","start_time":"2026-12-23 10:00:00","end_time":"2027-02-01 03:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/sr-wiki/a.png"}]}]}
              """);
            var hsrEvents = new List<ProgressStat> { new() { Label = "角色池甲", Section = ProgressSection.Banner, BannerType = BannerPoolType.Character } };
            OfficialBannerArtwork.Apply("hsr", hsrWiki["list"], hsrEvents, now);
            Equal("https://act-upload.mihoyo.com/sr-wiki/a.png", hsrEvents[0].IconUrl, "existing card gets official art");
            var zzz = System.Text.Json.Nodes.JsonNode.Parse("""
              {"list":[
                {"title":"「燃夜为昼」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap-obc-indep/a.png","ext":"{\"type\":\"people\",\"level\":\"s\"}"}]},
                {"title":"「蜃炎梦火」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap-obc-indep/b.png","ext":"{\"type\":\"music\",\"level\":\"s\"}"}]},
                {"title":"「已结束」","start_time":"2026-10-01 10:00:00","end_time":"2026-11-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap-obc-indep/c.png","ext":"{\"type\":\"people\"}"}]},
                {"title":"「未知类型」","start_time":"2026-12-02 10:00:00","end_time":"2027-01-12 14:59:00","pool":[{"icon":"https://act-upload.mihoyo.com/nap-obc-indep/d.png","ext":"{\"type\":\"unknown\"}"}]}
              ]}
              """);
            var ev = new List<ProgressStat>();
            OfficialBannerArtwork.Apply("zzz", zzz["list"], ev, now);
            Equal(2, ev.Count, "only active people/music entries added");
            var people = ev.Single(e => e.Label == "燃夜为昼");
            Equal(ProgressSection.Banner, people.Section, "ZZZ gacha becomes banner not activity");
            Equal(BannerPoolType.Character, people.BannerType, "people explicit Character");
            Equal("角色频段", people.Period, "role frequency label");
            Check(people.IconUrl.EndsWith("/a.png", StringComparison.Ordinal), "role official illustration stored");
            var wengine = ev.Single(e => e.Label == "蜃炎梦火");
            Equal(BannerPoolType.WEngine, wengine.BannerType, "music explicit WEngine, never guessed from title");
            Equal("音擎频段", wengine.Period, "W-engine frequency label");
            OfficialBannerArtwork.Apply("zzz", zzz["list"], ev, now);
            Equal(2, ev.Count, "ZZZ no duplicates on repeated refresh");
        });

        run("R15 artwork: Genshin official calendar arrays add role/weapon/chronicled banners with real nested UP art, no name guessing", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var data = System.Text.Json.Nodes.JsonNode.Parse("""
              {
                "avatar_card_pool_list":[
                  {"pool_name":"角色活动甲","pool_type":1,"start_timestamp":1798243100,"end_timestamp":1798243700,"avatars":[{"icon":"https://act-webstatic.mihoyo.com/gi/char.png","name":"甲","rarity":5}]},
                  {"pool_name":"已结束角色池","pool_type":1,"start_timestamp":1798242700,"end_timestamp":1798243199,"avatars":[{"icon":"https://act-webstatic.mihoyo.com/gi/old.png"}]},
                  {"pool_name":"未来角色池","pool_type":1,"start_timestamp":1798243300,"end_timestamp":1798243500,"avatars":[{"icon":"https://act-webstatic.mihoyo.com/gi/future.png"}]}
                ],
                "weapon_card_pool_list":[{"pool_name":"武器活动乙","start_timestamp":1798243190,"end_timestamp":1798243250,"weapon":[{"icon":"https://act-webstatic.mihoyo.com/gi/weapon.png","name":"乙","rarity":5}]}],
                "mixed_card_pool_list":[{"pool_name":"集录丙","start_timestamp":1798243190,"end_timestamp":1798243250,"weapon":[{"icon":"https://act-webstatic.mihoyo.com/gi/chron.png"}]}]
              }
              """);
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyGenshinCardPools(data, events, now);
            Equal(4, events.Count, "only non-expired explicit pools added (one expired dropped)");
            Check(events.All(e => e.Section == ProgressSection.Banner && e.Kind == ProgressKind.Status), "official pool arrays are explicit banners, not ordinary activities");
            var role = events.Single(e => e.Label == "角色活动甲");
            Equal(BannerPoolType.Character, role.BannerType, "role array type explicit");
            Equal("角色卡池", role.Period, "role period");
            Equal("https://act-webstatic.mihoyo.com/gi/char.png", role.IconUrl, "role official UP artwork from avatars[].icon");
            Equal("开放中", role.Detail, "currently open");
            var weapon = events.Single(e => e.Label == "武器活动乙");
            Equal(BannerPoolType.Weapon, weapon.BannerType, "weapon array type explicit");
            Equal("武器卡池", weapon.Period, "weapon period");
            Equal("https://act-webstatic.mihoyo.com/gi/weapon.png", weapon.IconUrl, "weapon official artwork from weapon[].icon");
            var mixed = events.Single(e => e.Label == "集录丙");
            Equal(BannerPoolType.Chronicled, mixed.BannerType, "mixed array is Chronicled, never guessed from title");
            Equal("集录卡池", mixed.Period, "chronicled period");
            Equal("集录", BannerCatalog.TypeLabel(mixed.BannerType), "distinct type label");
            Equal(BannerPoolType.Character, events.Single(e => e.Label == "未来角色池").BannerType, "future explicit role pool kept as banner");
            Equal("即将开始", events.Single(e => e.Label == "未来角色池").Detail, "future pool marked upcoming");
            Check(events.All(e => e.Label != "已结束角色池"), "expired pool dropped");
        });

        run("R15 artwork: HSR calendar nested avatar/equip official fields supply character and light-cone art before any wiki fallback", () =>
        {
            var now = new DateTimeOffset(2026, 12, 26, 8, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeSeconds();
            var data = System.Text.Json.Nodes.JsonNode.Parse("""
              {"act_list":[],"challenge_list":[],
               "avatar_card_pool_list":[{"name":"角色活动甲","time_info":{"start_ts":1798243190,"end_ts":1798243700},"avatar_list":[{"item_avatar_icon_path":"https://act-webstatic.mihoyo.com/hsr/char-large.png","icon_url":"https://act-webstatic.mihoyo.com/hsr/char-small.png"}]}],
               "equip_card_pool_list":[{"name":"光锥活动乙","time_info":{"start_ts":1798243190,"end_ts":1798243700},"equip_list":[{"item_url":"https://act-webstatic.mihoyo.com/hsr/cone.png","item_name":"乙"}]}]}
              """);
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyStarRailEvents(data, events, now);
            Equal(2, events.Count, "both explicit HSR arrays still parse");
            var role = events.Single(e => e.Label == "角色活动甲");
            Equal("https://act-webstatic.mihoyo.com/hsr/char-large.png", role.IconUrl, "large official avatar art preferred over tiny icon");
            var cone = events.Single(e => e.Label == "光锥活动乙");
            Equal("https://act-webstatic.mihoyo.com/hsr/cone.png", cone.IconUrl, "official light-cone art from equip_list item_url");
        });
        run("R15 wiring: gacha page is reachable, uses official endpoints/pacing, keeps secrets in memory only, source assertions cover actual large art", () =>
        {
            var root = SourceRoot();
            var shell = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Shell.cs"));
            var pages = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Pages.cs"));
            var main = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.cs"));
            var gacha = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Gacha.cs"));
            var client = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Services", "GachaClient.cs"));
            var hsrProtocol = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Services", "HsrGachaProtocol.cs"));
            var service = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Services", "GachaService.cs"));
            var info = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Info.cs"));
            var bannerUi = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Banners.cs"));
            var artView = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Ui", "ActivityIconView.cs"));
            var adapter = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Adapters", "MiHoYoAdapter.cs"));
            Check(main.Contains("Gacha,", StringComparison.Ordinal) && shell.Contains("BuildNavItem(AppPage.Gacha, SideNavVariant.Sidebar)", StringComparison.Ordinal) && shell.Contains("BuildNavItem(AppPage.Gacha, SideNavVariant.Rail)", StringComparison.Ordinal) && shell.Contains("BuildNavItem(AppPage.Gacha, SideNavVariant.Drawer)", StringComparison.Ordinal), "gacha page reachable in all shell layouts");
            Contains(pages, "case AppPage.Gacha:", "page switch wired");
            Contains(pages, "if (_page == AppPage.Gacha)", "pull refresh does not launch sign-in checks");
            Check(gacha.Contains("new GachaService(new GachaRecordStore", StringComparison.Ordinal) || shell.Contains("new GachaService(new GachaRecordStore", StringComparison.Ordinal), "store under private data directory only");
            Check(!gacha.Contains("PutString", StringComparison.Ordinal) && !Regex.IsMatch(service + client, "AuthKey.*(Save|Serialize)|(Save|Serialize).*AuthKey"), "sharing credentials never persisted/serialized");
            Contains(client, "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog", "official Genshin record endpoint");
            Contains(hsrProtocol, "https://public-operation-hkrpg.mihoyo.com", "official HSR record host");
            Contains(hsrProtocol, "/common/hkrpg_gacha_record/api/getGachaLog", "official HSR normal record endpoint");
            Contains(hsrProtocol, "/common/hkrpg_gacha_record/api/getLdGachaLog", "official HSR collaboration record endpoint");
            Contains(client, "https://public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog", "official ZZZ record endpoint");
            Contains(client, "await Task.Delay(_policy.PageSpacingMs, ct)", "configurable page pacing exists");
            Contains(client, "gacha_type={Uri.EscapeDataString(pool.PoolType)}&page={page}&size={PageSize}", "caller enumerates verified pool codes itself");
            Contains(service, "existingLatest?.Complete == true", "partial past sync cannot hide older gaps");
            Contains(service, "stored.Complete = outcome.State == GachaFetchState.Ok;", "completion only after clean full pass");
            Contains(client, "if (firstError.Length > 0)", "partial pool failure reported, not all-green");
            Contains(info, "new ActivityIconView(this, iconUrl, 56, localIconRes)", "activity list icons actually 56dp now");
            Contains(info, "new LinearLayout.LayoutParams(UiKit.Dp(56), UiKit.Dp(56))", "activity icon actual layout container also 56dp");
            Contains(artView, "private const int DecodeTargetPx = 384;", "large artwork decoded above old 128px cap");
            Contains(bannerUi, "new ActivityIconView(this, iconUrl, 96, localIcon) { FillBounds = true }", "banner card reserves a compact 96dp header art so the adjacent official title has breathing room");
            Contains(bannerUi, "GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 64", "banner fallback holds same layout with large game mark");
            Check(!bannerUi.Contains("22, localIcon", StringComparison.Ordinal), "old 22dp banner thumbnail removed");
            Contains(adapter, "EnrichOfficialBannerArtworkAsync(\"hsr\", events", "HSR calendar enriches official art");
            Contains(adapter, "EnrichOfficialBannerArtworkAsync(\"zzz\", events", "ZZZ calendar enriches official art");
            Contains(adapter, "https://act-api-takumi.mihoyo.com/common/blackboard/{appSn}/v1/gacha_pool?app_sn={appSn}", "only official mihoyo wiki used for art");
        });
    }
}