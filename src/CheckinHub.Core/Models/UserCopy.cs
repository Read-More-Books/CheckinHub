using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace CheckinHub.Core.Models;

/// <summary>
/// R12 呈现层文案规则。适配器 Detail/Error 中的原始字段、枚举和诊断证据保持不变供日志与回归使用；
/// 这里只把将要显示给用户的部分改写为可理解、可行动的事实。不伪造空值、0、完成或领取状态。
/// </summary>
public static class UserCopy
{
    public static string ProgressDetail(ProgressStat stat, DateTimeOffset now, TimeZoneInfo? zone = null)
        => ProgressDetail(stat.Detail, now, zone);

    public static string ResourceDetail(ResourceStat stat, DateTimeOffset now, TimeZoneInfo? zone = null)
        => ResourceDetail(stat.Detail, now, zone);

    public static string ResourceDetail(string? raw, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;
        if (text.Contains("已过期", StringComparison.Ordinal) || text.Contains("待重新同步", StringComparison.Ordinal))
            return "数据已过期，请重新同步";
        if (text.Contains("未返回有效 refreshTimeStamp", StringComparison.Ordinal) || text.Contains("无法确认回满时间", StringComparison.Ordinal))
            return "暂时无法确认回满时间，请稍后刷新";
        if (text.StartsWith("接口原值", StringComparison.Ordinal))
            return string.Empty;
        if (text.StartsWith("接口未返回", StringComparison.Ordinal) || text.Contains("暂时无法获取", StringComparison.Ordinal))
            return "暂时无法获取，请稍后刷新";
        return text.Contains("接口", StringComparison.Ordinal) || text.Contains("=", StringComparison.Ordinal)
            ? "暂时无法获取，请稍后刷新"
            : text;
    }

    public static string ProgressDetail(string? raw, DateTimeOffset now, TimeZoneInfo? zone = null)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;

        // 派遣 / 开拓力等逐条动态：RightText 已表达「已完成」，明细只保留对用户有用的状态、剩余时间与预计时刻。
        if (text.StartsWith("status=", StringComparison.Ordinal) || text.StartsWith("未知 status=", StringComparison.Ordinal)
            || text.StartsWith("接口未返回 status", StringComparison.Ordinal))
        {
            if (text.StartsWith("status=Finished", StringComparison.Ordinal))
                return string.Empty;
            if (text.StartsWith("status=Ongoing", StringComparison.Ordinal))
            {
                if (text.Contains("剩余 0 秒", StringComparison.Ordinal))
                    return "倒计时已到，状态待同步";
                if (text.Contains("未返回 remained_time", StringComparison.Ordinal) || text.Contains("未返回 remaining_time", StringComparison.Ordinal))
                    return "预计完成时间待确认，请稍后刷新";
                if (text.Contains("remained_time=", StringComparison.Ordinal) || text.Contains("remaining_time=", StringComparison.Ordinal))
                    return "剩余时间暂时无法确认，请稍后刷新";
                var duration = Regex.Match(text, @"剩余 (.+?) · 预计 \d{4}-\d{2}-\d{2}");
                var expected = Regex.Match(text, @"预计 (\d{4}-\d{2}-\d{2}(?: \d{2}:\d{2})?) 完成");
                if (duration.Success && expected.Success)
                    return $"剩余 {duration.Groups[1].Value} · 预计 {UserTime.NormalizeEmbedded(expected.Groups[1].Value, now, zone)} 完成";
                return expected.Success
                    ? $"预计 {UserTime.NormalizeEmbedded(expected.Groups[1].Value, now, zone)} 完成"
                    : "进行中，完成时间待确认";
            }
            return "状态暂未确认，请稍后刷新";
        }

        // v3.6.04：星铁 4.0 后官方便笺不再提供逐条委托。明确是上游暂未返回，避免“请稍后刷新”暗示重试即可恢复。
        if (text.StartsWith("当前暂无法读取派遣明细：", StringComparison.Ordinal))
            return text.Contains(" expeditions", StringComparison.Ordinal)
                ? "官方实时便笺当前未返回逐条委托明细（新版本可能不再提供）；请在游戏内查看"
                : "官方实时便笺仅返回派遣计数，未提供逐条委托状态；请在游戏内查看";

        // 派遣汇总：保留各真实状态数量，不说「接口列表共 N 条」或推断术语。
        if (text.Contains("接口列表共 ", StringComparison.Ordinal) && text.Contains("状态未识别", StringComparison.Ordinal))
        {
            var m = Regex.Match(text, @"Finished (\d+) 条、Ongoing (\d+) 条、状态未识别 (\d+) 条");
            if (m.Success)
            {
                var finished = int.Parse(m.Groups[1].Value);
                var ongoing = int.Parse(m.Groups[2].Value);
                var unknown = int.Parse(m.Groups[3].Value);
                var parts = new List<string>();
                if (finished > 0) parts.Add($"已完成 {finished} 项");
                if (ongoing > 0) parts.Add($"进行中 {ongoing} 项");
                if (unknown > 0) parts.Add($"{unknown} 项状态待确认");
                return string.Join(" · ", parts);
            }
            return "部分派遣状态待确认，请稍后刷新";
        }
        if (text.StartsWith("接口未返回派遣明细", StringComparison.Ordinal))
            return "暂时无法获取派遣详情，完成情况待确认，请稍后刷新";
        if (text.StartsWith("接口仅返回派遣计数", StringComparison.Ordinal))
            return "暂时无法获取逐条派遣详情，完成与领取状态待确认，请稍后刷新";
        if (text.Contains(" expeditions=[]", StringComparison.Ordinal))
        {
            if (text.Contains("accepted=", StringComparison.Ordinal))
                return "暂未查到派遣详情，各派遣的状态与领取资格待确认，请稍后刷新";
            var cap = Regex.Match(text, @"派遣上限 (\d+)");
            return cap.Success ? $"暂未查到派遣记录（最多可同时派遣 {cap.Groups[1].Value} 项）" : "暂未查到派遣记录";
        }

        // 明日方舟：公开招募栏位。
        if (text.Contains("recruit=[]", StringComparison.Ordinal))
            return "暂未查到公开招募栏位";
        if (text.StartsWith("接口未返回该栏位可识别数据", StringComparison.Ordinal))
            return "暂时无法确认该栏位状态，请稍后刷新";
        if (text.Contains("可识别的 state", StringComparison.Ordinal))
            return "暂时无法确认招募状态，请稍后刷新";
        if (text.StartsWith("招募中（state=", StringComparison.Ordinal))
        {
            var deadline = Regex.Match(text, @"截止 (\d{4}-\d{2}-\d{2} \d{2}:\d{2})");
            var remaining = Regex.Match(text, @"剩余 (.+?)(?: · |$)");
            if (!deadline.Success)
                return "招募中 · 截止时间待确认，请稍后刷新";
            var when = UserTime.NormalizeEmbedded(deadline.Groups[1].Value, now, zone);
            if (text.Contains("已到/已过", StringComparison.Ordinal) || text.Contains("接口记录的 finishTs 已过", StringComparison.Ordinal))
                return $"招募中 · 截止 {when} 已过，状态待同步";
            var result = $"招募中 · 截止 {when}";
            if (remaining.Success)
                result += " · 剩余 " + remaining.Groups[1].Value;
            return result;
        }
        if (text.StartsWith("当前非招募中（state=", StringComparison.Ordinal))
        {
            var parts = new List<string> { "当前未在招募" };
            var start = Regex.Match(text, @"开始 (\d{4}-\d{2}-\d{2} \d{2}:\d{2})");
            var finish = Regex.Match(text, @"(?:截止 |finishTs )(\d{4}-\d{2}-\d{2} \d{2}:\d{2})");
            if (start.Success) parts.Add("开始 " + UserTime.NormalizeEmbedded(start.Groups[1].Value, now, zone));
            if (finish.Success) parts.Add("截止 " + UserTime.NormalizeEmbedded(finish.Groups[1].Value, now, zone));
            return string.Join(" · ", parts);
        }

        // 明日方舟：标签刷新。保留次数原值与过期/缺失的不确定性，不带原始字段名。
        if (text.Contains("刷新次数 ", StringComparison.Ordinal) || text.Contains("refreshCount", StringComparison.Ordinal)
            || text.Contains("completeWorkTime", StringComparison.Ordinal))
        {
            var countMatch = Regex.Match(text, @"刷新次数 (\d+/3)");
            var count = countMatch.Success ? $"刷新次数 {countMatch.Groups[1].Value}" : "刷新次数待确认";
            if (text.Contains("已达可刷新次数上限", StringComparison.Ordinal) || text.Contains("已达刷新上限", StringComparison.Ordinal))
                return count + " · 已达刷新上限";
            var next = Regex.Match(text, @"(?:下次刷新 |completeWorkTime=)(\d{4}-\d{2}-\d{2} \d{2}:\d{2})");
            var stale = text.Contains("已过", StringComparison.Ordinal) || text.Contains("已到/已过", StringComparison.Ordinal);
            if (next.Success)
            {
                var when = UserTime.NormalizeEmbedded(next.Groups[1].Value, now, zone);
                if (stale) return $"{count} · {when} 已过，请重新同步";
                var result = $"{count} · 下次刷新 {when}";
                var remaining = Regex.Match(text, @"剩余 (\d+ 天(?: \d+ 小时)?|\d+ 小时(?: \d+ 分)?|\d+ 分钟|不足 1 分钟)");
                if (remaining.Success)
                    result += " · 剩余 " + remaining.Groups[1].Value;
                return result;
            }
            if (stale) return count + " · 刷新时间已过，请重新同步";
            return "暂时无法确认刷新次数与下次刷新时间，请稍后刷新";
        }

        // 绝区零/卡池等普通动态中的原始枚举与字段。
        if (text.Contains("SaleState", StringComparison.Ordinal) || text.Contains("经营状态", StringComparison.Ordinal))
        {
            if (text.Contains("SaleStateDone", StringComparison.Ordinal)) return "待结算 · 领取状态待确认";
            if (text.Contains("SaleStateDoing", StringComparison.Ordinal)) return "正在营业";
            if (text.Contains("SaleStateNo", StringComparison.Ordinal)) return "等待营业";
            return "经营状态待确认，请稍后刷新";
        }
        if (text.Contains("CardSign", StringComparison.Ordinal))
            return "刮刮乐状态待确认，请稍后刷新";
        if (text.Contains("member_card", StringComparison.Ordinal) || text.Contains("exp_time", StringComparison.Ordinal))
        {
            if (text.Contains("接口返回未验证", StringComparison.Ordinal))
                return "暂时无法确认会员状态与到期时间，请稍后刷新";
            var parts = new List<string>();
            if (text.StartsWith("已开通", StringComparison.Ordinal)) parts.Add("已开通");
            else if (text.StartsWith("未开通", StringComparison.Ordinal)) parts.Add("未开通");
            else parts.Add("开通状态待确认");
            if (text.Contains("exp_time", StringComparison.Ordinal) || text.Contains("到期", StringComparison.Ordinal))
                parts.Add("到期时间待确认");
            return string.Join(" · ", parts) + "，请以游戏内为准";
        }
        if (text.Contains("bounty_commission", StringComparison.Ordinal))
            return "暂时无法确认悬赏进度，请稍后刷新";
        if (text.Contains("survey_points", StringComparison.Ordinal))
            return "暂时无法确认调查点数进度，请稍后刷新";
        if (text.Contains("refresh_time", StringComparison.Ordinal) || text.Contains("接口标记", StringComparison.Ordinal))
        {
            var parts = new List<string>();
            foreach (var item in text.Split(" · "))
            {
                var part = item.Trim();
                var refresh = Regex.Match(part, @"^距(?:积分)?刷新约 (.+?)（refresh_time）$");
                if (refresh.Success)
                    parts.Add(part.StartsWith("距积分刷新", StringComparison.Ordinal)
                        ? $"约 {refresh.Groups[1].Value}后刷新积分"
                        : $"约 {refresh.Groups[1].Value}后刷新");
                else if (part.Contains("未解锁", StringComparison.Ordinal)) parts.Add("暂未解锁");
                else if (part.Contains("隐藏", StringComparison.Ordinal)) parts.Add("当前不在游戏内显示");
                else if (part.Length > 0) parts.Add(UserTime.NormalizeEmbedded(part, now, zone));
            }
            return string.Join(" · ", parts);
        }

        // 终末地：战争回响与周次。未知布尔/星级只保留待确认，不猜测。
        if (text.Contains("warEchoes", StringComparison.Ordinal) || text.Contains("未匹配到进行中的周", StringComparison.Ordinal)
            || text.Contains("未匹配到进行中的赛季", StringComparison.Ordinal))
        {
            var prefix = text.Split(" · ")[0];
            return prefix.Contains("依据", StringComparison.Ordinal) || prefix.Contains("warEchoes", StringComparison.Ordinal)
                ? "暂未匹配到进行中的周期，请稍后刷新"
                : prefix + " · 暂未匹配到进行中的周期，请稍后刷新";
        }
        if (text.Contains("stars", StringComparison.Ordinal) || text.Contains("allPlusTasks", StringComparison.Ordinal))
        {
            var parts = new List<string>();
            foreach (var item in text.Split(" · "))
            {
                var part = item.Trim();
                var stars = Regex.Match(part, @"^本周星级 (\d+)");
                if (stars.Success) { parts.Add($"本周星级 {stars.Groups[1].Value}"); continue; }
                if (part.Contains("本周星级", StringComparison.Ordinal)) { parts.Add("本周星级待确认"); continue; }
                if (part.StartsWith("allPlusTasks=true", StringComparison.Ordinal)) { parts.Add("额外任务：有记录"); continue; }
                if (part.StartsWith("allPlusTasks=false", StringComparison.Ordinal)) { parts.Add("额外任务：无记录"); continue; }
                if (part.Contains("allPlusTasks", StringComparison.Ordinal)) { parts.Add("额外任务记录待确认"); continue; }
                if (part.Length > 0) parts.Add(part);
            }
            return string.Join(" · ", parts);
        }

        // 其他已面向用户的普通状态原样保留；仍夹带管道/字段/枚举的兜底为可行动的未知态。
        if (LooksTechnical(text))
            return "暂时无法确认该状态，请稍后刷新";
        return UserTime.NormalizeEmbedded(text, now, zone);
    }

    public static string Error(string? raw)
    {
        var text = (raw ?? string.Empty).Trim();
        if (text.Length == 0)
            return string.Empty;
        if (text.Contains("尚未开启实时便笺", StringComparison.Ordinal) || text.Contains("未开启实时便笺", StringComparison.Ordinal))
            return "该账号尚未开启实时便笺，请在米游社 App 中开启后重试";
        if (text.Contains("过期", StringComparison.Ordinal) || text.Contains("缺少库街区 Token", StringComparison.Ordinal)
            || text.Contains("重新登录", StringComparison.Ordinal))
            return "登录已过期，请重新登录";
        if (text.Contains("验证", StringComparison.Ordinal) || text.Contains("风控", StringComparison.Ordinal))
            return "需要完成安全验证或账号检查，请稍后刷新重试";
        if (text.Contains("超时", StringComparison.Ordinal) || text.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            return "请求超时，请稍后刷新";
        if (text.Contains("网络", StringComparison.Ordinal) || text.Contains("连接", StringComparison.Ordinal)
            || text.Contains("DNS", StringComparison.OrdinalIgnoreCase) || text.Contains("socket", StringComparison.OrdinalIgnoreCase))
            return "网络连接异常，请检查网络后重试";
        if (text.Contains("未返回可识别", StringComparison.Ordinal) || text.Contains("缺少体力", StringComparison.Ordinal))
            return "暂时无法获取数据，请稍后刷新";
        return "暂时无法获取，请稍后刷新";
    }

    private static bool LooksTechnical(string text)
        => text.Contains("接口", StringComparison.Ordinal) || text.Contains("字段", StringComparison.Ordinal)
           || text.Contains("retcode", StringComparison.OrdinalIgnoreCase) || text.Contains("status=", StringComparison.Ordinal)
           || text.Contains("=null", StringComparison.Ordinal) || text.Contains("不可用", StringComparison.Ordinal)
           || text.Contains("未推断", StringComparison.Ordinal) || text.Contains("原始值", StringComparison.Ordinal)
           || text.Contains("枚举", StringComparison.Ordinal) || Regex.IsMatch(text, @"\b(?:true|false|[A-Za-z]+_[A-Za-z_]+)\b");
}
