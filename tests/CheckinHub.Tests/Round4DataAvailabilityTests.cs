using System.Reflection;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Tests;

/// <summary>
/// Round 4 offline regressions over sanitized third-party/public response shapes.
/// No network, credentials, cookies, tokens, or user identifiers are used.
/// </summary>
internal static class Round4DataAvailabilityTests
{
    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
    }

    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    private static void Invoke(Type type, string method, params object?[] args)
    {
        var info = type.GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("method not found: " + method);
        try { info.Invoke(null, args); }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw new InvalidOperationException(method + " threw: " + ex.InnerException.Message, ex.InnerException);
        }
    }

    private static JsonObject Load(string name)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
        return JsonNode.Parse(File.ReadAllText(path))?.AsObject()
            ?? throw new InvalidOperationException("fixture is not an object: " + path);
    }

    private static JsonArray Arr(string json) => JsonNode.Parse(json)?.AsArray()
        ?? throw new InvalidOperationException("test array is invalid");

    private static ApiResponse Response(string body) => new() { StatusCode = 200, Body = body };

    private static GameInfoSnapshot Genshin(JsonObject data)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(MiHoYoAdapter), "ParseGenshinNote", data, snapshot);
        return snapshot;
    }

    private static GameInfoSnapshot StarRail(JsonObject data)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(MiHoYoAdapter), "ParseStarRailNote", data, snapshot);
        return snapshot;
    }

    private static GameInfoSnapshot Zzz(JsonObject data)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(MiHoYoAdapter), "ParseZzzNote", data, snapshot);
        return snapshot;
    }

    private static GameInfoSnapshot Wuwa(JsonObject data)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(KuroAdapter), "ParseWuwaWidget", data, snapshot);
        return snapshot;
    }

    private static GameInfoSnapshot Arknights(JsonObject root)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(SklandAdapter), "ParseArknightsInfo", Response(root.ToJsonString()), snapshot);
        return snapshot;
    }

    private static GameInfoSnapshot Endfield(JsonObject root)
    {
        var snapshot = new GameInfoSnapshot();
        Invoke(typeof(SklandAdapter), "ParseEndfieldDetail", Response(root.ToJsonString()), snapshot);
        return snapshot;
    }

    private static ProgressStat Find(GameInfoSnapshot snapshot, string label, bool isEvent = false)
    {
        var rows = (isEvent ? snapshot.Events : snapshot.Activities).Where(a => a.Label == label).ToList();
        if (rows.Count != 1) throw new InvalidOperationException($"expected one row [{label}], got {rows.Count}");
        return rows[0];
    }

    private static List<ProgressStat> StartsWith(GameInfoSnapshot snapshot, string prefix, bool isEvent = false)
        => (isEvent ? snapshot.Events : snapshot.Activities).Where(a => a.Label.StartsWith(prefix, StringComparison.Ordinal)).ToList();

    private static ProgressPresentation Show(ProgressStat stat) => ProgressStatusPresenter.Describe(stat);

    private static void CheckOpaque(ProgressStat stat, string what)
    {
        var view = Show(stat);
        Equal("", view.RightText, what + " must not show a numeric ratio");
        Equal("", view.DetailSuffix, what + " must not infer a completion/action suffix");
        Check(!ProgressStatusPresenter.IsFinished(stat), what + " must not be classified finished");
    }

    public static void Run()
    {
        RunGenshin();
        RunStarRail();
        RunZzz();
        RunWuwa();
        RunArknights();
        RunEndfield();
    }

    private static void RunGenshin()
    {
        Program.Run("Genshin: published expeditions[] sample yields one factual row per listed dispatch", () =>
        {
            var snapshot = Genshin(Load("genshin-note-expeditions.json"));
            var rows = StartsWith(snapshot, "探索派遣 #");
            Equal(2, rows.Count, "one child per returned expedition");
            var first = rows[0];
            Equal("探索派遣 #1", first.Label, "first positional label");
            Equal(ProgressKind.Status, first.Kind, "Ongoing is status, not finished");
            Check(!first.Completed, "Ongoing is not complete");
            Equal("https://example.invalid/avatars/genshin-1.png", first.IconUrl, "real character-side icon URL");
            Check(first.Detail.Contains("status=Ongoing"), "raw status visible");
            Check(first.Detail.Contains("剩余 14 小时 7 分"), "duration derived from remained_time");
            Check(first.Detail.Contains("预计") && first.Detail.Contains("推算"), "estimated completion is labelled as inference from remaining seconds");
            Check(!first.Detail.Contains("可领取"), "Ongoing never suggests a claim");
            var second = rows[1];
            Equal("https://example.invalid/avatars/genshin-2.png", second.IconUrl, "second icon stays on its own row");
            Check(second.Detail.Contains("剩余 32 分钟"), "distinct per-dispatch timer preserved");
            Check(!second.Detail.Contains("14 小时"), "one dispatch timer is not copied to another");
            var summary = Find(snapshot, "探索派遣");
            Equal(ProgressKind.Accumulation, summary.Kind, "known statuses aggregate as progress");
            Equal(0, summary.Current, "no expedition is Finished");
            Equal(5, summary.Max, "capacity from max_expedition_num");
            Equal(RewardClaim.NotApplicable, summary.Reward, "no inferred reward availability");
            Check(!summary.Completed && !ProgressStatusPresenter.IsFinished(summary), "known Ongoing not complete");
            Equal("0/5", Show(summary).RightText, "finite list status summary ratio");
            Equal("", Show(summary).DetailSuffix, "no reward suffix");
            Check(summary.Detail.Contains("最近 32 分钟") && summary.Detail.Contains("后完成"), "earliest known timer selected");
        });

        Program.Run("Genshin: explicit Finished is independent of its timer and marks only that row completed", () =>
        {
            var data = Load("genshin-note-expeditions.json");
            var expeditions = data["expeditions"]!.AsArray();
            expeditions[0]!.AsObject()["status"] = JsonValue.Create("Finished");
            expeditions[0]!.AsObject()["remained_time"] = JsonValue.Create("0");
            var snapshot = Genshin(data);
            var rows = StartsWith(snapshot, "探索派遣 #");
            Equal(ProgressKind.Finished, rows[0].Kind, "Finished child kind");
            Check(rows[0].Completed && ProgressStatusPresenter.IsFinished(rows[0]), "Finished child is finished, not claimed");
            Check(rows[0].Detail.Contains("status=Finished") && rows[0].Detail.Contains("remained_time=0"), "raw Finished evidence retained");
            Equal(ProgressKind.Status, rows[1].Kind, "sibling remains ongoing");
            Check(!rows[1].Completed, "sibling unaffected");
            var summary = Find(snapshot, "探索派遣");
            Equal(1, summary.Current, "aggregate counts listed Finished only");
            Equal(5, summary.Max, "aggregate max remains real capacity");
            Equal(RewardClaim.Claimable, summary.Reward, "existing claimable summary semantics retained");
            Equal("1/5", Show(summary).RightText, "factual known-status ratio");
            Equal("已有可领取奖励", Show(summary).DetailSuffix, "claimable wording retained");
            Check(!ProgressStatusPresenter.IsFinished(summary), "claimable is not already claimed");
        });

        Program.Run("Genshin: unknown/missing statuses and zero/negative/missing timers never fabricate Finished or a ratio", () =>
        {
            var data = Load("genshin-note-expeditions.json");
            data["expeditions"] = Arr("""
                [
                  {"status":"Finished","remained_time":"-1","avatar_side_icon":"https://example.invalid/avatars/gi-f.png"},
                  {"status":"Ongoing","remained_time":"0","avatar_side_icon":"https://example.invalid/avatars/gi-o0.png"},
                  {"status":"Ongoing","remained_time":-5,"avatar_side_icon":"https://example.invalid/avatars/gi-oneg.png"},
                  {"status":"Ongoing"},
                  {"status":"Paused","remained_time":777}
                ]
                """);
            var snapshot = Genshin(data);
            var rows = StartsWith(snapshot, "探索派遣 #");
            Equal(5, rows.Count, "one row per entry, including unknown shapes");
            Equal(ProgressKind.Finished, rows[0].Kind, "explicit Finished remains the sole finished row even with negative timer");
            Check(rows[0].Completed, "explicit finished");
            Equal(ProgressKind.Status, rows[1].Kind, "Ongoing with zero time is still not Finished");
            Check(rows[1].Detail.Contains("剩余 0 秒") && rows[1].Detail.Contains("待同步"), "zero timer is waiting for synchronization");
            Check(!rows[1].Completed, "zero timer does not complete");
            Equal(ProgressKind.Status, rows[2].Kind, "negative timer is not completion");
            Check(rows[2].Detail.Contains("remained_time") && rows[2].Detail.Contains("无效"), "raw invalid timer visible");
            Check(rows[3].Kind == ProgressKind.Status && !rows[3].Completed, "missing timer stays unknown");
            Check(rows[3].Detail.Contains("未返回 remained_time") && rows[3].Detail.Contains("头像未返回"), "missing countdown and icon are named, not invented");
            Check(rows[4].Kind == ProgressKind.Status && !rows[4].Completed, "unrecognised status is not finished");
            Check(rows[4].Detail.Contains("Paused") && rows[4].Detail.Contains("未推断完成状态"), "raw unknown status shown conservatively");
            var summary = Find(snapshot, "探索派遣");
            Equal(ProgressKind.Status, summary.Kind, "mixed unknown statuses prevent aggregate ratio");
            CheckOpaque(summary, "Genshin mixed-status summary");
            Check(summary.Detail.Contains("共 5 条") && summary.Detail.Contains("Finished 1 条") && summary.Detail.Contains("Ongoing 3 条") && summary.Detail.Contains("状态未识别 1 条"), "summary reports observed buckets, not overall completion rate");
            Check(summary.Detail.Contains("不推断整体完成比例"), "aggregate explicitly refuses extrapolation");
        });

        Program.Run("Genshin: missing/null expeditions and real empty list are distinct and never become zero of capacity", () =>
        {
            var missing = Load("genshin-note-expeditions.json");
            missing.Remove("expeditions");
            var missingSnapshot = Genshin(missing);
            Equal(0, StartsWith(missingSnapshot, "探索派遣 #").Count, "missing array yields no child rows");
            var ms = Find(missingSnapshot, "探索派遣");
            Equal(ProgressKind.Status, ms.Kind, "missing array is opaque status");
            CheckOpaque(ms, "Genshin missing expeditions");
            Equal(RewardClaim.NotApplicable, ms.Reward, "missing does not infer claim");
            Check(ms.Detail.Contains("未返回派遣明细") && ms.Detail.Contains("无法确认"), "missing detail names unavailable array");
            Check(!ms.Detail.Contains("expeditions=[]"), "missing is not reported as returned empty");

            var nul = Load("genshin-note-expeditions.json");
            nul["expeditions"] = null;
            var ns = Find(Genshin(nul), "探索派遣");
            Equal(ProgressKind.Status, ns.Kind, "null array is opaque status");
            CheckOpaque(ns, "Genshin null expeditions");
            Check(ns.Detail.Contains("未返回派遣明细"), "null is unavailable, not an empty result");

            var empty = Load("genshin-note-expeditions.json");
            empty["expeditions"] = new JsonArray();
            var es = Find(Genshin(empty), "探索派遣");
            Equal(ProgressKind.Status, es.Kind, "returned empty list is status, not 0/5 progress");
            CheckOpaque(es, "Genshin empty expeditions");
            Check(es.Detail.Contains(" expeditions=[]（0 条）") && es.Detail.Contains("派遣上限 5"), "returned zero entries and capacity kept separate");
            Check(es.Detail.Contains("未据此推断实际进度"), "empty list does not assert real progress zero of capacity");
        });

        Program.Run("Genshin: explicit list drives denominator when capacity is absent or smaller", () =>
        {
            var data = Load("genshin-note-expeditions.json");
            data.Remove("max_expedition_num");
            var noCapacity = Find(Genshin(data), "探索派遣");
            Equal(2, noCapacity.Max, "returned list count used when capacity missing");
            Equal(0, noCapacity.Current, "only known statuses counted");
            Equal("0/2", Show(noCapacity).RightText, "factual listed denominator");

            var lower = Load("genshin-note-expeditions.json");
            lower["max_expedition_num"] = JsonValue.Create(1);
            var bounded = Find(Genshin(lower), "探索派遣");
            Equal(2, bounded.Max, "capacity is never used to truncate explicit rows");
            Equal("0/2", Show(bounded).RightText, "listed rows retained");
        });
    }
    private static void RunStarRail()
    {
        Program.Run("Star Rail: schema-shaped expeditions[] exposes name, avatars, remaining_time and status per entry", () =>
        {
            var snapshot = StarRail(Load("hsr-note-expeditions.json"));
            var rows = StartsWith(snapshot, "探索派遣 · ");
            Equal(3, rows.Count, "one named row per returned expedition");
            var first = rows[0];
            Equal("探索派遣 · 离垢清净", first.Label, "dispatch name retained");
            Equal(ProgressKind.Status, first.Kind, "Ongoing row is status");
            Check(!first.Completed, "Ongoing is not complete");
            Equal("https://example.invalid/avatars/hsr-a.png", first.IconUrl, "first real avatar URL becomes row icon");
            Check(first.Detail.Contains("status=Ongoing"), "status visible");
            Check(first.Detail.Contains("剩余 ") && first.Detail.Contains("推算"), "remaining_time drives a labelled completion estimate");
            Check(first.Detail.Contains("avatars 2 个"), "both returned avatars counted");
            Check(!first.Detail.Contains("remained_time"), "Star Rail uses its own remaining_time field name");
            var second = rows[1];
            Equal("探索派遣 · 阿卡夏记录", second.Label, "second named dispatch kept separate");
            Equal(ProgressKind.Finished, second.Kind, "explicit Finished child kind");
            Check(second.Completed && ProgressStatusPresenter.IsFinished(second), "Finished is terminal progress without inventing a claim");
            Check(second.Detail.Contains("status=Finished") && second.Detail.Contains("remaining_time=0"), "raw Finished and timer retained");
            Equal("https://example.invalid/avatars/hsr-c.png", second.IconUrl, "second row's own avatar");
            var third = rows[2];
            Equal("探索派遣 · 实验报告", third.Label, "third name");
            Equal("https://example.invalid/avatars/hsr-d.png", third.IconUrl, "third row's own icon");
            Check(!third.Completed && third.Kind == ProgressKind.Status, "short timer still Ongoing");
            var summary = Find(snapshot, "探索派遣");
            Equal(ProgressKind.Accumulation, summary.Kind, "known statuses aggregate");
            Equal(1, summary.Current, "only explicit Finished counted");
            Equal(3, summary.Max, "count of returned detailed rows, not ambiguous accepted count");
            Equal(RewardClaim.Claimable, summary.Reward, "existing claimable aggregate semantics retained");
            Check(!summary.Completed && !ProgressStatusPresenter.IsFinished(summary), "claimable is not already claimed");
            Equal("1/3", Show(summary).RightText, "source-derived ratio");
            Equal("已有可领取奖励", Show(summary).DetailSuffix, "claimable wording");
            Check(summary.Detail.Contains("可领取奖励"), "aggregate detail states claimable reward");
        });

        Program.Run("Star Rail: reported accepted=0,total=4,expeditions=[] is a returned empty list, not missing data", () =>
        {
            var snapshot = StarRail(Load("hsr-note-counts-only.json"));
            Equal(0, StartsWith(snapshot, "探索派遣 · ").Count, "empty array yields no fabricated character rows");
            var summary = Find(snapshot, "探索派遣");
            Equal(ProgressKind.Status, summary.Kind, "empty details remain opaque status");
            Equal(RewardClaim.NotApplicable, summary.Reward, "empty list does not prove claimable");
            Check(!summary.Completed, "not completed");
            CheckOpaque(summary, "Star Rail empty expeditions");
            Check(summary.Detail.Contains("空派遣列表 expeditions=[]（0 条）"), "actual returned empty list named");
            Check(summary.Detail.Contains("accepted=0") && summary.Detail.Contains("total=4"), "raw counts retained without directional interpretation");
            Check(summary.Detail.Contains("不据此推断具体状态或领取资格"), "empty list does not infer statuses or claim eligibility");
        });

        Program.Run("Star Rail: missing counts-only detail, null array, and absent fields stay distinct from real zero", () =>
        {
            var countsOnly = Load("hsr-note-counts-only.json");
            countsOnly.Remove("expeditions");
            var missingDetail = Find(StarRail(countsOnly), "探索派遣");
            Equal(ProgressKind.Status, missingDetail.Kind, "counts without details stay opaque");
            CheckOpaque(missingDetail, "Star Rail counts-only");
            Equal(RewardClaim.NotApplicable, missingDetail.Reward, "counts alone do not prove claimability");
            Check(missingDetail.Detail.Contains("接口仅返回派遣计数") && missingDetail.Detail.Contains("完成与领取状态未确认"), "legacy counts-only wording preserved");
            Check(!missingDetail.Detail.Contains("expeditions=[]"), "missing array is not described as returned empty");

            var nullArray = Load("hsr-note-counts-only.json");
            nullArray["expeditions"] = null;
            var ns = Find(StarRail(nullArray), "探索派遣");
            Equal(ProgressKind.Status, ns.Kind, "null array is opaque");
            CheckOpaque(ns, "Star Rail null expeditions");
            Check(ns.Detail.Contains("接口仅返回派遣计数"), "null is not treated as a returned list");

            var absent = Load("hsr-note-counts-only.json");
            absent.Remove("expeditions");
            absent.Remove("accepted_epedition_num");
            absent.Remove("total_expedition_num");
            var none = StarRail(absent);
            Check(!none.Activities.Any(a => a.Label.StartsWith("探索派遣", StringComparison.Ordinal)), "no expedition fields means no fabricated expedition row");

            var equalCounts = Load("hsr-note-counts-only.json");
            equalCounts.Remove("expeditions");
            equalCounts["accepted_epedition_num"] = JsonValue.Create(4);
            equalCounts["total_expedition_num"] = JsonValue.Create(4);
            var ambiguous = Find(StarRail(equalCounts), "探索派遣");
            Equal(ProgressKind.Status, ambiguous.Kind, "equal raw counts do not become completion");
            Equal(RewardClaim.NotApplicable, ambiguous.Reward, "equal raw counts do not prove reward");
            CheckOpaque(ambiguous, "Star Rail ambiguous counts");
            Check(ambiguous.Detail.Contains("accepted=4") && ambiguous.Detail.Contains("total=4") && ambiguous.Detail.Contains("未确认"), "raw accepted direction deliberately not assumed");
        });

        Program.Run("Star Rail: explicit array parses independently of aggregate counters; null counts are handled conservatively", () =>
        {
            var data = Load("hsr-note-expeditions.json");
            data["accepted_epedition_num"] = JsonValue.Create(0);
            data["total_expedition_num"] = JsonValue.Create(0);
            var snapshot = StarRail(data);
            Equal(3, StartsWith(snapshot, "探索派遣 · ").Count, "explicit list still parsed when both counters are zero");
            var summary = Find(snapshot, "探索派遣");
            Equal(ProgressKind.Accumulation, summary.Kind, "explicit statuses still permit factual aggregate");
            Equal(1, summary.Current, "one explicit Finished");
            Equal(3, summary.Max, "listed count denominator");
            var total0 = Load("hsr-note-counts-only.json");
            total0["total_expedition_num"] = JsonValue.Create(0);
            var empty = Find(StarRail(total0), "探索派遣");
            Equal(ProgressKind.Status, empty.Kind, "present empty array with zero counts remains returned-empty status");
            Check(empty.Detail.Contains(" expeditions=[]（0 条）"), "not silently dropped when total counter is zero");
        });

        Program.Run("Star Rail: unknown status, zero/negative/missing timer, missing name and unusable avatars never fabricate Finished", () =>
        {
            var data = Load("hsr-note-expeditions.json");
            data["expeditions"] = Arr("""
                [
                  {"name":"零秒仍进行中","status":"Ongoing","remaining_time":0,"avatars":[]},
                  {"status":"Ongoing","remaining_time":"120","avatars":"not-an-array"},
                  {"status":"Ongoing","remaining_time":-9,"avatars":["https://example.invalid/avatars/hsr-x.png","https://example.invalid/avatars/hsr-y.png"]},
                  {"status":"Paused","remaining_time":77,"avatars":["https://example.invalid/avatars/hsr-z.png"]},
                  {"name":"已完成项","status":"Finished","remaining_time":30,"avatars":["https://example.invalid/avatars/hsr-f.png"]}
                ]
                """);
            var snapshot = StarRail(data);
            var rows = StartsWith(snapshot, "探索派遣 ");
            Equal(5, rows.Count, "named/fallback child row for every entry");
            Equal("探索派遣 · 零秒仍进行中", rows[0].Label, "named active row");
            Equal(ProgressKind.Status, rows[0].Kind, "zero remaining Ongoing is not Finished");
            Check(!rows[0].Completed && rows[0].Detail.Contains("剩余 0 秒") && rows[0].Detail.Contains("待同步"), "zero timer waits for server sync");
            Check(rows[0].Detail.Contains("avatars 未返回可用头像"), "empty avatars reported unavailable");
            Equal("探索派遣 #2", rows[1].Label, "missing name gets positional fallback");
            Equal(ProgressKind.Status, rows[1].Kind, "numeric string remaining_time parsed without completing");
            Check(rows[1].Detail.Contains("剩余 2 分钟"), "string timer became real duration");
            Check(rows[1].Detail.Contains("avatars 未返回可用头像"), "non-array avatars does not crash or invent icon");
            Equal("", rows[1].IconUrl, "no icon when avatars unusable");
            Equal("探索派遣 #3", rows[2].Label, "negative timer row fallback label");
            Check(rows[2].Kind == ProgressKind.Status && !rows[2].Completed, "negative timer is not completion");
            Check(rows[2].Detail.Contains("无效") && rows[2].Detail.Contains("待同步"), "invalid timer clearly flagged");
            Equal("https://example.invalid/avatars/hsr-x.png", rows[2].IconUrl, "first usable avatar chosen as icon");
            Check(rows[2].Detail.Contains("avatars 2 个"), "multiple usable avatars counted");
            Equal("探索派遣 #4", rows[3].Label, "unknown-status row fallback label");
            Check(rows[3].Kind == ProgressKind.Status && !rows[3].Completed, "unknown status not mapped finished");
            Check(rows[3].Detail.Contains("Paused") && rows[3].Detail.Contains("未推断完成状态"), "raw unknown status displayed conservatively");
            Equal("https://example.invalid/avatars/hsr-z.png", rows[3].IconUrl, "unknown-status row keeps its real icon");
            Equal("探索派遣 · 已完成项", rows[4].Label, "finished named row");
            Equal(ProgressKind.Finished, rows[4].Kind, "explicit Finished honored even with positive remaining_time");
            Check(rows[4].Completed && rows[4].Detail.Contains("remaining_time=30"), "Finished terminal state and raw timer retained separately");
            var summary = Find(snapshot, "探索派遣");
            Equal(ProgressKind.Status, summary.Kind, "unknown bucket suppresses overall ratio");
            Equal(RewardClaim.Claimable, summary.Reward, "explicit finished row still supports existing claimable wording");
            CheckOpaque(summary, "Star Rail mixed unknown summary");
            Check(summary.Detail.Contains("共 5 条") && summary.Detail.Contains("Finished 1 条") && summary.Detail.Contains("Ongoing 3 条") && summary.Detail.Contains("状态未识别 1 条"), "counts reflect explicit statuses only");
            Check(summary.Detail.Contains("不推断整体完成比例"), "no overall completion inferred with unknown bucket");
        });
    }
    private static void RunZzz()
    {
        Program.Run("ZZZ: UIGF root fields correct bounty/survey/member card, island week and factual resource names", () =>
        {
            var snapshot = Zzz(Load("zzz-note-uigf.json"));
            var energy = snapshot.Resources.Single(r => r.Label == "电量");
            Equal(55, energy.Current ?? int.MinValue, "nested energy.progress.current parsed");
            Equal(240, energy.Max ?? int.MinValue, "nested energy.progress.max parsed");
            Equal(66538, energy.RecoverSeconds, "API restore seconds kept as returned");
            var vitality = Find(snapshot, "每日活跃度");
            Equal(ProgressKind.Accumulation, vitality.Kind, "vitality progress kind");
            Equal(400, vitality.Current, "vitality current"); Equal(400, vitality.Max, "vitality max");
            Check(!vitality.Completed && !ProgressStatusPresenter.IsFinished(vitality), "full vitality is target only");
            var weekly = Find(snapshot, "丽都周纪");
            Equal(ProgressKind.Accumulation, weekly.Kind, "weekly task kind");
            Equal(100, weekly.Current, "weekly cur_point"); Equal(2100, weekly.Max, "weekly max_point");
            Check(!weekly.Completed && !ProgressStatusPresenter.IsFinished(weekly), "weekly points do not assert rewards");
            Check(weekly.Detail.Contains("距积分刷新约") && weekly.Detail.Contains("refresh_time"), "weekly refresh remaining label from refresh_time");
            Check(!snapshot.Activities.Any(a => a.Label == "周常任务"), "generic mislabel removed");
            var card = Find(snapshot, "刮刮乐");
            Equal(ProgressKind.Finished, card.Kind, "CardSignDone is finished today");
            Check(card.Completed && ProgressStatusPresenter.IsFinished(card), "explicit CardSignDone complete");
            Check(card.Detail.Contains("今日已完成"), "card marker fact");
            var shop = Find(snapshot, "录像店经营");
            Equal(ProgressKind.Status, shop.Kind, "vhs_sale is status not reward");
            Equal(RewardClaim.NotApplicable, shop.Reward, "SaleStateDoing never claimable");
            Check(!shop.Completed && shop.Detail.Contains("正在营业（SaleStateDoing）"), "verifying uppercase SaleStateDoing preserved");
            CheckOpaque(shop, "ZZZ vhs_sale Doing");
            var bounty = Find(snapshot, "零号空洞悬赏");
            Equal(ProgressKind.Accumulation, bounty.Kind, "root bounty progress parsed");
            Equal(0, bounty.Current, "real zero bounty progress"); Equal(8000, bounty.Max, "root bounty target");
            Equal("每周", bounty.Period, "bounty weekly period retained");
            Check(!bounty.Completed && !ProgressStatusPresenter.IsFinished(bounty), "weekly bounty progress does not claim completion");
            Equal(RewardClaim.NotApplicable, bounty.Reward, "no claim inferred for bounty");
            Check(bounty.Detail.Contains("refresh_time") && bounty.Detail.Contains("距刷新约"), "refresh_time shown as remaining refresh");
            Equal("0/8000", Show(bounty).RightText, "real zero of 8000 shown from root fields");
            var survey = Find(snapshot, "调查点数");
            Equal(ProgressKind.Status, survey.Kind, "root survey_points=null is unavailable status");
            CheckOpaque(survey, "ZZZ null survey_points");
            Check(survey.Detail.Contains("survey_points=null") && survey.Detail.Contains("不可用"), "null named unavailable rather than real zero");
            Equal(RewardClaim.NotApplicable, survey.Reward, "unavailable survey no claim");
            var member = Find(snapshot, "绳网会员");
            Equal(ProgressKind.Status, member.Kind, "membership is factual status");
            Check(!member.Completed && !ProgressStatusPresenter.IsFinished(member), "membership never inferred completed");
            Check(member.Detail.Contains("已开通") && member.Detail.Contains("member_card_state=MemberCardStateACK") && member.Detail.Contains("枚举含义未确认"), "raw membership state retained, unknown enum not translated");
            Check(member.Detail.Contains("exp_time=16355930") && member.Detail.Contains("接口原始值") && member.Detail.Contains("不以本地时间猜测到期日"), "exp_time raw seconds retained without guessing an expiry date");
            CheckOpaque(member, "ZZZ member card");
            Equal("zzz_fund", member.IconKey, "verified member icon mapping retained");
            Check(!snapshot.Activities.Any(a => a.Label == "丽都城募"), "member card is not mislabeled as Island Fund");
            Check(!snapshot.Activities.Any(a => a.Label == "周常任务"), "old generic weekly label removed");
        });

        Program.Run("ZZZ: root fields take precedence over legacy hollow_zero; unverified non-null survey shapes are not parsed as progress", () =>
        {
            var data = Load("zzz-note-uigf.json");
            data["hollow_zero"] = JsonNode.Parse("""{"bounty_commission":{"num":99,"total":100},"survey_points":{"num":88,"total":100,"is_max_level":true}}""");
            var snapshot = Zzz(data);
            var bounty = Find(snapshot, "零号空洞悬赏");
            Equal(0, bounty.Current, "root bounty wins over stale nested sample");
            Equal(8000, bounty.Max, "root target wins");
            var survey = Find(snapshot, "调查点数");
            Equal(ProgressKind.Status, survey.Kind, "root null wins and legacy guessed object is not read");
            CheckOpaque(survey, "ZZZ root-null survey with nested ob");
            Check(!survey.Detail.Contains("88"), "legacy nested value not leaked");

            var shaped = Load("zzz-note-uigf.json");
            shaped["survey_points"] = JsonNode.Parse("""{"num":30,"total":100,"is_max_level":true,"futureField":{"unknown":true}}""");
            var opaque = Find(Zzz(shaped), "调查点数");
            Equal(ProgressKind.Status, opaque.Kind, "unverified non-null object stays opaque");
            Equal(RewardClaim.NotApplicable, opaque.Reward, "opaque survey no reward");
            CheckOpaque(opaque, "ZZZ non-null survey object");
            Check(opaque.Detail.Contains("非 null 形状") && opaque.Detail.Contains("顶层键") && opaque.Detail.Contains("num、total、is_max_level、futureField"), "shape and raw top-level keys reported without interpreting them");
            Check(opaque.Detail.Contains("未证实其子字段语义") && opaque.Detail.Contains("不推断调查点数进度"), "explicitly refuses guessed num/total interpretation");
            Check(!Show(opaque).RightText.Contains("30"), "plausible-looking nested values never displayed as observed progress");

            var emptyObject = Load("zzz-note-uigf.json");
            emptyObject["survey_points"] = new JsonObject();
            var eo = Find(Zzz(emptyObject), "调查点数");
            Check(eo.Kind == ProgressKind.Status && eo.Detail.Contains("非 null 形状：{}"), "empty non-null object remains opaque, not zero");
            CheckOpaque(eo, "ZZZ empty survey object");

            var unusual = Load("zzz-note-uigf.json");
            unusual["survey_points"] = JsonValue.Create("opaque");
            var us = Find(Zzz(unusual), "调查点数");
            Check(us.Kind == ProgressKind.Status && us.Detail.Contains("非对象/非 null 值") && us.Detail.Contains("不推断调查点数进度"), "unverified primitive stays opaque");
            CheckOpaque(us, "ZZZ string survey shape");

            var absent = Load("zzz-note-uigf.json");
            absent.Remove("survey_points");
            Check(!Zzz(absent).Activities.Any(a => a.Label == "调查点数"), "absent survey_points produces no fabricated row");
            var nestedOnly = Load("zzz-note-uigf.json");
            nestedOnly.Remove("survey_points");
            nestedOnly["hollow_zero"] = JsonNode.Parse("""{"survey_points":{"num":3,"total":3,"is_max_level":false}}""");
            var legacy = Find(Zzz(nestedOnly), "调查点数");
            Equal(ProgressKind.Accumulation, legacy.Kind, "legacy hollow_zero fixture compatibility retained when root key truly absent");
            Equal(3, legacy.Current, "legacy current kept");
            Equal(3, legacy.Max, "legacy max kept");
        });

        Program.Run("ZZZ: null/unavailable/missing bounty shapes are distinct and never shown as zero progress", () =>
        {
            var nul = Load("zzz-note-uigf.json");
            nul["bounty_commission"] = null;
            var ns = Find(Zzz(nul), "零号空洞悬赏");
            Equal(ProgressKind.Status, ns.Kind, "null bounty is opaque status");
            CheckOpaque(ns, "ZZZ null bounty");
            Check(ns.Detail.Contains("bounty_commission=null") && ns.Detail.Contains("不可用"), "published null bounty shape named unavailable");
            Equal(RewardClaim.NotApplicable, ns.Reward, "null bounty not claimable");

            var unavailable = Load("zzz-note-uigf.json");
            unavailable["bounty_commission"] = JsonNode.Parse("""{"num":0,"total":0}""");
            var us = Find(Zzz(unavailable), "零号空洞悬赏");
            Equal(ProgressKind.Status, us.Kind, "object without usable target is not 0/0 progress");
            CheckOpaque(us, "ZZZ bounty missing total");
            Check(us.Detail.Contains("num/total 不可用") && us.Detail.Contains("未推断悬赏进度"), "unusable numeric fields explicitly not inferred");

            var absent = Load("zzz-note-uigf.json");
            absent.Remove("bounty_commission");
            Check(!Zzz(absent).Activities.Any(a => a.Label == "零号空洞悬赏"), "absent root bounty and absent legacy path create no row");

            var locked = Load("zzz-note-uigf.json");
            var lockedObj = locked["bounty_commission"]!.AsObject();
            lockedObj["unlock"] = JsonValue.Create(false);
            lockedObj["hide"] = JsonValue.Create(true);
            var ls = Find(Zzz(locked), "零号空洞悬赏");
            Check(ls.Kind == ProgressKind.Accumulation && !ls.Completed, "raw locked bounty numbers still not completion");
            Check(ls.Detail.Contains("接口标记未解锁") && ls.Detail.Contains("接口标记隐藏"), "lock/hide flags shown as raw interface markers");
        });

        Program.Run("ZZZ: card and store markers stay conservative; only published status texts are rendered", () =>
        {
            var noCard = Load("zzz-note-uigf.json");
            noCard["card_sign"] = JsonValue.Create("CardSignNo");
            var nc = Find(Zzz(noCard), "刮刮乐");
            Equal(ProgressKind.Finished, nc.Kind, "published CardSignNo maps to not-done daily marker");
            Check(!nc.Completed && !ProgressStatusPresenter.IsFinished(nc), "CardSignNo is not finished");
            Check(nc.Detail.Contains("今日未完成"), "raw published marker semantics retained");

            var unknownCard = Load("zzz-note-uigf.json");
            unknownCard["card_sign"] = JsonValue.Create("CardSignFromTheFuture");
            var uc = Find(Zzz(unknownCard), "刮刮乐");
            Equal(ProgressKind.Status, uc.Kind, "unknown card marker is opaque");
            CheckOpaque(uc, "ZZZ unknown CardSign marker");
            Check(uc.Detail.Contains("CardSignFromTheFuture") && uc.Detail.Contains("状态未识别"), "raw unknown marker visible without guessing done/not-done");

            var done = Load("zzz-note-uigf.json");
            done["vhs_sale"]!.AsObject()["sale_state"] = JsonValue.Create("SaleStateDone");
            var sd = Find(Zzz(done), "录像店经营");
            Equal(ProgressKind.Status, sd.Kind, "SaleStateDone is not a claimable reward");
            Equal(RewardClaim.NotApplicable, sd.Reward, "no confirmed claim for SaleStateDone");
            Check(!sd.Completed && sd.Detail.Contains("待结算（SaleStateDone）") && sd.Detail.Contains("是否可领取未确认"), "待结算 is not upgraded to claimable");
            CheckOpaque(sd, "ZZZ SaleStateDone");

            var idle = Load("zzz-note-uigf.json");
            idle["vhs_sale"]!.AsObject()["sale_state"] = JsonValue.Create("SaleStateNo");
            var si = Find(Zzz(idle), "录像店经营");
            Check(si.Kind == ProgressKind.Status && si.Detail.Contains("等待营业（SaleStateNo）"), "published SaleStateNo is waiting to open");
            CheckOpaque(si, "ZZZ SaleStateNo");

            var unknownShop = Load("zzz-note-uigf.json");
            unknownShop["vhs_sale"]!.AsObject()["sale_state"] = JsonValue.Create("SaleStateFuture");
            var su = Find(Zzz(unknownShop), "录像店经营");
            Check(su.Kind == ProgressKind.Status && su.Detail.Contains("未知经营状态：SaleStateFuture"), "unknown sale state kept raw");
            CheckOpaque(su, "ZZZ unknown SaleState");
        });

        Program.Run("ZZZ: missing/malformed membership fields never invent open state or an expiry", () =>
        {
            var missing = Load("zzz-note-uigf.json");
            var card = missing["member_card"]!.AsObject();
            card["member_card_state"] = JsonValue.Create("MemberCardStateFuture");
            card.Remove("is_open");
            card.Remove("exp_time");
            var unknown = Find(Zzz(missing), "绳网会员");
            Equal(ProgressKind.Status, unknown.Kind, "missing membership fields remain status");
            CheckOpaque(unknown, "ZZZ missing membership fields");
            Check(unknown.Detail.Contains("无法确认开通状态") && !unknown.Detail.Contains("已开通"), "missing is_open not inferred true");
            Check(unknown.Detail.Contains("member_card_state=MemberCardStateFuture") && unknown.Detail.Contains("枚举含义未确认"), "unknown membership enum preserved raw");
            Check(unknown.Detail.Contains("接口未返回 exp_time") && !unknown.Detail.Contains("exp_time="), "missing exp_time explicitly unavailable, not zero expiry");

            var bad = Load("zzz-note-uigf.json");
            var badCard = bad["member_card"]!.AsObject();
            badCard["is_open"] = JsonValue.Create(false);
            badCard.Remove("member_card_state");
            badCard["exp_time"] = JsonValue.Create("not-a-number");
            var bm = Find(Zzz(bad), "绳网会员");
            Equal(ProgressKind.Status, bm.Kind, "false/open malformed expiry still factual status");
            CheckOpaque(bm, "ZZZ malformed exp_time");
            Check(bm.Detail.Contains("未开通") && !bm.Detail.Contains("已开通"), "explicit false reported closed, not open");
            Check(bm.Detail.Contains("exp_time 值无法解析（not-a-number）") && !bm.Detail.Contains("不以本地时间猜测"), "malformed raw expiry reported unparseable, no invented date");

            var nonObject = Load("zzz-note-uigf.json");
            nonObject["member_card"] = Arr("""[{"is_open":true}]""");
            var nm = Find(Zzz(nonObject), "绳网会员");
            Check(nm.Kind == ProgressKind.Status && nm.Detail.Contains("未验证的 member_card 形状"), "unexpected membership shape stays conservative");
            CheckOpaque(nm, "ZZZ non-object membership");

            var absent = Load("zzz-note-uigf.json");
            absent.Remove("member_card");
            Check(!Zzz(absent).Activities.Any(a => a.Label == "绳网会员"), "absent member_card creates no fabricated membership row");
        });
    }
    private static void RunWuwa()
    {
        Program.Run("Wuwa: energy is API read value, never locally extrapolated; stale/missing refresh timing handled honestly", () =>
        {
            var published = Wuwa(Load("wuwa-energy-sample.json"));
            var raw = published.Resources.Single(r => r.Label == "结晶波片");
            Equal(146, raw.Current ?? int.MinValue, "historical public sample remains the API RAW value 146, not extrapolated to a later cap");
            Equal(240, raw.Max ?? int.MinValue, "published energy total retained");
            Equal(0, raw.RecoverSeconds, "expired refreshTimeStamp does not produce a fake countdown");
            Check(raw.Detail.Contains("接口原值，未本地外推"), "resource detail explicitly marks API raw value");
            Check(raw.Detail.Contains("refreshTimeStamp 已过期") && raw.Detail.Contains("待重新同步"), "expired API refresh timestamp reported as stale");

            var future = Load("wuwa-energy-sample.json");
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            future["energyData"]!.AsObject()["refreshTimeStamp"] = JsonValue.Create(now + 3600);
            var futureRaw = Wuwa(future).Resources.Single(r => r.Label == "结晶波片");
            Equal(146, futureRaw.Current ?? int.MinValue, "future recovery deadline still does not replace raw current");
            Equal(240, futureRaw.Max ?? int.MinValue, "future sample max kept");
            Check(futureRaw.RecoverSeconds > 3500 && futureRaw.RecoverSeconds <= 3600, "countdown uses only API refreshTimeStamp minus current clock");
            Equal("接口原值，未本地外推", futureRaw.Detail, "fresh raw value has no stale or extrapolation suffix");

            var past = Load("wuwa-energy-sample.json");
            past["energyData"]!.AsObject()["refreshTimeStamp"] = JsonValue.Create(now - 60);
            var pastRaw = Wuwa(past).Resources.Single(r => r.Label == "结晶波片");
            Equal(146, pastRaw.Current ?? int.MinValue, "recently elapsed refresh deadline does not locally add energy");
            Equal(0, pastRaw.RecoverSeconds, "elapsed deadline has no positive countdown");
            Check(pastRaw.Detail.Contains("已过期") && pastRaw.Detail.Contains("待重新同步"), "elapsed refresh reported stale");

            var missingRefresh = Load("wuwa-energy-sample.json");
            missingRefresh["energyData"]!.AsObject().Remove("refreshTimeStamp");
            var mr = Wuwa(missingRefresh).Resources.Single(r => r.Label == "结晶波片");
            Equal(146, mr.Current ?? int.MinValue, "missing refresh timestamp leaves raw current untouched");
            Equal(0, mr.RecoverSeconds, "missing refresh timestamp has no invented countdown");
            Check(mr.Detail.Contains("未返回有效 refreshTimeStamp") && mr.Detail.Contains("无法确认回满时间"), "missing refresh deadline explicitly unknown");

            var full = Load("wuwa-energy-sample.json");
            var fullEnergy = full["energyData"]!.AsObject();
            fullEnergy["cur"] = JsonValue.Create(240);
            fullEnergy["refreshTimeStamp"] = JsonValue.Create(now + 3600);
            var fr = Wuwa(full).Resources.Single(r => r.Label == "结晶波片");
            Equal(240, fr.Current ?? int.MinValue, "API full current 240 kept"); Equal(240, fr.Max ?? int.MinValue, "API full maximum kept");
            Equal(0, fr.RecoverSeconds, "full resource has no recovery countdown");
            Check(fr.Detail == "接口原值，未本地外推", "full raw resource no extra stale text");

            var missingCur = Load("wuwa-energy-sample.json");
            missingCur["energyData"]!.AsObject().Remove("cur");
            var mc = Wuwa(missingCur).Resources.Single(r => r.Label == "结晶波片");
            Check(mc.Current == null, "missing cur stays null rather than zero");
            Equal(240, mc.Max ?? int.MinValue, "available total still shown");
            Check(mc.Detail.Contains("接口未返回结晶波片字段") && mc.Detail.Contains("energyData.cur / total"), "missing energy field named");
            Equal(0, mc.RecoverSeconds, "missing cur has no recovery countdown");

            var zeroMax = Load("wuwa-energy-sample.json");
            var zmObj = zeroMax["energyData"]!.AsObject();
            zmObj["total"] = JsonValue.Create(0);
            var zm = Wuwa(zeroMax).Resources.Single(r => r.Label == "结晶波片");
            Equal(146, zm.Current ?? int.MinValue, "provided raw cur kept when total is unusable");
            Equal(0, zm.Max ?? int.MinValue, "total=0 is not turned into a positive extrapolated maximum");
            Check(zm.Detail.Contains("接口未返回结晶波片字段") && zm.Detail.Contains("energyData.cur / total"), "unusable energy pair stays explicitly missing");
            Equal(0, zm.RecoverSeconds, "unusable total has no countdown");
        });
    }


    private static void RunArknights()
    {
        Program.Run("Arknights: sanity stays API raw value; fresh, elapsed and missing full-recovery deadlines are distinct", () =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            var fresh = Load("skland-arknights-state.json");
            var ap = fresh["data"]!.AsObject()["status"]!.AsObject()["ap"]!.AsObject();
            ap["lastApAddTime"] = JsonValue.Create(now - 3600);
            ap["completeRecoveryTime"] = JsonValue.Create(now + 7200);
            var sanity = Arknights(fresh).Resources.Single(r => r.Label == "理智");
            Equal(5, sanity.Current ?? int.MinValue, "sanity remains the returned current 5 even after an old lastApAddTime");
            Equal(135, sanity.Max ?? int.MinValue, "sanity maximum returned");
            Check(sanity.RecoverSeconds > 7000 && sanity.RecoverSeconds <= 7200, "only API full-recovery timestamp drives countdown");
            Equal("接口原值，未本地外推", sanity.Detail, "fresh sanity explicitly API raw without local extrapolation");
            var saneShow = ProgressStatusPresenter.Describe(new ProgressStat { Label = "理智", Kind = ProgressKind.Counter, Current = sanity.Current ?? -1, Max = sanity.Max ?? -1 });
            Equal("5/135", saneShow.RightText, "main sanity presentation uses raw ratio");

            var past = Load("skland-arknights-state.json");
            var pastAp = past["data"]!.AsObject()["status"]!.AsObject()["ap"]!.AsObject();
            pastAp["lastApAddTime"] = JsonValue.Create(now - 3600);
            pastAp["completeRecoveryTime"] = JsonValue.Create(now - 60);
            var stale = Arknights(past).Resources.Single(r => r.Label == "理智");
            Equal(5, stale.Current ?? int.MinValue, "elapsed completeRecoveryTime does not add inferred sanity points");
            Equal(0, stale.RecoverSeconds, "elapsed completeRecoveryTime gives no positive countdown");
            Check(stale.Detail.Contains("completeRecoveryTime 已过期") && stale.Detail.Contains("待重新同步"), "expired recovery timestamp explicitly stale");

            var noDeadline = Load("skland-arknights-state.json");
            var noDeadlineAp = noDeadline["data"]!.AsObject()["status"]!.AsObject()["ap"]!.AsObject();
            noDeadlineAp.Remove("completeRecoveryTime");
            var nd = Arknights(noDeadline).Resources.Single(r => r.Label == "理智");
            Equal(5, nd.Current ?? int.MinValue, "missing full-at timestamp keeps API raw sanity");
            Equal(0, nd.RecoverSeconds, "missing full-at timestamp does not synthesize now + missing * 360");
            Check(nd.Detail.Contains("未返回有效 completeRecoveryTime") && nd.Detail.Contains("无法确认回满时间"), "missing full-recovery time explicitly unknown");

            var full = Load("skland-arknights-state.json");
            var fullAp = full["data"]!.AsObject()["status"]!.AsObject()["ap"]!.AsObject();
            fullAp["current"] = JsonValue.Create(135);
            fullAp["completeRecoveryTime"] = JsonValue.Create(now + 7200);
            var fullS = Arknights(full).Resources.Single(r => r.Label == "理智");
            Equal(135, fullS.Current ?? int.MinValue, "API full sanity kept");
            Equal(135, fullS.Max ?? int.MinValue, "full max kept");
            Equal(0, fullS.RecoverSeconds, "full sanity no countdown");
            Equal("接口原值，未本地外推", fullS.Detail, "full raw sanity has no stale suffix");

            var missing = Load("skland-arknights-state.json");
            missing["data"]!.AsObject()["status"]!.AsObject().Remove("ap");
            var ms = Arknights(missing).Resources.Single(r => r.Label == "理智");
            Check(ms.Current == null && ms.Max == null, "missing AP fields never become numeric zero");
            Equal(0, ms.RecoverSeconds, "missing AP fields no countdown");
            Check(ms.Detail.Contains("接口未返回理智字段") && ms.Detail.Contains("ap.current / ap.max"), "missing AP field pair named explicitly");

            var missingCurrent = Load("skland-arknights-state.json");
            missingCurrent["data"]!.AsObject()["status"]!.AsObject()["ap"]!.AsObject().Remove("current");
            var mcur = Arknights(missingCurrent).Resources.Single(r => r.Label == "理智");
            Check(mcur.Current == null, "missing current is null even when max is present");
            Equal(135, mcur.Max ?? int.MinValue, "provided max retained");
            Check(mcur.Detail.Contains("接口未返回理智字段"), "partial AP pair reported unavailable");
        });

        Program.Run("Arknights: public recruit slots are independent factual status rows with real state/timestamps", () =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var root = Load("skland-arknights-state.json");
            var data = root["data"]!.AsObject();
            var recruit = data["recruit"]!.AsArray();
            var s0 = recruit[0]!.AsObject();
            s0["startTs"] = JsonValue.Create(now - 3600); s0["finishTs"] = JsonValue.Create(now + 7200); s0["state"] = JsonValue.Create(2);
            var s1 = recruit[1]!.AsObject();
            s1["startTs"] = JsonValue.Create(now - 100); s1["finishTs"] = JsonValue.Create(now + 3600); s1["state"] = JsonValue.Create(1);
            var s2 = recruit[2]!.AsObject();
            s2["startTs"] = JsonValue.Create(now - 100); s2["finishTs"] = JsonValue.Create(now + 3600); s2["state"] = JsonValue.Create(0);
            data["building"]!.AsObject()["hire"]!.AsObject()["completeWorkTime"] = JsonValue.Create(now + 1800);
            var snapshot = Arknights(root);
            var slots = StartsWith(snapshot, "公开招募 · 栏位 ");
            Equal(3, slots.Count, "three recruit entries preserved individually, not collapsed");
            foreach (var slot in slots)
            {
                Equal(ProgressKind.Status, slot.Kind, "all raw states are neutral status");
                Check(!slot.Completed && !slot.Claimed && !ProgressStatusPresenter.IsFinished(slot), "recruit states never pretend completion or claim");
                Equal(RewardClaim.NotApplicable, slot.Reward, "recruit receives no fake reward semantics");
                CheckOpaque(slot, "Ark nights recruit slot");
                Equal("实时", slot.Period, "recruit period realtime");
            }
            var a = Find(snapshot, "公开招募 · 栏位 1");
            Check(a.Detail.Contains("招募中（state=2）") && a.Detail.Contains("开始 ") && a.Detail.Contains("截止 ") && a.Detail.Contains("剩余 "), "state=2 exposes start, deadline and remaining duration");
            Check(!a.Detail.Contains("未知") && !a.Detail.Contains("待重新同步"), "fresh recruiting slot is neither unknown nor stale");

            var b = Find(snapshot, "公开招募 · 栏位 2");
            Check(b.Detail.Contains("当前非招募中（state=1）") && b.Detail.Contains("finishTs ") && b.Detail.Contains("不推断奖励资格或终态"), "other state remains raw non-recruiting, even with a future finish timestamp");
            Check(!b.Detail.Contains("可领") && !b.Detail.Contains("已领") && !b.Detail.Contains("已完成"), "non-recruiting state never phrased as completion or claimable");
            var c = Find(snapshot, "公开招募 · 栏位 3");
            Check(c.Detail.Contains("当前非招募中（state=0）") && c.Detail.Contains("finishTs "), "idle state 0 reported as raw non-recruiting only");
            Check(!snapshot.Activities.Any(x => x.Label == "公开招募"), "non-empty recruit has no collapsed aggregate row");

            var refresh = Find(snapshot, "公开招募 · 标签刷新");
            Equal(ProgressKind.Status, refresh.Kind, "tag refresh is factual status");
            Check(!refresh.Completed && !refresh.Claimed && !ProgressStatusPresenter.IsFinished(refresh), "refresh countdown not completion");
            Equal(RewardClaim.NotApplicable, refresh.Reward, "refresh has no reward semantics");
            CheckOpaque(refresh, "Ark nights refresh");
            Check(refresh.Detail.Contains("刷新次数 2/3") && refresh.Detail.Contains("refreshCount 接口原值") && refresh.Detail.Contains("3 为第三方维护的常量"), "raw refresh count and third-party cap provenance shown");
            Check(refresh.Detail.Contains("下次刷新 ") && refresh.Detail.Contains("剩余 ") && !refresh.Detail.Contains("待重新同步"), "future completeWorkTime yields next refresh and countdown");
        });

        Program.Run("Arknights: recruiting deadline already elapsed/missing stays conservative; empty and malformed slots are explicit", () =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var root = Load("skland-arknights-state.json");
            var data = root["data"]!.AsObject();
            data.Remove("building");
            var recruit = data["recruit"]!.AsArray();
            var s0 = recruit[0]!.AsObject(); s0["state"] = JsonValue.Create(2); s0["finishTs"] = JsonValue.Create(now - 1);
            var s1 = recruit[1]!.AsObject(); s1["state"] = JsonValue.Create(2); s1.Remove("finishTs");
            var staleSnap = Arknights(root);
            var stale = Find(staleSnap, "公开招募 · 栏位 1");
            Equal(ProgressKind.Status, stale.Kind, "expired deadline with state=2 remains neutral");
            Check(!stale.Completed && !stale.Claimed && !ProgressStatusPresenter.IsFinished(stale), "state=2 with past finishTs is not auto-completed");
            CheckOpaque(stale, "Ark nights stale recruiting slot");
            Check(stale.Detail.Contains("招募中（state=2）") && stale.Detail.Contains("已到/已过") && stale.Detail.Contains("待重新同步") && stale.Detail.Contains("不据过期时间判定结束"), "past finishTs is reported stale; state still recruiting");
            var noEnd = Find(staleSnap, "公开招募 · 栏位 2");
            Check(noEnd.Kind == ProgressKind.Status && !noEnd.Completed && !noEnd.Claimed, "missing finishTs state=2 stays neutral");
            Check(noEnd.Detail.Contains("招募中（state=2）") && noEnd.Detail.Contains("未返回有效 finishTs") && noEnd.Detail.Contains("截止时间与剩余时间未知"), "missing finishTs explicitly unknown, no invented deadline");
            Check(!noEnd.Detail.Contains("剩余 "), "missing finishTs yields no countdown");

            var empty = Load("skland-arknights-state.json");
            empty["data"]!.AsObject()["recruit"] = new JsonArray();
            empty["data"]!.AsObject().Remove("building");
            var es = Arknights(empty);
            var emptyRow = Find(es, "公开招募");
            Equal(ProgressKind.Status, emptyRow.Kind, "empty recruit array is explicit neutral status");
            Check(!emptyRow.Completed && !emptyRow.Claimed && !ProgressStatusPresenter.IsFinished(emptyRow), "empty recruit array not done or claimable");
            Equal(RewardClaim.NotApplicable, emptyRow.Reward, "empty recruit no reward");
            CheckOpaque(emptyRow, "Ark nights empty recruit array");
            Check(emptyRow.Detail.Contains("空招募栏位列表") && emptyRow.Detail.Contains("recruit=[]") && emptyRow.Detail.Contains("0 个栏位"), "empty array gives actual zero slots and named field");
            Check(!StartsWith(es, "公开招募 · 栏位 ").Any(), "empty recruit emits no numbered slot rows");

            var malformed = Load("skland-arknights-state.json");
            var md = malformed["data"]!.AsObject();
            md["recruit"] = JsonNode.Parse("""[{}, null, 42, {"state":"future","finishTs":1800000000}]""");
            md.Remove("building");
            var ms = Arknights(malformed);
            var malformedSlots = StartsWith(ms, "公开招募 · 栏位 ");
            Equal(4, malformedSlots.Count, "malformed entries still occupy their true positions");
            foreach (var row in malformedSlots)
            {
                Equal(ProgressKind.Status, row.Kind, "malformed slot stays status");
                Check(!row.Completed && !row.Claimed && !ProgressStatusPresenter.IsFinished(row), "malformed slot not done or claimable");
                CheckOpaque(row, "Ark nights malformed recruit");
            }
            Check(Find(ms, "公开招募 · 栏位 1").Detail.Contains("state（缺失）") && Find(ms, "公开招募 · 栏位 1").Detail.Contains("未确认是否招募中"), "missing state named missing, not treated as zero/idle/done");
            Check(Find(ms, "公开招募 · 栏位 2").Detail.Contains("接口未返回该栏位可识别数据"), "null slot conservative");
            Check(Find(ms, "公开招募 · 栏位 3").Detail.Contains("接口未返回该栏位可识别数据"), "numeric slot conservative");
            Check(Find(ms, "公开招募 · 栏位 4").Detail.Contains("state（future）") && Find(ms, "公开招募 · 栏位 4").Detail.Contains("未确认是否招募中"), "unknown string state retained raw, no guess");

            var missing = Load("skland-arknights-state.json");
            var absentData = missing["data"]!.AsObject();
            absentData.Remove("recruit"); absentData.Remove("building");
            Check(!Arknights(missing).Activities.Any(a => a.Label.StartsWith("公开招募", StringComparison.Ordinal)), "missing recruit and building.hire produce no fabricated rows");
        });

        Program.Run("Arknights: hire refresh count is raw with honest countdown; never locally incremented or dropped when recruit is absent", () =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            GameInfoSnapshot WithHire(Action<JsonObject> mutate, bool retainRecruit = true)
            {
                var root = Load("skland-arknights-state.json");
                var data = root["data"]!.AsObject();
                if (!retainRecruit) data.Remove("recruit");
                mutate(data["building"]!.AsObject()["hire"]!.AsObject());
                return Arknights(root);
            }

            var future = WithHire(h => h["completeWorkTime"] = JsonValue.Create(now + 1800));
            var row = Find(future, "公开招募 · 标签刷新");
            CheckOpaque(row, "Ark nights hire future");
            Check(row.Detail.Contains("刷新次数 2/3") && row.Detail.Contains("下次刷新 ") && row.Detail.Contains("剩余 "), "raw count 2/3 and remaining time to next refresh shown");
            var recruitAbsent = WithHire(h => h["completeWorkTime"] = JsonValue.Create(now + 1800), retainRecruit: false);
            var independent = Find(recruitAbsent, "公开招募 · 标签刷新");
            Check(independent.Detail.Contains("刷新次数 2/3") && independent.Detail.Contains("剩余 "), "building.hire decoded independently even when recruit is not returned");
            Check(!StartsWith(recruitAbsent, "公开招募 · 栏位 ").Any(), "no recruit slot invented from missing recruit");

            var capped = WithHire(h => { h["refreshCount"] = JsonValue.Create(3); h["completeWorkTime"] = JsonValue.Create(now + 3600); });
            var max = Find(capped, "公开招募 · 标签刷新");
            Check(max.Kind == ProgressKind.Status && !max.Completed && !max.Claimed, "refresh cap is neutral status");
            CheckOpaque(max, "Ark nights hire cap");
            Check(max.Detail.Contains("刷新次数 3/3") && max.Detail.Contains("已达可刷新次数上限，无待获取的下次刷新次数"), "count 3 names refresh cap instead of next-refresh countdown");
            Check(!max.Detail.Contains("剩余 ") && !max.Detail.Contains("下次刷新 "), "capped refresh count exposes no next countdown");

            var elapsed = WithHire(h => { h["refreshCount"] = JsonValue.Create(1); h["completeWorkTime"] = JsonValue.Create(now - 60); });
            var stale = Find(elapsed, "公开招募 · 标签刷新");
            CheckOpaque(stale, "Ark nights hire stale");
            Check(stale.Detail.Contains("刷新次数 1/3") && stale.Detail.Contains("completeWorkTime 已过") && stale.Detail.Contains("待重新同步") && stale.Detail.Contains("未本地改写 refreshCount"), "elapsed refresh timestamp reported stale without incrementing returned count");
            Check(!stale.Detail.Contains("剩余 "), "elapsed hire timestamp no positive countdown");

            var noDeadline = WithHire(h => { h["refreshCount"] = JsonValue.Create(2); h.Remove("completeWorkTime"); });
            var nd = Find(noDeadline, "公开招募 · 标签刷新");
            Check(nd.Detail.Contains("刷新次数 2/3") && nd.Detail.Contains("未返回有效 completeWorkTime") && nd.Detail.Contains("无法确认下次刷新/倒计时"), "missing completeWorkTime unknown, no synthesized refresh deadline");
            Check(!nd.Detail.Contains("剩余 "), "missing hire complete time no countdown");

            var noCount = WithHire(h => { h.Remove("refreshCount"); h["completeWorkTime"] = JsonValue.Create(now + 1800); });
            var nc = Find(noCount, "公开招募 · 标签刷新");
            Check(nc.Kind == ProgressKind.Status && !nc.Completed, "missing refreshCount remains status");
            CheckOpaque(nc, "Ark nights hire count missing");
            Check(nc.Detail.Contains("未返回有效 refreshCount") && nc.Detail.Contains("无法确认当前刷新次数") && nc.Detail.Contains("刷新次数未知"), "missing refreshCount explicitly unknown, not zero");
            Check(!nc.Detail.Contains("刷新次数 0/3") && nc.Detail.Contains("completeWorkTime=") && nc.Detail.Contains("剩余 "), "verified future timestamp may be shown raw while count stays unknown");

            var emptyHire = WithHire(h => { h.Remove("refreshCount"); h.Remove("completeWorkTime"); });
            var eh = Find(emptyHire, "公开招募 · 标签刷新");
            Check(eh.Kind == ProgressKind.Status && eh.Detail.Contains("未返回有效 refreshCount") && eh.Detail.Contains("未返回有效 completeWorkTime") && !eh.Detail.Contains("刷新次数 0/3"), "empty hire object fabricates neither count nor timestamp");
            CheckOpaque(eh, "Ark nights hire empty object");

            var absent = WithHire(_ => { }, false);
            var noHire = Load("skland-arknights-state.json");
            noHire["data"]!.AsObject()["building"]!.AsObject().Remove("hire");
            Check(!Arknights(noHire).Activities.Any(a => a.Label == "公开招募 · 标签刷新"), "missing building.hire creates no refresh row");
        });
    }


    private static void RunEndfield()
    {
        Program.Run("Endfield: War Echoes uses only active raw week stars/allPlusTasks, never a derived community rating or guessed maximum", () =>
        {
            var baseline = Endfield(Load("skland-endfield-war-echoes.json"));
            var w = Find(baseline, "战争回响", isEvent: true);
            Equal(ProgressKind.Counter, w.Kind, "raw stars displayed as counter without target");
            Equal(6, w.Current, "active week raw stars=6, not old week 9 or season 7");
            Equal(0, w.Max, "no guessed star maximum");
            Equal("活动", w.Period, "War Echoes period preserved");
            Check(!w.Completed && !w.Claimed, "stars never become completed/claimed automatically");
            Equal(RewardClaim.NotApplicable, w.Reward, "stars no reward semantics");
            Check(w.Detail.Contains("星环赛季") && w.Detail.Contains("第一周"), "only active season and active week named");
            Check(w.Detail.Contains("本周星级 6（stars 接口原值）") && w.Detail.Contains("allPlusTasks=false（接口原值）"), "raw week stars and plus flag labelled as API values");
            Check(!w.Detail.Contains("S+") && !w.Detail.Contains("评级") && !w.Detail.Contains("A 级") && !w.Detail.Contains("B 级"), "no S+/A/B rating derived or labeled official");
            Check(!w.Detail.Contains("历史周") && !w.Detail.Contains("未来周") && !w.Detail.Contains("allPlusTasks=true"), "old/future week and season raw values not shown as current");
            Equal("", Show(w).RightText, "zero max yields no invented denominator/progress bar");
            Equal("", Show(w).DetailSuffix, "counter has no extra derived suffix");
            Check(!ProgressStatusPresenter.IsFinished(w), "counter with stars is not finished");
            Equal("https://example.invalid/war-echo/season.png", w.IconUrl, "season kvImage normalized as public icon URL");
            Equal(1799999500L, w.StartTimestamp, "active week raw start used");
            Equal(1800005000L, w.EndTimestamp, "active week raw end used");

            var allPlus = Load("skland-endfield-war-echoes.json");
            var active = allPlus["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"]![0]!.AsObject()["weeks"]![1]!.AsObject();
            active["stars"] = JsonValue.Create(9); active["allPlusTasks"] = JsonValue.Create(true);
            var ap = Find(Endfield(allPlus), "战争回响", true);
            Equal(9, ap.Current, "raw nine stars retained");
            Equal(0, ap.Max, "nine stars not assumed out of nine");
            Check(ap.Kind == ProgressKind.Counter && !ap.Completed, "nine raw stars and all plus does not create an official completion/grade");
            Check(ap.Detail.Contains("本周星级 9（stars 接口原值）") && ap.Detail.Contains("allPlusTasks=true（接口原值）"), "nine-star all-plus raw booleans shown exactly");
            Check(!ap.Detail.Contains("S+") && !ap.Detail.Contains("S 级") && !ap.Detail.Contains("评级"), "no S+ invented from nine stars and allPlusTasks");

            var noPlus = Load("skland-endfield-war-echoes.json");
            noPlus["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"]![0]!.AsObject()["weeks"]![1]!.AsObject().Remove("allPlusTasks");
            var np = Find(Endfield(noPlus), "战争回响", true);
            Check(np.Kind == ProgressKind.Counter && np.Current == 6 && np.Max == 0, "raw stars still shown when plus marker missing");
            Check(np.Detail.Contains("allPlusTasks 未返回") && !np.Detail.Contains("allPlusTasks=true") && !np.Detail.Contains("allPlusTasks=false"), "missing plus marker unknown, not false or completed");
            Check(!np.Detail.Contains("S+") && !np.Detail.Contains("评级"), "missing plus marker never upgrades to S+");

            var snake = Load("skland-endfield-war-echoes.json");
            var sw = snake["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"]![0]!.AsObject()["weeks"]![1]!.AsObject();
            sw.Remove("allPlusTasks"); sw["all_plus_tasks"] = JsonValue.Create(true);
            var sn = Find(Endfield(snake), "战争回响", true);
            Check(sn.Kind == ProgressKind.Counter && sn.Current == 6 && sn.Detail.Contains("allPlusTasks=true（接口原值）"), "raw snake_case all_plus_tasks tolerated and labeled raw");
        });

        Program.Run("Endfield: raw zero stars is different from missing/unrecognized stars; both missing values remain opaque", () =>
        {
            var zero = Load("skland-endfield-war-echoes.json");
            var zw = zero["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"]![0]!.AsObject()["weeks"]![1]!.AsObject();
            zw["stars"] = JsonValue.Create(0); zw["allPlusTasks"] = JsonValue.Create(false);
            var z = Find(Endfield(zero), "战争回响", true);
            Equal(ProgressKind.Counter, z.Kind, "explicit raw zero stars is a real zero counter");
            Equal(0, z.Current, "zero stars kept as zero"); Equal(0, z.Max, "zero stars does not invent nonzero max");
            Check(z.Detail.Contains("本周星级 0（stars 接口原值）") && z.Detail.Contains("allPlusTasks=false（接口原值）"), "real zero stars/raw false visible as API values");
            Equal("", Show(z).RightText, "real zero with unknown max no denominator/progress bar");
            CheckOpaque(z, "Endfield raw zero stars");

            var missing = Load("skland-endfield-war-echoes.json");
            missing["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"]![0]!.AsObject()["weeks"]![1]!.AsObject().Remove("stars");
            var m = Find(Endfield(missing), "战争回响", true);
            Equal(ProgressKind.Status, m.Kind, "missing stars is unknown status not raw zero");
            Equal(0, m.Max, "missing stars no maximum");
            CheckOpaque(m, "Endfield missing stars");
            Check(m.Detail.Contains("接口未返回 stars，无法确认本周星级") && !m.Detail.Contains("本周星级 0"), "missing stars never written as zero stars");
            Check(m.Detail.Contains("allPlusTasks=false（接口原值）"), "other independently returned raw plus marker still visible");

            var bad = Load("skland-endfield-war-echoes.json");
            bad["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"]![0]!.AsObject()["weeks"]![1]!.AsObject()["stars"] = JsonValue.Create("six");
            var b = Find(Endfield(bad), "战争回响", true);
            Equal(ProgressKind.Status, b.Kind, "unrecognized stars exposes no numeric counter");
            CheckOpaque(b, "Endfield malformed stars");
            Check(b.Detail.Contains("stars 值不可识别（six）") && !b.Detail.Contains("本周星级 0") && !b.Detail.Contains("本周星级 ") && !b.Detail.Contains("评级"), "unrecognized stars raw text retained and no fake numeric progress/grade");
        });

        Program.Run("Endfield: no matching active season/week means unknown, not last historical stars or guessed time windows", () =>
        {
            var between = Load("skland-endfield-war-echoes.json");
            var betweenDetail = between["data"]!.AsObject()["detail"]!.AsObject();
            betweenDetail["currentTs"] = JsonValue.Create(1799995000);
            var bw = Find(Endfield(between), "战争回响", true);
            Equal(ProgressKind.Status, bw.Kind, "gap between weeks inside season is unknown status");
            CheckOpaque(bw, "Endfield no active week");
            Check(bw.Detail.Contains("星环赛季") && bw.Detail.Contains("依据接口 currentTs") && bw.Detail.Contains("未匹配到进行中的周区间") && bw.Detail.Contains("不展示历史周次或推算星级"), "server currentTs basis and no-active-week reason stated");
            Check(!bw.Detail.Contains("本周星级") && !bw.Detail.Contains("历史周 ·") && !bw.Detail.Contains("未来周") && !bw.Detail.Contains("S+"), "no stale/old/future star row or rating in message; only the negated explanation names historical weeks");
            Equal(1799990000L, bw.StartTimestamp, "active season raw start retained on no-active-week status");
            Equal(1800100000L, bw.EndTimestamp, "active season raw end retained on no-active-week status");
            Equal(RewardClaim.NotApplicable, bw.Reward, "unknown week no reward");
            Check(!ProgressStatusPresenter.IsFinished(bw), "unknown week not finished");

            var outside = Load("skland-endfield-war-echoes.json");
            outside["data"]!.AsObject()["detail"]!.AsObject()["currentTs"] = JsonValue.Create(1800200000);
            var ow = Find(Endfield(outside), "战争回响", true);
            Equal(ProgressKind.Status, ow.Kind, "outside all seasons is unknown status");
            CheckOpaque(ow, "Endfield no active season");
            Check(ow.Detail.Contains("依据接口 currentTs") && ow.Detail.Contains("未匹配到进行中的赛季区间") && ow.Detail.Contains("不展示历史赛季或推算星级"), "no active season never falls back to first completed season");
            Check(!ow.Detail.Contains("本周星级") && !ow.Detail.Contains("S+") && !ow.Detail.Contains("历史周"), "outside seasons shows no historical stars/rating");

            var empty = Load("skland-endfield-war-echoes.json");
            empty["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"] = new JsonArray();
            var ew = Find(Endfield(empty), "战争回响", true);
            Equal(ProgressKind.Status, ew.Kind, "explicit empty seasons is unknown status not zero stars");
            CheckOpaque(ew, "Endfield empty seasons");
            Check(ew.Detail.Contains("空赛季列表") && ew.Detail.Contains("warEchoes.seasons=[]") && ew.Detail.Contains("未推断当前星级"), "empty seasons explicitly named, not fabricated zero");
            Equal(0, ew.Current, "empty seasons leaves model default without presented numeric rating"); Equal(0, ew.Max, "empty seasons no maximum");

            var absent = Load("skland-endfield-war-echoes.json");
            absent["data"]!.AsObject()["detail"]!.AsObject().Remove("warEchoes");
            Check(!Endfield(absent).Events.Any(e => e.Label == "战争回响"), "missing warEchoes produces no fabricated event or zero stars");

            var badShape = Load("skland-endfield-war-echoes.json");
            badShape["data"]!.AsObject()["detail"]!.AsObject()["warEchoes"]!.AsObject()["seasons"] = JsonValue.Create("opaque");
            Check(!Endfield(badShape).Events.Any(e => e.Label == "战争回响"), "unrecognized seasons shape produces no guessed stars event");

            foreach (var boundary in new[] { 1799999500L, 1800005000L })
            {
                var edge = Load("skland-endfield-war-echoes.json");
                edge["data"]!.AsObject()["detail"]!.AsObject()["currentTs"] = JsonValue.Create(boundary);
                var e = Find(Endfield(edge), "战争回响", true);
                Check(e.Kind == ProgressKind.Counter && e.Current == 6 && !e.Detail.Contains("S+"), "inclusive active range boundary at " + boundary + " selects current raw week");
            }
        });
    }
}
