using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace CheckinHub.Core.Models;

/// <summary>
/// Canonical signature fields for cached progress rows. Text is length-prefixed in UTF-16 code units,
/// numbers are invariant and terminated, so commas/slashes/pipes inside labels cannot imitate structure.
/// </summary>
public static class ProgressSignature
{
    private static void AppendText(StringBuilder sb, string? value)
    {
        if (value is null)
        {
            sb.Append("-1:");
            return;
        }
        sb.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
    }

    private static void AppendNumber(StringBuilder sb, long value)
        => sb.Append(value.ToString(CultureInfo.InvariantCulture)).Append(';');

    private static void AppendFlag(StringBuilder sb, bool value)
        => sb.Append(value ? '1' : '0').Append(';');

    /// <summary>Appends every display-relevant field; each item has a fixed arity, each text is self-delimiting.</summary>
    public static void AppendStats(StringBuilder sb, IEnumerable<ProgressStat> stats)
    {
        foreach (var stat in stats)
        {
            AppendText(sb, stat.Label);
            AppendNumber(sb, stat.Current);
            AppendNumber(sb, stat.Max);
            AppendText(sb, stat.Detail);
            AppendText(sb, stat.Period);
            AppendFlag(sb, stat.Completed);
            AppendFlag(sb, stat.Claimed);
            AppendNumber(sb, (int)stat.Kind);
            AppendNumber(sb, (int)stat.Reward);
            AppendFlag(sb, stat.NotYetOpen);
            AppendNumber(sb, stat.StartTimestamp);
            AppendNumber(sb, stat.EndTimestamp);
            AppendText(sb, stat.IconUrl);
            AppendNumber(sb, stat.FeaturedArtworks.Count);
            foreach (var artwork in stat.FeaturedArtworks)
            {
                AppendText(sb, artwork.Name);
                AppendText(sb, artwork.IconUrl);
                AppendNumber(sb, artwork.Rarity);
                AppendNumber(sb, (int)artwork.BannerType);
            }
            AppendNumber(sb, stat.FeaturedNames.Count);
            foreach (var name in stat.FeaturedNames)
                AppendText(sb, name);
            // 星级分组也是显示内容：官方纠正某名字的星级/类型后，即使名单文本未变也要刷新旧缓存界面。
            AppendNumber(sb, stat.FeaturedNameGroups.Count);
            foreach (var group in stat.FeaturedNameGroups)
            {
                AppendNumber(sb, group.Rarity);
                AppendNumber(sb, (int)group.ItemType);
                AppendNumber(sb, group.Names.Count);
                foreach (var name in group.Names)
                    AppendText(sb, name);
            }
            AppendText(sb, stat.IconKey);
            AppendNumber(sb, (int)stat.Section);
            AppendNumber(sb, (int)stat.BannerType);
        }
    }
}
