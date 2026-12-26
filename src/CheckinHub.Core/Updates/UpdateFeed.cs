using System.Text.Json.Nodes;

namespace CheckinHub.Core.Updates;

/// <summary>更新发布源。Gitee 是国内直连主源，GitHub 仅作为备用源。</summary>
public enum UpdateFeedKind
{
    Gitee,
    GitHub,
}

public sealed record UpdateFeedAsset(string Name, string DownloadUrl, long Size, string Sha256 = "");

public sealed record UpdateFeedRelease(
    string Tag,
    string Version,
    string Title,
    string Notes,
    UpdateFeedAsset? Apk,
    string ReleaseUrl,
    UpdateFeedKind Source,
    string IntegrityUrl = "");

/// <summary>单个发布源的解析结果。UpToDate / Update / Error 三者只成立一种。</summary>
public sealed class UpdateFeedOutcome
{
    public UpdateFeedRelease? Update { get; init; }
    public bool UpToDate { get; init; }
    public string Error { get; init; } = string.Empty;
    public string ReleaseUrl { get; init; } = string.Empty;
}

/// <summary>
/// v1.1 更新通道的纯解析与比较逻辑：不联网、不依赖 Android，直接接受 Gitee 和 GitHub 的真实 Releases JSON。
/// Gitee 的 assets 只有 name / browser_download_url（没有 size）；缺失大小记为 0，不伪造。
/// </summary>
public static partial class UpdateFeedParser
{
    public const string GiteeRepository = "whyatt/checkin-hub";
    public const string GitHubRepository = "Read-More-Books/CheckinHub";
    public const string GiteeHost = "gitee.com";
    public const string GiteeLatestReleaseApi = "https://gitee.com/api/v5/repos/" + GiteeRepository + "/releases/latest";

    public static string NormalizeVersion(string tag)
    {
        var value = (tag ?? string.Empty).Trim();
        if (value.StartsWith("v", StringComparison.OrdinalIgnoreCase))
            value = value[1..];
        var dash = value.IndexOf('-');
        if (dash > 0)
            value = value[..dash];
        return value;
    }

    public static int CompareVersions(string left, string right)
    {
        var a = ParseParts(NormalizeVersion(left));
        var b = ParseParts(NormalizeVersion(right));
        var count = Math.Max(a.Length, b.Length);
        for (var i = 0; i < count; i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y)
                return x < y ? -1 : 1;
        }
        return 0;
    }

    private static int[] ParseParts(string version)
    {
        var parts = version.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            var digits = new string(parts[i].TakeWhile(char.IsDigit).ToArray());
            result[i] = int.TryParse(digits, out var value) ? value : 0;
        }
        return result;
    }

    public static string ReleasePageUrl(UpdateFeedKind source, string tag)
    {
        var trimmed = (tag ?? string.Empty).Trim();
        if (source == UpdateFeedKind.Gitee)
        {
            var root = "https://gitee.com/" + GiteeRepository + "/releases";
            return trimmed.Length == 0 ? root : root + "/tag/" + Uri.EscapeDataString(trimmed);
        }
        var githubRoot = "https://github.com/" + GitHubRepository + "/releases";
        return trimmed.Length == 0 ? githubRoot : githubRoot + "/tag/" + Uri.EscapeDataString(trimmed);
    }

    public static string SourceLabel(UpdateFeedKind source)
        => source == UpdateFeedKind.Gitee ? "Gitee" : "GitHub";

    public static UpdateFeedOutcome Parse(string body, string currentVersion, UpdateFeedKind source)
    {
        var label = SourceLabel(source);
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch
        {
            return new UpdateFeedOutcome { Error = label + " 返回的发行版信息无法解析", ReleaseUrl = ReleasePageUrl(source, string.Empty) };
        }

        if (root is not JsonObject release)
            return new UpdateFeedOutcome { Error = label + " 返回的发行版信息格式不正确", ReleaseUrl = ReleasePageUrl(source, string.Empty) };

        if (ReadBool(release["draft"]) || ReadBool(release["prerelease"]))
        {
            return new UpdateFeedOutcome
            {
                Error = label + " 最新发行版仍是草稿或预发行版，暂不作为正式更新推送",
                ReleaseUrl = ReleasePageUrl(source, string.Empty),
            };
        }

        var tag = release["tag_name"]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tag))
        {
            return new UpdateFeedOutcome
            {
                Error = label + " 暂无正式发行版",
                ReleaseUrl = ReleasePageUrl(source, string.Empty),
            };
        }

        tag = tag.Trim();
        var version = NormalizeVersion(tag);
        var releaseUrl = release["html_url"]?.ToString();
        if (string.IsNullOrWhiteSpace(releaseUrl) || !IsAllowedHttpsHost(source, releaseUrl!))
            releaseUrl = ReleasePageUrl(source, tag);

        if (version.Length == 0 || !version.Any(char.IsDigit))
        {
            return new UpdateFeedOutcome
            {
                Error = label + " 发行版标签无法识别版本号：" + tag,
                ReleaseUrl = ReleasePageUrl(source, tag),
            };
        }

        if (CompareVersions(version, currentVersion) <= 0)
            return new UpdateFeedOutcome { UpToDate = true, ReleaseUrl = ReleasePageUrl(source, tag) };

        var apk = FindApk(release, source);
        var title = release["name"]?.ToString();
        if (string.IsNullOrWhiteSpace(title))
            title = "v" + version;
        if (apk == null)
        {
            return new UpdateFeedOutcome
            {
                Error = $"新版本 v{version} 的 {label} 发行版尚未上传 APK 安装包，暂时无法下载更新",
                ReleaseUrl = releaseUrl!,
            };
        }

        return new UpdateFeedOutcome
        {
            Update = new UpdateFeedRelease(tag, version, title!, release["body"]?.ToString() ?? string.Empty, apk, releaseUrl!, source, FindIntegrityManifest(release, source)),
            ReleaseUrl = releaseUrl!,
        };
    }

    private static bool ReadBool(JsonNode? node)
    {
        if (node is not JsonValue value) return false;
        try { return value.TryGetValue<bool>(out var result) && result; }
        catch { return false; }
    }

    private static long ReadSize(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        try
        {
            if (value.TryGetValue<long>(out var l)) return l;
            if (value.TryGetValue<int>(out var i)) return i;
            if (value.TryGetValue<double>(out var d) && !double.IsNaN(d) && d > 0) return (long)d;
        }
        catch { }
        return 0;
    }

    private static bool IsAllowedHttpsHost(UpdateFeedKind source, string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            return false;
        var host = uri.Host.ToLowerInvariant();
        if (source == UpdateFeedKind.Gitee)
            return host == GiteeHost || host.EndsWith(".gitee.com", StringComparison.Ordinal);
        return host == "github.com" || host.EndsWith(".github.com", StringComparison.Ordinal)
               || host == "githubusercontent.com" || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    private static string ReadSha256Digest(JsonNode? node)
    {
        var raw = (node?.ToString() ?? string.Empty).Trim();
        const string prefix = "sha256:";
        if (!raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        var hash = raw[prefix.Length..].ToLowerInvariant();
        return hash.Length == 64 && hash.All(Uri.IsHexDigit) ? hash : string.Empty;
    }

    /// <summary>只接受本次发行版官方附件中的固定名称完整性清单；找不到时返回空串，由下载端拒绝未校验更新。</summary>
    private static string FindIntegrityManifest(JsonObject release, UpdateFeedKind source)
    {
        if (release["assets"] is not JsonArray assets)
            return string.Empty;
        foreach (var node in assets.OfType<JsonObject>())
        {
            var name = node["name"]?.ToString() ?? string.Empty;
            var url = node["browser_download_url"]?.ToString() ?? string.Empty;
            if (string.Equals(name, UpdateIntegrityParser.ManifestAssetName, StringComparison.OrdinalIgnoreCase)
                && IsAllowedHttpsHost(source, url))
                return url;
        }
        return string.Empty;
    }

    private static UpdateFeedAsset? FindApk(JsonObject release, UpdateFeedKind source)
    {
        if (release["assets"] is not JsonArray assets)
            return null;
        var apks = new List<UpdateFeedAsset>();
        foreach (var node in assets.OfType<JsonObject>())
        {
            var name = node["name"]?.ToString() ?? string.Empty;
            var url = node["browser_download_url"]?.ToString() ?? string.Empty;
            if (!name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) || !IsAllowedHttpsHost(source, url))
                continue;
            apks.Add(new UpdateFeedAsset(name, url, ReadSize(node["size"]), ReadSha256Digest(node["digest"])));
        }
        if (apks.Count == 0)
            return null;
        return apks.FirstOrDefault(a => a.Name.Contains("android", StringComparison.OrdinalIgnoreCase))
               ?? apks.FirstOrDefault(a => a.Name.Contains("universal", StringComparison.OrdinalIgnoreCase))
               ?? apks[0];
    }
}
