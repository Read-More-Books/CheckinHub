using System.Text.Json;
using System.Text.Json.Nodes;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.7.01：森空岛两游戏按官方分类展示；原始 poolName 仍作为官方卡池标题保留，不把分类与卡池混为一谈。</summary>
internal static class Round34OfficialCategoriesTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }

    private static GachaRecord Pull(string id, string poolId, string poolName, string itemType, int rank, string? rawCategory, long ms, long pos, bool free = false) => new()
    {
        Id = id, PoolType = poolId, PoolName = poolName, Name = "物品" + pos, ItemType = itemType, Rank = rank,
        ResourceId = "res_" + pos, OccurredAtMs = ms, Position = pos, Time = SklandGachaParser.FormatChinaTime(ms), Category = rawCategory ?? string.Empty, IsFree = free,
    };

    public static void Run(Action<string, Action> run)
    {
        run("R44 Endfield official pool_type names: five operator classes plus 武库申领/重构申领; unknown never impersonates a known class", () =>
        {
            var expected = new Dictionary<string, (string Key, string Name, int Order)>
            {
                ["E_CharacterGachaPoolType_Special"] = ("special", "特许寻访", 10),
                ["E_CharacterGachaPoolType_Rerun"] = ("rerun", "重构寻访", 20),
                ["E_CharacterGachaPoolType_Joint"] = ("joint", "辉光庆典", 50),
                ["E_CharacterGachaPoolType_Standard"] = ("standard", "基础寻访", 60),
                ["E_CharacterGachaPoolType_Beginner"] = ("beginner", "启程寻访", 70),
            };
            foreach (var pair in expected)
            {
                var resolved = SklandGachaParser.EndfieldOfficialCategory(pair.Key, "arbitrary_pool_id", "角色");
                Equal(pair.Value, resolved, pair.Key + " official classification");
            }
            Equal(("weapon", "武库申领", 30), SklandGachaParser.EndfieldOfficialCategory("weapon", "weaponbox_constant_2", "武器"), "normal arsenal draw");
            Equal(("rerun_weapon", "重构申领", 40), SklandGachaParser.EndfieldOfficialCategory("weapon", "rerun_wpn_yvonne", "武器"), "legacy v3.7 rerun weapon reclassified by official id family");
            Equal(("rerun_weapon", "重构申领", 40), SklandGachaParser.EndfieldOfficialCategory("E_CharacterGachaPoolType_Special", "rerun_wpn_yvonne", "武器"), "weapon item side wins over accidental character raw category");
            Equal(("rerun", "重构寻访", 20), SklandGachaParser.EndfieldOfficialCategory("", "rerun_chr_yvonne", "角色"), "old archive without category inferred from known pool id family");
            Equal(("other", "其他寻访", 90), SklandGachaParser.EndfieldOfficialCategory("E_CharacterGachaPoolType_Future", "future_widget", "角色"), "unknown enum stays unknown rather than guessed");
        });

        run("R44 parsers retain official category name/order separately from actual banner poolName", () =>
        {
            var arkJson = JsonNode.Parse(JsonSerializer.Serialize(new { code = 0, data = new { list = new[] { new { gachaTs = "1794212800000", pos = 7, poolId = "NORM_1_0_1", poolName = "万象更新", charId = "char_1", charName = "测试干员", rarity = 6 } }, hasMore = false } }));
            var ark = SklandGachaParser.ParseArknightsHistory(arkJson, "normal", "标准寻访", 1).Records.Single();
            Equal("normal", ark.Category, "Arknights official category id");
            Equal("标准寻访", ark.CategoryName, "Arknights official category display name from cate");
            Equal(1, ark.CategoryOrder, "official category order");
            Equal("万象更新", ark.PoolName, "actual banner poolName kept distinct from category");

            foreach (var raw in new[] { "E_CharacterGachaPoolType_Special", "E_CharacterGachaPoolType_Rerun", "E_CharacterGachaPoolType_Joint", "E_CharacterGachaPoolType_Standard", "E_CharacterGachaPoolType_Beginner" })
            {
                var node = JsonNode.Parse(JsonSerializer.Serialize(new { code = 0, data = new { list = new object[] { new { kind = "draw", poolId = "pool_" + raw, poolName = "某期官方卡池", charId = "char", charName = "干员", rarity = 6, gachaTs = "1794212800000", seqId = "10", isFree = false } }, hasMore = false } }));
                var pull = SklandGachaParser.ParseEndfieldHistory(node, false, raw).Records.Single();
                var official = SklandGachaParser.EndfieldOfficialCategory(raw, pull.PoolType, pull.ItemType);
                Equal(official.Key, pull.Category, raw + " key stored");
                Equal(official.Name, pull.CategoryName, raw + " name stored");
                Equal(official.Order, pull.CategoryOrder, raw + " order stored");
                Equal("某期官方卡池", pull.PoolName, "banner title not overwritten by category lookup");
            }
            foreach (var (pid, key, name) in new[] { ("weaponbox_1_0_1", "weapon", "武库申领"), ("rerun_wpn_yvonne", "rerun_weapon", "重构申领") })
            {
                var node = JsonNode.Parse(JsonSerializer.Serialize(new { code = 0, data = new { list = new object[] { new { kind = "draw", poolId = pid, poolName = "官方申领名", weaponId = "wpn", weaponName = "武器", rarity = 6, gachaTs = "1794212800000", seqId = "11" } }, hasMore = false } }));
                var pull = SklandGachaParser.ParseEndfieldHistory(node, true, string.Empty).Records.Single();
                Equal(key, pull.Category, pid + " official category key");
                Equal(name, pull.CategoryName, pid + " official label");
                Equal("官方申领名", pull.PoolName, "weapon banner title preserved");
            }
        });

        run("R44 analyzer groups by official metadata while keeping official banner titles and all stats intact", () =>
        {
            var at = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();
            var ark = new GachaStoredData { GameKey = "arknights", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            GachaRecord A(string id, string pool, string title, int rank, long ms, string cat, string catName, int catOrder)
            {
                var r = Pull(id, pool, title, "角色", rank, cat, ms, 1); r.CategoryName = catName; r.CategoryOrder = catOrder; return r;
            }
            ark.Records.Add(A("ark:1:1", "normal_1", "标准池甲", 6, at + 1000, "normal", "标准寻访", 1));
            ark.Records.Add(A("ark:1:2", "normal_2", "标准池乙", 5, at + 2000, "normal", "标准寻访", 1));
            ark.Records.Add(A("ark:1:3", "limited_1", "限定池丙", 6, at + 3000, "limit", "限定寻访", 2));
            var aSummary = GachaAnalyzer.BuildSummary("arknights", ark);
            Equal(3, aSummary.Pools.Count, "three distinct official banners preserved");
            var aN1 = aSummary.Pools.Single(p => p.PoolType == "normal_1");
            Equal("标准池甲", aN1.Label, "official banner name remains card title");
            Equal("normal", aN1.Category, "official category id on pool stats");
            Equal("标准寻访", aN1.CategoryName, "official category name on pool stats");
            Equal(1, aN1.CategoryOrder, "category order on pool stats");
            Equal("限定寻访", aSummary.Pools.Single(p => p.PoolType == "limited_1").CategoryName, "second official category separate");
            Equal(3, aSummary.TotalPulls, "all pulls across categories");
            Equal(2, aSummary.TopCount, "two sixes across categories");
            Equal(1, aSummary.FourCount, "five star count unchanged");

            var ef = new GachaStoredData { GameKey = "endfield", Uid = "123456789", UpdatedAt = DateTimeOffset.Now };
            void E(string pool, string title, string itemType, int rank, long pos, string rawCat, bool free = false) => ef.Records.Add(Pull("ef:" + pos, pool, title, itemType, rank, rawCat, at + pos * 1000, pos, free));
            E("special_a", "热烈色彩", "角色", 6, 1, "E_CharacterGachaPoolType_Special");
            E("special_b", "虹光相映", "角色", 5, 2, "E_CharacterGachaPoolType_Special", free: true);
            E("rerun_chr_yvonne", "绚丽异彩", "角色", 6, 3, "E_CharacterGachaPoolType_Rerun");
            E("joint_a", "辉光同期", "角色", 5, 4, "E_CharacterGachaPoolType_Joint");
            E("standard_a", "万物更新", "角色", 4, 5, "E_CharacterGachaPoolType_Standard");
            E("beginner_a", "启程新篇", "角色", 6, 6, "E_CharacterGachaPoolType_Beginner");
            E("weaponbox_constant_2", "篆玉申领", "武器", 6, 7, "weapon");
            E("rerun_wpn_yvonne", "飘行重构", "武器", 5, 8, "weapon");
            var eSummary = GachaAnalyzer.BuildSummary("endfield", ef);
            Equal(8, eSummary.Pools.Count, "eight official banner pools");
            foreach (var (poolId, title, key, name, order) in new[]
            {
                ("special_a", "热烈色彩", "special", "特许寻访", 10), ("special_b", "虹光相映", "special", "特许寻访", 10),
                ("rerun_chr_yvonne", "绚丽异彩", "rerun", "重构寻访", 20), ("joint_a", "辉光同期", "joint", "辉光庆典", 50),
                ("standard_a", "万物更新", "standard", "基础寻访", 60), ("beginner_a", "启程新篇", "beginner", "启程寻访", 70),
                ("weaponbox_constant_2", "篆玉申领", "weapon", "武库申领", 30), ("rerun_wpn_yvonne", "飘行重构", "rerun_weapon", "重构申领", 40),
            })
            {
                var p = eSummary.Pools.Single(x => x.PoolType == poolId);
                Equal(title, p.Label, poolId + " banner title unchanged");
                Equal(key, p.Category, poolId + " official category key");
                Equal(name, p.CategoryName, poolId + " official category label");
                Equal(order, p.CategoryOrder, poolId + " official category order");
            }
            var byCategory = eSummary.Pools.GroupBy(p => p.CategoryName).ToDictionary(g => g.Key, g => g.ToList());
            Equal(2, byCategory["特许寻访"].Count, "two special banners under one official class");
            Equal(2, byCategory["特许寻访"].Sum(p => p.Total), "class aggregate pulls include free");
            Equal(1, byCategory["特许寻访"].Sum(p => p.TopCount), "class aggregate sixes: only rank 6, five star is not promoted");
            Equal(8, eSummary.TotalPulls, "overall totals untouched by grouping");
            Equal(4, eSummary.TopCount, "overall sixes include free six not present here? four records rank6 exactly");
            Equal(3, eSummary.FourCount, "overall five stars");
            Equal(1, eSummary.FreeCount, "free draw retained inside its official class");
        });

        run("R44 old records receive official metadata on resync without mutation; archive round-trip keeps it", () =>
        {
            var old = Pull("ark:1000:1", "normal_1", "旧标准池", "角色", 6, "normal", 1000, 1);
            var limit = Pull("ark:900:1", "limit_1", "旧限定池", "角色", 5, "limit", 900, 1); limit.CategoryName = "限定寻访"; limit.CategoryOrder = 2;
            var fresh = Pull("ark:2000:1", "normal_2", "新标准池", "角色", 4, "normal", 2000, 1); fresh.CategoryName = "标准寻访"; fresh.CategoryOrder = 1;
            var merged = GachaService.MergeSkland(new List<GachaRecord> { old, limit }, new List<GachaRecord> { fresh });
            Equal(3, merged.Count, "old plus fresh retained");
            Equal("标准寻访", merged.Single(r => r.Id == old.Id).CategoryName, "old record backfilled from current official cate");
            Equal(1, merged.Single(r => r.Id == old.Id).CategoryOrder, "old record receives official order");
            Equal("", old.CategoryName, "existing object not mutated by backfill");
            Equal("限定寻访", merged.Single(r => r.Id == limit.Id).CategoryName, "existing official metadata kept");
            Equal(2, merged.Single(r => r.Id == limit.Id).CategoryOrder, "existing official order kept when no newer metadata for that category arrives");

            var store = new GachaStoredData { GameKey = "endfield", Uid = "123456789", Complete = true, UpdatedAt = DateTimeOffset.Now };
            var weapon = Pull("ef:w:1794212800000:8", "rerun_wpn_yvonne", "飘行重构", "武器", 5, "rerun_weapon", 1794212800000, 8);
            weapon.CategoryName = "重构申领"; weapon.CategoryOrder = 40;
            store.Records.Add(weapon);
            var parsed = GachaFileImport.Parse(GachaArchiveFormat.Serialize(new[] { store }, DateTimeOffset.Now));
            Check(parsed.Ok, "archive with category metadata accepted: " + parsed.Error);
            var restored = parsed.Sets.Single().Records.Single();
            Equal("rerun_weapon", restored.Category, "category key archived");
            Equal("重构申领", restored.CategoryName, "official category name archived");
            Equal(40, restored.CategoryOrder, "category order archived");
            Equal("飘行重构", restored.PoolName, "banner title archived separately");
        });

        run("R44 Android results: official category sections only for Skland games, official banner cards inside, legacy four games unchanged", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var categories = Source("src/CheckinHub.Android/MainActivity.GachaCategories.cs");
            Has(gacha, "if (sklandSummary && summary.Pools.Any(pool => !string.IsNullOrWhiteSpace(pool.CategoryName)))", "only Skland with stored official metadata enters grouped mode");
            Has(gacha, "AppendSklandOfficialCategories(content, summary);", "results invoke official category projection");
            Has(gacha, "UiKit.Text(this, sklandSummary ? \"卡池统计\" : \"卡池进度\"", "legacy flat headings preserved for old four and unclassified history");
            Has(categories, "head.AddView(UiKit.Text(this, \"官方分类\"", "official category section heading");
            Has(categories, "$\"{grouped.Count} 个分类 · {summary.Pools.Count} 个卡池\"", "classification and banner counts shown separately");
            Has(categories, ".GroupBy(pool => string.IsNullOrWhiteSpace(pool.CategoryName) ? string.Empty : (string.IsNullOrWhiteSpace(pool.Category) ? pool.PoolType : pool.Category))", "groups by official category not by pool title");
            Has(categories, "category.Pools.Sum(pool => pool.Total)", "category total aggregates its official pools");
            Has(categories, "BuildGachaPoolCard(pool, \"6★\", summary.GameKey)", "official banner detail cards remain six/five star");
            Has(categories, "var header = new LinearLayout(this)", "distinct category header from pool cards");
            Has(categories, "官方分类 {category.Name}，{total} 抽，六星 {top}，五星 {four}", "category header accessible description");
            Has(categories, "\"其他寻访（旧记录待刷新）\"", "unclassified old history honest fallback");
        });
    }
}