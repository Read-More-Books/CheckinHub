using System.Collections.Concurrent;

namespace CheckinHub.Core.Services;

/// <summary>
/// 同一账号的操作互斥闸门：登录态校验、自动/手动签到、资源读取、战绩读取以及后台提醒都经过这里，
/// 同一时刻一个账号最多只有一个会访问游戏平台的流程；不同账号互不阻塞。
/// 闸门是进程内的，WorkManager 与 Activity 在同一应用进程共享；取消等待不会中断已持有者。
/// </summary>
public static class AccountOperationGate
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new(StringComparer.Ordinal);

    public sealed class Lease : IDisposable
    {
        private readonly SemaphoreSlim _gate;
        private int _disposed;

        internal Lease(SemaphoreSlim gate) => _gate = gate;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _gate.Release();
        }
    }

    /// <summary>等待该账号上一个操作结束；token 取消时抛出 OperationCanceledException，不会触达网络。</summary>
    public static async Task<Lease> EnterAsync(string accountId, CancellationToken cancellationToken = default)
    {
        var key = string.IsNullOrWhiteSpace(accountId) ? "\u0000" : accountId;
        var gate = Gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        return new Lease(gate);
    }

    /// <summary>仅用于诊断/测试：该账号当前是否正被某个操作持有。</summary>
    public static bool IsBusy(string accountId)
        => Gates.TryGetValue(accountId ?? string.Empty, out var gate) && gate.CurrentCount == 0;
}