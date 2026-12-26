using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;
using Path = System.IO.Path;

namespace CheckinHub.Android;

// 抽卡记录：官方记录分享链接只读导入，增量合并后只保存记录本体（不保存 authkey）。
// 统计口径均为本机可见历史；首条可见五星之前可能已被官方截断，不冒充完整保底区间。
public partial class MainActivity
{
    private GachaService? _gachaService;
    private string _gachaGame = "genshin";
    private string _gachaLinkInput = string.Empty;
    private bool _gachaFetching;
    private string _gachaMessage = string.Empty;
    private bool _gachaMessageError;
    private string _gachaProgressText = string.Empty;
    private CancellationTokenSource? _gachaCts;
    private int _gachaGeneration;
    private TextView? _gachaProgressLabel;
    private bool _gachaShowAllGold;
    private bool _gachaShowAllMonths;

    private void EnsureGachaService()
    {
        _gachaService ??= new GachaService(new GachaRecordStore(Path.Combine(_dataDirectory, "gacha-records")));
    }

    private void BuildGachaPage(LinearLayout content)
    {
        EnsureGachaService();
        var rule = GachaGameCatalog.Get(_gachaGame) ?? GachaGameCatalog.Get("genshin")!;
        var pageHeader = BuildPageHeader("抽卡记录", "原神 / 绝区零可登录直读 · 星铁 / 鸣潮支持链接或文件 · 只在本机统计", null);
        if (pageHeader != null)
        {
            content.AddView(pageHeader);
            if (_entranceAnimate) UiKit.StaggerIn(pageHeader, 0, true);
        }

        var importPanel = UiKit.GlassPanel(this);
        importPanel.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(14), UiKit.Dp(13));
        var intro = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        intro.SetGravity(GravityFlags.CenterVertical);
        var introIcon = new FrameLayout(this);
        introIcon.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.12f), 12);
        introIcon.AddView(UiKit.Icon(this, Resource.Drawable.ic_banner, 24, Palette.Violet),
            new FrameLayout.LayoutParams(UiKit.Dp(24), UiKit.Dp(24)) { Gravity = GravityFlags.Center });
        intro.AddView(introIcon, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(11) });
        var introText = new LinearLayout(this) { Orientation = Orientation.Vertical };
        introText.AddView(UiKit.Text(this, "读取官方抽卡记录", 15f, Palette.Text, bold: true));
        var introSub = UiKit.Text(this, "登录直读、官方只读链接、UIGF/SRGF 文件三种方式；不消耗资源，不替你抽卡", 10.5f, Palette.Text2);
        introSub.SetLineSpacing(0f, 1.3f);
        introSub.SetPadding(0, UiKit.Dp(3), 0, 0);
        introText.AddView(introSub);
        intro.AddView(introText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        importPanel.AddView(intro);

        // 游戏切换：显示本机已保存的条数，切换只改统计范围，不改已存记录。
        var gameScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var gameChips = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        gameChips.SetGravity(GravityFlags.CenterVertical);
        var chipTop = UiKit.Dp(13);
        gameChips.SetPadding(0, chipTop, 0, 0);
        foreach (var candidate in GachaGameCatalog.GameKeys)
        {
            var gameRule = GachaGameCatalog.Get(candidate);
            if (gameRule == null) continue;
            var key = gameRule.GameKey;
            var active = key == _gachaGame;
            var saved = _gachaService!.LoadLatestSummary(key)?.TotalPulls ?? 0;
            var label = saved > 0 ? $"{gameRule.DisplayName} · {saved}" : gameRule.DisplayName;
            var chip = UiKit.Text(this, label, 11.5f, active ? Palette.Violet : Palette.Text2, bold: active);
            chip.SetPadding(UiKit.Dp(11), UiKit.Dp(6), UiKit.Dp(11), UiKit.Dp(6));
            chip.Background = UiKit.Ripple(active
                ? UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.13f), 999, Palette.Alpha(Palette.Violet, 0.36f), 1)
                : UiKit.RoundRect(Palette.InkAlpha(7), 999, Palette.LineTint(24), 1), Palette.InkAlpha(20), 999);
            chip.Enabled = !_gachaFetching;
            chip.Alpha = _gachaFetching && !active ? 0.48f : 1f;
            chip.Clickable = true;
            chip.Click += (_, _) =>
            {
                if (_gachaFetching || _gachaGame == key) return;
                UiKit.Haptic(chip);
                _gachaGame = key;
                _gachaMessage = string.Empty;
                _gachaMessageError = false;
                _gachaShowAllGold = false;
                _gachaShowAllMonths = false;
                _gachaProgressText = string.Empty;
                RenderPage();
            };
            if (gameChips.ChildCount > 0)
            {
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(6) };
                gameChips.AddView(chip, lp);
            }
            else gameChips.AddView(chip);
        }
        gameScroll.AddView(gameChips, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        importPanel.AddView(gameScroll);
        AppendGachaLoginMethods(importPanel, rule);

        var input = new EditText(this)
        {
            Hint = rule.AuthKind == "wuwa" ? "粘贴唤取记录分享链接（含 record_id / player_id）" : "粘贴游戏内分享的抽卡记录链接（含 authkey）",
            Text = _gachaLinkInput,
            TextSize = 11.5f,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
            Enabled = !_gachaFetching,
        };
        input.SetTextColor(Palette.Text);
        input.SetHintTextColor(Palette.Text4);
        input.SetPadding(UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10));
        input.Background = UiKit.RoundRect(Palette.InputBg, 10, Palette.LineTint(28), 1);
        input.SetSingleLine(false);
        input.SetMaxLines(3);
        input.TextChanged += (_, e) => _gachaLinkInput = e.Text?.ToString() ?? string.Empty;
        var inputRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        inputRow.SetGravity(GravityFlags.CenterVertical);
        inputRow.SetPadding(0, UiKit.Dp(10), 0, 0);
        inputRow.AddView(input, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var fetchButton = new AuroraButton(this, _gachaFetching ? "读取中…" : "读取到本机", Resource.Drawable.ic_refresh, ButtonKind.Primary, small: true);
        fetchButton.Enabled = !_gachaFetching;
        fetchButton.Click += (_, _) => _ = FetchGachaAsync();
        inputRow.AddView(fetchButton, new LinearLayout.LayoutParams(UiKit.Dp(116), UiKit.Dp(42)) { LeftMargin = UiKit.Dp(8) });
        importPanel.AddView(inputRow);

        var hint = UiKit.Text(this, rule.AuthHint + "。链接只读一次、不保存 authkey；约 24 小时后过期，过期不影响已保存记录。", 11f, Palette.Text2);
        hint.SetLineSpacing(0f, 1.42f);
        hint.SetPadding(0, UiKit.Dp(5), 0, 0);
        importPanel.AddView(hint);
        var privacy = UiKit.Text(this, "仅向官方记录域名发送请求；数据留在本机。米游社三游戏使用 authkey，鸣潮使用 record_id / player_id。", 10f, Palette.Text4);
        privacy.SetLineSpacing(0f, 1.35f);
        privacy.SetPadding(0, UiKit.Dp(6), 0, 0);
        importPanel.AddView(privacy);

        var importDivider = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        importDivider.SetGravity(GravityFlags.CenterVertical);
        importDivider.SetPadding(0, UiKit.Dp(12), 0, 0);
        var ruleLine = new View(this);
        ruleLine.SetBackgroundColor(Palette.LineTint(32));
        importDivider.AddView(ruleLine, new LinearLayout.LayoutParams(0, Math.Max(1, UiKit.Dp(1)), 1f));
        var orLabel = UiKit.Text(this, "没有可用链接？从备份导入", 10f, Palette.Text3);
        orLabel.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(8), 0);
        importDivider.AddView(orLabel);
        var ruleLine2 = new View(this);
        ruleLine2.SetBackgroundColor(Palette.LineTint(32));
        importDivider.AddView(ruleLine2, new LinearLayout.LayoutParams(0, Math.Max(1, UiKit.Dp(1)), 1f));
        importPanel.AddView(importDivider);

        var fileButton = new AuroraButton(this, "选择 UIGF / SRGF 备份文件", Resource.Drawable.ic_folder_open, ButtonKind.Secondary, small: true);
        fileButton.Enabled = !_gachaFetching;
        fileButton.Click += (_, _) => { if (!_gachaFetching) OpenGachaImportFilePicker(); };
        importPanel.AddView(fileButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(9) });
        var fileHint = UiKit.Text(this, "离线导入其他开源工具导出的备份：UIGF v4.x（原神 / 星铁 / 绝区零）或 SRGF v1.0（星铁）。只读本地 JSON，不上传、不执行文件内容；鸣潮暂无通用互换格式。", 10f, Palette.Text4);
        fileHint.SetLineSpacing(0f, 1.38f);
        fileHint.SetPadding(0, UiKit.Dp(6), 0, 0);
        importPanel.AddView(fileHint);

        if (_gachaFetching)
        {
            _gachaProgressLabel = UiKit.Text(this, string.IsNullOrWhiteSpace(_gachaProgressText) ? "正在准备读取…" : _gachaProgressText, 11f, Palette.Violet, bold: true);
            _gachaProgressLabel.SetLineSpacing(0f, 1.35f);
            _gachaProgressLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            importPanel.AddView(_gachaProgressLabel);
        }
        else _gachaProgressLabel = null;
        if (!string.IsNullOrWhiteSpace(_gachaMessage))
        {
            var tone = _gachaMessageError ? Palette.Danger : Palette.Success;
            var messageBox = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            messageBox.SetGravity(GravityFlags.Top);
            messageBox.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
            messageBox.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.09f), 10, Palette.Alpha(tone, 0.23f), 1);
            var messageIcon = UiKit.Icon(this, _gachaMessageError ? Resource.Drawable.ic_alert_triangle : Resource.Drawable.ic_check_circle, 16, tone);
            messageBox.AddView(messageIcon, new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { TopMargin = UiKit.Dp(1), RightMargin = UiKit.Dp(7) });
            var messageView = UiKit.Text(this, _gachaMessage, 11f, tone, bold: false);
            messageView.SetLineSpacing(0f, 1.36f);
            messageBox.AddView(messageView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            importPanel.AddView(messageBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(9) });
        }
        AddWithTopMargin(content, importPanel, 2);

        var summary = _gachaService!.LoadLatestSummary(_gachaGame);
        if (summary != null && summary.Pools.Count > 0)
        {
            content.AddView(BuildGachaOverview(summary, rule));
            if (summary.Months.Count > 0)
                content.AddView(BuildGachaMonths(summary));
            if (summary.RecentFiveStars.Count > 0)
                content.AddView(BuildGachaGoldLog(summary));
            var poolHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            poolHead.SetGravity(GravityFlags.CenterVertical);
            poolHead.SetPadding(UiKit.Dp(4), UiKit.Dp(18), UiKit.Dp(4), UiKit.Dp(2));
            poolHead.AddView(UiKit.Text(this, "按卡池看保底", 15.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var poolCount = UiKit.Text(this, $"{summary.Pools.Count} 个卡池有记录", 10.5f, Palette.Text3);
            poolHead.AddView(poolCount);
            content.AddView(poolHead);
            foreach (var pool in summary.Pools)
                AddWithTopMargin(content, BuildGachaPoolCard(pool, summary.TopRank == 4 ? "S" : "5★"), 8);
            var foot = UiKit.Text(this, "保底、均抽、不歪率都只按本机可见记录计算；首条可见五星之前的历史可能被官方截断，不把它当完整垫抽。统计不是官方概率承诺。", 10f, Palette.Text4);
            foot.SetLineSpacing(0f, 1.4f);
            foot.SetPadding(UiKit.Dp(4), UiKit.Dp(12), UiKit.Dp(4), 0);
            content.AddView(foot);
        }
        else if (!_gachaFetching)
        {
            var empty = UiKit.GlassPanel(this);
            empty.SetPadding(UiKit.Dp(18), UiKit.Dp(25), UiKit.Dp(18), UiKit.Dp(25));
            var largeIcon = new GameIconView(this, _gachaGame, 80);
            empty.AddView(largeIcon, new LinearLayout.LayoutParams(UiKit.Dp(80), UiKit.Dp(80)));
            var title = UiKit.Text(this, $"{rule.DisplayName} · 还没有本地抽卡记录", 15f, Palette.Text, bold: true);
            title.Gravity = GravityFlags.CenterHorizontal;
            title.SetPadding(0, UiKit.Dp(13), 0, 0);
            empty.AddView(title);
            var desc = UiKit.Text(this, "打开游戏 → 记录 / 历史 → 分享复制链接，再回到这里粘贴读取。\n只拉取历史做本机统计，不会消耗任何游戏资源。", 11.5f, Palette.Text2);
            desc.SetLineSpacing(0f, 1.45f);
            desc.Gravity = GravityFlags.CenterHorizontal;
            desc.SetPadding(0, UiKit.Dp(7), 0, 0);
            empty.AddView(desc);
            AddWithTopMargin(content, empty, 12);
        }
    }

    private View BuildGachaOverview(GachaSummary summary, GachaGameRule rule)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(16), UiKit.Dp(17), UiKit.Dp(16), UiKit.Dp(16));
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new GameIconView(this, rule.GameKey, 58), new LinearLayout.LayoutParams(UiKit.Dp(58), UiKit.Dp(58)) { RightMargin = UiKit.Dp(12) });
        var identity = new LinearLayout(this) { Orientation = Orientation.Vertical };
        identity.AddView(UiKit.Text(this, rule.DisplayName, 18f, Palette.Text, bold: true));
        var meta = UiKit.Text(this, $"UID {summary.Uid} · 更新 {summary.UpdatedAt.LocalDateTime:MM-dd HH:mm}", 10.5f, Palette.Text3, mono: true);
        meta.SetPadding(0, UiKit.Dp(4), 0, 0);
        identity.AddView(meta);
        top.AddView(identity, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(top);

        var goldName = summary.TopRank == 4 ? "S 级" : "五星";
        var goldGlyph = summary.TopRank == 4 ? "S" : "5★";
        var metrics = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        metrics.SetPadding(0, UiKit.Dp(16), 0, 0);
        void Metric(string label, string value, Color tint)
        {
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var valueText = UiKit.Text(this, value, 22f, tint, bold: true, mono: true);
            col.AddView(valueText);
            var labelText = UiKit.Text(this, label, 10.5f, Palette.Text3);
            labelText.SetPadding(0, UiKit.Dp(3), 0, 0);
            col.AddView(labelText);
            metrics.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        Metric("可见总抽数", summary.TotalPulls.ToString(), Palette.Text);
        Metric($"出金 · {goldName}", summary.TopCount.ToString(), Palette.Amber);
        Metric("平均出金抽数", summary.AverageTop.HasValue ? summary.AverageTop.Value.ToString("0.0") : "—", Palette.Violet);
        panel.AddView(metrics);
        var rate = UiKit.Text(this, $"出金率 {summary.TopRate:0.00}%（{summary.TopCount}/{summary.TotalPulls}） · 四星 {summary.FourCount} 次 · 已确认完整出金区间 {summary.CompleteIntervals} 段", 10.5f, Palette.Text2);
        rate.SetLineSpacing(0f, 1.4f);
        rate.SetPadding(0, UiKit.Dp(12), 0, 0);
        panel.AddView(rate);
        var judged = summary.UpCount + summary.OffBannerCount;
        if (judged > 0)
        {
            var winRate = summary.UpCount * 100.0 / judged;
            var upBox = new LinearLayout(this) { Orientation = Orientation.Vertical };
            upBox.SetPadding(UiKit.Dp(11), UiKit.Dp(9), UiKit.Dp(11), UiKit.Dp(9));
            upBox.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.09f), 11, Palette.Alpha(Palette.Violet, 0.20f), 1);
            var upLine = UiKit.Text(this, $"角色活动池 · 不歪率 {winRate:0.0}%", 12f, Palette.Violet, bold: true);
            upBox.AddView(upLine);
            var upDetail = UiKit.Text(this, $"UP 命中 {summary.UpCount} 次 · 歪到常驻 {summary.OffBannerCount} 次" + (summary.VerdictUnknownCount > 0 ? $" · 其中 {summary.VerdictUnknownCount} 次无法判定" : string.Empty), 10.5f, Palette.Text2);
            upDetail.SetLineSpacing(0f, 1.35f);
            upDetail.SetPadding(0, UiKit.Dp(3), 0, 0);
            upBox.AddView(upDetail);
            panel.AddView(upBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(11) });
        }
        else if (summary.FourCount == 0 && summary.TopCount > 0)
        {
            // 没有可判定的角色池金数时保持安静，不把武器/常驻/鸣潮套入 50:50。
        }
        if (!summary.AverageTop.HasValue && summary.TotalPulls > 0)
        {
            var avgNote = UiKit.Text(this, "出金区间：至少再确认一次出金，才有完整的上下两金间隔；当前不报平均抽数，避免拿截断的首金冒充。", 10f, Palette.Text4);
            avgNote.SetLineSpacing(0f, 1.38f);
            avgNote.SetPadding(0, UiKit.Dp(9), 0, 0);
            panel.AddView(avgNote);
        }
        return panel;
    }

    private View BuildGachaMonths(GachaSummary summary)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(14), UiKit.Dp(13));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(UiKit.Text(this, "每月抽卡量", 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (summary.Months.Count > 6)
        {
            var toggle = UiKit.Text(this, _gachaShowAllMonths ? "收起" : $"全部 {summary.Months.Count} 个月", 10.5f, Palette.Violet, bold: true);
            toggle.SetPadding(UiKit.Dp(8), UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4));
            toggle.Clickable = true;
            toggle.Click += (_, _) => { _gachaShowAllMonths = !_gachaShowAllMonths; RenderPage(); };
            head.AddView(toggle);
        }
        panel.AddView(head);
        var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var tiles = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tiles.SetPadding(0, UiKit.Dp(10), 0, 0);
        var months = _gachaShowAllMonths ? summary.Months : summary.Months.Take(6).ToList();
        foreach (var month in months)
        {
            var tile = new LinearLayout(this) { Orientation = Orientation.Vertical };
            tile.SetPadding(UiKit.Dp(11), UiKit.Dp(9), UiKit.Dp(11), UiKit.Dp(9));
            tile.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.08f), 11, Palette.LineTint(22), 1);
            tile.AddView(UiKit.Text(this, month.YearMonth, 9.5f, Palette.Text3, mono: true));
            tile.AddView(UiKit.Text(this, month.TopCount > 0 ? $"{month.Total} 抽 · 出金 {month.TopCount}" : $"{month.Total} 抽 · 未出金", 11f, Palette.Text, bold: true));
            var tileLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
            if (tiles.ChildCount > 0) tileLp.LeftMargin = UiKit.Dp(7);
            tiles.AddView(tile, tileLp);
        }
        scroll.AddView(tiles, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        panel.AddView(scroll);
        var note = UiKit.Text(this, _gachaShowAllMonths ? "按记录时间所在自然月汇总；仅代表已导入的部分，不等于完整充值或消费。" : (_gachaShowAllMonths ? string.Empty : "显示最近 6 个有记录的自然月；仅代表已导入的部分。"), 10f, Palette.Text4);
        note.SetPadding(0, UiKit.Dp(8), 0, 0);
        note.Visibility = months.Count < summary.Months.Count || _gachaShowAllMonths ? ViewStates.Visible : ViewStates.Gone;
        panel.AddView(note);
        return panel;
    }

    private View BuildGachaGoldLog(GachaSummary summary)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(14), UiKit.Dp(11));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(UiKit.Text(this, "最近出金", 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var total = UiKit.Text(this, $"最近 {summary.RecentFiveStars.Count} 条可见五星", 10.5f, Palette.Text3);
        head.AddView(total);
        panel.AddView(head);
        var visible = summary.RecentFiveStars.Take(_gachaShowAllGold ? 50 : 8).ToList();
        var goldTone = summary.TopRank == 4 ? Palette.Amber : Palette.Amber;
        var first = true;
        foreach (var hit in visible)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetPadding(0, UiKit.Dp(first ? 10 : 8), 0, UiKit.Dp(8));
            if (!first) row.SetBackgroundColor(Color.Transparent);
            var badge = UiKit.Text(this, summary.TopRank == 4 ? "S" : "5★", 12.5f, goldTone, bold: true, mono: true);
            badge.SetPadding(UiKit.Dp(8), UiKit.Dp(5), UiKit.Dp(8), UiKit.Dp(5));
            badge.Background = UiKit.RoundRect(Palette.Alpha(Palette.Amber, 0.13f), 8, Palette.Alpha(Palette.Amber, 0.28f), 1);
            row.AddView(badge, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = UiKit.Dp(10), TopMargin = UiKit.Dp(1) });
            var mid = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var name = UiKit.Text(this, string.IsNullOrWhiteSpace(hit.Name) ? "未命名五星" : hit.Name, 13.5f, Palette.Text, bold: true);
            name.SetLineSpacing(0f, 1.22f);
            mid.AddView(name);
            var context = UiKit.Text(this, $"{hit.PoolLabel} · {ShortGachaTime(hit.Time)}", 10f, Palette.Text3);
            context.SetLineSpacing(0f, 1.3f);
            context.SetPadding(0, UiKit.Dp(3), 0, 0);
            mid.AddView(context);
            row.AddView(mid, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var pity = UiKit.Text(this, hit.IntervalComplete ? $"第 {hit.Pity} 抽" : $"可见 {hit.Pity} 抽", 11f, hit.IntervalComplete ? Palette.Text : Palette.Text3, bold: true, mono: true);
            pity.Gravity = GravityFlags.End;
            right.AddView(pity);
            if (hit.IsFeatured == true || hit.IsFeatured == false)
            {
                var off = hit.IsFeatured == false;
                var tint = off ? Palette.Danger : Palette.Success;
                var verdict = UiKit.Text(this, off ? "歪到常驻" : "UP 命中", 9.5f, tint, bold: true);
                verdict.SetPadding(UiKit.Dp(7), UiKit.Dp(3), UiKit.Dp(7), UiKit.Dp(3));
                verdict.Background = UiKit.RoundRect(Palette.Alpha(tint, 0.10f), 999, Palette.Alpha(tint, 0.24f), 1);
                right.AddView(verdict, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(4) });
            }
            row.AddView(right, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(8) });
            panel.AddView(row);
            if (!ReferenceEquals(hit, visible[^1])) panel.AddView(UiKit.Divider(this, Palette.LineTint(14)));
            first = false;
        }
        if (summary.RecentFiveStars.Count > 8)
        {
            var more = UiKit.Text(this, _gachaShowAllGold ? "收起出金列表" : $"展开最近 {summary.RecentFiveStars.Count} 条五星记录", 11f, Palette.Violet, bold: true);
            more.Gravity = GravityFlags.Center;
            more.SetPadding(0, UiKit.Dp(9), 0, UiKit.Dp(4));
            more.Clickable = true;
            more.Click += (_, _) => { _gachaShowAllGold = !_gachaShowAllGold; RenderPage(); };
            panel.AddView(more);
        }
        var scopeNote = UiKit.Text(this, "「第 N 抽」= 距上一条可见五星；首条可见五星只显示可见抽数。UP/歪按已知常驻名单保守归类，新常驻或联动规则可能无法判定。", 10f, Palette.Text4);
        scopeNote.SetLineSpacing(0f, 1.38f);
        scopeNote.SetPadding(0, UiKit.Dp(6), 0, 0);
        panel.AddView(scopeNote);
        return panel;
    }

    private View BuildGachaPoolCard(GachaPoolStats pool, string topGlyph)
    {
        var card = UiKit.GlassPanel(this);
        card.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(14));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        var label = UiKit.Text(this, pool.Label, 15f, Palette.Text, bold: true);
        label.SetLineSpacing(0f, 1.24f);
        head.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var total = UiKit.Text(this, $"累计 {pool.Total} 抽", 10.5f, Palette.Text2, bold: true, mono: true);
        total.SetPadding(UiKit.Dp(8), UiKit.Dp(3), UiKit.Dp(8), UiKit.Dp(3));
        total.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(24), 1);
        head.AddView(total);
        card.AddView(head);

        if (pool.HardPity > 0)
        {
            var remaining = pool.HardPity - pool.CurrentPity;
            string pityLine;
            if (pool.CurrentPityIsLowerBound)
                pityLine = $"已记录 {pool.CurrentPity} 抽未见五星，真实垫抽可能更高";
            else if (remaining <= 0)
                pityLine = $"当前垫了 {pool.CurrentPity} 抽 · 已达硬保底，记录可能不完整";
            else
                pityLine = $"当前垫了 {pool.CurrentPity}/{pool.HardPity} 抽 · 最多再 {remaining} 抽必出五星";
            var near = pool.CurrentPityIsLowerBound ? pool.CurrentPity >= pool.HardPity - 10 : remaining <= 10;
            var pityColor = near ? Palette.Warning : Palette.Text2;
            var pityText = UiKit.Text(this, pityLine, 11.5f, pityColor, bold: true);
            pityText.SetLineSpacing(0f, 1.35f);
            pityText.SetPadding(0, UiKit.Dp(8), 0, 0);
            card.AddView(pityText);
            var progress = BuildInfoProgress(Math.Min(pool.CurrentPity, pool.HardPity), pool.HardPity, near ? Palette.Warning : Palette.Violet);
            card.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(5)) { TopMargin = UiKit.Dp(7) });
            if (pool.FourHardPity > 0)
            {
                var four = UiKit.Text(this, $"四星或以上保底：已垫 {pool.CurrentFourPity}/{pool.FourHardPity}", 10.5f, Palette.Text3);
                four.SetPadding(0, UiKit.Dp(7), 0, 0);
                card.AddView(four);
            }
        }
        else
        {
            var countOnly = UiKit.Text(this, $"该卡池未登记硬保底规则，仅统计实际抽数与出金，不套用其它卡池保底。", 11f, Palette.Text3);
            countOnly.SetLineSpacing(0f, 1.35f);
            countOnly.SetPadding(0, UiKit.Dp(8), 0, 0);
            card.AddView(countOnly);
        }

        var line = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        line.SetPadding(0, UiKit.Dp(6), 0, 0);
        line.SetGravity(GravityFlags.Top);
        string avg = pool.AverageTop.HasValue ? $"{pool.AverageTop.Value:0.0} 抽" : "—";
        var stats = UiKit.Text(this, $"出金 {topGlyph} × {pool.TopCount} · 出金率 {pool.TopRate:0.00}% · 平均间隔 {avg} · 四星 {pool.FourCount}", 11.5f, Palette.Text, bold: true);
        stats.SetLineSpacing(0f, 1.42f);
        line.AddView(stats, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(line);
        if (!pool.AverageTop.HasValue && pool.TopCount == 1)
        {
            var explainAvg = UiKit.Text(this, "平均间隔 —：目前只有 1 条可见五星，缺少它之前的完整出金区间。", 10f, Palette.Text4);
            explainAvg.SetLineSpacing(0f, 1.35f);
            explainAvg.SetPadding(0, UiKit.Dp(4), 0, 0);
            card.AddView(explainAvg);
        }
        if (pool.UpWinRate.HasValue)
        {
            var up = UiKit.Text(this, $"角色活动池不歪率 {pool.UpWinRate.Value:0.0}% · UP {pool.UpCount} · 歪到常驻 {pool.OffBannerCount}" + (pool.VerdictUnknownCount > 0 ? $" · 未判定 {pool.VerdictUnknownCount}" : string.Empty), 11f, Palette.Violet, bold: true);
            up.SetLineSpacing(0f, 1.38f);
            up.SetPadding(0, UiKit.Dp(6), 0, 0);
            card.AddView(up);
        }
        if (pool.FiveStars.Count > 0)
        {
            var recent = pool.FiveStars.Take(3).ToList();
            var recentLabel = UiKit.Text(this, "本池最近出金", 10.5f, Palette.Text3, bold: true);
            recentLabel.SetPadding(0, UiKit.Dp(11), 0, UiKit.Dp(2));
            card.AddView(recentLabel);
            foreach (var hit in recent)
            {
                var goldRow = UiKit.Text(this, $"{hit.Name}  ·  {(hit.IntervalComplete ? $"第 {hit.Pity} 抽" : $"可见 {hit.Pity} 抽")}  ·  {ShortGachaTime(hit.Time)}", 11f, Palette.Text2);
                goldRow.SetLineSpacing(0f, 1.35f);
                goldRow.SetPadding(0, UiKit.Dp(3), 0, 0);
                card.AddView(goldRow);
            }
            if (pool.FiveStars.Count > recent.Count)
            {
                var more = UiKit.Text(this, $"本池共 {pool.FiveStars.Count} 条五星记录，可在上方「最近出金」展开查看。", 10f, Palette.Text4);
                more.SetPadding(0, UiKit.Dp(5), 0, 0);
                card.AddView(more);
            }
        }
        else
        {
            var none = UiKit.Text(this, topGlyph == "S" ? "这个卡池还没有可见 S 级记录。" : "这个卡池还没有可见五星记录。", 10.5f, Palette.Text3);
            none.SetPadding(0, UiKit.Dp(7), 0, 0);
            card.AddView(none);
        }
        return card;
    }

    private static string ShortGachaTime(string? time)
    {
        var value = (time ?? string.Empty).Trim();
        return value.Length >= 16 ? value[5..16] : value;
    }

    private async Task FetchGachaAsync()
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        var rule = GachaGameCatalog.Get(_gachaGame);
        if (rule == null) return;
        var input = _gachaLinkInput.Trim();
        if (input.Length == 0)
        {
            _gachaMessage = rule.AuthHint;
            _gachaMessageError = true;
            RenderPage();
            return;
        }
        var gameKey = _gachaGame;
        UiKit.HideSoftKeyboard(this);
        await RunGachaFetchAsync(gameKey,
            (ct, progress) => _gachaService!.FetchAndUpdateAsync(gameKey, input, ct, progress),
            clearLinkInputOnSuccess: true);
    }

    /// <summary>登录态直读：优先复用 App 已加密保存的米游社会话，只签发一次性只读 authkey，不新增或改写账号。</summary>
    private async Task FetchGachaFromStoredLoginAsync(GachaStoredLogin login)
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        UiKit.HideSoftKeyboard(this);
        var account = login.Account;
        var deviceId = account.MetaValue("deviceId");
        if (string.IsNullOrWhiteSpace(deviceId)) deviceId = _profile.Settings.DeviceId;
        await RunGachaFetchAsync(login.GameKey, (ct, progress) => GachaLoginService.FetchWithStoredCredentialsAsync(
            _gachaService!, login.GameKey, login.Role.Uid, login.Role.Region,
            account.Secret("stoken"), account.Secret("mid"), account.Secret("uid"),
            deviceId, account.MetaValue("deviceFp"), ct, progress), clearLinkInputOnSuccess: false);
    }

    /// <summary>刚扫码确认的会话只存在于内存；换到 authkey 后在本次拉取结束即释放。</summary>
    private async Task FetchGachaFromIssuedAsync(string gameKey, GachaIssuedAuthorization issued)
    {
        if (_gachaFetching || !issued.Ok) return;
        EnsureGachaService();
        await RunGachaFetchAsync(gameKey,
            (ct, progress) => _gachaService!.FetchWithLinkAsync(gameKey, issued.ToLinkInfo(), ct, progress),
            clearLinkInputOnSuccess: false);
    }

    private async Task RunGachaFetchAsync(
        string gameKey, Func<CancellationToken, IProgress<string>, Task<GachaFetchResult>> operation, bool clearLinkInputOnSuccess)
    {
        if (_gachaFetching) return;
        _gachaFetching = true;
        _gachaGame = gameKey;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaProgressText = "正在准备读取…";
        _gachaCts?.Dispose();
        _gachaCts = new CancellationTokenSource();
        var token = _gachaCts.Token;
        var generation = ++_gachaGeneration;
        RenderPage();
        var progress = new Progress<string>(text =>
        {
            if (generation != _gachaGeneration) return;
            _gachaProgressText = text;
            if (_gachaProgressLabel != null) _gachaProgressLabel.Text = text;
        });
        try
        {
            var result = await operation(token, progress);
            if (generation != _gachaGeneration) return;
            _gachaMessage = result.Message;
            _gachaMessageError = result.State is not GachaFetchState.Ok;
            if (result.State == GachaFetchState.Ok || result.Summary != null)
            {
                if (clearLinkInputOnSuccess) _gachaLinkInput = string.Empty;
                _gachaShowAllGold = false;
                _gachaShowAllMonths = false;
            }
            SetStatus(result.Message);
            if (result.State == GachaFetchState.Ok)
            {
                UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
                ShowToast($"抽卡记录已更新 · 新增 {result.AddedCount} 条");
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _gachaGeneration)
            {
                _gachaProgressText = string.Empty;
                _gachaMessage = "读取没有完成：" + ex.Message + "；已保存的旧记录不受影响。";
                _gachaMessageError = true;
            }
        }
        finally
        {
            if (generation == _gachaGeneration)
            {
                _gachaFetching = false;
                _gachaProgressText = string.Empty;
                _gachaProgressLabel = null;
                if (_page == AppPage.Gacha)
                {
                    UpdateStatusBar();
                    RenderPage();
                }
            }
        }
    }
}
