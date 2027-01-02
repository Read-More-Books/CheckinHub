using CheckinHub.Core.Models;

namespace CheckinHub.Tests;

/// <summary>v4.0.2 卡池排版：所有游戏共用单列舒展版式；立绘头只留标题，UP 标签与名单分层、全宽换行，时间独立页脚。</summary>
internal static class Round88BannerTypographyTests
{
    private static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }
    private static void Contains(string text, string token, string what) => Check(text.Contains(token, StringComparison.Ordinal), what + " (missing: " + token + ")");
    private static void HasNot(string text, string token, string what) => Check(!text.Contains(token, StringComparison.Ordinal), what + " (unexpected: " + token + ")");
    private static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null) { if (Directory.Exists(Path.Combine(d.FullName, "src", "CheckinHub.Core"))) return d.FullName; d = d.Parent; }
        throw new InvalidOperationException("找不到仓库根目录");
    }
    private static string Banners() => File.ReadAllText(Path.Combine(Root(), "src", "CheckinHub.Android", "MainActivity.Banners.cs"));
    private static string Between(string source, string start, string end)
    {
        var a = source.IndexOf(start, StringComparison.Ordinal);
        var b = a < 0 ? -1 : source.IndexOf(end, a + start.Length, StringComparison.Ordinal);
        Check(a >= 0 && b > a, "source section " + start);
        return source[a..b];
    }

    public static void Run(Action<string, Action> run)
    {
        run("R88 six-star rosters use the same Chinese numeral hierarchy as other games", () =>
        {
            Check(BannerCatalog.FeaturedGroupLabel(6, BannerPoolType.Character) == "六星角色", "six-star character label is localized like five/four/three-star labels");
            Check(BannerCatalog.FeaturedGroupLabel(6, BannerPoolType.Weapon) == "六星武器", "six-star weapon label is localized too");
            Check(BannerCatalog.FeaturedGroupLabel(5, BannerPoolType.LightCone) == "五星光锥", "five-star label unchanged");
            Check(BannerCatalog.FeaturedGroupLabel(4, BannerPoolType.WEngine) == "四星音擎", "four-star label unchanged");
        });

        run("R88 banner typography: every game and both single/multi-art shapes use the shared airy builders", () =>
        {
            var s = Banners();
            var single = Between(s, "private LinearLayout BuildBannerCard(", "/// <summary>同一卡池的多个当期 UP");
            var panel = Between(s, "private View? BuildBannerPanel(", "private string ComputeBannerSectionSignature(");
            Contains(single, "if (featured.Count > 1) return BuildMultiFeaturedBannerCard(stat, timing, now, snapshot, featured);", "multi-art explicitly delegates to the shared stacked builder");
            Contains(panel, "var card = BuildBannerCard(banner, timing, now, snapshot);", "all selected snapshots pass through the same card builder");
            HasNot(panel, "BuildBannerCardFor", "no game-specific alternate card bypasses the shared typography");
            Check(System.Text.RegularExpressions.Regex.Matches(s, "AddBannerFeaturedNames\\(card, stat, 12\\);").Count == 2, "single and multi cards both place full-width rosters below their header");
            Check(System.Text.RegularExpressions.Regex.Matches(s, "AddBannerTimeLines\\(card, stat, timing, now, 12\\);").Count == 2, "single and multi cards both place timing in the shared footer");
            HasNot(s, "AddBannerTimeLines(content", "timing never sits in the narrow single-art text column");
            HasNot(s, "AddBannerFeaturedNames(content", "featured roster never sits in the narrow single-art text column");
        });

        run("R88 single-art header: 96dp art leaves a wider title column and only meta/title occupy it", () =>
        {
            var s = Banners();
            var single = Between(s, "private LinearLayout BuildBannerCard(", "/// <summary>同一卡池的多个当期 UP");
            var header = Between(single, "var card = new LinearLayout(this)", "AddBannerFeaturedNames(card, stat, 12);");
            Contains(single, "var card = new LinearLayout(this) { Orientation = Orientation.Vertical };", "single-art outer card is one vertical column, not narrow side-by-side text");
            Contains(single, "card.SetPadding(UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(13));", "outer padding owns the comfortable card gutter");
            Contains(single, "new ActivityIconView(this, iconUrl, 96, localIcon) { FillBounds = true }", "header art shrinks from 118dp to 96dp");
            Contains(single, "new FrameLayout.LayoutParams(UiKit.Dp(96), UiKit.Dp(96))", "art drawable and frame match at 96dp");
            Contains(single, "new LinearLayout.LayoutParams(UiKit.Dp(96), UiKit.Dp(96)) { RightMargin = UiKit.Dp(12) }", "art reserves a clear 12dp gap before the heading");
            Contains(header, "var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };", "only art and heading share the top row");
            Contains(header, "heading.SetGravity(GravityFlags.CenterVertical);", "heading is optically centered next to art");
            Contains(header, "new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)", "title column receives all width left of the art");
            Contains(header, "var title = UiKit.Text(this, stat.Label, 16.5f, GachaKindTone(stat.BannerType), bold: true);", "official pool title keeps existing semantic color and size");
            HasNot(header, "AddBannerTimeLines", "no timing rows cramped under the title");
            HasNot(header, "AddBannerFeaturedNames", "no featured roster squeezed beside the art");
            HasNot(header, "new LinearLayout.LayoutParams(UiKit.Dp(118)", "old 118dp art width is gone from single-art cards");
            HasNot(single, "content.SetPadding(UiKit.Dp(13)", "old narrow inner text column is gone");
        });

        run("R88 roster hierarchy: rarity label and names get separate lines with full width and relaxed leading", () =>
        {
            var s = Banners();
            var helper = Between(s, "private void AddBannerFeaturedNames(", "private LinearLayout BuildBannerCard(");
            Contains(helper, "var block = new LinearLayout(this) { Orientation = Orientation.Vertical };", "groups live in a vertical block");
            Contains(helper, "block.SetPadding(0, UiKit.Dp(topMarginDp), 0, 0);", "roster starts below the art header with explicit breathing room");
            Contains(helper, "var label = BannerCatalog.FeaturedGroupLabel(group.Rarity, group.ItemType);", "label keeps official rarity and item kind, without trailing colon competing with names");
            Contains(helper, "var labelView = UiKit.Text(this, label, 10.8f, GachaKindTone(group.ItemType), bold: true);", "rarity label is a distinct compact colored hierarchy level");
            Contains(helper, "var namesView = UiKit.Text(this, string.Join(\" · \", names), 13.2f, Palette.Text);", "names get readable larger type on their own line");
            Contains(helper, "namesView.SetLineSpacing(0f, 1.48f);", "wrapped names use generous 1.48 leading");
            Contains(helper, "namesView.SetPadding(0, UiKit.Dp(3), 0, 0);", "clear label-to-name gap");
            Contains(helper, "if (block.ChildCount > 0) entry.SetPadding(0, UiKit.Dp(10), 0, 0);", "successive rarity groups are separated by 10dp");
            Contains(helper, "content.AddView(block, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));", "roster is added to the outer full-width card");
            HasNot(helper, "group.ItemType) + \"：\";", "inline bold label prefix that caused cramped wrapping is removed");
            HasNot(helper, "stat.FeaturedNames", "ungraded names are never rendered as fallback");
        });

        run("R88 timing footer: independent date/countdown rows sit on a softly tinted rounded panel instead of bare dense lines", () =>
        {
            var s = Banners();
            var helper = Between(s, "private void AddBannerTimeLines(", "private Color BannerTone(");
            Contains(helper, "block.Background = UiKit.RoundRect(Palette.Alpha(tone, Palette.IsLight ? 0.085f : 0.11f), 12, Palette.Alpha(tone, 0.15f), 1);", "timing gets a quiet semantic-tinted footer that works in light and dark themes");
            Contains(helper, "block.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(9));", "footer provides inner breathing room");
            Contains(helper, "TopMargin = UiKit.Dp(topMarginDp)", "footer spacing is set on actual layout parameters");
            Contains(helper, "var row = UiKit.Text(this, lines[i], 11.5f, Palette.Text2);", "each timing line stays a real text row");
            Contains(helper, "row.SetLineSpacing(0f, 1.38f);", "timing line height is relaxed");
            Contains(helper, "if (i > 0) row.SetPadding(0, UiKit.Dp(3), 0, 0);", "deadline and countdown are separated instead of touching");
            Contains(s, "if (remaining > 0) lines.Add(\"剩余 \" + InfoText.Duration(remaining));", "remaining duration remains its own row");
        });
    }
}
