using System.Text.Json.Nodes;

namespace CheckinHub.Core.Updates;

/// <summary>
/// v3.3 起 Gitee 匿名 API 被限流时仍可读取主源：仓库 master 中由发布流程维护的静态指针，
/// 只指向 Gitee 官方 Release 的 APK 与完整性清单。指针本身不是信任根：下载仍须通过
/// 清单大小/SHA-256、版本及正式签名校验；任何外站或畸形指针都拒绝。
/// </summary>
public static partial class UpdateFeedParser
{
    public const string GiteeDirectFeedUrl = "https://gitee.com/" + GiteeRepository + "/raw/master/docs/update/latest.json";

    private static string ReadText(JsonObject obj, string key) => obj[key]?.ToString()?.Trim() ?? string.Empty;

    public static UpdateFeedOutcome ParseGiteeDirectFeed(string body, string currentVersion)
    {
        const string label = "Gitee 直连更新清单";
        var rootPage = ReleasePageUrl(UpdateFeedKind.Gitee, string.Empty);
        JsonNode? parsed;
        try { parsed = JsonNode.Parse(body); }
        catch { return new UpdateFeedOutcome { Error = label + "无法解析", ReleaseUrl = rootPage }; }
        if (parsed is not JsonObject feed)
            return new UpdateFeedOutcome { Error = label + "格式不正确", ReleaseUrl = rootPage };
        if (ReadSize(feed["schema"]) != 1)
            return new UpdateFeedOutcome { Error = label + "版本不受支持", ReleaseUrl = rootPage };

        var tag = ReadText(feed, "tag");
        var version = NormalizeVersion(ReadText(feed, "version"));
        if (tag.Length == 0 || version.Length == 0 || !version.Any(char.IsDigit)
            || !string.Equals(version, NormalizeVersion(tag), StringComparison.Ordinal))
            return new UpdateFeedOutcome { Error = label + "的版本标识不一致", ReleaseUrl = rootPage };

        var releaseUrl = ReadText(feed, "releaseUrl");
        if (releaseUrl.Length == 0 || !IsAllowedHttpsHost(UpdateFeedKind.Gitee, releaseUrl))
            releaseUrl = ReleasePageUrl(UpdateFeedKind.Gitee, tag);
        if (CompareVersions(version, currentVersion) <= 0)
            return new UpdateFeedOutcome { UpToDate = true, ReleaseUrl = releaseUrl };

        var name = ReadText(feed, "apk");
        var url = ReadText(feed, "apkUrl");
        var expectedName = "CheckinHub-" + version + ".apk";
        if (!string.Equals(name, expectedName, StringComparison.Ordinal) || !IsAllowedHttpsHost(UpdateFeedKind.Gitee, url))
            return new UpdateFeedOutcome { Error = label + "的 APK 指针无效或不是 Gitee 官方下载地址", ReleaseUrl = releaseUrl };
        var size = ReadSize(feed["size"]);
        var sha = ReadText(feed, "sha256").ToLowerInvariant();
        if (size <= 0 || sha.Length != 64 || !sha.All(Uri.IsHexDigit))
            return new UpdateFeedOutcome { Error = label + "缺少有效的 APK 大小或 SHA-256", ReleaseUrl = releaseUrl };
        var manifestUrl = ReadText(feed, "manifestUrl");
        if (!IsAllowedHttpsHost(UpdateFeedKind.Gitee, manifestUrl)
            || !(Uri.TryCreate(manifestUrl, UriKind.Absolute, out var manifestUri)
                 && manifestUri.AbsolutePath.EndsWith("/" + UpdateIntegrityParser.ManifestAssetName, StringComparison.Ordinal)))
            return new UpdateFeedOutcome { Error = label + "缺少 Gitee 官方完整性清单地址", ReleaseUrl = releaseUrl };

        var title = ReadText(feed, "title");
        if (title.Length == 0) title = "CheckinHub v" + version;
        var asset = new UpdateFeedAsset(name, url, size, sha);
        return new UpdateFeedOutcome
        {
            Update = new UpdateFeedRelease(tag, version, title, ReadText(feed, "notes"), asset, releaseUrl, UpdateFeedKind.Gitee, manifestUrl),
            ReleaseUrl = releaseUrl,
        };
    }
}
