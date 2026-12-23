using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>
/// 拉取各账号下支持的游戏内实时数据（体力 / 日常 / 活动）。
/// 只向实现了 <see cref="IGameInfoProvider"/> 的适配器请求；不支持的平台或游戏不会产生快照。
/// </summary>
public sealed class GameInfoService
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(35);

    private readonly AdapterRegistry _registry;

    public GameInfoService(AdapterRegistry registry)
    {
        _registry = registry;
    }

    public async Task<IReadOnlyList<GameInfoSnapshot>> QueryAllAsync(
        IReadOnlyList<AccountRecord> accounts, CancellationToken cancellationToken)
    {
        if (accounts.Count == 0)
            return Array.Empty<GameInfoSnapshot>();

        // 不同账号通常分属不同平台，并行拉取以缩短等待；同一账号内部由适配器顺序请求，避免触发风控。
        var tasks = accounts.Select(account => QueryAccountSafeAsync(account, cancellationToken)).ToArray();
        var results = await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.SelectMany(list => list).ToList();
    }

    private async Task<IReadOnlyList<GameInfoSnapshot>> QueryAccountSafeAsync(
        AccountRecord account, CancellationToken cancellationToken)
    {
        ICommunityAdapter adapter;
        try
        {
            adapter = _registry.Get(account.Community);
        }
        catch
        {
            return Array.Empty<GameInfoSnapshot>();
        }

        if (adapter is not IGameInfoProvider provider)
            return Array.Empty<GameInfoSnapshot>();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AccountTimeout);
        try
        {
            return await provider.QueryGameInfoAsync(account, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new[] { Fallback(account, "读取超时，请稍后重试") };
        }
        catch (Exception ex)
        {
            return new[] { Fallback(account, ex.Message) };
        }
    }

    private static GameInfoSnapshot Fallback(AccountRecord account, string message)
    {
        var (game, key) = account.Community switch
        {
            Community.MiHoYo => ("米游社", "hk4e_cn"),
            Community.Kuro => ("库街区", "3"),
            Community.Skland => ("森空岛", "arknights"),
            Community.Netease => ("网易大神", "onmyoji"),
            _ => (account.Community.DisplayName(), string.Empty),
        };
        return new GameInfoSnapshot
        {
            AccountId = account.Id,
            Community = account.Community,
            AccountName = account.DisplayName,
            Game = game,
            GameKey = key,
            RoleName = string.IsNullOrWhiteSpace(account.DisplayName) ? "未命名账号" : account.DisplayName,
            Uid = account.Identity,
            State = InfoState.Error,
            Error = string.IsNullOrWhiteSpace(message) ? "读取失败，请稍后重试" : message,
        };
    }
}
