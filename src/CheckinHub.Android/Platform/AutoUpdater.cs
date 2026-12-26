using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Android.App;
using Android.Content.PM;
using Android.OS;
using CheckinHub.Core.Updates;

namespace CheckinHub.Android.Platform;

public sealed record UpdateAsset(string Name, string DownloadUrl, long Size);

public sealed record UpdateInfo(string Tag, string Version, string Title, string Notes, UpdateAsset? Apk, string ReleaseUrl = "", UpdateFeedKind Source = UpdateFeedKind.Gitee);

public sealed record UpdateDownloadProgress(int Percent, long Received, long Total);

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

/// <summary>v1.1 起优先从 Gitee 检查并下载更新；Gitee 不可用或缺少可下载 APK 时才回退 GitHub。安装前仍强制校对包名、版本和正式签名。</summary>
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
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = true,
        })
        {
            Timeout = TimeSpan.FromMinutes(10),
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
        var fallback = await CheckGitHubAsync(currentVersion, cancellationToken).ConfigureAwait(false);
        if (fallback.Update != null || fallback.UpToDate)
            return fallback;
        return new UpdateCheckResult
        {
            Error = primary.Error + "；GitHub 备用源也失败：" + fallback.Error,
            ReleaseUrl = primary.ReleaseUrl,
            IsRateLimited = fallback.IsRateLimited,
            RetryAfterSeconds = fallback.RetryAfterSeconds,
        };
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
                    update.Apk == null ? null : new UpdateAsset(update.Apk.Name, update.Apk.DownloadUrl, update.Apk.Size),
                    update.ReleaseUrl,
                    update.Source),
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
        catch (HttpRequestException)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 GitHub（{ApiHost}），请检查网络或代理后重试",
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
        catch (HttpRequestException)
        {
            return new UpdateCheckResult
            {
                Error = $"连不上 GitHub（{ApiHost}），请检查网络或代理后重试",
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

        var apk = FindApk(root as JsonObject);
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
                htmlUrl),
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

            apks.Add(new UpdateAsset(name, url, size));
        }

        if (apks.Count == 0)
            return null;
        return apks.FirstOrDefault(a => a.Name.Contains("android", StringComparison.OrdinalIgnoreCase))
               ?? apks.FirstOrDefault(a => a.Name.Contains("universal", StringComparison.OrdinalIgnoreCase))
               ?? apks[0];
    }

    private static string MissingApkMessage(string version)
        => $"新版本 v{version} 的 GitHub Release 尚未上传 APK 安装包，暂无法下载更新";

    /// <summary>默认发布说明页是 Gitee 主源；GitHub 备用源的页面由调用方从 UpdateInfo.ReleaseUrl 获取。</summary>
    public static string ReleasePageUrl(string tag)
        => UpdateFeedParser.ReleasePageUrl(UpdateFeedKind.Gitee, tag);

    public static async Task DownloadAsync(UpdateAsset asset, string destination, IProgress<UpdateDownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".part";
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            using var response = await DownloadHttp.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var code = (int)response.StatusCode;
                throw new InvalidOperationException(code == 404
                    ? "下载失败：Release 中的 APK 资产不存在（HTTP 404）"
                    : $"下载失败（HTTP {code}）");
            }

            var total = response.Content.Headers.ContentLength ?? asset.Size;
            if (total <= 0)
                total = 0;
            progress?.Report(new UpdateDownloadProgress(0, 0, total));
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            await using var output = File.Create(temp);
            var buffer = new byte[64 * 1024];
            long done = 0;
            var lastPercent = -1;
            var lastReportTick = System.Environment.TickCount64;
            while (true)
            {
                var read = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (read <= 0)
                    break;
                await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token).ConfigureAwait(false);
                done += read;
                var percent = total > 0 ? (int)Math.Min(100, done * 100 / total) : 0;
                // 总大小未知（无 Content-Length 且资产 size 为 0）时百分比不会变化，需要按时间节流上报已下载字节数，
                // 否则进度条会一直停在 0% 不动。
                var nowTick = System.Environment.TickCount64;
                if (percent != lastPercent || nowTick - lastReportTick >= 250)
                {
                    lastPercent = percent;
                    lastReportTick = nowTick;
                    progress?.Report(new UpdateDownloadProgress(percent, done, total));
                }
            }

            await output.FlushAsync(timeout.Token).ConfigureAwait(false);
            output.Close();
            if (done <= 0)
                throw new InvalidOperationException("下载失败：服务器返回了空文件");
            if (total > 0 && done != total)
                throw new InvalidOperationException($"下载不完整（{done} / {total} 字节），请重试");
            if (File.Exists(destination))
                File.Delete(destination);
            File.Move(temp, destination);
            progress?.Report(new UpdateDownloadProgress(100, done, total > 0 ? total : done));
        }
        catch (System.OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            TryDelete(temp);
            throw new InvalidOperationException("下载超时，请检查网络后重试");
        }
        catch (HttpRequestException ex)
        {
            TryDelete(temp);
            throw new InvalidOperationException("下载失败：无法连接下载服务器（" + ex.Message + "）", ex);
        }
        catch
        {
            TryDelete(temp);
            throw;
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

    /// <summary>校验 APK 的包名与签名证书是否与当前已安装版本一致。</summary>
    public static bool VerifyApkSignature(global::Android.Content.Context context, string apkPath, out string error,
        string? expectedVersion = null)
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
