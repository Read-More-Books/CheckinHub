using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace CheckinHub.Core.Diagnostics;

/// <summary>
/// 一次 HTTP 往返的脱敏摘要。只保留：方法、主机、路径（去掉查询串）、HTTP 状态、耗时、业务码、
/// 脱敏后的业务短消息、主列表条目数、字段名、白名单查询参数（gacha_type/pool_type/category 等）和风控相关响应头“名称”。
/// 永不包含请求 URL 查询串、请求/响应头值、Cookie、令牌、响应正文或 UID。
/// </summary>
public sealed class ApiTrace
{
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public string Method { get; init; } = string.Empty;
    public string Host { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
    public int StatusCode { get; init; }
    public long DurationMs { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public int? Items { get; init; }
    public IReadOnlyList<string> FieldNames { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, string> Query { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<string> Flags { get; init; } = Array.Empty<string>();
    public bool NetworkError { get; init; }
    public string ErrorType { get; init; } = string.Empty;

    public string Interface => (Method + " " + Host + Path).Trim();

    /// <summary>仅用于证明查询串不会进入诊断；不对外导出。</summary>
    internal static readonly string[] SafeQueryKeys = { "gacha_type", "pool_type", "category", "page", "size", "lang", "region" };

    public static ApiTrace ForResponse(
        HttpMethod method, string url, int statusCode, long durationMs,
        IReadOnlyDictionary<string, string>? responseHeaders, string? body)
    {
        ParseUrl(url, out var host, out var path, out var query);
        var flags = new List<string>();
        if (responseHeaders != null)
        {
            foreach (var pair in responseHeaders)
            {
                var lower = (pair.Key ?? string.Empty).Trim().ToLowerInvariant();
                if (lower.Length == 0) continue;
                if (lower.StartsWith("x-rpc-", StringComparison.Ordinal) || lower.StartsWith("x-ratelimit-", StringComparison.Ordinal))
                {
                    AddFlag(flags, "hdr:" + ApiTraceRedactor.SanitizeIdentifier(lower, 48));
                }
                else if (lower == "retry-after")
                {
                    var v = (pair.Value ?? string.Empty).Trim();
                    AddFlag(flags, v.Length is > 0 and <= 6 && v.All(char.IsAsciiDigit) ? "hdr:retry-after=" + v : "hdr:retry-after");
                }
                else if (lower == "set-cookie")
                {
                    AddFlag(flags, "hdr:set-cookie");
                }
                else if (lower.Contains("challenge", StringComparison.Ordinal) || lower.Contains("captcha", StringComparison.Ordinal)
                         || lower.Contains("verify", StringComparison.Ordinal) || lower.Contains("aigis", StringComparison.Ordinal)
                         || lower.Contains("risk", StringComparison.Ordinal))
                {
                    AddFlag(flags, "hdr:" + ApiTraceRedactor.SanitizeIdentifier(lower, 48));
                }
            }
        }

        var code = string.Empty;
        var message = string.Empty;
        int? items = null;
        var fields = new List<string>();
        var raw = body ?? string.Empty;
        if (raw.Trim().Length > 0)
        {
            try
            {
                var root = JsonNode.Parse(raw);
                if (root is JsonObject obj)
                {
                    ExtractShape(obj, fields, ref code, ref message, ref items);
                }
                else if (root is JsonArray topArray)
                {
                    items = topArray.Count;
                    if (topArray.Count > 0 && topArray[0] is JsonObject first)
                        AddKeys(first, "item.", fields);
                }
            }
            catch
            {
                // 非 JSON 响应只记录 HTTP 元信息，不保存正文。
            }
        }

        return new ApiTrace
        {
            At = DateTimeOffset.Now,
            Method = (method.Method ?? string.Empty).ToUpperInvariant(),
            Host = host,
            Path = path,
            StatusCode = statusCode,
            DurationMs = Math.Max(0, durationMs),
            Code = code,
            Message = message,
            Items = items,
            FieldNames = fields,
            Query = query,
            Flags = flags.Take(24).ToList(),
        };
    }

    public static ApiTrace ForNetworkError(HttpMethod method, string url, long durationMs, Exception? error)
    {
        ParseUrl(url, out var host, out var path, out var query);
        return new ApiTrace
        {
            At = DateTimeOffset.Now,
            Method = (method.Method ?? string.Empty).ToUpperInvariant(),
            Host = host,
            Path = path,
            StatusCode = 0,
            DurationMs = Math.Max(0, durationMs),
            Query = query,
            NetworkError = true,
            ErrorType = error == null ? string.Empty : error.GetType().Name,
        };
    }

    private static void ExtractShape(JsonObject obj, List<string> fields, ref string code, ref string message, ref int? items)
    {
        foreach (var key in obj.Select(kv => kv.Key).Take(48))
        {
            var clean = ApiTraceRedactor.SanitizeIdentifier(key, 40);
            if (clean.Length > 0) fields.Add(clean);
        }
        var codes = new List<string>();
        foreach (var key in new[] { "retcode", "code", "status" })
        {
            if (!obj.TryGetPropertyValue(key, out var node) || node == null) continue;
            var text = Scalar(node).Trim();
            if (text.Length is > 0 and <= 12 && Regex.IsMatch(text, @"^-?\d+$"))
                codes.Add(key + "=" + text);
        }
        code = string.Join(";", codes);
        foreach (var key in new[] { "message", "msg", "errmsg" })
        {
            if (obj.TryGetPropertyValue(key, out var node) && node is JsonValue)
            {
                message = ApiTraceRedactor.SanitizeMessage(Scalar(node), 160);
                if (message.Length > 0) break;
            }
        }
        if (obj.TryGetPropertyValue("data", out var dataNode) && dataNode != null)
        {
            JsonObject? firstItem = null;
            if (dataNode is JsonObject data)
            {
                foreach (var key in data.Select(kv => kv.Key).Take(48))
                {
                    var clean = ApiTraceRedactor.SanitizeIdentifier(key, 40);
                    if (clean.Length > 0) fields.Add("data." + clean);
                }
                foreach (var key in new[] { "list", "records", "items", "roles" })
                {
                    if (data.TryGetPropertyValue(key, out var arrNode) && arrNode is JsonArray arr)
                    {
                        items = arr.Count;
                        if (arr.Count > 0 && arr[0] is JsonObject fo) firstItem = fo;
                        break;
                    }
                }
            }
            else if (dataNode is JsonArray dataArray)
            {
                items = dataArray.Count;
                if (dataArray.Count > 0 && dataArray[0] is JsonObject fo) firstItem = fo;
            }
            if (firstItem != null) AddKeys(firstItem, "item.", fields);
        }
        // 去重并限制长度，避免异常大的响应撑爆本地诊断。
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var deduped = new List<string>();
        foreach (var f in fields)
            if (seen.Add(f))
                deduped.Add(f);
        fields.Clear();
        fields.AddRange(deduped.Take(96));
    }

    private static void AddKeys(JsonObject obj, string prefix, List<string> fields)
    {
        foreach (var key in obj.Select(kv => kv.Key).Take(48))
        {
            var clean = ApiTraceRedactor.SanitizeIdentifier(key, 40);
            if (clean.Length > 0) fields.Add(prefix + clean);
        }
    }

    private static void AddFlag(List<string> flags, string flag)
    {
        if (flag.Length > 0 && !flags.Contains(flag, StringComparer.Ordinal)) flags.Add(flag);
    }

    private static string Scalar(JsonNode? node)
    {
        if (node is not JsonValue value) return string.Empty;
        if (value.TryGetValue<string>(out var s)) return s ?? string.Empty;
        if (value.TryGetValue<bool>(out var b)) return b ? "true" : "false";
        if (value.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Abs(d - Math.Round(d)) < 1e-9) return ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture);
        if (value.TryGetValue<decimal>(out var m)) return m.ToString(CultureInfo.InvariantCulture);
        return string.Empty;
    }

    private static void ParseUrl(string url, out string host, out string path, out Dictionary<string, string> query)
    {
        host = string.Empty;
        path = string.Empty;
        query = new Dictionary<string, string>(StringComparer.Ordinal);
        try
        {
            if (!Uri.TryCreate(url ?? string.Empty, UriKind.Absolute, out var uri)) return;
            host = ApiTraceRedactor.SanitizeIdentifier(uri.Host.ToLowerInvariant(), 80);
            path = ApiTraceRedactor.SanitizePath(uri.AbsolutePath);
            var rawQuery = uri.Query.StartsWith("?", StringComparison.Ordinal) ? uri.Query[1..] : uri.Query;
            foreach (var part in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var idx = part.IndexOf('=');
                var key = idx >= 0 ? part[..idx] : part;
                var val = idx >= 0 ? part[(idx + 1)..] : string.Empty;
                try { key = Uri.UnescapeDataString(key.Replace("+", " ")); } catch { /* keep raw */ }
                try { val = Uri.UnescapeDataString(val.Replace("+", " ")); } catch { /* keep raw */ }
                key = key.Trim();
                if (!SafeQueryKeys.Contains(key, StringComparer.OrdinalIgnoreCase)) continue;
                var clean = Regex.IsMatch(val, @"^[A-Za-z0-9_.\-]{1,48}$") ? val : "***";
                query[key.ToLowerInvariant()] = clean;
            }
        }
        catch
        {
            // 无法解析的 URL 不导出任何内容
        }
    }
}

/// <summary>诊断脱敏规则：宁可否掉，也不保留可能指向账号的片段。</summary>
public static class ApiTraceRedactor
{
    private static readonly Regex SensitivePair = new(@"(?i)\b(authkey|auth_key|token|access_token|refresh_token|cred|cred_token|cookie|stoken|session|ticket|uid|role_id|player_id|phone|mobile|email|account|deviceid|device_id|openid)\b(\s*[=:：]\s*)[^\s,;&]+", RegexOptions.Compiled);
    private static readonly Regex LabeledSensitive = new(@"(?i)\b(uid|phone|mobile|email|account|token|cookie|authkey|session|ticket|stoken|openid|deviceid|device_id)\b\s*[:：=]?\s*[^\s,;&]+", RegexOptions.Compiled);
    private static readonly Regex Email = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);
    private static readonly Regex LongToken = new(@"[A-Za-z0-9_\-]{20,}", RegexOptions.Compiled);
    private static readonly Regex LongDigits = new(@"\d{6,}", RegexOptions.Compiled);
    private static readonly Regex Control = new(@"[\u0000-\u001F\u007F]", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    public static string SanitizeMessage(string? raw, int maxLength = 160)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var text = raw.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        text = Control.Replace(text, " ");
        // 整个键值对一起抹掉，连键名也不保留（避免出现 authkey=*** 这类残留）。
        text = SensitivePair.Replace(text, "***");
        // 「uid 100000001」「phone 13800138000」这类无等号的敏感标签也整段抹掉。
        text = LabeledSensitive.Replace(text, "***");
        text = Email.Replace(text, "***");
        text = LongToken.Replace(text, "***");
        text = LongDigits.Replace(text, "***");
        text = Spaces.Replace(text, " ").Trim();
        return text.Length <= maxLength ? text : text[..maxLength];
    }

    /// <summary>字段名/响应头名/主机名等标识符：只允许 ASCII 字母数字与 _ - . 。</summary>
    public static string SanitizeIdentifier(string? raw, int maxLength = 48)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.Length == 0) return string.Empty;
        var sb = new StringBuilder(Math.Min(s.Length, maxLength));
        foreach (var ch in s)
        {
            if (sb.Length >= maxLength) break;
            sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.' ? ch : '_');
        }
        return sb.ToString();
    }

    /// <summary>官方展示名（卡池名/物品名）用于诊断：保留中文，去掉控制字符与长数字串。</summary>
    public static string SanitizeDisplay(string? raw, int maxLength = 40)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.Length == 0) return string.Empty;
        s = Control.Replace(s, " ");
        s = LongDigits.Replace(s, "***");
        s = Spaces.Replace(s, " ").Trim();
        return s.Length <= maxLength ? s : s[..maxLength];
    }

    public static string SanitizePath(string? absolutePath)
    {
        var p = (absolutePath ?? string.Empty).Trim();
        if (p.Length == 0) return string.Empty;
        var segments = p.Split('/');
        for (var i = 0; i < segments.Length; i++)
        {
            var seg = segments[i];
            if (seg.Length >= 20 && Regex.IsMatch(seg, @"^[A-Za-z0-9_\-]+$"))
                segments[i] = "***";
            else if (seg.Length > 80)
                segments[i] = seg[..80];
        }
        var joined = string.Join("/", segments);
        return joined.Length <= 160 ? joined : joined[..160];
    }
}
