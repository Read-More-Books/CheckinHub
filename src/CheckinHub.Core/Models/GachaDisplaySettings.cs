namespace CheckinHub.Core.Models;

/// <summary>每个游戏独立的抽卡记录显示设置。只影响记录明细的呈现，不回写或重算抽卡统计。</summary>
public sealed class GachaDisplaySettings
{
    /// <summary>是否显示各卡池的逐抽明细；关闭后只保留概览、出金与卡池统计。</summary>
    public bool ShowFullRecords { get; set; } = true;

    /// <summary>可见星级的位掩码：第 N 位代表 Rank=N（1★～6★；绝区零 4=S、3=A、2=B）。</summary>
    public int RankMask { get; set; }

    public bool IsRankVisible(int rank) => rank is >= 1 and <= 6 && (RankMask & (1 << rank)) != 0;

    public GachaDisplaySettings Clone() => new() { ShowFullRecords = ShowFullRecords, RankMask = RankMask };
}

public static class GachaDisplayRules
{
    /// <summary>当前游戏可选星级：只列该游戏实际存在的档位，并补充本机记录中新出现的稀有度（如旧记录的二星）。</summary>
    public static IReadOnlyList<int> AvailableRanks(string gameKey, GachaSummary? summary = null)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        var ranks = new HashSet<int>();
        if (rule != null)
        {
            if (rule.TopRank >= 6)
            {
                ranks.Add(6); ranks.Add(5); ranks.Add(4); ranks.Add(3);
            }
            else if (rule.TopRank == 4)
            {
                // 绝区零的接口稀有度为 S=4、A=3、B=2，没有五星/六星称号。
                ranks.Add(4); ranks.Add(3); ranks.Add(2);
            }
            else
            {
                ranks.Add(5); ranks.Add(4); ranks.Add(3);
            }
        }
        if (summary != null)
        {
            foreach (var record in summary.Pools.SelectMany(pool => pool.Records))
                if (record.Rank is >= 1 and <= 6) ranks.Add(record.Rank);
        }
        return ranks.OrderByDescending(rank => rank).ToList();
    }

    /// <summary>默认显示四星及以上（含六星游戏的全部六/五/四星，绝区零 S/A）；三星及更低默认收起为可选。</summary>
    public static int DefaultRankMask(string gameKey)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null) return 0;
        var threshold = rule.TopRank == 4 ? 3 : 4;
        var mask = 0;
        foreach (var rank in AvailableRanks(gameKey))
            if (rank >= threshold) mask |= 1 << rank;
        return mask;
    }

    public static GachaDisplaySettings Defaults(string gameKey)
        => new() { ShowFullRecords = true, RankMask = DefaultRankMask(gameKey) };

    /// <summary>四星及以上属于高星档；绝区零以 A 级(3)及以上为高星档。</summary>
    public static bool IsNotableRank(string gameKey, int rank)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        var threshold = rule?.TopRank == 4 ? 3 : 4;
        return rank >= threshold;
    }

    public static string RankName(string gameKey, int rank)
    {
        if (gameKey == "zzz")
            return rank switch { 4 => "S 级", 3 => "A 级", 2 => "B 级", _ => rank + " 级" };
        return rank switch
        {
            6 => "六星", 5 => "五星", 4 => "四星", 3 => "三星", 2 => "二星", 1 => "一星",
            _ => rank + " 星",
        };
    }

    public static string RankStars(int rank) => new('★', Math.Max(1, Math.Min(rank, 6)));

    /// <summary>按设置筛选逐抽明细。调用方传入的记录顺序保持不变（UI 传最新在前）。</summary>
    public static List<GachaRecord> FilterDetails(IEnumerable<GachaRecord> records, GachaDisplaySettings settings)
        => settings.ShowFullRecords ? records.Where(record => settings.IsRankVisible(record.Rank)).ToList() : new List<GachaRecord>();

    public static int CountRank(GachaSummary summary, int rank)
        => summary.Pools.Sum(pool => pool.Records.Count(record => record.Rank == rank));
}
