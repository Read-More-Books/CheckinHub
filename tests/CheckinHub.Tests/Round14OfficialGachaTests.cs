using CheckinHub.Core.Services;

namespace CheckinHub.Tests;

/// <summary>v2.0.01：抽卡记录中的五星物品使用官方美术的离线图鉴，以及有边界的界面回归。</summary>
internal static class Round14OfficialGachaTests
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

    public static void Run(Action<string, Action> run)
    {
        run("R20 official item art: four games resolve both five-star characters and weapons, unknown names never guess", () =>
        {
            var cases = new[]
            {
                ("genshin", "迪卢克", "genshin_c_042"), ("genshin", "雾切之回光", "genshin_w_064"),
                ("hsr", "花火", "hsr_c_042"), ("hsr", "闪亮如她", "hsr_w_001"),
                ("zzz", "浮波柚叶", "zzz_c_030"), ("wuwa", "忌炎", "wuwa_1404"), ("wuwa", "千古洑流", "wuwa_21020015"),
            };
            foreach (var (game, name, id) in cases)
            {
                var found = GachaOfficialIconCatalog.Find(game, name);
                Check(found != null, "five-star catalog hit: " + game + " / " + name);
                Check(File.Exists(Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items", found + ".webp")), "asset bundled: " + found);
                Equal("gacha-items/" + found + ".webp", GachaOfficialIconCatalog.AssetPath(game, name), "asset path for " + game);
            }
            Equal("genshin_w_064", GachaOfficialIconCatalog.Find(" Genshin ", " 雾切之回光 "), "game key and name trim/case normalize");
            Equal(GachaOfficialIconCatalog.Find("hsr", "阮•梅"), GachaOfficialIconCatalog.Find("hsr", "阮·梅"), "official bullet forms share one icon");
            Equal(GachaOfficialIconCatalog.Find("zzz", "浮波 柚叶"), GachaOfficialIconCatalog.Find("zzz", "浮波柚叶"), "wiki spacing variants share one icon");
            Equal(GachaOfficialIconCatalog.Find("zzz", "「席德」"), GachaOfficialIconCatalog.Find("zzz", "席德"), "official wiki alias resolves without substring guessing");
            // v3.12：低星也有真实美术；但跨游戏、未知身份、空名和部分匹配仍必须拒绝猜图。
            foreach (var (game, name) in new[] { ("genshin", "花火"), ("wuwa", "不存在的五星"), ("hsr", ""), ("hsr", "花"), ("genshin", "完全不存在") })
                Check(GachaOfficialIconCatalog.Find(game, name) == null, "cross-game, unknown, empty or partial name never guesses art: " + game + " / " + name);
            foreach (var (game, name, resourceId) in new[] { ("genshin", "班尼特", ""), ("genshin", "西风剑", ""), ("genshin", "白铁大剑", ""), ("hsr", "米沙", ""), ("hsr", "锋镝", ""), ("zzz", "狛野真斗", ""), ("zzz", "「残响」-III型", ""), ("wuwa", "白芷", "1103"), ("wuwa", "远行者长刃·辟路", "21010043") })
            {
                var low = GachaOfficialIconCatalog.Find(game, name, resourceId);
                Check(low != null && File.Exists(Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items", low + ".webp")), "low-rarity official art bundled: " + game + " / " + name);
            }
            var dir = Path.Combine(Root(), "src", "CheckinHub.Android", "Assets", "gacha-items");
            Equal(1558, Directory.GetFiles(dir, "*.webp").Length, "all-rarity expansion: 1066 prior entries plus 408 miHoYo low-rarity assets and 84 WuWa four/three-star entries");
            Check(Directory.GetFiles(dir).All(p => p.EndsWith(".webp", StringComparison.Ordinal)), "no stray files in the asset directory");
            foreach (var file in Directory.GetFiles(dir, "*.webp"))
            {
                var bytes = File.ReadAllBytes(file);
                Check(bytes.Length > 20 && bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' && bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P', "valid RIFF/WebP container: " + Path.GetFileName(file));
            }
        });

        run("R20 official item art stays local: gold history and pool recents show official bitmap with honest generic fallback", () =>
        {
            var gacha = Source("src/CheckinHub.Android/MainActivity.Gacha.cs");
            var view = Source("src/CheckinHub.Android/Ui/OfficialItemIconView.cs");
            foreach (var fragment in new[]
            {
                "var officialArt = TryGachaOfficialArt(summary.GameKey, hit.Name, hit.ResourceId, 64,",
                "var hitArt = TryGachaOfficialArt(gameKey, hit.Name, hit.ResourceId, recentArtDp,",
                "var path = GachaOfficialIconCatalog.AssetPath(gameKey, itemName, resourceId);",
                "if (path == null) return null;",
                "return new OfficialItemIconView(this, path, sizeDp, fallbackIconRes, fallbackTint);",
                "isUnknown ? Resource.Drawable.ic_star_filled : GachaKindIcon(kind)",
                "hitKind == BannerPoolType.Unspecified ? Resource.Drawable.ic_star_filled : GachaKindIcon(hitKind)",
            }) Check(gacha.Contains(fragment, StringComparison.Ordinal), "official art path or safe fallback present: " + fragment);
            Check(gacha.Contains("goldRow.AddView(hitArt,", StringComparison.Ordinal) && gacha.Contains("row.AddView(officialArt,", StringComparison.Ordinal), "42dp history and compact pool recent rows actually mount the official view");
            foreach (var forbidden in new[] { "HttpClient", "WebRequest", "https://", "http://" }) Check(!view.Contains(forbidden, StringComparison.OrdinalIgnoreCase), "item art viewer is offline only: " + forbidden);
            foreach (var required in new[] { "context.Assets?.Open(assetPath)", "BitmapFactory.DecodeStream(stream)", "const int MaxEntries = 192", "lock (Sync)", "IsRecycled", "Task.Run(() => DecodeGated", "BeginLoad(context, assetPath)", "_fallbackIcon", "Post(() =>" })
                Check(view.Contains(required, StringComparison.Ordinal), "offline decoder/caching contract: " + required);
            var project = Source("src/CheckinHub.Android/CheckinHub.Android.csproj");
            Check(!project.Contains("gacha-items", StringComparison.Ordinal), "assets use SDK default packaging path, covered by real Release build check");
        });
    }
}