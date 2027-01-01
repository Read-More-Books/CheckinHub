using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v1.1: Gitee 国内主源、GitHub 备用源、版本比较与真实响应形状的离线回归。</summary>
internal static class Round8UpdateTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Contains(string haystack, string needle, string what)
        => Check(haystack.Contains(needle, StringComparison.Ordinal), what + " (missing: " + needle + ")");

    private const string GiteeRelease = """
    {
      "id": 1500001,
      "tag_name": "v1.1",
      "target_commitish": "master",
      "prerelease": false,
      "name": "CheckinHub v1.1 · Gitee 国内直连更新",
      "body": "### 下载更快\n- 更新默认走 Gitee。",
      "author": { "id": 15918268, "login": "whyatt", "name": "whyatt" },
      "created_at": "2026-12-26T16:10:00+08:00",
      "assets": [
        { "name": "CheckinHub-1.1.apk", "browser_download_url": "https://gitee.com/whyatt/checkin-hub/releases/download/v1.1/CheckinHub-1.1.apk" },
        { "name": "v1.1.zip", "browser_download_url": "https://gitee.com/whyatt/checkin-hub/archive/refs/tags/v1.1.zip" },
        { "name": "v1.1.tar.gz", "browser_download_url": "https://gitee.com/whyatt/checkin-hub/archive/refs/tags/v1.1.tar.gz" }
      ]
    }
    """;

    private const string GitHubRelease = """
    {
      "tag_name": "v1.1",
      "name": "v1.1",
      "body": "mirror",
      "draft": false,
      "prerelease": false,
      "html_url": "https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.1",
      "assets": [
        { "name": "CheckinHub-1.1.apk", "browser_download_url": "https://github.com/Read-More-Books/CheckinHub/releases/download/v1.1/CheckinHub-1.1.apk", "size": 18170001 }
      ]
    }
    """;

    public static void Run(Action<string, Action> run)
    {
        run("R15 update versions: 1.1 is newer than 1.0.24 and equal to 1.1.0", () =>
        {
            Check(UpdateFeedParser.CompareVersions("v1.1", "1.0.24") > 0, "v1.1 must supersede v1.0.24");
            Equal(0, UpdateFeedParser.CompareVersions("v1.1.0", "1.1"), "trailing zero is equivalent");
            Check(UpdateFeedParser.CompareVersions("1.10", "1.9") > 0, "numeric not lexical comparison");
            Equal("1.1", UpdateFeedParser.NormalizeVersion(" v1.1-rc1 "), "tag normalized");
        });

        run("R15 update Gitee: real API shape without size selects uploaded APK and keeps markdown notes", () =>
        {
            var result = UpdateFeedParser.Parse(GiteeRelease, "1.0.24", UpdateFeedKind.Gitee);
            Check(result.UpToDate == false && result.Error.Length == 0 && result.Update != null, "new release parsed");
            var u = result.Update!;
            Equal("v1.1", u.Tag, "tag");
            Equal("1.1", u.Version, "version");
            Equal(UpdateFeedKind.Gitee, u.Source, "source");
            Equal("CheckinHub-1.1.apk", u.Apk!.Name, "uploaded APK chosen; archive zip/tar ignored");
            Equal("https://gitee.com/whyatt/checkin-hub/releases/download/v1.1/CheckinHub-1.1.apk", u.Apk.DownloadUrl, "asset URL unchanged");
            Equal(0L, u.Apk.Size, "Gitee omits size; unknown is 0, never invented");
            Equal("https://gitee.com/whyatt/checkin-hub/releases/tag/v1.1", u.ReleaseUrl, "Gitee release page synthesized");
            Contains(u.Notes, "更新默认走 Gitee", "markdown release notes preserved");
            Equal(result.ReleaseUrl, u.ReleaseUrl, "outcome exposes release page");
        });

        run("R15 update GitHub fallback: real API shape keeps size and html_url", () =>
        {
            var u = UpdateFeedParser.Parse(GitHubRelease, "1.0.24", UpdateFeedKind.GitHub).Update!;
            Equal(UpdateFeedKind.GitHub, u.Source, "fallback source labelled");
            Equal(18170001L, u.Apk!.Size, "GitHub size retained");
            Equal("https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.1", u.ReleaseUrl, "GitHub html_url retained");
        });

        run("R15 update up-to-date: v1.1 and v1.1.0 never trigger a reinstall", () =>
        {
            foreach (var current in new[] { "1.1", "1.1.0", "v1.1" })
            {
                var gitee = UpdateFeedParser.Parse(GiteeRelease, current, UpdateFeedKind.Gitee);
                Check(gitee.UpToDate && gitee.Update == null && gitee.Error.Length == 0, "Gitee up to date: " + current);
                var github = UpdateFeedParser.Parse(GitHubRelease, current, UpdateFeedKind.GitHub);
                Check(github.UpToDate && github.Update == null && github.Error.Length == 0, "GitHub up to date: " + current);
            }
        });

        run("R15 update incomplete releases: draft, prerelease and missing APK never become installable updates", () =>
        {
            foreach (var prefix in new[] { "\"draft\": true", "\"prerelease\": true" })
            {
                var json = GiteeRelease.Replace("\"prerelease\": false", prefix);
                var r = UpdateFeedParser.Parse(json, "1.0.24", UpdateFeedKind.Gitee);
                Check(r.Update == null && !r.UpToDate && r.Error.Contains("草稿或预发行", StringComparison.Ordinal), "not a stable release");
            }
            var noApk = """{"tag_name":"v1.1","name":"v1.1","prerelease":false,"body":"x","assets":[{"name":"v1.1.zip","browser_download_url":"https://gitee.com/whyatt/checkin-hub/archive/refs/tags/v1.1.zip"}]}""";
            var missing = UpdateFeedParser.Parse(noApk, "1.0.24", UpdateFeedKind.Gitee);
            Check(missing.Update == null && missing.Error.Contains("尚未上传 APK", StringComparison.Ordinal), "APK missing is explicit");
        });

        run("R15 update URL safety: only HTTPS official Gitee/GitHub hosts are accepted as APK downloads", () =>
        {
            var evil = """{"tag_name":"v1.1","name":"v1.1","prerelease":false,"body":"x","assets":[{"name":"CheckinHub.apk","browser_download_url":"https://gitee.com.evil.example/app.apk"}]}""";
var r = UpdateFeedParser.Parse(evil, "1.0.24", UpdateFeedKind.Gitee);
Check(r.Update == null && r.Error.Length > 0, "lookalike host rejected");
            foreach (var url in new[] { "http://gitee.com/whyatt/checkin-hub/releases/download/v1.1/app.apk", "https://evil.example/app.apk" })
            {
                var json = GiteeRelease.Replace("https://gitee.com/whyatt/checkin-hub/releases/download/v1.1/CheckinHub-1.1.apk", url);
                Check(UpdateFeedParser.Parse(json, "1.0.24", UpdateFeedKind.Gitee).Update == null, "rejected " + url);
            }
            var badJson = UpdateFeedParser.Parse("<html>403</html>", "1.0.24", UpdateFeedKind.Gitee);
            Check(badJson.Update == null && badJson.Error.Contains("无法解析", StringComparison.Ordinal), "HTML anti-bot page is an error");
        });

        run("R15 update wiring: Android checks Gitee before GitHub and keeps signed verification on downloads", () =>
        {
            var root = FindRoot();
            var updater = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Platform", "AutoUpdater.cs"));
            var check = updater.IndexOf("public static async Task<UpdateCheckResult> CheckAsync", StringComparison.Ordinal);
            var giteeCall = updater.IndexOf("CheckGiteeAsync(currentVersion, cancellationToken)", StringComparison.Ordinal);
            var githubCall = updater.IndexOf("CheckGitHubAsync(currentVersion, cancellationToken)", StringComparison.Ordinal);
            Check(check > 0 && giteeCall > check && githubCall > giteeCall, "Gitee is queried first; GitHub only in the fallback branch");
            Contains(updater, "UpdateFeedParser.GiteeLatestReleaseApi", "Gitee API supplied by Core");
            Contains(updater, "AllowAutoRedirect = true", "Gitee signed foruda redirect is followed by download client");
            Contains(updater, "VerifyApkSignature", "APK signature gate still present");
            var updateUi = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Update.cs"));
            Contains(updateUi, "Gitee 主源 · 国内直连", "dialog identifies Gitee primary");
            Contains(updateUi, "AutoUpdater.VerifyApkSignature(this, destination, out var verifyError, info.Version, verifiedIntegrity.VersionCode)", "downloaded Gitee APK verified with manifest code before install");
            var csproj = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "CheckinHub.Android.csproj"));
            Contains(csproj, "<ApplicationVersion>65</ApplicationVersion>", "v3.14 monotonic code = published v3.11 code 64 + 1");
            Contains(csproj, "<ApplicationDisplayVersion>3.14</ApplicationDisplayVersion>", "v3.14 artwork readability milestone: enlarged list art, right-aligned verdicts and complete character illustrations");
        });
    }

    private static string FindRoot()
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core")))
        {
            var parent = Directory.GetParent(root);
            if (parent == null) break;
            root = parent.FullName;
        }
        if (root.Length == 0) throw new InvalidOperationException("repository root not found");
        return root;
    }
}