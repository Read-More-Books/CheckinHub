using System.Net;
using System.Text;
using System.Text.Json;
using CheckinHub.Core.Diagnostics;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.8：方舟官方卡池 ID 绑定的 UP/歪判定、终末地完整池目录、脱敏结构化读取诊断。</summary>
internal static class Round35PoolIdentityAndDiagnosticsTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }

    private static long China(int y, int mo, int d, int h, int mi, int s)
        => new DateTimeOffset(y, mo, d, h, mi, s, TimeSpan.FromHours(8)).ToUnixTimeMilliseconds();

    public static void Run(Action<string, Action> run)
    {
        run("R56 official Arknights pool catalog: 470 pools, 405 static UP lists, exact window and names", () =>
        {
            Equal(470, GachaArknightsPoolCatalog.OfficialPoolCount, "official pool count");
            Equal(405, GachaArknightsPoolCatalog.StaticUpPoolCount, "pools with explicit static six-star UP list");
            Equal(129, GachaArknightsPoolCatalog.UpSixIdCount, "unique UP six-star ids");

            var limited = GachaArknightsPoolCatalog.Find("LIMITED_79_0_1");
            Check(limited != null, "current limited pool is catalogued by official pool id");
            Equal("将雪投火", limited!.Name, "official pool name");
            Equal(1, limited.RuleType, "official rule type");
            Equal(China(2026, 11, 1, 7, 0, 0), limited.OpenAtMs, "server open time (+08)");
            Equal(China(2026, 11, 15, 3, 59, 59), limited.EndAtMs, "server close time (+08)");
            Equal("char_4247_oxi,char_4244_tocka", string.Join(",", limited.UpSixIds), "UP six-star ids bound to this pool");
            Equal("塔露拉,冻河", string.Join(",", limited.UpSixNames), "official names resolved for UP ids");
            Check(limited.HasStaticUpSix, "explicit UP list flag");
            Check(GachaArknightsPoolCatalog.Find("  limited_79_0_1  ") != null, "pool lookup trims and ignores case");
            Check(GachaArknightsPoolCatalog.Find("NOT_A_POOL") == null, "unknown pool id is not invented");
            Check(GachaArknightsPoolCatalog.Find("") == null, "empty pool id is null");

            var special = GachaArknightsPoolCatalog.Find("SPECIAL_77_0_4");
            Check(special != null, "定向甄选 pool is catalogued by id");
            Equal("定向甄选", special!.Name, "selectable pool official name");
            Equal(8, special.RuleType, "selectable pool rule type");
            Check(!special.HasStaticUpSix, "selectable pool has no static UP list and must not be judged");
            Equal(0, special.UpSixIds.Length, "selectable pool up ids empty");
        });

        run("R56 Arknights verdict is bound to official pool id + item id, never to dates or neighbouring banners", () =>
        {
            Equal(true, GachaArknightsPoolCatalog.JudgeUpSix("LIMITED_79_0_1", "char_4247_oxi", null), "UP id matched by resource id");
            Equal(true, GachaArknightsPoolCatalog.JudgeUpSix("LIMITED_79_0_1", "CHAR_4244_TOCKA", "冻河"), "UP id matched case-insensitively");
            Equal(false, GachaArknightsPoolCatalog.JudgeUpSix("LIMITED_79_0_1", "char_1020_reed2", null), "other six-star id in the same pool is off-banner");
            Equal(null, GachaArknightsPoolCatalog.JudgeUpSix("LIMITED_79_0_1", null, null), "missing item identity stays unknown");
            Equal(true, GachaArknightsPoolCatalog.JudgeUpSix("LIMITED_79_0_1", null, "塔露拉"), "name fallback only when resource id is absent");
            Equal(false, GachaArknightsPoolCatalog.JudgeUpSix("LIMITED_79_0_1", null, "不存在的干员"), "non-UP name with static list is off-banner");
            Equal(null, GachaArknightsPoolCatalog.JudgeUpSix("SPECIAL_77_0_4", "char_4179_monstr", null), "pool without static UP list stays unknown");
            Equal(null, GachaArknightsPoolCatalog.JudgeUpSix("NORM_79_0_4", "char_4080_lin", null), "avail-only standard pool stays unknown");
            Equal(null, GachaArknightsPoolCatalog.JudgeUpSix("FUTURE_99_0_1", "char_4247_oxi", "塔露拉"), "future uncatalogued pool stays unknown");

            Equal("ark_up6_in_official_pool_list", GachaArknightsPoolCatalog.ExplainUpSix("LIMITED_79_0_1", "char_4247_oxi", null), "UP branch");
            Equal("ark_six_not_in_official_pool_up_list", GachaArknightsPoolCatalog.ExplainUpSix("LIMITED_79_0_1", "char_1020_reed2", null), "off-banner branch");
            Equal("ark_pool_has_no_static_up_list", GachaArknightsPoolCatalog.ExplainUpSix("SPECIAL_77_0_4", "char_4179_monstr", null), "no static list branch");
            Equal("ark_pool_not_in_official_table", GachaArknightsPoolCatalog.ExplainUpSix("FUTURE_99_0_1", "char_4247_oxi", "塔露拉"), "not catalogued branch");
            Equal("ark_missing_item_identity", GachaArknightsPoolCatalog.ExplainUpSix("LIMITED_79_0_1", null, null), "missing identity branch");
        });

        run("R56 Arknights analyzer: real pool ids drive UP/off-banner, missing lists and unknown pool ids stay unknown", () =>
        {
            var at = China(2026, 12, 1, 0, 0, 0);
            var data = new GachaStoredData { GameKey = "arknights", Uid = "100000001", UpdatedAt = DateTimeOffset.Now };
            var pos = 0;
            void Add(long offsetMs, int rank, string name, string resourceId, string poolId, string poolName) => data.Records.Add(new GachaRecord
            {
                Id = "ark:" + (at + offsetMs) + ":" + (++pos), PoolType = poolId, PoolName = poolName, Name = name, ItemType = "角色", Rank = rank,
                ResourceId = resourceId, OccurredAtMs = at + offsetMs, Position = pos, Time = SklandGachaParser.FormatChinaTime(at + offsetMs),
            });
            Add(1000, 3, "三星甲", "char_1234_3star", "LIMITED_79_0_1", "将雪投火");
            Add(2000, 6, "塔露拉", "char_4247_oxi", "LIMITED_79_0_1", "将雪投火");          // UP
            Add(3000, 6, "焰影苇草", "char_1020_reed2", "LIMITED_79_0_1", "将雪投火");      // off-banner in this pool
            Add(4000, 6, "冻河", "char_4244_tocka", "LIMITED_79_0_1", "将雪投火");          // UP
            Add(5000, 6, "史尔特尔", "char_4179_monstr", "SPECIAL_77_0_4", "定向甄选");     // no static UP list
            Add(6000, 6, "焰影苇草", "char_1020_reed2", "NORM_79_0_4", "适合多种场合的强力干员"); // avail-only standard pool
            Add(7000, 6, "塔露拉", "char_4247_oxi", "FUTURE_99_0_1", "未来卡池");            // uncatalogued

            var summary = GachaAnalyzer.BuildSummary("arknights", data);
            Equal(7, summary.TotalPulls, "total pulls");
            Equal(6, summary.TopCount, "six-star count");
            Equal(4, summary.Pools.Count, "pools grouped by official pool id (limited, selectable, avail-only standard, uncatalogued)");
            Equal(summary.UpCount, 2, "UP hits across pools");
            Equal(summary.OffBannerCount, 1, "off-banner hits across pools");
            Equal(summary.VerdictUnknownCount, 2, "unknown six-stars only for limited-style pools lacking evidence (selectable + uncatalogued); standard pool excluded");
            Equal(66.7, Math.Round(summary.UpCount * 100.0 / (summary.UpCount + summary.OffBannerCount), 1), "summary UP rate uses only judged hits (2 of 3)");

            var limited = summary.Pools.First(p => p.PoolType == "LIMITED_79_0_1");
            Equal(4, limited.Total, "limited pool pulls");
            Equal(3, limited.TopCount, "limited pool six stars");
            Equal(2, limited.UpCount, "limited UP hits");
            Equal(1, limited.OffBannerCount, "limited off-banner hits");
            Equal(0, limited.VerdictUnknownCount, "limited pool fully judged");
            Equal(66.7, limited.UpWinRate, "limited pool UP rate");
            Equal("冻河,焰影苇草,塔露拉", string.Join(",", limited.FiveStars.Select(h => h.Name)), "latest six star first");
            var upHit = limited.FiveStars.First(h => h.Name == "塔露拉");
            Equal(true, upHit.IsFeatured, "塔露拉 marked UP by official pool list");
            Equal("ark_up6_in_official_pool_list", upHit.VerdictBranch, "UP branch recorded");
            var offHit = limited.FiveStars.First(h => h.Name == "焰影苇草");
            Equal(false, offHit.IsFeatured, "焰影苇草 is off-banner during 将雪投火 per official pool list");
            Equal("ark_six_not_in_official_pool_up_list", offHit.VerdictBranch, "off-banner branch recorded");
            Equal(false, offHit.IsVerifiedPermanentStandard, "off-banner does not claim a verified permanent-standard identity");

            var selectable = summary.Pools.First(p => p.PoolType == "SPECIAL_77_0_4");
            Equal(null, selectable.UpWinRate, "no UP rate invented for selectable pool");
            Equal(1, selectable.VerdictUnknownCount, "selectable pool six star counted unknown");
            Equal(null, selectable.FiveStars[0].IsFeatured, "selectable pool hit not labelled UP or off-banner");
            Equal("ark_pool_has_no_static_up_list", selectable.FiveStars[0].VerdictBranch, "selectable pool branch");

            var availOnly = summary.Pools.First(p => p.PoolType == "NORM_79_0_4");
            Equal(null, availOnly.UpWinRate, "standard pool has no invented verdict");
            Equal(0, availOnly.VerdictUnknownCount, "standard pool is not applicable and is not counted as unknown");
            Equal(null, availOnly.FiveStars[0].IsFeatured, "standard pool six star carries no UP/off label");
            Equal("ark_standard_pool_no_off_banner", availOnly.FiveStars[0].VerdictBranch, "standard pool branch explicitly not applicable");

            var future = summary.Pools.First(p => p.PoolType == "FUTURE_99_0_1");
            Equal(null, future.UpWinRate, "uncatalogued pool has no invented verdict");
            Equal(1, future.VerdictUnknownCount, "uncatalogued pool six star counted unknown");
            Equal(null, future.FiveStars[0].IsFeatured, "uncatalogued pool hit stays unknown even when the date matches an old window");
            Equal("ark_pool_not_in_official_table", future.FiveStars[0].VerdictBranch, "uncatalogued pool branch");

            var inventory = GachaAnalyzer.ExplainVerdicts("arknights", data);
            Equal(6, inventory.Count, "verdict inventory lists every top-rarity hit only");
            Equal(2, inventory.Count(v => v.IsFeatured == true), "inventory UP count");
            Equal(1, inventory.Count(v => v.IsFeatured == false), "inventory off-banner count");
            Equal(3, inventory.Count(v => v.IsFeatured == null), "inventory unknown count");
            Check(inventory.All(v => !string.IsNullOrEmpty(v.Branch)), "every inventory row carries a diagnostic branch");
            Check(inventory.All(v => v.ResourceId != "100000001" && v.Time != "100000001"), "inventory carries item ids, never the account uid");
        });

        run("R56 Endfield catalog: all official char/weapon pool entries and UP single-item bindings", () =>
        {
            Equal(21, GachaEndfieldPoolCatalog.CharPoolCount, "char pool count from official snapshot");
            Equal(23, GachaEndfieldPoolCatalog.WeaponPoolCount, "weapon pool count from official snapshot");

            var special = GachaEndfieldPoolCatalog.Find("special_1_0_2");
            Check(special != null, "special pool catalogued");
            Equal("轻飘飘的信使", special!.PoolName, "special_1_0_2 pool name follows official snapshot");
            Equal("char", special.Kind, "char pool kind");
            Equal("special", special.PoolType, "official pool type");
            Equal("chr_0013_aglina", special.UpSixId, "special UP six-star id");
            Equal("洁尔佩塔", special.UpSixName, "special UP six-star name");
            Equal("伊冯", GachaEndfieldPoolCatalog.UpSixName("special_1_0_3"), "neighbouring pool keeps its own UP");
            Equal("洛茜", GachaEndfieldPoolCatalog.UpSixName("rerun_chr_wulfa"), "latest rerun char pool covered");
            Equal("汤汤", GachaEndfieldPoolCatalog.UpSixName("rerun_chr_tangtang"), "older rerun char pool covered");

            var joint = GachaEndfieldPoolCatalog.Find("joint_1_2_2");
            Check(joint != null && !joint.HasUpSix, "joint pool has no single UP item and must stay uncollected");
            Equal("辉光庆典", joint!.PoolName, "joint pool official name");
            Equal(null, GachaEndfieldPoolCatalog.UpSixName("standard"), "standard pool has no single UP");
            Equal(null, GachaEndfieldPoolCatalog.UpSixName("beginner"), "beginner pool has no single UP");
            Equal(null, GachaEndfieldPoolCatalog.UpSixName("future_pool_9"), "future pool not borrowed from a neighbour");

            var weapon = GachaEndfieldPoolCatalog.Find("weaponbox_1_7_1");
            Check(weapon != null && weapon.HasUpSix, "latest weapon pool UP catalogued");
            Equal("weapon", weapon!.Kind, "weapon kind");
            Equal("甜美交易", weapon.UpSixName, "weapon UP six-star name");
            Equal("wpn_lance_0017", weapon.UpSixId, "weapon UP six-star id");
            Equal("狼之绯", GachaEndfieldPoolCatalog.UpSixName("rerun_wpn_wulfa"), "rerun weapon UP name");
            Equal("落草", GachaEndfieldPoolCatalog.UpSixName("rerun_wpn_tangtang"), "older rerun weapon UP name");
            Equal("使命必达", GachaEndfieldPoolCatalog.UpSixName("weponbox_1_0_3"), "legacy weponbox spelling retained");
        });

        run("R56 Endfield analyzer: single-UP char pools judge by id, joint/standard/unknown stay unknown, weapons not applicable", () =>
        {
            var at = China(2026, 12, 1, 0, 0, 0);
            var data = new GachaStoredData { GameKey = "endfield", Uid = "123456789", UpdatedAt = DateTimeOffset.Now };
            var pos = 0;
            void Add(int rank, string name, string resourceId, string poolId, string poolName, string itemType, bool free = false) => data.Records.Add(new GachaRecord
            {
                Id = "ef:c:" + (at + pos * 1000) + ":" + (pos + 1), PoolType = poolId, PoolName = poolName, Name = name, ItemType = itemType, Rank = rank,
                ResourceId = resourceId, OccurredAtMs = at + pos * 1000, Position = ++pos, Time = SklandGachaParser.FormatChinaTime(at + pos * 1000), IsFree = free,
            });
            Add(6, "洁尔佩塔", "chr_0013_aglina", "special_1_0_2", "轻飘飘的信使", "角色"); // UP
            Add(6, "伊冯", "chr_0017_yvonne", "special_1_0_2", "轻飘飘的信使", "角色");       // off-banner in this pool
            Add(6, "莱万汀", "chr_0016_laevat", "joint_1_2_2", "辉光庆典", "角色");           // joint: no single UP
            Add(6, "某六星", "chr_9999_unknown", "standard", "基础寻访", "角色");              // standard: no single UP
            Add(6, "未来六星", "chr_9998_future", "future_char_9", "未来卡池", "角色");         // uncatalogued
            Add(6, "甜美交易", "wpn_lance_0017", "weaponbox_1_7_1", "恣游申领", "武器");       // weapon: not a char verdict
            Add(6, "未知武器", "wpn_future_1", "future_weapon_9", "未来申领", "武器");          // weapon: not applicable

            var summary = GachaAnalyzer.BuildSummary("endfield", data);
            Equal(summary.UpCount, 1, "single UP hit counted");
            Equal(summary.OffBannerCount, 1, "single off-banner hit counted");
            Equal(summary.VerdictUnknownCount, 2, "only unresolved character six stars in joint/uncatalogued pools count unknown; standard excluded");
            Equal(50.0, Math.Round(summary.UpCount * 100.0 / (summary.UpCount + summary.OffBannerCount), 1), "UP rate uses judged char hits only");

            var special = summary.Pools.First(p => p.PoolType == "special_1_0_2");
            Equal(true, special.FiveStars.First(h => h.ResourceId == "chr_0013_aglina").IsFeatured, "official single UP matched by id");
            Equal("ef_up6_match", special.FiveStars.First(h => h.ResourceId == "chr_0013_aglina").VerdictBranch, "UP branch");
            Equal(false, special.FiveStars.First(h => h.ResourceId == "chr_0017_yvonne").IsFeatured, "neighbouring banner's UP is off-banner in this pool");
            Equal("ef_not_up6", special.FiveStars.First(h => h.ResourceId == "chr_0017_yvonne").VerdictBranch, "off-banner branch");

            var joint = summary.Pools.First(p => p.PoolType == "joint_1_2_2");
            Equal(null, joint.FiveStars[0].IsFeatured, "joint pool hit stays unknown");
            Equal("ef_pool_has_no_single_up6", joint.FiveStars[0].VerdictBranch, "joint branch");
            Equal(1, joint.VerdictUnknownCount, "joint unknown counted");

            var standard = summary.Pools.First(p => p.PoolType == "standard");
            Equal(null, standard.UpWinRate, "standard pool has no invented UP rate");
            Equal(0, standard.VerdictUnknownCount, "standard pool excluded from unknown verdicts");
            Equal(null, standard.FiveStars[0].IsFeatured, "standard six star is not labelled UP or off-banner");
            Equal("ef_standard_pool_no_off_banner", standard.FiveStars[0].VerdictBranch, "standard branch explicitly not applicable");

            var future = summary.Pools.First(p => p.PoolType == "future_char_9");
            Equal(1, future.VerdictUnknownCount, "uncatalogued char pool unknown counted");
            Equal("ef_pool_not_in_catalog", future.FiveStars[0].VerdictBranch, "uncatalogued char pool branch");

            var weapon = summary.Pools.First(p => p.PoolType == "weaponbox_1_7_1");
            Equal(null, weapon.FiveStars[0].IsFeatured, "weapon six star is not a character UP verdict");
            Equal("not_character_item", weapon.FiveStars[0].VerdictBranch, "weapon not applicable branch");
            Equal(0, weapon.VerdictUnknownCount, "weapon hits do not inflate unknown char verdict count");
            Equal(null, weapon.UpWinRate, "weapon pool has no char UP rate");

            var inventory = GachaAnalyzer.ExplainVerdicts("endfield", data);
            Equal(7, inventory.Count, "inventory includes every six-star hit");
            Equal(2, inventory.Count(v => v.Branch == "not_character_item"), "two weapon hits are not applicable to the character UP verdict");
            Equal(3, inventory.Count(v => v.IsFeatured == null && v.Branch != "not_character_item"), "joint, standard and uncatalogued remain unlabelled");
            Equal(2, inventory.Count(v => v.Branch is "ef_pool_has_no_single_up6" or "ef_pool_not_in_catalog"), "only joint and uncatalogued are genuine unknown verdicts");
            Equal(1, inventory.Count(v => v.Branch == "ef_standard_pool_no_off_banner"), "standard is explicitly not applicable");
        });

        run("R56 ApiTrace redacts tokens/cookies/phone/uid and keeps only safe metadata", () =>
        {
            var url = "https://public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog?authkey=SECRET_AUTH_VALUE_1234567890&uid=100000001&gacha_type=301&page=2&size=20&lang=zh-cn&token=TOPSECRETTOKEN";
            var body = "{\"retcode\":0,\"message\":\"ok uid 100000001 phone 13800138000 token=TOPSECRETTOKEN authkey=SECRET_AUTH_VALUE email user@example.com\",\"data\":{\"page\":\"2\",\"size\":\"20\",\"region\":\"cn_hk4e\",\"list\":[{\"id\":\"123456789012345678\",\"uid\":\"100000001\",\"gacha_type\":\"301\",\"name\":\"塔露拉\",\"item_type\":\"角色\",\"rank_type\":\"6\",\"time\":\"2026-12-01 12:00:00\"}]}}";
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["X-Rpc-Aigis"] = "aigis_token=SECRET_VERIFY_VALUE",
                ["Set-Cookie"] = "ltuid=SECRET_COOKIE",
                ["Content-Type"] = "application/json",
                ["X-RateLimit-Reset"] = "60",
                ["Retry-After"] = "30",
            };
            var trace = ApiTrace.ForResponse(HttpMethod.Get, url, 200, 123, headers, body);
            Equal("GET public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog", trace.Interface, "interface keeps host and path only");
            Equal("retcode=0", trace.Code, "business code captured");
            Equal(1, trace.Items, "list count captured");
            Equal(200, trace.StatusCode, "http status captured");
            Equal("301", trace.Query["gacha_type"], "whitelisted pool query captured");
            Equal("2", trace.Query["page"], "whitelisted page query captured");
            Check(!trace.Query.ContainsKey("authkey") && !trace.Query.ContainsKey("uid") && !trace.Query.ContainsKey("token"), "sensitive query keys never captured");
            Check(trace.FieldNames.Contains("data.list") && trace.FieldNames.Contains("item.gacha_type") && trace.FieldNames.Contains("item.name"), "field names include data and first item shape");
            Check(trace.Flags.Contains("hdr:x-rpc-aigis"), "risk header name captured without value");
            Check(trace.Flags.Contains("hdr:set-cookie"), "cookie header presence captured without value or cookie name");
            Check(trace.Flags.Contains("hdr:retry-after=30"), "retry-after numeric value captured");
            Check(trace.Flags.Contains("hdr:x-ratelimit-reset"), "rate limit header name captured");
            Check(trace.Message.Length > 0 && trace.Message.Contains("***"), "message kept only in redacted form");
            foreach (var secret in new[] { "SECRET_AUTH_VALUE", "TOPSECRETTOKEN", "100000001", "13800138000", "user@example.com", "authkey", "token=", "uid " })
                HasNot(trace.Message, secret, "message redaction removes " + secret);

            var entry = StructuredDiagnostics.FromTrace(trace);
            entry.Game = "genshin";
            var json = JsonSerializer.Serialize(entry);
            var text = new StructuredDiagnostics(Path.Combine(Path.GetTempPath(), "ch-r56-unused-" + Guid.NewGuid().ToString("N")), true).ExportText();
            foreach (var secret in new[] { "SECRET_AUTH_VALUE", "TOPSECRETTOKEN", "SECRET_VERIFY_VALUE", "SECRET_COOKIE", "100000001", "13800138000", "user@example.com", "authkey", "ltuid" })
                HasNot(json, secret, "entry JSON has no " + secret);
            Equal("301", entry.PoolType, "entry maps gacha_type query to pool type");
            Equal("hdr:x-rpc-aigis", entry.Flags![0], "entry carries header-name flags only");

            var errorTrace = ApiTrace.ForNetworkError(HttpMethod.Post, "https://api.example.invalid/user/checkin?token=ERR_SECRET&uid=100000001", 55, new HttpRequestException("boom"));
            Check(errorTrace.NetworkError, "network error flagged");
            Equal("POST api.example.invalid/user/checkin", errorTrace.Interface, "error interface has no query");
            Equal("HttpRequestException", errorTrace.ErrorType, "error type only, no message");
            var errorJson = JsonSerializer.Serialize(StructuredDiagnostics.FromTrace(errorTrace));
            HasNot(errorJson, "ERR_SECRET", "error trace has no token");
            HasNot(errorJson, "100000001", "error trace has no uid");
            Equal(0, errorTrace.Query.Count, "error trace never captures non-whitelisted query");

            var weird = "联系 13800138000 或 user@example.com，令牌 abcdefghijklmnopqrstuvwxyz0123456789，uid=100000001，cookie=abc";
            var clean = ApiTraceRedactor.SanitizeMessage(weird);
            foreach (var secret in new[] { "13800138000", "user@example.com", "abcdefghijklmnopqrstuvwxyz0123456789", "100000001", "abc" })
                HasNot(clean, secret, "generic sanitizer removes " + secret);
            Equal("", ApiTraceRedactor.SanitizeMessage(null), "null message -> empty");
            Check(ApiTraceRedactor.SanitizeMessage(new string('x', 500)).Length <= 160, "message length capped");
        });

        run("R56 StructuredDiagnostics: off by default, ring-buffers recent reads, persists, clears and never stores secrets", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ch-r56-diag-" + Guid.NewGuid().ToString("N"));
            try
            {
                var off = new StructuredDiagnostics(dir, enabled: false, maxRuns: 2, maxEntriesPerRun: 16);
                off.BeginRun("arknights");
                off.Add(new DiagnosticEntry { Kind = "gacha", Interface = "gacha.ark.categories", Items = 2 });
                off.EndRun();
                Check(!File.Exists(off.FilePath), "disabled diagnostics create no file");
                Equal(0, off.Snapshot().Count, "disabled diagnostics keep nothing");
                var closedText = off.ExportText();
                Check(closedText.Contains("开关：关闭", StringComparison.Ordinal) && !closedText.Contains("[read]", StringComparison.Ordinal), "disabled export shows closed state without any runs");
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

            dir = Path.Combine(Path.GetTempPath(), "ch-r56-diag-" + Guid.NewGuid().ToString("N"));
            try
            {
                var diag = new StructuredDiagnostics(dir, enabled: true, maxRuns: 2, maxEntriesPerRun: 16);
                for (var run = 0; run < 3; run++)
                {
                    diag.BeginRun("arknights");
                    for (var i = 0; i < 20; i++)
                        diag.Add(new DiagnosticEntry { Kind = "gacha", Interface = "gacha.ark.history", Category = "limited", Items = i, HasMore = i % 2 == 0, Cursor = "gachaTs=1793487600000;pos=" + i, PoolId = "LIMITED_79_0_1", Note = "run=" + run + ";i=" + i });
                    diag.EndRun();
                }
                var snapshot = diag.Snapshot();
                Equal(2, snapshot.Count, "only last N reads retained");
                Equal(16, snapshot[0].Entries.Count, "entries per run capped");
                Equal("run=1;i=4", snapshot[0].Entries[0].Note, "oldest entries dropped inside a run");
                Equal("run=2;i=19", snapshot[1].Entries[^1].Note, "newest entry kept");
                Check(snapshot[0].Id != snapshot[1].Id, "each read gets its own run id");
                Check(snapshot.All(r => r.Game == "arknights"), "run carries game");
                Check(snapshot.SelectMany(r => r.Entries).All(e => !string.IsNullOrEmpty(e.Run) && e.At != null), "entries stamped with run and time");

                var reloaded = new StructuredDiagnostics(dir, enabled: true, maxRuns: 2, maxEntriesPerRun: 16);
                Equal(2, reloaded.Snapshot().Count, "archive survives process restart");
                Equal(16, reloaded.Snapshot()[1].Entries.Count, "reloaded entries intact");
                Check(reloaded.Snapshot()[1].Entries[^1].PoolId == "LIMITED_79_0_1", "official pool id round-trips");
                var export = reloaded.ExportText();
                Has(export, "结构化接口", "export header");
                Has(export, "poolId=LIMITED_79_0_1", "export includes pool id");
                Has(export, "gacha.ark.history", "export includes interface");

                var trace = ApiTrace.ForResponse(HttpMethod.Get,
                    "https://ak.hypergryph.com/user/api/inquiry/gacha/history?uid=100000001&category=limited&authkey=SECRET_AUTH_X",
                    200, 80, new Dictionary<string, string> { ["X-Rpc-Aigis"] = "SECRET_VERIFY_X", ["Set-Cookie"] = "sid=SECRET_COOKIE_X" },
                    "{\"code\":0,\"message\":\"ok 100000001\",\"data\":{\"hasMore\":true,\"list\":[{\"gachaTs\":\"1\",\"pos\":1}]}}");
                reloaded.OnHttpTrace(trace); // no BeginRun: lands in the ambient API run
                var withTrace = reloaded.Snapshot();
                Check(withTrace.Any(r => r.Game == "api" && r.Entries.Any(e => e.Kind == "http" && e.Interface == "GET ak.hypergryph.com/user/api/inquiry/gacha/history")), "HTTP trace kept in ambient API run outside an explicit read");
                var disk = File.ReadAllText(reloaded.FilePath, Encoding.UTF8);
                var allExport = reloaded.ExportText(4);
                foreach (var secret in new[] { "SECRET_AUTH_X", "SECRET_VERIFY_X", "SECRET_COOKIE_X", "100000001", "sid=" })
                {
                    HasNot(disk, secret, "archive excludes " + secret);
                    HasNot(allExport, secret, "export excludes " + secret);
                }
                Has(allExport, "category=limited", "whitelisted category query captured on HTTP trace");
                Has(allExport, "hdr:x-rpc-aigis", "header name only in export");
                Has(allExport, "items=1", "item count in export");

                reloaded.Clear();
                Equal(0, reloaded.Snapshot().Count, "clear empties memory");
                Check(!File.Exists(reloaded.FilePath), "clear removes archive file");
                reloaded.Add(new DiagnosticEntry { Kind = "gacha", Interface = "gacha.after.clear" });
                Equal(1, reloaded.Snapshot().Count, "can record again after clear");
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }

            var corruptDir = Path.Combine(Path.GetTempPath(), "ch-r56-diag-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(corruptDir);
                File.WriteAllText(Path.Combine(corruptDir, "gacha-diagnostics.json"), "{not json", Encoding.UTF8);
                var recovered = new StructuredDiagnostics(corruptDir, enabled: true);
                Equal(0, recovered.Snapshot().Count, "corrupt archive is ignored");
                recovered.Add(new DiagnosticEntry { Kind = "gacha", Interface = "gacha.recovered" });
                Equal(1, recovered.Snapshot().Count, "diagnostics keep working after corrupt archive");
            }
            finally { try { if (Directory.Exists(corruptDir)) Directory.Delete(corruptDir, true); } catch { } }
        });

        run("R56 Skland Arknights sync emits desensitized structured diagnostics: categories, pages, pool ids and verdict branches", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "ch-r56-sync-" + Guid.NewGuid().ToString("N"));
            try
            {
                const string hgToken = "HG_SECRET_TOKEN_VALUE_123456";
                const string roleUid = "100000001";
                const string websiteToken = "WEBSITE_SECRET_TOKEN_1234567890";
                const string u8Token = "U8_SECRET_TOKEN_1234567890";
                const string akCookie = "AK_COOKIE_SECRET_VALUE_123";
                var at = China(2026, 12, 1, 12, 0, 0);
                var transport = new FakeArknightsDiagTransport(websiteToken, u8Token, akCookie, roleUid, at);
                var diag = new StructuredDiagnostics(Path.Combine(dir, "diagnostics"), enabled: true, maxRuns: 4, maxEntriesPerRun: 200);
                var store = new GachaRecordStore(dir);
                var service = new GachaService(store, null, new SklandGachaClient(transport, TimeSpan.Zero, diag), diag);
                var account = new AccountRecord { Community = Community.Skland, Secrets = { ["hgToken"] = hgToken } };
                var role = new RoleInfo { Game = "明日方舟", GameKey = "arknights", Name = "博士", Uid = roleUid };
                var result = service.FetchSklandAsync("arknights", account, role).GetAwaiter().GetResult();
                Equal(GachaFetchState.Ok, result.State, "sync state");
                Equal(3, result.TotalCount, "three raw records persisted");
                Equal(3, result.AddedCount, "three records added");
                Equal(1, result.Summary!.UpCount, "summary UP count from official pool list");
                Equal(1, result.Summary.OffBannerCount, "summary off-banner count from official pool list");
                Equal(0, result.Summary.VerdictUnknownCount, "standard avail-only pool is not applicable, not unknown");
                Check(diag.CurrentRunId == null, "run closed after sync");

                var runs = diag.Snapshot();
                Equal(1, runs.Count, "one sync run recorded");
                Equal("arknights", runs[0].Game, "run game");
                var entries = runs[0].Entries;
                var categories = entries.FirstOrDefault(e => e.Interface == "gacha.ark.categories");
                Check(categories != null, "categories entry recorded");
                Equal(2, categories!.Items, "two categories reported");
                Has(categories.Note!, "normal=标准寻访", "category id/name recorded");
                Has(categories.Note!, "limited=限定寻访", "second category id/name recorded");

                var pages = entries.Where(e => e.Interface == "gacha.ark.history").ToList();
                Equal(2, pages.Count, "both category pages recorded");
                var normalPage = pages.First(p => p.Category == "normal");
                Equal(1, normalPage.Items, "normal category returned one record");
                Equal(false, normalPage.HasMore, "hasMore recorded");
                Has(normalPage.Cursor!, "gachaTs=" + at + ";pos=1", "pagination cursor recorded without uid");
                Equal("NORM_79_0_4", normalPage.PoolId, "official pool id recorded for normal page");
                var limitedPage = pages.First(p => p.Category == "limited");
                Equal(2, limitedPage.Items, "limited category returned two records");
                Equal("LIMITED_79_0_1", limitedPage.PoolId, "official pool id recorded for limited page");

                var verdicts = entries.Where(e => e.Interface == "gacha.verdict").ToList();
                Equal(3, verdicts.Count, "one verdict entry per six-star hit");
                var up = verdicts.First(v => v.ResourceId == "char_4247_oxi");
                Equal(true, up.IsFeaturedTrue(), "UP hit flagged in diagnostics");
                Equal("ark_up6_in_official_pool_list", up.Branch, "UP branch in diagnostics");
                Equal("LIMITED_79_0_1", up.PoolId, "verdict carries pool id");
                var off = verdicts.First(v => v.ResourceId == "char_1020_reed2" && v.PoolId == "LIMITED_79_0_1");
                Equal("ark_six_not_in_official_pool_up_list", off.Branch, "off-banner branch in diagnostics");
                Has(off.Note!, "featured=false", "off-banner note");
                var unknown = verdicts.First(v => v.PoolId == "NORM_79_0_4");
                Equal("ark_standard_pool_no_off_banner", unknown.Branch, "standard pool branch in diagnostics");
                Has(unknown.Note!, "not_applicable", "standard pool note is not unknown/off-banner");
                var summaryEntry = entries.FirstOrDefault(e => e.Interface == "gacha.verdict.summary");
                Check(summaryEntry != null, "verdict summary recorded");
                Has(summaryEntry!.Note!, "tops=3;up=1;off=1;unknown=0", "verdict inventory summary excludes standard pools from unknown");
                Check(entries.All(e => e.Kind == "gacha" || e.Kind == "verdict"), "only gacha/verdict entries recorded through fake transport");

                var export = diag.ExportText();
                var disk = File.ReadAllText(diag.FilePath, Encoding.UTF8);
                foreach (var secret in new[] { hgToken, roleUid, websiteToken, u8Token, akCookie })
                {
                    HasNot(export, secret, "diagnostic export excludes " + secret);
                    HasNot(disk, secret, "diagnostic archive excludes " + secret);
                }
                foreach (var file in Directory.GetFiles(dir, "*.json"))
                {
                    var saved = File.ReadAllText(file, Encoding.UTF8);
                    HasNot(saved, websiteToken, "gacha record archive excludes derived token");
                    HasNot(saved, akCookie, "gacha record archive excludes cookie");
                }
            }
            finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { } }
        });

        run("R56 settings/source wiring: structured diagnostics toggle default off, HttpUtil sink installed, exports include it, no old time-window UP labels", () =>
        {
            var root = Root();
            string Src(string rel) => File.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            var host = Src("src/CheckinHub.Android/Platform/StructuredDiagnosticsHost.cs");
            Has(host, "HttpUtil.TraceSink = trace => diagnostics.OnHttpTrace(trace)", "HttpUtil sink installed");
            Has(host, "public const string PrefKey = \"gacha_diag_enabled\"", "preference key");
            var main = Src("src/CheckinHub.Android/MainActivity.cs");
            Has(main, "StructuredDiagnosticsHost.Init(_dataDirectory, _prefs.GetBoolean(StructuredDiagnosticsHost.PrefKey, false))", "default off at startup");
            var pages = Src("src/CheckinHub.Android/MainActivity.Pages.cs");
            Has(pages, "structuredDiagSwitch.Toggled", "settings toggle wired");
            Has(pages, "PutBoolean(StructuredDiagnosticsHost.PrefKey, on)", "settings toggle persists");
            Has(pages, "结构化读取诊断", "settings label visible");
            var appDiag = Src("src/CheckinHub.Android/Platform/AppDiagnostics.cs");
            Has(appDiag, "StructuredDiagnosticsHost.BuildExportSection()", "diagnostic export appends structured section");
            var gachaUi = Src("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gachaUi, "GachaArknightsPoolCatalog.Find(pool.PoolType)", "Arknights UP note bound to pool id catalog");
            Has(gachaUi, "GachaEndfieldPoolCatalog.Find(pool.PoolType)", "Endfield UP note bound to official pool catalog");
            Has(gachaUi, "本期六星名单尚未收录", "missing Endfield/Arknights mapping is shown explicitly");
            HasNot(gachaUi, "ArknightsUpNames(", "old date-based Arknights UP candidate label removed");
            HasNot(gachaUi, "按最近六星时间", "old date-based Arknights UP wording removed");
            Has(gachaUi, "捕获明光不作逐抽标注", "capture radiance status explicitly not provided");
            Has(gachaUi, "branch={hit.VerdictBranch}", "unknown verdict log carries branch");
            var verdictFile = Src("src/CheckinHub.Core/Services/GachaOfficialVerdictCatalog.generated.cs");
            HasNot(verdictFile, "ArkWindows", "old Arknights date-window heuristic removed from catalog");
            HasNot(verdictFile, "JudgeArknights", "old date-based judge removed");
        });
    }

    private static bool IsFeaturedTrue(this DiagnosticEntry entry)
        => entry != null && entry.Note == "featured=true";

    /// <summary>方舟官网读取的离线传输：返回两分类、每类一页（一页 1 条，一页 2 条），用于验证诊断脱敏。</summary>
    private sealed class FakeArknightsDiagTransport : ISklandGachaTransport
    {
        private readonly string _websiteToken;
        private readonly string _u8Token;
        private readonly string _cookie;
        private readonly string _uid;
        private readonly long _at;

        public FakeArknightsDiagTransport(string websiteToken, string u8Token, string cookie, string uid, long at)
        {
            _websiteToken = websiteToken;
            _u8Token = u8Token;
            _cookie = cookie;
            _uid = uid;
            _at = at;
        }

        public Task<ApiResponse> SendAsync(HttpMethod method, string url, IReadOnlyDictionary<string, string>? headers = null, string? jsonBody = null, CancellationToken cancellationToken = default)
        {
            if (url.Contains("/user/oauth2/v2/grant", StringComparison.Ordinal))
                return Ok("{\"code\":0,\"data\":{\"token\":\"" + _websiteToken + "\"}}");
            if (url.Contains("/account/binding/v1/u8_token_by_uid", StringComparison.Ordinal))
                return Ok("{\"code\":0,\"data\":{\"token\":\"" + _u8Token + "\"}}");
            if (url.Contains("/user/api/role/login", StringComparison.Ordinal))
                return Ok("{\"code\":0,\"data\":{}}", new Dictionary<string, string> { ["ak-user-center"] = _cookie });
            if (url.Contains("/user/api/inquiry/gacha/cate", StringComparison.Ordinal))
                return Ok("{\"code\":0,\"data\":[{\"id\":\"normal\",\"name\":\"标准寻访\"},{\"id\":\"limited\",\"name\":\"限定寻访\"}]}");
            if (url.Contains("/user/api/inquiry/gacha/history", StringComparison.Ordinal))
            {
                if (url.Contains("category=normal", StringComparison.Ordinal))
                    return Ok("{\"code\":0,\"data\":{\"hasMore\":false,\"list\":[{\"gachaTs\":\"" + _at + "\",\"pos\":1,\"poolId\":\"NORM_79_0_4\",\"poolName\":\"标准寻访\",\"charId\":\"char_1020_reed2\",\"charName\":\"焰影苇草\",\"rarity\":6}]}}");
                return Ok("{\"code\":0,\"data\":{\"hasMore\":false,\"list\":["
                          + "{\"gachaTs\":\"" + (_at + 1000) + "\",\"pos\":1,\"poolId\":\"LIMITED_79_0_1\",\"poolName\":\"将雪投火\",\"charId\":\"char_4247_oxi\",\"charName\":\"塔露拉\",\"rarity\":6},"
                          + "{\"gachaTs\":\"" + (_at + 2000) + "\",\"pos\":2,\"poolId\":\"LIMITED_79_0_1\",\"poolName\":\"将雪投火\",\"charId\":\"char_1020_reed2\",\"charName\":\"焰影苇草\",\"rarity\":6}"
                          + "]}}");
            }
            return Task.FromResult(new ApiResponse { StatusCode = 404, Body = "{}" });
        }

        private static Task<ApiResponse> Ok(string body, Dictionary<string, string>? cookies = null)
            => Task.FromResult(new ApiResponse { StatusCode = 200, Body = body, Cookies = cookies ?? new Dictionary<string, string>() });
    }

    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
}
