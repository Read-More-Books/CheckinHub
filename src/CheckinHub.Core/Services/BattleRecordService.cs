using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>拉取各账号角色的深渊 / 终局战绩。只向实现 <see cref="IBattleRecordProvider"/> 的适配器请求。</summary>
public sealed class BattleRecordService
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(35);

    private readonly AdapterRegistry _registry;

    public BattleRecordService(AdapterRegistry registry)
    {
        _registry = registry;
    }

    public async Task<IReadOnlyList<BattleRecordSnapshot>> QueryAllAsync(
        IReadOnlyList<AccountRecord> accounts, CancellationToken cancellationToken)
    {
        if (accounts.Count == 0)
            return Array.Empty<BattleRecordSnapshot>();

        var tasks = accounts.Select(account => QueryAccountSafeAsync(account, cancellationToken)).ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.SelectMany(list => list).ToList();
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

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AccountTimeout);
        try
        {
            return await provider.QueryBattleRecordsAsync(account, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new[] { Fallback(account, "读取战绩超时，请稍后重试") };
        }
        catch (Exception ex)
        {
            return new[] { Fallback(account, ex.Message) };
        }
    }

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
