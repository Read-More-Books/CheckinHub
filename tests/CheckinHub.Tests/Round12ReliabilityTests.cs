using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v1.5: 修复 v1.4 被系统安装器拒绝的包结构回归、启动页偏离屏幕中心、以及更新可能重复安装同版本。</summary>
internal static class Round12ReliabilityTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Contains(string haystack, string needle, string what)
        => Check(haystack.Contains(needle, StringComparison.Ordinal), what + " (missing: " + needle + ")");

    private const string GoodManifest = """
    {"schema":1,"version":"1.5","versionCode":31,"apk":"CheckinHub-1.5.apk","size":12345678,"sha256":"AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899"}
    """;

    public static void Run(Action<string, Action> run)
    {
        run("R18 integrity manifest: binds normalized SHA-256, code, name and size to the exact release", () =>
        {
            var m = UpdateIntegrityParser.Parse(GoodManifest, "1.5", "CheckinHub-1.5.apk", out var error);
            Check(m != null && error.Length == 0, "valid manifest accepted: " + error);
            Equal("1.5", m!.Version, "version");
            Equal(31L, m.VersionCode, "versionCode");
            Equal(12345678L, m.Size, "size");
            Equal("aabbccddeeff00112233445566778899aabbccddeeff00112233445566778899", m.Sha256, "lowercase normalized digest");
            foreach (var (json, why) in new[] {
                (GoodManifest.Replace("\"version\":\"1.5\"", "\"version\":\"1.4\""), "stale version"),
                (GoodManifest.Replace("CheckinHub-1.5.apk", "CheckinHub-1.4.apk"), "other APK name"),
                (GoodManifest.Replace("\"versionCode\":31", "\"versionCode\":0"), "zero versionCode"),
                (GoodManifest.Replace("12345678", "0"), "zero size"),
                (GoodManifest.Replace("AABBCC", "GGGGCC"), "non hex hash"),
                (GoodManifest.Replace("AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899", "abcd"), "short hash"),
                ("<html>captive portal</html>", "not JSON"),
            })
            {
                Check(UpdateIntegrityParser.Parse(json, "1.5", "CheckinHub-1.5.apk", out var whyBad) == null && whyBad.Length > 0, "reject " + why);
            }
        });

        run("R18 feed integrity: Gitee/GitHub attachments expose manifest URL; only official HTTPS hosts and valid digest accepted", () =>
        {
            const string manifest = "https://gitee.com/whyatt/checkin-hub/releases/download/v1.5/CheckinHub-update.json";
            var json = """
            {"tag_name":"v1.5","name":"v1.5","prerelease":false,"body":"x","assets":[
              {"name":"CheckinHub-1.5.apk","browser_download_url":"https://gitee.com/whyatt/checkin-hub/releases/download/v1.5/CheckinHub-1.5.apk"},
              {"name":"CheckinHub-update.json","browser_download_url":"MANIFEST"},
              {"name":"v1.5.zip","browser_download_url":"https://gitee.com/whyatt/checkin-hub/archive/refs/tags/v1.5.zip"}]}
            """.Replace("MANIFEST", manifest);
            var g = UpdateFeedParser.Parse(json, "1.4", UpdateFeedKind.Gitee).Update!;
            Equal("CheckinHub-1.5.apk", g.Apk!.Name, "APK still selected, manifest not mistaken for APK");
            Equal(manifest, g.IntegrityUrl, "Gitee integrity attachment");
            Equal("", g.Apk.Sha256, "Gitee API lacks digest, not invented");
            var evil = json.Replace(manifest, "https://gitee.com.evil.example/CheckinHub-update.json");
            Equal("", UpdateFeedParser.Parse(evil, "1.4", UpdateFeedKind.Gitee).Update!.IntegrityUrl, "lookalike manifest URL rejected");

            var gh = """
            {"tag_name":"v1.5","name":"v1.5","prerelease":false,"body":"x","assets":[
              {"name":"CheckinHub-1.5.apk","size":12345678,"digest":"sha256:AABBCCDDEEFF00112233445566778899AABBCCDDEEFF00112233445566778899","browser_download_url":"https://github.com/Read-More-Books/CheckinHub/releases/download/v1.5/CheckinHub-1.5.apk"},
              {"name":"CheckinHub-update.json","browser_download_url":"https://github.com/Read-More-Books/CheckinHub/releases/download/v1.5/CheckinHub-update.json"}]}
            """;
            var h = UpdateFeedParser.Parse(gh, "1.4", UpdateFeedKind.GitHub).Update!;
            Equal("aabbccddeeff00112233445566778899aabbccddeeff00112233445566778899", h.Apk!.Sha256, "GitHub digest normalized");
            Contains(h.IntegrityUrl, "CheckinHub-update.json", "GitHub manifest attachment");
        });

        run("R18 updater integrity: size and SHA-256 checked before atomic move; malformed/different-version data never handed to installer", () =>
        {
            var root = FindRoot();
            var updater = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Platform", "AutoUpdater.cs"));
            Contains(updater, "LoadExpectedIntegrityAsync(info, timeout.Token)", "manifest loaded with independent time budget");
            var hash = updater.IndexOf("SHA256.HashData(stream)", StringComparison.Ordinal);
            var compare = updater.IndexOf("CryptographicOperations.FixedTimeEquals(actualHash, expectedHash)", StringComparison.Ordinal);
            var move = updater.IndexOf("File.Move(temp, destination)", StringComparison.Ordinal);
            Check(hash > 0 && compare > hash && move > compare, "hash checked before final cache move");
            Contains(updater, "done != integrity.Size", "truncated/oversized download rejected");
            Contains(updater, "actualCode != expectedVersionCode", "archive code equals manifest");
            Contains(updater, "actualCode <= installedCode", "same or older version blocked before installer");
            Contains(updater, "manifestHost == UpdateFeedParser.GiteeHost", "manifest host restricted");
            Contains(updater, "UpdateFeedKind.GitHub,", "GitHub fallback correctly tagged GitHub");

            var ui = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Update.cs"));
            Contains(ui, "var updateFileName = \"CheckinHub-\" + safeVersion + \".apk\";", "version-specific cache file");
            Contains(ui, "AutoUpdater.RemoveStaleDownloads(updateDirectory, updateFileName)", "legacy generic-name cache removed");
            Check(!ui.Contains("\"checkinhub-update.apk\"", StringComparison.Ordinal), "old fixed update filename no longer used");
            Contains(ui, "var verifiedIntegrity = await AutoUpdater.DownloadAsync(info, destination, progress, token);", "UI consumes verified integrity");
            Contains(ui, "info.Version, verifiedIntegrity.VersionCode)", "versionCode passed into install gate");
            Contains(updater, "CheckinHub-\" + info.Version + \".apk\"", "download enforces versioned destination");
        });

        run("R18 launch centering: window host is unpadded; drawing maps DecorView center into local coordinates", () =>
        {
            var root = FindRoot();
            var shell = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.Shell.cs"));
            var activity = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "MainActivity.cs"));
            var launch = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "Ui", "LaunchView.cs"));
            Contains(shell, "_windowRoot.AddView(_launchView", "launch mounted on full window host");
            Check(!shell.Contains("_root.AddView(_launchView", StringComparison.Ordinal), "launch never mounted inside padded root");
            Equal(2, Count(shell, "_windowRoot.RemoveView(_launchView)"), "both exit paths remove launch from window host");
            Contains(activity, "_windowRoot.AddView(_root, new FrameLayout.LayoutParams", "business root inside host");
            Contains(activity, "_root.SetOnApplyWindowInsetsListener(new InsetsListener(this))", "insets still apply to business root only");
            Contains(activity, "v.SetPadding(0, top, 0, bottom)", "system bar padding behavior retained");
            Contains(launch, "ResolveWindowCenter(out var cx, out var centerY)", "draw uses resolved center");
            Contains(launch, "GetLocationInWindow(_windowLocation)", "uses actual on-window offset");
            Contains(launch, "window.Width / 2f - _windowLocation[0]", "maps window center X into local coordinates");
            Contains(launch, "window.Height / 2f - _windowLocation[1]", "maps window center Y into local coordinates");
            Check(!launch.Contains("float cx = w / 2f", StringComparison.Ordinal) && !launch.Contains("float centerY = h / 2f", StringComparison.Ordinal), "old local Width/Height center assumption removed");
            Contains(launch, "DaymarkArt.Draw(canvas, cx, centerY", "icon uses resolved center");
            Contains(launch, "DrawWordmark(canvas, cx, wordBaseline", "wordmark shares resolved horizontal axis");
            Contains(launch, "DrawDayRhythm(canvas, cx, centerY + signalTopFromCenter)", "loading wave shares resolved horizontal axis and the measured lockup layout");
        });

        run("R18 packaging: excludes Kotlin Multiplatform metadata and keeps lean APK payload in current release", () =>
        {
            var root = FindRoot();
            var csproj = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "CheckinHub.Android.csproj"));
            Contains(csproj, "<ApplicationVersion>65</ApplicationVersion>", "v3.14 monotonic code = published v3.11 code 64 + 1");
            Contains(csproj, "<ApplicationDisplayVersion>3.14</ApplicationDisplayVersion>", "v3.14 artwork readability milestone: enlarged list art, right-aligned verdicts and complete character illustrations");
            foreach (var pattern in new[] { "META-INF/kotlin*", "META-INF/androidx*", "kotlin/**", "commonMain/**", "nativeMain/**" })
                Contains(csproj, "AndroidPackagingOptionsExclude Include=\"$([MSBuild]::Escape('" + pattern + "'))\"", "dependency metadata exclusion must be passed literally to the packaging task");
            Contains(csproj, "AndroidPackagingOptionsInclude Remove=\"$([MSBuild]::Escape('*.kotlin_builtins'))\"", "default Kotlin builtins re-include removed");
            Check(!csproj.Contains("Escape('lib", StringComparison.Ordinal), "native runtime libraries not excluded");
        });
    }

    private static int Count(string text, string needle)
    {
        var n = 0;
        for (var at = 0; (at = text.IndexOf(needle, at, StringComparison.Ordinal)) >= 0; at += needle.Length) n++;
        return n;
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