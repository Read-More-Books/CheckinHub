using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 读取页只保留能照着做的短步骤；协议背景、安全边界和故障长文不再堆在用户面前。
public partial class MainActivity
{
    private View BuildGachaImportGuide(GachaGameRule rule)
    {
        if (rule.GameKey == "hsr") return BuildHsrFullHistoryGuide(rule);
        if (rule.GameKey != "wuwa") return new View(this);
        var tone = GachaGameTone(rule.GameKey);
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        BuildGuideHeader(panel, rule.GameKey, "鸣潮云工具页", "登录官方页面，自动读取全部卡池");
        var steps = new[] {
            ("点「云工具页自动获取」", "打开库洛官方工具页，按平时的方式登录。"),
            ("等待自动读取", "登录后自动打开「唤取记录」。约 30 秒无反应时，手动点一次该卡片。"),
            ("预览后保存", "核对新增条数，点确认才写入本机；已有记录不会被清空。") };
        BuildGuideSteps(panel, tone, steps);
        BuildGuideTip(panel, tone, "读取失败可重试或改用粘贴链接；临时授权不保存，已有记录不受影响。");
        return panel;
    }

    /// <summary>星铁完整逐抽的手机本机取链教程；只保留 4 个动作与官方发布入口。</summary>
    private View BuildHsrFullHistoryGuide(GachaGameRule rule)
    {
        var tone = GachaGameTone(rule.GameKey);
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        BuildGuideHeader(panel, rule.GameKey, "崩坏：星穹铁道 · 完整逐抽", "手机取链，无需电脑；需要四星、三星逐抽时使用");
        var steps = new[] {
            ("选择取链工具", "Ascent（推荐）或 HoYoGet-Next，从项目发布页获取。"),
            ("打开游戏内跃迁历史", "进入「跃迁 → 查看详情 / 历史记录」，等列表加载。"),
            ("复制完整链接", "用工具复制含 authkey 的官方链接，约 24 小时有效。"),
            ("粘贴并读取", "点「完整逐抽：改用粘贴链接」粘贴读取，先预览再保存到本机。") };
        BuildGuideSteps(panel, tone, steps);
        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        buttons.SetPadding(0, UiKit.Dp(12), 0, 0);
        var ascent = new AuroraButton(this, "打开 Ascent 发布页", Resource.Drawable.ic_arrow_right, ButtonKind.Secondary, small: true);
        ascent.Click += (_, _) => OpenInBrowser("https://github.com/4o3F/Ascent/releases");
        buttons.AddView(ascent, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f));
        var hoyoget = new AuroraButton(this, "打开 HoYoGet-Next 发布页", Resource.Drawable.ic_arrow_right, ButtonKind.Secondary, small: true);
        hoyoget.Click += (_, _) => OpenInBrowser("https://github.com/VanillaNahida/HoYoGet-Next/releases");
        buttons.AddView(hoyoget, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f) { LeftMargin = UiKit.Dp(7) });
        panel.AddView(buttons);
        BuildGuideTip(panel, tone, "只看五星统计不需要这一步。链接仅本次使用，记录保存在本机。");
        return panel;
    }

    private void BuildGuideHeader(LinearLayout panel, string gameKey, string title, string subtitle)
    {
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(new GameIconView(this, gameKey, 36), new LinearLayout.LayoutParams(UiKit.Dp(36), UiKit.Dp(36)) { RightMargin = UiKit.Dp(10) });
        var headText = new LinearLayout(this) { Orientation = Orientation.Vertical };
        headText.AddView(UiKit.Text(this, title, 15f, Palette.Text, bold: true));
        var subView = UiKit.Text(this, subtitle, 10.5f, Palette.Text3);
        subView.SetPadding(0, UiKit.Dp(3), 0, 0);
        headText.AddView(subView);
        head.AddView(headText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(head);
    }

    private void BuildGuideSteps(LinearLayout panel, Color tone, IReadOnlyList<(string Title, string Body)> steps)
    {
        for (var i = 0; i < steps.Count; i++)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetPadding(0, UiKit.Dp(i == 0 ? 12 : 9), 0, 0);
            var badge = UiKit.Text(this, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 11.5f, Palette.AccentInk, bold: true, mono: true);
            badge.Gravity = GravityFlags.Center;
            badge.Background = UiKit.RoundRect(tone, 999);
            row.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { TopMargin = UiKit.Dp(1), RightMargin = UiKit.Dp(10) });
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            col.AddView(UiKit.Text(this, steps[i].Title, 12.8f, Palette.Text, bold: true));
            var body = UiKit.Text(this, steps[i].Body, 11.2f, Palette.Text2);
            body.SetLineSpacing(0, 1.38f);
            body.SetPadding(0, UiKit.Dp(3), 0, 0);
            col.AddView(body);
            row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            panel.AddView(row);
        }
    }

    private void BuildGuideTip(LinearLayout panel, Color tone, string copy)
    {
        var tips = new LinearLayout(this) { Orientation = Orientation.Vertical };
        tips.SetPadding(UiKit.Dp(11), UiKit.Dp(8), UiKit.Dp(11), UiKit.Dp(9));
        tips.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.09f), 11, Palette.Alpha(tone, 0.25f), 1);
        var text = UiKit.Text(this, copy, 10.5f, Palette.Text2);
        text.SetLineSpacing(0, 1.34f);
        tips.AddView(text);
        panel.AddView(tips, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(12) });
    }
}
