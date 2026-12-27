namespace CheckinHub.Tests;

/// <summary>v3.4：星铁抽卡页的微信官方小程序查询交接。只打开微信并复制公开名称，不读取小程序数据、不新增授权或导入路径。</summary>
internal static class Round23WeChatHandoffTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Contains(string text, string value, string what)
        => Check(text.Contains(value, StringComparison.Ordinal), what + " (missing: " + value + ")");
    private static void NotContains(string text, string value, string what)
        => Check(!text.Contains(value, StringComparison.Ordinal), what + " (unexpected: " + value + ")");
    private static string Source(string relative)
    {
        var root = AppContext.BaseDirectory;
        while (root.Length > 0 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Core"))) root = Directory.GetParent(root)?.FullName ?? string.Empty;
        if (root.Length == 0) throw new InvalidOperationException("source root not found");
        return File.ReadAllText(Path.Combine(root, relative));
    }

    public static void Run(Action<string, Action> run)
    {
        run("R35 WeChat handoff: HSR-only secondary button is user initiated and opens the official WeChat package", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var helper = Source("src/CheckinHub.Android/MainActivity.WeChatMiniProgram.cs");
            Contains(gacha, "var wechatQuery = new AuroraButton(this, \"去微信查询跃迁记录\", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, small: true);", "query handoff is a secondary action, not a new primary auto-read promise");
            Contains(gacha, "wechatQuery.Click += (_, _) => { if (!_gachaFetching) OpenHsrOfficialMiniProgramQuery(); };", "only an explicit tap starts the handoff");
            Contains(helper, "private const string WeChatPackageName = \"com.tencent.mm\";", "only standard WeChat package is launched");
            Contains(helper, "GetLaunchIntentForPackage(WeChatPackageName)", "uses installed launcher intent, no custom URL scheme or guessed appid");
            Contains(helper, "launch.AddFlags(ActivityFlags.NewTask);", "launch is valid from Activity context");
            Contains(helper, "StartActivity(launch);", "real Android handoff wired");
            var start = gacha.IndexOf("if (rule.GameKey == \"hsr\")", StringComparison.Ordinal);
            var end = gacha.IndexOf("var archiveImportsOnly", start, StringComparison.Ordinal);
            Check(start >= 0 && end > start, "HSR-specific UI block is present");
            var hsrBlock = gacha[start..end];
            Contains(hsrBlock, "OpenHsrOfficialMiniProgramQuery()", "handoff belongs to HSR page only");
            Check(gacha.IndexOf("OpenHsrOfficialMiniProgramQuery()", StringComparison.Ordinal) >= start && gacha.IndexOf("OpenHsrOfficialMiniProgramQuery()", StringComparison.Ordinal) < end, "no call from Genshin, ZZZ or Wuwa blocks");
            NotContains(helper, "weixin://", "no fabricated mini-program deep link token");
            NotContains(helper, "&appid=", "no guessed mini-program appid");
        });

        run("R35 WeChat handoff: only the public mini-program name is copied and package visibility is scoped to WeChat", () =>
        {
            var helper = Source("src/CheckinHub.Android/MainActivity.WeChatMiniProgram.cs");
            var manifest = Source("src/CheckinHub.Android/Properties/AndroidManifest.xml");
            Contains(helper, "private const string HsrOfficialWeChatMiniProgram = \"崩坏星穹铁道官方\";", "official CN mini-program keyword as publicly reported");
            Contains(helper, "ClipData.NewPlainText(\"星铁官方小程序口令\", HsrOfficialWeChatShareCode)", "clipboard gets the user-provided public mini-program share code only");
            Contains(helper, "HsrOfficialWeChatShareCode = \"#小程序://星穹铁道/LISjIvWkaQIFzwg\"", "exact user-provided share code");
            Contains(helper, "catch (Exception)", "clipboard or launcher failure does not crash or erase records");
            Contains(helper, "没有检测到微信", "missing WeChat gets actionable user-facing message");
            Contains(helper, "try\n        {\n            var launch", "launcher resolution guarded");
            Contains(manifest, "<package android:name=\"com.tencent.mm\" />", "Android 11+ can resolve installed WeChat launcher");
            NotContains(manifest, "<uses-permission", "no new runtime permission is required for handoff");
            NotContains(manifest, "QUERY_ALL_PACKAGES", "package visibility widened only to WeChat");
            foreach (var forbidden in new[] { "HttpClient", "WebView", "CookieManager", "GetCookie", "authkey", "stoken", "StartWuwaCloudImport", "StartHsrCloudImport" })
                NotContains(helper, forbidden, "handoff never touches credentials, network or cloud capture: " + forbidden);
        });

        run("R35 WeChat handoff: UI states scope honestly and does not claim automatic import or full history", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            foreach (var token in new[] { "去微信查询跃迁记录", "崩坏星穹铁道官方", "复制官方小程序口令并直接打开微信", "微信没有提供从外部应用直接唤起它的公开接口", "还需要你在微信里粘贴一次", "只提供查询入口，不会自动导入记录", "小程序只展示五星统计，不是完整逐抽历史" })
                Contains(gacha, token, "HSR WeChat handoff guidance");
            NotContains(gacha, "自动导出小程序", "does not promise unavailable mini-program export");
            NotContains(gacha, "自动读取小程序", "does not claim reading another app data");
        });
    }
}
