using System.Security.Cryptography;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using CheckinHub.Core.Updates;

namespace CheckinHub.Tests;

/// <summary>v3.3：品牌/app 图标、纯本地背景与板块透明度、醒目风控人工验证、崩铁/鸣潮详细导入引导、Gitee 直连更新回退。</summary>
internal static class Round18AppearanceGuideTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected " + expected + ", got " + actual); }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }
    private static CheckinOutcome Outcome(bool success, bool risk = false, bool upstream = false) => new()
    {
        Game = "原神", Role = "Traveler", Success = success, AlreadySigned = false, Message = success ? "完成" : "未完成",
        RequiresVerification = risk, UpstreamVerificationBlocked = upstream,
    };

    private static readonly string DirectFeed = """
{
  "schema": 1, "version": "3.3", "tag": "v3.3",
  "title": "CheckinHub v3.3 · test", "notes": "direct feed notes",
  "apk": "CheckinHub-3.3.apk",
  "apkUrl": "https://gitee.com/whyatt/checkin-hub/releases/download/v3.3/CheckinHub-3.3.apk",
  "size": 22733533,
  "sha256": "07272622443634b8c0696b149baa3b72341cba6d05733c47067aecfcd8379477",
  "manifestUrl": "https://gitee.com/whyatt/checkin-hub/releases/download/v3.3/CheckinHub-update.json",
  "releaseUrl": "https://gitee.com/whyatt/checkin-hub/releases/tag/v3.3"
}
""";

    public static void Run(Action<string, Action> run)
    {
        run("R25 platform alert: only active platform verification/rate limits alert; manual successful check-in clears the block without washing caches", () =>
        {
            var now = new DateTimeOffset(2027, 1, 2, 9, 0, 0, TimeSpan.FromHours(8));
            var ledger = new RefreshHealthLedger();
            ledger.RecordInfo(new[] { new GameInfoSnapshot { AccountId = "risk", Community = Community.MiHoYo, State = InfoState.VerificationRequired, Error = "米游社触发安全验证 retcode 1034" } }, now);
            ledger.RecordBattle(new[] { new BattleRecordSnapshot { AccountId = "net", Community = Community.MiHoYo, State = InfoState.Error, Error = "读取超时" } }, now);
            ledger.RecordValidation("login", false, true, "登录状态已过期", now);
            ledger.RecordInfo(new[] { new GameInfoSnapshot { AccountId = "plain", Community = Community.MiHoYo, State = InfoState.Error, Error = "上游返回未知错误" } }, now);
            var alerts = ledger.ActivePlatformAlerts(now);
            Equal(1, alerts.Count, "only risk account alerts"); Equal("risk", alerts[0].AccountId, "exact risk account");
            Check(ledger.ActivePlatformAlerts(now.AddHours(6)).Count == 0, "alerts stop when conservative cooldown ends");
            Check(ledger.IsCoolingDown("risk", now.AddHours(5)), "risk account still cooling");
            ledger.RecordCheckin("risk", new[] { Outcome(true) }, now.AddMinutes(5));
            Equal(0, ledger.ActivePlatformAlerts(now.AddMinutes(5)).Count, "successful official manual checkin clears alert");
            Check(!ledger.IsCoolingDown("risk", now.AddMinutes(5)), "manual success clears only the platform block");
            Equal(RefreshFailureKind.None, ledger.For("risk").LastFailureKind, "risk kind cleared");
            Check(!ledger.For("risk").LastInfoSuccessAt.HasValue, "clearing risk does not falsify info success timestamp");
            Check(ledger.IsCoolingDown("login", now.AddHours(5)), "login expiry cooldown is independent");
            ledger.RecordCheckin("net", new[] { Outcome(true) }, now.AddMinutes(5));
            Equal(0, ledger.ActivePlatformAlerts(now.AddMinutes(5)).Count, "manual success leaves no active alert and unrelated accounts never alert");
            var riskLedger = new RefreshHealthLedger();
            riskLedger.RecordCheckin("blocked", new[] { Outcome(false, upstream: true) }, now);
            Equal(1, riskLedger.ActivePlatformAlerts(now).Count, "upstream risk block feeds alert");
            riskLedger.RecordCheckin("blocked", new[] { Outcome(false, risk: true) }, now.AddMinutes(1));
            Check(riskLedger.ActivePlatformAlerts(now.AddMinutes(1)).Count == 1, "still blocked remains prominent");
        });

        run("R25.1 Abyss header icon: wide gamepad silhouette gets optically larger 38dp glyph in the same 44dp box; other section icons stay 28dp", () =>
        {
            var hierarchy = Source("src/CheckinHub.Android/Ui/Hierarchy.cs");
            Has(hierarchy, "var sectionGlyphDp = iconRes == Resource.Drawable.ic_gamepad ? 38 : 28;", "gamepad-specific optical size only");
            Has(hierarchy, "UiKit.Icon(context, iconRes, sectionGlyphDp, accent)", "shared icon uses resolved glyph size");
            Has(hierarchy, "new FrameLayout.LayoutParams(UiKit.Dp(sectionGlyphDp), UiKit.Dp(sectionGlyphDp))", "ImageView box matches glyph size so it neither shrinks nor clips");
            Has(hierarchy, "new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44))", "outer 44dp badge unchanged");
            Check(38 > 28 && 38 <= 44, "38dp glyph fits inside 44dp badge");
        });

        run("R25 Gitee direct feed: schema 1 metadata parses, rejects lookalikes/mismatch/malformed, newer code stays monotonic", () =>
        {
            var r = UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed, "3.2.01");
            Check(r.Update != null && r.Error.Length == 0, "direct release parsed");
            Equal(UpdateFeedKind.Gitee, r.Update!.Source, "direct feed is Gitee source"); Equal("v3.3", r.Update.Tag, "tag");
            Equal("CheckinHub-3.3.apk", r.Update.Apk!.Name, "apk"); Equal(22733533L, r.Update.Apk.Size, "size");
            Equal("https://gitee.com/whyatt/checkin-hub/releases/download/v3.3/CheckinHub-update.json", r.Update.IntegrityUrl, "manifest");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed, "3.3").UpToDate, "same version is current");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed, "3.3.01").UpToDate, "newer installed is not downgraded");
            foreach (var bad in new[] { "<html>403</html>", "[]", "{}" }) Check(UpdateFeedParser.ParseGiteeDirectFeed(bad, "3.2.01").Update == null, "bad feed rejected");
            var mismatch = UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed.Replace("\"version\": \"3.3\"", "\"version\": \"3.4\""), "3.2.01");
            Check(mismatch.Update == null && mismatch.Error.Length > 0, "version/tag mismatch rejected");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed.Replace("https://gitee.com/whyatt/checkin-hub/releases/download/v3.3/CheckinHub-3.3.apk", "https://gitee.com.evil.example/app.apk"), "3.2.01").Update == null, "lookalike APK host rejected");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed.Replace("https://gitee.com/whyatt/checkin-hub/releases/download/v3.3/CheckinHub-3.3.apk", "https://github.com/Read-More-Books/CheckinHub/releases/download/v3.3/CheckinHub-3.3.apk"), "3.2.01").Update == null, "GitHub URL cannot masquerade as Gitee direct");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed.Replace("https://gitee.com/whyatt/checkin-hub/releases/download/v3.3/CheckinHub-update.json", "https://evil.example/CheckinHub-update.json"), "3.2.01").Update == null, "external manifest rejected");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed.Replace("\"schema\": 1", "\"schema\": 2"), "3.2.01").Update == null, "unknown schema rejected");
            Check(UpdateFeedParser.ParseGiteeDirectFeed(DirectFeed.Replace("\"size\": 22733533", "\"size\": 0"), "3.2.01").Update == null, "missing size rejected");
        });

        run("R25 updater wiring: Gitee API -> Gitee raw direct feed -> GitHub only last; transport abort is explained and manual browser uses Gitee", () =>
        {
            var updater = Source("src/CheckinHub.Android/Platform/AutoUpdater.cs");
            var check = updater.IndexOf("public static async Task<UpdateCheckResult> CheckAsync", StringComparison.Ordinal);
            var api = updater.IndexOf("CheckGiteeAsync(currentVersion, cancellationToken)", check, StringComparison.Ordinal);
            var direct = updater.IndexOf("CheckGiteeDirectFeedAsync(currentVersion, cancellationToken)", check, StringComparison.Ordinal);
            var github = updater.IndexOf("CheckGitHubAsync(currentVersion, cancellationToken)", check, StringComparison.Ordinal);
            Check(check > 0 && api > check && direct > api && github > direct, "new resolver order is Gitee API, Gitee raw feed, GitHub last");
            Has(updater, "UpdateFeedParser.ParseGiteeDirectFeed(body, currentVersion)", "Android uses pure tested parser");
            Has(updater, "catch (HttpRequestException ex)", "transport message preserved"); Has(updater, "连不上 GitHub 备用源（{ApiHost}:443）：{ex.Message}", "actionable GitHub abort copy");
            Has(updater, "Gitee 上的版本有误", "does not blame Gitee release for GitHub outage");
            Has(updater, "UpdateFeedParser.GiteeDirectFeedUrl", "direct feed URL comes from Core");
            var feed = Source("src/CheckinHub.Core/Updates/GiteeDirectFeed.cs"); Has(feed, "/raw/master/docs/update/latest.json", "stable master raw pointer");
            Has(feed, "UpdateIntegrityParser.ManifestAssetName", "manifest name enforced"); Has(feed, "CompareVersions(version, currentVersion) <= 0", "no downgrade");
        });

        run("R25 branding: sidebar/rail/drawer icons use new Mossletter v5 PNG, codenames replaced by CheckinHub, setting stays after theme or slider recreation", () =>
        {
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs"); var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            Equal(3, shell.Split("logo.SetImageResource(Resource.Drawable.app_icon)", StringSplitOptions.None).Length - 1, "three drawer/rail/sidebar logos");
            HasNot(shell, "· 青笺苔墨", "old codename removed from both sidebar and drawer footers"); HasNot(pages, "Aurora Daymark", "old settings footer removed");
            Equal(2, shell.Split("· CheckinHub", StringSplitOptions.None).Length - 1, "sidebar/drawer footer use app English name"); Has(pages, "· CheckinHub", "settings footer uses app English name");
            var icon = Path.Combine(Root(), "src", "CheckinHub.Android", "Resources", "drawable-nodpi", "app_icon.png"); var bytes = File.ReadAllBytes(icon);
            Equal("309003b597fd9dff063ef21d4edc1e658a9508edaf9aa9a1138621710cd50d38", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), "app_icon is regenerated v5 double-slip checkmark, not legacy glyph");
            Check(bytes.Length > 10000 && bytes.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "valid 256px PNG mastership");
            var main = Source("src/CheckinHub.Android/MainActivity.cs"); int load = main.IndexOf("LoadAppearancePreferences();", StringComparison.Ordinal), pal = main.IndexOf("Palette.SetAppearance(_panelOpacityPercent, _backdropSoftnessPercent)", StringComparison.Ordinal); Check(load > 0 && pal > load, "preferences loaded before palette");
            Has(main, "_page = _reopenSettingsAfterRecreate ? AppPage.Settings : AppPage.Overview;", "only controlled recreation returns settings"); Has(main, "_reopenSettingsAfterRecreate = false;", "cold start does not stick to settings");
            var app = Source("src/CheckinHub.Android/MainActivity.Appearance.cs"); Has(app, "_reopenSettingsAfterRecreate = true;", "commit sets one-shot flag");
            Has(main, ".PutInt(\"panel_opacity\", _panelOpacityPercent)!", "opacity persisted in app preferences"); Has(main, ".PutInt(\"backdrop_softness\", _backdropSoftnessPercent)!", "softness persisted");
        });

        run("R25 local wallpaper: only SAF image read into normalized private file, atomic replace, no upload/network, same data directory survives update, reset clears copy", () =>
        {
            var app = Source("src/CheckinHub.Android/MainActivity.Appearance.cs"); var main = Source("src/CheckinHub.Android/MainActivity.cs"); var picker = Source("src/CheckinHub.Android/MainActivity.GachaFile.cs");
            Has(app, "Path.Combine(_dataDirectory, \"appearance\", \"wallpaper.jpg\")", "private data path beside account store"); Has(main, "InitializeLocalBackgroundPath();", "initialize after private data dir");
            Has(app, "new Intent(Intent.ActionOpenDocument)", "system picker only"); Has(app, "intent.SetType(\"image/*\")", "image-only chooser"); Has(picker, "if (requestCode == LocalBackgroundRequestCode)", "activity result wired");
            Has(app, "await Task.Run(() => SaveNormalizedLocalBackground(uri, tmp));", "decode off UI thread"); Has(app, "if (memory.Length + read > MaxLocalBackgroundBytes)", "read cap enforced");
            Has(app, "const int MaxLocalBackgroundBytes = 24 * 1024 * 1024;", "24MB limit"); Has(app, "const int MaxLocalBackgroundEdge = 2560;", "edge normalization"); Has(app, "InSampleSize = sample", "bounded decode"); Has(app, "Bitmap.CompressFormat.Jpeg!", "re-encode strips metadata/alpha");
            Has(app, "File.Move(tmp, _backgroundPath, overwrite: true);", "atomic replacement after normalization"); Has(app, "if (!wasCustom && _panelOpacityPercent == 100) _panelOpacityPercent = 58;", "first custom background reveals it without changing existing users default");
            Has(app, "if (File.Exists(_backgroundPath)) File.Delete(_backgroundPath);", "reset removes only private copy");
            foreach (var forbidden in new[] { "HttpClient", "HttpUtil", "WebClient", "UploadFile", "Environment.GetExternalStorageDirectory", "MediaStore" }) HasNot(app, forbidden, "no upload or broad storage access");
            var aurora = Source("src/CheckinHub.Android/Ui/Views.cs"); Has(aurora, "BitmapFactory.DecodeFile(next)", "only local decode"); Has(aurora, "canvas.DrawBitmap(_backdrop, null, dest, _paper);", "static centerCrop paint"); Has(aurora, "canvas.DrawRect(0, 0, w, h, _paper);", "theme wash");
            HasNot(Source("src/CheckinHub.Core/Services/GachaArchive.cs"), "wallpaper", "gacha archive never mixes user wallpaper or credentials");
        });

        run("R25 panel freedom: opacity applies to major surfaces while controls/modals remain readable; default 100% matches original opaque appearance", () =>
        {
            var ui = Source("src/CheckinHub.Android/Ui/Ui.cs"); var views = Source("src/CheckinHub.Android/Ui/Views.cs"); var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            Has(ui, "public static float PanelOpacity { get; private set; } = 1f;", "default fully opaque"); Has(ui, "public static void SetAppearance(int panelOpacityPercent, int backdropSoftnessPercent)", "clamped setter");
            Has(ui, "public static Color SurfaceGlass => Alpha(Surface, PanelOpacity);", "glass surface"); Has(ui, "return RoundRect(Palette.SurfaceGlass, 18, Palette.LineTint", "GlassPanel uses opacity-aware fill"); Has(ui, "WithPanelOpacity(IsLight ? Color.Argb(248, 255, 253, 246)", "panel gradient fade"); Has(ui, "WithPanelOpacity(IsLight ? Color.Argb(250, 248, 243, 228)", "pulse gradient fade");
            Has(shell, "UiKit.RoundRect(Palette.Alpha(Palette.Bg2, Palette.PanelOpacity), 0, Palette.Line, 1)", "sidebars respect opacity"); Has(shell, "drawerBg.SetColor(Palette.SurfaceGlass);", "drawer respects opacity"); Has(shell, "paper.Background = UiKit.RoundRect(Palette.SurfaceGlass, 30", "dock glass");
            Has(Source("src/CheckinHub.Android/MainActivity.Banners.cs"), "Palette.Surface2Glass", "banner cards fade"); Has(Source("src/CheckinHub.Android/MainActivity.Gacha.cs"), "Palette.Surface2Glass", "gacha rows fade"); Has(views, "_cardBg.SetColor(Palette.SurfaceGlass);", "daily hero fades");
            var app = Source("src/CheckinHub.Android/MainActivity.Appearance.cs"); Has(app, "BuildSliderTitle(\"板块不透明度\", panelValue)", "opacity slider UI"); Has(app, "BuildSliderTitle(\"背景柔化（仅自定义背景）\", softValue)", "softness slider UI"); Has(app, "bar.StopTrackingTouch += (_, _) => CommitAppearanceFromControls();", "commit only on explicit slider release"); Has(app, "0% 完全透明", "range honestly described");
            Has(ui, "public static Color ModalStart => Pick", "modal palette stays opaque original"); HasNot(app, "Palette.SetAppearance(0", "no forced transparent default");
        });

        run("R25 risk UI wiring: persistent high-contrast banner at top of every page, official-app manual steps, explicit positive once only, network does not alert", () =>
        {
            var risk = Source("src/CheckinHub.Android/MainActivity.RiskAlert.cs"); var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs"); var info = Source("src/CheckinHub.Android/MainActivity.Info.cs"); var checkin = Source("src/CheckinHub.Android/MainActivity.Checkin.cs");
            Has(shell, "BuildRiskAlertBar();", "banner built in shell"); var riskAt = shell.IndexOf("_mainColumn.AddView(_riskAlertBar!", StringComparison.Ordinal); var slowAt = shell.IndexOf("_mainColumn.AddView(_slowStrip", StringComparison.Ordinal); Check(riskAt > 0 && slowAt > riskAt, "risk alert sits above ordinary strips in main content column"); Has(shell, "UpdateRiskAlert();", "refreshed after rebuild");
            Has(risk, "UiKit.Gradient(Palette.DangerStart, Palette.DangerEnd, 16, Palette.Amber, 1.8f)", "high-contrast danger fill with amber border"); Has(risk, "平台风控提示 · 请手动验证一次", "unmissable title"); Has(risk, "自动刷新与自动签到已暂停，不会自动弹验证或循环重试", "automatic pause honestly stated in banner");
            Has(risk, "打开 {community} 官方 App，进入这个账号，自己手动完成签到", "manual in official app instruction"); Has(risk, "由你亲自完成滑块/人机验证", "human challenge explicit"); Has(risk, "点下方「已手动验证，重试一次」。应用只发送这一次签到请求", "exactly one manual attempt explained");
            Has(risk, ".SetPositiveButton(\"已手动验证，重试一次\", (_, _) =>", "explicit positive confirmation"); Has(risk, "if (IsBusy)", "no overlapping request"); Has(risk, "_ = RunCheckinAsync(new[] { account }, \"人工确认后重试一次\", null, allowCoolingRetry: true);", "one existing lease-guarded manual path");
            Equal(1, risk.Split("allowCoolingRetry: true", StringSplitOptions.None).Length - 1, "only the positive handler sends"); Has(risk, "网络失败请稍后普通重试，无需做验证", "network separated");
            Has(info, "_root?.Post(() => UpdateRiskAlert());", "every RecordRefreshHealth update refreshes alert"); Has(checkin, "ShowRiskVerificationGuide(account);", "cooling account tap routes to manual guide");
        });

        run("R25 gacha guidance: HSR and WuWa get visible numbered detailed steps and truthful expiry/manual refresh boundaries, other games unaffected", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs"); var guide = Source("src/CheckinHub.Android/MainActivity.GachaGuide.cs");
            Has(gacha, "if (rule.GameKey is \"hsr\" or \"wuwa\")", "only the two requested games get detailed guide"); Has(gacha, "BuildGachaImportGuide(rule)", "guide wired in page"); Has(gacha, "链接有效期由库洛官方控制", "WuWa does not claim fixed 24h");
            foreach (var token in new[] { "崩铁抽卡链接 · 手把手导入", "鸣潮抽卡链接 · 手把手导入", "任意卡池的「跃迁」界面，点「历史记录」", "含有 authkey=", "常见 game_biz=hkrpg_cn", "点「使用分享链接」", "长按输入框选择粘贴", "点「读取到本机」", "星铁暂不支持登录直读", "通常约 24 小时有效（以官方实际为准）", "它不是可续期的账号绑定", "旧记录不会丢" }) Has(guide, token, "HSR guidance detail");
            foreach (var token in new[] { "进入「唤取」界面，点击记录入口「唤取记录」", "在唤取记录页点「分享」", "record_id=（约 32 位字母数字）", "player_id=（数字）", "server_id/svr_id", "鸣潮的链接输入框会直接显示", "点「读取到本机」", "一次会按全部卡池读取并合并到本机", "有效期和是否失效由库洛官方控制", "链接不会自动续期", "旧记录永久保留" }) Has(guide, token, "WuWa guidance detail");
            Has(guide, "if (!hsr && rule.GameKey != \"wuwa\") return new View(this);", "guide is game-specific only"); Has(guide, "读不到时先看这里", "troubleshooting included"); HasNot(guide, "保证自动更新", "no promise of perpetual renewal"); HasNot(gacha, "链接约 24 小时后过期。", "old generic fixed expiry line removed");
        });
    }
}
