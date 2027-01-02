namespace CheckinHub.Core.Services;

/// <summary>
/// 官方公告已公布、但森空岛 card/detail 不返回进度的限时登录活动。
/// 只读展示官方区间与奖励说明，不推断玩家今天是否已领取，也不写入游戏进度。
/// 来源：官方账号「明日方舟：终末地」在 TapTap 发布的《「苍白异动」限时签到活动说明》
/// https://www.taptap.cn/moment/887124928782926037?group_id=323017 （2026-12-30 11:30 发布）。
/// </summary>
public sealed record EndfieldAnnouncementEvent(string Id, string Title, long StartUnix, long EndUnix, string Detail, string Rewards);
public static class EndfieldAnnouncementEventCatalog
{
    // 官方原文：活动时间 2026/12/31 12:00（服务器时间）－版本更新维护前；每日登录可领，累计3日可得基础寻访凭证×2、嵌晶玉×500等。
    // 2.0 维护开始时刻未公开，截止只保守展示到 2027/1/7 06:00（UTC+8），不宣称精确关服时间。
    public static readonly IReadOnlyList<EndfieldAnnouncementEvent> Known = new[]
    {
        new EndfieldAnnouncementEvent("pale-signin-20261231", "「苍白异动」限时签到", 1798689600L, 1799272800L,
            "每日登录游戏可领取签到奖励；累计签到3日可得基础寻访凭证×2、嵌晶玉×500等奖励。需完成主线「第一章 · 进程Ⅰ · 基地解围」。进度以游戏内为准。", "基础寻访凭证×2、嵌晶玉×500等"),
    };

    public static IReadOnlyList<EndfieldAnnouncementEvent> ActiveAt(long unixNow)
        => Known.Where(e => unixNow >= e.StartUnix && unixNow <= e.EndUnix).ToList();
}
