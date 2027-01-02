using System.Text;
using System.Text.Json;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>v3.6.05：官方星级分组的口径、稳定顺序、旧缓存边界，以及截止时间/剩余时长独立成行。</summary>
internal static class Round32BannerRarityAndTimingTests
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
    private static string Labels(IEnumerable<FeaturedNameGroup> groups)
        => string.Join("|", groups.Select(g => BannerCatalog.FeaturedGroupLabel(g.Rarity, g.ItemType) + ":" + string.Join(",", g.Names)));

    public static void Run(Action<string, Action> run)
    {
        run("R42 roster groups: official 5-star and 4-star names are separated, ordered, deduplicated and typed", () =>
        {
            var charGroups = BannerCatalog.BuildFeaturedNameGroups(new[]
            {
                ("娜塔莎", 4, BannerPoolType.Character), ("艾莲", 5, BannerPoolType.Character),
                ("佩拉", 4, BannerPoolType.Character), ("艾莲", 5, BannerPoolType.Character),
                ("寒鸦", 4, BannerPoolType.Character), ("娜塔莎", 4, BannerPoolType.Character), (" ", 5, BannerPoolType.Character),
            });
            Equal("五星角色:艾莲|四星角色:娜塔莎,佩拉,寒鸦", Labels(charGroups), "single 5-star line and separate 4-star line in official order");
            Equal(2, charGroups.Count, "two distinct rarity rows");

            var coneGroups = BannerCatalog.BuildFeaturedNameGroups(new[]
            {
                ("雨天请勿排班", 5, BannerPoolType.LightCone), ("别让世界静下来", 4, BannerPoolType.LightCone),
                ("闪亮如她", 5, BannerPoolType.LightCone), ("决心如汗珠般闪耀", 4, BannerPoolType.LightCone),
            });
            Equal("五星光锥:雨天请勿排班,闪亮如她|四星光锥:别让世界静下来,决心如汗珠般闪耀", Labels(coneGroups), "light cones are labeled as light cones, not characters or weapons");

            var mixed = BannerCatalog.BuildFeaturedNameGroups(new[]
            {
                ("武器陪跑丁", 4, BannerPoolType.Weapon), ("角色陪跑乙", 4, BannerPoolType.Character),
                ("武器主力丙", 5, BannerPoolType.Weapon), ("角色主力甲", 5, BannerPoolType.Character),
            });
            Equal("五星角色:角色主力甲|五星武器:武器主力丙|四星角色:角色陪跑乙|四星武器:武器陪跑丁", Labels(mixed), "chronicled mixed pool keeps independent official item types and rarity");
            Equal("四星音擎:测试音擎", Labels(BannerCatalog.BuildFeaturedNameGroups(new[] { ("测试音擎", 4, BannerPoolType.WEngine) })), "W-engine label");
            Equal("三星武器:测试低星", Labels(BannerCatalog.BuildFeaturedNameGroups(new[] { ("测试低星", 3, BannerPoolType.Weapon) })), "other numeric official rarity never mislabeled as four-star");
        });

        run("R42 roster groups: missing, conflicting or unknown official rarity fails closed and never guesses", () =>
        {
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(new[] { ("艾莲", 5, BannerPoolType.Character), ("缺星级", 0, BannerPoolType.Character) }).Count, "one missing rarity suppresses all labels");
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(new[] { ("同名", 5, BannerPoolType.Character), ("同名", 4, BannerPoolType.Character) }).Count, "conflicting official rarity for same name is rejected");
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(new[] { ("类型不明", 5, BannerPoolType.Unspecified) }).Count, "unknown item type rejected");
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(new[] { ("错误集录类型", 5, BannerPoolType.Chronicled) }).Count, "chronicled is a pool type, not an item group type");
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(new[] { ("离谱星级", 6, BannerPoolType.Character) }).Count, "out-of-range rarity rejected");
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(null).Count, "no roster stays empty");
            Equal(0, BannerCatalog.BuildFeaturedNameGroups(new[] { (" ", 5, BannerPoolType.Character) }).Count, "whitespace-only names stay empty");
            Equal(1, BannerCatalog.BuildFeaturedNameGroups(new[] { ("艾莲", 5, BannerPoolType.Character), (" ", 0, BannerPoolType.Unspecified) }).Count, "empty placeholders do not invalidate real official entries");
        });

        run("R42 cached progress: grouped roster participates in JSON round-trip and refresh signature", () =>
        {
            var stat = new ProgressStat
            {
                Label = "深海勿扰", BannerType = BannerPoolType.Character,
                FeaturedNames = new List<string> { "艾莲", "娜塔莎", "佩拉", "寒鸦" },
                FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(new[]
                {
                    ("艾莲", 5, BannerPoolType.Character), ("娜塔莎", 4, BannerPoolType.Character),
                    ("佩拉", 4, BannerPoolType.Character), ("寒鸦", 4, BannerPoolType.Character),
                }),
            };
            var json = JsonSerializer.Serialize(stat);
            Has(json, "\"FeaturedNameGroups\"", "grouped roster serialized into content cache");
            Has(json, "\"Rarity\":5", "official numerical rarity serialized");
            var restored = JsonSerializer.Deserialize<ProgressStat>(json)!;
            Equal("五星角色:艾莲|四星角色:娜塔莎,佩拉,寒鸦", Labels(restored.FeaturedNameGroups), "cached groups restored without guessing");

            var a = new ProgressStat { Label = "同名单", FeaturedNames = new List<string> { "甲", "乙" } };
            var b = new ProgressStat { Label = "同名单", FeaturedNames = new List<string> { "甲", "乙" } };
            a.FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(new[] { ("甲", 5, BannerPoolType.Character), ("乙", 4, BannerPoolType.Character) });
            b.FeaturedNameGroups = BannerCatalog.BuildFeaturedNameGroups(new[] { ("甲", 4, BannerPoolType.Character), ("乙", 5, BannerPoolType.Character) });
            var sa = new StringBuilder(); var sb = new StringBuilder();
            ProgressSignature.AppendStats(sa, new[] { a }); ProgressSignature.AppendStats(sb, new[] { b });
            Check(sa.ToString() != sb.ToString(), "same flat names but corrected official rarities must refresh UI cache");
            var legacy = new ProgressStat { Label = "旧缓存", FeaturedNames = new List<string> { "甲", "乙" } };
            var sl = new StringBuilder(); ProgressSignature.AppendStats(sl, new[] { legacy });
            Check(sl.ToString() != sa.ToString(), "legacy ungraded cache differs from graded roster");
        });

        run("R42 layout wiring: names render one row per official group and legacy flat names are hidden; both card shapes use separate timing rows", () =>
        {
            var banners = Source("src/CheckinHub.Android/MainActivity.Banners.cs");
            Has(banners, "private static List<string> BannerTimeLines(ProgressStat stat, BannerTiming timing, DateTimeOffset now)", "timing produces a list of independent lines");
            Has(banners, "lines.Add(\"至 \" + UserTime.Format(end, now));", "deadline is its own row text");
            Has(banners, "if (remaining > 0) lines.Add(\"剩余 \" + InfoText.Duration(remaining));", "remaining duration is another row text");
            HasNot(banners, " · 剩余 ", "deadline and remaining never joined by a middle dot");
            HasNot(banners, "return \"至 \" + UserTime.Format(end, now) + (remaining > 0", "old combined return removed");
            Has(banners, "var row = UiKit.Text(this, lines[i], 11.5f, Palette.Text2);", "each timing line is a real TextView");
            Has(banners, "block.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));", "rows stacked independently");
            var timeCalls = System.Text.RegularExpressions.Regex.Matches(banners, "AddBannerTimeLines\\(card, stat, timing, now, 12\\);").Count;
            Equal(2, timeCalls, "single-art and multi-art cards both use split timing rows");
            Has(banners, "timing.TypeLabel + \"  ·  \" + timing.StatusLabel, 10.5f, statusTone, bold: true);", "multi-art header contains only type/status, not an inline deadline/countdown");
            HasNot(banners, "timing.StatusLabel + \"  ·  \" + BannerTimeLine", "multi-art header old combined timing removed");

            var namesStart = banners.IndexOf("private void AddBannerFeaturedNames", StringComparison.Ordinal);
            var namesEnd = banners.IndexOf("private LinearLayout BuildBannerCard", namesStart, StringComparison.Ordinal);
            var helper = banners.Substring(namesStart, namesEnd - namesStart);
            Has(helper, "stat.FeaturedNameGroups", "UI reads only structured official groups");
            HasNot(helper, "stat.FeaturedNames", "UI never renders ungraded legacy flat names");
            Has(helper, "var block = new LinearLayout(this) { Orientation = Orientation.Vertical };", "groups live in a vertical block");
            Has(helper, "var entry = new LinearLayout(this) { Orientation = Orientation.Vertical };", "each rarity group is its own vertical entry");
            Has(helper, "var labelView = UiKit.Text(this, label, 10.8f, GachaKindTone(group.ItemType), bold: true);", "label always names the official rarity and item kind in semantic color, not guessed type");
            Has(helper, "var namesView = UiKit.Text(this, string.Join(\" · \", names), 13.2f, Palette.Text);", "names get their own readable line below the label");
            Has(helper, "entry.AddView(namesView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));", "each rarity group places names underneath its label");
        });
    }
}
