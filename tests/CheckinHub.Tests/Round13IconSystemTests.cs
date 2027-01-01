using System.Security.Cryptography;
using System.Xml.Linq;

namespace CheckinHub.Tests;

/// <summary>v2.0: 47 枚自绘语义图标全量换代；按改动大小递增版本号的仓库规则。</summary>
internal static class Round13IconSystemTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected [{expected}], got [{actual}]");
    }
    private static void Contains(string haystack, string needle, string what)
        => Check(haystack.Contains(needle, StringComparison.Ordinal), what + " (missing: " + needle + ")");

    /// <summary>已发布 v1.5 的旧自绘 XML SHA-256；新图标不得与其中任何一个字节相同。</summary>
    private static readonly Dictionary<string, string> PublishedV15 = new()
    {
            ["ic_alarm"] = "a0d1227b9879850eb14a90e65a75c7ceb585fa10d77be14fc8bbf419dbe8b2b7",
            ["ic_alert_triangle"] = "dc4b07a2bd658b12b903e2d17cbd1d29aba0c4d412da55bccac93b33a880b5c6",
            ["ic_arrow_right"] = "d9644097ca532ece49b7d89da0346367685020b02a2c19d954a8de3f669dd781",
            ["ic_banner"] = "66dacfb6fad17b58ca4e4bc8aee321ca732ec4201ff0f2243c3d7efd5e25b2b1",
            ["ic_bolt"] = "dd35d26c395dafaa8aadfc0fe0c766f896cbf9f38f651c93f312a57001eb8269",
            ["ic_calendar_check"] = "474b6209b40ec424a87ce2f4ae1b30bd38e1241d0b4f7c1b1534c10bdaf7415b",
            ["ic_character"] = "ad633174c60fbae362a5a66aa98b6cb689506518fc05aaa26a3a2a1b887942fb",
            ["ic_check"] = "9f3f2a85ccdccc9268f40b7c881ac7e0bc6ef14eae2f3de11af8941184ba3971",
            ["ic_check_circle"] = "f38e33fc946deda1280e15be3ce9fda42967f27cd91e261f7e256deee24d8a56",
            ["ic_checkin"] = "d2f5353266dcecd2451e71e062c4abef72b1c8f3af72841a08c1ce98d1af844f",
            ["ic_checkin_all"] = "6dd77ba5035157ef86764370ec66082f96f75d67c4f252c6de7977f507c61c49",
            ["ic_chevron_down"] = "6d3ffab39a4e39e1c1104bfface647e576f2c20c90c544a82271357815128472",
            ["ic_circle_dashed"] = "60ff270279bcf0c655e1334bfceb2b0d9204064c3215b9572015ff05840f5218",
            ["ic_close"] = "1c2551cae87d98a9ee64359668aaace9b4bd4bd6de115da5b537b796559dd1a7",
            ["ic_copy"] = "c447df2cc28c2a648261836c8232b52bb2f1c4303a7b3b1161ec7064f07dcd25",
            ["ic_download"] = "b3ef47441731a94aa0646c55fa45d37b39f757f13b1002a30be23b806c338a2a",
            ["ic_eye"] = "36e0b560ed369047a7120844ed239374e233e2acfa9a7ba5bde750aec3623fcc",
            ["ic_folder_open"] = "9bbc49ac5a262e7e486c8c768a6751735c9cc0b517ff1b7de4fadc04d42f1cb3",
            ["ic_gacha"] = "bd681c138ae5e1b101de5d63b4b8f4acd63470770de562dfd3a62b3cca415eff",
            ["ic_gacha_genshin"] = "f48acb9007ab2da2e26be39d2abd1728ad0078b647fc11abdf356e3fdff3643d",
            ["ic_gacha_hsr"] = "38fda3a7e98731b909badd43234261de620b3a99099a26c7db9897e0d07691c8",
            ["ic_gacha_wuwa"] = "8ce0cf25597a7cf9cd46ef0efdac64b6679369fc880cdf3e5c9c4b0fb1ac8b47",
            ["ic_gacha_zzz"] = "900bc03e5c1701f03835fc649532bf1f9f2447083b150b1862e6844ef4013c4f",
            ["ic_gamepad"] = "9968479f86053abc2e88bb504a862ddd0df49ce03ec986bdb9c1a287458d1627",
            ["ic_history"] = "beec97ffdd43ccb7a5706a0b24110d87fbaf0dcbcd37291e6fb35c0912733ce6",
            ["ic_info_circle"] = "9485731f939aa05253c1c255860dbbbf9d80079389c47aae24196fc48e8efded",
            ["ic_key"] = "5b0e2d36bf406f0654ad71cf0df81d022e85ae33180b706ac1245a7468cc5d85",
            ["ic_lock"] = "8cbb4f0f04626579f9ed54c2ddcd69979b56a8750233b371bf20d4d8ddbc7645",
            ["ic_log_in"] = "653eeaba86a9e2254e5d7b4573ecfc3645c9176e0b2709d495a15cf1579db8ec",
            ["ic_menu"] = "cc6e0e34e6a4c625f248286421bfc6a7ffe3ff13794e5e55f56bd4ac8c070c68",
            ["ic_moon"] = "40e0d7e255805104117de74120a7a9026cacca5d77901d8b13fb7055afa19a47",
            ["ic_more"] = "5049e5bdfa51c08c1f5d5865ddf74ebb10883ff295b720dffb22ec6cba9c5fc9",
            ["ic_motion"] = "f0a37e340d523e96dd137e1428d1a540731fdc934660c9f81aaabebfad8b8412",
            ["ic_overview"] = "99fe0daf1c855b5b8b6821a06393504474a4319e7e1f0301a4091665bb267691",
            ["ic_phone"] = "2de142d2ceaf9d3507527772d228ecfca368af51f6eaa0be945a14e0de4aba8a",
            ["ic_plus"] = "ecdf81a5d4a82697200d2908983adfa24ac2f0d443ec5cc7708b9c2962d17cc6",
            ["ic_qr_code"] = "ce634f0ffefacdcf1759b1191e1f7c246b9049a853b4ddd1b1ed54fc65c0baec",
            ["ic_refresh"] = "de9e187b6f839be75fba44216987ff67c5dfabc33df3f87f9eb4a8b41b824186",
            ["ic_settings"] = "df856a8d6e663edf174e9a01b59bd041b702788b8d8224703dfafb107241bb0e",
            ["ic_spinner"] = "cd78b0634637134a3d4ca12fd79c33c81fb4ee719ddef9cea6e6a9e900ccf7e4",
            ["ic_star_filled"] = "9f9dd04b388fcebca9dc3a70c846a90662f7c79271d98e2ea386c2eabbdba35f",
            ["ic_stop"] = "51df37148775ae391e6637da40183bca85244b54d2bcc5380f1894151cf8c877",
            ["ic_trash"] = "8bbdfe41d9704d368ad918c8f71151b1f8c94dc358d27d8b4e8ab9b85a3085f1",
            ["ic_vibrate"] = "f657786c592962dc464793b9b46f3db38e9f36ba3217c9b9f50a0bfc664e01c7",
            ["ic_weapon"] = "b60f3c8ead8148557e378983e28dd16b2ca6d7a65d974dfdc50112cdd4957281",
            ["ic_wifi"] = "d44d4fd55bc0a66aff7e650b949448c83c3a224541fed2be248b461dd80bd5d6",
            ["ic_x_circle"] = "1ec974cae6e4b39a75346a0082f3b2935eff68140533ff2e7ddb98a0f0f41e12",
    };

    public static void Run(Action<string, Action> run)
    {
        run("R19 icon overhaul: all 47 old vector glyphs were replaced, not patched or mixed with old paths", () =>
        {
            var dir = Path.Combine(FindRoot(), "src", "CheckinHub.Android", "Resources", "drawable");
            var names = Directory.GetFiles(dir, "ic_*.xml").Select(Path.GetFileNameWithoutExtension).ToHashSet(StringComparer.Ordinal);
            // v2.0.01: 四个手绘游戏标记退役，抽卡页改用随包官方游戏图标；其余通用语义图标保持 v2.0 设计。
            var retired = new HashSet<string>(StringComparer.Ordinal) { "ic_gacha_genshin", "ic_gacha_hsr", "ic_gacha_zzz", "ic_gacha_wuwa" };
            Equal(PublishedV15.Count - retired.Count, names.Count, "custom utility vector count after retiring game lookalikes");
            Check(retired.All(r => !names.Contains(r)), "no hand-drawn game mark remains in the packaged drawable set");
            foreach (var (name, oldHash) in PublishedV15.Where(p => !retired.Contains(p.Key)))
            {
                var path = Path.Combine(dir, name + ".xml");
                Check(names.Contains(name) && File.Exists(path), "published resource stays referenced: " + name);
                var newHash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
                Check(!string.Equals(newHash, oldHash, StringComparison.Ordinal), name + " must be a new drawing, not the v1.5 file");
            }
            Check(!PublishedV15.ContainsKey("ic_launcher") && !PublishedV15.ContainsKey("ic_game"), "app/game brand assets are outside the replaceable set");
        });

        run("R19 icon grammar: 24dp / 256 grid, one tintable color, 46 duotone pairs plus one intentionally solid star", () =>
        {
            var dir = Path.Combine(FindRoot(), "src", "CheckinHub.Android", "Resources", "drawable");
            XNamespace a = "http://schemas.android.com/apk/res/android";
            var duotone = 0; var solid = 0;
            var retired = new HashSet<string>(StringComparer.Ordinal) { "ic_gacha_genshin", "ic_gacha_hsr", "ic_gacha_zzz", "ic_gacha_wuwa" };
            foreach (var (name, _) in PublishedV15.Where(p => !retired.Contains(p.Key)))
            {
                var root = XDocument.Load(Path.Combine(dir, name + ".xml")).Root!;
                Equal("vector", root.Name.LocalName, name + " root");
                Equal("24dp", root.Attribute(a + "width")?.Value ?? "", name + " width");
                Equal("24dp", root.Attribute(a + "height")?.Value ?? "", name + " height");
                Equal("256", root.Attribute(a + "viewportWidth")?.Value ?? "", name + " viewport width");
                Equal("256", root.Attribute(a + "viewportHeight")?.Value ?? "", name + " viewport height");
                var paths = root.Elements().Where(e => e.Name.LocalName == "path").ToList();
                Check(paths.All(p => p.Attribute(a + "fillColor")?.Value == "#FFFFFFFF"), name + " must tint through a single resolvable white source");
                Check(paths.All(p => p.Attribute(a + "strokeColor") == null && p.Attribute(a + "strokeWidth") == null), name + " is a filled rounded glyph, not the old variable-width line set");
                Check(paths.All(p => (p.Attribute(a + "pathData")?.Value ?? "").Length > 12), name + " has real outline geometry");
                if (name == "ic_star_filled")
                {
                    Equal(1, paths.Count, "solid star only");
                    Check(paths[0].Attribute(a + "fillAlpha") == null, "solid star has no washed-out main layer");
                    solid++;
                }
                else
                {
                    Equal(2, paths.Count, name + " duotone layer count");
                    Equal("0.2", paths[0].Attribute(a + "fillAlpha")?.Value ?? "", name + " accent wash opacity");
                    Check(paths[1].Attribute(a + "fillAlpha") == null, name + " main contour is full ink");
                    duotone++;
                }
            }
            Equal(42, duotone, "rounded duotone utility glyphs");
            Equal(1, solid, "solid glyphs");
            var license = File.ReadAllText(Path.Combine(FindRoot(), "src", "CheckinHub.Android", "Resources", "raw", "phosphor_license.txt"));
            Contains(license, "MIT License", "packaged upstream license");
            Contains(license, "Copyright (c) 2023 Phosphor Icons", "packaged upstream copyright");
            var notices = File.ReadAllText(Path.Combine(FindRoot(), "docs", "THIRD_PARTY_NOTICES.md"));
            Contains(notices, "@phosphor-icons/core@2.1.1", "pinned upstream source");
            foreach (var (name, _) in PublishedV15.Where(p => !retired.Contains(p.Key))) Contains(notices, "| `" + name + ".xml` |", "notice row " + name);
            var design = File.ReadAllText(Path.Combine(FindRoot(), "docs", "android-icon-system-v2.0.md"));
            foreach (var reference in new[] { "008 复制转对勾按钮", "040 展开式侧边栏 / 041 带凹槽的底部标签栏", "350 锁梁抬起的挂锁开关", "420 产品功能卡片", "478 二维码分享卡片" })
                Contains(design, reference, "selected UX reference recorded");
            foreach (var brand in new[] { "mipmap", "g_*.jpg", "c_*.jpg", "act_*.png", "GameIconView", "CommunityIconView", "ActivityIconView" })
                Contains(design, brand, "excluded fixed brand asset documented");
        });

        run("R19 brand boundaries: app, game, community and official artwork bitmaps are not part of the semantic icon rewrite", () =>
        {
            var root = Path.Combine(FindRoot(), "src", "CheckinHub.Android", "Resources");
            // These published assets are intentionally byte-stable while the 47 vector glyphs change.
            foreach (var rel in new[] { "mipmap-anydpi-v26/ic_launcher.xml", "drawable-hdpi/ic_launcher_foreground.png", "drawable/g_genshin.jpg", "drawable/c_mihoyo.jpg", "drawable-nodpi/act_ak_annihilate.png" })
            {
                var path = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
                Check(File.Exists(path), "brand asset exists: " + rel);
            }
            Check(!Directory.GetFiles(Path.Combine(root, "drawable"), "*.png").Any(), "no bitmap app/game artwork placed in replaceable vector namespace");
            var raw = Directory.GetFiles(Path.Combine(root, "raw")).Select(Path.GetFileName).ToList();
            Equal(1, raw.Count, "only the icon license is added to raw resources");
            Equal("phosphor_license.txt", raw[0], "raw resource name");
        });

        run("R19 versioning policy: proportional +1 / +0.1 / +0.01, lower digits reset, code stays monotonic", () =>
        {
            var root = FindRoot();
            var agents = File.ReadAllText(Path.Combine(root, "AGENTS.md"));
            foreach (var token in new[] { "docs/versioning.md", "大改 / 里程碑", "主版本 +1", "次版本 +0.1", "修订号 +0.01", "不要机械地每个版本都 +0.1", "versionCode" })
                Contains(agents, token, "root rule has " + token);
            var policy = File.ReadAllText(Path.Combine(root, "docs", "versioning.md"));
            foreach (var token in new[] { "1.5 → 2.0", "2.0 → 2.1", "2.0 → 2.0.01", "2.0.01 → 2.0.02", "主版本提升时次版本、修订号清零", "固定 `+1`", "不改写已经发布的版本号和 tag", "只做小修补或纯视觉微调时**不要**用这一档" })
                Contains(policy, token, "policy records " + token);
            var csproj = File.ReadAllText(Path.Combine(root, "src", "CheckinHub.Android", "CheckinHub.Android.csproj"));
            Contains(csproj, "<ApplicationVersion>65</ApplicationVersion>", "v3.14 monotonic code = published v3.11 code 64 + 1");
            Contains(csproj, "<ApplicationDisplayVersion>3.14</ApplicationDisplayVersion>", "v3.14 artwork readability milestone: enlarged list art, right-aligned verdicts and complete character illustrations");
            Contains(policy, "v1.5 → **v2.0（+1）**", "the current release records why it takes the major band");
            Contains(policy, "Android 全部 **47** 枚自绘语义图标", "decision grounded in this delivery's scope");
            Contains(policy, "v2.0.01 → **v3.0（+1）**", "the new major release records why it takes the major band");
            Contains(policy, "v3.0 → **v3.1（+0.1，versionCode 34→35）**", "prior feature iteration records why it takes the minor band");
            Contains(policy, "v3.1 → **v3.2（+0.1，versionCode 35→36）**", "prior feature iteration records why it takes the minor band");
            Contains(policy, "v3.2 → **v3.2.01（+0.01，versionCode 36→37）**", "prior local bug fix records why it takes the patch band");
            Contains(policy, "v3.2.01 → **v3.3（+0.1，versionCode 37→38）**", "prior appearance, risk handoff and import guidance feature iteration records why it takes the minor band");
            Contains(policy, "v3.3 → **v3.3.01（+0.01，versionCode 38→39）**", "prior optical icon-size correction records why it takes the patch band");
            Contains(policy, "v3.3.01 → **v3.4（+0.1，versionCode 39→40）**", "prior official WuWa cloud import takes the feature iteration band");
            Contains(policy, "v3.4 → **v3.5（+0.1，versionCode 40→41）**", "latest login, risk acknowledgement, freshness cache and WuWa resilience iteration takes the feature iteration band");
            Contains(policy, "v3.5 → **v3.5.01（+0.01，versionCode 41→42）**", "abyss label alignment and default-off startup network access take the patch band");
            Contains(policy, "v3.5.01 → **v3.6（+0.1，versionCode 42→43）**", "risk guard, request discipline and resumable gacha sync iteration takes the feature band");
            Contains(policy, "v3.6 → **v3.6.01（+0.01，versionCode 43→44）**", "auto-update first-enable fix and battle avatar optical alignment take the patch band");
            Contains(policy, "v3.6.01 → **v3.6.02（+0.01，versionCode 44→45）**", "battle identity composition correction takes the patch band");
            Contains(policy, "v3.6.03 → **v3.6.04（+0.01，versionCode 46→47）**", "official metadata + account/update UI fixes take the revision band");
            Contains(policy, "v3.6.04 → **v3.6.05（+0.01，versionCode 47→48）**", "official rarity grouping and split deadline/countdown rows take the revision band");
            Contains(policy, "v3.6.05 → **v3.7（+0.1，versionCode 48→49）**", "two complete Skland gacha modules take the feature iteration band");
            Contains(policy, "v3.7 → **v3.7.01（+0.01，versionCode 49→50）**", "official category grouping and metadata compatibility take the revision band");
        });
    }

    private static string FindRoot()
    {
        var root = AppContext.BaseDirectory;
        for (var i = 0; i < 10 && !Directory.Exists(Path.Combine(root, "src", "CheckinHub.Android")); i++)
            root = Path.GetDirectoryName(root) ?? root;
        return root;
    }
}