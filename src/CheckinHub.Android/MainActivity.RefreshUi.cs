using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Android;

public partial class MainActivity
{
    /// <summary>界面统一文案：瞬时网络失败可稍后再试；平台验证/限流只引导主动到官方 App，绝不提示反复刷新撞接口。</summary>
    private static string RefreshFailurePresentation(InfoState state, string? rawError, string? standardCopy = null)
    {
        var kind = RefreshHealthLedger.Classify(state, rawError);
        var copy = standardCopy ?? UserCopy.Error(rawError);
        return kind switch
        {
            RefreshFailureKind.PlatformVerificationOrRateLimit => "平台要求安全验证或触发频率限制。请主动到官方 App 完成后，回来只手动重试一次；自动刷新已暂停。",
            RefreshFailureKind.LoginExpired => "登录已失效，请重新登录；自动刷新已暂停。",
            RefreshFailureKind.Network => "网络失败：" + copy + "。可稍后手动重试。",
            RefreshFailureKind.Other => copy,
            _ => string.Empty,
        };
    }

    private static string RefreshFailureLabel(RefreshFailureKind kind) => kind switch
    {
        RefreshFailureKind.Network => "网络失败",
        RefreshFailureKind.PlatformVerificationOrRateLimit => "平台要求验证 / 频率限制",
        RefreshFailureKind.LoginExpired => "登录已失效",
        RefreshFailureKind.Other => "其他读取失败",
        _ => string.Empty,
    };

    private string AccountRefreshHealthText(string accountId)
    {
        if (!_refreshHealth.TryGet(accountId, out var state))
            return string.Empty;
        var parts = new List<string>();
        if (state.LastSuccessAt.HasValue && !string.IsNullOrWhiteSpace(state.LastSuccessStage))
            parts.Add($"上次成功 {state.LastSuccessAt.Value.LocalDateTime:MM-dd HH:mm}（{state.LastSuccessStage}）");
        else
            parts.Add("尚无成功记录");
        var cooling = _refreshHealth.IsCoolingDown(accountId, DateTimeOffset.Now);
        if (state.LastFailureKind != RefreshFailureKind.None && state.LastFailureAt.HasValue)
        {
            parts.Add($"最近失败：{RefreshFailureLabel(state.LastFailureKind)} · {state.LastFailureAt.Value.LocalDateTime:MM-dd HH:mm}");
            if (cooling && state.CooldownUntil.HasValue)
                parts.Add(state.LastFailureKind == RefreshFailureKind.LoginExpired
                    ? $"自动任务暂停至 {state.CooldownUntil.Value.LocalDateTime:HH:mm}，请重新登录"
                    : $"后台暂停至 {state.CooldownUntil.Value.LocalDateTime:HH:mm}，请到官方 App 处理");
        }
        return string.Join(" · ", parts);
    }
}
