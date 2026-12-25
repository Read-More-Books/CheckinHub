using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>v1.0.18 offline regressions: explicit banner ownership/time/visibility and Motion v3 policy budgets.</summary>
internal static class Round3Tests
{
    private const long Now = 1_800_000_000;
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static void Near(float expected, float actual, float tolerance, string what)
    {
        if (Math.Abs(expected - actual) > tolerance) throw new InvalidOperationException(what + ": expected [" + expected + "] ±" + tolerance + ", got [" + actual + "]");
    }
    private static ProgressStat Banner(string label, BannerPoolType type, long start, long end, bool notYetOpen = false)
        => new() { Label = label, Section = ProgressSection.Banner, BannerType = type, Kind = ProgressKind.Status, Period = "角色卡池", StartTimestamp = start, EndTimestamp = end, NotYetOpen = notYetOpen };

    public static void Run()
    {
        Program.Run("banner: explicit Section owns membership; labels never promote an activity", () =>
        {
            var ordinary = new ProgressStat { Label = "角色卡池·这是活动名不是分类", Period = "角色卡池", Detail = "开放中" };
            Check(!BannerCatalog.IsBanner(ordinary), "default/legacy stat stays in activities");
            Equal(ProgressSection.Activity, ordinary.Section, "default section");
            Equal(BannerPoolType.Unspecified, ordinary.BannerType, "default type");
            var evenMisleading = new ProgressStat { Label = "武器", Section = ProgressSection.Banner };
            Check(BannerCatalog.IsBanner(evenMisleading), "a banner without a type is still a banner");
            Equal("类型未注明", BannerCatalog.TypeLabel(evenMisleading.BannerType), "no guessed type");
            Equal("角色", BannerCatalog.TypeLabel(BannerPoolType.Character), "character label");
            Equal("武器", BannerCatalog.TypeLabel(BannerPoolType.Weapon), "weapon label");
            Equal("光锥", BannerCatalog.TypeLabel(BannerPoolType.LightCone), "light cone label");
            var split = BannerCatalog.Partition(new[] { ordinary, Banner("无名", BannerPoolType.Unspecified, Now - 5, Now + 50), new ProgressStat { Label = "今天已签到", Period = "每日" } }, Now);
            Check(split.Activities.SequenceEqual(new[] { ordinary }) || split.Activities.Count == 2, "ordinary retained");
            Equal(2, split.Activities.Count, "only non-banners in activities");
            Equal(1, split.Banners.Count, "explicit banner separated even without type");
            Check(split.Activities.All(s => !BannerCatalog.IsBanner(s)), "no banner leaks into activities");
            Check(ActivityExpiry.IsActivityLike(Banner("仅有周期文字", BannerPoolType.Character, 0, 0)), "unknown-time banner still activity-like for expiry ordering");
            Check(ActivityExpiry.IsActivityLike(ordinary), "legacy activity expiry behavior intact");
        });

        Program.Run("banner: time phases cover boundaries and explicit not-yet-open without guessing", () =>
        {
            var open = Banner("开放", BannerPoolType.Character, Now - 60, Now + 60);
            Equal(new BannerTiming(BannerPhase.Open, "开放中", "角色"), BannerCatalog.Describe(open, Now), "open");
            var startsNow = Banner("此刻开始", BannerPoolType.Character, Now, Now + 1);
            Equal(BannerPhase.Open, BannerCatalog.Describe(startsNow, Now).Phase, "start boundary is open, not upcoming");
            var endsNow = Banner("此刻结束", BannerPoolType.Character, Now - 100, Now);
            Equal(new BannerTiming(BannerPhase.Ended, "已结束", "角色"), BannerCatalog.Describe(endsNow, Now), "end boundary is ended");
            Equal(BannerPhase.Open, BannerCatalog.Describe(endsNow, Now - 1).Phase, "one second earlier still open");
            var upcoming = Banner("即将", BannerPoolType.Weapon, Now + 1, Now + 100);
            Equal(new BannerTiming(BannerPhase.Upcoming, "即将开始", "武器"), BannerCatalog.Describe(upcoming, Now), "future start");
            var flagged = Banner("接口标记未开放", BannerPoolType.LightCone, Now - 100, Now + 100, notYetOpen: true);
            Equal(BannerPhase.Upcoming, BannerCatalog.Describe(flagged, Now).Phase, "explicit flag wins even if start timestamp is stale");
            var onlyEnd = Banner("仅结束时间", BannerPoolType.LightCone, 0, Now + 10);
            Equal(BannerPhase.Open, BannerCatalog.Describe(onlyEnd, Now).Phase, "live listing with only end time is open, no invented start");
            var onlyStartPast = Banner("仅过去开始", BannerPoolType.Weapon, Now - 10, 0);
            Equal(BannerPhase.Open, BannerCatalog.Describe(onlyStartPast, Now).Phase, "live listing with only past start is open");
            var unknown = Banner("无时间", BannerPoolType.Character, 0, 0);
            Equal(new BannerTiming(BannerPhase.Unknown, "时间待确认", "角色"), BannerCatalog.Describe(unknown, Now), "unknown timing not guessed");
            Equal(new BannerTiming(BannerPhase.Unknown, "时间待确认", "角色"), BannerCatalog.Describe(unknown, DateTimeOffset.FromUnixTimeSeconds(Now)), "DateTimeOffset overload matches unix");
            Equal("开放中", BannerCatalog.Describe(onlyEnd, Now).StatusLabel, "status copy");
        });

        Program.Run("banner: visibility switch honors upcoming and leaves ongoing/ended/unknown outside the switch", () =>
        {
            var future = Banner("未来", BannerPoolType.Character, Now + 10, Now + 100);
            var flagged = Banner("标记未开", BannerPoolType.Weapon, Now - 10, Now + 100, notYetOpen: true);
            var open = Banner("开放", BannerPoolType.Weapon, Now - 10, Now + 100);
            var ended = Banner("结束", BannerPoolType.LightCone, Now - 100, Now - 10);
            var unknown = Banner("时间未知", BannerPoolType.Unspecified, 0, 0);
            Check(ProgressVisibility.DefaultShowUnopened, "existing default still shows unopened");
            foreach (var stat in new[] { future, flagged, open, ended, unknown })
            {
                Check(ProgressVisibility.Accepts(stat, true, Now), "toggle on shows " + stat.Label);
                Equal(!BannerCatalog.Describe(stat, Now).Equals(default), true, "described");
            }
            Check(!ProgressVisibility.Accepts(future, false, Now), "future banner hidden when switch off");
            Check(!ProgressVisibility.Accepts(flagged, false, Now), "explicitly unopened banner hidden when switch off");
            Check(ProgressVisibility.Accepts(open, false, Now), "open banner survives switch off");
            Check(ProgressVisibility.Accepts(ended, false, Now), "already ended is not unopened");
            Check(ProgressVisibility.Accepts(unknown, false, Now), "unknown start is not assumed upcoming");
            Check(ProgressVisibility.Accepts(future, false, future.StartTimestamp), "same banner shows once its start arrives (clock boundary)");
            Check(!ProgressVisibility.Accepts(flagged, false, future.EndTimestamp + 100), "explicit flag remains authoritative until provider clears it");
            var split = BannerCatalog.Partition(new[] { future, open, flagged }, Now);
            Equal(3, split.Banners.Count, "partition itself never hides; view applies visibility so hidden-empty can explain why");
            Check(split.Banners[0].Label == "开放" && split.Banners[1].Label == "标记未开" && split.Banners[2].Label == "未来", "upcoming ordered by explicit flag then start");
        });

        Program.Run("banner: partition is a stable ownership split with exact-identity dedupe", () =>
        {
            var a1 = new ProgressStat { Label = "每日一", Period = "每日" };
            var a2 = new ProgressStat { Label = "活动一", Period = "活动" };
            var b = Banner("同版本角色池", BannerPoolType.Character, Now - 10, Now + 100);
            var duplicate = Banner("同版本角色池", BannerPoolType.Character, Now - 10, Now + 100);
            duplicate.Period = "另一个展示标签"; duplicate.IconUrl = "https://example.invalid/other"; duplicate.Detail = "其他文字";
            var sameNameOtherType = Banner("同版本角色池", BannerPoolType.LightCone, Now - 10, Now + 100);
            var sameNameOtherEnd = Banner("同版本角色池", BannerPoolType.Character, Now - 10, Now + 101);
            var sameNameOtherStart = Banner("同版本角色池", BannerPoolType.Character, Now - 11, Now + 100);
            var input = new List<ProgressStat> { a1, b, duplicate, a2, sameNameOtherType, sameNameOtherEnd, sameNameOtherStart };
            var snapshotBefore = input.ToArray();
            var split = BannerCatalog.Partition(input, Now);
            Check(input.SequenceEqual(snapshotBefore), "partition does not mutate or reorder caller input");
            Check(split.Activities.SequenceEqual(new[] { a1, a2 }), "activities keep original relative order");
            Equal(4, split.Banners.Count, "exact duplicate (identity fields only) removed; distinct type/start/end stays");
            Check(split.Banners.Contains(b), "first occurrence retained by reference");
            Check(!split.Banners.Contains(duplicate), "later identical row is not shown twice");
            Check(split.Banners.Contains(sameNameOtherType) && split.Banners.Contains(sameNameOtherStart) && split.Banners.Contains(sameNameOtherEnd), "different identity never collapsed");
            var sameLabelDifferentTypeButSameKeySeparator = new[]
            {
                Banner("a\u001f1", BannerPoolType.Character, Now - 1, Now + 10),
                Banner("a", BannerPoolType.Character, 1, Now + 10),
            };
            Equal(2, BannerCatalog.Partition(sameLabelDifferentTypeButSameKeySeparator, Now).Banners.Count, "fields cannot collide across separators");
        });

        Program.Run("banner: order is open → unknown → ended → upcoming last; stable ties and role transitions", () =>
        {
            var openLate = Banner("open-late", BannerPoolType.Character, Now - 10, Now + 500);
            var openSoon = Banner("open-soon", BannerPoolType.Weapon, Now - 10, Now + 50);
            var openNoEnd = Banner("open-no-end", BannerPoolType.LightCone, Now - 10, 0);
            var upcomingLate = Banner("up-late", BannerPoolType.Character, Now + 300, Now + 900);
            var upcomingSoon = Banner("up-soon", BannerPoolType.Character, Now + 100, Now + 900);
            var unknownB = Banner("unknown-b", BannerPoolType.Unspecified, 0, 0);
            var unknownA = Banner("unknown-a", BannerPoolType.Unspecified, 0, 0);
            var endedOld = Banner("ended-old", BannerPoolType.Character, Now - 500, Now - 300);
            var endedRecent = Banner("ended-recent", BannerPoolType.Character, Now - 100, Now - 1);
            var endedNow = Banner("ended-now", BannerPoolType.Character, Now - 99, Now);
            var ordered = BannerCatalog.Partition(new[] { endedOld, upcomingLate, unknownB, openLate, endedNow, unknownA, upcomingSoon, openNoEnd, endedRecent, openSoon }, Now).Banners.Select(x => x.Label).ToArray();
            var expected = new[] { "open-soon", "open-late", "open-no-end", "unknown-b", "unknown-a", "ended-now", "ended-recent", "ended-old", "up-soon", "up-late" };
            Equal(string.Join(",", expected), string.Join(",", ordered), "phase rank and time ordering");
            var atBoundary = BannerCatalog.Partition(new[] { upcomingSoon, openLate, endedRecent }, upcomingSoon.StartTimestamp).Banners;
            Check(atBoundary.Any(x => x.Label == "up-soon" && BannerCatalog.Describe(x, upcomingSoon.StartTimestamp).Phase == BannerPhase.Open), "clock rollover reclassifies same stat without rebuilding data");
            Equal("open-late", atBoundary[0].Label, "earliest ending open still first when upcoming becomes open");
        });

        Program.Run("banner: change signature includes classification as well as existing fields", () =>
        {
            string Sig(ProgressStat s) { var sb = new StringBuilder(); ProgressSignature.AppendStats(sb, new[] { s }); return sb.ToString(); }
            var baseline = Banner("同名", BannerPoolType.Character, Now - 1, Now + 10);
            var changedSection = Banner("同名", BannerPoolType.Character, Now - 1, Now + 10); changedSection.Section = ProgressSection.Activity;
            var changedType = Banner("同名", BannerPoolType.LightCone, Now - 1, Now + 10);
            Check(Sig(baseline) != Sig(changedSection), "moving section must refresh UI");
            Check(Sig(baseline) != Sig(changedType), "correcting type must refresh UI");
        });

        Program.Run("banner: Star Rail pools come only from the two explicit arrays, not names or sibling lists", () =>
        {
            var data = JsonNode.Parse("""
            {
              "act_list":[
                {"name":"角色卡池·其实只是活动","act_type":"ActivityTypeNone","act_status":"","time_info":{"start_ts":1799999900,"end_ts":1800000500}},
                {"name":"光锥祈愿宣传","act_type":"ActivityTypeNone","act_status":"","time_info":{"start_ts":1799999900,"end_ts":1800000500}}
              ],
              "challenge_list":[],
              "avatar_card_pool_list":[
                {"name":"角色池甲","time_info":{"start_ts":1799999900,"end_ts":1800000500}},
                {"name":"角色池乙·预告","time_info":{"start_ts":1800001000,"end_ts":1800002000}},
                {"name":"已结束角色池","time_info":{"start_ts":1799990000,"end_ts":1800000000}},
                {"name":"","time_info":{"start_ts":1799999900,"end_ts":1800000500}},
                {"name":"无结束","time_info":{"start_ts":1799999900}},
                {"name":"时间缺失","time_info":{}}
              ],
              "equip_card_pool_list":[
                {"name":"光锥池甲","time_info":{"start_ts":1799999900,"end_ts":1800000500}},
                {"name_mi18n":"光锥池乙·仅本地化名","time_info":{"start_ts":1800001000,"end_ts":1800003000}}
              ],
              "weapon_card_pool_list":[{"name":"不是已核实字段","time_info":{"start_ts":1799999900,"end_ts":1800000500}}],
              "card_pool_list":[{"name":"未知新结构不得猜","time_info":{"start_ts":1799999900,"end_ts":1800000500}}]
            }
            """);
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyStarRailEvents(data, events, Now);
            var banners = events.Where(BannerCatalog.IsBanner).ToList();
            Equal(6, banners.Count, "two character + two light cones + past-start/missing-end still open + both-times-missing unknown; expired/nameless/unknown-shape ignored");
            var charOpen = banners.Single(x => x.Label == "角色池甲");
            Equal(BannerPoolType.Character, charOpen.BannerType, "avatar array → character");
            Equal("角色卡池", charOpen.Period, "display period");
            Equal("开放中", charOpen.Detail, "open copy");
            Equal(Now - 100, charOpen.StartTimestamp, "start propagated");
            Equal(Now + 500, charOpen.EndTimestamp, "end propagated");
            Equal(ProgressKind.Status, charOpen.Kind, "no invented goal/reward");
            Equal("即将开始", banners.Single(x => x.Label == "角色池乙·预告").Detail, "upcoming copy");
            var cone = banners.Single(x => x.Label == "光锥池甲");
            Equal(BannerPoolType.LightCone, cone.BannerType, "equip array is LightCone, never Weapon");
            Equal("光锥卡池", cone.Period, "light cone period, not old weapon wording");
            Equal("开放中", cone.Detail, "cone open copy");
            var coneLocalized = banners.Single(x => x.Label == "光锥池乙·仅本地化名");
            Equal(BannerPoolType.LightCone, coneLocalized.BannerType, "name_mi18n fallback still uses array contract");
            var acts = events.Where(x => !BannerCatalog.IsBanner(x)).ToList();
            Equal(2, acts.Count, "ordinary activities retained in activity collection");
            Check(acts.All(x => x.Section == ProgressSection.Activity && x.BannerType == BannerPoolType.Unspecified), "activities mentioning banner words never promoted");
            Check(acts.All(x => x.Period == "活动"), "ordinary period unchanged");
            var split = BannerCatalog.Partition(events, Now);
            Equal(2, split.Activities.Count, "partition returns exactly ordinary acts");
            Equal(6, split.Banners.Count, "partition returns exactly explicit pools");
            Check(BannerCatalog.IsBanner(events.Single(x => x.Label == "无结束")), "missing end is kept with unknown timing, not dropped by label");
            Equal(BannerPhase.Open, BannerCatalog.Describe(events.Single(x => x.Label == "无结束"), Now).Phase, "already started with missing end is still open, never invented as ended/upcoming");
            Equal("开放中", events.Single(x => x.Label == "无结束").Detail, "stored detail agrees with catalog open");
            Equal(BannerPhase.Unknown, BannerCatalog.Describe(events.Single(x => x.Label == "时间缺失"), Now).Phase, "missing both times is unknown, not guessed active or expired");
            Equal("时间待确认", events.Single(x => x.Label == "时间缺失").Detail, "stored detail agrees with catalog unknown");
        });

        Program.Run("banner: Wu Wa resolver uses constrained official section contract, never substring guessing", () =>
        {
            Equal(BannerPoolType.Character, KuroAdapter.ResolveWuwaBannerType("events-side", "角色活动唤取"), "official character column");
            Equal(BannerPoolType.Character, KuroAdapter.ResolveWuwaBannerType("events-side", "  角色活动唤取  "), "outer whitespace tolerated");
            Equal(BannerPoolType.Weapon, KuroAdapter.ResolveWuwaBannerType("events-side", "武器活动唤取"), "official weapon column");
            foreach (var wrong in new[] { "角色养成", "限时角色活动唤取攻略", "角色活动唤取（复刻）", "全新武器活动唤取", "角色卡池", "角色", "武器", "", "   " })
                Equal(BannerPoolType.Unspecified, KuroAdapter.ResolveWuwaBannerType("events-side", wrong), "title must be exact column name: [" + wrong + "]");
            foreach (var wrongType in new[] { "", "hot-content-side", "Events-Side", "events_side", "events-side ", "notice" })
                Equal(BannerPoolType.Unspecified, KuroAdapter.ResolveWuwaBannerType(wrongType, "角色活动唤取"), "module type is part of contract: [" + wrongType + "]");
            Equal(BannerPoolType.Unspecified, KuroAdapter.ResolveWuwaBannerType("events-side", null), "null title stays ordinary");
            // Adapter sink audit: classification is stored once at ingestion; UI pure code reads enum only.
            var root = AppContext.BaseDirectory;
            while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) { var parent = Directory.GetParent(root); root = parent?.FullName ?? ""; }
            Check(root.Length > 0, "source root locatable for static contract audit");
            var kuro = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Adapters", "KuroAdapter.cs"));
            Check(kuro.Contains("Section = isBanner ? ProgressSection.Banner : ProgressSection.Activity", StringComparison.Ordinal), "Kuro sink writes explicit Section from resolver");
            Check(kuro.Contains("BannerType = bannerType", StringComparison.Ordinal), "Kuro sink writes resolved type");
            Check(!kuro.Contains("title.Contains(\"角色\"", StringComparison.Ordinal), "old substring classification removed");
            var catalog = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Models", "BannerCatalog.cs"));
            Check(!catalog.Contains(".Contains(", StringComparison.Ordinal) && !catalog.Contains("Period", StringComparison.Ordinal), "pure catalog does not inspect titles or Period");
            var adapterNames = Directory.GetFiles(Path.Combine(root, "src", "CheckinHub.Core", "Adapters"), "*.cs").Select(Path.GetFileName).OrderBy(x => x).ToArray();
            foreach (var adapter in new[] { "MiHoYoAdapter", "KuroAdapter" })
            {
                var source = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Core", "Adapters", adapter + ".cs"));
                Check(source.Contains("ProgressSection.Banner", StringComparison.Ordinal), adapter + " emits explicit banner enum");
            }
        });

        Program.Run("motion: resolve honors user off, system scale, power save, low-RAM priority", () =>
        {
            Equal(MotionPolicy.Off, MotionSpec.Resolve(false, 1f, false, false), "user off wins on flagship");
            Equal(MotionPolicy.Off, MotionSpec.Resolve(false, 1f, true, false), "user off even on low-RAM");
            foreach (var scale in new[] { 0f, 0.001f, -1f, float.NaN })
                Equal(MotionPolicy.Off, MotionSpec.Resolve(true, scale, false, false), "disabled/invalid animator scale: " + scale.ToString(CultureInfo.InvariantCulture));
            Equal(MotionPolicy.Full, MotionSpec.Resolve(true, 1f, false, false), "all green");
            Equal(MotionPolicy.Reduced, MotionSpec.Resolve(true, 1f, false, true), "battery saver");
            Equal(MotionPolicy.Reduced, MotionSpec.Resolve(true, 0.5f, false, false), "system asks to shorten animations");
            Equal(MotionPolicy.Reduced, MotionSpec.Resolve(true, 0.998f, false, false), "float below one");
            Equal(MotionPolicy.Full, MotionSpec.Resolve(true, 1.0001f, false, false), "normal float rounding above one stays full");
            Equal(MotionPolicy.LowEnd, MotionSpec.Resolve(true, 1f, true, false), "low-RAM device");
            Equal(MotionPolicy.LowEnd, MotionSpec.Resolve(true, 1f, true, true), "low-RAM + saver stays LowEnd");
            Equal(MotionPolicy.LowEnd, MotionSpec.Resolve(true, 0.5f, true, false), "low-RAM with shortened system scale stays LowEnd");
            Equal(MotionPolicy.Off, MotionSpec.Resolve(true, 0f, true, false), "system animations off still Off on low-RAM");
            Equal(MotionPolicy.Full, MotionSpec.Resolve(true, 2f, false, false), "slower developer scale still full budget; no inflation");
        });

        Program.Run("motion: durations, curves and choreography are bounded and intentionally asymmetric", () =>
        {
            Check(MotionSpec.PressInMs == 90 && MotionSpec.PressOutMs == 170 && MotionSpec.StateMs == 180, "feedback timing");
            Check(MotionSpec.PressOutMs > MotionSpec.PressInMs, "release softens instead of snapping at same speed");
            Check(MotionSpec.EnterMs < MotionSpec.PageEnterMs && MotionSpec.PageEnterMs <= 240, "local vs page hierarchy stays under quarter-second");
            Check(MotionSpec.EnterMs > MotionSpec.ExitMs && MotionSpec.EnterDistanceDp > MotionSpec.ExitDistanceDp, "exit faster and shorter than enter");
            Check(MotionSpec.BannerEnterMs == 220 && MotionSpec.StaggerStepMs == 36 && MotionSpec.StaggerMaxItems == 4, "banner priority/stagger tokens");
            Check((MotionSpec.StaggerMaxItems - 1) * (MotionSpec.StaggerStepMs + 4) + MotionSpec.BannerEnterMs <= 340, "four-card choreography bounded below 340ms to last settle");
            Check(MotionSpec.BrandIntroMs == 540 && MotionSpec.BrandIntroMs <= 600, "brand handoff stays brief");
            foreach (var curve in new[] { MotionSpec.Standard, MotionSpec.Enter, MotionSpec.Exit })
                Check(curve.X1 >= 0f && curve.X1 <= 1f && curve.X2 >= 0f && curve.X2 <= 1f && curve.Y1 >= 0f && curve.Y1 <= 1f && curve.Y2 >= 0f && curve.Y2 <= 1f, "no control point overshoots");
            static float Cubic(float t, float p1, float p2) { var u = 1f - t; return 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t; }
            Near(0.5f, Cubic(0.5f, MotionSpec.Standard.Y1, MotionSpec.Standard.Y2), 0.0001f, "standard midpoint");
            Check(Cubic(0.35f, MotionSpec.Enter.Y1, MotionSpec.Enter.Y2) > 0.5f, "enter leaves origin quickly / soft landing");
            Check(Cubic(0.5f, MotionSpec.Exit.Y1, MotionSpec.Exit.Y2) < 0.5f, "exit accelerates away instead of lingering");
            Check(MotionSpec.Exit.Y1 == 0f && MotionSpec.Enter.Y2 == 1f && MotionSpec.Standard.Y1 == 0f && MotionSpec.Standard.Y2 == 1f, "intent curves reviewed");
            Check(MotionSpec.PressScale > 0.96f && MotionSpec.PressScale < 1f && MotionSpec.ExitScale > MotionSpec.EnterScale, "micro compression only, no cheap bounce tokens");
        });

        Program.Run("motion: every non-full policy drops displacement, scaling, stagger and long tails", () =>
        {
            foreach (var policy in new[] { MotionPolicy.Off, MotionPolicy.Reduced, MotionPolicy.LowEnd })
            {
                var expectedCap = policy == MotionPolicy.Off ? 0 : 100;
                Check(!MotionSpec.AllowsMovement(policy), policy + " no movement");
                foreach (var plan in new[] { MotionSpec.EnterPlanFor(policy, 99, true), MotionSpec.BannerEnterPlanFor(policy, 99), MotionSpec.PageEnterPlanFor(policy), MotionSpec.ExitPlanFor(policy), MotionSpec.LaunchEnterPlanFor(policy) })
                {
                    Check(plan.DistanceDp == 0f && plan.Scale == 1f && plan.DelayMs == 0, policy + " strips travel/scale/delay");
                    Check(plan.DurationMs >= 0 && plan.DurationMs <= expectedCap, policy + " fade budget ≤ " + expectedCap);
                }
                Equal(0, MotionSpec.PressOutMsFor(policy), policy + " no extra press-out after release");
                Equal(policy == MotionPolicy.Reduced ? MotionSpec.BrandReduceMs : 0, MotionSpec.BrandAnimationMs(policy), policy + " brand intro budget");
                Check(MotionSpec.BrandAnimationMs(policy) <= 100, policy + " brand intro fits reduced/static budget");
                Equal(expectedCap == 0 ? 0 : 80, MotionSpec.BrandExitMs(policy), policy + " exit budget");
                Equal(expectedCap == 0 ? 0 : 100, MotionSpec.LaunchSettleMs(policy), policy + " content settle budget");
                Equal(MotionPolicy.Off == policy ? 0 : Math.Min(MotionSpec.StateMs, 100), MotionSpec.ControlMs(policy), policy + " state control budget");
            }
            Equal(0, MotionSpec.FadeMs(MotionPolicy.Off), "off is instantaneous");
            Equal(100, MotionSpec.FadeMs(MotionPolicy.LowEnd, 540), "low-end caps even a long full request");
            Equal(18, MotionSpec.FadeMs(MotionPolicy.Reduced, 18), "reduced never stretches a shorter animation");
            Equal(MotionSpec.ExitMs, MotionSpec.FadeMs(MotionPolicy.Full, MotionSpec.ExitMs), "full uses requested duration unchanged");
        });

        Program.Run("motion: full-tier budget uses small travel and bounded stagger; reset is intentional", () =>
        {
            var p = MotionSpec.EnterPlanFor(MotionPolicy.Full, 0, stagger: true);
            Equal(0, p.DelayMs, "first item leads");
            Equal(MotionSpec.EnterMs, p.DurationMs, "enter duration");
            Equal(8f, p.DistanceDp, "enter travel small");
            Equal(MotionSpec.ExitMs, MotionSpec.ExitPlanFor(MotionPolicy.Full).DurationMs, "exit budget");
            Check(MotionSpec.ExitPlanFor(MotionPolicy.Full).DistanceDp == 3f, "exit travel smaller");
            Equal(MotionSpec.EnterPlanFor(MotionPolicy.Full, 3, true).DelayMs, MotionSpec.EnterPlanFor(MotionPolicy.Full, 999, true).DelayMs, "stagger saturates at fourth item");
            Equal(108, MotionSpec.EnterPlanFor(MotionPolicy.Full, 999, true).DelayMs, "exact saturation delay");
            Equal(0, MotionSpec.EnterPlanFor(MotionPolicy.Full, 99, stagger: false).DelayMs, "refresh/update never replays stagger");
            Equal(0, MotionSpec.EnterPlanFor(MotionPolicy.Full, -5, stagger: true).DelayMs, "negative index clamped");
            var b0 = MotionSpec.BannerEnterPlanFor(MotionPolicy.Full, 0);
            var b3 = MotionSpec.BannerEnterPlanFor(MotionPolicy.Full, 3);
            var b99 = MotionSpec.BannerEnterPlanFor(MotionPolicy.Full, 99);
            Check(b0.DurationMs == 220 && b0.DelayMs == 0 && b0.DistanceDp == 10f && b0.Scale == 0.985f, "banner lead plan");
            Equal(120, b3.DelayMs, "three exposed steps ×40ms");
            Equal(b3, b99, "fifth onward arrives together");
            Equal(220 + 120, b3.DelayMs + b3.DurationMs, "last banner fully settles within 340ms");
            var page = MotionSpec.PageEnterPlanFor(MotionPolicy.Full);
            Equal(220, page.DurationMs, "page pace");
            Equal(6f, page.DistanceDp, "page travel on shared vertical axis");
            Equal(0f, page.Scale - 1f, "page uses continuity not zoom");
            Equal(0, MotionSpec.PageEnterPlanFor(MotionPolicy.Full).DelayMs, "page transition not staggered");
            var launch = MotionSpec.LaunchEnterPlanFor(MotionPolicy.Full);
            Equal(240, launch.DurationMs, "content settles after brand, slightly slower than page");
            Equal(6f, launch.DistanceDp, "same upward axis as brand exit and page entry");
            Equal(0f, launch.Scale - 1f, "no launch zoom");
            Check(MotionSpec.BrandExitMs(MotionPolicy.Full) < launch.DurationMs, "brand exits faster than content enters");
            Equal(540, MotionSpec.BrandAnimationMs(MotionPolicy.Full), "brand intro total");
        });
    }
}
