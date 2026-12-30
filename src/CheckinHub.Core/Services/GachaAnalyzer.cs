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
        // v3.7：两款森空岛游戏只展示官方原始记录里的六星与五星，规则与米游体系不同，单独统计，不复用虚构的硬保底/常驻名单。
        if (rule?.AuthKind == "skland" && gameKey is "arknights" or "endfield")
            return BuildSklandSummary(gameKey, data, rule);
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
                    // 官方抽卡接口只返回抽中物品，不返回「歪／UP」判定。不能把非旧常驻名单的五星一律视为 UP：
                    // 官方扩充常驻、常驻角色限时 UP、同名多形态都会让这种排除法误判。没有绑定该档期官方 UP 名单时明确为未知。
                    bool? featured = canJudgeFeatured ? GachaOfficialVerdictCatalog.JudgeMhy(gameKey, record.Time, hitName) : gameKey == "wuwa" ? GachaOfficialVerdictCatalog.JudgeWuwa(poolType, record.Time, record.ResourceId) : null;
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

    /// <summary>
    /// 森空岛游戏基础统计（只计六星与五星，低星只进入总抽数，不单独展示）。
    /// 方舟六星间隔是「本池可见抽数」，同系列共享水位可能跨池，不把单池间隔冒充完整平均或剩余保底。
    /// 终末地免费抽不推进也不重置付费垫抽；免费六星单独标记并计入总六星，但不进入付费间隔。
    /// </summary>
    private static GachaSummary BuildSklandSummary(string gameKey, GachaStoredData data, GachaGameRule rule)
    {
        const int topRank = 6;
        const int secondRank = 5;
        var endfield = gameKey == "endfield";
        var summary = new GachaSummary
        {
            GameKey = gameKey,
            GameName = rule.DisplayName,
            Uid = data.Uid,
            UpdatedAt = data.UpdatedAt,
            TopRank = topRank,
        };
        var labeled = data.Records.Select(r => new { Record = r, PoolType = GachaGameCatalog.NormalizePoolType(gameKey, r.PoolType) }).ToList();
        var order = labeled.GroupBy(x => x.PoolType).OrderByDescending(g => g.Max(x => x.Record.OccurredAtMs)).Select(g => g.Key).ToList();
        foreach (var poolType in order)
        {
            var records = labeled.Where(x => x.PoolType == poolType).Select(x => x.Record)
                .OrderBy(r => r.OccurredAtMs).ThenBy(r => r.Position).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
            if (records.Count == 0) continue;
            var label = records.Select(r => r.PoolName).LastOrDefault(n => !string.IsNullOrWhiteSpace(n));
            var stats = new GachaPoolStats
            {
                PoolType = poolType,
                Label = string.IsNullOrWhiteSpace(label) ? GachaGameCatalog.PoolLabel(gameKey, poolType) : label!.Trim(),
                HardPity = 0,
                FourHardPity = 0,
                Total = records.Count,
                Records = records,
            };
            if (endfield)
            {
                var categoryRaw = records.Select(r => r.Category).LastOrDefault(c => !string.IsNullOrWhiteSpace(c));
                var itemKind = records.Select(r => r.ItemType).LastOrDefault(t => !string.IsNullOrWhiteSpace(t));
                var official = SklandGachaParser.EndfieldOfficialCategory(categoryRaw, poolType, itemKind);
                stats.Category = official.Key;
                stats.CategoryName = official.Name;
                stats.CategoryOrder = official.Order;
            }
            else
            {
                // 方舟分类名只能取官网分类目录，不凭池 ID 猜；重同步时由 MergeSkland 回填旧记录。
                var officialName = records.Select(r => r.CategoryName).LastOrDefault(n => !string.IsNullOrWhiteSpace(n));
                if (!string.IsNullOrWhiteSpace(officialName))
                {
                    stats.Category = records.Select(r => r.Category).LastOrDefault(c => !string.IsNullOrWhiteSpace(c)) ?? string.Empty;
                    stats.CategoryName = officialName!.Trim();
                    stats.CategoryOrder = records.Where(r => r.CategoryOrder > 0).Select(r => r.CategoryOrder).DefaultIfEmpty(0).Min();
                }
            }
            var observedPity = 0;
            var paidPity = 0;
            var paidTopSeen = 0;
            var anyTopSeen = false;
            foreach (var record in records)
            {
                var free = endfield && record.IsFree;
                if (free) stats.FreeCount++;
                if (endfield && !free) paidPity++;
                else if (!endfield) observedPity++;

                if (record.Rank == topRank)
                {
                    var hit = new GachaFiveStarRecord
                    {
                        Name = (record.Name ?? string.Empty).Trim(),
                        ResourceId = (record.ResourceId ?? string.Empty).Trim(),
                        Time = record.Time,
                        PoolType = poolType,
                        PoolLabel = stats.Label,
                        ItemType = record.ItemType,
                        IsFree = free,
                        Position = record.Position,
                    };
                    // 终末地：仅限定/重构角色池的官方单一 up6CharId 可判六星 UP／非 UP；武器、联合、标准、启程、未知不猜。
                    if (endfield && string.Equals(record.ItemType, "角色", StringComparison.Ordinal) && GachaOfficialVerdictCatalog.EndfieldUpSixId(poolType) is { } upSix)
                    {
                        var isUp = string.Equals((record.ResourceId ?? string.Empty).Trim(), upSix, StringComparison.OrdinalIgnoreCase);
                        hit.IsFeatured = isUp;
                        if (isUp) stats.UpCount++; else stats.OffBannerCount++;
                    }
                    if (!endfield && string.Equals(record.ItemType, "角色", StringComparison.Ordinal) && GachaOfficialVerdictCatalog.JudgeArknights(record.Time, record.Name) is { } arkUp)
                    {
                        hit.IsFeatured = arkUp;
                        if (arkUp) stats.UpCount++; else stats.OffBannerCount++;
                    }
                    if (endfield)
                    {
                        if (free)
                        {
                            hit.Pity = 0;
                            hit.IntervalComplete = false;
                            stats.FreeTopCount++;
                        }
                        else
                        {
                            hit.Pity = paidPity;
                            hit.IntervalComplete = paidTopSeen > 0;
                            paidTopSeen++;
                            paidPity = 0;
                        }
                    }
                    else
                    {
                        hit.Pity = observedPity;
                        hit.IntervalComplete = anyTopSeen;
                        observedPity = 0;
                    }
                    anyTopSeen = true;
                    stats.TopCount++;
                    stats.FiveStars.Add(hit);
                }
                else if (record.Rank == secondRank)
                {
                    stats.FourCount++;
                }
            }
            stats.CurrentPity = endfield ? paidPity : observedPity;
            stats.CurrentPityIsLowerBound = endfield ? paidTopSeen == 0 : stats.TopCount == 0;
            stats.TopRate = Math.Round(stats.TopCount * 100.0 / stats.Total, 2);
            var judgedUp = stats.UpCount + stats.OffBannerCount;
            stats.UpWinRate = judgedUp > 0 ? Math.Round(stats.UpCount * 100.0 / judgedUp, 1) : null;
            // 跨池共享保底/免费抽/轮换保证使单池平均不成立；不输出可能误导的均抽。
            stats.AverageTop = null;
            stats.FiveStars.Reverse();
            summary.Pools.Add(stats);
            summary.TotalPulls += stats.Total;
            summary.TopCount += stats.TopCount;
            summary.FourCount += stats.FourCount;
            summary.FreeCount += stats.FreeCount;
            summary.FreeTopCount += stats.FreeTopCount;
            summary.UpCount += stats.UpCount;
            summary.OffBannerCount += stats.OffBannerCount;
        }
        summary.TopRate = summary.TotalPulls > 0 ? Math.Round(summary.TopCount * 100.0 / summary.TotalPulls, 2) : 0;
        summary.AverageTop = null;
        summary.RecentFiveStars = summary.Pools.SelectMany(p => p.FiveStars)
            .OrderByDescending(hit => ParseTime(hit.Time)).ThenByDescending(hit => hit.Position).ThenBy(hit => hit.PoolType, StringComparer.Ordinal).Take(50).ToList();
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