namespace CheckinHub.Tests;

/// <summary>v2.1 青笺苔墨：来自参考图的纸面/植物配色、手机五栏导航、日签 hero、抽卡书签与月柱的结构契约。</summary>
internal static class Round15UiRedesignTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected " + expected + ", got " + actual); }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static void Has(string source, string token, string what) { Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")"); }
    private static void HasNot(string source, string token, string what) { Check(!source.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")"); }

    public static void Run(Action<string, Action> run)
    {
        run("R21 Mossletter theme: warm rice paper, deep teal ink and botanical accents replace neon Aurora tokens", () =>
        {
            var ui = Source("src/CheckinHub.Android/Ui/Ui.cs");
            var colors = Source("src/CheckinHub.Android/Resources/values/colors.xml");
            foreach (var token in new[]
            {
                "Pick(\"#0B1715\", \"#F4EFE4\")", "Pick(\"#12241F\", \"#FFFDF8\")", "Pick(\"#F1F5ED\", \"#1E302B\")",
                "Pick(\"#82DCC8\", \"#0E6F65\")", "Pick(\"#8DCBDD\", \"#2A6D86\")", "Pick(\"#E7C783\", \"#8C5E1A\")",
                "Pick(\"#F0A69D\", \"#A25258\")", "Pick(\"#56D5BE\", \"#1B7D71\")", "Pick(\"#2BB09D\", \"#0A5C54\")",
            }) Has(ui, token, "paper/ink semantic token retained");
            Has(colors, "<color name=\"bg_light\">#F4EFE4</color>", "native light window matches paper");
            Has(colors, "<color name=\"bg_dark\">#0B1715</color>", "native dark window matches forest");
            Has(colors, "<color name=\"accent_light\">#0E6F65</color>", "native accent matches deep teal");
            Has(ui, "public static Typeface Serif(bool bold = true)", "serif display helper exists");
            Has(Source("src/CheckinHub.Android/MainActivity.Pages.cs"), "UiKit.Serif(true)", "page titles use serif display");
            Has(ui, "Palette.IsLight) panel.Elevation = Dpf(1.2f);", "only light paper cards get a light elevation");
            Has(ui, "public static Color WarmLeaf", "botanical warm leaf is distinct from semantic warning");
            var botanical = Source("src/CheckinHub.Android/Ui/Botanical.cs");
            foreach (var token in new[] { "RadialGradient", "DrawPaper", "DrawLeaf", "DrawSprig", "public sealed class SprigView", "new Path()" })
                Has(botanical, token, "static botanical art implementation");
            foreach (var banned in new[] { "ValueAnimator", "HttpClient", "WebRequest", "BitmapFactory" })
                HasNot(botanical, banned, "background ornament is static and self-contained");
            Has(botanical, "ImportantForAccessibility = ImportantForAccessibility.NoHideDescendants;", "decorative sprig is hidden from screen readers");
            Has(botanical, "uint seed = 0x51A7u;", "paper fibers deterministic");
        });

        run("R21 phone IA: reference five destinations live in a floating bottom tray; secondary pages keep a drawer entry", () =>
        {
            var shell = Source("src/CheckinHub.Android/MainActivity.Shell.cs");
            foreach (var token in new[]
            {
                "(AppPage.Overview, Resource.Drawable.ic_overview, \"首页\")",
                "(AppPage.Banners, Resource.Drawable.ic_banner, \"卡池\")",
                "(AppPage.Gacha, Resource.Drawable.ic_gacha, \"抽卡记录\")",
                "(AppPage.Records, Resource.Drawable.ic_history, \"签到记录\")",
                "(AppPage.Settings, Resource.Drawable.ic_settings, \"设置\")",
            }) Has(shell, token, "five-tab destination");
            Has(shell, "var show = _layoutMode == ShellLayout.Compact && _modalOverlay.Visibility != ViewStates.Visible;", "nav hidden under modal and absent on tablet rail");
            Has(shell, "paper.Background = UiKit.RoundRect(Palette.SurfaceGlass, 30, Palette.LineStrong, 1);", "bottom tray is rounded ivory paper that optionally follows panel opacity");
            Has(shell, "if (Palette.IsLight) paper.Elevation = UiKit.Dpf(6);", "floating tray gets modest light elevation");
            Has(shell, "item.SetMinimumHeight(UiKit.Dp(54));", "tab hit height");
            Has(shell, "item.ContentDescription = active ? label + \"，当前页面\" : label;", "selected tab announced");
            Has(shell, "UiKit.RoundRect(Palette.AccentSoft, 999, Palette.AccentTint(56), 1)", "selected icon wash and outline");
            Has(shell, "UiKit.RoundRect(active ? Palette.Accent : Color.Transparent, 999)", "selected tab also gets a shape indicator not color-only");
            Has(shell, "if (page == AppPage.Overview && !wasOpen)", "tapping active Overview reveals secondary destinations unless the drawer was already open");
            Has(shell, "OpenDrawer();", "secondary pages still reachable");
            HasNot(shell, "BuildDockIconButton", "old checkin-only action dock removed");
            Equal(3, System.Text.RegularExpressions.Regex.Matches(shell, "_appbar.Visibility = ViewStates.Gone;").Count, "legacy appbar hidden in build/layout/update paths");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            Has(pages, "private View BuildHeaderMenuButton()", "inline header has round drawer entry");
            Has(pages, "button.ContentDescription = \"打开全部功能导航\";", "header menu description");
            Has(pages, "titleView.Typeface = UiKit.Serif(true);", "phone page title serif");
            Has(pages, "var compactHeader = _layoutMode == ShellLayout.Compact;", "compact action sizing separate from tablet");
            Has(pages, "refreshButton.SetIconOnly(true, \"刷新登录状态\");", "round refresh icon keeps full description");
            Has(pages, "stopButton.SetIconOnly(true, \"停止签到\");", "round stop icon keeps full description");
            Has(pages, "var header = BuildPageHeader(compactHeader ? \"签到首页\" : \"首页\", compactHeader ? compactSubtitle : subtitle, null, actions.ToArray());", "phone heading leads with check-in home page and a concise status line");
            Has(pages, "ShortStatusText().Split('·')[0].Trim()", "compact status line drops only the verbose last-check timestamp");
        });

        run("R21 daily hero: real settled/total in a gradient ring, dated week rhythm and all six states labelled", () =>
        {
            var views = Source("src/CheckinHub.Android/Ui/Views.cs");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var live = Source("src/CheckinHub.Android/MainActivity.OverviewLive.cs");
            Has(views, "public const int CardHeightDp = 280;", "hero has enough vertical space for ring and week strip");
            Has(views, "new SweepGradient(cx, cy,", "ring fill uses soft multistop watercolor gradient");
            Has(views, "canvas.DrawCircle(cx, cy, radius, _paint);", "track is drawn as a ring");
            Has(views, "360f * Math.Clamp(_ratio, 0f, 1f)", "arc length equals actual settled ratio");
            Has(views, "Math.Round(Math.Clamp(_ratio, 0f, 1f) * 100f)", "percentage derived from same displayed ratio");
            Has(views, "_displayedCount = (int)Math.Round(Math.Clamp(_ratio, 0f, 1f) * stats.Settled);", "large count follows ring animation");
            Has(views, "var weekStart = today.AddDays(-todayIndex);", "dated rhythm uses actual Monday week");
            Has(views, "var isFuture = date > today;", "future dates never claimed complete");
            foreach (var label in new[] { "\"未到\"", "\"签到中\"", "\"已完成\"", "\"未完成\"", "\"待签到\"", "\"无记录\"" })
                Has(views, label, "week rhythm textual state");
            Has(views, "ContentDescription = overall + \"。本周签到：\" + string.Join(\"，\", parts);", "hero accessible description includes totals and states");
            Has(live, "if (_layoutMode == ShellLayout.Compact)", "compact header adaptation present");
        });

        run("R21 gacha design keeps official art: four pastel bookmarks, tinted metric mini-cards and official five-star rows", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "\"genshin\" => Palette.Accent,", "moss bookmark");
            Has(gacha, "\"hsr\" => Palette.Info,", "dusty blue bookmark");
            Has(gacha, "\"zzz\" => Palette.Violet,", "wisteria bookmark");
            Has(gacha, "\"wuwa\" => Palette.Coral,", "rose bookmark");
            Has(gacha, "tile.AddView(new GameIconView(this, key, 42), new LinearLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)));", "official game app art remains focal object");
            Has(gacha, "intro.AddView(new GameIconView(this, rule.GameKey, 44),", "import panel still official art");
            Has(gacha, "top.AddView(new GameIconView(this, rule.GameKey, 62),", "overview still official art");
            HasNot(gacha, "GachaGameIconRes", "no redrawn replacement for game identity");
            Has(gacha, "tile.Background = UiKit.Ripple(active", "bookmark selection uses ripple");
            Has(gacha, "UiKit.RoundRect(Palette.Alpha(tint, 0.085f), 16, Palette.Alpha(tint, 0.20f), 1);", "six metrics use paper-tinted cards");
            Has(gacha, "var officialArt = TryGachaOfficialArt(summary.GameKey, hit.Name, hit.ResourceId, 64,", "recent five-stars remain official-art first and identity-aware");
            Has(gacha, "row.Background = UiKit.RoundRect(Palette.Surface2Glass, 16, Palette.LineTint(26), 1);", "each red-letter row is a separate warm-paper card that optionally follows panel opacity");
            Has(gacha, "var hitArt = TryGachaOfficialArt(gameKey, hit.Name, hit.ResourceId, recentArtDp,", "per-pool recents still use enlarged official thumbnails keyed by stable ID");
        });

        run("R21 month chart: zero stays zero, bars proportional to real totals, top counts and all-months fallback retained", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var chart = Source("src/CheckinHub.Android/Ui/GachaMonthChartView.cs");
            Has(gacha, "if (!canFoldMonths || !_gachaShowAllMonths)", "vertical chart when six or fewer months exist or all months are collapsed");
            Has(gacha, "chart.SetData(months);", "chart consumes existing summary months");
            Has(gacha, "var bar = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(17), 10);", "long expanded history retains compact horizontal detail");
            Has(chart, "public const int HeightDp = 182;", "chart height bounded");
            Has(chart, "var max = Math.Max(1, _months.Max(m => m.Total));", "zero-safe normalization");
            Has(chart, "var fraction = Math.Clamp(m.Total / (float)max, 0f, 1f);", "bar height proportional");
            Has(chart, "if (m.Total > 0)", "zero months do not fabricate bars");
            Has(chart, "Palette.Alpha(Palette.Info, Palette.IsLight ? 0.62f : 0.72f)", "two-tone teal-to-blue watercolor bars");
            Has(chart, "★{m.TopCount", "top-rarity count still shown with month");
            Has(chart, "new LinearGradient(0, barTop, 0, bottom,", "API-safe gradient constructor");
            Has(chart, "ContentDescription = _months.Count == 0", "chart has text alternative");
            HasNot(chart, "ValueAnimator", "chart is static, respects motion settings by never animating");
        });

        run("R21 settings anchors: active capsule gets dark teal fill, white ink and current-state announcement", () =>
        {
            var nav = Source("src/CheckinHub.Android/MainActivity.SettingsNav.cs");
            Has(nav, "UiKit.Gradient(Palette.PrimaryStart, Palette.PrimaryEnd, 999, Palette.Alpha(Color.White, 0.12f), 1)", "active anchor is deep-teal filled capsule");
            Has(nav, "UiKit.RoundRect(Palette.InputBg, 999, Palette.LineTint(48), 1)", "inactive anchors stay warm outlined pills");
            Has(nav, "labels[i].SetTextColor(active ? Palette.AccentInk : Palette.Text2);", "active text contrast changes with fill");
            Has(nav, "chip.ContentDescription = itemLabel(i) + (active ? \"，当前分类\" : \"，滚动到此分类\");", "anchor state is screen-reader visible");
            Has(nav, "Select(targetIndex);", "tap updates active state before jumping");
            Has(nav, "Select(0);", "initial anchor selected after layout");
            Has(nav, "JumpToSettingsGroup(target);", "existing scroll behavior retained");
        });
    }
}