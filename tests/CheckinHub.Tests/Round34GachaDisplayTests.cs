using CheckinHub.Core.Services;
namespace CheckinHub.Tests;
internal static class Round34GachaDisplayTests
{
    private static string Source(string rel) => File.ReadAllText(Path.Combine(FindRoot(), rel.Replace('/', Path.DirectorySeparatorChar)));
    private static string FindRoot() { var r = AppContext.BaseDirectory; for (var i = 0; i < 12 && !Directory.Exists(Path.Combine(r, "src", "CheckinHub.Android")); i++) r = Path.GetDirectoryName(r) ?? r; return r; }
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Has(string t, string s, string what = "") => Check(t.Contains(s, StringComparison.Ordinal), "missing " + s + " " + what);
    public static void Run(Action<string, Action> run)
    {
        run("R53 gacha details show only five/six stars with real art and working category/pool folding", () =>
        {
            var g = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var c = Source("src/CheckinHub.Android/MainActivity.GachaCategories.cs");
            var a = Source("src/CheckinHub.Core/Services/GachaAnalyzer.cs");
            Check(!a.Contains("GachaFeaturedCatalog", StringComparison.Ordinal) && !a.Contains("StandardFiveStars", StringComparison.Ordinal), "no old standard-name heuristic remains in production analyzer");
            Has(g, "var allNewest = pool.Records.AsEnumerable().Reverse().ToList();", "detail rows start from every recorded pull rank, newest first");
            Has(g, "TryGachaOfficialArt(gameKey, headerName, headerResourceId, 36, GachaKindIcon(kind), tone)", "pool header prefers official UP art and otherwise representative/record/category fallback");
            Has(g, "TryGachaOfficialArt(gameKey, record.Name, record.ResourceId, artSize, GachaKindIcon(kind), kindTone)", "each detailed record uses stable-id official artwork with async fallback");
            Has(g, "_gachaExpandedRecords.Add(stateKey)", "pool detail expand state is wired");
            Has(g, "_gachaExpandedRecords.Remove(stateKey)", "pool detail collapse state is wired");
            Has(c, "_gachaCollapsedCategories.Add(categoryKey)", "category expand state is wired");
            Has(c, "_gachaCollapsedCategories.Remove(categoryKey)", "category collapse state is wired");
            Has(c, "if (collapsed) continue;", "collapsed category hides children");
            Has(g, "并不代表一定属于常驻", "non-featured wording does not falsely claim permanent-standard identity");
            Check(GachaOfficialIconCatalog.AssetPath("arknights", null, "char_002_amiya") != null, "Arknights real art resolves by stable id");
            Check(GachaOfficialIconCatalog.AssetPath("endfield", null, "chr_0016_laevat") != null, "Endfield character art resolves by stable id");
            Check(GachaOfficialIconCatalog.AssetPath("endfield", null, "wpn_sword_0005") != null, "Endfield weapon art resolves by stable id");
            Check(GachaOfficialVerdictCatalog.MhyVerifiedWindows > 380, "MiHoYo official-style time windows loaded");
        });
        run("R53 automatic latest-version notice is concise and checked-state is visible", () =>
        {
            var u = Source("src/CheckinHub.Android/MainActivity.Update.cs");
            Has(u, "ShowToast(\"正在检查更新…\");", "automatic due check visible while checking");
            Has(u, "ShowToast($\"当前已是最新版 v{current}\");", "automatic up-to-date toast has version only");
            Has(u, "SetStatus($\"当前已是最新版 v{current}\");", "status confirms exact version only");
            Check(!u.Contains("当前已是最新版 v{current} · {checkedAt}", StringComparison.Ordinal), "automatic latest status has no time suffix");
        });
    }
}