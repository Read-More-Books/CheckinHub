using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// v3.4：仅鸣潮保留官方云工具页读取教程；星铁自动直读实测失败、云游戏已撤下，不再向用户展示相关操作提示。
public partial class MainActivity
{
    private View BuildGachaImportGuide(GachaGameRule rule)
    {
        if (rule.GameKey != "wuwa") return new View(this);
        var tone = GachaGameTone(rule.GameKey);
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(new GameIconView(this, rule.GameKey, 36), new LinearLayout.LayoutParams(UiKit.Dp(36), UiKit.Dp(36)) { RightMargin = UiKit.Dp(10) });
        var headText = new LinearLayout(this) { Orientation = Orientation.Vertical };
        headText.AddView(UiKit.Text(this, "鸣潮云工具页 · 自动获取步骤", 15f, Palette.Text, bold: true));
        var subView = UiKit.Text(this, "在内置官方页面登录一次，自动打开唤取记录，预览后保存到本机", 10.5f, Palette.Text3);
        subView.SetLineSpacing(0, 1.35f); subView.SetPadding(0, UiKit.Dp(3), 0, 0); headText.AddView(subView);
        head.AddView(headText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)); panel.AddView(head);
        var why = UiKit.Text(this, "这次自动获取怎么工作？", 12f, tone, bold: true); why.SetPadding(0, UiKit.Dp(11), 0, 0); panel.AddView(why);
        var explanation = UiKit.Text(this, "点「云工具页自动获取」后，在内置页面完成官方登录。登录由库洛官方页面负责，本应用不读取账号密码或短信验证码。登录后官方页面会打开「唤取记录」，应用只读旁听这次官方请求，再用同一官方接口依次查询全部卡池。临时授权只在内存中使用，不上传，也不写入抽卡档案。拉取完先显示预览，只有你确认后才写入本机；已有记录不会因为本次失败而被清空。", 11.2f, Palette.Text2);
        explanation.SetLineSpacing(0, 1.46f); explanation.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(2)); panel.AddView(explanation);
        var steps = new[] {
            ("点「云工具页自动获取」", "切回本应用 → 底部「抽卡记录」→ 顶部选择「鸣潮」→ 在“读取官方抽卡记录”卡片点主按钮「云工具页自动获取」。应用会打开库洛官方的云工具页；不需要进入云游戏本体，也不需要排队或安装其他应用。"),
            ("在官方页面完成登录", "在官方工具页按自己的正常方式登录（例如手机号短信验证或官方扫码）。登录在官方页面内完成，本应用不读取、不保存账号密码，也不读取短信验证码。默认不保留网页登录状态；需要下次免登录时可在浏览器底部主动勾选保留，之后也可用「清除保留的网页登录状态」。"),
            ("登录后等它自动打开唤取记录", "登录完成后，应用会自动点开「唤取记录」并读取全部卡池。若约 30 秒内没有成功，页面会明确提示：请手动点击页面中的「唤取记录」卡片一次，其余由 App 完成。若官方页面不可用，可点「重新加载」或「改用粘贴链接」走下面的手动兜底。"),
            ("核对预览，再确认保存", "读取完成后会显示“新增 N 条、跳过重复 M 条”和各卡池最新时间。此时本机记录还未改动；点「确认保存到本机」后只追加新增记录。重复同一批不会重复计数，取消、断网、授权过期或接口异常都不会删除已有记录。同步成功后页面显示各卡池长期分析。") };
        for (var i = 0; i < steps.Length; i++) {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal }; row.SetPadding(0, UiKit.Dp(i == 0 ? 12 : 9), 0, 0);
            var badge = UiKit.Text(this, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 11.5f, Palette.AccentInk, bold: true, mono: true); badge.Gravity = GravityFlags.Center; badge.Background = UiKit.RoundRect(tone, 999);
            row.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { TopMargin = UiKit.Dp(1), RightMargin = UiKit.Dp(10) });
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical }; col.AddView(UiKit.Text(this, steps[i].Item1, 12.8f, Palette.Text, bold: true));
            var body = UiKit.Text(this, steps[i].Item2, 11.2f, Palette.Text2); body.SetLineSpacing(0, 1.46f); body.SetPadding(0, UiKit.Dp(4), 0, 0); col.AddView(body);
            row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)); panel.AddView(row);
        }
        var tips = new LinearLayout(this) { Orientation = Orientation.Vertical }; tips.SetPadding(UiKit.Dp(11), UiKit.Dp(9), UiKit.Dp(11), UiKit.Dp(10)); tips.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.09f), 11, Palette.Alpha(tone, 0.25f), 1);
        tips.AddView(UiKit.Text(this, "读不到时先看这里", 12f, tone, bold: true));
        var tipText = UiKit.Text(this, "• 没看到卡片或页面空白：检查网络后点「重新加载」；仍不可用就点「改用粘贴链接」，不会让你卡在空白页；\n• 已提示手动点击仍没反应：确认点的是带图标的「唤取记录」卡片一次；若提示授权过期，关闭后重新点「云工具页自动获取」再登录；\n• 提示“本次同步失败，已有记录不受影响”：授权过期、接口异常或断网都只影响这一次预览，不会清空本机；按对应提示稍后重试即可；\n• 短信验证码、密码和登录二维码只交给官方页面，不要发给别人或粘进陌生页面；应用不读取它们。默认不保留登录，勾选保留后由系统网页存储保管，可用「清除保留的网页登录状态」撤销；\n• 临时链接不会写进日志、抽卡档案或导出文件。手动兜底链接的有效期和是否失效由库洛官方控制，不会自动续期，旧记录永久保留。", 11f, Palette.Text2);
        tipText.SetLineSpacing(0, 1.43f); tipText.SetPadding(0, UiKit.Dp(5), 0, 0); tips.AddView(tipText);
        panel.AddView(tips, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(12) }); return panel;
    }
}
