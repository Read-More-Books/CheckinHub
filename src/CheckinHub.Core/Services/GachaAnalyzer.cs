using System.Globalization;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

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
            var canJudgeFeatured = poolRule?.IsCharacterEvent == true;
            var stats = new GachaPoolStats
            {
                PoolType = poolType,
                Label = GachaGameCatalog.PoolLabel(gameKey, poolType),
                HardPity = GachaGameCatalog.HardPity(gameKey, poolType),
                Total = records.Count,
                FourHardPity = gameKey is "genshin" or "hsr" or "zzz" ? 10 : 0,
                // 详细记录：保留该池每一条原始抽卡事件（含低星），供各游戏逐池展开全部抽卡记录。
                Records = records,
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
                    // 官方抽卡接口只返回抽中物品，不返回「歪／UP」判定，也不返回捕获明光触发状态。
                    // 只按对应活动档期已审计的 UP 名单判定；没有档期或缺少物品身份时保留未知，不按常驻名单反推。
                    var verdict = ResolveVerdict(gameKey, poolRule, poolType, record);
                    var featured = verdict.Featured;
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
                        VerdictBranch = verdict.Branch,
                        IsVerifiedPermanentStandard = featured == false && (GachaPermanentStandardCatalog.IsVerifiedPermanentStandard(gameKey, record.ResourceId) || GachaPermanentStandardCatalog.IsVerifiedPermanentStandardByName(gameKey, hitName)),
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
        // 先按官方池型/卡池 ID 建立保底共享组，再统一按时间顺序在组内数水位；单池卡片只展示所属组的水位，绝不把独立池相加。
        var specs = new Dictionary<string, SklandPitySpec>(StringComparer.Ordinal);
        foreach (var group in labeled.GroupBy(x => x.PoolType, StringComparer.Ordinal))
            specs[group.Key] = ResolveSklandPitySpec(gameKey, group.Key, group.Select(x => x.Record).ToList());
        var (pityGroups, hitPities) = ComputeSklandPityGroups(labeled.Select(x => x.Record).ToList(), specs);
        var order = labeled.GroupBy(x => x.PoolType).OrderByDescending(g => g.Max(x => x.Record.OccurredAtMs)).Select(g => g.Key).ToList();
        foreach (var poolType in order)
        {
            var records = labeled.Where(x => x.PoolType == poolType).Select(x => x.Record)
                .OrderBy(r => r.OccurredAtMs).ThenBy(r => r.Position).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
            if (records.Count == 0) continue;
            var label = records.Select(r => r.PoolName).LastOrDefault(n => !string.IsNullOrWhiteSpace(n));
            var spec = specs.TryGetValue(poolType, out var knownSpec) ? knownSpec : SklandPitySpec.Unmodeled;
            var stats = new GachaPoolStats
            {
                PoolType = poolType,
                Label = string.IsNullOrWhiteSpace(label) ? GachaGameCatalog.PoolLabel(gameKey, poolType) : label!.Trim(),
                HardPity = spec.Key == null ? 0 : spec.HardPity,
                FourHardPity = 0,
                Total = records.Count,
                Records = records,
                PityGroup = spec.Key ?? string.Empty,
                PityGroupLabel = spec.Label,
                PitySharedAcrossPools = spec.Shared,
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
                    // 方舟：按官方记录里的卡池 ID 绑定该池官方六星 UP 名单；名单缺失的池（定向甄选/跨年欢庆等）保持未知，不按日期或名字猜。
                    // 终末地：仅限定/重构角色池的官方单一 up6CharId 可判六星 UP／非 UP；武器、联合、标准、启程、未知保持未知。
                    var verdict = ResolveVerdict(gameKey, null, poolType, record);
                    var featured = verdict.Featured;
                    hit.IsFeatured = featured;
                    hit.VerdictBranch = verdict.Branch;
                    if (featured == true) stats.UpCount++;
                    else if (featured == false)
                    {
                        stats.OffBannerCount++;
                        if (endfield) hit.IsVerifiedPermanentStandard = GachaPermanentStandardCatalog.IsVerifiedPermanentStandard(gameKey, record.ResourceId);
                    }
                    else if (VerdictApplies(gameKey, poolType, record))
                    {
                        // 只有真正按当期 UP 名单判断的卡池才存在“未判定”；常驻池不参与 UP／歪统计。
                        stats.VerdictUnknownCount++;
                    }
                    if (endfield && free)
                    {
                        hit.Pity = 0;
                        hit.IntervalComplete = false;
                        stats.FreeTopCount++;
                    }
                    else if (spec.Key != null && hitPities.TryGetValue(RecordPityKey(record), out var groupHit))
                    {
                        // 建模组：间隔取同组（共享保底）或本池独立组内相邻两次六星的付费抽数；免费抽已在预处理时跳过。
                        hit.Pity = groupHit.Pity;
                        hit.IntervalComplete = groupHit.IntervalComplete;
                        if (endfield)
                        {
                            paidTopSeen++;
                            paidPity = 0;
                        }
                        else
                        {
                            observedPity = 0;
                        }
                    }
                    else if (endfield)
                    {
                        hit.Pity = paidPity;
                        hit.IntervalComplete = paidTopSeen > 0;
                        paidTopSeen++;
                        paidPity = 0;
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
            if (spec.Key != null && pityGroups.TryGetValue(spec.Key, out var pityGroup))
            {
                // 共享组水位：同组其他卡池的抽数计入，免费抽不计入；没有可见付费六星时只能给出下界。
                stats.CurrentPity = pityGroup.Count;
                stats.CurrentPityIsLowerBound = !pityGroup.SeenTop;
            }
            else
            {
                stats.CurrentPity = endfield ? paidPity : observedPity;
                stats.CurrentPityIsLowerBound = endfield ? paidTopSeen == 0 : stats.TopCount == 0;
            }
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
            summary.VerdictUnknownCount += stats.VerdictUnknownCount;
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

    private sealed class SklandPitySpec
    {
        public string? Key { get; init; }
        public string Label { get; init; } = string.Empty;
        public int HardPity { get; init; }
        public bool PaidOnly { get; init; }
        public bool Shared { get; init; }
        public static SklandPitySpec Unmodeled { get; } = new();
    }

    private sealed class SklandPityGroupState
    {
        public int Count;
        public bool SeenTop;
    }

    private readonly record struct SklandHitPity(int Pity, bool IntervalComplete);

    private static string RecordPityKey(GachaRecord record)
        => !string.IsNullOrEmpty(record.Id) ? record.Id : record.PoolType + "|" + record.OccurredAtMs + "|" + record.Position;

    /// <summary>
    /// 按官方规则把方舟/终末地卡池映射到「保底共享组」。
    /// 方舟：gachaRuleType 0/5/8/9 为同一标准寻访共享水位（含常驻标准、限时标准、定向甄选、联合行动）；
    ///       4/6/10 为中坚寻访共享水位（含中坚寻访、中坚甄选、中坚联合）；限定/联动/跨年欢庆/归航各自当期独立、不继承。
    ///       99 抽为六星硬保底：前 50 抽 2%，第 51 抽起每抽 +2%，第 99 抽达到 100%。
    /// 终末地：特许寻访之间共享 80 抽六星保底；重构寻访之间共享 80 抽；辉光庆典（联合）每次独立 80 抽且不影响其他；
    ///         基础寻访 80 抽；启程寻访 40 抽内必出六星。以上只计非免费抽（加急招募免费十连不推进也不重置）。
    /// 武器申领按「申领次数」而非单件计数，记录层无法可靠还原申领批次时保持未覆盖、不显示进度条。
    /// 其它未列规则类型返回 null：不计算、不猜测。
    /// </summary>
    private static SklandPitySpec ResolveSklandPitySpec(string gameKey, string poolType, IReadOnlyList<GachaRecord> records)
    {
        if (gameKey == "arknights")
        {
            var info = GachaArknightsPoolCatalog.Find(poolType);
            if (info == null) return SklandPitySpec.Unmodeled;
            const string standardLabel = "标准寻访共享保底 · 同组卡池继承，99 抽必出六星";
            const string classicLabel = "中坚寻访共享保底 · 同组卡池继承，99 抽必出六星";
            const string limitedLabel = "限定寻访本期独立保底 · 本期结束清零、不跨期继承，99 抽必出六星";
            const string linkageLabel = "联动寻访本期独立保底 · 不继承到其他寻访，99 抽必出六星";
            const string attainLabel = "跨年欢庆本期独立保底 · 不跨期继承，99 抽必出六星";
            const string classicAttainLabel = "跨年欢庆·中坚本期独立保底 · 不跨期继承，99 抽必出六星";
            const string returnLabel = "归航寻访本期独立保底 · 本期结束清零、不继承，99 抽必出六星";
            return info.RuleType switch
            {
                0 or 5 or 8 or 9 => new SklandPitySpec { Key = "ark:standard", Label = standardLabel, HardPity = 99, Shared = true },
                4 or 6 or 10 => new SklandPitySpec { Key = "ark:classic", Label = classicLabel, HardPity = 99, Shared = true },
                1 => new SklandPitySpec { Key = "ark:limited:" + poolType, Label = limitedLabel, HardPity = 99 },
                2 => new SklandPitySpec { Key = "ark:linkage:" + poolType, Label = linkageLabel, HardPity = 99 },
                3 => new SklandPitySpec { Key = "ark:attain:" + poolType, Label = attainLabel, HardPity = 99 },
                7 => new SklandPitySpec { Key = "ark:classic_attain:" + poolType, Label = classicAttainLabel, HardPity = 99 },
                11 => new SklandPitySpec { Key = "ark:return:" + poolType, Label = returnLabel, HardPity = 99 },
                _ => SklandPitySpec.Unmodeled,
            };
        }
        if (gameKey == "endfield")
        {
            var categoryRaw = records.Select(r => r.Category).LastOrDefault(c => !string.IsNullOrWhiteSpace(c));
            var itemKind = records.Select(r => r.ItemType).LastOrDefault(t => !string.IsNullOrWhiteSpace(t));
            var official = SklandGachaParser.EndfieldOfficialCategory(categoryRaw, poolType, itemKind);
            return official.Key switch
            {
                "special" => new SklandPitySpec { Key = "ef:special", Label = "特许寻访共享保底 · 同组卡池继承，80 抽必出六星；仅付费抽计数", HardPity = 80, PaidOnly = true, Shared = true },
                "rerun" => new SklandPitySpec { Key = "ef:rerun", Label = "重构寻访共享保底 · 同组卡池继承，80 抽必出六星；仅付费抽计数", HardPity = 80, PaidOnly = true, Shared = true },
                "joint" => new SklandPitySpec { Key = "ef:joint:" + poolType, Label = "辉光庆典独立保底 · 80 抽必出六星，不继承到其他寻访；仅付费抽计数", HardPity = 80, PaidOnly = true },
                "beginner" => new SklandPitySpec { Key = "ef:beginner:" + poolType, Label = "启程寻访独立保底 · 40 抽内必出六星；仅付费抽计数", HardPity = 40, PaidOnly = true },
                "standard" => new SklandPitySpec { Key = "ef:standard", Label = "基础寻访独立保底 · 80 抽必出六星；仅付费抽计数", HardPity = 80, PaidOnly = true },
                _ => SklandPitySpec.Unmodeled,
            };
        }
        return SklandPitySpec.Unmodeled;
    }

    private static (Dictionary<string, SklandPityGroupState> Groups, Dictionary<string, SklandHitPity> Hits) ComputeSklandPityGroups(
        IReadOnlyList<GachaRecord> allRecords, IReadOnlyDictionary<string, SklandPitySpec> specs)
    {
        var groups = new Dictionary<string, SklandPityGroupState>(StringComparer.Ordinal);
        var hits = new Dictionary<string, SklandHitPity>(StringComparer.Ordinal);
        foreach (var record in allRecords
                     .OrderBy(r => r.OccurredAtMs).ThenBy(r => r.Position).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            // specs 以已归一的 poolType 为键；森空岛两游戏 PoolType 不做别名归一。
            var poolType = record.PoolType ?? string.Empty;
            if (!specs.TryGetValue(poolType, out var spec) || spec.Key == null) continue;
            if (spec.PaidOnly && record.IsFree) continue;
            if (!groups.TryGetValue(spec.Key, out var state))
                groups[spec.Key] = state = new SklandPityGroupState();
            if (record.Rank >= 6)
            {
                hits[RecordPityKey(record)] = new SklandHitPity(state.Count + 1, state.SeenTop);
                state.Count = 0;
                state.SeenTop = true;
            }
            else
            {
                state.Count++;
            }
        }
        return (groups, hits);
    }

    /// <summary>
    /// 统一的逐条 UP／歪判定入口。返回 null 表示不适用或证据不足（不适用不计入未判定；适用但证据不足由调用方计入未判定）。
    /// 分支代码只用于诊断，不含任何账号凭据或 UID。
    /// </summary>
    /// <summary>方舟限定类寻访(限定1/联动2/庆典3/特殊8)才可能判断当期 UP／歪；标准0、单UP常驻5、中坚4/6/7/10、联合9等常驻轮换池没有“歪”，只按六星统计。</summary>
    internal static bool IsArknightsVerdictRule(int ruleType) => ruleType is 1 or 2 or 3 or 8;

    /// <summary>该条最高星是否属于“按已验证当期 UP 名单判定”的范围；不适用时不计入歪、不判定也不计未判定。</summary>
    private static bool VerdictApplies(string gameKey, string poolType, GachaRecord record)
    {
        if (!string.Equals((record.ItemType ?? string.Empty).Trim(), "角色", StringComparison.Ordinal)) return false;
        if (gameKey == "arknights")
        {
            var info = GachaArknightsPoolCatalog.Find(poolType);
            // 未收录的池不能证明是常驻，保留未判定；已收录的限定类缺名单也保留未判定，常驻类直接不适用。
            return info == null || IsArknightsVerdictRule(info.RuleType);
        }
        if (gameKey == "endfield")
        {
            var info = GachaEndfieldPoolCatalog.Find(poolType);
            if (info == null) return true;
            // 基础/启程为常驻新手池，不参与；联合/自选没有唯一 UP 证据时保留未判定；其余没有单一 UP 的池不适用。
            return info.HasUpSix || info.PoolType == "joint";
        }
        return false;
    }

    private static (bool? Featured, string Branch) ResolveVerdict(string gameKey, GachaPoolRule? poolRule, string poolType, GachaRecord record)
    {
        var itemType = (record.ItemType ?? string.Empty).Trim();
        if (gameKey == "arknights")
        {
            if (!string.Equals(itemType, "角色", StringComparison.Ordinal)) return (null, "not_character_item");
            var info = GachaArknightsPoolCatalog.Find(poolType);
            if (info != null && !IsArknightsVerdictRule(info.RuleType))
                return (null, "ark_standard_pool_no_off_banner");
            var branch = GachaArknightsPoolCatalog.ExplainUpSix(poolType, record.ResourceId, record.Name);
            var verdict = GachaArknightsPoolCatalog.JudgeUpSix(poolType, record.ResourceId, record.Name);
            return (verdict, branch);
        }
        if (gameKey == "endfield")
        {
            if (!string.Equals(itemType, "角色", StringComparison.Ordinal)) return (null, "not_character_item");
            var efInfo = GachaEndfieldPoolCatalog.Find(poolType);
            if (efInfo != null && efInfo.PoolType is "standard" or "beginner")
                return (null, "ef_standard_pool_no_off_banner");
            var upSix = GachaOfficialVerdictCatalog.EndfieldUpSixId(poolType);
            if (upSix == null)
                return (null, efInfo == null ? "ef_pool_not_in_catalog" : "ef_pool_has_no_single_up6");
            var rid = (record.ResourceId ?? string.Empty).Trim();
            if (rid.Length == 0) return (null, "ef_missing_resource_id");
            var isUp = string.Equals(rid, upSix, StringComparison.OrdinalIgnoreCase);
            return (isUp, isUp ? "ef_up6_match" : "ef_not_up6");
        }
        if (poolRule?.IsCharacterEvent != true) return (null, "pool_not_character_event");
        if (gameKey == "wuwa")
        {
            if (string.IsNullOrWhiteSpace(record.Time) || string.IsNullOrWhiteSpace(record.ResourceId)) return (null, "wuwa_missing_hit_identity");
            var w = GachaOfficialVerdictCatalog.JudgeWuwa(poolType, record.Time, record.ResourceId);
            var reverb = string.Equals(poolType, "12", StringComparison.Ordinal);
            return w switch
            {
                true => (true, reverb ? "wuwa_reverb_up_featured" : "wuwa_audited_featured_up"),
                false => (false, reverb ? "wuwa_reverb_standard_off_banner" : "wuwa_standard_off_banner"),
                _ => (null, reverb ? "wuwa_reverb_selected_up_not_in_record" : "wuwa_featured_not_audited"),
            };
        }
        if (string.IsNullOrWhiteSpace(record.Time) || string.IsNullOrWhiteSpace(record.Name)) return (null, "mihy_missing_hit_identity");
        // 官方抽卡记录不含捕获明光触发字段：这里只判「是否命中当期已审计 UP 名单」，不推断明光触发状态。
        var m = GachaOfficialVerdictCatalog.JudgeMhy(gameKey, record.Time, record.Name);
        return m switch
        {
            true => (true, "mihy_official_window_up"),
            false => (false, "mihy_off_not_in_official_up"),
            _ => (null, "mihy_no_audited_window"),
        };
    }

    /// <summary>
    /// 逐条输出全部最高稀有度命中的判定清单（含未判定原因），供本地结构化诊断使用；不写库、不改动任何记录。
    /// 只有六星/五星/金（按游戏最高稀有度）进入清单，低稀有度不参与歪判定。
    /// </summary>
    public static List<GachaVerdictDiagnostic> ExplainVerdicts(string gameKey, GachaStoredData data)
    {
        var result = new List<GachaVerdictDiagnostic>();
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null || data?.Records == null) return result;
        foreach (var record in data.Records
                     .Where(r => r != null && r.Rank == rule.TopRank)
                     .OrderBy(r => r.OccurredAtMs).ThenBy(r => r.Position).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            var poolType = GachaGameCatalog.NormalizePoolType(gameKey, record.PoolType ?? string.Empty);
            bool? featured;
            string branch;
            if (rule.AuthKind == "skland")
            {
                var verdict = ResolveVerdict(gameKey, null, poolType, record);
                featured = verdict.Featured;
                branch = verdict.Branch;
            }
            else
            {
                var poolRule = rule.Pools.FirstOrDefault(p => p.PoolType == poolType);
                var verdict = ResolveVerdict(gameKey, poolRule, poolType, record);
                featured = verdict.Featured;
                branch = verdict.Branch;
            }
            result.Add(new GachaVerdictDiagnostic
            {
                GameKey = gameKey,
                PoolType = poolType,
                PoolName = (record.PoolName ?? string.Empty).Trim(),
                Name = (record.Name ?? string.Empty).Trim(),
                ResourceId = (record.ResourceId ?? string.Empty).Trim(),
                ItemType = (record.ItemType ?? string.Empty).Trim(),
                Time = (record.Time ?? string.Empty).Trim(),
                Rank = record.Rank,
                IsFeatured = featured,
                Branch = branch,
            });
        }
        return result;
    }

    private static DateTime ParseTime(string? text)
        => DateTime.TryParseExact((text ?? string.Empty).Trim(), "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed : DateTime.MinValue;

    private static long ParseIdSort(string id) => long.TryParse(id, out var value) ? value : 0;
}
/// <summary>一条最高稀有度命中的判定诊断（脱敏：仅游戏、卡池/物品官方 ID 与判定分支，不含 UID 或凭据）。</summary>
public sealed class GachaVerdictDiagnostic
{
    public string GameKey { get; set; } = string.Empty;
    public string PoolType { get; set; } = string.Empty;
    public string PoolName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ResourceId { get; set; } = string.Empty;
    public string ItemType { get; set; } = string.Empty;
    public string Time { get; set; } = string.Empty;
    public int Rank { get; set; }
    public bool? IsFeatured { get; set; }
    public string Branch { get; set; } = string.Empty;
}
