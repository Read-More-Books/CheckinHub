using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

public static class GachaAnalyzer
{
    public static GachaSummary BuildSummary(string gameKey, GachaStoredData data)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        var topRank = rule?.TopRank ?? 5;
        var secondRank = rule?.SecondRank ?? 4;
        var summary = new GachaSummary
        {
            GameKey = gameKey,
            GameName = rule?.DisplayName ?? gameKey,
            Uid = data.Uid,
            UpdatedAt = data.UpdatedAt,
            TopRank = topRank,
        };

        var poolOrder = rule?.Pools.Select(p => p.PoolType).ToList() ?? new List<string>();
        foreach (var extra in data.Records.Select(r => r.PoolType).Distinct())
        {
            if (!poolOrder.Contains(extra))
                poolOrder.Add(extra);
        }

        foreach (var poolType in poolOrder)
        {
            var records = data.Records
                .Where(r => r.PoolType == poolType)
                .OrderBy(r => r.Time, StringComparer.Ordinal)
                .ThenBy(r => ParseIdSort(r.Id))
                .ToList();
            if (records.Count == 0)
                continue;

            var stats = new GachaPoolStats
            {
                PoolType = poolType,
                Label = GachaGameCatalog.PoolLabel(gameKey, poolType),
                HardPity = GachaGameCatalog.HardPity(gameKey, poolType),
                Total = records.Count,
            };

            var pity = 0;
            foreach (var record in records)
            {
                pity++;
                if (record.Rank == topRank)
                {
                    stats.TopCount++;
                    stats.FiveStars.Add(new GachaFiveStarRecord
                    {
                        Name = record.Name,
                        Time = record.Time,
                        PoolType = poolType,
                        PoolLabel = stats.Label,
                        Pity = pity,
                    });
                    pity = 0;
                }
                else if (record.Rank == secondRank)
                {
                    stats.FourCount++;
                }
            }

            stats.CurrentPity = pity;
            stats.TopRate = stats.Total > 0 ? Math.Round(stats.TopCount * 100.0 / stats.Total, 2) : 0;
            stats.AverageTop = stats.TopCount > 0 ? Math.Round(stats.Total / (double)stats.TopCount, 1) : 0;
            stats.FiveStars.Reverse(); // 最新出金在前
            summary.Pools.Add(stats);
            summary.TotalPulls += stats.Total;
        }

        return summary;
    }

    private static long ParseIdSort(string id)
    {
        if (long.TryParse(id, out var value))
            return value;
        return 0;
    }
}
