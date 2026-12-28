namespace CheckinHub.Core.Updates;

/// <summary>
/// 自动检查更新的节流规则（纯时间计算，不读写偏好、不联网）。
/// 只有用户显式开启自动检查后调用方才会询问 IsDue；从未检查过的新启用状态必须立即到期，
/// 不能因为两个时间戳都是 0 就永远跳过——那会让首次开启的用户再也等不到自动检查。
/// </summary>
public static class UpdateSchedule
{
    public const int SuccessSkipHours = 12;

    /// <summary>自动检查失败后的退避：6 小时、12 小时，之后每 24 小时最多一次。手动检查不受此限。</summary>
    public static TimeSpan FailureBackoff(int failCount) => failCount switch
    {
        <= 0 => TimeSpan.Zero,
        1 => TimeSpan.FromHours(6),
        2 => TimeSpan.FromHours(12),
        _ => TimeSpan.FromHours(24),
    };

    public static bool IsDue(long nowUnixSeconds, long lastSuccessUnixSeconds, long lastAttemptUnixSeconds,
        long rateLimitUntilUnixSeconds, int failCount)
    {
        // 用户调过系统时间时，未来的成功/尝试标记不能把自动检查冻结到那时。
        if (lastSuccessUnixSeconds > nowUnixSeconds) lastSuccessUnixSeconds = 0;
        if (lastAttemptUnixSeconds > nowUnixSeconds)
        {
            lastAttemptUnixSeconds = 0;
            failCount = 0;
        }
        if (lastSuccessUnixSeconds > 0
            && nowUnixSeconds - lastSuccessUnixSeconds < SuccessSkipHours * 3600L)
            return false;
        if (rateLimitUntilUnixSeconds > nowUnixSeconds)
            return false;
        if (failCount > 0 && lastAttemptUnixSeconds > 0
            && nowUnixSeconds - lastAttemptUnixSeconds < (long)FailureBackoff(failCount).TotalSeconds)
            return false;
        return true;
    }
}
