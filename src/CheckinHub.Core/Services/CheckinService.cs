using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>
/// 签到阶段播报：适配器通过 AsyncLocal 向界面报告当前子步骤（如「正在领取阴阳师福利 1/3」），
/// 不需要改动 ICommunityAdapter 接口，也不会影响桌面端调用。
/// </summary>
public static class CheckinProgress
{
    private static readonly AsyncLocal<Action<string>?> CurrentSink = new();

    public static void Report(string stage)
    {
        if (string.IsNullOrWhiteSpace(stage))
            return;
        try
        {
            CurrentSink.Value?.Invoke(stage);
        }
        catch
        {
            // 界面回调异常不应影响签到流程
        }
    }

    public static IDisposable Begin(Action<string>? sink)
    {
        var previous = CurrentSink.Value;
        CurrentSink.Value = sink;
        return new Scope(previous);
    }

    private sealed class Scope : IDisposable
    {
        private readonly Action<string>? _previous;

        public Scope(Action<string>? previous) => _previous = previous;

        public void Dispose() => CurrentSink.Value = _previous;
    }
}

public sealed class CheckinService
{
    private readonly AdapterRegistry _registry;

    public CheckinService(AdapterRegistry registry)
    {
        _registry = registry;
    }

    /// <summary>单个账号的签到总超时，避免网络异常时界面无限等待。</summary>
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(75);

    public async Task<IReadOnlyList<CheckinOutcome>> RunAccountAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        ICommunityAdapter adapter;
        try
        {
            adapter = _registry.Get(account.Community);
        }
        catch (Exception ex)
        {
            return new[]
            {
                new CheckinOutcome
                {
                    AccountId = account.Id,
                    Community = account.Community,
                    AccountName = account.DisplayName,
                    Success = false,
                    Message = ex.Message,
                },
            };
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AccountTimeout);
        try
        {
            var outcomes = await adapter.CheckinAsync(account, timeout.Token);
            account.LastCheckinAt = DateTimeOffset.Now;
            account.LastCheckinSummary = Summarize(outcomes);
            return outcomes;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            account.LastCheckinAt = DateTimeOffset.Now;
            account.LastCheckinSummary = "签到超时";
            return new[]
            {
                new CheckinOutcome
                {
                    AccountId = account.Id,
                    Community = account.Community,
                    AccountName = account.DisplayName,
                    Success = false,
                    Message = $"签到超时（{(int)AccountTimeout.TotalSeconds} 秒未完成），请检查网络后重试",
                },
            };
        }
        catch (Exception ex)
        {
            account.LastCheckinAt = DateTimeOffset.Now;
            account.LastCheckinSummary = "签到异常：" + ex.Message;
            return new[]
            {
                new CheckinOutcome
                {
                    AccountId = account.Id,
                    Community = account.Community,
                    AccountName = account.DisplayName,
                    Success = false,
                    Message = "签到异常：" + ex.Message,
                },
            };
        }
    }

    public static string Summarize(IReadOnlyList<CheckinOutcome> outcomes)
    {
        if (outcomes.Count == 0)
            return "无签到结果";

        var success = outcomes.Count(o => o.Success);
        var already = outcomes.Count(o => o.AlreadySigned);
        if (success == outcomes.Count)
            return already == outcomes.Count ? $"{success} 项已签到" : $"{success} 项成功";

        var failed = outcomes.Count - success;
        return $"{success} 成功 / {failed} 失败";
    }
}
