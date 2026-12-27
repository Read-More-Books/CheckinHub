using System.Text.RegularExpressions;
using CheckinHub.Core.Models;

namespace CheckinHub.Core.Services;

public sealed class GachaLinkInfo
{
    public string GameKey { get; set; } = string.Empty;

    public string AuthKind { get; set; } = "mihoyo";

    public string AuthKey { get; set; } = string.Empty;

    /// <summary>米游社：已规范化的 query 参数（key → URL 编码后的 value，不含分页参数）。</summary>
    public List<KeyValuePair<string, string>> Query { get; set; } = new();

    public string Region { get; set; } = string.Empty;

    public string Lang { get; set; } = "zh-cn";

    public bool Overseas { get; set; }

    // 鸣潮
    public string RecordId { get; set; } = string.Empty;

    public string PlayerId { get; set; } = string.Empty;

    public string ServerId { get; set; } = string.Empty;

    /// <summary>鸣潮当前官方记录页查询要求的 resources_id（官方前端作为 cardPoolId 发送）。只在内存中使用。</summary>
    public string ResourcesId { get; set; } = string.Empty;
}

public static class GachaShareLink
{
    private const string WuwaDefaultServer = "76402e5b20be2c39f095a152090afddc";

    private static readonly Regex WuwaRecordId = new(@"record_?[Ii]d[=:""\s]+([a-zA-Z0-9_-]{16,256})", RegexOptions.Compiled);
    private static readonly Regex WuwaPlayerId = new(@"player_?[Ii]d[=:""\s]+(\d{5,20})", RegexOptions.Compiled);
    private static readonly Regex WuwaServerId = new(@"(?:svr|server)_?[Ii]d[=:""\s]+([a-fA-F0-9]{32})", RegexOptions.Compiled);
    private static readonly Regex WuwaResourcesId = new(@"resources_?[Ii]d[=:""\s]+([a-zA-Z0-9_-]{8,128})", RegexOptions.Compiled);
    private static readonly Regex UrlRegex = new(@"https?://[^\s""'<>]+", RegexOptions.Compiled);

    public static bool TryParse(string? gameKey, string? input, out GachaLinkInfo info, out string error)
    {
        info = new GachaLinkInfo();
        error = string.Empty;
        var rule = GachaGameCatalog.Get(gameKey ?? string.Empty);
        if (rule == null)
        {
            error = "不支持的游戏";
            return false;
        }

        // 从网页/部分云页面复制时可能得到 HTML 转义后的 &amp;；只在解析时还原分隔符，不改凭据本身。
        var text = (input ?? string.Empty).Trim().Replace("&amp;", "&", StringComparison.OrdinalIgnoreCase);
        if (text.Length == 0)
        {
            error = rule.AuthKind == "wuwa"
                ? "请粘贴鸣潮唤取记录分享链接（含 record_id / player_id）"
                : "请粘贴抽卡记录分享链接（含 authkey）";
            return false;
        }

        var urlMatch = UrlRegex.Match(text);
        var source = urlMatch.Success ? urlMatch.Value : text;

        if (rule.AuthKind == "wuwa")
            return TryParseWuwa(rule, source, text, out info, out error);
        return TryParseMiHoYo(rule, source, text, out info, out error);
    }

    private static bool TryParseWuwa(
        GachaGameRule rule, string source, string wholeText, out GachaLinkInfo info, out string error)
    {
        info = new GachaLinkInfo { GameKey = rule.GameKey, AuthKind = "wuwa", Lang = "zh-Hans" };
        error = string.Empty;
        var recordMatch = WuwaRecordId.Match(wholeText);
        var playerMatch = WuwaPlayerId.Match(wholeText);
        if (!recordMatch.Success || !playerMatch.Success)
        {
            error = "未识别到 record_id / player_id，请粘贴完整的鸣潮唤取记录链接";
            return false;
        }

        var serverMatch = WuwaServerId.Match(wholeText);
        var resourcesMatch = WuwaResourcesId.Match(wholeText);
        info.RecordId = recordMatch.Groups[1].Value;
        info.PlayerId = playerMatch.Groups[1].Value;
        info.ServerId = serverMatch.Success ? serverMatch.Groups[1].Value : WuwaDefaultServer;
        info.ResourcesId = resourcesMatch.Success ? resourcesMatch.Groups[1].Value : WuwaCloudDefaults.Current.OfficialCardPoolResourceId;
        info.Overseas = wholeText.Contains("aki-game.net", StringComparison.OrdinalIgnoreCase)
                        || wholeText.Contains("oversea", StringComparison.OrdinalIgnoreCase);
        return true;
    }

    private static bool TryParseMiHoYo(
        GachaGameRule rule, string source, string wholeText, out GachaLinkInfo info, out string error)
    {
        info = new GachaLinkInfo { GameKey = rule.GameKey, AuthKind = "mihoyo" };
        error = string.Empty;
        if (rule.AuthKind != "mihoyo")
        {
            error = "该游戏不支持米游社 authkey 链接";
            return false;
        }

        var query = ExtractQuery(source);
        if (query.Length == 0)
        {
            error = "未识别到 authkey，请粘贴包含 authkey 的完整分享链接";
            return false;
        }

        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var idx = part.IndexOf('=');
            var rawKey = idx >= 0 ? part[..idx] : part;
            var rawValue = idx >= 0 ? part[(idx + 1)..] : string.Empty;
            var key = Uri.UnescapeDataString(rawKey).Trim();
            if (key.Length == 0)
                continue;
            if (key is "page" or "size" or "gacha_type" or "end_id")
                continue;
            // authkey 是 base64 形态，literal '+' 属于凭据本身；把它当表单空格会破坏星铁长授权。
            // 百分号编码的 %2B 和未编码的 '+' 都在解码后保留为 '+'，发送时统一重新编码。
            var decoded = Uri.UnescapeDataString(rawValue);
            pairs[key] = decoded;
        }

        if (!pairs.TryGetValue("authkey", out var authKey) || string.IsNullOrWhiteSpace(authKey))
        {
            error = "未识别到 authkey，请粘贴包含 authkey 的完整分享链接";
            return false;
        }

        var biz = pairs.TryGetValue("game_biz", out var bizValue) ? bizValue : string.Empty;
        var mapped = GachaGameCatalog.GameKeyFromBiz(biz);
        if (mapped != null && !string.IsNullOrEmpty(rule.GameKey) && mapped != rule.GameKey)
        {
            var other = GachaGameCatalog.Get(mapped)?.DisplayName ?? mapped;
            error = $"该链接属于{other}，请先切换到对应游戏后再导入";
            return false;
        }
        if (mapped != null)
            info.GameKey = mapped;

        if (!pairs.ContainsKey("authkey_ver")) pairs["authkey_ver"] = "1";
        if (!pairs.ContainsKey("sign_type")) pairs["sign_type"] = "2";
        if (!pairs.ContainsKey("auth_appid")) pairs["auth_appid"] = "webview_gacha";
        if (!pairs.ContainsKey("lang")) pairs["lang"] = "zh-cn";
        if (!pairs.ContainsKey("game_biz"))
        {
            pairs["game_biz"] = info.GameKey switch
            {
                "genshin" => "hk4e_cn",
                "hsr" => "hkrpg_cn",
                "zzz" => "nap_cn",
                _ => "hk4e_cn",
            };
        }
        if (!pairs.ContainsKey("region"))
        {
            pairs["region"] = info.GameKey == "genshin" ? "cn_gf01" : "prod_gf_cn";
        }

        info.AuthKey = authKey;
        info.Region = pairs["region"];
        info.Lang = pairs["lang"];
        info.Overseas = wholeText.Contains("hoyoverse.com", StringComparison.OrdinalIgnoreCase)
                        || wholeText.Contains("webstatic-sea", StringComparison.OrdinalIgnoreCase)
                        || wholeText.Contains("hk4e-api-os", StringComparison.OrdinalIgnoreCase)
                        || wholeText.Contains("api-os-takumi", StringComparison.OrdinalIgnoreCase);
        info.Query = pairs
            .Where(kv => !string.IsNullOrEmpty(kv.Value))
            .Select(kv => new KeyValuePair<string, string>(kv.Key, Uri.EscapeDataString(kv.Value)))
            .ToList();
        return true;
    }

    private static string ExtractQuery(string source)
    {
        var hash = source.IndexOf('#');
        var beforeHash = hash >= 0 ? source[..hash] : source;
        var q = beforeHash.IndexOf('?');
        if (q >= 0)
            return beforeHash[(q + 1)..];
        if (hash >= 0)
        {
            var afterHash = source[(hash + 1)..];
            var hq = afterHash.IndexOf('?');
            if (hq >= 0)
                return afterHash[(hq + 1)..];
        }
        return source.Contains('=') ? source : string.Empty;
    }
}
