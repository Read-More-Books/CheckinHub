namespace CheckinHub.Core.Models;

/// <summary>一个终局玩法（深渊 / 混沌回忆 / 式舆防卫战等）的本期战绩。</summary>
public sealed class EndgameMode
{
    public string Key { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    /// <summary>期数/主题名称，例如「第 1037 期」「虚事成理」。</summary>
    public string PeriodName { get; set; } = string.Empty;

    public string Detail { get; set; } = string.Empty;

    public int Stars { get; set; }

    public int MaxStars { get; set; }

    public int Score { get; set; }

    public int MaxScore { get; set; }

    public long StartTimestamp { get; set; }

    public long EndTimestamp { get; set; }

    public bool HasData { get; set; }

    /// <summary>无记录 / 单项查询失败时的说明文案。</summary>
    public string EmptyText { get; set; } = "本期暂无记录";
}

/// <summary>某个角色的终局战绩快照。</summary>
public sealed class BattleRecordSnapshot
{
    public string AccountId { get; set; } = string.Empty;

    public Community Community { get; set; }

    public string AccountName { get; set; } = string.Empty;

    public string Game { get; set; } = string.Empty;

    public string GameKey { get; set; } = string.Empty;

    public string RoleName { get; set; } = string.Empty;

    public string Uid { get; set; } = string.Empty;

    public string Server { get; set; } = string.Empty;

    public DateTimeOffset FetchedAt { get; set; } = DateTimeOffset.Now;

    public InfoState State { get; set; } = InfoState.Ok;

    public string Error { get; set; } = string.Empty;

    /// <summary>本次没有刷新成功，当前展示的是上一次成功读取的缓存；FetchedAt 仍是原始读取时间。</summary>
    public bool IsStale { get; set; }

    /// <summary>本次刷新失败的原因（仅展示层填充，不写入缓存）。</summary>
    public string StaleReason { get; set; } = string.Empty;

    public List<EndgameMode> Modes { get; set; } = new();

    public bool HasAnyData => Modes.Any(m => m.HasData);
}

public interface IBattleRecordProvider
{
    Task<IReadOnlyList<BattleRecordSnapshot>> QueryBattleRecordsAsync(AccountRecord account, CancellationToken cancellationToken);
}
