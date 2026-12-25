using System.Globalization;

namespace CheckinHub.Core.Models;

/// <summary>
/// R13 展示层分组：不修改适配器摄入的条目，也不改变状态语义。
/// 同一个父级下的动态子项（如「探索派遣 #1」「探索派遣 · 角色名」「公开招募 · 栏位 1」）
/// 由界面默认折叠；适配器已经给出的同名汇总仍是最权威的折叠态摘要。
/// </summary>
public sealed class ProgressDisplayGroup
{
    public string Key { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public bool IsGrouped { get; init; }
    public ProgressStat? Aggregate { get; set; }
    public List<ProgressStat> Items { get; } = new();
}

public static class ProgressDisplayGrouping
{
    private const string Separator = " · ";

    /// <summary>拆出显式分组前缀。只识别适配器的机械分隔符，不按活动标题做语义猜测。</summary>
    public static bool TrySplitLabel(string? label, out string title, out string child)
    {
        title = string.Empty;
        child = string.Empty;
        var raw = (label ?? string.Empty).Trim();
        var dot = raw.IndexOf(Separator, StringComparison.Ordinal);
        if (dot > 0 && dot + Separator.Length < raw.Length)
        {
            title = raw[..dot].Trim();
            child = raw[(dot + Separator.Length)..].Trim();
            return title.Length > 0 && child.Length > 0;
        }
        // 星铁的部分派遣只有编号（探索派遣 #1）。只把末尾纯数字视为编号。
        var hash = raw.LastIndexOf(" #", StringComparison.Ordinal);
        if (hash > 0 && hash + 2 < raw.Length)
        {
            var tail = raw[(hash + 2)..].Trim();
            if (tail.Length > 0 && tail.All(char.IsDigit))
            {
                title = raw[..hash].Trim();
                child = "#" + tail;
                return title.Length > 0;
            }
        }
        return false;
    }

    /// <summary>
    /// 保留原始顺序；首个出现的位置就是组的位置。只有至少两个主项目才折叠，
    /// 单个项目直接按原行展示（不把「标签刷新」或一个派遣误算成多项）。
    /// </summary>
    public static IReadOnlyList<ProgressDisplayGroup> Group(IReadOnlyList<ProgressStat>? source)
    {
        var stats = source ?? Array.Empty<ProgressStat>();
        var primaryCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var stat in stats)
        {
            if (TrySplitLabel(stat.Label, out var title, out var child)
                && !(string.Equals(title, "公开招募", StringComparison.Ordinal)
                     && !child.StartsWith("栏位", StringComparison.Ordinal)))
                primaryCounts[title] = primaryCounts.GetValueOrDefault(title) + 1;
        }
        var collapsible = primaryCounts.Where(pair => pair.Value >= 2).Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);

        var result = new List<ProgressDisplayGroup>();
        var byTitle = new Dictionary<string, ProgressDisplayGroup>(StringComparer.Ordinal);
        foreach (var stat in stats)
        {
            if (TrySplitLabel(stat.Label, out var title, out _))
            {
                if (!collapsible.Contains(title))
                {
                    result.Add(new ProgressDisplayGroup { Key = (stat.Label ?? string.Empty).Trim(), Title = title, IsGrouped = false, Aggregate = stat });
                    continue;
                }
                if (!byTitle.TryGetValue(title, out var group))
                {
                    group = new ProgressDisplayGroup { Key = title, Title = title, IsGrouped = true };
                    byTitle[title] = group;
                    result.Add(group);
                }
                group.Items.Add(stat);
                continue;
            }
            var trimmed = (stat.Label ?? string.Empty).Trim();
            if (collapsible.Contains(trimmed))
            {
                if (!byTitle.TryGetValue(trimmed, out var group))
                {
                    group = new ProgressDisplayGroup { Key = trimmed, Title = trimmed, IsGrouped = true };
                    byTitle[trimmed] = group;
                    result.Add(group);
                }
                if (group.Aggregate == null)
                    group.Aggregate = stat;
                else
                    result.Add(new ProgressDisplayGroup { Key = trimmed, Title = trimmed, IsGrouped = false, Aggregate = stat });
                continue;
            }
            result.Add(new ProgressDisplayGroup { Key = trimmed, Title = trimmed, IsGrouped = false, Aggregate = stat });
        }
        return result;
    }

    /// <summary>公开招募的「标签刷新」是伴随栏位的信息行，不能冒充第四个招募栏位。</summary>
    private static bool IsAuxiliary(ProgressDisplayGroup group, ProgressStat stat)
    {
        if (!string.Equals(group.Title, "公开招募", StringComparison.Ordinal))
            return false;
        return TrySplitLabel(stat.Label, out _, out var child)
               && !child.StartsWith("栏位", StringComparison.Ordinal);
    }

    public static int PrimaryCount(ProgressDisplayGroup group)
        => group.IsGrouped ? group.Items.Count(item => !IsAuxiliary(group, item)) : 1;

    /// <summary>折叠时的一句话总计。数值/领取状态仍只取自 ProgressStatusPresenter，不在此处推断。</summary>
    public static string CollapsedSummary(ProgressDisplayGroup group)
    {
        if (!group.IsGrouped)
        {
            var single = ProgressStatusPresenter.Describe(group.Aggregate ?? new ProgressStat { Label = group.Title });
            return single.RightText;
        }
        var count = PrimaryCount(group);
        var noun = string.Equals(group.Title, "公开招募", StringComparison.Ordinal)
            ? count.ToString(CultureInfo.InvariantCulture) + " 个栏位"
            : count.ToString(CultureInfo.InvariantCulture) + " 项";
        if (group.Aggregate == null)
            return noun;
        var aggregate = ProgressStatusPresenter.Describe(group.Aggregate);
        return string.IsNullOrWhiteSpace(aggregate.RightText) ? noun : noun + " · " + aggregate.RightText;
    }

    public static string ExpandedAriaLabel(ProgressDisplayGroup group, bool expanded)
        => $"{group.Title}，{CollapsedSummary(group)}，{(expanded ? "已展开，点按收起" : "已折叠，点按展开")}";
}

/// <summary>一个游戏的即将结束活动总计；标题直接说人话，不再暴露内部时间分桶数字。</summary>
public sealed record EndingGameNotice(string Game, IReadOnlyList<ProgressStat> Items)
{
    public int Count => Items.Count;
    public string Title => $"{Game} {Count} 项活动即将结束";
}

public static class ActivityEndingDigest
{
    /// <summary>
    /// 仅接收已经过展示开关、卡池分区与「即将结束」判定的候选。
    /// 同一游戏跨多个角色/账号的同一活动只计一次；不同名称或不同截止时间仍分别计数。
    /// </summary>
    public static IReadOnlyList<EndingGameNotice> Build(IEnumerable<(string Game, ProgressStat Stat)> candidates, DateTimeOffset now)
    {
        var output = new List<EndingGameNotice>();
        foreach (var game in candidates
                     .Where(candidate => ActivityExpiry.Evaluate(candidate.Stat, now).IsSoon)
                     .GroupBy(candidate => (candidate.Game ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase))
        {
            var unique = game
                .Select(candidate => candidate.Stat)
                .Where(stat => stat.EndTimestamp > 0)
                .DistinctBy(stat => ((stat.Label ?? string.Empty).Trim(), stat.EndTimestamp))
                .OrderBy(stat => ActivityExpiry.SortRank(ActivityExpiry.Evaluate(stat, now).Urgency))
                .ThenBy(stat => stat.EndTimestamp)
                .ToList();
            if (unique.Count == 0)
                continue;
            var title = game.First().Game?.Trim();
            output.Add(new EndingGameNotice(string.IsNullOrWhiteSpace(title) ? "未命名游戏" : title, unique));
        }
        return output;
    }
}
