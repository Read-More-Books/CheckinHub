namespace CheckinHub.Core.Services;

/// <summary>旧版本保存在账号上的最近一次签到摘要类别。只描述摘要文本，不把校验错误或未知文案猜成完成。</summary>
public enum PersistedCheckinState
{
    None,
    Success,
    AlreadySigned,
    Failed,
}

/// <summary>
/// 首页日签在读取当天完成台账之前，兼容旧版本账号摘要的归类。
/// 旧四社区曾写入「N 项成功」「N 项已签到」「N 个成功，M 个已签到」以及带失败项的混合摘要；
/// 失败项优先，其次有本次新成功才归为成功，只有全部为已签到才归为已签到。
/// </summary>
public static class CheckinDayStatus
{
    private static readonly string[] FailureMarkers =
    {
        "失败", "异常", "超时", "未完成", "风控", "限流", "登录已过期", "登录失效", "重新登录",
        "需要验证", "需要安全验证", "未登录", "没有可签到", "未绑定", "未选择", "暂不支持", "已停止", "已跳过",
    };

    public static PersistedCheckinState ClassifyPersistedSummary(string? summary)
    {
        var text = (summary ?? string.Empty).Trim();
        if (text.Length == 0)
            return PersistedCheckinState.None;
        foreach (var marker in FailureMarkers)
        {
            if (text.Contains(marker, StringComparison.Ordinal))
                return PersistedCheckinState.Failed;
        }

        if (text.Contains("成功", StringComparison.Ordinal))
            return PersistedCheckinState.Success;
        if (text.Contains("已签到", StringComparison.Ordinal) || text.Contains("已完成", StringComparison.Ordinal))
            return PersistedCheckinState.AlreadySigned;
        return PersistedCheckinState.None;
    }
}
