using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.4：抽卡图鉴真实身份（resourceId 优先）与读取/记录两页的回归。</summary>
internal static class Round20GachaArtAndTabsTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what) { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected " + expected + ", got " + actual); }
    private static string Root()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++) root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
    private static string Source(string relative) => File.ReadAllText(Path.Combine(Root(), relative.Replace('/', Path.DirectorySeparatorChar))).Replace("\r\n", "\n");
    private static string AssetDir() => Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items");
    private static string Sha256File(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    private static string Slice(string text, string startMarker, string endMarker)
    {
        var start = text.IndexOf(startMarker, StringComparison.Ordinal);
        Check(start >= 0, "missing source marker: " + startMarker);
        var end = text.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Check(end > start, "missing source end marker: " + endMarker);
        return text[start..end];
    }
    private static void Has(string text, string fragment, string what) => Check(text.Contains(fragment, StringComparison.Ordinal), what + ": " + fragment);

    public static void Run(Action<string, Action> run)
    {
        run("R28 WuWa art: screenshot identities, corrected adjacent roster and top weapons resolve by resourceId to verified official art", () =>
        {
            // 资产 SHA-256 同时锁定正确身份与来源：来自 4.0 资源快照，而不是旧 Wiki 的错误 name/contentUrl 配对。
            var cases = new[]
            {
                ("绯雪", "1108", "wuwa_1108", "a220d2ef9cbaf60bfc6bfb4d56843455a521b886a1cc311676b2dc72049a8a77"),
                ("陆·赫斯", "1510", "wuwa_1510", "425c0438d5ab3301f1df1024845bb5969dcdb199f7aedae947975edc67319f55"),
                ("洛瑟菈", "1109", "wuwa_1109", "9cb5580d9feab6547521927eb92f3a1c56ad7f189f88bd355ab3c971961200a4"),
                ("忌炎", "1404", "wuwa_1404", "882823f2f0c688bd9462e44acc318d86ee03cd93ecf12f8505e027a5437b18e2"),
                ("卡卡罗", "1301", "wuwa_1301", "b5b77668d66de0b7a9e77385fe20f05be869f30606c80148fff06968cc24ba27"),
                ("穗穗", "1110", "wuwa_1110", "a06262ae0b37714b9aa7aec0360f3618be04afe6c2c4b65a7ecd887198106434"),
                ("露西", "1511", "wuwa_1511", "e2d2cdd337feed3342c796ec2c27a20795c501ad9291a28a8e4db02c43fc0d26"),
                ("停驻之烟", "21030015", "wuwa_21030015", "65b888fe54a7ea3151ca002329f9af2ca5750d2e9f0ace1cc154a8bd978c91c0"),
                ("相位涟漪", "21030045", "wuwa_21030045", "5aa70e8c80a32fd409f519b025c6bcb5da6ea98b52f9d76348b2ab1509342daf"),
                ("存帧", "21050086", "wuwa_21050086", "0a9f5a8ca019108a764a3c48209614952f5126d92d38020726a49e30ecdc1b0b"),
                ("千古洑流", "21020015", "wuwa_21020015", "b04b9785c826e7c0a6d103ce2f2957b85949a53728511d46586658b79488d259"),
                ("达妮娅", "1211", "wuwa_1211", "0ea0eac4dc0233c305963964c543b2f85efd193493205bbef7c6049b269b65a6"),
                ("西格莉卡", "1412", "wuwa_1412", "823cb682ec84807b0b801149fa47a1a74cf92c7c79ccda931df3195f22aa158c"),
                ("喵呜", "21030086", "wuwa_21030086", "4a0275da0737225e91c8a807e8400f8f4d5b948c9da7723989ef3877fb1ff972"),
                ("魇欲", "21050126", "wuwa_21050126", "c63c7e02d8bf48c753c65278af5f56c063a8de563bed83fff0935066f4006c18"),
                ("投影·桃夭灼灼", "80080007", "wuwa_80080007", "ac4e9256d222b002aacb80d04376c7c75657cdb35ac6543f214a5593ddcec280"),
            };
            foreach (var (name, rid, asset, hash) in cases)
            {
                Equal(asset, GachaOfficialIconCatalog.Find("wuwa", name, rid), "stable resourceId lookup: " + name);
                Equal(asset, GachaOfficialIconCatalog.Find("wuwa", name), "legacy unique-name fallback: " + name);
                Equal("gacha-items/" + asset + ".webp", GachaOfficialIconCatalog.AssetPath("wuwa", name, rid), "asset path for " + name);
                Equal(hash, Sha256File(Path.Combine(AssetDir(), asset + ".webp")), "verified art bytes for " + name);
            }
            Equal("wuwa_1404", GachaOfficialIconCatalog.Find("wuwa", "忌炎"), "Jiyan must not resolve to Calcharo art from the old catalog");
            Check(GachaOfficialIconCatalog.Find("wuwa", "忌炎") != GachaOfficialIconCatalog.Find("wuwa", "卡卡罗"), "Jiyan and Calcharo are distinct identities");
        });

        run("R28 miHoYo audit: official ZZZ name corrected to 星韵流彩, raw spelling only an alias; verified punctuation variants resolve exactly", () =>
        {
            Equal("zzz_w_003", GachaOfficialIconCatalog.Find("zzz", "星韵流彩"), "official 3.4 name and oracle agree on 星韵流彩");
            Equal("zzz_w_003", GachaOfficialIconCatalog.Find("zzz", "星韵流转"), "raw Wiki spelling is retained only as a compatibility alias");
            Check(GachaOfficialIconCatalog.Find("zzz", "星韵流彩") != GachaOfficialIconCatalog.Find("zzz", "霰落星殿"), "corrected title does not collide with another weapon");
            foreach (var (legacy, target) in new[] { ("开拓者 - 同谐", "hsr_c_074"), ("开拓者 - 存护", "hsr_c_075"), ("开拓者 - 毁灭", "hsr_c_076") })
                Equal(target, GachaOfficialIconCatalog.Find("hsr", legacy), "HSR Oracle dash/spacing variant shares the verified icon: " + legacy);
            foreach (var (variant, target) in new[] { ("旅行者（冰）", "genshin_c_015"), ("旅行者（火）", "genshin_c_074"), ("旅行者（水）", "genshin_c_075"), ("旅行者（草）", "genshin_c_076"), ("旅行者（雷）", "genshin_c_077"), ("旅行者（岩）", "genshin_c_078"), ("旅行者（风）", "genshin_c_079") })
                Equal(target, GachaOfficialIconCatalog.Find("genshin", variant), "Genshin traveler form uses its verified elemental icon: " + variant);
        });
        run("R28 identity first: official ID wins over bad display name, unknown IDs never name-guess, ambiguous Rover names need ID", () =>
        {
            Equal("wuwa_1108", GachaOfficialIconCatalog.Find("wuwa", "完全错误的展示名", " 1108 "), "valid ID is authoritative and trimmed");
            Equal("wuwa_1108", GachaOfficialIconCatalog.Find("wuwa", null, "1108"), "valid ID alone is enough");
            Check(GachaOfficialIconCatalog.Find("wuwa", "绯雪", "999999") is null, "unknown ID never falls back to a valid name");
            Check(GachaOfficialIconCatalog.Find("wuwa", "绯雪", "98") is null, "four-star or made-up ID does not borrow five-star art");
            Equal("wuwa_1108", GachaOfficialIconCatalog.Find(" WUWA ", "绯雪", ""), "missing ID uses exact normalized name");
            Equal("wuwa_1108", GachaOfficialIconCatalog.Find("wuwa", " 绯 雪 ", null), "legacy name trims whitespace");
            Equal("wuwa_1510", GachaOfficialIconCatalog.Find("wuwa", "陆•赫斯"), "legacy bullet forms normalize");
            Check(GachaOfficialIconCatalog.Find("wuwa", "绯") is null, "partial names never guess");
            Check(GachaOfficialIconCatalog.Find("genshin", "绯雪", "1108") is null, "resourceId is only honored for WuWa; cross-game names stay unknown");
            foreach (var rover in new[] { "漂泊者·导电", "漂泊者·气动", "漂泊者·衍射", "漂泊者·湮灭" })
                Check(GachaOfficialIconCatalog.Find("wuwa", rover) is null, "same-name multi-form is ambiguous without ID: " + rover);
            foreach (var (rid, expected) in new[] { ("1309", "wuwa_1309"), ("1310", "wuwa_1310"), ("1406", "wuwa_1406"), ("1408", "wuwa_1408"), ("1501", "wuwa_1501"), ("1502", "wuwa_1502"), ("1604", "wuwa_1604"), ("1605", "wuwa_1605") })
                Equal(expected, GachaOfficialIconCatalog.Find("wuwa", "漂泊者·导电", rid), "Rover art chosen by ID: " + rid);
            Check(!File.ReadAllBytes(Path.Combine(AssetDir(), "wuwa_1309.webp")).SequenceEqual(File.ReadAllBytes(Path.Combine(AssetDir(), "wuwa_1310.webp"))), "two Rover forms have distinct official icons");
        });

        run("R28 analyzer keeps each five-star resourceId through pool stats and recent-gold view model", () =>
        {
            Equal("", new GachaFiveStarRecord().ResourceId, "new field is backward-compatible for old summaries");
            var data = new GachaStoredData
            {
                GameKey = "wuwa", Uid = "100000001", UpdatedAt = DateTimeOffset.Parse("2026-12-20T12:00:00+08:00"),
                Records = new List<GachaRecord>
                {
                    new() { PoolType = "1", Name = "忌炎", ItemType = "角色", Rank = 5, Time = "2026-12-01 10:00:00", ResourceId = "1404", Uid = "100000001" },
                    new() { PoolType = "1", Name = "绯雪", ItemType = "角色", Rank = 5, Time = "2026-12-02 10:00:00", ResourceId = "1108", Uid = "100000001" },
                    new() { PoolType = "2", Name = "停驻之烟", ItemType = "武器", Rank = 5, Time = "2026-12-03 10:00:00", ResourceId = "21030015", Uid = "100000001" },
                },
            };
            var summary = GachaAnalyzer.BuildSummary("wuwa", data);
            Equal("1108", summary.RecentFiveStars.Single(hit => hit.Name == "绯雪").ResourceId, "recent gold carries ID");
            Equal("21030015", summary.Pools.Single(pool => pool.PoolType == "2").FiveStars.Single().ResourceId, "per-pool hit carries ID");
            foreach (var hit in summary.RecentFiveStars)
                Check(GachaOfficialIconCatalog.Find("wuwa", hit.Name, hit.ResourceId) != null, "every top hit resolves to audited art: " + hit.Name);
        });

        run("R28 packaged inventory: all-rarity artwork bundled by stable ID and unique official names", () =>
        {
            Equal(195, GachaOfficialIconCatalog.WuwaCount, "verified WuWa snapshot: 55+12 roles and 56+46+26 weapons across fifth/fourth/third rarity");
            Equal(187, GachaOfficialIconCatalog.WuwaNameFallbackCount, "only one-to-one names are legacy fallback keys; eight Rover-form entries are ambiguous");
            var ids = GachaOfficialIconCatalog.WuwaAssetIds.ToList();
            Equal(195, ids.Distinct(StringComparer.Ordinal).Count(), "no duplicate packaged logical IDs");
            foreach (var id in ids)
            {
                Check(id.StartsWith("wuwa_", StringComparison.Ordinal) && id.Length >= 7 && id[5..].All(char.IsAsciiDigit), "ID-derived asset name: " + id);
                var path = Path.Combine(AssetDir(), id + ".webp");
                Check(File.Exists(path), "catalogued asset exists: " + id);
                var bytes = File.ReadAllBytes(path);
                Check(bytes.Length > 1000 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P', "real nonempty WebP asset: " + id);
            }
            var files = Directory.GetFiles(AssetDir(), "*.webp").Select(Path.GetFileNameWithoutExtension).ToList();
            Equal(1558, files.Count, "complete audited inventory: 1066 prior entries plus 492 low-rarity assets");
            Equal(195, files.Count(name => name!.StartsWith("wuwa_", StringComparison.Ordinal) && !name.StartsWith("wuwa_c_", StringComparison.Ordinal) && !name.StartsWith("wuwa_w_", StringComparison.Ordinal)), "WuWa only uses new ID names");
            Equal(0, files.Count(name => name!.StartsWith("wuwa_c_", StringComparison.Ordinal) || name.StartsWith("wuwa_w_", StringComparison.Ordinal)), "mislabeled old WuWa artifacts are no longer packaged");
            Equal(376, files.Count(name => name!.StartsWith("genshin_", StringComparison.Ordinal)), "Genshin includes 4-star characters and 4/3-star weapons");
            Equal(273, files.Count(name => name!.StartsWith("hsr_", StringComparison.Ordinal)), "HSR includes 4-star characters and 4/3-star light cones");
            Equal(171, files.Count(name => name!.StartsWith("zzz_", StringComparison.Ordinal)), "ZZZ includes A-rank agents and A/B-rank W-engines");
            Check(ids.All(id => files.Contains(id)), "every catalogued ID is present in packaged files");
        });

        run("R28 pagination wiring: four-game selector owns exactly two primary tabs; reading controls and analysis panels are mutually exclusive", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Has(gacha, "private enum GachaInfoTab { Read, Results }", "explicit read/official/results state");
            Has(gacha, "private GachaInfoTab _gachaInfoTab = GachaInfoTab.Read;", "first launch starts on reading");
            var builder = Slice(gacha, "private View BuildGachaInfoTabs", "private void BuildGachaPage");
            Has(builder, "AddTab(GachaInfoTab.Read, \"读取记录\", Resource.Drawable.ic_refresh, true);", "read tab label");
            Has(builder, "AddTab(GachaInfoTab.Results, \"记录与分析\", Resource.Drawable.ic_history, false);", "results tab label");
            Has(builder, "active ? ButtonKind.Primary : ButtonKind.Secondary", "selected tab is visually distinct");
            Has(builder, "button.Selected = active;", "selected state exposed to accessibility");
            Has(builder, "button.ContentDescription = label + (active ? \"，当前选中\" : \"\");", "selected state has text equivalent");
            Has(builder, "if (_gachaFetching || _gachaInfoTab == tab) return;", "no repeated render on active tab and no switching while fetching");
            Has(builder, "_gachaInfoTab = tab;\n                JumpToGachaTop();", "manual tab switch shows its own content at top");
            var page = Slice(gacha, "private void BuildGachaPage", "private View BuildGachaMetricTile");
            var selector = page.IndexOf("BuildGachaGameSelector()", StringComparison.Ordinal);
            var tabs = page.IndexOf("BuildGachaInfoTabs(rule)", StringComparison.Ordinal);
            var read = page.IndexOf("if (_gachaInfoTab == GachaInfoTab.Read)", StringComparison.Ordinal);
            var results = page.IndexOf("else if ((summary != null && summary.Pools.Count > 0)", StringComparison.Ordinal);
            Check(selector > 0 && tabs > selector && read > tabs && results > read, "game selector -> tab bar -> exclusive read/results branches");
            var readBody = page[read..results];
            foreach (var onlyRead in new[] { "var importPanel = UiKit.GlassPanel(this);", "AppendGachaLoginMethods(importPanel, rule);", "StartWuwaCloudImport()", "OpenGachaImportFilePicker()", "StartGachaArchiveExport()", "StartWuwaCsvExport()", "if (_gachaFetching)", "BuildGachaImportGuide(rule)" })
                Has(readBody, onlyRead, "reading control lives only on read tab");
            foreach (var onlyResults in new[] { "AddWithTopMargin(content, BuildGachaOverview(summary, rule), 10);", "BuildGachaMonths(summary)", "BuildGachaGoldLog(summary)", "BuildGachaPoolCard(pool,", "var goRead = new AuroraButton(this, \"去读取记录\"" })
            {
                Check(!readBody.Contains(onlyResults, StringComparison.Ordinal), "result-only view removed from reading branch: " + onlyResults);
                Has(page[results..], onlyResults, "results branch owns: " + onlyResults);
            }
            foreach (var hiddenOnResults in new[] { "BuildGachaGameSelector", "AppendGachaLoginMethods", "StartWuwaCloudImport", "OpenGachaImportFilePicker" })
                Check(!page[results..].Contains(hiddenOnResults, StringComparison.Ordinal), "reading UI not duplicated under results: " + hiddenOnResults);
            Has(page[results..], "先到「读取记录」读取一次，记录只保存在本机；保存成功后会自动显示分析结果。", "empty results explains how to get data");
        });

        run("R28 tab transitions: defaults follow saved records; only confirmed success switches to results at top; failures/cancel stay in reading", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var tabs = Source("src/CheckinHub.Android/MainActivity.cs");
            var pages = Source("src/CheckinHub.Android/MainActivity.Pages.cs");
            var wuwa = Source("src/CheckinHub.Android/MainActivity.WuwaCloud.cs");
            var file = Source("src/CheckinHub.Android/MainActivity.GachaFile.cs");
            var defaults = Slice(gacha, "private GachaInfoTab GachaDefaultInfoTab", "private View BuildGachaInfoTabs");
            Has(defaults, "summary != null && summary.TotalPulls > 0 ? GachaInfoTab.Results : GachaInfoTab.Read;", "no records defaults to reading, saved records default to results");
            var gameSelector = Slice(gacha, "private View BuildGachaGameSelector", "private GachaInfoTab GachaDefaultInfoTab");
            Has(gameSelector, "_gachaInfoTab = GachaDefaultInfoTab(key);", "switching game resets default by that game's local records");
            Has(gameSelector, "_gachaScrollToTop = true;", "switching game presents its content from the top");
            Has(gameSelector, "_gachaInfoTab = GachaDefaultInfoTab(key);\n                _gachaScrollToTop = true;\n                RenderPage();", "game switch renders the reselected tab");
            var enter = Slice(tabs, "private void SelectPage(AppPage page)", "_prefs.Edit()!.PutString(\"page\"");
            Has(enter, "if (page == AppPage.Gacha && _page != AppPage.Gacha)\n            _gachaInfoTab = GachaDefaultInfoTab(_gachaGame);", "entering the gacha page resets default; in-page renders keep manual choice");
            var jump = Slice(gacha, "private void JumpToGachaTop()", "private View BuildGachaInfoTabs");
            Has(jump, "_scrollPositions[AppPage.Gacha] = 0;", "tab/jump clears remembered gacha scroll");
            Has(jump, "_gachaScrollToTop = true;", "tab switch requests top");
            Has(jump, "RenderPage();", "tab switch actually rebuilds selected content");
            Has(pages, "var savedScroll = _filterTransition || (_page == AppPage.Gacha && _gachaScrollToTop) ? 0 : _pageScroll?.ScrollY ?? 0;", "renderer does not restore the old reading scroll when switching");
            Has(pages, "if (_page == AppPage.Gacha && _gachaScrollToTop)\n            targetScroll = 0;\n        _gachaScrollToTop = false;", "renderer targets zero for one-shot gacha jump then clears flag");

            var manual = Slice(gacha, "private async Task RunGachaFetchAsync", "\n}");
            Has(manual, "_gachaInfoTab = GachaInfoTab.Read;", "manual fetch starts in reading");
            Has(manual, "ShowGachaReadResultConfirmation(gameKey, result.Message, result.AddedCount, () =>", "successful fetch asks the user to confirm the result");
            Has(manual, "_gachaInfoTab = GachaInfoTab.Results;\n                    _gachaScrollToTop = true;\n                    RenderPage();", "only the confirmed result switches to analysis at top");
            Equal(1, Regex.Matches(manual, Regex.Escape("GachaInfoTab.Results")).Count, "manual fetch has a single success-only switch to results");

            var preview = Slice(wuwa, "private void OnWuwaCloudPreviewReady", "private void CommitWuwaCloudPreview");
            Check(!preview.Contains("GachaInfoTab.Results", StringComparison.Ordinal), "opening preview or cancelling does not switch tabs");
            Has(preview, "builder.SetNegativeButton(\"取消\", (_, _) => { });", "cancel only dismisses preview");
            Has(preview, "if (preview.AddedCount > 0)\n        {\n            builder.SetPositiveButton(\"确认保存到本机\", (_, _) => CommitWuwaCloudPreview(preview));", "only positive confirmation with additions invokes commit");
            Has(preview, "builder.SetPositiveButton(\"完成\", (_, _) => { });", "empty preview acknowledgement never writes or switches");
            var commit = Slice(wuwa, "private void CommitWuwaCloudPreview", "/// <summary>官方登录页");
            Has(commit, "// 仅「确认保存到本机」成功写入后离开读取页；取消、零新增、失败都不切页。\n                _gachaInfoTab = GachaInfoTab.Results;\n                _gachaScrollToTop = true;", "confirmed save shows results from top");
            Equal(1, Regex.Matches(commit, Regex.Escape("GachaInfoTab.Results")).Count, "WuWa commit switches only in the success branch");
            Check(Regex.IsMatch(commit, @"catch\s*\{\s*_gachaInfoTab = GachaInfoTab\.Read;"), "WuWa save exception returns to reading");

            var importPreview = Slice(file, "private async Task PreviewGachaFilesFromUrisAsync", "private async Task CommitGachaFilesAsync");
            var importCommit = Slice(file, "private async Task CommitGachaFilesAsync", "private void StartGachaArchiveExport");
            Has(importPreview, "这是保存前预览，本机记录还没有改动。", "import previews before writing");
            Check(!importPreview.Contains("ImportExternal(", StringComparison.Ordinal), "preview never writes records");
            Has(importPreview, "SetPositiveButton(\"确认导入\"", "explicit confirmation dialog");
            Has(importCommit, "_gachaFetching = true;", "confirmed write runs as a guarded operation");
            Has(importCommit, "foreach (var f in files) all.AddRange(_gachaService!.ImportExternal(f));", "confirmed files merge through existing atomic import");
            Has(importCommit, "_gachaInfoTab = GachaInfoTab.Results; _gachaScrollToTop = true;", "confirmed success shows results from top");
            Equal(1, Regex.Matches(importCommit, Regex.Escape("GachaInfoTab.Results")).Count, "commit failure cannot switch tabs");
        });
    }
}