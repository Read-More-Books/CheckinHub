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
            switch (gameKey)
            {
                case "arknights":
                    // 方舟寻访最低三星；公开招募限定的一星、二星不冒充寻访档位。
                    ranks.Add(6); ranks.Add(5); ranks.Add(4); ranks.Add(3);
                    break;
                case "endfield":
                    // 终末地寻访只有六/五/四星，没有三星；不能把方舟的档位套过来。
                    ranks.Add(6); ranks.Add(5); ranks.Add(4);
                    break;
                case "zzz":
                    // 绝区零以 S=4、A=3、B=2 分级，没有五星/六星称号。
                    ranks.Add(4); ranks.Add(3); ranks.Add(2);
                    break;
                default:
                    ranks.Add(5); ranks.Add(4); ranks.Add(3);
                    break;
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

    /// <summary>把本机旧设置限制到本游戏实际可选档位；若旧记录出现新档位或全被清掉则回退到本游戏默认。</summary>
    public static int SanitizeMask(string gameKey, int mask, GachaSummary? summary = null)
    {
        var allowed = 0;
        foreach (var rank in AvailableRanks(gameKey, summary)) allowed |= 1 << rank;
        var clean = mask & allowed;
        return clean != 0 ? clean : DefaultRankMask(gameKey);
    }

    public static GachaDisplaySettings Defaults(string gameKey)
        => new() { ShowFullRecords = true, RankMask = DefaultRankMask(gameKey) };

    /// <summary>
    /// 可点开查看高清美术的高星范围：含六星的游戏只开放五星、六星；
    /// 原神/星铁/鸣潮开放四星、五星；绝区零按同层级开放 A、S。三星及以下不弹大图。
    /// </summary>
    public static bool CanOpenLargeArtwork(string gameKey, int rank)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null) return false;
        if (rule.TopRank >= 6) return rank >= 5;
        return rule.TopRank == 4 ? rank >= 3 : rank >= 4;
    }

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