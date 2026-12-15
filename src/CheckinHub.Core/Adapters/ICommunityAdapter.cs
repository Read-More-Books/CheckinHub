using CheckinHub.Core.Models;

namespace CheckinHub.Core.Adapters;

public interface ICommunityAdapter
{
    Community Community { get; }

    bool SupportsQrLogin { get; }

    /// <summary>手动导入凭据时的说明文字。</summary>
    string ImportHint { get; }

    Task<QrLoginSession> BeginQrLoginAsync(CancellationToken cancellationToken);

    Task<QrPollResult> PollQrLoginAsync(QrLoginSession session, CancellationToken cancellationToken);

    Task<AccountRecord> CompleteQrLoginAsync(QrLoginSession session, QrPollResult result, CancellationToken cancellationToken);

    /// <summary>手动导入凭据（Cookie / Token）。无法解析时返回 null。</summary>
    Task<AccountRecord?> ImportAsync(string rawText, CancellationToken cancellationToken);

    Task<SessionCheck> ValidateAsync(AccountRecord account, CancellationToken cancellationToken);

    Task<IReadOnlyList<CheckinOutcome>> CheckinAsync(AccountRecord account, CancellationToken cancellationToken);

    /// <summary>该游戏是否支持在本社区自动签到。</summary>
    bool IsGameSupported(string gameKey, string gameName);
}

public sealed class AdapterRegistry
{
    private readonly Dictionary<Community, ICommunityAdapter> _adapters;

    public AdapterRegistry(IEnumerable<ICommunityAdapter> adapters)
    {
        _adapters = adapters.ToDictionary(a => a.Community);
    }

    public ICommunityAdapter Get(Community community)
        => _adapters.TryGetValue(community, out var adapter)
            ? adapter
            : throw new NotSupportedException($"不支持的社区：{community}");

    public IReadOnlyCollection<ICommunityAdapter> All => _adapters.Values;
}
