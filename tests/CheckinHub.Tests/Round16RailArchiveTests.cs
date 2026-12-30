using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.1：用户选定的 A 分段打卡轨状态矩阵、无障碍/绘制契约；抽卡长期档案跨实例/跨授权恢复与增量合并。</summary>
internal static class Round16RailArchiveTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected " + expected + ", got " + actual); }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }
    private static ProgressStat S(ProgressKind kind, int cur, int max, RewardClaim reward = RewardClaim.NotApplicable, bool completed = false, string label = "测试进度")
        => new() { Label = label, Kind = kind, Current = cur, Max = max, Reward = reward, Completed = completed };

    public static void Run(Action<string, Action> run)
    {
        run("R22 rail A reward matrix: truthful 0/partial/full, only explicit reward state colors claim, claimed keeps checks muted", () =>
        {
            var zero = S(ProgressKind.Reward, 0, 4, RewardClaim.Unknown, label: "每日委托");
            var p0 = ProgressRailPresenter.Build(zero);
            Equal(ProgressRailStyle.Segmented, p0.Style, "0/4 segmented"); Equal(4, p0.Units, "real denominator 4"); Equal(0, p0.FilledUnits, "zero filled"); Equal(0f, p0.Fraction, "0 fraction"); Check(p0.ShowCheckmarks, "checked units capability"); Check(!p0.IsRemaining, "not remaining"); Equal(ProgressRailState.Active, p0.State, "zero not complete");
            Equal("每日委托，进度 0/4，已填 0 格，共 4 格", ProgressRailPresenter.AccessibilityText(zero), "merged a11y for zero");
            foreach (var (cur, filled) in new[] { (1, 1), (2, 2), (3, 3) })
            {
                var partial = ProgressRailPresenter.Build(S(ProgressKind.Reward, cur, 4, RewardClaim.Unknown));
                Equal(ProgressRailStyle.Segmented, partial.Style, "partial segmented"); Equal(filled, partial.FilledUnits, "exactly current filled units"); Equal(4, partial.Units, "still four slots"); Equal(filled / 4f, partial.Fraction, "fraction real"); Equal(ProgressRailState.Active, partial.State, "partial is not completed nor claimable");
                Check(partial.ShowCheckmarks && !partial.ShowEndpoint, "segment checkmarks, never a fake endpoint"); Check(!ProgressStatusPresenter.IsFinished(S(ProgressKind.Reward, cur, 4, RewardClaim.Unknown)), "not dismissed");
            }
            var unknownFull = ProgressRailPresenter.Build(S(ProgressKind.Reward, 4, 4, RewardClaim.Unknown));
            Equal(4, unknownFull.FilledUnits, "full slots reflect count"); Equal(ProgressRailState.Active, unknownFull.State, "unknown claim at 4/4 must not become claimable or claimed"); Equal(ProgressTone.Accent, unknownFull.Tone, "no success reward claim claimed");
            var claimable = S(ProgressKind.Reward, 4, 4, RewardClaim.Claimable); var pc = ProgressRailPresenter.Build(claimable); var vc = ProgressStatusPresenter.Describe(claimable);
            Equal(ProgressRailState.Claimable, pc.State, "explicit claimable distinct"); Equal("可领取", vc.RightText, "existing right copy"); Equal("奖励待领取", vc.DetailSuffix, "existing detail copy"); Check(pc.ShowCheckmarks, "full checkmarks"); Check(pc.State != ProgressRailState.Claimed, "claimable not claimed");
            var claimed = S(ProgressKind.Reward, 4, 4, RewardClaim.Claimed); var pd = ProgressRailPresenter.Build(claimed); var vd = ProgressStatusPresenter.Describe(claimed);
            Equal(ProgressRailState.Claimed, pd.State, "explicit claimed state"); Equal(ProgressTone.Muted, pd.Tone, "claimed muted"); Equal(4, pd.FilledUnits, "claimed keeps real completed count"); Check(pd.ShowCheckmarks, "claimed still shows completion marks"); Equal("已领取", vd.RightText, "existing claimed copy"); Check(ProgressStatusPresenter.IsFinished(claimed), "claimed remains finished semantics");
            var absurd = ProgressRailPresenter.Build(S(ProgressKind.Reward, 99, 4, RewardClaim.Unknown)); Equal(4, absurd.FilledUnits, "overshoot clamps drawn slots"); Equal(1f, absurd.Fraction, "overshoot fills rail only");
            Check(ProgressRailPresenter.AccessibilityText(claimable).Contains("可领取", StringComparison.Ordinal), "a11y carries explicit status");
        });

        run("R22 rail A kinds: finished/cleared may fill from Completed, accumulation has no automatic claim, counter never checks, no-denominator draws nothing", () =>
        {
            var fin = S(ProgressKind.Finished, 0, 1, completed: true); var pf = ProgressRailPresenter.Build(fin);
            Equal(ProgressRailState.Reached, pf.State, "explicit Completed distinct"); Equal(1, pf.FilledUnits, "binary done fills its one unit"); Equal(ProgressRailStyle.Segmented, pf.Style, "one unit segmented"); Check(pf.ShowCheckmarks && !pf.ShowEndpoint, "small binary done gets check"); Equal(ProgressTone.Success, pf.Tone, "success tone inherited");
            var clear = S(ProgressKind.Cleared, 0, 3, completed: true); var pcl = ProgressRailPresenter.Build(clear); Equal(3, pcl.FilledUnits, "cleared Completed fills all three"); Equal(ProgressRailState.Reached, pcl.State, "cleared reaches rail state");
            var partialClear = ProgressRailPresenter.Build(S(ProgressKind.Cleared, 1, 3)); Equal(1, partialClear.FilledUnits, "not completed uses real progress"); Equal(ProgressRailState.Active, partialClear.State, "partial not called cleared");
            var acc = S(ProgressKind.Accumulation, 100, 100); var pa = ProgressRailPresenter.Build(acc); Equal(ProgressRailStyle.Continuous, pa.Style, "large accumulation continuous"); Equal(ProgressRailState.Reached, pa.State, "goal reached"); Equal(ProgressTone.Success, pa.Tone, "presenter success"); var va = ProgressStatusPresenter.Describe(acc); Equal("已达标", va.DetailSuffix, "only goal label"); Check(!va.DetailSuffix.Contains("领取", StringComparison.Ordinal), "does not auto claim"); Check(ProgressStatusPresenter.IsFinished(acc) == false, "still not finished reward");
            var smallAcc = ProgressRailPresenter.Build(S(ProgressKind.Accumulation, 2, 4)); Equal(ProgressRailStyle.Segmented, smallAcc.Style, "small accumulation countable"); Equal(2, smallAcc.FilledUnits, "only completed units filled"); Equal(ProgressRailState.Active, smallAcc.State, "partial active"); Equal("2/4", ProgressStatusPresenter.Describe(S(ProgressKind.Accumulation, 2, 4)).RightText, "fact ratio");
            var counter = S(ProgressKind.Counter, 3, 4); var pk = ProgressRailPresenter.Build(counter);
            Equal(ProgressRailStyle.Continuous, pk.Style, "counter is continuous even for small max"); Equal(0, pk.Units, "counter has no slots"); Equal(0.75f, pk.Fraction, "real count fraction"); Check(!pk.ShowCheckmarks && !pk.ShowEndpoint, "counter never uses checks or goal endpoints even at max"); Equal(ProgressRailState.Active, pk.State, "no reached semantics for counter"); Equal(ProgressRailState.Active, ProgressRailPresenter.Build(S(ProgressKind.Counter, 9, 4)).State, "over-limit count not goal"); Equal(1f, ProgressRailPresenter.Build(S(ProgressKind.Counter, 9, 4)).Fraction, "counter draw clamps only fraction"); Equal(ProgressTone.Accent, pk.Tone, "neutral text but accent bar inherited");
            foreach (var bad in new[] { S(ProgressKind.Reward, 2, 0), S(ProgressKind.Unknown, 2, 4), S(ProgressKind.Status, 1, 4), S(ProgressKind.Accumulation, 2, -1) })
            { var pb = ProgressRailPresenter.Build(bad); Equal(ProgressRailStyle.None, pb.Style, "no invented denominator/meaning"); Check(!pb.Visible && pb.Units == 0 && pb.FilledUnits == 0 && !pb.ShowCheckmarks && !pb.ShowEndpoint, "none draws nothing"); }
            Equal("x", ProgressRailPresenter.AccessibilityText(new ProgressStat { Label = "x", Kind = ProgressKind.Status }), "no fact no extra a11y claim");
        });

        run("R22 rail A quota: remaining 0..N is reversed semantics, no success green/checks/claims; large denominator uses proportional continuous endpoint only for explicit completion", () =>
        {
            var quota = S(ProgressKind.QuotaRemaining, 3, 4); var pq = ProgressRailPresenter.Build(quota);
            Equal(ProgressRailState.Remaining, pq.State, "remaining mode"); Equal(ProgressRailStyle.Segmented, pq.Style, "quota segmented"); Equal(4, pq.Units, "total opportunities"); Equal(3, pq.FilledUnits, "three still available not three used"); Equal(0.75f, pq.Fraction, "remaining fraction"); Check(pq.IsRemaining && !pq.ShowCheckmarks && !pq.ShowEndpoint, "remaining never gets completed ticks"); Equal("3/4", ProgressStatusPresenter.Describe(quota).RightText, "fact text preserved"); Check(ProgressStatusPresenter.Describe(quota).DetailSuffix.Contains("还可", StringComparison.Ordinal), "still available wording preserved");
            var none = ProgressRailPresenter.Build(S(ProgressKind.QuotaRemaining, 0, 4)); Equal(ProgressRailState.Remaining, none.State, "zero remaining is exhausted, not done"); Equal(0, none.FilledUnits, "zero visible usable cells"); Equal(ProgressTone.Accent, none.Tone, "not success even at zero"); Check(ProgressRailPresenter.AccessibilityText(S(ProgressKind.QuotaRemaining, 0, 4, label: "周本减半剩余")).Contains("剩余额度 0/4", StringComparison.Ordinal), "a11y describes remaining");
            var chances = S(ProgressKind.RewardChancesRemaining, 3, 3, label: "历战余响"); var pc = ProgressRailPresenter.Build(chances); Equal(ProgressRailState.Remaining, pc.State, "chances are remaining too"); Equal(3, pc.FilledUnits, "three chances all usable"); Check(!pc.ShowCheckmarks, "no reward-received ticks"); Equal("剩余 3/3", ProgressStatusPresenter.Describe(chances).RightText, "unchanged chances wording"); Equal(ProgressRailState.Remaining, ProgressRailPresenter.Build(S(ProgressKind.RewardChancesRemaining, 0, 3)).State, "exhausted chances not completed"); Equal(0, ProgressRailPresenter.Build(S(ProgressKind.RewardChancesRemaining, 0, 3)).FilledUnits, "zero chances draw zero solid cells"); Equal(ProgressTone.Accent, ProgressRailPresenter.Build(S(ProgressKind.RewardChancesRemaining, 0, 3)).Tone, "not success even if rewards exhausted");
            var continuousQuota = ProgressRailPresenter.Build(S(ProgressKind.RewardChancesRemaining, 7, 12)); Equal(ProgressRailStyle.Continuous, continuousQuota.Style, "large remaining continuous"); Equal(7f / 12f, continuousQuota.Fraction, "continuous remaining uses Current/Max"); Check(!continuousQuota.ShowEndpoint && !continuousQuota.ShowCheckmarks, "remaining continuous no endpoint");
            var large = ProgressRailPresenter.Build(S(ProgressKind.Reward, 3, 7)); Equal(ProgressRailStyle.Continuous, large.Style, "max>6 continuous"); Equal(0, large.Units, "no thirty tiny slots"); Equal(3f / 7f, large.Fraction, "proportional"); Check(!large.ShowCheckmarks && !large.ShowEndpoint, "incomplete large count has no reward endpoint"); Equal(0, ProgressRailPresenter.Build(S(ProgressKind.Reward, 0, 60, RewardClaim.Unknown)).FilledUnits, "large zero stays zero"); Equal(0f, ProgressRailPresenter.Build(S(ProgressKind.Reward, 0, 60, RewardClaim.Unknown)).Fraction, "large zero empty rail");
            var largeClaim = ProgressRailPresenter.Build(S(ProgressKind.Reward, 7, 7, RewardClaim.Claimable)); Check(largeClaim.ShowEndpoint && largeClaim.State == ProgressRailState.Claimable, "only explicit full reward gets endpoint"); Equal(ProgressRailStyle.Continuous, largeClaim.Style, "large reward still continuous");
            var largeDone = ProgressRailPresenter.Build(S(ProgressKind.Finished, 0, 8, completed: true)); Equal(1f, largeDone.Fraction, "Completed fills large rail"); Check(largeDone.ShowEndpoint, "finished full gets endpoint"); Check(!ProgressRailPresenter.Build(S(ProgressKind.Reward, 7, 7, RewardClaim.Unknown)).ShowEndpoint, "unknown claim full no reward endpoint"); Check(ProgressRailPresenter.Build(S(ProgressKind.Reward, 7, 7, RewardClaim.Claimed)).ShowEndpoint, "claimed full shows subdued endpoint");
        });

        run("R22 rail A Android contract: ordinary info row uses custom view, 5dp native bar gone, one-shot 200ms with reduced-motion fallback, gradient/ticks/remaining distinct, no click", () =>
        {
            var info = Source("src/CheckinHub.Android/MainActivity.Info.cs");
            Has(info, "var railPlan = ProgressRailPresenter.Build(stat, presentation, isEvent, startsFuture);", "row asks pure presenter");
            Has(info, "new ProgressRailView(this, railPlan,", "row draws custom rail");
            Has(info, "ProgressRailPresenter.AccessibilityText(stat, presentation, isEvent, startsFuture)", "row sets merged a11y description");
            HasNot(info, "var progress = BuildInfoProgress(stat.Current, stat.Max", "ordinary row no longer calls old native builder");
            Equal(0, info.Split("ProgressBarStyleHorizontal", StringSplitOptions.None).Length - 1, "v3.6.03 removes the last native horizontal progress style from info");
            Check(!info.Contains("BuildInfoProgress(stat.Current, stat.Max", StringComparison.Ordinal), "ordinary row never calls native bar");
            Check(info.Contains("ProgressRailStyle.Segmented ? ProgressRailView.SegmentedHeightDp : ProgressRailView.ContinuousHeightDp", StringComparison.Ordinal), "height follows mode");
            Check(info.Contains("private ResourceGaugeView BuildResourceGauge", StringComparison.Ordinal), "primary resource uses its own liquid gauge, not battle/native bars");
            Has(info, "var progress = new ResourceGaugeView(this, color) { Max = safeMax };", "resource gauge receives the existing semantic tint");
            var view = Source("src/CheckinHub.Android/Ui/ProgressRailView.cs");
            Has(view, "public const int SegmentedHeightDp = 20;", "segment height 20dp"); Has(view, "public const int ContinuousHeightDp = 12;", "continuous height 12dp"); Equal(6, ProgressRailPresenter.MaxSegmentedUnits, "unit cap is six");
            Has(view, "animator.SetDuration(200);", "200ms one-shot entrance"); Has(view, "if (!UiKit.MotionEnabled || UiKit.LowEndDevice)", "reduced motion/low-end direct final"); Has(view, "!_plan.ShowCheckmarks || _plan.IsRemaining", "quota never tick"); Has(view, "_fill.Color = Palette.Info;", "remaining uses blue info not success"); Has(view, "_tick.Color = _plan.State == ProgressRailState.Claimed ? Palette.Surface : Palette.AccentInk;", "claimed ticks subdued but visible"); Has(view, "new LinearGradient(0f, 0f, w, 0f, start, end, Shader.TileMode.Clamp!)", "two-color gradient API24 safe"); Has(view, "_plan.State is ProgressRailState.Reached or ProgressRailState.Claimable", "only explicit achieved/claimable gets brighter gradient"); Has(view, "_fill.Color = Palette.InkAlpha(18);", "empty individual slots remain visible on track"); Has(view, "DrawLine(", "vector check marks, no new image glyph"); Has(view, "if (_plan.Style == ProgressRailStyle.Segmented)", "mode dispatch"); HasNot(view, "SetOnClick", "information rail is not a fake button"); HasNot(view, "SetOnTouchListener", "no new touch target"); HasNot(view, "Repeat", "no breathing/looping animation"); HasNot(view, "ObjectAnimator", "single value reveal only");
        });

        run("R23 gacha archive: export all games/all UIDs is secret-free, reimport into fresh storage restores long-term records without any live credential", () =>
        {
            var a = TempDir(); var b = TempDir();
            try
            {
                var srcStore = new GachaRecordStore(a);
                var genshinA = Stored("genshin", "100000001", Rec("1000000000000000001", "301", "迪卢克", "角色", 5, "2025-01-02 03:04:05", "10000033"), Rec("1000000000000000002", "301", "天空之刃", "武器", 5, "2025-01-02 03:05:05", "12502"));
                var genshinB = Stored("genshin", "100000002", Rec("1000000000000000003", "302", "天空之翼", "武器", 5, "2025-02-02 03:04:05", "12502"));
                var hsr = Stored("hsr", "100000003", Rec("1000000000000000004", "11", "姬子", "角色", 5, "2025-03-02 03:04:05", "1003"));
                var zzz = Stored("zzz", "100000004", Rec("1000000000000000005", "2001", "丽娜", "代理人", 4, "2025-04-02 03:04:05", "1011"));
                var wuwa = Stored("wuwa", "100000005", WuRec("1", "吟霖", "角色", 5, "2025-05-02 03:04:05", "1104"), WuRec("1", "奇幻变奏", "武器", 4, "2025-05-02 03:05:05", "2101"));
                var arknights = Stored("arknights", "100000001", Rec("ark:1794212800000:1", "normal_1", "旧干员", "角色", 6, "2026-12-01 12:00:00", "char_old"), Rec("ark:1794212800000:2", "normal_1", "五星干员", "角色", 5, "2026-12-01 12:00:00", "char_five"));
                arknights.Records[0].Id = "ark:1794212800000:1"; arknights.Records[1].Id = "ark:1794212800000:2";
                var endfield = Stored("endfield", "123456789", Rec("ef:c:1794212800000:3", "special_1_1_1", "免费六星测试", "角色", 6, "2026-12-01 12:00:00", "chr_test"), Rec("ef:w:1794212800000:4", "wpn_1", "测试武器", "武器", 5, "2026-12-01 12:00:00", "wpn_test"));
                endfield.Records[0].Id = "ef:c:1794212800000:3"; endfield.Records[0].IsFree = true; endfield.Records[0].PoolVersion = 4; endfield.Records[1].Id = "ef:w:1794212800000:4";
                foreach (var d in new[] { genshinA, genshinB, hsr, zzz, wuwa, arknights, endfield }) srcStore.Save(d);
                var svc = new GachaService(srcStore, null);
                Check(svc.HasLocalArchive(), "has archive");
                var exportedAt = new DateTimeOffset(2026, 12, 27, 8, 0, 0, TimeSpan.FromHours(8));
                var json = svc.ExportArchiveJson(exportedAt);
                Check(json.Contains("\"format\":\"checkinhub-gacha-archive\"", StringComparison.Ordinal) && json.Contains("\"schema\":1", StringComparison.Ordinal), "own explicit format/schema");
                Check(json.Contains("\"exportedAt\":\"2026-12-27T08:00:00+08:00\"", StringComparison.Ordinal), "snapshot time retained");
                foreach (var key in GachaGameCatalog.GameKeys) Check(json.Contains("\"gameKey\":\"" + key + "\"", StringComparison.Ordinal), "all six games exported: " + key);
                Check(json.Contains("100000001", StringComparison.Ordinal) && json.Contains("100000002", StringComparison.Ordinal), "all UIDs of one game exported");
                Check(!json.Contains("authkey", StringComparison.OrdinalIgnoreCase) && !json.Contains("record_id", StringComparison.OrdinalIgnoreCase) && !json.Contains("http", StringComparison.OrdinalIgnoreCase) && !json.Contains("cookie", StringComparison.OrdinalIgnoreCase) && !json.Contains("stoken", StringComparison.OrdinalIgnoreCase), "archive contains no credentials or source links");
                Check(!json.Contains("Complete", StringComparison.OrdinalIgnoreCase) && !json.Contains("updatedAt", StringComparison.OrdinalIgnoreCase), "snapshot does not inherit server-full proof or pretend refresh time");
                var parsed = GachaFileImport.Parse(json);
                Check(parsed.Ok, "own archive parse ok: " + parsed.Error); Equal(GachaArchiveFormat.DisplayName, parsed.Format, "own format not called UIGF"); Equal(7, parsed.Sets.Count, "seven game-UID sets"); Equal(0, parsed.SkippedRecords, "nothing skipped");
                // 新目录代表换机/卸载后恢复，而且 GachaService 没有网络凭据也不能联网；导入仍必须成功。
                var dstStore = new GachaRecordStore(b); var rest = new GachaService(dstStore, null); var outcomes = rest.ImportExternal(parsed);
                Equal(7, outcomes.Count, "seven restored sets"); Equal(11, outcomes.Sum(o => o.TotalCount), "all eleven records restored"); Equal(11, outcomes.Sum(o => o.AddedCount), "all new in fresh store");
                var reloaded = new GachaService(new GachaRecordStore(b), null); Equal(11, reloaded.Store.LoadAll().Sum(d => d.Records.Count), "new service sees restored records");
                var wAgain = reloaded.LoadLatestSummary("wuwa"); Check(wAgain != null && wAgain.TotalPulls == 2 && wAgain.TopCount == 1, "restored Wuwa analyzed from archive, not treated as UIGF");
                Equal("100000005", wAgain!.Uid, "uid retained from set not trusted per record");
                var gA = new GachaRecordStore(b).Load("genshin", "100000001"); var gB = new GachaRecordStore(b).Load("genshin", "100000002"); Check(gA != null && gA.Records.Count == 2 && gB != null && gB.Records.Count == 1, "both UIDs kept separate");
                Check(new FileInfo(Path.Combine(b, "wuwa-100000005.json")).Length > 0, "restored Wuwa lives in ordinary durable store file");
                var eRestored = new GachaRecordStore(b).Load("endfield", "123456789"); Check(eRestored != null && eRestored.Records.Count == 2 && eRestored.Records.Any(r => r.IsFree && r.PoolVersion == 4 && r.Id == "ef:c:1794212800000:3"), "restored Endfield keeps free marker/version and Skland identity");
            }
            finally { TryDelete(a); TryDelete(b); }
        });

        run("R23 gacha archive merge: old age never expires readable data; new snapshots add records and dedupe, repeated imports idempotent, no truncation on partial snapshot", () =>
        {
            var dir = TempDir();
            try
            {
                var store = new GachaRecordStore(dir); var svc = new GachaService(store, null);
                var old = Stored("hsr", "100000003", Rec("1000000000000000004", "11", "姬子", "角色", 5, "2025-03-02 03:04:05", "1003"), Rec("1000000000000000005", "11", "三月七", "角色", 4, "2025-03-02 03:05:05", "1002")); old.UpdatedAt = DateTimeOffset.Now.AddYears(-12); store.Save(old);
                Equal(2, svc.LoadLatestSummary("hsr")!.TotalPulls, "ancient snapshot still readable, no TTL");
                var newer = Stored("hsr", "100000003", Rec("1000000000000000004", "11", "姬子", "角色", 5, "2025-03-02 03:04:05", "1003"), Rec("1000000000000000005", "11", "三月七", "角色", 4, "2025-03-02 03:05:05", "1002"), Rec("1000000000000000006", "11", "丹恒", "角色", 4, "2025-03-03 03:05:05", "1001"));
                var first = GachaFileImport.Parse(GachaArchiveFormat.Serialize(new[] { newer }, DateTimeOffset.Now)); Check(first.Ok, first.Error); var o1 = svc.ImportExternal(first);
                Equal(1, o1.Single().AddedCount, "only genuinely new id added"); Equal(3, o1.Single().TotalCount, "old two kept plus new");
                var again = svc.ImportExternal(first); Equal(0, again.Single().AddedCount, "repeat idempotent"); Equal(3, again.Single().TotalCount, "no duplicates"); Equal(3, store.Load("hsr", "100000003")!.Records.Count, "same persisted count");
                var partialSnapshot = Stored("hsr", "100000003", Rec("1000000000000000006", "11", "丹恒", "角色", 4, "2025-03-03 03:05:05", "1001"));
                var pp = svc.ImportExternal(GachaFileImport.Parse(GachaArchiveFormat.Serialize(new[] { partialSnapshot }, DateTimeOffset.Now))); Equal(0, pp.Single().AddedCount, "partial snapshot adds none"); Equal(3, pp.Single().TotalCount, "partial snapshot must never truncate earlier records");
                var wuDir = TempDir(); try
                {
                    var ws = new GachaRecordStore(wuDir); var wsvc = new GachaService(ws, null);
                    var w1 = Stored("wuwa", "100000005", WuRec("1", "吟霖", "角色", 5, "2025-05-02 03:04:05", "1104"), WuRec("1", "奇幻变奏", "武器", 4, "2025-05-02 03:05:05", "2101"));
                    ws.Save(w1); var wgrow = Stored("wuwa", "100000005", WuRec("1", "吟霖", "角色", 5, "2025-05-02 03:04:05", "1104"), WuRec("1", "奇幻变奏", "武器", 4, "2025-05-02 03:05:05", "2101"), WuRec("1", "今汐", "角色", 5, "2025-05-03 03:04:05", "1305"));
                    var wp = GachaFileImport.Parse(GachaArchiveFormat.Serialize(new[] { wgrow }, DateTimeOffset.Now)); Check(wp.Ok, wp.Error); var wo = wsvc.ImportExternal(wp).Single(); Equal(1, wo.AddedCount, "Wuwa adds genuinely new record"); Equal(3, wo.TotalCount, "Wuwa keeps previous two plus new"); Equal(0, wsvc.ImportExternal(wp).Single().AddedCount, "Wuwa repeat idempotent"); Equal(3, ws.Load("wuwa", "100000005")!.Records.Count, "Wuwa count persisted");
                    var wpartial = Stored("wuwa", "100000005", WuRec("1", "今汐", "角色", 5, "2025-05-03 03:04:05", "1305")); wsvc.ImportExternal(GachaFileImport.Parse(GachaArchiveFormat.Serialize(new[] { wpartial }, DateTimeOffset.Now))); Equal(3, ws.Load("wuwa", "100000005")!.Records.Count, "Wuwa partial snapshot never truncates");
                } finally { TryDelete(wuDir); }
            }
            finally { TryDelete(dir); }
        });

        run("R23 gacha archive validation and Android wiring: unsupported/malformed rejected or skipped; export only user-selected document, no permission, Wuwa file route surfaced", () =>
        {
            Check(!GachaFileImport.Parse("{\"format\":\"checkinhub-gacha-archive\",\"schema\":2,\"sets\":[]} ").Ok, "future schema rejected rather than guessed");
            var bad = GachaFileImport.Parse("{\"format\":\"checkinhub-gacha-archive\",\"schema\":1}"); Check(!bad.Ok && bad.Error.Contains("sets", StringComparison.Ordinal), "missing sets explicit error");
            var badSet = GachaFileImport.Parse("{\"format\":\"checkinhub-gacha-archive\",\"schema\":1,\"sets\":[{\"gameKey\":\"wuwa\",\"uid\":\"not uid\",\"records\":[{\"id\":\"\",\"poolType\":\"1\",\"name\":\"x\",\"itemType\":\"角色\",\"rank\":5,\"time\":\"2025-01-01 00:00:00\",\"resourceId\":\"x\"}]}]}" ); Check(!badSet.Ok, "invalid UID never becomes a filename/store key");
            var mixed = GachaFileImport.Parse("{\"format\":\"checkinhub-gacha-archive\",\"schema\":1,\"sets\":[{\"gameKey\":\"wuwa\",\"uid\":\"100000005\",\"records\":[{\"id\":\"\",\"poolType\":\"1\",\"name\":\"吟霖\",\"itemType\":\"角色\",\"rank\":5,\"time\":\"2025-05-02 03:04:05\",\"resourceId\":\"1104\"},{\"id\":\"\",\"poolType\":\"1\",\"name\":\"损坏无时间\",\"itemType\":\"角色\",\"rank\":5,\"time\":\"yesterday\",\"resourceId\":\"x\"}]}]}"); Check(mixed.Ok && mixed.SkippedRecords == 1 && mixed.Sets.Single().Records.Count == 1, "bad record skipped with count, valid archive record kept");
            var notUigf = GachaFileImport.Parse("{\"info\":{\"version\":\"4.2\"},\"wuwa\":[{\"uid\":\"100000005\",\"list\":[]}]}"); Check(!notUigf.Ok, "own archive is not mislabeled as UIGF Wuwa standard");
            var android = Source("src/CheckinHub.Android/MainActivity.GachaFile.cs"); var ui = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(android, "new Intent(Intent.ActionCreateDocument)", "system picker chooses backup file"); Has(android, "OpenOutputStream(uri, \"wt\")", "writes only to returned user-chosen uri"); Has(android, "CheckinHub-gacha-archive-", "recognizable backup filename"); HasNot(android, "RequestLegacyExternalStorage", "no broad storage switch"); HasNot(android, "WRITE_EXTERNAL_STORAGE", "no new storage permission");
            Has(ui, "var archiveImportsOnly = rule.GameKey == \"wuwa\";", "Wuwa now has offline archive import route"); Has(ui, "\"导出本机抽卡档案（长期备份）\"", "export action is visible to users with records"); Has(ui, "过期的是链接授权；读取后的记录长期保存在本机，不受链接过期影响。", "link expiry copy separates credential from stored data"); Has(ui, "StartGachaArchiveExport();", "button wired"); Has(ui, "不保存链接", "local archive states no credential retention"); Has(android, "确认后才按游戏和 UID 追加合并、按记录去重，不覆盖或删除已有历史。", "preview confirms persistence boundaries"); Has(android, "文件不含授权链接或登录态，可长期保存", "export confirms secret-free long-term copy");
            var store = Source("src/CheckinHub.Core/Services/GachaRecordStore.cs"); Has(store, "public List<GachaStoredData> LoadAll()", "backup includes every stored UID"); HasNot(store, "Remove(", "archive operations never delete local records");
            var svc = Source("src/CheckinHub.Core/Services/GachaService.cs"); Has(svc, "rule.AuthKind == \"wuwa\" ? MergeWuwa(stored.Records, incoming)", "Wuwa merge preserved");
            Has(svc, ": rule.AuthKind == \"skland\" ? MergeSkland(stored.Records, incoming)", "Skland archive merge preserves new provenance fields");
            Has(svc, ": MergeMiHoYo(stored.Records, incoming);", "MiHoYo merge preserved"); Has(svc, "=> GachaArchiveFormat.Serialize(_store.LoadAll(), exportedAt);", "export produces record-only envelope");
        });
    }
    private static string TempDir() => Path.Combine(Path.GetTempPath(), "checkinhub-r22-archive-" + Guid.NewGuid().ToString("N"));
    private static void TryDelete(string dir) { try { Directory.Delete(dir, true); } catch { } }
    private static GachaRecord Rec(string id, string pool, string name, string type, int rank, string time, string resource)
        => new() { Id = id, PoolType = pool, Name = name, ItemType = type, Rank = rank, Time = time, ResourceId = resource };
    private static GachaRecord WuRec(string pool, string name, string type, int rank, string time, string resource)
        => Rec(string.Empty, pool, name, type, rank, time, resource);
    private static GachaStoredData Stored(string game, string uid, params GachaRecord[] rows)
        => new() { GameKey = game, Uid = uid, UpdatedAt = DateTimeOffset.Now, Records = rows.ToList() };
}