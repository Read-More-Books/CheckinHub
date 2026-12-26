
using System.Globalization;
using Android.Content;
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

// v1.4：游戏是抽卡页的第一层分类；记录只读入本机，结果以图形化概览、出金进度与月度柱条呈现。
public partial class MainActivity
{
    private GachaService? _gachaService;
    private string _gachaGame = "genshin";
    private string _gachaLinkInput = string.Empty;
    private bool _gachaShowLinkImport;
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

    private static string GachaShortGameName(string key) => key switch
    {
        "genshin" => "原神",
        "hsr" => "星铁",
        "zzz" => "绝区零",
        "wuwa" => "鸣潮",
        _ => key,
    };

    private Color GachaGameTone(string key) => key switch
    {
        // 参考四张水彩书签的色序：苔绿 / 烟蓝 / 藕紫 / 胭脂粉；仅作视觉着色，图仍是随包官方游戏图标。
        "genshin" => Palette.Accent,
        "hsr" => Palette.Info,
        "zzz" => Palette.Violet,
        "wuwa" => Palette.Coral,
        _ => Palette.SageRose,
    };

    /// <summary>语义归类来自 Core 的可单测目录；UI 只把角色映射为冷蓝、武器族映射为暖金。</summary>
    private static BannerPoolType GachaPoolKind(string gameKey, string poolType)
        => GachaItemClassifier.FromPool(gameKey, poolType);

    private static bool GachaIsWeaponKind(BannerPoolType kind)
        => GachaItemClassifier.IsWeapon(kind);

    /// <summary>角色与武器各自固定用色：角色冷蓝，武器/光锥/音擎暖金；混合池保持正文色。</summary>
    private Color GachaKindTone(BannerPoolType kind)
    {
        if (GachaItemClassifier.IsCharacter(kind)) return Palette.Info;
        if (GachaItemClassifier.IsWeapon(kind)) return Palette.Amber;
        return Palette.Text;
    }

    private static int GachaKindIcon(BannerPoolType kind)
    {
        if (GachaItemClassifier.IsCharacter(kind)) return Resource.Drawable.ic_character;
        if (GachaItemClassifier.IsWeapon(kind)) return Resource.Drawable.ic_weapon;
        return Resource.Drawable.ic_gacha;
    }

    private static BannerPoolType GachaRecordKind(string gameKey, string poolType, string? itemType)
        => GachaItemClassifier.FromRecord(gameKey, poolType, itemType);

    /// <summary>出金物品优先用内置官方美术；仅真实解码成功才返回，图鉴没有或资产读取失败时由调用方保留原类别兜底。</summary>
    private OfficialItemIconView? TryGachaOfficialArt(string gameKey, string? itemName, float sizeDp)
    {
        var path = GachaOfficialIconCatalog.AssetPath(gameKey, itemName);
        if (path == null) return null;
        var view = new OfficialItemIconView(this, path, sizeDp);
        return view.HasBitmap ? view : null;
    }

    /// <summary>四游戏一级切换。每项保留本机抽数作为预览，点击只切换页面，不会混合统计或改动记录。</summary>
    private View BuildGachaGameSelector()
    {
        var wrap = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        wrap.SetGravity(GravityFlags.CenterVertical);
        var keys = GachaGameCatalog.GameKeys;
        for (var index = 0; index < keys.Count; index++)
        {
            var key = keys[index];
            var active = key == _gachaGame;
            var tone = GachaGameTone(key);
            var saved = _gachaService!.LoadLatestSummary(key)?.TotalPulls ?? 0;

            // 四枚纵向水彩书签：官方彩色游戏图标是唯一主体，下面仅短名与本机记录数。
            // 选中态加浓同色洗染、描边与底部短横，并同步无障碍当前项描述，不只靠颜色。
            var tile = new LinearLayout(this) { Orientation = Orientation.Vertical };
            tile.SetGravity(GravityFlags.CenterHorizontal);
            tile.SetMinimumHeight(UiKit.Dp(112));
            tile.SetPadding(UiKit.Dp(3), UiKit.Dp(11), UiKit.Dp(3), UiKit.Dp(8));
            tile.ContentDescription = $"{GachaShortGameName(key)}，{(saved > 0 ? saved.ToString("N0") + " 抽" : "暂无记录")}{(active ? "，当前选中" : string.Empty)}";
            tile.Background = UiKit.Ripple(active
                ? UiKit.RoundRect(Palette.Alpha(tone, 0.17f), 20, Palette.Alpha(tone, 0.64f), 1.6f)
                : UiKit.RoundRect(Palette.Alpha(tone, 0.075f), 20, Palette.Alpha(tone, 0.23f), 1f), Palette.InkAlpha(18), 20);
            tile.Clickable = true;
            tile.Focusable = true;
            tile.Enabled = !_gachaFetching;
            tile.Alpha = _gachaFetching && !active ? 0.46f : 1f;

            tile.AddView(new GameIconView(this, key, 46), new LinearLayout.LayoutParams(UiKit.Dp(46), UiKit.Dp(46)));
            var title = UiKit.Text(this, GachaShortGameName(key), 13.5f, active ? tone : Palette.Text, bold: active);
            title.Gravity = GravityFlags.CenterHorizontal;
            title.SetSingleLine(true);
            tile.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(7) });
            var count = UiKit.Text(this, saved > 0 ? $"{saved:N0} 抽" : "暂无记录", 9.5f, active ? tone : Palette.Text3, mono: saved > 0);
            count.Gravity = GravityFlags.CenterHorizontal;
            count.SetSingleLine(true);
            tile.AddView(count, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(4) });
            var underline = new View(this);
            underline.Background = UiKit.RoundRect(active ? tone : Color.Transparent, 999);
            tile.AddView(underline, new LinearLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(3)) { TopMargin = UiKit.Dp(5) });

            tile.Click += (_, _) =>
            {
                if (_gachaFetching || _gachaGame == key) return;
                UiKit.Haptic(tile);
                _gachaGame = key;
                _gachaLinkInput = string.Empty;
                _gachaShowLinkImport = false;
                _gachaMessage = string.Empty;
                _gachaMessageError = false;
                _gachaShowAllGold = false;
                _gachaShowAllMonths = false;
                _gachaProgressText = string.Empty;
                RenderPage();
            };
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            if (index > 0) lp.LeftMargin = UiKit.Dp(6);
            wrap.AddView(tile, lp);
        }
        return wrap;
    }

    private void BuildGachaPage(LinearLayout content)
    {
        EnsureGachaService();
        var rule = GachaGameCatalog.Get(_gachaGame) ?? GachaGameCatalog.Get("genshin")!;
        var tone = GachaGameTone(rule.GameKey);
        var pageHeader = BuildPageHeader("抽卡记录", "选择游戏，查看本机抽卡分析", null);
        if (pageHeader != null)
        {
            content.AddView(pageHeader);
            if (_entranceAnimate) UiKit.StaggerIn(pageHeader, 0, true);
        }

        // 游戏切换放在所有操作之前：先选游戏，再进入该游戏专属的读取区与详情。
        AddWithTopMargin(content, BuildGachaGameSelector(), 2);

        var importPanel = UiKit.GlassPanel(this);
        importPanel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        var intro = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        intro.SetGravity(GravityFlags.CenterVertical);
        intro.AddView(new GameIconView(this, rule.GameKey, 44), new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(11) });
        intro.AddView(UiKit.Text(this, "读取官方抽卡记录", 15.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        importPanel.AddView(intro);

        // Genshin/ZZZ: already-logged-in account first. HSR: concise limitation. Wuwa: no dead login control.
        AppendGachaLoginMethods(importPanel, rule);

        var preferFile = rule.GameKey == "hsr";
        var archiveImportsOnly = rule.GameKey == "wuwa";
        var fileButton = new AuroraButton(this, preferFile ? "选择 UIGF / SRGF 备份文件" : "从 UIGF / SRGF 备份导入",
            Resource.Drawable.ic_folder_open, preferFile ? ButtonKind.Primary : ButtonKind.Secondary, small: true);
        if (archiveImportsOnly) fileButton.Text = "导入 CheckinHub 抽卡档案";
        fileButton.Enabled = !_gachaFetching;
        fileButton.Click += (_, _) => { if (!_gachaFetching) OpenGachaImportFilePicker(); };
        importPanel.AddView(fileButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(10) });
        var fileHint = UiKit.Text(this, archiveImportsOnly
            ? "可恢复本应用导出的长期档案（含鸣潮）；UIGF 目前没有鸣潮分区"
            : "支持 UIGF v4（原神 / 星铁 / 绝区零）与 SRGF（星铁）；也可恢复本应用导出的长期档案", 9.5f, Palette.Text4);
        fileHint.SetLineSpacing(0f, 1.28f);
        fileHint.SetPadding(0, UiKit.Dp(5), 0, 0);
        importPanel.AddView(fileHint);
        if (_gachaService!.HasLocalArchive())
        {
            // 导出是记录副本，所有游戏（含鸣潮）共用；跨卸载/换机恢复靠用户选择的文件，不需要再取一次链接。
            var exportButton = new AuroraButton(this, "导出本机抽卡档案（长期备份）", Resource.Drawable.ic_download, ButtonKind.Secondary, small: true);
            exportButton.Enabled = !_gachaFetching;
            exportButton.Click += (_, _) => { if (!_gachaFetching) StartGachaArchiveExport(); };
            importPanel.AddView(exportButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(7) });
        }

        // Manual share link is deliberately collapsed for supported games: it is the fallback, not the main chore.
        if (rule.AuthKind != "wuwa")
        {
            var linkToggle = new AuroraButton(this, _gachaShowLinkImport ? "收起分享链接" : "使用分享链接", Resource.Drawable.ic_arrow_right, ButtonKind.Ghost, small: true);
            linkToggle.Enabled = !_gachaFetching;
            linkToggle.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                _gachaShowLinkImport = !_gachaShowLinkImport;
                RenderPage();
            };
            importPanel.AddView(linkToggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36)) { TopMargin = UiKit.Dp(7) });
        }

        if (rule.AuthKind == "wuwa" || _gachaShowLinkImport)
        {
            var input = new EditText(this)
            {
                Hint = "粘贴抽卡记录分享链接",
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
            inputRow.SetPadding(0, UiKit.Dp(9), 0, 0);
            inputRow.AddView(input, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var fetchButton = new AuroraButton(this, _gachaFetching ? "读取中…" : "读取到本机", Resource.Drawable.ic_refresh, ButtonKind.Primary, small: true);
            fetchButton.Enabled = !_gachaFetching;
            fetchButton.Click += (_, _) => _ = FetchGachaAsync();
            inputRow.AddView(fetchButton, new LinearLayout.LayoutParams(UiKit.Dp(108), UiKit.Dp(42)) { LeftMargin = UiKit.Dp(8) });
            importPanel.AddView(inputRow);
            var expiryCopy = rule.AuthKind == "wuwa"
                ? "链接有效期由库洛官方控制，过期或失效后请重新打开唤取记录再分享。"
                : "链接约 24 小时后过期（以官方实际为准），过期后请重新获取最新链接。";
            var hint = UiKit.Text(this, rule.AuthHint + "。" + expiryCopy, 10.5f, Palette.Text2);
            hint.SetLineSpacing(0f, 1.38f);
            hint.SetPadding(0, UiKit.Dp(6), 0, 0);
            importPanel.AddView(hint);
            var savedHint = UiKit.Text(this, "过期的是链接授权；读取后的记录长期保存在本机，不受链接过期影响。", 10.5f, Palette.Text2);
            savedHint.SetLineSpacing(0f, 1.38f);
            savedHint.SetPadding(0, UiKit.Dp(3), 0, 0);
            importPanel.AddView(savedHint);
        }

        var localNote = UiKit.Text(this, "只读授权仅本次使用 · 记录一次读取后长期保存在本机，不随授权过期 · 不保存链接", 9.5f, Palette.Text4);
        localNote.SetLineSpacing(0f, 1.28f);
        localNote.SetPadding(0, UiKit.Dp(8), 0, 0);
        importPanel.AddView(localNote);

        if (_gachaFetching)
        {
            _gachaProgressLabel = UiKit.Text(this, string.IsNullOrWhiteSpace(_gachaProgressText) ? "正在准备读取…" : _gachaProgressText, 11f, Palette.Violet, bold: true);
            _gachaProgressLabel.SetLineSpacing(0f, 1.35f);
            _gachaProgressLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            importPanel.AddView(_gachaProgressLabel);
            var workingMeter = new GachaMeterView(this, Palette.Violet, Palette.Accent, Palette.InkAlpha(16), 6);
            workingMeter.SetValue(1, 1);
            workingMeter.Alpha = 0.7f;
            importPanel.AddView(workingMeter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(6)) { TopMargin = UiKit.Dp(8) });
        }
        else _gachaProgressLabel = null;

        if (!string.IsNullOrWhiteSpace(_gachaMessage))
        {
            var msgTone = _gachaMessageError ? Palette.Danger : Palette.Success;
            var messageBox = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            messageBox.SetGravity(GravityFlags.Top);
            messageBox.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
            messageBox.Background = UiKit.RoundRect(Palette.Alpha(msgTone, 0.09f), 10, Palette.Alpha(msgTone, 0.23f), 1);
            var messageIcon = UiKit.Icon(this, _gachaMessageError ? Resource.Drawable.ic_alert_triangle : Resource.Drawable.ic_check_circle, 16, msgTone);
            messageBox.AddView(messageIcon, new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { TopMargin = UiKit.Dp(1), RightMargin = UiKit.Dp(7) });
            var messageView = UiKit.Text(this, _gachaMessage, 11f, msgTone);
            messageView.SetLineSpacing(0f, 1.36f);
            messageBox.AddView(messageView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            importPanel.AddView(messageBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(9) });
        }
        AddWithTopMargin(content, importPanel, 10);
        if (rule.GameKey is "hsr" or "wuwa")
            AddWithTopMargin(content, BuildGachaImportGuide(rule), 10);

        var summary = _gachaService!.LoadLatestSummary(_gachaGame);
        if (summary != null && summary.Pools.Count > 0)
        {
            AddWithTopMargin(content, BuildGachaOverview(summary, rule), 12);
            var hasMonths = summary.Months.Count > 0;
            var hasGold = summary.RecentFiveStars.Count > 0;
            if (hasMonths) AddWithTopMargin(content, BuildGachaMonths(summary), 10);
            if (hasGold) AddWithTopMargin(content, BuildGachaGoldLog(summary), 10);
            var poolHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            poolHead.SetGravity(GravityFlags.CenterVertical);
            poolHead.SetPadding(UiKit.Dp(4), UiKit.Dp(18), UiKit.Dp(4), UiKit.Dp(6));
            poolHead.AddView(UiKit.Text(this, "卡池进度", 15.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            poolHead.AddView(UiKit.Text(this, $"{summary.Pools.Count} 个活跃卡池", 10.5f, Palette.Text3));
            content.AddView(poolHead);
            foreach (var pool in summary.Pools)
                AddWithTopMargin(content, BuildGachaPoolCard(pool, summary.TopRank == 4 ? "S" : "5★", summary.GameKey), 8);
        }
        else if (!_gachaFetching)
        {
            var empty = UiKit.GlassPanel(this);
            empty.SetPadding(UiKit.Dp(18), UiKit.Dp(28), UiKit.Dp(18), UiKit.Dp(28));
            var largeIcon = new GameIconView(this, _gachaGame, 84);
            var iconLp = new LinearLayout.LayoutParams(UiKit.Dp(84), UiKit.Dp(84)) { Gravity = GravityFlags.CenterHorizontal };
            empty.AddView(largeIcon, iconLp);
            var title = UiKit.Text(this, $"{rule.DisplayName} · 暂无抽卡记录", 15f, Palette.Text, bold: true);
            title.Gravity = GravityFlags.CenterHorizontal;
            empty.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(14) });
            var desc = UiKit.Text(this, "选择上方任一方式读取，记录只保存在本机。", 11.5f, Palette.Text2);
            desc.SetLineSpacing(0f, 1.42f);
            desc.Gravity = GravityFlags.CenterHorizontal;
            empty.AddView(desc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
            AddWithTopMargin(content, empty, 12);
        }
    }

    private View BuildGachaMetricTile(string label, string value, int iconRes, Color tint)
    {
        var tile = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tile.SetGravity(GravityFlags.CenterVertical);
        tile.SetPadding(UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12));
        tile.Background = UiKit.RoundRect(Palette.Alpha(tint, 0.085f), 16, Palette.Alpha(tint, 0.20f), 1);
        var badge = new FrameLayout(this);
        badge.Background = UiKit.RoundRect(Palette.Alpha(tint, 0.15f), 12, Palette.Alpha(tint, 0.23f), 1);
        badge.AddView(UiKit.Icon(this, iconRes, 19, tint),
            new FrameLayout.LayoutParams(UiKit.Dp(19), UiKit.Dp(19)) { Gravity = GravityFlags.Center });
        tile.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(38), UiKit.Dp(38)) { RightMargin = UiKit.Dp(8) });
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var valueView = UiKit.Text(this, value, 19.0f, tint, bold: true, mono: true);
        valueView.SetSingleLine(true);
        valueView.Ellipsize = TextUtils.TruncateAt.End;
        col.AddView(valueView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var caption = UiKit.Text(this, label, 9.7f, Palette.Text2);
        caption.SetSingleLine(true);
        caption.Ellipsize = TextUtils.TruncateAt.End;
        caption.SetPadding(0, UiKit.Dp(3), 0, 0);
        col.AddView(caption);
        tile.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return tile;
    }

    private View BuildGachaOverview(GachaSummary summary, GachaGameRule rule)
    {
        var tone = GachaGameTone(rule.GameKey);
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(16), UiKit.Dp(16), UiKit.Dp(16), UiKit.Dp(16));
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new GameIconView(this, rule.GameKey, 62), new LinearLayout.LayoutParams(UiKit.Dp(62), UiKit.Dp(62)) { RightMargin = UiKit.Dp(12) });
        var identity = new LinearLayout(this) { Orientation = Orientation.Vertical };
        identity.AddView(UiKit.Text(this, rule.DisplayName, 18f, Palette.Text, bold: true));
        var meta = UiKit.Text(this, $"UID {summary.Uid} · 更新 {summary.UpdatedAt.LocalDateTime:MM-dd HH:mm}", 10.5f, Palette.Text3, mono: true);
        meta.SetPadding(0, UiKit.Dp(4), 0, 0);
        identity.AddView(meta);
        top.AddView(identity, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(top);

        var goldName = summary.TopRank == 4 ? "S 级" : "五星";
        var secondName = summary.TopRank == 4 ? "A 级" : "四星";
        var metrics = new LinearLayout(this) { Orientation = Orientation.Vertical };
        metrics.SetPadding(0, UiKit.Dp(14), 0, 0);
        var row1 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row1.AddView(BuildGachaMetricTile("总抽数", summary.TotalPulls.ToString("N0", CultureInfo.InvariantCulture), Resource.Drawable.ic_history, tone),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row1.AddView(BuildGachaMetricTile($"出金 · {goldName}", summary.TopCount.ToString(), Resource.Drawable.ic_star_filled, Palette.Amber),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(8) });
        metrics.AddView(row1);
        var row2 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row2.SetPadding(0, UiKit.Dp(8), 0, 0);
        row2.AddView(BuildGachaMetricTile(summary.AverageTop.HasValue ? "平均出金 · 抽" : "平均出金 · 需 2 金", summary.AverageTop.HasValue ? $"{summary.AverageTop.Value:0.0}" : "—", Resource.Drawable.ic_bolt, Palette.Violet),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row2.AddView(BuildGachaMetricTile("出金率", $"{summary.TopRate:0.00}%", Resource.Drawable.ic_gacha, Palette.Info),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(8) });
        metrics.AddView(row2);
        panel.AddView(metrics);

        var secondary = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        secondary.SetGravity(GravityFlags.CenterVertical);
        secondary.SetPadding(UiKit.Dp(2), UiKit.Dp(10), 0, 0);
        secondary.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 12, Palette.Violet));
        var secondaryText = UiKit.Text(this, $"{secondName} {summary.FourCount} 次", 10.5f, Palette.Text2, bold: true);
        secondaryText.SetPadding(UiKit.Dp(5), 0, 0, 0);
        secondary.AddView(secondaryText);
        panel.AddView(secondary);

        var judged = summary.UpCount + summary.OffBannerCount;
        if (judged > 0)
        {
            var winRate = summary.UpCount * 100.0 / judged;
            var upBox = new LinearLayout(this) { Orientation = Orientation.Vertical };
            upBox.SetPadding(UiKit.Dp(11), UiKit.Dp(10), UiKit.Dp(11), UiKit.Dp(10));
            upBox.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.09f), 12, Palette.Alpha(Palette.Violet, 0.20f), 1);
            var upLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            upLine.SetGravity(GravityFlags.CenterVertical);
            upLine.AddView(UiKit.Icon(this, Resource.Drawable.ic_character, 16, Palette.Violet),
                new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { RightMargin = UiKit.Dp(6) });
            upLine.AddView(UiKit.Text(this, "角色活动池不歪率", 11.5f, Palette.Violet, bold: true),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            upLine.AddView(UiKit.Text(this, $"{winRate:0.0}%", 14f, Palette.Violet, bold: true, mono: true));
            upBox.AddView(upLine);
            var winMeter = new GachaMeterView(this, Palette.Violet, Palette.Accent, Palette.InkAlpha(18), 6);
            winMeter.SetValue(summary.UpCount, judged);
            upBox.AddView(winMeter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(6)) { TopMargin = UiKit.Dp(8) });
            var upDetail = UiKit.Text(this, $"UP {summary.UpCount} · 歪 {summary.OffBannerCount}" + (summary.VerdictUnknownCount > 0 ? $" · 未判定 {summary.VerdictUnknownCount}" : string.Empty), 10f, Palette.Text2);
            upDetail.SetPadding(0, UiKit.Dp(6), 0, 0);
            upBox.AddView(upDetail);
            panel.AddView(upBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(11) });
        }
        return panel;
    }

    private View BuildGachaMonths(GachaSummary summary)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(13));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(UiKit.Text(this, "月度抽卡", 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (summary.Months.Count > 6)
        {
            var toggle = UiKit.Text(this, _gachaShowAllMonths ? "收起" : $"全部 {summary.Months.Count} 个月", 10.5f, Palette.Violet, bold: true);
            toggle.SetPadding(UiKit.Dp(8), UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4));
            toggle.Clickable = true;
            toggle.Click += (_, _) => { _gachaShowAllMonths = !_gachaShowAllMonths; RenderPage(); };
            head.AddView(toggle);
        }
        panel.AddView(head);
        var months = _gachaShowAllMonths ? summary.Months : summary.Months.Take(6).ToList();
        if (_gachaShowAllMonths == false && months.Count is > 0 and <= 6)
        {
            // 默认态用竖向圆角柱：一眼比较月度抽数，柱顶数字是抽数、柱下星标是当月出金次数。
            // 展开到 6 个月以上时保留紧凑横向明细，长列表不会把竖轴压成不可读的细线。
            var chart = new GachaMonthChartView(this);
            chart.SetData(months);
            panel.AddView(chart, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(GachaMonthChartView.HeightDp)) { TopMargin = UiKit.Dp(7) });
            return panel;
        }
        var maxTotal = Math.Max(1, months.Count > 0 ? months.Max(m => m.Total) : 1);
        for (var i = 0; i < months.Count; i++)
        {
            var month = months[i];
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(0, UiKit.Dp(i == 0 ? 13 : 10), 0, 0);
            var label = UiKit.Text(this, month.YearMonth.Replace("-", "."), 10.5f, Palette.Text3, mono: true);
            row.AddView(label, new LinearLayout.LayoutParams(UiKit.Dp(68), ViewGroup.LayoutParams.WrapContent));
            var bar = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(15), 8);
            bar.SetValue(month.Total, maxTotal);
            row.AddView(bar, new LinearLayout.LayoutParams(0, UiKit.Dp(8), 1f) { RightMargin = UiKit.Dp(10) });
            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            right.SetGravity(GravityFlags.End);
            var total = UiKit.Text(this, $"{month.Total} 抽", 12f, Palette.Text, bold: true, mono: true);
            total.Gravity = GravityFlags.End;
            right.AddView(total);
            if (month.TopCount > 0)
            {
                var gold = UiKit.Text(this, $"★ {month.TopCount}", 9.5f, Palette.Amber, bold: true, mono: true);
                gold.Gravity = GravityFlags.End;
                gold.SetPadding(0, UiKit.Dp(1), 0, 0);
                right.AddView(gold);
            }
            row.AddView(right, new LinearLayout.LayoutParams(UiKit.Dp(62), ViewGroup.LayoutParams.WrapContent));
            panel.AddView(row);
        }
        return panel;
    }

    private View BuildGachaGoldLog(GachaSummary summary)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(12));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 15, Palette.Amber),
            new LinearLayout.LayoutParams(UiKit.Dp(15), UiKit.Dp(15)) { RightMargin = UiKit.Dp(6) });
        head.AddView(UiKit.Text(this, "最近出金", 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        head.AddView(UiKit.Text(this, $"{summary.RecentFiveStars.Count} 条", 10f, Palette.Text3, mono: true));
        panel.AddView(head);
        var visible = summary.RecentFiveStars.Take(_gachaShowAllGold ? 50 : 8).ToList();
        var hasVerdict = false;
        for (var i = 0; i < visible.Count; i++)
        {
            var hit = visible[i];
            var kind = GachaRecordKind(summary.GameKey, hit.PoolType, hit.ItemType);
            var isUnknown = kind == BannerPoolType.Unspecified;
            var tone = isUnknown ? Palette.Amber : GachaKindTone(kind);
            var nameTone = isUnknown ? Palette.Text : tone;
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            // 每条出金是有边界的暖纸小卡，而不是长白面板里的一排裸文字；官方角色/武器图仍是视觉主体。
            row.SetPadding(UiKit.Dp(9), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
            row.Background = UiKit.RoundRect(Palette.Surface2Glass, 16, Palette.LineTint(26), 1);
            var officialArt = TryGachaOfficialArt(summary.GameKey, hit.Name, 44);
            if (officialArt != null)
            {
                row.AddView(officialArt, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(10) });
            }
            else
            {
                var badge = new FrameLayout(this);
                badge.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.13f), 12, Palette.Alpha(tone, 0.27f), 1);
                badge.AddView(UiKit.Icon(this, isUnknown ? Resource.Drawable.ic_star_filled : GachaKindIcon(kind), 21, tone),
                    new FrameLayout.LayoutParams(UiKit.Dp(21), UiKit.Dp(21)) { Gravity = GravityFlags.Center });
                row.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)) { RightMargin = UiKit.Dp(10) });
            }
            var mid = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var name = UiKit.Text(this, string.IsNullOrWhiteSpace(hit.Name) ? "未命名物品" : hit.Name, 13.5f, nameTone, bold: true);
            name.SetLineSpacing(0f, 1.22f);
            name.Ellipsize = TextUtils.TruncateAt.End;
            mid.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var context = UiKit.Text(this, $"{hit.PoolLabel} · {ShortGachaTime(hit.Time)}", 10f, Palette.Text3);
            context.SetLineSpacing(0f, 1.3f);
            context.SetPadding(0, UiKit.Dp(3), 0, 0);
            mid.AddView(context, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            row.AddView(mid, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            right.SetGravity(GravityFlags.End);
            var pity = UiKit.Text(this, hit.IntervalComplete ? $"{hit.Pity} 抽" : $"可见 {hit.Pity} 抽", 12f, hit.IntervalComplete ? tone : Palette.Text3, bold: true, mono: true);
            pity.Gravity = GravityFlags.End;
            right.AddView(pity);
            if (hit.IsFeatured == true || hit.IsFeatured == false)
            {
                hasVerdict = true;
                var off = hit.IsFeatured == false;
                var verdictTone = off ? Palette.Danger : Palette.Success;
                var verdict = UiKit.Text(this, off ? "歪到常驻" : "UP 命中", 9.5f, verdictTone, bold: true);
                verdict.SetPadding(UiKit.Dp(7), UiKit.Dp(3), UiKit.Dp(7), UiKit.Dp(3));
                verdict.Background = UiKit.RoundRect(Palette.Alpha(verdictTone, 0.10f), 999, Palette.Alpha(verdictTone, 0.24f), 1);
                right.AddView(verdict, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(4) });
            }
            row.AddView(right, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(6) });
            panel.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(i == 0 ? 12 : 8) });
        }
        if (summary.RecentFiveStars.Count > 8)
        {
            var more = UiKit.Text(this, _gachaShowAllGold ? "收起" : $"展开全部 {summary.RecentFiveStars.Count} 条", 11f, Palette.Violet, bold: true);
            more.Gravity = GravityFlags.Center;
            more.SetPadding(0, UiKit.Dp(10), 0, UiKit.Dp(4));
            more.Clickable = true;
            more.Click += (_, _) => { _gachaShowAllGold = !_gachaShowAllGold; RenderPage(); };
            panel.AddView(more, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        if (hasVerdict)
        {
            var legend = UiKit.Text(this, "UP / 歪按常驻名单估算，仅供参考", 9.5f, Palette.Text4);
            legend.SetPadding(0, UiKit.Dp(6), 0, 0);
            panel.AddView(legend);
        }
        return panel;
    }

    private View BuildGachaPoolCard(GachaPoolStats pool, string topGlyph, string gameKey)
    {
        var kind = GachaPoolKind(gameKey, pool.PoolType);
        var neutral = kind == BannerPoolType.Unspecified;
        var tone = neutral ? Palette.Accent : GachaKindTone(kind);
        var card = UiKit.GlassPanel(this);
        card.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(15));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        var headerBadge = new FrameLayout(this);
        headerBadge.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.12f), 11, Palette.Alpha(tone, 0.22f), 1);
        headerBadge.AddView(UiKit.Icon(this, GachaKindIcon(kind), 20, tone),
            new FrameLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(20)) { Gravity = GravityFlags.Center });
        head.AddView(headerBadge, new LinearLayout.LayoutParams(UiKit.Dp(36), UiKit.Dp(36)) { RightMargin = UiKit.Dp(10) });
        var label = UiKit.Text(this, pool.Label, 15.5f, GachaKindTone(kind), bold: true);
        label.SetLineSpacing(0f, 1.24f);
        head.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var total = UiKit.Text(this, $"{pool.Total} 抽", 10.5f, Palette.Text2, bold: true, mono: true);
        total.SetPadding(UiKit.Dp(8), UiKit.Dp(3), UiKit.Dp(8), UiKit.Dp(3));
        total.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(24), 1);
        head.AddView(total);
        card.AddView(head);

        if (pool.HardPity > 0)
        {
            var remaining = Math.Max(0, pool.HardPity - pool.CurrentPity);
            var near = pool.CurrentPityIsLowerBound ? pool.CurrentPity >= pool.HardPity - 10 : remaining <= 10;
            var pityTone = near ? Palette.Warning : neutral ? Palette.Text : tone;
            var pityRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            pityRow.SetGravity(GravityFlags.CenterVertical);
            pityRow.SetPadding(0, UiKit.Dp(13), 0, 0);
            var caption = UiKit.Text(this, pool.CurrentPityIsLowerBound ? "至少已垫" : "已垫", 10.5f, Palette.Text3);
            caption.SetPadding(0, UiKit.Dp(6), UiKit.Dp(5), 0);
            pityRow.AddView(caption, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(0) });
            pityRow.AddView(UiKit.Text(this, pool.CurrentPityIsLowerBound ? $"≥{pool.CurrentPity}" : pool.CurrentPity.ToString(), 25f, pityTone, bold: true, mono: true));
            var slash = UiKit.Text(this, $"/ {pool.HardPity}", 12f, Palette.Text3, bold: true, mono: true);
            slash.SetPadding(UiKit.Dp(3), UiKit.Dp(7), 0, 0);
            pityRow.AddView(slash);
            var spacer = new View(this);
            pityRow.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));
            var remainingText = UiKit.Text(this, remaining <= 0 ? "已达保底" : $"还差 {remaining} 抽", 11.5f, near ? Palette.Warning : Palette.Text2, bold: true);
            pityRow.AddView(remainingText, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
            card.AddView(pityRow);

            var barStart = near ? Palette.Warning : neutral ? Palette.Accent : tone;
            var barEnd = near ? Palette.Coral : neutral ? Palette.Accent2 : (kind == BannerPoolType.Character ? Palette.Accent : Palette.Warning);
            var meter = new GachaMeterView(this, barStart, barEnd, Palette.InkAlpha(16), 8);
            meter.SetValue(Math.Min(pool.CurrentPity, pool.HardPity), pool.HardPity);
            card.AddView(meter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(8)) { TopMargin = UiKit.Dp(8) });
            if (pool.CurrentPityIsLowerBound)
            {
                var lower = UiKit.Text(this, remaining <= 0 ? "尚未见金 · 记录可能未取全" : "尚未出金 · 实际垫抽可能更多", 10f, near ? Palette.Warning : Palette.Text4);
                lower.SetPadding(0, UiKit.Dp(6), 0, 0);
                card.AddView(lower);
            }

            if (pool.FourHardPity > 0)
            {
                var fourName = topGlyph == "S" ? "A 级及以上" : "四星及以上";
                var fourRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                fourRow.SetGravity(GravityFlags.CenterVertical);
                fourRow.SetPadding(0, UiKit.Dp(10), 0, 0);
                fourRow.AddView(UiKit.Text(this, $"{fourName}垫抽", 10.5f, Palette.Text3), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                fourRow.AddView(UiKit.Text(this, $"{pool.CurrentFourPity} / {pool.FourHardPity}", 10.5f, Palette.Text2, bold: true, mono: true));
                card.AddView(fourRow);
                var fourMeter = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(13), 4);
                fourMeter.SetValue(Math.Min(pool.CurrentFourPity, pool.FourHardPity), pool.FourHardPity);
                card.AddView(fourMeter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(4)) { TopMargin = UiKit.Dp(6) });
            }
        }
        else
        {
            var countOnly = UiKit.Text(this, "仅统计抽数与出金", 11f, Palette.Text3);
            countOnly.SetPadding(0, UiKit.Dp(9), 0, 0);
            card.AddView(countOnly);
        }

        // 数字不排成一长行，而是可换行的语义徽标；角色蓝、武器金、概率紫。
        var statsFlow = new FlowLayout(this);
        statsFlow.SetPadding(0, UiKit.Dp(11), 0, 0);
        void StatPill(string text, Color pillTone, int iconRes, bool filledIcon = false)
        {
            var pill = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            pill.SetGravity(GravityFlags.CenterVertical);
            pill.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(10), 0);
            pill.Background = UiKit.RoundRect(filledIcon ? Palette.Alpha(pillTone, 0.11f) : Palette.InkAlpha(6), 999,
                filledIcon ? Palette.Alpha(pillTone, 0.22f) : Palette.LineTint(24), 1);
            if (iconRes != 0)
            {
                pill.AddView(UiKit.Icon(this, iconRes, 13, pillTone),
                    new LinearLayout.LayoutParams(UiKit.Dp(13), UiKit.Dp(13)) { RightMargin = UiKit.Dp(5) });
            }
            pill.AddView(UiKit.Text(this, text, 10.5f, filledIcon ? pillTone : Palette.Text2, bold: true));
            var lp = new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(30));
            lp.RightMargin = UiKit.Dp(6);
            lp.BottomMargin = UiKit.Dp(6);
            pill.LayoutParameters = lp;
            statsFlow.AddView(pill);
        }
        StatPill($"出金 × {pool.TopCount}", Palette.Amber, Resource.Drawable.ic_star_filled, true);
        StatPill(pool.AverageTop.HasValue ? $"均抽 {pool.AverageTop.Value:0.0}" : "均抽 —", Palette.Violet, Resource.Drawable.ic_bolt, true);
        var secondShort = topGlyph == "S" ? "A 级" : "四星";
        StatPill($"{secondShort} × {pool.FourCount}", Palette.Info, Resource.Drawable.ic_star_filled, true);
        StatPill($"出金率 {pool.TopRate:0.00}%", Palette.Text2, 0);
        card.AddView(statsFlow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (pool.UpWinRate.HasValue)
        {
            var up = UiKit.Text(this, $"不歪率 {pool.UpWinRate.Value:0.0}%", 11.5f, Palette.Violet, bold: true);
            up.SetPadding(0, UiKit.Dp(2), 0, 0);
            card.AddView(up);
            var upCounts = $"UP {pool.UpCount} · 歪到常驻 {pool.OffBannerCount}" + (pool.VerdictUnknownCount > 0 ? $" · 未判定 {pool.VerdictUnknownCount}" : string.Empty);
            var upSub = UiKit.Text(this, upCounts, 10f, Palette.Text3);
            upSub.SetPadding(0, UiKit.Dp(3), 0, 0);
            card.AddView(upSub);
        }

        if (pool.FiveStars.Count > 0)
        {
            var recent = pool.FiveStars.Take(3).ToList();
            var recentLabel = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            recentLabel.SetGravity(GravityFlags.CenterVertical);
            recentLabel.SetPadding(0, UiKit.Dp(11), 0, UiKit.Dp(2));
            recentLabel.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 11, Palette.Amber),
                new LinearLayout.LayoutParams(UiKit.Dp(11), UiKit.Dp(11)) { RightMargin = UiKit.Dp(5) });
            recentLabel.AddView(UiKit.Text(this, "最近出金", 10.5f, Palette.Text3, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            if (pool.FiveStars.Count > recent.Count)
                recentLabel.AddView(UiKit.Text(this, $"共 {pool.FiveStars.Count} 条", 9.5f, Palette.Text4, mono: true));
            card.AddView(recentLabel);
            foreach (var hit in recent)
            {
                var hitKind = GachaRecordKind(gameKey, hit.PoolType, hit.ItemType);
                var hitTone = hitKind == BannerPoolType.Unspecified ? Palette.Text : GachaKindTone(hitKind);
                var goldRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                goldRow.SetGravity(GravityFlags.CenterVertical);
                goldRow.SetPadding(0, UiKit.Dp(4), 0, 0);
                var hitArt = TryGachaOfficialArt(gameKey, hit.Name, 24);
                if (hitArt != null)
                    goldRow.AddView(hitArt, new LinearLayout.LayoutParams(UiKit.Dp(24), UiKit.Dp(24)) { RightMargin = UiKit.Dp(7) });
                else
                    goldRow.AddView(UiKit.Icon(this, hitKind == BannerPoolType.Unspecified ? Resource.Drawable.ic_star_filled : GachaKindIcon(hitKind), 14, hitKind == BannerPoolType.Unspecified ? Palette.Amber : hitTone),
                        new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(6) });
                var hitName = UiKit.Text(this, string.IsNullOrWhiteSpace(hit.Name) ? "未命名物品" : hit.Name, 12f, hitTone, bold: true);
                hitName.Ellipsize = TextUtils.TruncateAt.End;
                goldRow.AddView(hitName, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = UiKit.Dp(8) });
                goldRow.AddView(UiKit.Text(this, $"{(hit.IntervalComplete ? $"第 {hit.Pity} 抽" : $"可见 {hit.Pity} 抽")} · {ShortGachaTime(hit.Time)}", 10f, Palette.Text3, mono: false));
                card.AddView(goldRow);
            }
        }
        else
        {
            var none = UiKit.Text(this, topGlyph == "S" ? "暂未出 S 级" : "暂未出金", 10.5f, Palette.Text3);
            none.SetPadding(0, UiKit.Dp(9), 0, 0);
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
            _gachaShowLinkImport = true;
            _gachaMessage = "请先粘贴分享链接。";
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
                if (clearLinkInputOnSuccess)
                {
                    _gachaLinkInput = string.Empty;
                    _gachaShowLinkImport = false;
                }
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
                _gachaMessage = "读取没有完成：" + ex.Message;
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
