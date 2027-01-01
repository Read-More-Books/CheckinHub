namespace CheckinHub.Core.Updates;

/// <summary>
/// 自动检查更新的节流规则（纯时间计算，不读写偏好、不联网）。
/// 冷启动由 IsLaunchCheckDue 判断：每次打开 App 都应核对一次新版本，不能因为 12 小时成功缓存
/// 或上一次普通失败退避而跳过；只有服务端明确的限流窗口仍需遵守。正常到期判断仍用于回前台。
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

    /// <summary>
    /// 冷启动或用户刚打开自动检查时的单次核对：不继承上一个进程的成功缓存或普通失败退避，
    /// 避免刚发布新版本后，用户重新打开 App 仍被旧的成功时间戳静默跳过；仍尊重服务端限流等待。
    /// </summary>
    public static bool IsLaunchCheckDue(long nowUnixSeconds, long rateLimitUntilUnixSeconds)
        => rateLimitUntilUnixSeconds <= nowUnixSeconds;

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
        if (!IsLaunchCheckDue(nowUnixSeconds, rateLimitUntilUnixSeconds))
            return false;
        if (lastSuccessUnixSeconds > 0
            && nowUnixSeconds - lastSuccessUnixSeconds < SuccessSkipHours * 3600L)
            return false;
        if (failCount > 0 && lastAttemptUnixSeconds > 0
            && nowUnixSeconds - lastAttemptUnixSeconds < (long)FailureBackoff(failCount).TotalSeconds)
            return false;
        return true;
    }
}
