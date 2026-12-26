using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>R13: grouped progress and game-first ending digest. Pure offline tests, no accounts or network.</summary>
internal static class Round6UXTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    public static void Run(Action<string, Action> run)
    {
        run("R13 group: dispatch children fold under one heading, aggregate stays authoritative and inputs stay intact", () =>
        {
            var a = new ProgressStat { Label = "探索派遣 #1", Kind = ProgressKind.Finished, Completed = true };
            var b = new ProgressStat { Label = "探索派遣 · 矿场", Kind = ProgressKind.Status, Detail = "进行中" };
            var aggregate = new ProgressStat { Label = "探索派遣", Kind = ProgressKind.Accumulation, Current = 1, Max = 2, Reward = RewardClaim.Claimable };
            var input = new[] { a, b, aggregate };
            var groups = ProgressDisplayGrouping.Group(input);
            Equal(1, groups.Count, "children and parent become one group");
            var group = groups[0];
            Check(group.IsGrouped, "two primary rows are collapsible");
            Equal("探索派遣", group.Title, "group title");
            Equal(2, ProgressDisplayGrouping.PrimaryCount(group), "two projects without the aggregate row");
            Check(group.Aggregate == aggregate, "adapter aggregate retained by reference");
            Check(group.Items.Count == 2 && group.Items[0] == a && group.Items[1] == b, "child order preserved");
            Equal("2 项 · 1/2", ProgressDisplayGrouping.CollapsedSummary(group), "collapsed shows count and honest aggregate progress");
            Check(!ProgressDisplayGrouping.CollapsedSummary(group).Contains("已领取"), "aggregate claimability is not rendered as claimed");
            Check(ProgressDisplayGrouping.ExpandedAriaLabel(group, false).Contains("已折叠") && ProgressDisplayGrouping.ExpandedAriaLabel(group, true).Contains("已展开"), "accessibility state matches disclosure");
            Equal(3, input.Length, "input length unchanged");
            Equal("探索派遣 #1", a.Label, "child label unchanged");
        });

        run("R13 group: ordinary rows survive, singletons are not unnecessarily folded", () =>
        {
            var soloChild = new ProgressStat { Label = "探索派遣 #1", Kind = ProgressKind.Status, Detail = "进行中" };
            var soloParent = new ProgressStat { Label = "探索派遣", Kind = ProgressKind.Status, Detail = "仅返回一项" };
            var plain = new ProgressStat { Label = "每日委托", Kind = ProgressKind.Accumulation, Current = 3, Max = 4 };
            var single = ProgressDisplayGrouping.Group(new[] { soloChild, soloParent, plain });
            Equal(3, single.Count, "single child and parent remain ordinary rows, no item gets dropped");
            Check(single.All(g => !g.IsGrouped), "nothing folds for a single project");
            Check(single[0].Aggregate == soloChild && single[1].Aggregate == soloParent && single[2].Aggregate == plain, "each ordinary row renders its real stat rather than a null aggregate");
            var groups = ProgressDisplayGrouping.Group(new[] { plain, soloChild });
            Equal("每日委托", groups[0].Title, "unrelated daily stays in original order and is not swallowed by dispatch prefix");
            Equal(2, groups.Count, "ordinary + child singleton both present");
            Equal(0, ProgressDisplayGrouping.Group(null).Count, "null tolerated");
            Equal(0, ProgressDisplayGrouping.Group(Array.Empty<ProgressStat>()).Count, "empty tolerated");
        });

        run("R13 group: HSR named and numbered dispatch mix; unrelated #title is not guessed as a group", () =>
        {
            var input = new[]
            {
                new ProgressStat { Label = "探索派遣 · 布洛妮娅", Kind = ProgressKind.Status },
                new ProgressStat { Label = "每日实训", Kind = ProgressKind.Accumulation, Current = 100, Max = 500 },
                new ProgressStat { Label = "探索派遣 #2", Kind = ProgressKind.Finished, Completed = true },
                new ProgressStat { Label = "探索派遣", Kind = ProgressKind.Accumulation, Current = 1, Max = 2 },
                new ProgressStat { Label = "混沌回忆 #12", Kind = ProgressKind.Counter, Current = 3, Max = 12 },
                new ProgressStat { Label = "版本活动 #?", Kind = ProgressKind.Counter, Current = 1, Max = 3 },
            };
            var groups = ProgressDisplayGrouping.Group(input);
            Equal(4, groups.Count, "one dispatch group plus three ordinary rows");
            Check(groups[0].IsGrouped && groups[0].Items.Count == 2 && groups[0].Aggregate == input[3], "mixed separators belong to the same dispatch group");
            Equal("2 项 · 1/2", ProgressDisplayGrouping.CollapsedSummary(groups[0]), "aggregate right text shown in collapsed heading");
            Check(!groups[1].IsGrouped && groups[1].Aggregate == input[1], "daily row intact");
            Check(!groups[2].IsGrouped && groups[2].Aggregate == input[4], "challenge number is not a mechanical dispatch child");
            Check(!groups[3].IsGrouped && groups[3].Aggregate == input[5], "non-numeric hash tail never guessed");
        });

        run("R13 group: recruit slots fold, refresh count is auxiliary and never becomes a fourth slot", () =>
        {
            var input = new[]
            {
                new ProgressStat { Label = "公开招募 · 栏位 1", Kind = ProgressKind.Status, Detail = "招募中" },
                new ProgressStat { Label = "公开招募 · 栏位 2", Kind = ProgressKind.Status, Detail = "空闲" },
                new ProgressStat { Label = "公开招募 · 栏位 3", Kind = ProgressKind.Status, Detail = "招募中" },
                new ProgressStat { Label = "公开招募 · 标签刷新", Kind = ProgressKind.Status, Detail = "刷新次数 1/3" },
            };
            var groups = ProgressDisplayGrouping.Group(input);
            Equal(1, groups.Count, "slots and auxiliary refresh row in one collapse");
            Equal(4, groups[0].Items.Count, "expanded group keeps every row including refresh status");
            Equal(3, ProgressDisplayGrouping.PrimaryCount(groups[0]), "only three actual recruit slots are counted");
            Equal("3 个栏位", ProgressDisplayGrouping.CollapsedSummary(groups[0]), "collapsed copy names the unit");
            var oneSlotPlusRefresh = ProgressDisplayGrouping.Group(new[] { input[0], input[3] });
            Check(oneSlotPlusRefresh.Count == 2 && oneSlotPlusRefresh.All(g => !g.IsGrouped), "refresh row alone does not make a single slot look like multiple projects");
        });

        run("R13 ending digest: game-first natural counts, dedupe across roles, never expose internal buckets", () =>
        {
            var now = new DateTimeOffset(DateTime.Today.AddHours(12));
            var soon = now.ToUnixTimeSeconds();
            ProgressStat Item(string label, long end) => new() { Label = label, Kind = ProgressKind.Counter, EndTimestamp = end };
            var today = Item("今日试炼", soon + 3600);
            var soonA = Item("版本主活动", soon + 2 * 86400);
            var beyond = Item("长线活动", soon + 4 * 86400);
            var expired = Item("已经结束", soon - 60);
            var unknown = Item("常驻未注时间", 0);
            var otherGame = Item("版本主活动", soon + 2 * 86400);
            var candidates = new[]
            {
                ("原神", beyond), ("原神", today), ("原神 ", soonA), ("原神", soonA), ("原神", expired), ("原神", unknown), ("原神", soonA),
                ("崩坏：星穹铁道", otherGame), ("崩坏：星穹铁道", beyond),
            };
            var digest = ActivityEndingDigest.Build(candidates, now);
            Equal(2, digest.Count, "one notice per game with a near-end activity");
            Equal("原神", digest[0].Game, "trimmed game name from first matching group");
            Equal(2, digest[0].Count, "same name+deadline from another role deduped; normal/expired/unknown excluded");
            Equal("原神 2 项活动即将结束", digest[0].Title, "natural title with game and count");
            Check(digest[0].Items[0] == today, "most urgent first");
            Equal("崩坏：星穹铁道 1 项活动即将结束", digest[1].Title, "single item still uses the same direct wording");
            var allTitles = string.Join(" | ", digest.Select(g => g.Title));
            foreach (var bad in new[] { "今天", "1 天内", "3 天内", "（", "即将结束（" })
                Check(!allTitles.Contains(bad), "digest title leaked internal bucket wording: " + bad);
            Equal(0, ActivityEndingDigest.Build(Array.Empty<(string, ProgressStat)>(), now).Count, "no candidates means no reminder");
            var blank = ActivityEndingDigest.Build(new[] { (" ", Item("未命名条目", soon + 3600)) }, now);
            Equal("未命名游戏 1 项活动即将结束", blank.Single().Title, "missing game name gets honest neutral label");
        });

        run("R13 wiring: production renderers default-fold groups and digest; loading emblem is centered and animated safely", () =>
        {
            var root = AppContext.BaseDirectory;
            while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) { var parent = Directory.GetParent(root); root = parent?.FullName ?? ""; }
            Check(root.Length > 0, "source root locatable for R13 wiring audit");
            var info = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Info.cs"));
            Check(info.Contains("ActivityEndingDigest.Build(", StringComparison.Ordinal) && info.Contains("BuildEndingDigest(ending, key, now)", StringComparison.Ordinal), "in-app ending reminder uses the tested per-game digest");
            Check(!info.Contains("项即将结束（今天", StringComparison.Ordinal) && !info.Contains("天内 {", StringComparison.Ordinal), "old 0/1/3 bucket summary removed from production UI");
            Check(info.Contains("details.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone", StringComparison.Ordinal), "ending digest starts collapsed and expands details on demand");
            Check(info.Contains("ProgressDisplayGrouping.Group(activities)", StringComparison.Ordinal) && info.Contains("ProgressDisplayGrouping.Group(events)", StringComparison.Ordinal), "both activities and events pass through grouping");
            Check(info.Contains("_expandedInfoGroups.Contains(stateKey)", StringComparison.Ordinal) && info.Contains("details.Visibility = open ? ViewStates.Visible : ViewStates.Gone", StringComparison.Ordinal), "progress groups default collapsed and keep an explicit disclosure state");
            var launch = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Ui", "LaunchView.cs"));
            Check(launch.Contains("ResolveWindowCenter(out var cx, out var centerY)", StringComparison.Ordinal) && launch.Contains("window.Width / 2f - _windowLocation[0]", StringComparison.Ordinal) && launch.Contains("window.Height / 2f - _windowLocation[1]", StringComparison.Ordinal) && launch.Contains("float visible = UiKit.Dpf(116f)", StringComparison.Ordinal), "launch emblem is anchored to whole-window center at intended size, independent of padded local bounds");
            Check(launch.Contains("LoadingLoopMs", StringComparison.Ordinal) && launch.Contains("RepeatCount = ValueAnimator.Infinite", StringComparison.Ordinal) && launch.Contains("_owner.Next()", StringComparison.Ordinal), "loading wave animates with owned, generation-guarded lifecycle");
            var accounts = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Accounts.cs"));
            Check(accounts.Contains("threeLine ? 52f : 44f", StringComparison.Ordinal) && accounts.Contains("UiKit.Dp(iconSize), UiKit.Dp(iconSize)", StringComparison.Ordinal), "role icons span the multi-line text block at real size");
            var pages = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Pages.cs"));
            Check(pages.Contains("row.AddView(BuildSettingGlyph(title)", StringComparison.Ordinal) && pages.Contains("SettingGlyphFor(", StringComparison.Ordinal), "setting rows render semantic glyph tiles instead of text only");
        });
    }
}
