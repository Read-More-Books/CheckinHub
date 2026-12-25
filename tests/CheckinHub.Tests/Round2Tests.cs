using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Net;

namespace CheckinHub.Tests;

/// <summary>Offline regressions for cache identity, reminder visibility, and conservative third-party status mappings.</summary>
internal static class Round2Tests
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

    private static ApiResponse Response(string body) => new() { StatusCode = 200, Body = body };

    private static ProgressStat Find(GameInfoSnapshot snapshot, string label)
    {
        var hit = snapshot.Activities.Where(a => a.Label == label).ToList();
        Equal(1, hit.Count, "one activity named " + label);
        return hit[0];
    }

    private static ProgressPresentation Show(ProgressStat stat) => ProgressStatusPresenter.Describe(stat);

    private static void CheckTargetOnly(ProgressStat stat, string label)
    {
        Equal(ProgressKind.Accumulation, stat.Kind, label + " kind");
        Check(!stat.Completed, label + " not completed");
        Check(!ProgressStatusPresenter.IsFinished(stat), label + " still actionable");
        Equal("已达标", Show(stat).DetailSuffix, label + " reached means target only");
    }

    public static void Run()
    {
        Program.Run("signature: canonical fields are collision-resistant and include icon identity", () =>
        {
            ProgressStat Make(string label = "ab", int current = 1, string detail = "c,d", string iconKey = "daily") => new()
            {
                Label = label, Current = current, Max = 4, Detail = detail, Period = "每日|周", Completed = true, Claimed = false,
                Kind = ProgressKind.Reward, Reward = RewardClaim.Claimable, NotYetOpen = false,
                StartTimestamp = 11, EndTimestamp = 22, IconUrl = "https://example.invalid/a,b?x=1", IconKey = iconKey,
            };
            string Sig(ProgressStat stat) { var sb = new StringBuilder(); ProgressSignature.AppendStats(sb, new[] { stat }); return sb.ToString(); }
            var baseline = Make();
            var same = Sig(baseline);
            Equal(same, Sig(Make()), "same semantic fields same signature");
            Check(same.StartsWith("2:ab1;4;3:c,d"), "length-prefixed text followed by terminated numbers");
            var variants = new[]
            {
                Make(label: "a,b"), Make(current: 2), Make(detail: "c,d,1"), Make(iconKey: "weekly"), Make(label: "ab,1;4:"),
            };
            foreach (var variant in variants) Check(same != Sig(variant), "field change must change signature");
            Check(Sig(Make(label: "a,1")).StartsWith("3:a,1"), "embedded comma stays inside the length prefix");
            var whole = new StringBuilder(); ProgressSignature.AppendStats(whole, new[] { Make(label: "a,b"), Make(label: "c") });
            var split = new StringBuilder(); ProgressSignature.AppendStats(split, new[] { Make(label: "a"), Make(label: "b,c") });
            Check(whole.ToString() != split.ToString(), "moving delimiters across item boundary cannot collide");
        });

        Program.Run("visibility: activity reminder candidates honor persisted switch and never warn on unopened future items", () =>
        {
            const long now = 1_800_000_000;
            Equal("show_unopened_activities", ProgressVisibility.PreferenceKey, "shared preference key");
            var future = new ProgressStat { StartTimestamp = now + 60, EndTimestamp = now + 600, Kind = ProgressKind.Status };
            var flagged = new ProgressStat { NotYetOpen = true, EndTimestamp = now + 600, Kind = ProgressKind.Status };
            var ongoing = new ProgressStat { StartTimestamp = now - 60, EndTimestamp = now + 60, Kind = ProgressKind.Status };
            var expired = new ProgressStat { EndTimestamp = now - 1, Kind = ProgressKind.Cleared };
            var claimed = new ProgressStat { EndTimestamp = now + 60, Kind = ProgressKind.Reward, Reward = RewardClaim.Claimed, Completed = true, Claimed = true };
            var finished = new ProgressStat { EndTimestamp = now + 60, Kind = ProgressKind.Finished, Completed = true };
            var noEnd = new ProgressStat { StartTimestamp = now - 60 };
            Check(!ProgressVisibility.ShouldEvaluateActivityExpiry(future, true, now), "future item is never an ending-soon reminder even when shown");
            Check(!ProgressVisibility.ShouldEvaluateActivityExpiry(future, false, now), "hide removes future candidate");
            Check(!ProgressVisibility.ShouldEvaluateActivityExpiry(flagged, false, now), "hide removes explicit unopened");
            Check(ProgressVisibility.ShouldEvaluateActivityExpiry(ongoing, false, now), "ongoing retained when hiding");
            Check(!ProgressVisibility.ShouldEvaluateActivityExpiry(flagged, true, now), "explicit unopened item is never an ending-soon reminder");
            Check(ProgressVisibility.ShouldEvaluateActivityExpiry(expired, false, now), "expired retained for existing expiry logic");
            Check(ProgressVisibility.ShouldEvaluateActivityExpiry(ongoing, true, now + 600), "already-started item remains candidate until expiry logic runs");
            foreach (var item in new[] { claimed, finished, noEnd })
                Check(!ProgressVisibility.ShouldEvaluateActivityExpiry(item, true, now), "claimed/finished/no-end never new reminder candidates");
            Equal(now + 600, future.EndTimestamp, "rule does not mutate item");
        });

        Program.Run("Kuro: weekly count and pass level/exp never infer completion; only verified icons mapped", () =>
        {
            var snapshot = new GameInfoSnapshot();
            var data = JsonNode.Parse("""{"livenessData":{"cur":100,"total":100},"weeklyData":{"cur":3,"total":3},"weeklyRougeData":{"cur":1,"total":4},"battlePassData":[{"cur":12},{"cur":80,"total":200}]}""");
            Invoke(typeof(KuroAdapter), "ParseWuwaWidget", data, snapshot);
            var weekly = Find(snapshot, "周本");
            Equal(ProgressKind.Counter, weekly.Kind, "weekly counter");
            Equal(3, weekly.Current, "weekly current"); Equal(3, weekly.Max, "weekly max");
            Check(!weekly.Completed && !weekly.Claimed && !ProgressStatusPresenter.IsFinished(weekly), "weekly full is not finished");
            Equal("ww_weekly", weekly.IconKey, "weekly icon by response field");
            Equal("3/3", Show(weekly).RightText, "weekly factual ratio"); Equal("", Show(weekly).DetailSuffix, "weekly no reward suffix");
            var live = Find(snapshot, "日活跃度"); CheckTargetOnly(live, "Kuro liveness"); Equal("ww_active", live.IconKey, "liveness verified icon");
            Equal("", Find(snapshot, "冥歌海墟").IconKey, "unverified icon has no key");
            var level = Find(snapshot, "通行证等级");
            Equal(ProgressKind.Status, level.Kind, "level is status"); Check(!level.Completed && !ProgressStatusPresenter.IsFinished(level), "level not finished");
            Equal("等级 12", level.Detail, "level factual detail"); Equal("ww_battlepass", level.IconKey, "level icon");
            var exp = Find(snapshot, "通行证经验");
            Equal(ProgressKind.Accumulation, exp.Kind, "exp kind"); Equal(80, exp.Current, "exp current"); Equal(200, exp.Max, "exp max");
            Check(!exp.Completed && !ProgressStatusPresenter.IsFinished(exp), "partial exp not done"); Equal("ww_battlepass", exp.IconKey, "exp icon");
            var reached = new GameInfoSnapshot();
            Invoke(typeof(KuroAdapter), "ParseWuwaWidget", JsonNode.Parse("""{"battlePassData":[{"cur":80},{"cur":200,"total":200}]}"""), reached);
            CheckTargetOnly(Find(reached, "通行证经验"), "Kuro max pass exp"); Equal("ww_battlepass", Find(reached, "通行证经验").IconKey, "reached exp icon");
        });

        Program.Run("Skland Arknights: routine/reward tracks are target progress; each recruit slot stays conservative", () =>
        {
            var body = """{"code":0,"data":{"routine":{"daily":{"current":100,"total":100},"weekly":{"current":50,"total":100}},"campaign":{"reward":{"current":3,"total":3}},"recruit":[{"state":2},{"state":0},{"state":1}],"tower":{"reward":{"higherItem":{"current":10,"total":10},"lowerItem":{"current":2,"total":5}}}}}""";
            var snapshot = new GameInfoSnapshot();
            Invoke(typeof(SklandAdapter), "ParseArknightsInfo", Response(body), snapshot);
            var daily = Find(snapshot, "每日任务"); CheckTargetOnly(daily, "Skland daily"); Equal(100, daily.Current, "daily current");
            var weekly = Find(snapshot, "每周任务"); Equal(50, weekly.Current, "weekly current"); Equal(100, weekly.Max, "weekly max");
            Check(weekly.Kind == ProgressKind.Accumulation && !weekly.Completed && !ProgressStatusPresenter.IsFinished(weekly) && Show(weekly).DetailSuffix == "", "partial weekly not done");
            var campaign = Find(snapshot, "剿灭作战"); CheckTargetOnly(campaign, "Skland annihilation"); Equal("ak_annihilate", campaign.IconKey, "annihilation verified icon");
            var recruitSlots = snapshot.Activities.Where(a => a.Label.StartsWith("公开招募 · 栏位", StringComparison.Ordinal)).ToList();
            Equal(3, recruitSlots.Count, "each returned recruit slot kept separately");
            Check(!snapshot.Activities.Any(a => a.Label == "公开招募"), "no lossy aggregate row");
            foreach (var recruit in recruitSlots)
            {
                Equal(ProgressKind.Status, recruit.Kind, "recruit status"); Check(!recruit.Completed && !recruit.Claimed && !ProgressStatusPresenter.IsFinished(recruit), "recruit slots never completed/claimed");
                Equal("", Show(recruit).DetailSuffix, "recruit no inferred suffix");
                Equal("", Show(recruit).RightText, "recruit no fabricated ratio");
            }
            Check(recruitSlots[0].Detail.Contains("招募中") && recruitSlots[0].Detail.Contains("state=2") && recruitSlots[0].Detail.Contains("未返回有效 finishTs"), "in-progress slot reports missing deadline honestly");
            foreach (var other in recruitSlots.Skip(1))
                Check(other.Detail.Contains("非招募中") && !other.Detail.Contains("已完成") && !other.Detail.Contains("可领取") && !other.Detail.Contains("可领"), "other state is not completion or claimability");
            var tower = Find(snapshot, "保全派驻奖励");
            Equal(ProgressKind.Counter, tower.Kind, "tower two tracks are counter"); Equal(10, tower.Current, "tower primary current"); Equal(10, tower.Max, "tower primary max");
            Check(tower.Detail.Contains("高级奖励 10/10") && tower.Detail.Contains("基础奖励 2/5"), "both tracks reported");
            Check(!tower.Completed && !tower.Claimed && !ProgressStatusPresenter.IsFinished(tower), "one maxed track is not both complete or claimed");
            Equal("10/10", Show(tower).RightText, "tower ratio"); Equal("", Show(tower).DetailSuffix, "tower no completion suffix"); Equal("ak_stronghold", tower.IconKey, "tower icon key");
            var lowerOnly = new GameInfoSnapshot();
            Invoke(typeof(SklandAdapter), "ParseArknightsInfo", Response("""{"code":0,"data":{"tower":{"reward":{"lowerItem":{"current":4,"total":6}}}}}"""), lowerOnly);
            var lower = Find(lowerOnly, "保全派驻奖励"); Equal(4, lower.Current, "lower-only current"); Equal(6, lower.Max, "lower-only max"); Check(!lower.Completed, "lower partial");
        });

        Program.Run("Skland Endfield: daily, weekly and pass max values are accumulation targets only", () =>
        {
            var snapshot = new GameInfoSnapshot();
            var body = """{"code":0,"data":{"detail":{"dailyMission":{"dailyActivation":100,"maxDailyActivation":100},"weeklyMission":{"score":300,"total":300},"bpSystem":{"curLevel":60,"maxLevel":60}}}}""";
            Invoke(typeof(SklandAdapter), "ParseEndfieldDetail", Response(body), snapshot);
            CheckTargetOnly(Find(snapshot, "每日任务"), "Endfield daily"); Equal("100/100", Show(Find(snapshot, "每日任务")).RightText, "daily factual ratio");
            CheckTargetOnly(Find(snapshot, "每周任务"), "Endfield weekly"); Equal("300/300", Show(Find(snapshot, "每周任务")).RightText, "weekly factual ratio");
            CheckTargetOnly(Find(snapshot, "通行证等级"), "Endfield pass"); Equal("60/60", Show(Find(snapshot, "通行证等级")).RightText, "pass factual ratio");
        });

        Program.Run("Skland events: cleared is distinct from reward claim; future/partial/expired mapped honestly", () =>
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var data = new JsonObject
            {
                ["activity"] = new JsonArray(new JsonObject { ["actId"] = "done" }, new JsonObject { ["actId"] = "partial" }, new JsonObject { ["actId"] = "future" }, new JsonObject { ["actId"] = "expired" }),
                ["activityInfoMap"] = new JsonObject
                {
                    ["done"] = new JsonObject { ["name"] = "全通活动", ["type"] = "TYPE_ACT", ["startTime"] = now - 100, ["endTime"] = now + 3600 },
                    ["partial"] = new JsonObject { ["name"] = "部分活动", ["type"] = "TYPE_ACT", ["startTime"] = now - 100, ["endTime"] = now + 3600 },
                    ["future"] = new JsonObject { ["name"] = "未来活动", ["type"] = "TYPE_ACT", ["startTime"] = now + 3600, ["endTime"] = now + 7200 },
                    ["expired"] = new JsonObject { ["name"] = "过期活动", ["type"] = "TYPE_ACT", ["startTime"] = now - 7200, ["endTime"] = now - 100 },
                },
            };
            ((JsonObject)data["activity"]![0]!)["zones"] = new JsonArray(new JsonObject { ["clearedStage"] = 3, ["totalStage"] = 3 }, new JsonObject { ["clearedStage"] = 3, ["totalStage"] = 3 });
            ((JsonObject)data["activity"]![1]!)["zones"] = new JsonArray(new JsonObject { ["clearedStage"] = 3, ["totalStage"] = 6 });
            var snapshot = new GameInfoSnapshot();
            Invoke(typeof(SklandAdapter), "ParseArknightsActivities", data, snapshot);
            Equal(3, snapshot.Events.Count, "expired activity not listed");
            var done = snapshot.Events.Single(e => e.Label == "全通活动");
            Equal(ProgressKind.Cleared, done.Kind, "cleared kind"); Check(done.Completed && !done.Claimed, "cleared factual, not reward claimed");
            Equal("已通关", done.Detail, "cleared detail"); Equal("已通关", Show(done).RightText, "cleared right"); Equal("已通关", Show(done).DetailSuffix, "cleared suffix is clear wording only"); Check(!Show(done).DetailSuffix.Contains("领"), "cleared suffix is not reward claim"); Check(ProgressStatusPresenter.IsFinished(done), "cleared finished");
            var partial = snapshot.Events.Single(e => e.Label == "部分活动"); Equal(3, partial.Current, "partial current"); Equal(6, partial.Max, "partial max"); Check(!partial.Completed && !ProgressStatusPresenter.IsFinished(partial), "partial not cleared"); Equal("3/6", Show(partial).RightText, "partial ratio");
            var future = snapshot.Events.Single(e => e.Label == "未来活动"); Check(!future.Completed && !ProgressStatusPresenter.IsFinished(future), "future not finished"); Equal("即将开始", future.Detail, "future detail"); Check(ProgressVisibility.IsUnopened(future, now), "future is unopened by timestamp");
        });

        Program.Run("Netease: completed and applied are independent facts for benefit bags", () =>
        {
            ProgressStat Bag(bool completed, bool applied, string flag = "hasApplay", string period = "DAY") => NeteaseAdapter.DescribeRewardBag((JsonObject)JsonNode.Parse("{\"title\":\"每日福利\",\"rewardBagPeriodLimitType\":\"" + period + "\",\"completed\":" + (completed ? "true" : "false") + ",\"" + flag + "\":" + (applied ? "true" : "false") + ",\"taskResults\":[{\"desc\":\"每日签到\",\"actual\":3,\"target\":3}]}")!);
            var ongoing = Bag(false, false);
            Equal(ProgressKind.Reward, ongoing.Kind, "ongoing kind"); Equal(RewardClaim.Unknown, ongoing.Reward, "ongoing claim unknown"); Check(!ongoing.Completed && !ongoing.Claimed && !ProgressStatusPresenter.IsFinished(ongoing), "ongoing not complete");
            Equal("每日签到", ongoing.Label, "task description label"); Equal("每日福利 · 进行中", ongoing.Detail, "ongoing detail"); Equal("每日", ongoing.Period, "DAY period");
            Equal("3/3", Show(ongoing).RightText, "ongoing factual progress"); Equal("", Show(ongoing).DetailSuffix, "ongoing no claim suffix");
            var claimable = Bag(true, false);
            Equal(RewardClaim.Claimable, claimable.Reward, "completed unapplied claimable"); Check(claimable.Completed && !claimable.Claimed && !ProgressStatusPresenter.IsFinished(claimable), "claimable waits for user");
            Equal("每日福利 · 奖励待领取", claimable.Detail, "claimable keeps benefit title and task description");
            Equal("可领取", Show(claimable).RightText, "claimable right"); Equal("奖励待领取", Show(claimable).DetailSuffix, "claimable suffix");
            var claimed = Bag(true, true);
            Equal(RewardClaim.Claimed, claimed.Reward, "completed applied claimed"); Check(claimed.Completed && claimed.Claimed && ProgressStatusPresenter.IsFinished(claimed), "claimed finished");
            Equal("已领取", Show(claimed).RightText, "claimed right"); Equal("奖励已领取", Show(claimed).DetailSuffix, "claimed suffix");
            var alias = Bag(false, true, "hasApply", "WEEK");
            Equal(RewardClaim.Claimed, alias.Reward, "hasApply alias respected"); Equal("每周", alias.Period, "WEEK period"); Check(!alias.Completed && alias.Claimed, "applied might be recorded without completed flag"); Equal("已领取", Show(alias).RightText, "applied wins for claim wording");
        });

        Program.Run("HSR events: sign states distinguish finished, signed-today and unclaimed reward", () =>
        {
            const long now = 1_800_000_000;
            JsonObject Act(string name, string type, string status, long start, long end, bool finished = false) => new()
            {
                ["name"] = name, ["act_type"] = type, ["act_status"] = status, ["all_finished"] = finished,
                ["time_info"] = new JsonObject { ["start_ts"] = start, ["end_ts"] = end },
            };
            var data = new JsonObject
            {
                ["act_list"] = new JsonArray(
                    Act("签到已领", "ActivityTypeSign", "SignStatusFinish", now - 100, now + 3600),
                    Act("签到待领", "ActivityTypeSign", "SignStatusUnclaimed", now - 100, now + 3600),
                    Act("今日已签", "ActivityTypeSign", "SignStatusSignedToday", now - 100, now + 3600),
                    Act("双倍未开", "ActivityTypeDouble", "DoubleRewardActStatusUnopened", now - 100, now + 3600),
                    Act("过期签到", "ActivityTypeSign", "SignStatusUnclaimed", now - 3600, now - 1),
                    Act("已折叠完成", "ActivityTypeSign", "SignStatusUnclaimed", now - 100, now + 3600, finished: true)),
            };
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyStarRailEvents(data, events, now);
            Equal(4, events.Count, "expired and all_finished activities excluded");
            ProgressStat Event(string name) { Equal(1, events.Count(e => e.Label == name), "one event " + name); return events.Single(e => e.Label == name); }
            var finish = Event("签到已领"); Equal(ProgressKind.Finished, finish.Kind, "SignStatusFinish kind"); Equal(RewardClaim.NotApplicable, finish.Reward, "SignStatusFinish reward N/A"); Check(finish.Completed && !finish.Claimed, "finished means session finished not reward claimed"); Equal("已完成", finish.Detail, "finish detail"); Equal("已完成", Show(finish).RightText, "finish right"); Check(ProgressStatusPresenter.IsFinished(finish), "finish dismissed");
            var unclaimed = Event("签到待领"); Equal(ProgressKind.Reward, unclaimed.Kind, "SignStatusUnclaimed kind"); Equal(RewardClaim.Claimable, unclaimed.Reward, "SignStatusUnclaimed claimable"); Check(!unclaimed.Completed && !unclaimed.Claimed && !ProgressStatusPresenter.IsFinished(unclaimed), "unclaimed remains actionable"); Equal("有待领取奖励", unclaimed.Detail, "unclaimed detail"); Equal("可领取", Show(unclaimed).RightText, "unclaimed right"); Equal("奖励待领取", Show(unclaimed).DetailSuffix, "unclaimed suffix");
            var signed = Event("今日已签"); Equal(ProgressKind.Finished, signed.Kind, "signed today kind"); Equal("今日已签到", signed.Detail, "signed today detail"); Check(signed.Completed && signed.Reward == RewardClaim.NotApplicable, "daily check-in not reward claim");
            var doubleOpen = Event("双倍未开"); Equal(ProgressKind.Status, doubleOpen.Kind, "double activity status"); Check(!doubleOpen.Completed && !ProgressStatusPresenter.IsFinished(doubleOpen), "unopened double not done"); Check(doubleOpen.NotYetOpen, "double unopened flag"); Equal("即将开启", doubleOpen.Detail, "double unopened detail"); Check(ProgressVisibility.IsUnopened(doubleOpen, now), "unopened visibility rule reads explicit flag");
        });

        Program.Run("HSR challenges: finish/unopened/future/ongoing are not reward claims", () =>
        {
            const long now = 1_800_000_000;
            JsonObject Challenge(string name, string status, long start, long end, int current, int max) => new()
            {
                ["name_mi18n"] = name, ["status"] = status, ["challenge_type"] = "challengeTypeTest", ["current_progress"] = current, ["total_progress"] = max,
                ["time_info"] = new JsonObject { ["start_ts"] = start, ["end_ts"] = end },
            };
            var data = new JsonObject
            {
                ["challenge_list"] = new JsonArray(
                    Challenge("挑战已结束", "challengeStatusFinish", now - 100, now + 3600, 6, 6),
                    Challenge("挑战未开启", "challengeStatusUnopened", now - 100, now + 3600, 0, 6),
                    Challenge("挑战未来", "challengeStatusOpen", now + 3600, now + 7200, 0, 6),
                    Challenge("挑战进行中", "challengeStatusOpen", now - 100, now + 3600, 2, 6),
                    Challenge("挑战已过期", "challengeStatusOpen", now - 3600, now - 1, 1, 6)),
            };
            var events = new List<ProgressStat>();
            MiHoYoAdapter.ApplyStarRailEvents(data, events, now);
            Equal(4, events.Count, "expired challenge excluded");
            ProgressStat Event(string name) { Equal(1, events.Count(e => e.Label == name), "one challenge " + name); return events.Single(e => e.Label == name); }
            var done = Event("挑战已结束"); Equal(ProgressKind.Finished, done.Kind, "challenge finished kind"); Check(done.Completed && !done.Claimed && done.Reward == RewardClaim.NotApplicable, "finished challenge not reward claim"); Equal("本期已完成", done.Detail, "challenge finished detail"); Equal("已完成", Show(done).RightText, "challenge finished right"); Check(ProgressStatusPresenter.IsFinished(done), "finished challenge dismissed");
            var unopened = Event("挑战未开启"); Equal(ProgressKind.Status, unopened.Kind, "unopened status"); Check(!unopened.Completed && !ProgressStatusPresenter.IsFinished(unopened) && unopened.NotYetOpen, "unopened not done"); Equal("尚未开启", unopened.Detail, "unopened detail");
            var future = Event("挑战未来"); Equal(ProgressKind.Status, future.Kind, "future status"); Check(!future.Completed && future.NotYetOpen, "future not yet open"); Equal("即将开始", future.Detail, "future detail");
            var active = Event("挑战进行中"); Equal(ProgressKind.Counter, active.Kind, "active counter"); Equal(2, active.Current, "active current"); Equal(6, active.Max, "active max"); Check(!active.Completed && !active.NotYetOpen && !ProgressStatusPresenter.IsFinished(active), "active not done"); Equal("进行中", active.Detail, "active detail"); Equal("2/6", Show(active).RightText, "active ratio"); Equal("", Show(active).DetailSuffix, "active no claim suffix");
        });
    }
}
