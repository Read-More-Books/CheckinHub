using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>R12: user-facing wording, hierarchy and compact natural time. Offline and clock-injected only.</summary>
internal static class Round5UXTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }

    public static void Run(Action<string, Action> run)
    {
        var now = new DateTimeOffset(2026, 12, 25, 20, 30, 0, TimeSpan.Zero);
        var zone = TimeZoneInfo.Utc;
        string At(int y, int m, int d, int hh, int mm) => UserTime.Format(new DateTimeOffset(y, m, d, hh, mm, 0, TimeSpan.Zero), now, zone);

        run("R12 time: today is clock only, tomorrow/yesterday get words, far dates stay short", () =>
        {
            Equal("09:05", At(2026, 12, 25, 9, 5), "today has no date prefix");
            Equal("12:00", At(2026, 12, 25, 12, 0), "today pads minutes, no seconds");
            Equal("明日 00:05", At(2026, 12, 26, 0, 5), "tomorrow starts at midnight");
            Equal("昨日 23:59", At(2026, 12, 24, 23, 59), "yesterday for recently elapsed times");
            Equal("12月27日 08:07", At(2026, 12, 27, 8, 7), "same-year other date omits year and raw dashed stamps");
            Equal("2027年1月1日 00:05", At(2027, 1, 1, 0, 5), "cross-year keeps year only when needed");
            Equal(string.Empty, UserTime.Format(0, now, zone), "missing timestamp does not display 1970");
            var unix = new DateTimeOffset(2026, 12, 26, 9, 5, 0, TimeSpan.Zero).ToUnixTimeSeconds();
            Equal("明日 09:05", UserTime.Format(unix, now, zone), "unix overload uses same rules");
        });

        run("R12 time: calendar boundary rolls over and uses the device zone", () =>
        {
            var before = new DateTimeOffset(2026, 12, 25, 23, 59, 0, TimeSpan.Zero);
            var justAfter = before.AddMinutes(2);
            var eventAt = new DateTimeOffset(2026, 12, 26, 1, 5, 0, TimeSpan.Zero);
            Equal("明日 01:05", UserTime.Format(eventAt, before, zone), "before local midnight it is tomorrow");
            Equal("01:05", UserTime.Format(eventAt, justAfter, zone), "after rollover it becomes today without code change");
            var plus8 = TimeZoneInfo.CreateCustomTimeZone("R12-UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
            var utcMoment = new DateTimeOffset(2026, 12, 25, 1, 5, 0, TimeSpan.Zero);
            var utcNow = new DateTimeOffset(2026, 12, 25, 12, 30, 0, TimeSpan.Zero);
            Equal("09:05", UserTime.Format(utcMoment, utcNow, plus8), "the instant is rendered in the supplied device zone");
        });

        run("R12 ordering: explicit upcoming activities are after every non-upcoming item", () =>
        {
            var unix = now.ToUnixTimeSeconds();
            ProgressStat Daily() => new() { Label = "每日签到", Kind = ProgressKind.Finished, Completed = true };
            ProgressStat Urgent() => new() { Label = "正在进行的限时活动", StartTimestamp = unix - 60, EndTimestamp = unix + 3600, Kind = ProgressKind.Counter };
            ProgressStat Later() => new() { Label = "正在进行的长活动", StartTimestamp = unix - 60, EndTimestamp = unix + 10 * 86400, Kind = ProgressKind.Counter };
            ProgressStat Expired() => new() { Label = "已经结束", StartTimestamp = unix - 7200, EndTimestamp = unix - 60, Kind = ProgressKind.Status };
            ProgressStat LaterUpcoming() => new() { Label = "后日预告", StartTimestamp = unix + 500, EndTimestamp = unix + 9000, Kind = ProgressKind.Status };
            ProgressStat SoonUpcoming() => new() { Label = "明日预告", StartTimestamp = unix + 100, EndTimestamp = unix + 9000, Kind = ProgressKind.Status };
            ProgressStat Flagged() => new() { Label = "明确未开放", NotYetOpen = true, EndTimestamp = unix + 9000, Kind = ProgressKind.Status };
            var input = new[] { LaterUpcoming(), Urgent(), Flagged(), Later(), Daily(), SoonUpcoming(), Expired() };
            var snapshot = string.Join(",", input.Select(x => x.Label));
            var ordered = ProgressOrdering.OrderActivities(input, now);
            Equal("每日签到,正在进行的限时活动,正在进行的长活动,已经结束,明日预告,后日预告,明确未开放", string.Join(",", ordered.Select(x => x.Label)), "daily/active come first, future items last and soonest first");
            Equal(snapshot, string.Join(",", input.Select(x => x.Label)), "ordering returns a new list and does not mutate source order");
            var ev = ProgressOrdering.OrderEvents(new[] { LaterUpcoming(), Expired(), Later(), SoonUpcoming(), Urgent() }, now);
            Equal("正在进行的限时活动,正在进行的长活动,已经结束,明日预告,后日预告", string.Join(",", ev.Select(x => x.Label)), "same rule for events; expired never pushed behind an upcoming item");
            Equal("正在进行的限时活动,正在进行的长活动,每日签到,已经结束", string.Join(",", ProgressVisibility.Filter(input, false, unix).Select(x => x.Label)), "hide-unopened removes every upcoming row and keeps the rest in source order");
        });

        run("R12 banner: explicit upcoming and NotYetOpen pools are last regardless of arrival order", () =>
        {
            var unix = now.ToUnixTimeSeconds();
            ProgressStat Banner(string label, long start, long end, bool flagged = false) => new() { Label = label, Period = "角色卡池", Section = ProgressSection.Banner, BannerType = BannerPoolType.Character, Kind = ProgressKind.Status, StartTimestamp = start, EndTimestamp = end, NotYetOpen = flagged };
            var input = new[] { Banner("预告甲", unix + 90, unix + 5000), Banner("开放较早结束", unix - 100, unix + 200), Banner("明确预告无时间", 0, 0, true), Banner("开放较晚结束", unix - 100, unix + 900), Banner("预告乙", unix + 30, unix + 5000) };
            var ordered = BannerCatalog.Partition(input, now).Banners;
            Equal("开放较早结束,开放较晚结束,预告乙,预告甲,明确预告无时间", string.Join(",", ordered.Select(x => x.Label)), "only unopened items go to the tail; timed previews sorted by opening edge");
            Equal(5, ordered.Count, "no records dropped");
        });

        run("R12 copy: natural copy strips dispatch telemetry while retaining estimates and states", () =>
        {
            var raw = "status=Ongoing · 剩余 12 小时 35 分 · 预计 2026-12-26 09:05 完成（按接口剩余秒数推算）";
            var stat = new ProgressStat { Label = "探索派遣 · 矿场", Kind = ProgressKind.Status, Detail = raw };
            var shown = UserCopy.ProgressDetail(stat, now, zone);
            Equal("剩余 12 小时 35 分 · 预计 明日 09:05 完成", shown, "dispatch row shows duration and natural estimated clock only");
            Equal(raw, stat.Detail, "raw adapter detail retained for diagnostics and other consumers");
            NoTelemetry(shown, "dispatch ongoing");
            Equal("剩余 30 分钟 · 预计 21:00 完成", UserCopy.ProgressDetail("status=Ongoing · 剩余 30 分钟 · 预计 2026-12-25 21:00 完成（按接口剩余秒数推算）", now, zone), "same-day estimate omits today prefix per user rule");
            Equal(string.Empty, UserCopy.ProgressDetail("status=Finished · remained_time=0", now, zone), "finished right badge already says completed; no raw timer repeat");
            Equal("状态暂未确认，请稍后刷新", UserCopy.ProgressDetail("未知 status=Paused，未推断完成状态 · avatars 2 个", now, zone), "unknown raw enum is not dumped on user");
            Equal("已完成 1 项 · 进行中 3 项 · 1 项状态待确认", UserCopy.ProgressDetail("接口列表共 5 条：Finished 1 条、Ongoing 3 条、状态未识别 1 条；不推断整体完成比例", now, zone), "summary keeps real buckets without interface count preamble");
            Equal("倒计时已到，状态待同步", UserCopy.ProgressDetail("status=Ongoing · 剩余 0 秒（接口仍为进行中，待同步）", now, zone), "expired timer remains unknown, not finished");
            Equal("暂时无法获取派遣详情，完成情况待确认，请稍后刷新", UserCopy.ProgressDetail("接口未返回派遣明细（expeditions）；无法确认各派遣状态与完成数量", now, zone), "missing is translated to plain actionable wording");
            var partial = UserCopy.ProgressDetail("接口列表共 5 条：Finished 1 条、Ongoing 3 条、状态未识别 1 条；不推断整体完成比例", now, zone);
            NoTelemetry(partial, "dispatch summary");
            NoTelemetry(UserCopy.ProgressDetail("接口仅返回派遣计数（accepted=4、total=4）；完成与领取状态未确认", now, zone), "counts-only dispatch");
            Equal("进行中", UserCopy.ProgressDetail("进行中", now, zone), "plain already-user-facing status remains intact");
        });

        run("R12 copy: Arknights recruit and refresh keep real facts, expiry and unknown distinct", () =>
        {
            var ongoing = UserCopy.ProgressDetail("招募中（state=2） · 开始 2026-12-25 18:00 · 截止 2026-12-26 09:05 · 剩余 12 小时 35 分", now, zone);
            Equal("招募中 · 截止 明日 09:05 · 剩余 12 小时 35 分", ongoing, "recruiting deadline uses tomorrow wording");
            NoTelemetry(ongoing, "recruiting ongoing");
            var stale = UserCopy.ProgressDetail("招募中（state=2） · 截止 2026-12-25 19:00 · 接口记录的 finishTs 已到/已过，但 state 仍为 2，待重新同步；不据过期时间判定结束", now, zone);
            Equal("招募中 · 截止 19:00 已过，状态待同步", stale, "returned elapsed deadline is still shown, without raw finishTs");
            NoTelemetry(stale, "recruiting stale");
            var other = UserCopy.ProgressDetail("当前非招募中（state=4）；仅原始状态值，不推断奖励资格或终态 · 开始 2026-12-25 18:00 · finishTs 2026-12-26 09:05", now, zone);
            Equal("当前未在招募 · 开始 18:00 · 截止 明日 09:05", other, "non-recruiting is not called complete and shows readable times");
            NoTelemetry(other, "non-recruiting");
            var fresh = UserCopy.ProgressDetail("刷新次数 2/3（refreshCount 接口原值；3 为第三方维护的常量） · 下次刷新 2026-12-26 09:05 · 剩余 12 小时 35 分", now, zone);
            Equal("刷新次数 2/3 · 下次刷新 明日 09:05 · 剩余 12 小时 35 分", fresh, "refresh count/time stay factual and short");
            NoTelemetry(fresh, "refresh fresh");
            var old = UserCopy.ProgressDetail("刷新次数 2/3（refreshCount 接口原值；3 为第三方维护的常量） · 下次刷新 2026-12-25 19:00 · 接口记录的 completeWorkTime 已过，待重新同步；未本地改写 refreshCount", now, zone);
            Equal("刷新次数 2/3 · 19:00 已过，请重新同步", old, "v1.0.20 boundary: returned but elapsed timestamp is still displayed");
            NoTelemetry(old, "refresh elapsed");
            var unknownCountElapsed = UserCopy.ProgressDetail("接口未返回有效 refreshCount，无法确认当前刷新次数 · 接口记录的 completeWorkTime=2026-12-25 19:00 已到/已过，待重新同步；无法确认下次刷新/倒计时", now, zone);
            Equal("刷新次数待确认 · 19:00 已过，请重新同步", unknownCountElapsed, "count unknown does not erase a returned elapsed timestamp");
            NoTelemetry(unknownCountElapsed, "unknown count elapsed");
            var unknownCountFresh = UserCopy.ProgressDetail("接口未返回有效 refreshCount，无法确认当前刷新次数 · 接口的 completeWorkTime=2026-12-26 09:05，剩余 12 小时 35 分；刷新次数未知", now, zone);
            Equal("刷新次数待确认 · 下次刷新 明日 09:05 · 剩余 12 小时 35 分", unknownCountFresh, "unknown count with future deadline remains explicit");
            NoTelemetry(unknownCountFresh, "unknown count fresh");
            var absent = UserCopy.ProgressDetail("刷新次数 2/3（refreshCount 接口原值；3 为第三方维护的常量） · 接口未返回有效 completeWorkTime，无法确认下次刷新/倒计时", now, zone);
            Equal("暂时无法确认刷新次数与下次刷新时间，请稍后刷新", absent, "truly missing deadline stays unknown, not called elapsed");
            var max = UserCopy.ProgressDetail("刷新次数 3/3（refreshCount 接口原值；3 为第三方维护的常量） · 已达可刷新次数上限，无待获取的下次刷新次数", now, zone);
            Equal("刷新次数 3/3 · 已达刷新上限", max, "max uses concise wording");
        });

        run("R12 copy: resources, technical enums and errors are readable without inventing values", () =>
        {
            Equal(string.Empty, UserCopy.ResourceDetail("接口原值，未本地外推", now, zone), "raw-value disclaimer is unnecessary when full/clean");
            Equal("数据已过期，请重新同步", UserCopy.ResourceDetail("约 15 小时后回满；接口记录的 completeRecoveryTime 已过期，待重新同步", now, zone), "stale estimate removed and actionable message kept");
            Equal("暂时无法获取，请稍后刷新", UserCopy.ResourceDetail("接口未返回理智字段（curStamina / maxStamina）", now, zone), "missing resource stays missing in plain words");
            Equal("正在营业", UserCopy.ProgressDetail("正在营业（SaleStateDoing）", now, zone), "shop state drops enum name");
            Equal("待结算 · 领取状态待确认", UserCopy.ProgressDetail("待结算（SaleStateDone）；是否可领取未确认", now, zone), "settlement is not upgraded to claimable");
            Equal("暂时无法确认悬赏进度，请稍后刷新", UserCopy.ProgressDetail("接口返回 bounty_commission，但 num/total 不可用；未推断悬赏进度", now, zone), "unreadable bounty stays unknown, not zero");
            var card = UserCopy.ProgressDetail("已开通 · member_card_state=MemberCardStateACK（枚举含义未确认） · exp_time=16355930（接口原始值，不以本地时间猜测到期日）", now, zone);
            Check(card.StartsWith("已开通") && card.Contains("到期时间待确认"), "membership open stays factual; unknown expiry not guessed");
            NoTelemetry(card, "membership");
            Equal("登录已过期，请重新登录", UserCopy.Error("缺少库街区 Token"), "login problem is understandable");
            Equal("网络连接异常，请检查网络后重试", UserCopy.Error("读取失败：socket refused by peer"), "network error is actionable");
            Equal("暂时无法获取数据，请稍后刷新", UserCopy.Error("接口未返回可识别数据"), "unsupported error is not raw retcode dump");
            Equal("该账号尚未开启实时便笺，请在米游社 App 中开启后重试", UserCopy.Error("尚未开启实时便笺，请在米游社 App 中开启后重试"), "reminder for another app remains a concrete instruction");
        });

        run("R12 wiring: production Android renderers use the tested presentation rules", () =>
        {
            var root = AppContext.BaseDirectory;
            while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) { var parent = Directory.GetParent(root); root = parent?.FullName ?? ""; }
            Check(root.Length > 0, "source root locatable for presentation wiring audit");
            var info = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Info.cs"));
            Check(info.Contains("UserCopy.ProgressDetail(stat, nowOffset)", StringComparison.Ordinal), "progress rows use presentation copy, not raw adapter diagnostics");
            Check(info.Contains("UserCopy.ResourceDetail(primary.Detail, now)", StringComparison.Ordinal), "primary resource detail uses presentation copy");
            Check(info.Contains("UserTime.Format(stat.StartTimestamp, nowOffset)", StringComparison.Ordinal), "future activity opening uses natural time");
            Check(info.Contains("ProgressOrdering.OrderActivities(", StringComparison.Ordinal) && info.Contains("ProgressOrdering.OrderEvents(", StringComparison.Ordinal), "both activity lists go through upcoming-last ordering");
            Check(!info.Contains("暂未读取到实时资源", StringComparison.Ordinal) && !info.Contains("暂未读取到日常", StringComparison.Ordinal), "user empty states no longer expose data-pipeline wording");
            var banners = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Banners.cs"));
            Check(!banners.Contains("BannerClock", StringComparison.Ordinal) && banners.Contains("UserTime.Format(end, now)", StringComparison.Ordinal), "banner cards no longer format raw dates directly");
            Check(banners.Contains("orderedRows = rows", StringComparison.Ordinal) && banners.Contains("BannerPhase.Upcoming ? 1 : 0", StringComparison.Ordinal), "banner UI globally moves upcoming rows after open ones before grouping");
            var records = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.GameRecords.cs"));
            Check(records.Contains("UserCopy.ProgressDetail(mode.Detail, now)", StringComparison.Ordinal) && records.Contains("UserCopy.Error(snapshot.Error)", StringComparison.Ordinal), "mode records also use the user-facing layer");
            var diagnostics = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Platform", "AppDiagnostics.cs"));
            Check(diagnostics.Contains("yyyy-MM-dd HH:mm:ss.fff", StringComparison.Ordinal), "technical logs still retain full precise timestamps");
        });
    }

    private static void NoTelemetry(string text, string what)
    {
        foreach (var bad in new[] { "接口", "读取到", "解析", "status=", "state=", "remained_time", "remaining_time", "refreshCount", "completeWorkTime", "finishTs", "stars=" })
            Check(!text.Contains(bad, StringComparison.Ordinal), $"{what}: user copy leaked [{bad}]: {text}");
    }
}
