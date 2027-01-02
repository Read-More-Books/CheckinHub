using CheckinHub.Core.Models;
using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v3.13：高星美术点击查看大图、HSR 清洁立绘、按游戏的高星范围，以及去除右侧窄栏造成的大片留白。</summary>
internal static class Round41ArtworkViewerAndCardLayoutTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException(what + ": expected [" + expected + "], got [" + actual + "]");
    }
    private static string Source(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));
    private static string Root() { var r = AppContext.BaseDirectory; for (var i = 0; i < 12 && !Directory.Exists(Path.Combine(r, "src", "CheckinHub.Android")); i++) r = Path.GetDirectoryName(r) ?? r; return r; }
    private static void Has(string source, string token, string what) => Check(source.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");

    public static void Run(Action<string, Action> run)
    {
        run("R71 high-rarity artwork preview eligibility follows each game top rarities", () =>
        {
            foreach (var game in new[] { "genshin", "hsr", "wuwa" })
            {
                Check(GachaDisplayRules.CanOpenLargeArtwork(game, 5), game + " five-star opens large art");
                Check(GachaDisplayRules.CanOpenLargeArtwork(game, 4), game + " four-star opens large art");
                Check(!GachaDisplayRules.CanOpenLargeArtwork(game, 3), game + " three-star stays non-clickable");
            }
            Check(GachaDisplayRules.CanOpenLargeArtwork("arknights", 6) && GachaDisplayRules.CanOpenLargeArtwork("arknights", 5), "Arknights six/five-star open large art");
            Check(!GachaDisplayRules.CanOpenLargeArtwork("arknights", 4) && !GachaDisplayRules.CanOpenLargeArtwork("arknights", 3), "Arknights four/three-star stay non-clickable");
            Check(GachaDisplayRules.CanOpenLargeArtwork("endfield", 6) && GachaDisplayRules.CanOpenLargeArtwork("endfield", 5), "Endfield six/five-star open large art");
            Check(!GachaDisplayRules.CanOpenLargeArtwork("endfield", 4), "Endfield four-star stays non-clickable");
            Check(GachaDisplayRules.CanOpenLargeArtwork("zzz", 4) && GachaDisplayRules.CanOpenLargeArtwork("zzz", 3), "ZZZ S/A open large art");
            Check(!GachaDisplayRules.CanOpenLargeArtwork("zzz", 2), "ZZZ B stays non-clickable");
            Check(!GachaDisplayRules.CanOpenLargeArtwork("unknown", 5), "unknown game never opens");
        });

        run("R71 HSR always exposes five/four/three settings and keeps low rarities hidden by default until checked", () =>
        {
            var hsrRanks = GachaDisplayRules.AvailableRanks("hsr").ToList();
            Equal("5,4,3", string.Join(",", hsrRanks), "HSR settings list five-star, four-star, three-star");
            var defaults = GachaDisplayRules.Defaults("hsr");
            Equal(true, defaults.IsRankVisible(5) && defaults.IsRankVisible(4), "HSR defaults show four/five");
            Equal(false, defaults.IsRankVisible(3), "HSR three-star is an opt-in setting");
            var enabled = defaults.Clone(); enabled.RankMask |= 1 << 3;
            Equal(true, enabled.IsRankVisible(3), "checking HSR three-star is representable and persisted");
            var display = Source("src/CheckinHub.Android/MainActivity.GachaDisplay.cs");
            Has(display, "var ranks = GachaDisplayRules.AvailableRanks(gameKey, summary).ToList();", "dialog lists all available ranks, not only ranks with local rows");
            Has(display, "if (count > 0) row.AddView(UiKit.Text(this, $\"{count} 条\"", "counts are optional decoration; zero-count rank options are still rendered");
            Has(display, ".PutInt(GachaDisplayPrefKey(gameKey, \"rank_mask\"), settings.RankMask)", "three-star selection is saved per game");
        });

        run("R71 packaged official artwork: clean HSR assets and full-size portraits for all supported high rarities", () =>
        {
            var assets = Path.Combine(Root(), "src", "CheckinHub.Android", "Assets");
            Equal(1558, Directory.GetFiles(Path.Combine(assets, "gacha-items"), "*.webp").Length, "normal thumbnail catalog keeps all existing logical names/count");
            Equal(1042, Directory.GetFiles(Path.Combine(assets, "gacha-portraits"), "*.webp").Length, "packaged high-resolution portrait count includes 67 newly verified WuWa characters");
            Equal(1042, GachaPortraitCatalog.Count, "generated portrait catalog matches packaged files");
            foreach (var id in new[] { "hsr_c_008", "hsr_c_035", "hsr_low_c_001", "hsr_w_069", "hsr_low_w_024" })
            {
                Check(GachaPortraitCatalog.Has(id), "HSR high-rarity portrait is packaged: " + id);
                var bytes = File.ReadAllBytes(Path.Combine(assets, "gacha-portraits", id + ".webp"));
                Check(bytes.Length > 512 && bytes.Length >= 12 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E', "portrait is a real WebP: " + id);
                var clean = new FileInfo(Path.Combine(assets, "gacha-items", id + ".webp"));
                Check(clean.Exists && clean.Length > 512, "clean normal thumbnail exists: " + id);
            }
            Check(GachaPortraitCatalog.Has("genshin_c_015") && GachaPortraitCatalog.Has("endfield_chr_0004_pelica"), "other games have real high-resolution portrait files");
            Check(!GachaPortraitCatalog.Has("not-a-real-item"), "unknown identity never borrowed");
            var portrait = Source("src/CheckinHub.Android/MainActivity.GachaArtwork.cs");
            Has(portrait, "if (!GachaPortraitCatalog.Has(assetId) || !GachaPortraitCatalog.IsFullIllustration(assetId)) return null;", "viewer resolves only verified full-character illustrations");
            Has(portrait, "return DecodePackagedBitmap(\"gacha-portraits/\" + assetId + \".webp\");", "only the classified full illustration file is decoded");
            Check(!portrait.Contains("return DecodePackagedBitmap(normalPath);", StringComparison.Ordinal), "no enlarged thumbnail or gallery-art fallback masquerades as illustration");
            Has(portrait, "using var stream = Assets?.Open(assetPath);", "viewer decodes offline APK assets; no network fetch on click");
            Has(portrait, "完整角色立绘", "confirmed full-body illustration uses honest heading and accessibility label");
            Check(!portrait.Contains("官方图鉴美术", StringComparison.Ordinal), "weapon and catalog art are not offered as an enlarged illustration");
        });

        run("R71 artwork click wiring covers pool heroes, recent hits, complete rows and HSR official panels only when eligible", () =>
        {
            var icon = Source("src/CheckinHub.Android/Ui/OfficialItemIconView.cs");
            var viewer = Source("src/CheckinHub.Android/MainActivity.GachaArtwork.cs");
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var stats = Source("src/CheckinHub.Android/MainActivity.GachaHsrStats.cs");
            Has(icon, "public bool ZoomAffordance", "eligible images get a visible zoom affordance");
            Has(icon, "DrawZoomAffordance(canvas, size);", "magnifier badge drawn on the image itself");
            Has(viewer, "if (!GachaDisplayRules.CanOpenLargeArtwork(gameKey, rank) || !HasGachaFullIllustration(gameKey, itemName, resourceId)) return;", "rank and verified full-illustration gate enforced by shared artwork helper");
            Has(viewer, "art.Click += (_, _) =>", "official artwork view handles tap directly");
            Has(viewer, "ShowGachaArtworkPreview(gameKey, displayName, resourceId, rank);", "tap opens full artwork preview");
            Has(viewer, "image.SetScaleType(ImageView.ScaleType.FitCenter);", "large preview preserves aspect ratio");
            Has(viewer, "maxWidthDp: 392", "preview opens in a wider modal than compact cards");
            Has(gacha, "if (heroArt != null) EnableGachaArtworkPreview(heroArt, gameKey, heroName, heroResourceId, heroRank);", "generic pool hero preview gated by hero rank");
            Has(gacha, "EnableGachaArtworkPreview(upArt, gameKey, upName, upId, topRank);", "extra Arknights/Endfield UP art previews wired");
            Has(gacha, "EnableGachaArtworkPreview(officialArt, summary.GameKey, hit.Name, hit.ResourceId, GachaGameCatalog.Get(summary.GameKey)?.TopRank ?? 5);", "global recent gold rows preview wired");
            Has(gacha, "EnableGachaArtworkPreview(hitArt, gameKey, hit.Name, hit.ResourceId, topRank);", "pool recent gold rows preview wired");
            Has(gacha, "EnableGachaArtworkPreview(art, gameKey, record.Name, record.ResourceId, record.Rank);", "full detail rows enforce each record rank");
            Has(stats, "EnableGachaArtworkPreview(art, \"hsr\", pool.UpItem?.Name, pool.UpItem?.ItemId, 5);", "HSR pool UP artwork opens official gallery portrait");
            Has(stats, "EnableGachaArtworkPreview(art, \"hsr\", hit.Item.Name, hit.Item.ItemId, 5);", "HSR five-star rows open official gallery portrait");
            Has(stats, "EnableGachaArtworkPreview(art, \"hsr\", brief.Item.Name, brief.Item.ItemId, 5);", "HSR recent five-star rows open official gallery portrait");
        });

        run("R71 pool card reflow: only title and pity stay beside the hero; stats, verdict explanations and recent gold span full width", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var start = gacha.IndexOf("private View BuildGachaPoolCard(", StringComparison.Ordinal);
            var end = gacha.IndexOf("private static string GachaRankCopy(", start, StringComparison.Ordinal);
            Check(start > 0 && end > start, "pool card method scope located");
            var method = gacha[start..end];
            var lower = method.IndexOf("var lowerBody = new LinearLayout(this)", StringComparison.Ordinal);
            var statsIdx = method.IndexOf("var stats = new List<(string Text, Color Tone, int Icon, bool Filled)>();", StringComparison.Ordinal);
            var gridIdx = method.IndexOf("var statsGrid = new LinearLayout(this)", StringComparison.Ordinal);
            var verdictIdx = method.IndexOf("if (pool.VerdictUnknownCount > 0)", gridIdx, StringComparison.Ordinal);
            var recentIdx = method.IndexOf("if (pool.FiveStars.Count > 0 && showTopRecords)", StringComparison.Ordinal);
            var detailIdx = method.IndexOf("AppendGachaAllRecords(outer, pool, gameKey, displaySettings);", StringComparison.Ordinal);
            Check(lower > 0 && statsIdx > lower && gridIdx > statsIdx && verdictIdx > gridIdx && recentIdx > verdictIdx && detailIdx > recentIdx, "equal-width stats/verdict/recent follow the lower full-width body; details remain last");
            Has(method, "outer.AddView(lowerBody, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));", "lower body attached to outer card, not hero-right column");
            Has(method, "card = lowerBody;", "subsequent stats and rows go to the full-width body");
            var body = method[..lower];
            Check(body.Contains("card.AddView(meter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(10))", StringComparison.Ordinal), "main pity meter remains beside hero as compact summary");
            Check(!body.Contains("StatPill($\"UP 命中", StringComparison.Ordinal) && !body.Contains("StatItem($\"UP 命中", StringComparison.Ordinal), "stats are not packed into the tall narrow right column");
        });

        run("R72 pool recent rows: larger artwork, verdict pill anchored at the right, never pushed under the name on the left", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            Check(!gacha.Contains("mid.AddView(verdict", StringComparison.Ordinal), "verdict pill is no longer inserted below the name in the left column");
            Has(gacha, "var goldWrap = new FrameLayout(this);", "recent gold row has an overlay wrapper for the right-hand verdict");
            Has(gacha, "const int recentArtDp = 64;", "pool recent artwork grows from the old 38dp thumbnail to 64dp");
            Has(gacha, "TryGachaOfficialArt(gameKey, hit.Name, hit.ResourceId, recentArtDp,", "pool recent row decodes real packaged illustration at the larger size");
            Has(gacha, "new LinearLayout.LayoutParams(UiKit.Dp(recentArtDp), UiKit.Dp(recentArtDp)) { RightMargin = UiKit.Dp(9) }", "both width and height grow, with a compact gap before the text");
            Has(gacha, "goldWrap.AddView(verdict, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { Gravity = GravityFlags.End | GravityFlags.Top, RightMargin = UiKit.Dp(8), TopMargin = UiKit.Dp(16) });", "UP/歪 verdict overlays the row at its upper-right corner");
            Has(gacha, "hitName.SetPadding(0, 0, UiKit.Dp(76), 0);", "only the name reserves space for the right-hand pill");
            var goldDetailAt = gacha.IndexOf("mid.AddView(hitDetail,", StringComparison.Ordinal);
            var verdictAt = gacha.IndexOf("goldWrap.AddView(verdict,", StringComparison.Ordinal);
            var wrapAt = gacha.IndexOf("card.AddView(goldWrap,", StringComparison.Ordinal);
            Check(goldDetailAt > 0 && verdictAt > goldDetailAt && wrapAt > verdictAt, "pill is attached after the full-width name/detail column and the wrapper is attached to the card");
            Has(gacha, "TryGachaOfficialArt(summary.GameKey, hit.Name, hit.ResourceId, 64,", "global recent gold artwork also grows to 64dp");
        });

        run("R72 complete character illustrations: every clickable Genshin/HSR/ZZZ/WuWa/Arknights/Endfield character has verified whole-character artwork; weapons are not mislabelled", () =>
        {
            Equal(682, GachaPortraitCatalog.IllustrationCount, "682 verified full-character illustrations across six games; one half-body official preview is excluded honestly");
            Check(GachaPortraitCatalog.Has("wuwa_1513") && !GachaPortraitCatalog.IsFullIllustration("wuwa_1513"), "WuWa Lucielle preview is packaged but not mislabelled as a full standing illustration");
            foreach (var id in new[] { "genshin_c_006", "genshin_c_015", "genshin_c_043", "genshin_c_073", "genshin_c_074", "hsr_c_001", "hsr_c_008", "zzz_c_001", "zzz_c_002", "zzz_c_003", "zzz_c_014", "zzz_c_046", "zzz_low_c_011", "wuwa_1102", "wuwa_1203", "wuwa_1309", "wuwa_1310", "wuwa_1406", "wuwa_1408", "wuwa_1501", "wuwa_1502", "wuwa_1604", "wuwa_1605", "arknights_char_002_amiya", "arknights_char_017_huang", "endfield_chr_0004_pelica", "endfield_chr_0040_sweetpie" })
            {
                Check(GachaPortraitCatalog.Has(id) && GachaPortraitCatalog.IsFullIllustration(id), "whole-character illustration is packaged and classified: " + id);
                var path = Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-portraits", id + ".webp");
                var bytes = File.ReadAllBytes(path);
                Check(bytes.Length > 5120 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E', "full illustration is a non-trivial real WebP: " + id);
            }
            foreach (var weapon in new[] { "hsr_w_069", "hsr_low_w_024", "hsr_c_001_lightcone" })
            {
                if (!GachaPortraitCatalog.Has(weapon)) continue;
                Check(!GachaPortraitCatalog.IsFullIllustration(weapon), "weapon/lightcone art must not be advertised as a character full illustration: " + weapon);
            }
            Check(!GachaPortraitCatalog.IsFullIllustration(null) && !GachaPortraitCatalog.IsFullIllustration("not-a-weapon"), "unknown or empty identities are never labelled full illustrations");
            Check(!GachaPortraitCatalog.Has("genshin_low_c_001"), "low-rarity characters are not newly bundled or clickable");
            var viewer = Source("src/CheckinHub.Android/MainActivity.GachaArtwork.cs");
            Has(viewer, "if (!GachaPortraitCatalog.Has(assetId) || !GachaPortraitCatalog.IsFullIllustration(assetId)) return null;", "viewer rejects ordinary packaged art at decode time too");
            Has(viewer, "// 透明底全身立绘需要浅纸底承托", "full illustrations always use a light stage suitable for transparent art");
            Has(viewer, "Color.Argb(255, 247, 243, 234)", "warm paper backdrop keeps dark transparent outfits visible");
            Has(viewer, "var maxWidth = UiKit.Dp(356);", "full illustrations use the wider stage");
            Has(viewer, "var maxHeight = Math.Min(UiKit.Dp(680), (int)(screenH * 0.70f));", "full illustrations use a taller stage while retaining FitCenter");
            Check(!viewer.Contains("portrait ?", StringComparison.Ordinal), "no enlarged gallery-art or weapon fallback branch remains");
            Has(viewer, "，完整角色立绘", "accessibility label says full character illustration");
        });
    }
}
