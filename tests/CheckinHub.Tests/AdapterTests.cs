using System.Reflection;
using System.Text.Json.Nodes;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

internal static class AdapterTests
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

    private static GameInfoSnapshot Parse(string method, string json)
    {
        var info = typeof(MiHoYoAdapter).GetMethod(method, BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("parser not found: " + method);
        var snapshot = new GameInfoSnapshot();
        try
        {
            info.Invoke(null, new object?[] { JsonNode.Parse(json), snapshot });
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            throw new InvalidOperationException("parser threw: " + ex.InnerException.Message, ex.InnerException);
        }
        return snapshot;
    }

    private static ProgressStat Item(GameInfoSnapshot snapshot, string label)
    {
        var matches = snapshot.Activities.Where(a => a.Label == label).ToList();
        if (matches.Count != 1)
            throw new InvalidOperationException($"expected one activity [{label}], found {matches.Count}; present: {string.Join(" | ", snapshot.Activities.Select(a => a.Label))}");
        return matches[0];
    }

    public static void Run()
    {
        Program.Run("Genshin daily: unfinished / finished-unclaimed / claimed are distinct", () =>
        {
            var unfinished = Item(Parse("ParseGenshinNote", """{"finished_task_num":0,"total_task_num":4,"is_extra_task_reward_received":false}"""), "每日委托");
            Equal(ProgressKind.Reward, unfinished.Kind, "kind");
            Equal(RewardClaim.Unknown, unfinished.Reward, "unfinished reward unknown");
            Check(!unfinished.Completed && !ProgressStatusPresenter.IsFinished(unfinished), "unfinished not done");
            Equal("0/4", ProgressStatusPresenter.Describe(unfinished).RightText, "unfinished right");
            var claimable = Item(Parse("ParseGenshinNote", """{"finished_task_num":4,"total_task_num":4,"is_extra_task_reward_received":false}"""), "每日委托");
            Equal(ProgressKind.Reward, claimable.Kind, "kind");
            Equal(RewardClaim.Claimable, claimable.Reward, "finished but unclaimed");
            Check(claimable.Completed && !claimable.Claimed, "factual completed, not claimed");
            var view = ProgressStatusPresenter.Describe(claimable);
            Equal("可领取", view.RightText, "claimable right");
            Equal("奖励待领取", view.DetailSuffix, "claimable suffix");
            Check(!ProgressStatusPresenter.IsFinished(claimable), "claimable remains actionable");
            var claimed = Item(Parse("ParseGenshinNote", """{"finished_task_num":4,"total_task_num":4,"is_extra_task_reward_received":true}"""), "每日委托");
            Equal(RewardClaim.Claimed, claimed.Reward, "claimed");
            Equal("已领取", ProgressStatusPresenter.Describe(claimed).RightText, "claimed right");
            Equal(ProgressTone.Muted, ProgressStatusPresenter.Describe(claimed).BarTone, "claimed color is not active accent");
            Check(ProgressStatusPresenter.IsFinished(claimed), "claimed done");
        });
        Program.Run("Genshin weekly discount: remaining count 0 / middle / max never becomes finished", () =>
        {
            foreach (var (remain, expected) in new[] { (0, "本周减半次数已用完"), (2, "本周还可享受减半 2 次") })
            {
                var json = $"{{\"finished_task_num\":0,\"total_task_num\":4,\"is_extra_task_reward_received\":false,\"remain_resin_discount_num\":{remain},\"resin_discount_num_limit\":3}}";
                var discount = Item(Parse("ParseGenshinNote", json), "周本减半剩余");
                Equal(ProgressKind.QuotaRemaining, discount.Kind, "kind");
                Equal(remain, discount.Current, "current is remaining budget");
                Equal(3, discount.Max, "max budget");
                Check(!discount.Completed, "not completed");
                Equal(expected, ProgressStatusPresenter.Describe(discount).DetailSuffix, "remaining wording");
                Check(!ProgressStatusPresenter.IsFinished(discount), "discount not finished");
            }
        });
        Program.Run("Genshin expedition: a completed expedition is claimable, not all expeditions claimed", () =>
        {
            var json = """{"finished_task_num":0,"total_task_num":4,"is_extra_task_reward_received":false,"max_expedition_num":5,"expeditions":[{"status":"Finished","remained_time":0},{"status":"Ongoing","remained_time":3600}]}""";
            var exp = Item(Parse("ParseGenshinNote", json), "探索派遣");
            Equal(ProgressKind.Accumulation, exp.Kind, "kind");
            Equal(RewardClaim.Claimable, exp.Reward, "claimable");
            Equal(1, exp.Current, "finished count");
            Equal(5, exp.Max, "capacity");
            Check(!exp.Completed && !ProgressStatusPresenter.IsFinished(exp), "not completed whole system");
            Equal("已有可领取奖励", ProgressStatusPresenter.Describe(exp).DetailSuffix, "hint claim");
        });

        Program.Run("HSR training/simulated/divergent scores: reaching target is 已达标 only", () =>
        {
            var json = """{"current_train_score":500,"max_train_score":500,"current_rogue_score":14000,"max_rogue_score":14000,"rogue_tourn_weekly_cur":8000,"rogue_tourn_weekly_max":14000,"weekly_cocoon_cnt":0,"weekly_cocoon_limit":3,"accepted_epedition_num":0,"total_expedition_num":0}""";
            var snap = Parse("ParseStarRailNote", json);
            foreach (var label in new[] { "每日实训", "模拟宇宙积分", "差分宇宙积分" })
            {
                var stat = Item(snap, label);
                Equal(ProgressKind.Accumulation, stat.Kind, label + " kind");
                Check(!stat.Completed && !stat.Claimed && stat.Reward == RewardClaim.NotApplicable, label + " no reward claim inferred");
                var view = ProgressStatusPresenter.Describe(stat);
                Check(view.DetailSuffix == "已达标" || (label == "差分宇宙积分" && view.DetailSuffix == ""), label + " suffix=" + view.DetailSuffix);
                Check(!view.RightText.Contains("已完成") && !view.RightText.Contains("已领取") && !view.DetailSuffix.Contains("已完成"), label + " no false finish");
                Check(!ProgressStatusPresenter.IsFinished(stat), label + " remains actionable");
            }
        });
        Program.Run("HSR Echo of War rewards: remaining counter 0/2/3/over-limit never means claimed", () =>
        {
            foreach (var (raw, remaining, wording) in new[]
            {
                (0, 0, "本周已无可领取奖励"),
                (2, 2, "本周还可获取奖励 2 次"),
                (3, 3, "本周还可获取奖励 3 次"),
                (5, 3, "本周还可获取奖励 3 次"),
                (-1, 0, "本周已无可领取奖励"),
            })
            {
                var json = $"{{\"current_train_score\":0,\"max_train_score\":500,\"current_rogue_score\":0,\"max_rogue_score\":14000,\"rogue_tourn_weekly_cur\":0,\"rogue_tourn_weekly_max\":8000,\"weekly_cocoon_cnt\":{raw},\"weekly_cocoon_limit\":3,\"accepted_epedition_num\":0,\"total_expedition_num\":0}}";
                var stat = Item(Parse("ParseStarRailNote", json), "历战余响");
                Equal(ProgressKind.RewardChancesRemaining, stat.Kind, "dedicated kind, not resin discount or used-count");
                Equal(remaining, stat.Current, "current is clamped remaining reward chances");
                Equal(3, stat.Max, "limit is total weekly chances");
                Check(!stat.Completed && !stat.Claimed && stat.Reward == RewardClaim.NotApplicable, "not completed and not a claimed record");
                var view = ProgressStatusPresenter.Describe(stat);
                Equal($"剩余 {remaining}/3", view.RightText, "right explicitly says remaining");
                Equal(wording, view.DetailSuffix, "presenter weekly remaining wording");
                Equal(wording, stat.Detail, "adapter detail matches remaining wording for other consumers");
                Equal(ProgressTone.Neutral, view.TextTone, "never success/claimed color");
                Equal(ProgressTone.Accent, view.BarTone, "bar stays accent");
                var allCopy = stat.Label + " " + stat.Detail + " " + view.RightText + " " + view.DetailSuffix;
                foreach (var forbidden in new[] { "已领取", "已领完", "已完成", "已达标" })
                    Check(!allCopy.Contains(forbidden, StringComparison.Ordinal), $"remaining={remaining} must not render {forbidden}: {allCopy}");
                Check(!ProgressStatusPresenter.IsFinished(stat), "zero remaining never dismisses as claimed/finished");
            }
        });
        Program.Run("HSR expedition counts alone: ambiguous capacity fields stay conservative", () =>
        {
            var json = """{"current_train_score":0,"max_train_score":500,"current_rogue_score":0,"max_rogue_score":14000,"rogue_tourn_weekly_cur":0,"rogue_tourn_weekly_max":8000,"weekly_cocoon_cnt":0,"weekly_cocoon_limit":3,"accepted_epedition_num":4,"total_expedition_num":4}""";
            var stat = Item(Parse("ParseStarRailNote", json), "探索派遣");
            Equal(ProgressKind.Status, stat.Kind, "no inference from accepted>=total");
            Check(!stat.Completed && !stat.Claimed && stat.Reward == RewardClaim.NotApplicable, "not complete/claimed");
            Equal("", ProgressStatusPresenter.Describe(stat).RightText, "no fabricated ratio");
            Equal("", ProgressStatusPresenter.Describe(stat).DetailSuffix, "no fabricated finish");
            Check(stat.Detail.Contains("accepted=4") && stat.Detail.Contains("未确认"), "detail exposes uncertainty");
            Check(!ProgressStatusPresenter.IsFinished(stat), "ambiguous status never dismissed as finished");
        });
        Program.Run("HSR expedition status list: Finished is claimable; Ongoing not counted as finished", () =>
        {
            var json = """{"current_train_score":0,"max_train_score":500,"current_rogue_score":0,"max_rogue_score":14000,"rogue_tourn_weekly_cur":0,"rogue_tourn_weekly_max":8000,"weekly_cocoon_cnt":0,"weekly_cocoon_limit":3,"accepted_epedition_num":4,"total_expedition_num":4,"expeditions":[{"status":"Finished","remained_time":120},{"status":"Ongoing","remained_time":120}]}""";
            var stat = Item(Parse("ParseStarRailNote", json), "探索派遣");
            Equal(ProgressKind.Accumulation, stat.Kind, "kind");
            Equal(1, stat.Current, "Finished count overrides stale timer");
            Equal(2, stat.Max, "actual listed total");
            Equal(RewardClaim.Claimable, stat.Reward, "claimable reward");
            Check(!stat.Completed && !ProgressStatusPresenter.IsFinished(stat), "not finished/claimed");
            Equal("已有可领取奖励", ProgressStatusPresenter.Describe(stat).DetailSuffix, "hint claim");
        });

        Program.Run("ZZZ: activity targets, scratch card, video store, bounty, survey, membership", () =>
        {
            var json = """{"vitality":{"current":200,"max":200},"weekly_task":{"cur_point":100,"max_point":100},"card_sign":false,"vhs_sale":{"sale_state":"SaleStateDoing"},"hollow_zero":{"bounty_commission":{"num":2,"total":2},"survey_points":{"num":3,"total":3,"is_max_level":false}},"member_card":{"is_open":true}}""";
            var snap = Parse("ParseZzzNote", json);
            foreach (var label in new[] { "每日活跃度", "丽都周纪", "零号空洞悬赏", "调查点数" })
            {
                var stat = Item(snap, label);
                Equal(ProgressKind.Accumulation, stat.Kind, label + " kind");
                Check(!stat.Completed, label + " not complete");
                var view = ProgressStatusPresenter.Describe(stat);
                Check(view.DetailSuffix == "已达标", label + " is target reached not finished");
                Check(!view.RightText.Contains("已领取") && !view.RightText.Contains("已完成"), label + " no reward/finish wording");
                Check(!ProgressStatusPresenter.IsFinished(stat), label + " not dismissed");
            }
            var scratch = Item(snap, "刮刮乐");
            Equal(ProgressKind.Finished, scratch.Kind, "scratch kind");
            Check(!scratch.Completed && !scratch.Claimed, "scratch not done yet");
            Equal("0/1", ProgressStatusPresenter.Describe(scratch).RightText, "scratch pending");
            Check(!ProgressStatusPresenter.IsFinished(scratch), "pending scratch not finished");
            var shop = Item(snap, "录像店经营");
            Equal(ProgressKind.Status, shop.Kind, "doing shop is status");
            Check(!shop.Completed && !ProgressStatusPresenter.IsFinished(shop), "doing shop not finished");
            Equal("", ProgressStatusPresenter.Describe(shop).RightText, "doing shop not masquerade reward/profile progress");
            Check(shop.Detail == "正在营业（SaleStateDoing）", "shop detail");
            var card = Item(snap, "绳网会员");
            Equal(ProgressKind.Status, card.Kind, "membership status");
            Check(!card.Completed && !ProgressStatusPresenter.IsFinished(card), "opened membership card not a finished daily");
            Equal("", ProgressStatusPresenter.Describe(card).DetailSuffix, "membership detail is factual status only");
            Check(card.Detail.Contains("已开通"), "membership open is factual");
            Check(card.Detail.Contains("is_open") == false && card.Detail.Contains("exp_time") && card.Detail.Contains("未返回"), "missing membership fields remain unknown");
        });
        Program.Run("ZZZ: card markers are factual; SaleStateDone is pending settlement, not proven claimable", () =>
        {
            var ready = Parse("ParseZzzNote", """{"vhs_sale":{"sale_state":"SaleStateDone"}}""");
            var shop = Item(ready, "录像店经营");
            Equal(ProgressKind.Status, shop.Kind, "Done is a settlement stage without a returned claim flag");
            Equal(RewardClaim.NotApplicable, shop.Reward, "cannot claim a reward the payload does not confirm");
            Check(!shop.Completed && !shop.Claimed && !ProgressStatusPresenter.IsFinished(shop), "settlement is not finished or claimed");
            Equal("", ProgressStatusPresenter.Describe(shop).RightText, "no fabricated claim right");
            Equal("", ProgressStatusPresenter.Describe(shop).DetailSuffix, "no claim suffix");
            Check(shop.Detail.Contains("待结算") && shop.Detail.Contains("是否可领取未确认"), "honest pending-settlement wording");
            foreach (var token in new[] { "true", "\"CardSignDone\"" })
            {
                var done = Item(Parse("ParseZzzNote", "{\"vhs_sale\":{\"sale_state\":\"SaleStateNo\"},\"card_sign\":" + token + "}"), "刮刮乐");
                Equal(ProgressKind.Finished, done.Kind, "done kind");
                Check(done.Completed && !done.Claimed, "done is finished not claimed reward");
                Equal("已完成", ProgressStatusPresenter.Describe(done).RightText, "scratch done");
                Check(ProgressStatusPresenter.IsFinished(done), "done scratch no longer attentional");
                var closedFixture = "{\"vhs_sale\":{\"sale_state\":\"SaleStateNo\"},\"card_sign\":" + token + "}";
                Equal("等待营业（SaleStateNo）", Item(Parse("ParseZzzNote", closedFixture), "录像店经营").Detail, "closed shop status");
            }
        });

        Program.Run("Honkai3: training score has no claim inference; unopened realm stays neutral", () => {
            var baseJson = "\"current_stamina\":100,\"max_stamina\":200,";
            var snap = Parse("ParseHonkai3Note", """{STAMINA"current_train_score":100,"max_train_score":100,"greedy_endless":{"cur_reward":5,"max_reward":5,"is_open":true},"ultra_endless":{"group_level":"苦痛","challenge_score":123},"battle_field":{"cur_reward":1,"max_reward":2,"cur_sss_reward":3,"max_sss_reward":4},"god_war":{"cur_reward":2,"max_reward":4}}""".Replace("STAMINA", baseJson));
            var train = Item(snap, "每日训练");
            Equal(ProgressKind.Accumulation, train.Kind, "training kind");
            Check(!train.Completed && !train.Claimed, "training not complete/claimed");
            Equal("已达标", ProgressStatusPresenter.Describe(train).DetailSuffix, "training target reached");
            var greedy = Item(snap, "往世乐土");
            Equal(ProgressKind.Accumulation, greedy.Kind, "open realm progress");
            Check(!greedy.Completed, "greedy not marked finished");
            Check(greedy.Detail.Contains("领取状态以游戏内为准"), "greedy keeps reward uncertainty");
            Equal("已达标", ProgressStatusPresenter.Describe(greedy).DetailSuffix, "open realm score reached");
            Check(!ProgressStatusPresenter.IsFinished(greedy), "greedy remains attention-worthy");
            foreach (var label in new[] { "超弦空间", "记忆战场", "万象虚境" })
            {
                var stat = Item(snap, label);
                Check(!stat.Completed && !ProgressStatusPresenter.IsFinished(stat), label + " not finished");
                Check(ProgressStatusPresenter.Describe(stat).DetailSuffix != "已领取", label + " no claimed inference");
            }
            var closed = Item(Parse("ParseHonkai3Note", """{STAMINA"greedy_endless":{"cur_reward":5,"max_reward":5,"is_open":false}}""".Replace("STAMINA", baseJson)), "往世乐土");
            Equal(ProgressKind.Status, closed.Kind, "closed realm neutral");
            Check(!closed.Completed && !ProgressStatusPresenter.IsFinished(closed), "closed not finished");
            Equal("", ProgressStatusPresenter.Describe(closed).RightText, "closed no stale progress claim");
            Equal("", ProgressStatusPresenter.Describe(closed).DetailSuffix, "closed no reached wording");
            Check(closed.Detail == "未开放", "closed factual detail");
        });
    }
}
