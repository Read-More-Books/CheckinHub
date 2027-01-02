using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Android.App;
using Android.Content.PM;
using Android.OS;
using CheckinHub.Core.Updates;

namespace CheckinHub.Android.Platform;

public sealed record UpdateAsset(string Name, string DownloadUrl, long Size, string Sha256 = "");

public sealed record UpdateInfo(string Tag, string Version, string Title, string Notes, UpdateAsset? Apk, string ReleaseUrl = "", UpdateFeedKind Source = UpdateFeedKind.Gitee, string IntegrityUrl = "");

public sealed record UpdateDownloadProgress(int Percent, long Received, long Total, string Notice = "");

public sealed class UpdateCheckResult
{
    public UpdateInfo? Update { get; init; }

    public bool UpToDate { get; init; }

    public string Error { get; init; } = string.Empty;

    public string ReleaseUrl { get; init; } = string.Empty;

    /// <summary>是否被 GitHub API 限流（HTTP 403 限流 / 429），而非本地节流。</summary>
    public bool IsRateLimited { get; init; }

    /// <summary>GitHub 建议还需等待的秒数（来自 Retry-After / X-RateLimit-Reset）。</summary>
    public int RetryAfterSeconds { get; init; }
}

    /// <summary>v1.1 起优先从 Gitee 检查并下载更新；v3.3 起匿名 API 受限时先读 Gitee 仓库内的直连发布清单，最后才回退 GitHub。安装前仍强制校对包名、版本和正式签名。</summary>
public static class AutoUpdater
{
    public const string Repository = "Read-More-Books/CheckinHub";
    public const string ApiHost = "api.github.com";
    public const string GiteeHost = UpdateFeedParser.GiteeHost;
    private const string GiteeLatestReleaseApi = UpdateFeedParser.GiteeLatestReleaseApi;
    private const string LatestReleaseApi = "https://" + ApiHost + "/repos/" + Repository + "/releases/latest";
    private const string ReleasesApi = "https://" + ApiHost + "/repos/" + Repository + "/releases?per_page=10";
    private static readonly string ReleasesPage = $"https://github.com/{Repository}/releases";
    private static readonly string GiteeReleasesPage = $"https://gitee.com/{UpdateFeedParser.GiteeRepository}/releases";

    private static readonly HttpClient Http = CreateClient();
    private static readonly HttpClient DownloadHttp = CreateDownloadClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        })
        {
            Timeout = TimeSpan.FromMinutes(5),
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "CheckinHub-Android");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
        return client;
    }

    private static HttpClient CreateDownloadClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(15),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            AllowAutoRedirect = true,
        })
        {
            // 总时长不再由 HttpClient 一刀切：几十 MB 的安装包在慢速但持续有数据的网络上也能下完。
            // 连接、读取与重试由 ResumableDownloader 按每次活动分别计时；用户取消才是全局取消。
            Timeout = Timeout.InfiniteTimeSpan,
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "CheckinHub-Android");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "*/*");
        return client;
    }

    public static string NormalizeVersion(string tag) => UpdateFeedParser.NormalizeVersion(tag);

    public static int CompareVersions(string left, string right) => UpdateFeedParser.CompareVersions(left, right);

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

    /// <summary>先查 Gitee；只有主源失败、无正式发行版或缺 APK 时才请求 GitHub 备用源。</summary>
    public static async Task<UpdateCheckResult> CheckAsync(string currentVersion, CancellationToken cancellationToken)
    {
        var primary = await CheckGiteeAsync(currentVersion, cancellationToken).ConfigureAwait(false);
        if (primary.Update != null || primary.UpToDate)
            return primary;
        // Gitee 的匿名 API 会按出口限流，但官方仓库 raw 与 Release 下载通常仍可用。
        // 先读同一主源内的受控发布指针，避免直接落到在部分网络不可达的 GitHub。
        var direct = await CheckGiteeDirectFeedAsync(currentVersion, cancellationToken).ConfigureAwait(false);
        if (direct.Update != null || direct.UpToDate)
            return direct;
        var fallback = await CheckGitHubAsync(currentVersion, cancellationToken).ConfigureAwait(false);
        if (fallback.Update != null || fallback.UpToDate)
            return fallback;
        return new UpdateCheckResult
        {
            Error = primary.Error + "；" + direct.Error + "；GitHub 备用源也失败：" + fallback.Error
                    + "。网络原因与平台限流是两件事：若是 GitHub 连接中断，可点下方用浏览器打开 Gitee 发行页手动下载。",
            ReleaseUrl = primary.ReleaseUrl,
            IsRateLimited = fallback.IsRateLimited,
            RetryAfterSeconds = fallback.RetryAfterSeconds,
        };
    }

    private static async Task<UpdateCheckResult> CheckGiteeDirectFeedAsync(string currentVersion, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var response = await Http.GetAsync(UpdateFeedParser.GiteeDirectFeedUrl, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult
                {
                    Error = $"读取 Gitee 直连更新清单失败（HTTP {(int)response.StatusCode}）",
                    ReleaseUrl = GiteeReleasesPage,
                };
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            return MapFeedOutcome(UpdateFeedParser.ParseGiteeDirectFeed(body, currentVersion));
        }
        catch (System.OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult { Error = $"读取 Gitee 直连更新清单超时（15 秒）", ReleaseUrl = GiteeReleasesPage };
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult { Error = $"连不上 Gitee 直连更新清单（{GiteeHost}）", ReleaseUrl = GiteeReleasesPage };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult { Error = "读取 Gitee 直连更新清单失败：" + ex.Message, ReleaseUrl = GiteeReleasesPage };
        }
    }

    private static async Task<UpdateCheckResult> CheckGiteeAsync(string currentVersion, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            using var response = await Http.GetAsync(GiteeLatestReleaseApi, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return await BuildGiteeHttpFailureAsync(response, timeout.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            var parsed = UpdateFeedParser.Parse(body, currentVersion, UpdateFeedKind.Gitee);
            return MapFeedOutcome(parsed);
        }
        catch (System.OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 Gitee（{GiteeHost}）：请求超时（15 秒），正在尝试备用源",
                ReleaseUrl = GiteeReleasesPage,
            };
        }
        catch (HttpRequestException)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 Gitee（{GiteeHost}），请检查网络后重试",
                ReleaseUrl = GiteeReleasesPage,
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult { Error = "检查 Gitee 更新失败：" + ex.Message, ReleaseUrl = GiteeReleasesPage };
        }
    }

    private static UpdateCheckResult MapFeedOutcome(UpdateFeedOutcome parsed)
    {
        if (parsed.Update is { } update)
        {
            return new UpdateCheckResult
            {
                Update = new UpdateInfo(
                    update.Tag,
                    update.Version,
                    update.Title,
                    update.Notes,
                    update.Apk == null ? null : new UpdateAsset(update.Apk.Name, update.Apk.DownloadUrl, update.Apk.Size, update.Apk.Sha256),
                    update.ReleaseUrl,
                    update.Source,
                    update.IntegrityUrl),
                ReleaseUrl = update.ReleaseUrl,
            };
        }
        return new UpdateCheckResult
        {
            UpToDate = parsed.UpToDate,
            Error = parsed.Error,
            ReleaseUrl = parsed.ReleaseUrl,
        };
    }

    private static async Task<UpdateCheckResult> BuildGiteeHttpFailureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var code = (int)response.StatusCode;
        var apiMessage = string.Empty;
        try
        {
            apiMessage = ExtractApiMessage(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        }
        catch
        {
            // 读取错误正文失败不影响状态码分类。
        }
        var rateLimited = code == 429 || IsRateLimitMessage(apiMessage);
        var wait = rateLimited ? ComputeRateLimitWaitSeconds(response) : 0;
        response.Dispose();
        if (rateLimited)
        {
            return new UpdateCheckResult
            {
                IsRateLimited = true,
                RetryAfterSeconds = wait,
                ReleaseUrl = GiteeReleasesPage,
                Error = $"Gitee 接口请求过于频繁（HTTP {code}），请等待后再试",
            };
        }
        var detail = string.IsNullOrWhiteSpace(apiMessage) ? string.Empty : $"：{apiMessage}";
        if (code == 404)
            return new UpdateCheckResult { Error = $"Gitee 仓库（{UpdateFeedParser.GiteeRepository}）暂无公开的正式发行版", ReleaseUrl = GiteeReleasesPage };
        if (code == 403)
            return new UpdateCheckResult { Error = $"Gitee 暂时拒绝检查更新请求（HTTP 403）{detail}", ReleaseUrl = GiteeReleasesPage };
        if (code >= 500)
            return new UpdateCheckResult { Error = $"Gitee 服务暂时不可用（HTTP {code}）{detail}", ReleaseUrl = GiteeReleasesPage };
        return new UpdateCheckResult { Error = $"检查 Gitee 更新失败：HTTP {code}{detail}", ReleaseUrl = GiteeReleasesPage };
    }

    private static async Task<UpdateCheckResult> CheckGitHubAsync(string currentVersion, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            var response = await Http.GetAsync(LatestReleaseApi, timeout.Token).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                // 仓库还没有正式 Release 时，尝试读取历史发布列表（可能全部为草稿/预发布）。
                response.Dispose();
                return await CheckListAsync(currentVersion, timeout.Token).ConfigureAwait(false);
            }

            if (!response.IsSuccessStatusCode)
                return await BuildHttpFailureAsync(response, "检查更新", timeout.Token).ConfigureAwait(false);

            var body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            response.Dispose();
            return ParseRelease(body, currentVersion);
        }
        catch (System.OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 GitHub（{ApiHost}）：请求超时（15 秒），请检查网络后重试",
                ReleaseUrl = ReleasesPage,
            };
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 GitHub 备用源（{ApiHost}:443）：{ex.Message}。这是备用线路连接失败，不代表 Gitee 上的版本有误",
                ReleaseUrl = ReleasesPage,
            };
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult { Error = "检查更新失败：" + ex.Message, ReleaseUrl = ReleasesPage };
        }
    }

    private static async Task<UpdateCheckResult> CheckListAsync(string currentVersion, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await Http.GetAsync(ReleasesApi, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
                return new UpdateCheckResult { Error = "仓库暂无发布版本" };
            if (!response.IsSuccessStatusCode)
                return await BuildHttpFailureAsync(response, "检查更新", cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (JsonNode.Parse(body) is not JsonArray releases || releases.Count == 0)
                return new UpdateCheckResult { Error = "仓库暂无发布版本" };

            JsonObject? best = null;
            string? bestVersion = null;
            foreach (var node in releases.OfType<JsonObject>())
            {
                if (node["draft"]?.GetValue<bool>() == true)
                    continue;
                var tag = node["tag_name"]?.ToString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(tag))
                    continue;
                var version = NormalizeVersion(tag);
                if (bestVersion == null || CompareVersions(version, bestVersion) > 0)
                {
                    best = node;
                    bestVersion = version;
                }
            }

            if (best == null)
                return new UpdateCheckResult { Error = "仓库暂无发布版本" };
            if (CompareVersions(bestVersion!, currentVersion) <= 0)
                return new UpdateCheckResult { UpToDate = true };
            var apk = FindApk(best);
            var tagName = best["tag_name"]?.ToString() ?? string.Empty;
            var htmlUrl = best["html_url"]?.ToString() ?? ReleasePageUrl(tagName);
            if (apk == null)
                return new UpdateCheckResult { Error = MissingApkMessage(bestVersion!), ReleaseUrl = htmlUrl };
            return new UpdateCheckResult
            {
                Update = new UpdateInfo(
                    tagName,
                    bestVersion!,
                    best["name"]?.ToString() ?? $"v{bestVersion}",
                    best["body"]?.ToString() ?? string.Empty,
                    apk,
                    htmlUrl),
            };
        }
        catch (System.OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 GitHub（{ApiHost}）：请求超时（15 秒），请检查网络后重试",
                ReleaseUrl = ReleasesPage,
            };
        }
        catch (HttpRequestException ex)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 GitHub 备用源（{ApiHost}:443）：{ex.Message}。这是备用线路连接失败，不代表 Gitee 上的版本有误",
                ReleaseUrl = ReleasesPage,
            };
        }
    }

    private static async Task<UpdateCheckResult> BuildHttpFailureAsync(
        HttpResponseMessage response, string action, CancellationToken cancellationToken)
    {
        var code = (int)response.StatusCode;
        var apiMessage = string.Empty;
        try
        {
            var bodyText = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            apiMessage = ExtractApiMessage(bodyText);
        }
        catch
        {
            // 读取错误体失败不影响状态码分类
        }

        var rateLimited = response.StatusCode == System.Net.HttpStatusCode.TooManyRequests
                          || IsRateLimitMessage(apiMessage)
                          || (code == 403 && HasRateLimitHint(response));
        var wait = rateLimited ? ComputeRateLimitWaitSeconds(response) : 0;
        response.Dispose();
        if (rateLimited)
        {
            return new UpdateCheckResult
            {
                IsRateLimited = true,
                RetryAfterSeconds = wait,
                ReleaseUrl = ReleasesPage,
                Error = $"GitHub 接口限流（HTTP {code}），还需等待 {FormatWait(wait)} 才能再次检查。未登录 GitHub API 每小时最多 60 次，同一网络出口会共用配额；也可以点「用浏览器打开」直接到 Releases 页面查看。",
            };
        }

        var detail = string.IsNullOrWhiteSpace(apiMessage) ? string.Empty : $"：{apiMessage}";
        if (code == 403)
        {
            return new UpdateCheckResult
            {
                Error = $"GitHub 拒绝{action}请求（HTTP 403）{detail}，这不属于网络断开或限流，请稍后重试",
                ReleaseUrl = ReleasesPage,
            };
        }

        if (code >= 500)
        {
            return new UpdateCheckResult
            {
                Error = $"GitHub 服务暂时不可用（HTTP {code}）{detail}，请稍后再试",
                ReleaseUrl = ReleasesPage,
            };
        }

        return new UpdateCheckResult
        {
            Error = $"{action}失败：GitHub 返回 HTTP {code}{detail}",
            ReleaseUrl = ReleasesPage,
        };
    }

    private static string ExtractApiMessage(string body)
    {
        try
        {
            return JsonNode.Parse(body)?["message"]?.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static bool IsRateLimitMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return false;
        return message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
               || message.Contains("too many requests", StringComparison.OrdinalIgnoreCase)
               || message.Contains("abuse", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasRateLimitHint(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter != null)
            return true;
        if (response.Headers.TryGetValues("X-RateLimit-Remaining", out var remaining)
            && remaining.Any(v => string.Equals(v.Trim(), "0", StringComparison.Ordinal)))
            return true;
        return false;
    }

    private static int ComputeRateLimitWaitSeconds(HttpResponseMessage response)
    {
        try
        {
            if (response.Headers.RetryAfter is { } retryAfter)
            {
                if (retryAfter.Delta is { } delta && delta.TotalSeconds > 0)
                    return (int)Math.Ceiling(delta.TotalSeconds);
                if (retryAfter.Date is { } date)
                {
                    var seconds = (int)Math.Ceiling((date - DateTimeOffset.UtcNow).TotalSeconds);
                    if (seconds > 0)
                        return seconds;
                }
            }

            if (response.Headers.TryGetValues("X-RateLimit-Reset", out var resets))
            {
                var raw = resets.FirstOrDefault();
                if (long.TryParse(raw, out var resetUnix))
                {
                    var diff = resetUnix - DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    if (diff > 0)
                        return (int)Math.Min(int.MaxValue, diff);
                }
            }

            if (response.Headers.TryGetValues("Retry-After", out var retries))
            {
                var raw = retries.FirstOrDefault();
                if (int.TryParse(raw, out var seconds) && seconds > 0)
                    return seconds;
            }
        }
        catch
        {
            // 解析响应头失败时按默认等待时间提示
        }

        return 60;
    }

    private static string FormatWait(int seconds)
    {
        if (seconds <= 0)
            seconds = 60;
        if (seconds < 60)
            return $"{seconds} 秒";
        if (seconds >= 3600)
        {
            var hours = seconds / 3600;
            var mins = seconds % 3600 / 60;
            return mins > 0 ? $"{hours} 小时 {mins} 分钟" : $"{hours} 小时";
        }
        var minutes = seconds / 60;
        var rest = seconds % 60;
        return rest > 0 ? $"{minutes} 分 {rest} 秒" : $"{minutes} 分钟";
    }

    private static UpdateCheckResult ParseRelease(string body, string currentVersion)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(body);
        }
        catch
        {
            return new UpdateCheckResult { Error = "更新服务器返回内容无法解析" };
        }

        var tag = root?["tag_name"]?.ToString() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(tag))
            return new UpdateCheckResult { Error = "仓库暂无发布版本" };
        var version = NormalizeVersion(tag);
        if (CompareVersions(version, currentVersion) <= 0)
            return new UpdateCheckResult { UpToDate = true };

        var rootObject = root as JsonObject;
        var apk = FindApk(rootObject);
        var htmlUrl = root?["html_url"]?.ToString() ?? ReleasePageUrl(tag);
        if (apk == null)
            return new UpdateCheckResult { Error = MissingApkMessage(version), ReleaseUrl = htmlUrl };
        return new UpdateCheckResult
        {
            Update = new UpdateInfo(
                tag,
                version,
                root?["name"]?.ToString() ?? $"v{version}",
                root?["body"]?.ToString() ?? string.Empty,
                apk,
                htmlUrl,
                UpdateFeedKind.GitHub,
                FindIntegrityManifestUrl(rootObject)),
        };
    }

    private static UpdateAsset? FindApk(JsonObject? release)
    {
        if (release?["assets"] is not JsonArray assets)
            return null;
        var apks = new List<UpdateAsset>();
        foreach (var node in assets.OfType<JsonObject>())
        {
            var name = node["name"]?.ToString() ?? string.Empty;
            var url = node["browser_download_url"]?.ToString() ?? string.Empty;
            if (!name.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(url))
                continue;
            var size = 0L;
            try
            {
                size = node["size"]?.GetValue<long>() ?? 0L;
            }
            catch
            {
                size = 0L;
            }

            apks.Add(new UpdateAsset(name, url, size, ReadGithubDigest(node)));
        }

        if (apks.Count == 0)
            return null;
        return apks.FirstOrDefault(a => a.Name.Contains("android", StringComparison.OrdinalIgnoreCase))
               ?? apks.FirstOrDefault(a => a.Name.Contains("universal", StringComparison.OrdinalIgnoreCase))
               ?? apks[0];
    }

    private static string ReadGithubDigest(JsonObject node)
    {
        var raw = (node["digest"]?.ToString() ?? string.Empty).Trim();
        const string prefix = "sha256:";
        if (!raw.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return string.Empty;
        var hash = raw[prefix.Length..].ToLowerInvariant();
        return hash.Length == 64 && hash.All(Uri.IsHexDigit) ? hash : string.Empty;
    }

    private static string FindIntegrityManifestUrl(JsonObject? release)
    {
        if (release?["assets"] is not JsonArray assets)
            return string.Empty;
        foreach (var node in assets.OfType<JsonObject>())
        {
            var name = node["name"]?.ToString() ?? string.Empty;
            var url = node["browser_download_url"]?.ToString() ?? string.Empty;
            if (!string.Equals(name, UpdateIntegrityParser.ManifestAssetName, StringComparison.OrdinalIgnoreCase)
                || !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                continue;
            var host = uri.Host.ToLowerInvariant();
            if (host == "github.com" || host.EndsWith(".github.com", StringComparison.Ordinal)
                || host == "githubusercontent.com" || host.EndsWith(".githubusercontent.com", StringComparison.Ordinal))
                return url;
        }
        return string.Empty;
    }

    private static string MissingApkMessage(string version)
        => $"新版本 v{version} 的 GitHub Release 尚未上传 APK 安装包，暂无法下载更新";

    /// <summary>默认发布说明页是 Gitee 主源；GitHub 备用源的页面由调用方从 UpdateInfo.ReleaseUrl 获取。</summary>
    public static string ReleasePageUrl(string tag)
        => UpdateFeedParser.ReleasePageUrl(UpdateFeedKind.Gitee, tag);

    /// <summary>
    /// v1.5: 先读取官方 Release 的完整性清单，再下载到隔离的临时文件；只有字节数、SHA-256、版本号和附件名
    /// 全部吻合才改名为可安装文件并返回经核验的版本代码。Gitee 匿名接口不给大小，也不再据 0 跳过校验。
    /// v3.15.01: 校验清单与安装包都允许弱网自动重试；APK 用 Range 从已落盘的 .part 续传，切网产生的
    /// 连接中断/超时/5xx/门户页响应都不清空断点；最终哈希不符、本地缓存写入损坏或用户明确取消才丢弃。
    /// </summary>
    public static async Task<UpdateIntegrity> DownloadAsync(UpdateInfo info, string destination,
        IProgress<UpdateDownloadProgress>? progress, CancellationToken cancellationToken)
    {
        var asset = info.Apk ?? throw new InvalidOperationException("该版本没有可下载的 APK 安装包");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".part";
        if (!string.Equals(Path.GetFileName(destination), "CheckinHub-" + info.Version + ".apk", StringComparison.Ordinal))
            throw new InvalidOperationException("更新缓存文件名必须包含待安装版本，已停止下载");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // 清单读取失败时保留已经下载的 .part，不因校验源暂时不可达而清掉进度。
        var integrity = await LoadExpectedIntegrityAsync(info, timeout.Token).ConfigureAwait(false);
        var total = integrity.Size;
        for (var freshTry = 0; freshTry < 2; freshTry++)
        {
            var hadPartial = File.Exists(temp) && new FileInfo(temp).Length > 0;
            try
            {
                await ResumableDownloader.DownloadToFileAsync(DownloadHttp, asset.DownloadUrl, temp, total,
                    p => progress?.Report(new UpdateDownloadProgress(
                        p.Total > 0 ? (int)Math.Min(100, p.Received * 100 / p.Total) : 0, p.Received, p.Total, p.Notice)),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (ResumableDownloadInterruptedException ex)
            {
                // 网络连续失败：断点原样保留，手动重试会继续；这是可恢复状态，不是坏包。
                throw new InvalidOperationException(ex.Message, ex);
            }
            catch (InvalidOperationException)
            {
                // 下载器的协议异常发生在写入前，旧断点未被改写；门户/代理/源站异常不应清空几十 MB 进度。
                // 文件系统导致的断点截短走 IOException 分支，最终哈希失败由下方显式丢弃。
                throw;
            }
            catch (IOException ex)
            {
                TryDelete(temp);
                throw new InvalidOperationException("写入或读取下载缓存失败：" + ex.Message, ex);
            }

            var done = File.Exists(temp) ? new FileInfo(temp).Length : 0;
            if (done <= 0)
            {
                TryDelete(temp);
                throw new InvalidOperationException("下载失败：服务器返回了空文件");
            }
            if (done != integrity.Size)
            {
                TryDelete(temp);
                throw new InvalidOperationException($"下载不完整（{done} / {integrity.Size} 字节），请重试");
            }

            byte[] actualHash;
            using (var stream = File.OpenRead(temp))
                actualHash = SHA256.HashData(stream);
            var expectedHash = Convert.FromHexString(integrity.Sha256);
            if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
            {
                TryDelete(temp);
                if (hadPartial && freshTry == 0)
                {
                    // 旧断点可能来自被重新上传前的同名同大小安装包，或进程被杀时留下的半写块。
                    // 只允许丢弃它并从头重下一次；全新下载仍不匹配则维持原来的硬拒绝。
                    progress?.Report(new UpdateDownloadProgress(0, 0, total, "原断点与官方校验值不符，已丢弃并从头重新下载…"));
                    continue;
                }
                throw new InvalidOperationException(
                    $"下载的安装包 SHA-256 与官方 v{info.Version} 清单不一致，文件不完整或来源内容不对，已删除，未交给系统安装。请重新下载。");
            }
            if (File.Exists(destination))
                File.Delete(destination);
            File.Move(temp, destination);
            progress?.Report(new UpdateDownloadProgress(100, done, total));
            return integrity;
        }
        throw new InvalidOperationException("下载失败，请重试");
    }

    /// <summary>只从本次发布信息里的官方 HTTPS 清单读取期望值；缺失、失效或与 GitHub 自身摘要矛盾都拒绝下载。
    /// 清单本身很小但同样可能在切网/弱网时超时或短暂 5xx：按独立超时预算自动重试，失败也不改动已有 APK 断点。</summary>
    private static async Task<UpdateIntegrity> LoadExpectedIntegrityAsync(UpdateInfo info, CancellationToken cancellationToken)
    {
        var asset = info.Apk ?? throw new InvalidOperationException("该版本没有可下载的 APK 安装包");
        if (string.IsNullOrWhiteSpace(info.IntegrityUrl))
            throw new InvalidOperationException($"v{info.Version} 发行版缺少官方完整性清单，未下载安装包；请到官方发行页确认草稿/附件是否上传完整。");
        if (!Uri.TryCreate(info.IntegrityUrl, UriKind.Absolute, out var manifestUri) || manifestUri.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("更新完整性清单地址不是 HTTPS，已停止更新");
        var manifestHost = manifestUri.Host.ToLowerInvariant();
        var officialHost = info.Source == UpdateFeedKind.Gitee
            ? manifestHost == UpdateFeedParser.GiteeHost || manifestHost.EndsWith(".gitee.com", StringComparison.Ordinal)
            : manifestHost == "github.com" || manifestHost.EndsWith(".github.com", StringComparison.Ordinal)
              || manifestHost == "githubusercontent.com" || manifestHost.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
        if (!officialHost)
            throw new InvalidOperationException("更新完整性清单不是来自官方发布源，已停止更新");

        var policy = new ResumableDownloadPolicy();
        Exception? lastError = null;
        for (var failures = 1; ; failures++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var failureReason = string.Empty;
            TimeSpan? retryAfter = null;
            lastError = null;
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(policy.HeaderTimeout);
            try
            {
                using var response = await DownloadHttp.GetAsync(info.IntegrityUrl, HttpCompletionOption.ResponseHeadersRead, attempt.Token)
                    .ConfigureAwait(false);
                var status = (int)response.StatusCode;
                if (IsTransientManifestStatus(status))
                {
                    failureReason = $"读取完整性清单时服务暂时不可用（HTTP {status}）";
                    retryAfter = ReadRetryAfter(response);
                }
                else if (!response.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"读取官方完整性清单失败（HTTP {status}），未下载安装包");
                }
                else
                {
                    var declared = response.Content.Headers.ContentLength;
                    if (declared is > 64 * 1024)
                        throw new InvalidOperationException("官方完整性清单异常过大，已停止更新");
                    await using var stream = await response.Content.ReadAsStreamAsync(attempt.Token).ConfigureAwait(false);
                    using var buffer = new MemoryStream();
                    var chunk = new byte[4096];
                    while (true)
                    {
                        var read = await stream.ReadAsync(chunk, attempt.Token).ConfigureAwait(false);
                        if (read <= 0)
                            break;
                        if (buffer.Length + read > 64 * 1024)
                            throw new InvalidOperationException("官方完整性清单异常过大，已停止更新");
                        buffer.Write(chunk, 0, read);
                    }
                    if (declared is { } declaredLength && buffer.Length < declaredLength)
                    {
                        failureReason = "官方完整性清单读取提前结束";
                    }
                    else
                    {
                        var manifest = UpdateIntegrityParser.Parse(Encoding.UTF8.GetString(buffer.ToArray()), info.Version, asset.Name, out var manifestError);
                        if (manifest == null)
                            throw new InvalidOperationException("官方完整性清单无效：" + manifestError);
                        if (asset.Size > 0 && asset.Size != manifest.Size)
                            throw new InvalidOperationException("发布接口的安装包大小与官方完整性清单不一致，已停止更新");
                        if (!string.IsNullOrWhiteSpace(asset.Sha256)
                            && !string.Equals(asset.Sha256, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new InvalidOperationException("发布接口的 SHA-256 与官方完整性清单不一致，已停止更新");
                        return manifest;
                    }
                }
            }
            catch (System.OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failureReason = $"读取官方完整性清单超时（{(int)policy.HeaderTimeout.TotalSeconds} 秒）";
                lastError = null;
            }
            catch (HttpRequestException ex)
            {
                failureReason = "无法连接官方完整性清单服务器";
                lastError = ex;
            }
            catch (IOException ex)
            {
                failureReason = "读取官方完整性清单时网络中断";
                lastError = ex;
            }

            if (failures >= policy.MaxConsecutiveFailures)
                throw new InvalidOperationException(
                    $"读取官方完整性清单多次失败（{failureReason}）。已下载的断点未被删除，网络恢复后点击重试会继续。", lastError);
            var wait = policy.DelayFor(failures, retryAfter);
            await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool IsTransientManifestStatus(int status)
        => status == 408 || status == 425 || status == 429 || (status >= 500 && status <= 599);

    private static TimeSpan? ReadRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Delta is { } delta && delta > TimeSpan.Zero)
            return delta;
        if (retryAfter?.Date is { } date)
        {
            var until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.Zero)
                return until;
        }
        return null;
    }

    /// <summary>清除旧版固定文件名或其他版本的缓存 APK/临时文件；调用方在开始下载新版本前执行，保留本次目标文件及其 .part 断点。</summary>
    public static void RemoveStaleDownloads(string directory, string keepFileName)
    {
        try
        {
            if (!Directory.Exists(directory))
                return;
            foreach (var path in Directory.EnumerateFiles(directory))
            {
                var name = Path.GetFileName(path);
                var isThisTarget = string.Equals(name, keepFileName, StringComparison.Ordinal);
                var isThisPartial = string.Equals(name, keepFileName + ".part", StringComparison.Ordinal);
                if (!isThisTarget && !isThisPartial)
                    TryDelete(path);
            }
        }
        catch
        {
            // 清理旧缓存失败不阻断新版本下载；唯一文件名与哈希校验仍是安全边界。
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 忽略清理失败
        }
    }

    private static long ReadVersionCode(PackageInfo info)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            return info.LongVersionCode;
#pragma warning disable CA1422 // API 24–27 仅有 int VersionCode；与当前最低系统版本对应。
        return info.VersionCode;
#pragma warning restore CA1422
    }

    /// <summary>校验 APK 的包名、版本代码与签名证书是否与当前已安装版本及官方清单一致。</summary>
    public static bool VerifyApkSignature(global::Android.Content.Context context, string apkPath, out string error,
        string? expectedVersion = null, long expectedVersionCode = 0)
    {
        error = string.Empty;
        try
        {
            var packageManager = context.PackageManager;
            if (packageManager == null)
            {
                error = "无法读取应用包信息";
                return false;
            }

            var packageName = context.PackageName ?? string.Empty;
            var sdkInt = (int)Build.VERSION.SdkInt;
            var queryFlags = (PackageInfoFlags)AndroidApkSignaturePolicy.GetQueryFlags(sdkInt);
            PackageInfo? archive;
            byte[]? archiveCert;
            byte[]? modernArchiveCert = null;
            if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            {
                // 同时带旧标志，避开只认 GET_SIGNATURES 的 OEM/AOSP 路径跳过 APK 证书收集。
                archive = packageManager.GetPackageArchiveInfo(apkPath, queryFlags);
                modernArchiveCert = archive?.SigningInfo?.GetApkContentsSigners()?.FirstOrDefault()?.ToByteArray();
            }
            else
            {
                archive = packageManager.GetPackageArchiveInfo(apkPath, queryFlags);
            }

#pragma warning disable CA1422 // API 28+ 也读取旧列表作兼容回退；文档建议 v2/v3 通过 Signatures 返回证书。
            IEnumerable<byte[]?>? legacyArchiveCerts = archive?.Signatures?.Select(signature => signature.ToByteArray());
#pragma warning restore CA1422
            archiveCert = AndroidApkSignaturePolicy.SelectArchiveSigner(sdkInt, modernArchiveCert, legacyArchiveCerts);

            if (archive == null)
            {
                error = "系统无法解析更新包（APK 可能不完整、已损坏或不受当前系统支持）";
                return false;
            }

            if (archiveCert == null || archiveCert.Length == 0)
            {
                // 归档已解析出 PackageInfo，只是系统未返回证书；不能把它说成已经证实安装包损坏。
                error = $"系统未能读取更新包签名证书（Android API {sdkInt}，查询标志 0x{AndroidApkSignaturePolicy.GetQueryFlags(sdkInt):X8}）；未安装。这不表示安装包已损坏，请重启应用后重试并反馈设备型号与系统版本";
                return false;
            }

            if (!string.Equals(archive.PackageName, packageName, StringComparison.Ordinal))
            {
                error = "更新包的应用标识与当前应用不一致，已停止安装";
                return false;
            }

            if (!string.IsNullOrWhiteSpace(expectedVersion))
            {
                var actualVersion = archive.VersionName ?? string.Empty;
                if (!string.Equals(NormalizeVersion(actualVersion), NormalizeVersion(expectedVersion), StringComparison.Ordinal))
                {
                    error = $"更新包版本（{actualVersion}）与发布版本（{expectedVersion}）不一致，已停止安装";
                    return false;
                }
            }

            if (expectedVersionCode > 0)
            {
                var actualCode = ReadVersionCode(archive);
                if (actualCode != expectedVersionCode)
                {
                    error = $"更新包的版本代码（{actualCode}）与官方清单（{expectedVersionCode}）不一致，已停止安装";
                    return false;
                }
                var installedCurrent = packageManager.GetPackageInfo(packageName, 0);
                var installedCode = installedCurrent == null ? 0 : ReadVersionCode(installedCurrent);
                if (actualCode <= installedCode)
                {
                    error = $"更新包的版本代码（{actualCode}）不高于当前已安装版本（{installedCode}），不会重复安装同一版本。请重新检查更新。";
                    return false;
                }
            }

            byte[]? installedCert;
            byte[]? firstInstalledHistoryCert = null;
            byte[]? modernCurrentInstalledCert = null;
            IEnumerable<byte[]?>? legacyInstalledCerts;
#pragma warning disable CA1422 // API 28+ 也读取旧列表作兼容回退。
            if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
            {
                var installed = packageManager.GetPackageInfo(packageName, queryFlags);
                var signingInfo = installed?.SigningInfo;
                firstInstalledHistoryCert = signingInfo?.GetSigningCertificateHistory()?.FirstOrDefault()?.ToByteArray();
                modernCurrentInstalledCert = signingInfo?.GetApkContentsSigners()?.FirstOrDefault()?.ToByteArray();
                legacyInstalledCerts = installed?.Signatures?.Select(signature => signature.ToByteArray());
            }
            else
            {
                var installed = packageManager.GetPackageInfo(packageName, queryFlags);
                legacyInstalledCerts = installed?.Signatures?.Select(signature => signature.ToByteArray());
            }
#pragma warning restore CA1422

            installedCert = AndroidApkSignaturePolicy.SelectInstalledSigner(
                sdkInt, firstInstalledHistoryCert, modernCurrentInstalledCert, legacyInstalledCerts);

            if (installedCert == null || installedCert.Length == 0)
            {
                error = "无法读取当前版本签名证书";
                return false;
            }

            var expected = SHA256.HashData(installedCert);
            var actual = SHA256.HashData(archiveCert);
            if (!CryptographicOperations.FixedTimeEquals(expected, actual))
            {
                error = "更新包签名与当前安装版本不一致，已停止安装";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = "校验更新包签名失败：" + ex.Message;
            return false;
        }
    }
}
