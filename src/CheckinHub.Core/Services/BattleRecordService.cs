using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>拉取各账号角色的深渊 / 终局战绩。只向实现 <see cref="IBattleRecordProvider"/> 的适配器请求。</summary>
public sealed class BattleRecordService
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(120);

    private readonly AdapterRegistry _registry;

    public BattleRecordService(AdapterRegistry registry)
    {
        _registry = registry;
    }

    public async Task<IReadOnlyList<BattleRecordSnapshot>> QueryAllAsync(
        IReadOnlyList<AccountRecord> accounts,
        CancellationToken cancellationToken,
        Action<IReadOnlyList<BattleRecordSnapshot>>? onPartial = null)
    {
        if (accounts.Count == 0)
            return Array.Empty<BattleRecordSnapshot>();

        var results = new IReadOnlyList<BattleRecordSnapshot>[accounts.Count];
        var tasks = new Task[accounts.Count];
        for (var i = 0; i < accounts.Count; i++)
        {
            var index = i;
            var account = accounts[i];
            tasks[i] = QueryAccountAndReportAsync(account, index, results, onPartial, cancellationToken);
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.SelectMany(list => list ?? Array.Empty<BattleRecordSnapshot>()).ToList();
    }

    private async Task QueryAccountAndReportAsync(
        AccountRecord account,
        int index,
        IReadOnlyList<BattleRecordSnapshot>[] results,
        Action<IReadOnlyList<BattleRecordSnapshot>>? onPartial,
        CancellationToken cancellationToken)
    {
        var list = await QueryAccountSafeAsync(account, cancellationToken).ConfigureAwait(false);
        results[index] = list;
        onPartial?.Invoke(list);
    }

    private async Task<IReadOnlyList<BattleRecordSnapshot>> QueryAccountSafeAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        ICommunityAdapter adapter;
        try
        {
            adapter = _registry.Get(account.Community);
        }
        catch
        {
            return Array.Empty<BattleRecordSnapshot>();
        }

        if (adapter is not IBattleRecordProvider provider)
            return Array.Empty<BattleRecordSnapshot>();

        // 战绩与签到/校验/资源查询互斥，避免同账号并行访问平台。
        using var accountGate = await AccountOperationGate.EnterAsync(account.Id, cancellationToken).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AccountTimeout);
        try
        {
            return await provider.QueryBattleRecordsAsync(account, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new[]
            {
                Fallback(account,
                    $"读取战绩超时：{account.Community.DisplayName()}（{AccountLabel(account)}）超过 {AccountTimeout.TotalSeconds:0} 秒未返回，请稍后重试"),
            };
        }
        catch (Exception ex)
        {
            return new[]
            {
                Fallback(account,
                    $"读取战绩失败：{account.Community.DisplayName()}（{AccountLabel(account)}）：{ex.Message}"),
            };
        }
    }

    private static string AccountLabel(AccountRecord account)
        => string.IsNullOrWhiteSpace(account.DisplayName) ? "未命名账号" : account.DisplayName.Trim();

    private static BattleRecordSnapshot Fallback(AccountRecord account, string message)
    {
        var (game, key) = account.Community switch
        {
            Community.MiHoYo => ("米游社", "hk4e_cn"),
            Community.Kuro => ("库街区", "3"),
            _ => (account.Community.DisplayName(), string.Empty),
        };
        return new BattleRecordSnapshot
        {
            AccountId = account.Id,
            Community = account.Community,
            AccountName = account.DisplayName,
            Game = game,
            GameKey = key,
            State = InfoState.Error,
            Error = string.IsNullOrWhiteSpace(message) ? "读取战绩失败" : message,
            FetchedAt = DateTimeOffset.Now,
        };
    }
}
