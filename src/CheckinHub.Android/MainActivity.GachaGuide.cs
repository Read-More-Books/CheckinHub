using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// v3.3 崩铁/鸣潮抽卡链接手把手导入说明。只描述用户自己的官方记录页/分享入口，不引导第三方抓包、
// 不索取密码、不承诺一次性链接可以自动续期；步骤中的按钮文案可能随游戏版本略有不同。
public partial class MainActivity
{
    private View BuildGachaImportGuide(GachaGameRule rule)
    {
        var hsr = rule.GameKey == "hsr";
        if (!hsr && rule.GameKey != "wuwa") return new View(this);
        var tone = GachaGameTone(rule.GameKey);
        var title = hsr ? "崩铁抽卡链接 · 手把手导入" : "鸣潮抽卡链接 · 手把手导入";
        var sub = hsr ? "从游戏或米游社官方记录页复制链接，再到本应用读一次" : "从游戏内唤取记录分享链接，再到本应用读一次";
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(new GameIconView(this, rule.GameKey, 36), new LinearLayout.LayoutParams(UiKit.Dp(36), UiKit.Dp(36)) { RightMargin = UiKit.Dp(10) });
        var headText = new LinearLayout(this) { Orientation = Orientation.Vertical };
        headText.AddView(UiKit.Text(this, title, 15f, Palette.Text, bold: true));
        var subView = UiKit.Text(this, sub, 10.5f, Palette.Text3);
        subView.SetLineSpacing(0, 1.35f);
        subView.SetPadding(0, UiKit.Dp(3), 0, 0);
        headText.AddView(subView);
        head.AddView(headText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(head);
        var why = UiKit.Text(this, hsr ? "为什么要再做一次？" : "链接能一直自动更新吗？", 12f, tone, bold: true);
        why.SetPadding(0, UiKit.Dp(11), 0, 0);
        panel.AddView(why);
        var explanation = UiKit.Text(this, hsr
            ? "崩铁的抽卡链接是官方签发的短期只读授权，通常约 24 小时有效（以官方实际为准）。它不是可续期的账号绑定，过期后旧链接不能自己变出新授权；已读取的记录已经永久保存在本机。之后有新抽卡，按下面步骤复制一条新链接即可，旧记录不会丢。星铁暂不支持登录直读，这是已知限制。"
            : "鸣潮的分享链接主要携带 record_id / player_id 等短期读取凭据，有效期和是否失效由库洛官方控制，可能因过期、退出会话或更换环境失效。链接不会自动续期，也没有官方推送；已读取的记录已保存在本机。新抽卡后回游戏重新打开唤取记录再分享一次即可，旧记录不会丢。", 11.2f, Palette.Text2);
        explanation.SetLineSpacing(0, 1.46f);
        explanation.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(2));
        panel.AddView(explanation);

        var steps = hsr ? new[]
        {
            ("打开官方历史记录", "启动《崩坏：星穹铁道》，进入任意卡池的「跃迁」界面，点「历史记录」（部分版本在「查看详情」中）。若游戏内入口不方便，也可从米游社 App 内星铁的跃迁/抽卡记录入口进入官方记录页。页面按钮名称可能随版本略有不同。"),
            ("从官方页面复制完整链接", "等记录加载完成，点页面右上角「分享」或「…」，选择「复制链接」。若页面没有复制按钮，选择「在浏览器中打开」，再从浏览器地址栏复制整条网址。正确的链接应是一条 https 网址，含有 authkey=，并对应星铁（常见 game_biz=hkrpg_cn）；只截图、复制统计结果或分享口令不能读取。"),
            ("回 CheckinHub 粘贴并读取", "切回本应用 → 底部「抽卡记录」→ 在顶部选择「星铁」→ 在“读取官方抽卡记录”卡片点「使用分享链接」→ 长按输入框选择粘贴，把完整网址放进去 → 点「读取到本机」。读取时保持联网，尽量让本应用留在前台，等待进度提示完成。"),
            ("看到成功结果，之后这样更新", "成功后会出现“读取 N 条记录”的本机分析；重复导入只补充缺少的抽卡，不会重复计数。链接过期、抽了新卡或想纳入新记录时，从第 1 步重新复制最新官方链接，再粘贴读取。旧记录一直保留，不需要为了看旧记录每天重导。")
        } : new[]
        {
            ("在游戏里打开唤取记录", "启动《鸣潮》，进入「唤取」界面，点击记录入口「唤取记录」。它可能在卡池页面的角落或「更多」菜单中，具体位置随版本/机型略有差异。进入后先等唤取列表加载出来。"),
            ("用官方分享得到完整链接", "在唤取记录页点「分享」，选择「复制链接」。确认复制的是完整网址，而不是截图或只有标题的文字。链接通常含 record_id=（约 32 位字母数字）和 player_id=（数字），可能还有 server_id/svr_id。若系统分享出来的是带一段文字的网址，也可以把整段原样保留，本应用会从中提取需要的字段。"),
            ("回 CheckinHub 粘贴并读取", "切回本应用 → 底部「抽卡记录」→ 在顶部选择「鸣潮」。鸣潮的链接输入框会直接显示在“读取官方抽卡记录”卡片中；长按粘贴上一步的完整内容 → 点「读取到本机」。读取时保持联网，尽量把本应用留在前台；一次会按全部卡池读取并合并到本机。"),
            ("看到成功结果，之后这样更新", "成功后会出现“读取 N 条记录”的本机分析；重复读取同一份记录不会重复计数，部分旧记录不会被覆盖。下次抽了新卡、链接过期或失效时，回游戏按第 1 步重新打开唤取记录并分享最新链接，再来读取即可。旧记录永久保留，链接本身不会替你一直自动刷新。")
        };
        for (var i = 0; i < steps.Length; i++)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetPadding(0, UiKit.Dp(i == 0 ? 12 : 9), 0, 0);
            var badge = UiKit.Text(this, (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), 11.5f, Palette.AccentInk, bold: true, mono: true);
            badge.Gravity = GravityFlags.Center;
            badge.Background = UiKit.RoundRect(tone, 999);
            row.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { TopMargin = UiKit.Dp(1), RightMargin = UiKit.Dp(10) });
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            col.AddView(UiKit.Text(this, steps[i].Item1, 12.8f, Palette.Text, bold: true));
            var body = UiKit.Text(this, steps[i].Item2, 11.2f, Palette.Text2);
            body.SetLineSpacing(0, 1.46f);
            body.SetPadding(0, UiKit.Dp(4), 0, 0);
            col.AddView(body);
            row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            panel.AddView(row);
        }

        var tips = new LinearLayout(this) { Orientation = Orientation.Vertical };
        tips.SetPadding(UiKit.Dp(11), UiKit.Dp(9), UiKit.Dp(11), UiKit.Dp(10));
        tips.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.09f), 11, Palette.Alpha(tone, 0.25f), 1);
        var tipsTitle = UiKit.Text(this, "读不到时先看这里", 12f, tone, bold: true);
        tips.AddView(tipsTitle);
        var tipCopy = hsr
            ? "• 提示“未识别到 authkey”：复制到的不是完整记录网址，回第 2 步重新复制；\n• 提示“部分卡池读取失败”或链接过期：回官方记录页重新打开、重新复制最新链接，不要反复点旧链接；\n• 提示账号与链接不匹配：确认当前选的是星铁且链接属于该游戏账号；\n• 链接像密码一样敏感，不要发到群聊、截图公开或粘进陌生网站。本应用只在本次读取内存中使用，不把链接写入抽卡记录或长期凭证；\n• 抽取出现网络失败时保留已读记录，稍后重试即可，不需要因此反复重导。"
            : "• 提示“唤取链接已过期或无效”：回游戏重新打开唤取记录再分享最新链接，不要循环使用旧链接；\n• 提示“未识别到 record_id / player_id”：复制到的不是完整链接，回第 2 步使用官方分享的复制链接；\n• 提示部分失败或列表很久没更新：确认游戏内唤取记录能正常显示，稍后重新分享再试；\n• 记录链接也是短期读取凭据，不要发到群聊、公开截图或陌生网站。本应用只在本次读取内存中使用，不把链接写入抽卡档案；\n• 网络异常和平台限流是两回事；若官方提示验证或限流，请到官方 App 人工处理，不要连续重试。";
        var tipText = UiKit.Text(this, tipCopy, 11f, Palette.Text2);
        tipText.SetLineSpacing(0, 1.43f);
        tipText.SetPadding(0, UiKit.Dp(5), 0, 0);
        tips.AddView(tipText);
        panel.AddView(tips, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(12) });
        return panel;
    }
}
