using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>
/// 拉取各账号下支持的游戏内实时数据（体力 / 日常 / 活动）。
/// 只向实现了 <see cref="IGameInfoProvider"/> 的适配器请求；不支持的平台或游戏不会产生快照。
/// </summary>
public sealed class GameInfoService
{
    private static readonly TimeSpan AccountTimeout = TimeSpan.FromSeconds(120);

    private readonly AdapterRegistry _registry;

    public GameInfoService(AdapterRegistry registry)
    {
        _registry = registry;
    }

    public async Task<IReadOnlyList<GameInfoSnapshot>> QueryAllAsync(
        IReadOnlyList<AccountRecord> accounts,
        CancellationToken cancellationToken,
        Action<IReadOnlyList<GameInfoSnapshot>>? onPartial = null)
    {
        if (accounts.Count == 0)
            return Array.Empty<GameInfoSnapshot>();

        // 不同账号通常分属不同平台，并行拉取以缩短等待；任一账号完成即可先交给界面展示。
        // 同一账号内部由适配器顺序请求，避免触发风控。
        var results = new IReadOnlyList<GameInfoSnapshot>[accounts.Count];
        var tasks = new Task[accounts.Count];
        for (var i = 0; i < accounts.Count; i++)
        {
            var index = i;
            var account = accounts[i];
            tasks[i] = QueryAccountAndReportAsync(account, index, results, onPartial, cancellationToken);
        }
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results.SelectMany(list => list ?? Array.Empty<GameInfoSnapshot>()).ToList();
    }

    private async Task QueryAccountAndReportAsync(
        AccountRecord account,
        int index,
        IReadOnlyList<GameInfoSnapshot>[] results,
        Action<IReadOnlyList<GameInfoSnapshot>>? onPartial,
        CancellationToken cancellationToken)
    {
        var list = await QueryAccountSafeAsync(account, cancellationToken).ConfigureAwait(false);
        results[index] = list;
        onPartial?.Invoke(list);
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

        // 与签到、校验、后台提醒共用账号闸门：前一个流程结束前不向同一账号发出第二个请求。
        using var accountGate = await AccountOperationGate.EnterAsync(account.Id, cancellationToken).ConfigureAwait(false);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AccountTimeout);
        try
        {
            return await provider.QueryGameInfoAsync(account, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new[]
            {
                Fallback(account,
                    $"读取超时：{account.Community.DisplayName()}（{AccountLabel(account)}）读取游戏内资源与活动超过 {AccountTimeout.TotalSeconds:0} 秒未返回，请稍后重试"),
            };
        }
        catch (Exception ex)
        {
            return new[]
            {
                Fallback(account,
                    $"读取失败：{account.Community.DisplayName()}（{AccountLabel(account)}）读取游戏内资源与活动时出错：{ex.Message}"),
            };
        }
    }

    private static string AccountLabel(AccountRecord account)
        => string.IsNullOrWhiteSpace(account.DisplayName) ? "未命名账号" : account.DisplayName.Trim();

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
