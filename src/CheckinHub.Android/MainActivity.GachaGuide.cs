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
        if (rule.GameKey == "hsr") return BuildHsrFullHistoryGuide(rule);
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

    /// <summary>v3.10：星铁完整逐抽的手机本机取链教程；默认不再把云游戏当唯一入口，也不在首版内置日志抓取。</summary>
    private View BuildHsrFullHistoryGuide(GachaGameRule rule)
    {
        var tone = GachaGameTone(rule.GameKey);
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(new GameIconView(this, rule.GameKey, 36), new LinearLayout.LayoutParams(UiKit.Dp(36), UiKit.Dp(36)) { RightMargin = UiKit.Dp(10) });
        var headText = new LinearLayout(this) { Orientation = Orientation.Vertical };
        headText.AddView(UiKit.Text(this, "手机取完整逐抽 · 一次本机取链", 15f, Palette.Text, bold: true));
        var subView = UiKit.Text(this, "无需电脑、无需云游戏；在本机星铁打开一次跃迁历史即可产生官方授权链接", 10.5f, Palette.Text3);
        subView.SetLineSpacing(0, 1.35f); subView.SetPadding(0, UiKit.Dp(3), 0, 0); headText.AddView(subView);
        head.AddView(headText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)); panel.AddView(head);
        var why = UiKit.Text(this, "为什么官方统计之外还需要这一步？", 12f, tone, bold: true); why.SetPadding(0, UiKit.Dp(11), 0, 0); panel.AddView(why);
        var explanation = UiKit.Text(this, "官方跃迁统计接口只提供五星、官方 UP 标记、垫抽与池统计，不提供四星/三星逐抽。完整逐抽必须使用官方历史页签发的一次性 authkey；它在手机本地星铁打开「跃迁 → 查看详情 / 历史记录」时产生。下面的开源工具只在本机读取这次授权链接，不上传账号；本应用只接收你主动粘贴的链接并直接读取官方接口，不保存链接。", 11.2f, Palette.Text2);
        explanation.SetLineSpacing(0, 1.46f); explanation.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(2)); panel.AddView(explanation);
        var steps = new[] {
            ("选一个手机取链工具", "Android 首选 Ascent（AGPL-3.0，Android 11+ 无线调试，无需 Root/电脑，单手机完成；部分厂商机型限制见其 README）。备选 HoYoGet-Next（GPL-3.0，Android 7+，用 Shizuku/Stellar/Root 读取本机日志）或 wish-export（MIT，需 Shizuku/Root）。它们都是第三方开源项目，请只从项目发布页获取安装包并自行核对。"),
            ("在本机星铁打开一次跃迁历史", "进入游戏「跃迁 → 查看详情 / 历史记录」，等列表实际加载出来。只有历史页加载过，系统日志里才会出现含 authkey 的官方链接；未打开过历史页或日志已被系统轮转，就取不到。"),
            ("用工具复制完整链接", "按工具说明完成无线调试 / Shizuku 授权后，回到工具复制它捕获的官方完整链接。链接含临时授权，不要发给别人、不要截图公开；链接通常约 24 小时后失效，过期后重新按第 2 步取一次。"),
            ("粘贴回本应用读取完整逐抽", "回到本页点「完整逐抽：改用粘贴链接」，把完整链接粘贴进输入框并点「读取到本机」。将读取全部六类池（含角色/光锥联动）逐抽记录，先预览/合并，已有记录不会被清空；记录长期保存在本机。") };
        for (var i = 0; i < steps.Length; i++) {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal }; row.SetPadding(0, UiKit.Dp(i == 0 ? 12 : 9), 0, 0);
            var badge = UiKit.Text(this, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 11.5f, Palette.AccentInk, bold: true, mono: true); badge.Gravity = GravityFlags.Center; badge.Background = UiKit.RoundRect(tone, 999);
            row.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { TopMargin = UiKit.Dp(1), RightMargin = UiKit.Dp(10) });
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical }; col.AddView(UiKit.Text(this, steps[i].Item1, 12.8f, Palette.Text, bold: true));
            var body = UiKit.Text(this, steps[i].Item2, 11.2f, Palette.Text2); body.SetLineSpacing(0, 1.46f); body.SetPadding(0, UiKit.Dp(4), 0, 0); col.AddView(body);
            row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)); panel.AddView(row);
        }
        var buttons = new LinearLayout(this) { Orientation = Orientation.Horizontal }; buttons.SetPadding(0, UiKit.Dp(12), 0, 0);
        var ascent = new AuroraButton(this, "打开 Ascent 发布页", Resource.Drawable.ic_arrow_right, ButtonKind.Secondary, small: true);
        ascent.Click += (_, _) => OpenInBrowser("https://github.com/4o3F/Ascent/releases");
        buttons.AddView(ascent, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f));
        var hoyoget = new AuroraButton(this, "打开 HoYoGet-Next 发布页", Resource.Drawable.ic_arrow_right, ButtonKind.Secondary, small: true);
        hoyoget.Click += (_, _) => OpenInBrowser("https://github.com/VanillaNahida/HoYoGet-Next/releases");
        buttons.AddView(hoyoget, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f) { LeftMargin = UiKit.Dp(7) });
        panel.AddView(buttons);
        var tips = new LinearLayout(this) { Orientation = Orientation.Vertical }; tips.SetPadding(UiKit.Dp(11), UiKit.Dp(9), UiKit.Dp(11), UiKit.Dp(10)); tips.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.09f), 11, Palette.Alpha(tone, 0.25f), 1);
        tips.AddView(UiKit.Text(this, "边界与替代方式", 12f, tone, bold: true));
        var tipText = UiKit.Text(this, "• 只想要「还差多少抽必定出金」、五星是否 UP：直接用本页的官方统计即可，完全不需要进入游戏或云游戏；\n• 完整逐抽必须在本机游戏打开一次历史页；本应用不读取你的系统日志，也不保存第三方工具的账号或授权；\n• 不想进本机游戏时：已有的 UIGF / SRGF / 小助手导出文件可从下方「从 UIGF / SRGF 备份导入」恢复历史；iOS 可在本机用 Stream 本地抓包取链；云游戏读取不再作为默认推荐；\n• 风控/限流/验证出现时停止本次读取并保留旧记录，不自动重试、不反复登录；\n• 本地已有完整记录不会因为官方统计刷新或链接过期被删除或覆盖。", 11f, Palette.Text2);
        tipText.SetLineSpacing(0, 1.43f); tipText.SetPadding(0, UiKit.Dp(5), 0, 0); tips.AddView(tipText);
        panel.AddView(tips, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(12) }); return panel;
    }
}
