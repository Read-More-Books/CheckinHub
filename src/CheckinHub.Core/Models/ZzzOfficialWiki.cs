using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CheckinHub.Core.Models;

/// <summary>米游社绝区零官方图鉴与官方调频公告的纯解析；只读官方字段，不按标题猜名。</summary>
public static class ZzzOfficialWiki
{
    /// <summary>
    /// gacha_pool.pool[].ext（JSON 字符串）里官方频段等级 level：s → 五星、a → 四星；
    /// 缺失/未知返回 0，不按名称推断。仅用于名单分组，概率机制仍以官方规则为准。
    /// </summary>
    public static int ReadPoolRarity(string ext)
    {
        try
        {
            var raw = (ext ?? string.Empty).Trim();
            if (raw.Length == 0) return 0;
            var level = (System.Text.Json.Nodes.JsonNode.Parse(raw)?["level"]?.ToString() ?? string.Empty).Trim().ToLowerInvariant();
            return level switch { "s" => 5, "a" => 4, _ => 0 };
        }
        catch { return 0; }
    }

    /// <summary>官方图鉴 entry_page 的代理人/音擎条目名在 data.page.name。</summary>
    public static string ReadEntryName(JsonNode? response)
    {
        try
        {
            return response?["data"]?["page"]?["name"] is JsonValue value && value.TryGetValue<string>(out var name)
                ? (name ?? string.Empty).Trim() : string.Empty;
        }
        catch { return string.Empty; }
    }

    /// <summary>
    /// 解析官方《版本限时频段》公告：每个「池标题」调频活动后紧接“限定S级代理人/音擎[正式名(属性)]”。
    /// 公告是名称的展示口径：例如 3.4 音擎公告写「星韵流彩」，而官方图鉴词条写「星韵流转」。
    /// 公告改名或新增池时自动跟随；提取不到返回空，绝不根据标题字词补名。
    /// </summary>
    public static Dictionary<string, string> ReadAnnouncementNames(JsonNode? response)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (response?["data"]?["post"]?["post"]?["content"] is not JsonValue contentValue
                || !contentValue.TryGetValue<string>(out var html) || string.IsNullOrWhiteSpace(html)) return result;
            var text = Regex.Replace(System.Net.WebUtility.HtmlDecode(html), "<[^>]+>", string.Empty);
            var matches = Regex.Matches(text, @"「(?<title>[^」\r\n]{1,48})」调频活动[\s\S]{0,260}?限定S级(?:代理人|音擎)\s*[\[【](?<name>[^\(（\[【\]】\)）]{1,40})[\(（]");
            foreach (Match match in matches)
            {
                var title = match.Groups["title"].Value.Trim();
                var name = match.Groups["name"].Value.Trim();
                if (title.Length > 0 && name.Length > 0) result[title] = name;
            }
        }
        catch { /* 公告格式变化只影响补充名，已有官方图鉴/标题仍保留 */ }
        return result;
    }
}
