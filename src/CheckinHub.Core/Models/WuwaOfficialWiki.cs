using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CheckinHub.Core.Models;

/// <summary>库街区官方图鉴目录的一条记录：entryId、正式名、官方星级（来自 content.star）。</summary>
public sealed record WuwaCatalogueEntry(string EntryId, string Name, int Rarity);

/// <summary>
/// 库街区官方 wiki 的卡池元数据解析。纯映射、无网络：测试用真实字段形状离线核验。
/// 角色/武器目录只提供正式名称；详情中的“基础信息”立绘/武器原图不带抽卡星级角标。
/// </summary>
public static class WuwaOfficialWiki
{
    /// <summary>从 getPage 的 data.results.records 读取 entryId → 官方名称；不采用别名/简称或猜测翻译。</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> ReadCatalogueNames(JsonNode? json)
        => ReadCatalogueEntries(json).Select(e => new KeyValuePair<string, string>(e.EntryId, e.Name)).ToList();

    /// <summary>
    /// 从同一官方目录读取 entryId、正式名与 content.star（角色/武器详情页的星级，原响应多为字符串 "4"/"5"）。
    /// 缺失或非整数值记 0，不用名称/卡池位置推断；消费端只在全名单星级完整时生成分组。
    /// </summary>
    public static IReadOnlyList<WuwaCatalogueEntry> ReadCatalogueEntries(JsonNode? json)
    {
        var result = new List<WuwaCatalogueEntry>();
        if (json?["data"]?["results"]?["records"] is not JsonArray records) return result;
        foreach (var node in records)
        {
            if (node is not JsonObject record) continue;
            var id = Text(record["entryId"]);
            var name = Text(record["name"]).Trim();
            if (id.Length == 0 || name.Length == 0) continue;
            var rawStar = Text(record["content"]?["star"]).Trim();
            var rarity = int.TryParse(rawStar, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                && parsed is >= 3 and <= 5 ? parsed : 0;
            result.Add(new WuwaCatalogueEntry(id, name, rarity));
        }
        return result;
    }

    public static string ReadEntryName(JsonNode? json)
    {
        var data = json?["data"];
        var name = Text(data?["name"]).Trim();
        return name.Length > 0 ? name : Text(data?["content"]?["title"]).Trim();
    }

    /// <summary>
    /// 角色详情的基础资料 role.figures 中取“基础信息”官方立绘；武器详情基础信息表的首张原图。
    /// 两者都不含官方 300×300 卡池徽章的五星排；只接受库街区官方 HTTPS 图片域。
    /// </summary>
    public static string ReadCleanArtwork(JsonNode? json, BannerPoolType poolType)
    {
        var content = json?["data"]?["content"];
        if (content?["modules"] is not JsonArray modules) return string.Empty;
        if (poolType == BannerPoolType.Character)
        {
            string first = string.Empty;
            foreach (var moduleNode in modules)
            {
                if (moduleNode is not JsonObject module || module["components"] is not JsonArray components) continue;
                foreach (var componentNode in components)
                {
                    if (componentNode is not JsonObject component || component["role"]?["figures"] is not JsonArray figures) continue;
                    foreach (var figureNode in figures)
                    {
                        if (figureNode is not JsonObject figure) continue;
                        var url = OfficialImage(Text(figure["url"]));
                        if (url.Length == 0) continue;
                        if (first.Length == 0) first = url;
                        if (Text(figure["name"]).Contains("基础信息", StringComparison.Ordinal)) return url;
                    }
                }
            }
            return first;
        }
        if (poolType is BannerPoolType.Weapon or BannerPoolType.WEngine)
        {
            foreach (var moduleNode in modules)
            {
                if (moduleNode is not JsonObject module || module["components"] is not JsonArray components) continue;
                foreach (var componentNode in components)
                {
                    if (componentNode is not JsonObject component) continue;
                    var html = Text(component["content"]);
                    if (html.Length == 0) continue;
                    foreach (Match match in Regex.Matches(html, "<img[^>]+src=[\"\'](?<url>https://[^\"\']+)", RegexOptions.IgnoreCase))
                    {
                        var url = OfficialImage(match.Groups["url"].Value);
                        if (url.Length > 0) return url;
                    }
                }
            }
        }
        return string.Empty;
    }

    private static string OfficialImage(string raw)
    {
        var value = InfoText.NormalizeImageUrl(raw);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return string.Empty;
        var host = uri.Host.ToLowerInvariant();
        return host == "kurobbs.com" || host.EndsWith(".kurobbs.com", StringComparison.Ordinal) ? value : string.Empty;
    }

    private static string Text(JsonNode? node)
    {
        if (node == null) return string.Empty;
        try { return node is JsonValue value && value.TryGetValue<string>(out var text) ? text ?? string.Empty : node.ToString(); }
        catch { return string.Empty; }
    }
}
