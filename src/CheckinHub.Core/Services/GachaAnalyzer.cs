using System.Globalization;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

/// <summary>角色活动池五星的「歪 / 不歪」名称目录；只做已知常驻名的保守归类，不猜当期 UP 排期。</summary>
public static class GachaFeaturedCatalog
{
    private static readonly IReadOnlyDictionary<string, HashSet<string>> StandardFiveStars =
        new Dictionary<string, HashSet<string>>(StringComparer.Ordinal)
        {
            ["genshin"] = Set("迪卢克", "琴", "莫娜", "刻晴", "七七", "提纳里", "迪希雅"),
            ["hsr"] = Set("姬子", "瓦尔特", "布洛妮娅", "杰帕德", "白露", "彦卿", "克拉拉"),
            ["zzz"] = Set("猫又", "珂蕾妲", "莱卡恩", "丽娜", "11号", "格莉丝"),
        };

    private static HashSet<string> Set(params string[] names) => new(names, StringComparer.OrdinalIgnoreCase);

    /// <summary>返回该游戏已知常驻五星名；未登记的游戏返回 null，调用方不得给 UP / 歪结论。</summary>
    public static IReadOnlySet<string>? KnownStandard(string gameKey)
        => StandardFiveStars.TryGetValue(gameKey, out var names) ? names : null;
}

/// <summary>纯离线统计：不依赖网络/Android，所有规则以卡池显式类型与记录顺序为依据。</summary>
public static class GachaAnalyzer
{
    public static GachaSummary BuildSummary(string gameKey, GachaStoredData data)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        var topRank = rule?.TopRank ?? 5;
        var secondRank = rule?.SecondRank ?? 4;
        var standard = GachaFeaturedCatalog.KnownStandard(gameKey);
        var summary = new GachaSummary
        {
            GameKey = gameKey,
            GameName = rule?.DisplayName ?? gameKey,
            Uid = data.Uid,
            UpdatedAt = data.UpdatedAt,
            TopRank = topRank,
        };

        var poolOrder = rule?.Pools.Select(p => p.PoolType).ToList() ?? new List<string>();
        foreach (var extra in data.Records.Select(r => GachaGameCatalog.NormalizePoolType(gameKey, r.PoolType)).Distinct())
        {
            if (!poolOrder.Contains(extra)) poolOrder.Add(extra);
        }

        var intervalTotal = 0;
        foreach (var poolType in poolOrder)
        {
            var records = data.Records
                .Where(r => GachaGameCatalog.NormalizePoolType(gameKey, r.PoolType) == poolType)
                .OrderBy(r => ParseTime(r.Time))
                .ThenBy(r => ParseIdSort(r.Id))
                .ToList();
            if (records.Count == 0) continue;

            var poolRule = rule?.Pools.FirstOrDefault(p => p.PoolType == poolType);
            var canJudgeFeatured = standard is { Count: > 0 } && poolRule?.IsCharacterEvent == true;
            var stats = new GachaPoolStats
            {
                PoolType = poolType,
                Label = GachaGameCatalog.PoolLabel(gameKey, poolType),
                HardPity = GachaGameCatalog.HardPity(gameKey, poolType),
                Total = records.Count,
                FourHardPity = gameKey is "genshin" or "hsr" or "zzz" ? 10 : 0,
            };

            var pity = 0;
            var fourPity = 0;
            var completePulls = 0;
            foreach (var record in records)
            {
                pity++;
                fourPity++;
                if (record.Rank == topRank)
                {
                    // 第一条可见五星的前方历史可能被接口截断，不冒充完整保底。后续每条区间均有上一可见五星作起点。
                    var intervalComplete = stats.TopCount > 0;
                    var hitName = (record.Name ?? string.Empty).Trim();
                    bool? featured = canJudgeFeatured ? !standard!.Contains(hitName) : null;
                    stats.FiveStars.Add(new GachaFiveStarRecord
                    {
                        Name = hitName,
                        ResourceId = (record.ResourceId ?? string.Empty).Trim(),
                        Time = record.Time,
                        PoolType = poolType,
                        PoolLabel = stats.Label,
                        ItemType = record.ItemType,
                        Pity = pity,
                        IntervalComplete = intervalComplete,
                        IsFeatured = featured,
                    });
                    if (intervalComplete)
                    {
                        stats.CompleteIntervals++;
                        completePulls += pity;
                    }
                    if (featured == true) stats.UpCount++;
                    else if (featured == false) stats.OffBannerCount++;
                    else if (featured == null && canJudgeFeatured) stats.VerdictUnknownCount++;
                    stats.TopCount++;
                    pity = 0;
                    fourPity = 0;
                }
                else if (record.Rank == secondRank)
                {
                    stats.FourCount++;
                    fourPity = 0;
                }
                else if (record.Rank > secondRank && record.Rank < topRank)
                {
                    // 若某游戏出现介于最高与次高之间的等级，4★或以上保底也应重置，但不计为四星数量。
                    fourPity = 0;
                }
            }

            stats.CurrentPity = pity;
            stats.CurrentFourPity = fourPity;
            stats.CurrentPityIsLowerBound = stats.TopCount == 0;
            stats.TopRate = Math.Round(stats.TopCount * 100.0 / stats.Total, 2);
            stats.AverageTop = stats.CompleteIntervals > 0
                ? Math.Round(completePulls / (double)stats.CompleteIntervals, 1)
                : null;
            var judged = stats.UpCount + stats.OffBannerCount;
            stats.UpWinRate = judged > 0
                ? Math.Round(stats.UpCount * 100.0 / judged, 1)
                : null;
            stats.FiveStars.Reverse(); // 最新出金在前
            summary.Pools.Add(stats);
            summary.TotalPulls += stats.Total;
            summary.TopCount += stats.TopCount;
            summary.FourCount += stats.FourCount;
            summary.CompleteIntervals += stats.CompleteIntervals;
            summary.UpCount += stats.UpCount;
            summary.OffBannerCount += stats.OffBannerCount;
            summary.VerdictUnknownCount += stats.VerdictUnknownCount;
            intervalTotal += completePulls;
        }

        summary.TopRate = summary.TotalPulls > 0 ? Math.Round(summary.TopCount * 100.0 / summary.TotalPulls, 2) : 0;
        summary.AverageTop = summary.CompleteIntervals > 0
            ? Math.Round(intervalTotal / (double)summary.CompleteIntervals, 1)
            : null;
        summary.RecentFiveStars = summary.Pools
            .SelectMany(p => p.FiveStars)
            .OrderByDescending(hit => ParseTime(hit.Time))
            .Take(50)
            .ToList();
        summary.Months = data.Records
            .Select(r => new { Record = r, Month = (r.Time ?? string.Empty).Trim() is { Length: >= 7 } s ? s[..7] : string.Empty })
            .Where(item => DateTime.TryParseExact(item.Month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .GroupBy(item => item.Month, StringComparer.Ordinal)
            .OrderByDescending(g => g.Key, StringComparer.Ordinal)
            .Select(g => new GachaMonthStats
            {
                YearMonth = g.Key,
                Total = g.Count(),
                TopCount = g.Count(item => item.Record.Rank == topRank),
            })
            .ToList();
        return summary;
    }

    private static DateTime ParseTime(string? text)
        => DateTime.TryParseExact((text ?? string.Empty).Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed : DateTime.MinValue;

    private static long ParseIdSort(string id) => long.TryParse(id, out var value) ? value : 0;
}
