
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
    private readonly HashSet<string> _gachaExpandedRecords = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _gachaRecordLimits = new(StringComparer.Ordinal);
    private const int GachaRecordPageSize = 60;
    private readonly HashSet<string> _gachaCollapsedCategories = new(StringComparer.Ordinal);
    private readonly HashSet<string> _gachaCollapsedRecent = new(StringComparer.Ordinal);
    private GachaService? _gachaService;
    private string _gachaGame = "genshin";
    private readonly HashSet<string> _gachaUnknownLogged = new(StringComparer.Ordinal);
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
    // v3.4：抽卡信息架构只分读取与结果两页；结果页不再重复堆叠读取控件。
    private enum GachaInfoTab { Read, Results }
    private GachaInfoTab _gachaInfoTab = GachaInfoTab.Read;
    private bool _gachaScrollToTop;
    // v3.12：抽卡页默认只列首页“选择显示游戏”已勾选的游戏；其余游戏收在顶部入口里按需展开。
    private bool _gachaShowUnselectedGames;

    private void EnsureGachaService()
    {
        _gachaService ??= new GachaService(new GachaRecordStore(Path.Combine(_dataDirectory, "gacha-records")));
    }

    // 书名签直接取官方全名；原神、绝区零、鸣潮原本就是官方名，星铁/方舟/终末地不再使用缩写。
    private static string GachaShortGameName(string key)
        => GachaGameCatalog.Get(key)?.DisplayName ?? key;

    /// <summary>首页“选择显示游戏”按角色勾选；这里映射到有抽卡记录页的游戏。没有角色勾选时不会凭空显示任何游戏。</summary>
    private List<string> GachaSelectedGameKeys()
    {
        var selected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var role in _profile.Accounts.SelectMany(account => account.Roles))
        {
            if (!role.Selected) continue;
            var key = GameCatalog.IconKeyFor(role.Game, role.GameKey);
            if (GachaGameCatalog.GameKeys.Contains(key)) selected.Add(key);
        }
        return GachaGameCatalog.GameKeys.Where(selected.Contains).ToList();
    }

    private List<string> GachaVisibleGameKeys()
    {
        var selected = GachaSelectedGameKeys();
        if (_gachaShowUnselectedGames) return GachaGameCatalog.GameKeys.ToList();
        return selected;
    }

    /// <summary>当前游戏被取消勾选后回到第一个仍勾选的游戏；仅在展开未勾选列表时允许保留临时查看的未选游戏。</summary>
    private void EnsureGachaSelectedGame()
    {
        var selected = GachaSelectedGameKeys();
        if (selected.Count == 0) return;
        var currentKnown = GachaGameCatalog.GameKeys.Contains(_gachaGame);
        if (currentKnown && selected.Contains(_gachaGame)) return;
        if (currentKnown && _gachaShowUnselectedGames) return;
        _gachaGame = selected[0];
        _gachaLinkInput = string.Empty;
        _gachaShowLinkImport = false;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaShowAllGold = false;
        _gachaShowAllMonths = false;
        _gachaInfoTab = GachaDefaultInfoTab(_gachaGame);
    }

    private Color GachaGameTone(string key) => key switch
    {
        // 参考四张水彩书签的色序：苔绿 / 烟蓝 / 藕紫 / 胭脂粉；仅作视觉着色，图仍是随包官方游戏图标。
        "genshin" => Palette.Accent,
        "hsr" => Palette.Info,
        "zzz" => Palette.Violet,
        "wuwa" => Palette.Coral,
        "arknights" => Palette.Warning,
        "endfield" => Palette.SageRose,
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

    /// <summary>
    /// 出金物品优先用内置官方美术：鸣潮按 resourceId 优先；方舟/终末地按官方资源 ID，其次唯一官方中文名。
    /// 只要找到精确资产路径就立即返回视图：首帧画类别占位图标，后台解码完成后原位替换为官方图，不再同步阻塞或失败留白。
    /// 找不到精确身份时返回 null，由调用方沿用原来的类别兜底。
    /// </summary>
    private OfficialItemIconView? TryGachaOfficialArt(string gameKey, string? itemName, string? resourceId, float sizeDp, int fallbackIconRes = 0, Color? fallbackTint = null)
    {
        var path = GachaOfficialIconCatalog.AssetPath(gameKey, itemName, resourceId);
        if (path == null) return null;
        return new OfficialItemIconView(this, path, sizeDp, fallbackIconRes, fallbackTint);
    }

    /// <summary>六游戏一级切换：两行三列，保持每枚书签的图标、短名与抽数可读。点击只切换页面，不会混合统计或改动记录。</summary>
    private View BuildGachaGameSelector()
    {
        var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var selectedKeys = GachaSelectedGameKeys();
        var keys = GachaVisibleGameKeys();
        var hiddenKeys = GachaGameCatalog.GameKeys.Where(key => !selectedKeys.Contains(key)).ToList();
        if (hiddenKeys.Count > 0)
        {
            var disclosure = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            disclosure.SetGravity(GravityFlags.CenterVertical);
            disclosure.SetPadding(UiKit.Dp(4), UiKit.Dp(2), UiKit.Dp(4), UiKit.Dp(8));
            disclosure.Clickable = true; disclosure.Focusable = true;
            disclosure.Background = UiKit.Ripple(null, Palette.InkAlpha(14), 12);
            var disclosureCopy = selectedKeys.Count == 0
                ? (_gachaShowUnselectedGames ? "收起全部游戏 ▲" : $"尚未勾选游戏 · 显示全部 {hiddenKeys.Count} 个游戏 ▼")
                : (_gachaShowUnselectedGames ? $"收起未勾选的 {hiddenKeys.Count} 个游戏 ▲" : $"已隐藏 {hiddenKeys.Count} 个未勾选游戏 · 点此显示 ▼");
            var disclosureText = UiKit.Text(this, disclosureCopy, 11f, Palette.Violet, bold: true);
            disclosure.AddView(disclosureText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            disclosure.ContentDescription = disclosureCopy + "；可点按展开或收起";
            disclosure.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                UiKit.Haptic(disclosure);
                _gachaShowUnselectedGames = !_gachaShowUnselectedGames;
                EnsureGachaSelectedGame();
                _gachaScrollToTop = true;
                RenderPage();
            };
            wrap.AddView(disclosure, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        LinearLayout? row = null;
        for (var index = 0; index < keys.Count; index++)
        {
            if (index % 3 == 0)
            {
                row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                wrap.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = index == 0 ? 0 : UiKit.Dp(7) });
            }
            var key = keys[index];
            var active = key == _gachaGame;
            var tone = GachaGameTone(key);
            var saved = GachaDisplaySavedPulls(key);

            // 纵向水彩书签：官方彩色游戏图标是唯一主体，下面仅短名与本机记录数。
            // 选中态加浓同色洗染、描边与底部短横，并同步无障碍当前项描述，不只靠颜色。
            var tile = new LinearLayout(this) { Orientation = Orientation.Vertical };
            tile.SetGravity(GravityFlags.CenterHorizontal);
            tile.SetMinimumHeight(UiKit.Dp(102));
            tile.SetPadding(UiKit.Dp(3), UiKit.Dp(10), UiKit.Dp(3), UiKit.Dp(8));
            tile.ContentDescription = $"{GachaShortGameName(key)}，{(saved > 0 ? saved.ToString("N0") + " 抽" : "暂无记录")}{(active ? "，当前选中" : string.Empty)}";
            tile.Background = UiKit.Ripple(active
                ? UiKit.RoundRect(Palette.Alpha(tone, 0.17f), 20, Palette.Alpha(tone, 0.64f), 1.6f)
                : UiKit.RoundRect(Palette.Alpha(tone, 0.075f), 20, Palette.Alpha(tone, 0.23f), 1f), Palette.InkAlpha(18), 20);
            tile.Clickable = true;
            tile.Focusable = true;
            tile.Enabled = !_gachaFetching;
            tile.Alpha = _gachaFetching && !active ? 0.46f : 1f;

            tile.AddView(new GameIconView(this, key, 42), new LinearLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)));
            var title = UiKit.Text(this, GachaShortGameName(key), 11.2f, active ? tone : Palette.Text, bold: active);
            title.Gravity = GravityFlags.CenterHorizontal;
            title.SetSingleLine(true);
            tile.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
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
                _gachaInfoTab = GachaDefaultInfoTab(key);
                _gachaScrollToTop = true;
                RenderPage();
            };
            var lp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            if (index % 3 > 0) lp.LeftMargin = UiKit.Dp(6);
            row!.AddView(tile, lp);
        }
        // 不足三个时补透明占位，单游戏/双游戏仍保持原书签宽度，不被拉成整行巨型卡片。
        if (row != null && keys.Count % 3 != 0)
        {
            for (var pad = keys.Count % 3; pad < 3; pad++)
                row.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f) { LeftMargin = UiKit.Dp(6) });
        }
        return wrap;
    }


    /// <summary>无记录先读取，有记录先看结果。只在进入抽卡页/切换游戏时采用；用户手动切页或保存后不被后续渲染覆盖。</summary>
    private GachaInfoTab GachaDefaultInfoTab(string gameKey)
    {
        EnsureGachaService();
        // v3.12：星铁五星统计并入「记录与分析」，不再单独占一个页签；有已保存的统计或完整记录都直接进入结果页。
        if (gameKey == "hsr")
        {
            EnsureHsrStatsStore();
            if (_hsrStatsSnapshot != null) return GachaInfoTab.Results;
        }
        var summary = _gachaService!.LoadLatestSummary(gameKey);
        return summary != null && summary.TotalPulls > 0 ? GachaInfoTab.Results : GachaInfoTab.Read;
    }

    /// <summary>抽卡页内切页或保存成功后归零滚动位置；只影响抽卡页。</summary>
    /// <summary>游戏书签的“已有记录”计数：星铁官方五星统计也是本机实有记录，不能因完整逐抽库为空而显示暂无记录。</summary>
    private int GachaDisplaySavedPulls(string gameKey)
    {
        EnsureGachaService();
        var saved = _gachaService!.LoadLatestSummary(gameKey)?.TotalPulls ?? 0;
        if (gameKey == "hsr")
        {
            EnsureHsrStatsStore();
            if (_hsrStatsSnapshot != null) saved = Math.Max(saved, _hsrStatsSnapshot.OfficialTotalPulls);
        }
        return saved;
    }

    private void JumpToGachaTop()
    {
        _scrollPositions[AppPage.Gacha] = 0;
        _gachaScrollToTop = true;
        RenderPage();
    }

    private View BuildGachaInfoTabs(GachaGameRule rule)
    {
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.ContentDescription = "抽卡信息分页";
        void AddTab(GachaInfoTab tab, string label, int iconRes, bool first)
        {
            var active = _gachaInfoTab == tab;
            // 选中态用主按钮的实心渐变，未选中保留次级玻璃描边；同时暴露无障碍选中态，不只靠颜色。
            var button = new AuroraButton(this, label, iconRes, active ? ButtonKind.Primary : ButtonKind.Secondary);
            button.Selected = active;
            button.ContentDescription = label + (active ? "，当前选中" : "");
            button.Enabled = !_gachaFetching || active;
            button.Click += (_, _) =>
            {
                if (_gachaFetching || _gachaInfoTab == tab) return;
                _gachaInfoTab = tab;
                JumpToGachaTop();
            };
            var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(44), 1f);
            if (!first) lp.LeftMargin = UiKit.Dp(8);
            bar.AddView(button, lp);
        }
        AddTab(GachaInfoTab.Read, "读取记录", Resource.Drawable.ic_refresh, true);
        AddTab(GachaInfoTab.Results, "记录与分析", Resource.Drawable.ic_history, false);
        return bar;
    }

    private void BuildGachaPage(LinearLayout content)
    {
        EnsureGachaService();
        EnsureHsrStatsStore();
        EnsureGachaUiPreferencesLoaded();
        EnsureGachaSelectedGame();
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
        if (!GachaVisibleGameKeys().Contains(_gachaGame))
        {
            var guide = UiKit.GlassPanel(this);
            guide.SetPadding(UiKit.Dp(18), UiKit.Dp(24), UiKit.Dp(18), UiKit.Dp(22));
            var guideTitle = UiKit.Text(this, "抽卡记录只显示已勾选的游戏", 15.5f, Palette.Text, bold: true);
            guideTitle.Gravity = GravityFlags.CenterHorizontal;
            guide.AddView(guideTitle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var guideDesc = UiKit.Text(this, "请到首页「选择显示游戏」勾选，或点上方显示全部游戏。", 11.5f, Palette.Text2);
            guideDesc.SetLineSpacing(0f, 1.42f);
            guideDesc.Gravity = GravityFlags.CenterHorizontal;
            guideDesc.SetPadding(0, UiKit.Dp(7), 0, 0);
            guide.AddView(guideDesc);
            AddWithTopMargin(content, guide, 12);
            return;
        }

        var summary = _gachaService!.LoadLatestSummary(_gachaGame);
        AddWithTopMargin(content, BuildGachaInfoTabs(rule), 10);

        if (_gachaInfoTab == GachaInfoTab.Read)
        {
        // 读取页只负责获取、授权提示与进度；不再把整份分析结果接在同一长页下面。
        var importPanel = UiKit.GlassPanel(this);
        importPanel.SetPadding(UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(14), UiKit.Dp(13));
        var intro = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        intro.SetGravity(GravityFlags.CenterVertical);
        intro.AddView(new GameIconView(this, rule.GameKey, 44), new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(11) });
        intro.AddView(UiKit.Text(this, "读取抽卡记录", 15.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        importPanel.AddView(intro);

        // Genshin/ZZZ: 登录直读是整行主方法。Wuwa: 官方云工具页自动获取。
        // HSR: 手机内官方云游戏只读旁路，成功后自动读取六池；手动链接只作为折叠兜底。
        AppendGachaLoginMethods(importPanel, rule);

        if (rule.GameKey == "wuwa")
        {
            // v3.4：只针对鸣潮。官方页面内由用户亲自登录；WebView 仅只读旁听唤取记录请求并交给官方接口，
            // 预览确认前不写本机。按钮不进云游戏本体、不排队、不需要另装浏览器或粘贴链接。
            var cloudButton = new AuroraButton(this, "云工具页自动获取", Resource.Drawable.ic_download, ButtonKind.Primary, small: true);
            cloudButton.Enabled = !_gachaFetching;
            cloudButton.Click += (_, _) => { if (!_gachaFetching) StartWuwaCloudImport(); };
            importPanel.AddView(cloudButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(10) });
            var cloudHint = UiKit.Text(this, "在内置页面登录后自动读取，先预览再保存；登录默认不保留。", 10.5f, Palette.Text2);
            cloudHint.SetLineSpacing(0f, 1.38f);
            cloudHint.SetPadding(0, UiKit.Dp(6), UiKit.Dp(2), 0);
            importPanel.AddView(cloudHint);
            var clearWebLogin = new AuroraButton(this, "清除网页登录", Resource.Drawable.ic_close, ButtonKind.Ghost, small: true);
            clearWebLogin.Enabled = !_gachaFetching;
            clearWebLogin.Click += (_, _) => { if (!_gachaFetching) ClearWuwaCloudSavedLogin(); };
            importPanel.AddView(clearWebLogin, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(38)) { TopMargin = UiKit.Dp(3) });
        }

        if (rule.GameKey == "hsr")
        {
            // v3.10：默认走官方跃迁统计（免游戏免云，复用已保存登录态，不重复登录）。
            // 米游社登录状态仍不能直接签发完整 getGachaLog 的 authkey；完整三四星逐抽继续用本机手机取链或文件导入。
            AppendHsrOfficialReadMethods(importPanel, rule);
            var wechatQuery = new AuroraButton(this, "去微信查询跃迁记录", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, small: true);
            wechatQuery.Enabled = !_gachaFetching;
            wechatQuery.ContentDescription = "复制小程序口令并打开微信查询跃迁记录";
            wechatQuery.Click += (_, _) => { if (!_gachaFetching) OpenHsrOfficialMiniProgramQuery(); };
            importPanel.AddView(wechatQuery, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(7) });
            var wechatHint = UiKit.Text(this, "点按后复制口令并打开微信，粘贴到搜索框或聊天输入框进入。仅查询五星统计，不会自动导入。", 10f, Palette.Text2);
            wechatHint.SetLineSpacing(0f, 1.34f);
            wechatHint.SetPadding(UiKit.Dp(2), UiKit.Dp(6), UiKit.Dp(2), 0);
            importPanel.AddView(wechatHint);
        }

        var archiveImportsOnly = rule.GameKey == "wuwa";
        var sklandGacha = rule.AuthKind == "skland";
        var fileButton = new AuroraButton(this, "从 UIGF / SRGF 备份导入",
            Resource.Drawable.ic_folder_open, ButtonKind.Secondary, small: true);
        if (archiveImportsOnly || sklandGacha) fileButton.Text = "导入 CheckinHub 抽卡档案";
        fileButton.Enabled = !_gachaFetching;
        fileButton.Click += (_, _) => { if (!_gachaFetching) OpenGachaImportFilePicker(); };
        importPanel.AddView(fileButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(10) });
        var fileHint = UiKit.Text(this, archiveImportsOnly
            ? "可恢复本应用导出的长期档案。"
            : sklandGacha
                ? "可恢复本应用导出的长期档案。"
                : "支持 UIGF / SRGF，也可恢复本应用导出的长期档案。", 9.5f, Palette.Text4);
        fileHint.SetLineSpacing(0f, 1.28f);
        fileHint.SetPadding(0, UiKit.Dp(5), 0, 0);
        importPanel.AddView(fileHint);
        if (_gachaService!.HasLocalArchive())
        {
            // 导出是记录副本，所有游戏（含鸣潮）共用；跨卸载/换机恢复靠用户选择的文件，不需要再取一次链接。
            var exportButton = new AuroraButton(this, "导出本机抽卡档案", Resource.Drawable.ic_download, ButtonKind.Secondary, small: true);
            exportButton.Enabled = !_gachaFetching;
            exportButton.Click += (_, _) => { if (!_gachaFetching) StartGachaArchiveExport(); };
            importPanel.AddView(exportButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(7) });
        }
        if (rule.GameKey == "wuwa" && _gachaService.HasLocalWuwaRecords())
        {
            // 鸣潮没有通行的 UIGF 分区；提供通用 CSV（所有本机 UID，按卡池/时间排序，UTF-8 BOM），由系统选择保存位置。
            var csvButton = new AuroraButton(this, "导出鸣潮抽卡记录 CSV", Resource.Drawable.ic_download, ButtonKind.Secondary, small: true);
            csvButton.Enabled = !_gachaFetching;
            csvButton.Click += (_, _) => { if (!_gachaFetching) StartWuwaCsvExport(); };
            importPanel.AddView(csvButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(7) });
        }

        // 原神/绝区零已有登录直读，分享链接折叠为兜底；星铁导入优先、旧手动链接仅作次级备用；鸣潮保留手动兜底。
        if (rule.AuthKind != "wuwa" && rule.GameKey != "hsr" && !sklandGacha)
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
        else if (rule.GameKey == "hsr")
        {
            var linkToggle = new AuroraButton(this, _gachaShowLinkImport ? "收起完整逐抽链接" : "完整逐抽：改用粘贴链接", Resource.Drawable.ic_arrow_right, ButtonKind.Ghost, small: true);
            linkToggle.Enabled = !_gachaFetching;
            linkToggle.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                _gachaShowLinkImport = !_gachaShowLinkImport;
                RenderPage();
            };
            importPanel.AddView(linkToggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36)) { TopMargin = UiKit.Dp(7) });
        }

        // 星铁不再提供自动直读或云游戏；只有用户主动展开时才显示旧的官方记录链接输入。
        if (!sklandGacha && (rule.AuthKind == "wuwa" || _gachaShowLinkImport))
        {
            if (rule.GameKey != "hsr") AppendGachaRecordLinkInput(importPanel, rule);
            else if (_gachaShowLinkImport) AppendGachaRecordLinkInput(importPanel, rule);
        }

        var localNote = UiKit.Text(this, sklandGacha
            ? "复用森空岛登录；读取结果长期保存在本机。"
            : rule.GameKey == "hsr"
                ? "复用已保存登录；链接仅本次使用，结果长期保存在本机。"
                : "授权仅本次使用；读取结果长期保存在本机。", 9.5f, Palette.Text4);
        localNote.SetLineSpacing(0f, 1.28f);
        localNote.SetPadding(0, UiKit.Dp(8), 0, 0);
        importPanel.AddView(localNote);

        if (_gachaFetching)
        {
            _gachaProgressLabel = UiKit.Text(this, string.IsNullOrWhiteSpace(_gachaProgressText) ? "正在准备读取…" : _gachaProgressText, 11f, Palette.Violet, bold: true);
            _gachaProgressLabel.SetLineSpacing(0f, 1.35f);
            _gachaProgressLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            importPanel.AddView(_gachaProgressLabel);
            var workingMeter = new GachaMeterView(this, Palette.Violet, Palette.Accent, Palette.InkAlpha(18), 8);
            workingMeter.SetValue(1, 1);
            workingMeter.Alpha = 0.82f;
            importPanel.AddView(workingMeter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(8)) { TopMargin = UiKit.Dp(9) });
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
        if (rule.GameKey == "wuwa" || rule.GameKey == "hsr")
            AddWithTopMargin(content, BuildGachaImportGuide(rule), 10);
        }
        else if ((summary != null && summary.Pools.Count > 0) || (rule.GameKey == "hsr" && _hsrStatsSnapshot != null))
        {
            // v3.12：星铁五星统计并入本页；所有游戏统一先显示本游戏的记录显示设置。
            var hasFullSummary = summary != null && summary.Pools.Count > 0;
            var displaySettings = GachaDisplay(hasFullSummary ? summary!.GameKey : "hsr");
            AddWithTopMargin(content, BuildGachaDisplayBar(rule, hasFullSummary ? summary : null), 10);
            if (rule.GameKey == "hsr" && _hsrStatsSnapshot != null) AppendHsrOfficialStatsSections(content, displaySettings);
            if (hasFullSummary)
            {
                summary = summary!;
                AddWithTopMargin(content, BuildGachaOverview(summary, rule), 10);
                var hasMonths = summary.Months.Count > 0;
                var hasGold = summary.RecentFiveStars.Count > 0 && displaySettings.IsRankVisible(summary.TopRank);
                if (hasMonths) AddWithTopMargin(content, BuildGachaMonths(summary), 10);
                if (hasGold) AddWithTopMargin(content, BuildGachaGoldLog(summary), 10);
                var sklandSummary = rule.AuthKind == "skland";
                if (sklandSummary && summary.Pools.Any(pool => !string.IsNullOrWhiteSpace(pool.CategoryName)))
                {
                    // 森空岛两游戏按官网分类分区，分区内保留该期具体卡池名、UP 美术与逐抽明细。
                    AppendSklandOfficialCategories(content, summary);
                }
                else
                {
                    var poolHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                    poolHead.SetGravity(GravityFlags.CenterVertical);
                    poolHead.SetPadding(UiKit.Dp(4), UiKit.Dp(18), UiKit.Dp(4), UiKit.Dp(6));
                    poolHead.AddView(UiKit.Text(this, sklandSummary ? "卡池统计" : "卡池进度", 15.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                    poolHead.AddView(UiKit.Text(this, sklandSummary ? $"{summary.Pools.Count} 个有记录卡池" : $"{summary.Pools.Count} 个活跃卡池", 10.5f, Palette.Text3));
                    content.AddView(poolHead);
                    foreach (var pool in summary.Pools)
                        AddWithTopMargin(content, BuildGachaPoolCard(pool, summary.TopRank == 4 ? "S" : summary.TopRank == 6 ? "6★" : "5★", summary.GameKey), 8);
                }
            }
        }
        else
        {
            // 手点结果页但本机尚未保存记录：明确说明先读取，不把读取面板伪装成空结果。
            var empty = UiKit.GlassPanel(this);
            empty.SetPadding(UiKit.Dp(18), UiKit.Dp(28), UiKit.Dp(18), UiKit.Dp(28));
            var largeIcon = new GameIconView(this, _gachaGame, 84);
            var iconLp = new LinearLayout.LayoutParams(UiKit.Dp(84), UiKit.Dp(84)) { Gravity = GravityFlags.CenterHorizontal };
            empty.AddView(largeIcon, iconLp);
            var title = UiKit.Text(this, $"{rule.DisplayName} · 暂无可分析的记录", 15f, Palette.Text, bold: true);
            title.Gravity = GravityFlags.CenterHorizontal;
            empty.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(14) });
            var desc = UiKit.Text(this, "先读取一次，记录只保存在本机。", 11.5f, Palette.Text2);
            desc.SetLineSpacing(0f, 1.42f);
            desc.Gravity = GravityFlags.CenterHorizontal;
            empty.AddView(desc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
            var goRead = new AuroraButton(this, "去读取记录", Resource.Drawable.ic_refresh, ButtonKind.Primary, small: true);
            goRead.Enabled = !_gachaFetching;
            goRead.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                _gachaInfoTab = GachaInfoTab.Read;
                JumpToGachaTop();
            };
            empty.AddView(goRead, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(16) });
            AddWithTopMargin(content, empty, 12);
        }
    }

    /// <summary>官方只读链接输入与状态说明。星铁在备份入口之前直接展示；鸣潮云工具失败后可粘贴兜底；原神/绝区零默认折叠。</summary>
    private void AppendGachaRecordLinkInput(LinearLayout importPanel, GachaGameRule rule)
    {
        var input = new EditText(this)
        {
            Hint = rule.GameKey == "hsr" ? "粘贴「崩坏：星穹铁道」跃迁记录完整链接" : "粘贴抽卡记录分享链接",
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
        var storedHint = rule.AuthKind == "wuwa" ? "链接有效期以库洛页面为准；过期后重新分享。" : "链接约 24 小时过期，过期后重新获取即可。";
        var hint = UiKit.Text(this, storedHint, 10.2f, Palette.Text2);
        hint.SetPadding(0, UiKit.Dp(6), 0, 0);
        importPanel.AddView(hint);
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

        var sklandRanking = rule.AuthKind == "skland" && summary.TopRank == 6;
        var goldName = summary.TopRank == 4 ? "S 级" : summary.TopRank == 6 ? "六星" : "五星";
        var secondName = summary.TopRank == 4 ? "A 级" : summary.TopRank == 6 ? "五星" : "四星";
        var metrics = new LinearLayout(this) { Orientation = Orientation.Vertical };
        metrics.SetPadding(0, UiKit.Dp(14), 0, 0);
        var row1 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row1.AddView(BuildGachaMetricTile("总抽数", summary.TotalPulls.ToString("N0", CultureInfo.InvariantCulture), Resource.Drawable.ic_history, tone),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row1.AddView(BuildGachaMetricTile(sklandRanking ? "六星总数" : $"{goldName}总数", summary.TopCount.ToString(), Resource.Drawable.ic_star_filled, Palette.Amber),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(8) });
        metrics.AddView(row1);
        var row2 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row2.SetPadding(0, UiKit.Dp(8), 0, 0);
        if (sklandRanking)
        {
            // 方舟／终末地的六星与五星只来自官方逐抽：不展示无意义的跨池平均出金，改为明确列出五星总数。
            row2.AddView(BuildGachaMetricTile($"{secondName}总数", summary.FourCount.ToString(), Resource.Drawable.ic_star_filled, Palette.Info),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        else
        {
            row2.AddView(BuildGachaMetricTile(summary.AverageTop.HasValue ? "平均出金抽数" : "平均出金 · 需 2 金", summary.AverageTop.HasValue ? $"{summary.AverageTop.Value:0.0}" : "—", Resource.Drawable.ic_bolt, Palette.Violet),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        row2.AddView(BuildGachaMetricTile($"{goldName}出货率", $"{summary.TopRate:0.00}%", Resource.Drawable.ic_gacha, Palette.Info),
            new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(8) });
        metrics.AddView(row2);
        panel.AddView(metrics);

        var secondary = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        secondary.SetGravity(GravityFlags.CenterVertical);
        secondary.SetPadding(UiKit.Dp(2), UiKit.Dp(10), 0, 0);
        secondary.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 12, Palette.Violet));
        var secondaryCopy = sklandRanking
            ? (summary.FreeCount > 0
                ? $"付费 {summary.TotalPulls - summary.FreeCount} 抽 · 免费 {summary.FreeCount} 抽（含六星 {summary.FreeTopCount} 次）"
                : "低星也计入总抽数")
            : $"{secondName}共 {summary.FourCount} 次";
        var secondaryText = UiKit.Text(this, secondaryCopy, 10.5f, Palette.Text2, bold: true);
        secondaryText.SetPadding(UiKit.Dp(5), 0, 0, 0);
        secondary.AddView(secondaryText);
        panel.AddView(secondary);
        if (sklandRanking)
        {
            // 口径细节放在对应指标旁，总览只留紧凑数字。
        }


        var judged = summary.UpCount + summary.OffBannerCount;
        if (judged > 0 || summary.VerdictUnknownCount > 0)
        {
            var winRate = judged > 0 ? summary.UpCount * 100.0 / judged : 0;
            var upBox = new LinearLayout(this) { Orientation = Orientation.Vertical };
            upBox.SetPadding(UiKit.Dp(11), UiKit.Dp(10), UiKit.Dp(11), UiKit.Dp(10));
            upBox.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.09f), 12, Palette.Alpha(Palette.Violet, 0.20f), 1);
            var upLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            upLine.SetGravity(GravityFlags.CenterVertical);
            upLine.AddView(UiKit.Icon(this, Resource.Drawable.ic_character, 16, Palette.Violet),
                new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { RightMargin = UiKit.Dp(6) });
            upLine.AddView(UiKit.Text(this, "角色活动池不歪率", 11.5f, Palette.Violet, bold: true),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            upLine.AddView(UiKit.Text(this, judged > 0 ? $"{winRate:0.0}%" : "暂无", judged > 0 ? 14f : 12f, Palette.Violet, bold: true, mono: judged > 0));
            upBox.AddView(upLine);
            if (judged > 0)
            {
                var winMeter = new GachaMeterView(this, Palette.Violet, Palette.Accent, Palette.InkAlpha(20), 8);
                winMeter.SetValue(summary.UpCount, judged);
                upBox.AddView(winMeter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(8)) { TopMargin = UiKit.Dp(9) });
            }
            var upDetail = UiKit.Text(this, $"命中 UP {summary.UpCount} 次 · 歪（非UP） {summary.OffBannerCount} 次" + (summary.VerdictUnknownCount > 0 ? $" · 未判定 {summary.VerdictUnknownCount} 次" : string.Empty), 10.6f, Palette.Text2);
            upDetail.SetPadding(0, UiKit.Dp(6), 0, 0);
            upBox.AddView(upDetail);
            if (judged == 0)
            {
                var whyUnknown = UiKit.Text(this, "无固定 UP 或名单未收录，暂不判断。", 9.5f, Palette.Text4);
                whyUnknown.SetPadding(0, UiKit.Dp(4), 0, 0);
                upBox.AddView(whyUnknown);
            }
            panel.AddView(upBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(11) });
        }
        return panel;
    }

    /// <summary>gacha 面板唯一折叠控件：按钮固定在内容下方，不再让标题栏另带可点击箭头或第二个开关。</summary>
    private TextView BuildGachaFoldControl(bool expanded, string expandCopy, string collapseCopy, string contentDescription, Action onToggle)
    {
        var toggle = UiKit.Text(this, expanded ? collapseCopy : expandCopy, 11.2f, Palette.Violet, bold: true);
        toggle.Gravity = GravityFlags.Center;
        toggle.SetPadding(UiKit.Dp(8), UiKit.Dp(11), UiKit.Dp(8), UiKit.Dp(12));
        toggle.Background = UiKit.Ripple(UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.075f), 12), Palette.InkAlpha(18), 12);
        toggle.Clickable = true; toggle.Focusable = true;
        toggle.ContentDescription = contentDescription;
        toggle.Click += (_, _) => { UiKit.Haptic(toggle); onToggle(); };
        return toggle;
    }

    private View BuildGachaMonths(GachaSummary summary)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(13));
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(UiKit.Text(this, "月度抽卡", 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(head);
        var canFoldMonths = summary.Months.Count > 6;
        var months = canFoldMonths && _gachaShowAllMonths ? summary.Months : summary.Months.Take(6).ToList();
        if (!canFoldMonths || !_gachaShowAllMonths)
        {
            // 默认态用竖向圆角柱：一眼比较月度抽数，柱顶数字是抽数、柱下星标是当月出金次数。
            // 展开到 6 个月以上时保留紧凑横向明细，长列表不会把竖轴压成不可读的细线。
            var chart = new GachaMonthChartView(this);
            chart.SetData(months);
            panel.AddView(chart, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(GachaMonthChartView.HeightDp)) { TopMargin = UiKit.Dp(7) });
            if (canFoldMonths)
                panel.AddView(BuildGachaFoldControl(false, $"展开全部 {summary.Months.Count} 个月 ▼", "收起月度明细 ▲", $"展开月度抽卡全部 {summary.Months.Count} 个月", () => { _gachaShowAllMonths = true; RenderPage(); }), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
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
            var bar = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(17), 10);
            bar.SetValue(month.Total, maxTotal);
            row.AddView(bar, new LinearLayout.LayoutParams(0, UiKit.Dp(10), 1f) { RightMargin = UiKit.Dp(10) });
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
        panel.AddView(BuildGachaFoldControl(true, $"展开全部 {summary.Months.Count} 个月 ▼", "收起月度明细 ▲", "收起月度抽卡全部月份", () => { _gachaShowAllMonths = false; RenderPage(); }), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
        return panel;
    }

    private View BuildGachaGoldLog(GachaSummary summary)
    {
        var sklandRanking = summary.GameKey is "arknights" or "endfield";
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(12));
        var titleCopy = sklandRanking ? "最近六星" : "最近出金";
        var foldKey = "gold|" + summary.GameKey;
        var collapsed = _gachaCollapsedRecent.Contains(foldKey);
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(0, UiKit.Dp(2), 0, UiKit.Dp(2));
        head.ContentDescription = $"{titleCopy}，{summary.RecentFiveStars.Count} 条";
        head.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 15, Palette.Amber),
            new LinearLayout.LayoutParams(UiKit.Dp(15), UiKit.Dp(15)) { RightMargin = UiKit.Dp(6) });
        head.AddView(UiKit.Text(this, titleCopy, 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        head.AddView(UiKit.Text(this, $"{summary.RecentFiveStars.Count} 条", 10f, Palette.Text3, mono: true));
        panel.AddView(head);
        void ToggleGold()
        {
            if (!_gachaCollapsedRecent.Add(foldKey)) _gachaCollapsedRecent.Remove(foldKey);
            PersistGachaUiSet("collapsed_recent", _gachaCollapsedRecent);
            RenderPage();
        }
        if (collapsed)
        {
            panel.AddView(BuildGachaFoldControl(false, $"展开{titleCopy} · {summary.RecentFiveStars.Count} 条 ▼", $"收起{titleCopy} ▲", $"展开{titleCopy}", ToggleGold), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
            return panel;
        }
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
            var officialArt = TryGachaOfficialArt(summary.GameKey, hit.Name, hit.ResourceId, 64,
                isUnknown ? Resource.Drawable.ic_star_filled : GachaKindIcon(kind), tone);
            if (officialArt != null)
            {
                EnableGachaArtworkPreview(officialArt, summary.GameKey, hit.Name, hit.ResourceId, GachaGameCatalog.Get(summary.GameKey)?.TopRank ?? 5);
                row.AddView(officialArt, new LinearLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(64)) { RightMargin = UiKit.Dp(10) });
            }
            else
            {
                var badge = new FrameLayout(this);
                badge.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.13f), 12, Palette.Alpha(tone, 0.27f), 1);
                badge.AddView(UiKit.Icon(this, isUnknown ? Resource.Drawable.ic_star_filled : GachaKindIcon(kind), 30, tone),
                    new FrameLayout.LayoutParams(UiKit.Dp(30), UiKit.Dp(30)) { Gravity = GravityFlags.Center });
                row.AddView(badge, new LinearLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(64)) { RightMargin = UiKit.Dp(10) });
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
            var pityCopy = sklandRanking
                ? (hit.IsFree ? "免费抽" : hit.IntervalComplete
                    ? (summary.GameKey == "endfield" ? $"付费间隔 {hit.Pity} 抽" : $"本池间隔 {hit.Pity} 抽")
                    : $"可见 {hit.Pity} 抽")
                : (hit.IntervalComplete ? $"{hit.Pity} 抽" : $"可见 {hit.Pity} 抽");
            var pityTone = sklandRanking && hit.IsFree ? Palette.Info : hit.IntervalComplete ? tone : Palette.Text3;
            var pity = UiKit.Text(this, pityCopy, 12f, pityTone, bold: true, mono: true);
            pity.Gravity = GravityFlags.End;
            right.AddView(pity);
            if (hit.IsFeatured == null && _gachaUnknownLogged.Add($"{_gachaGame}|{hit.PoolType}|{hit.Time}|{hit.ResourceId}|{hit.Name}"))
                global::CheckinHub.Android.Platform.AppDiagnostics.Log($"[GachaVerdict] game={_gachaGame} poolType={hit.PoolType} poolName={hit.PoolLabel} time={hit.Time} name={hit.Name} resourceId={hit.ResourceId} verdict=Unknown branch={hit.VerdictBranch}");
            if (hit.IsFeatured == true || hit.IsFeatured == false)
            {
                hasVerdict = true;
                var off = hit.IsFeatured == false;
                var verdictTone = off ? Palette.Danger : Palette.Success;
                var verdictText = !off ? "UP" : "歪（非UP）";
                var verdict = UiKit.Text(this, verdictText, 9.5f, verdictTone, bold: true);
                verdict.SetPadding(UiKit.Dp(7), UiKit.Dp(3), UiKit.Dp(7), UiKit.Dp(3));
                verdict.Background = UiKit.RoundRect(Palette.Alpha(verdictTone, 0.10f), 999, Palette.Alpha(verdictTone, 0.24f), 1);
                right.AddView(verdict, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(4) });
            }
            row.AddView(right, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(6) });
            panel.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(i == 0 ? 12 : 8) });
        }
        if (summary.RecentFiveStars.Count > 8 && !_gachaShowAllGold)
        {
            // 只负责一次加载更多；折叠整栏由上方唯一的总开关完成，不再出现第二个「收起」。
            var more = UiKit.Text(this, $"显示全部 {summary.RecentFiveStars.Count} 条", 11f, Palette.Violet, bold: true);
            more.Gravity = GravityFlags.Center;
            more.SetPadding(0, UiKit.Dp(11), 0, UiKit.Dp(7));
            more.Clickable = true; more.Focusable = true;
            more.Click += (_, _) => { UiKit.Haptic(more); _gachaShowAllGold = true; RenderPage(); };
            panel.AddView(more, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        if (hasVerdict)
        {
            var legendCopy = "「歪」＝本次最高品级不是当期 UP，不一定是常驻。";
            if (summary.GameKey == "arknights") legendCopy = "仅已收录当期六星名单的寻访判断 UP／歪。";
            if (summary.GameKey == "endfield") legendCopy = "仅限定与重构角色池判断 UP／歪。";
            if (summary.GameKey == "genshin") legendCopy = "「歪」＝非当期 UP，不一定是常驻；捕获明光不作逐抽标注。";
            var legend = UiKit.Text(this, legendCopy, 9.5f, Palette.Text4);
            legend.SetPadding(0, UiKit.Dp(7), 0, 0);
            panel.AddView(legend);
        }
        panel.AddView(BuildGachaFoldControl(true, $"展开{titleCopy} · {summary.RecentFiveStars.Count} 条 ▼", $"收起{titleCopy} ▲", $"收起{titleCopy}", ToggleGold), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
        return panel;
    }

    /// <summary>卡池指标统一为等宽两行：四列等宽，每格上行标签、下行数值；不足四格也保留空位，不按字长伸缩。</summary>
    private View BuildGachaStatGrid(IReadOnlyList<(string Label, string Value, Color Tone)> items, int columns = 4)
    {
        var grid = new LinearLayout(this) { Orientation = Orientation.Vertical };
        for (var start = 0; start < items.Count; start += columns)
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            for (var col = 0; col < columns; col++)
            {
                var index = start + col;
                var lp = new LinearLayout.LayoutParams(0, UiKit.Dp(52), 1f);
                if (col < columns - 1) lp.RightMargin = UiKit.Dp(6);
                if (index >= items.Count)
                {
                    row.AddView(new View(this), lp);
                    continue;
                }
                var item = items[index];
                var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
                box.SetGravity(GravityFlags.Center);
                box.SetPadding(UiKit.Dp(3), UiKit.Dp(7), UiKit.Dp(3), UiKit.Dp(6));
                box.Background = UiKit.RoundRect(Palette.Alpha(item.Tone, 0.075f), 12, Palette.Alpha(item.Tone, 0.18f), 1);
                var label = UiKit.Text(this, item.Label, 9.4f, Palette.Text3);
                label.Gravity = GravityFlags.Center; label.SetSingleLine(true); label.Ellipsize = TextUtils.TruncateAt.End;
                box.AddView(label, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                var value = UiKit.Text(this, item.Value, 13.2f, item.Tone, bold: true, mono: false);
                value.Gravity = GravityFlags.Center; value.SetSingleLine(true); value.Ellipsize = TextUtils.TruncateAt.End;
                value.SetPadding(0, UiKit.Dp(2), 0, 0);
                box.AddView(value, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                row.AddView(box, lp);
            }
            grid.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = start == 0 ? 0 : UiKit.Dp(6) });
        }
        return grid;
    }

    private View BuildGachaPoolCard(GachaPoolStats pool, string topGlyph, string gameKey)
    {
        var sklandRanking = gameKey is "arknights" or "endfield";
        var displaySettings = GachaDisplay(gameKey);
        var gameRule = GachaGameCatalog.Get(gameKey);
        var topRank = gameRule?.TopRank ?? 5;
        var secondRank = gameRule?.SecondRank ?? 4;
        var topName = GachaDisplayRules.RankName(gameKey, topRank);
        var secondName = GachaDisplayRules.RankName(gameKey, secondRank);
        var showTopRecords = displaySettings.IsRankVisible(topRank);
        var kind = GachaPoolKind(gameKey, pool.PoolType);
        var neutral = kind == BannerPoolType.Unspecified;
        var tone = neutral ? Palette.Accent : GachaKindTone(kind);
        var outer = UiKit.GlassPanel(this);
        outer.SetPadding(UiKit.Dp(11), UiKit.Dp(11), UiKit.Dp(11), UiKit.Dp(13));
        // 左边是放大的实际 UP 美术展示框，右边是该池的统计与逐行记录；展开完整逐抽后仍在整张卡片下方全宽显示。
        var upIds = new List<string>();
        var upNames = new List<string>();
        if (gameKey == "arknights")
        {
            var arkInfo = GachaArknightsPoolCatalog.Find(pool.PoolType);
            if (arkInfo != null && arkInfo.UpSixIds.Length > 0)
            {
                upIds.AddRange(arkInfo.UpSixIds);
                upNames.AddRange(arkInfo.UpSixNames);
            }
        }
        else if (gameKey == "endfield")
        {
            var efInfo = GachaEndfieldPoolCatalog.Find(pool.PoolType);
            if (efInfo != null && efInfo.HasUpSix)
            {
                upIds.Add(efInfo.UpSixId);
                upNames.Add(efInfo.UpSixName);
            }
        }
        var catalogHero = upIds.Count > 0;
        string heroName = catalogHero ? upNames[0] : string.Empty;
        string heroResourceId = catalogHero ? upIds[0] : string.Empty;
        string heroTag = catalogHero ? "本期 UP" : string.Empty;
        var heroRank = topRank;
        if (!catalogHero)
        {
            // 其余游戏接口只给池型，没有具体期次 ID；优先取本池最近确实命中的 UP，绝不把歪到的常驻冒充 UP。
            var featuredHit = pool.FiveStars.Where(hit => hit.IsFeatured == true).OrderByDescending(hit => hit.Time, StringComparer.Ordinal).FirstOrDefault();
            if (featuredHit != null)
            {
                heroName = featuredHit.Name; heroResourceId = featuredHit.ResourceId; heroTag = "最近命中的 UP";
            }
            else
            {
                var latestTop = pool.FiveStars.OrderByDescending(hit => hit.Time, StringComparer.Ordinal).FirstOrDefault();
                if (latestTop != null)
                {
                    heroName = latestTop.Name; heroResourceId = latestTop.ResourceId; heroTag = $"最近{topName}";
                }
                else
                {
                    var bestVisible = pool.Records.OrderByDescending(record => record.Rank).ThenByDescending(record => record.OccurredAtMs).FirstOrDefault();
                    if (bestVisible != null)
                    {
                        heroName = bestVisible.Name; heroResourceId = bestVisible.ResourceId; heroTag = "最近最高星记录";
                        heroRank = bestVisible.Rank;
                    }
                }
            }
        }
        // 卡池名固定在整张卡片的顶部；角色在其后展示，不再把首位角色放大挤到标题右侧。
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.AddView(UiKit.Icon(this, GachaKindIcon(kind), 18, tone), new LinearLayout.LayoutParams(UiKit.Dp(18), UiKit.Dp(18)) { RightMargin = UiKit.Dp(6) });
        var label = UiKit.Text(this, pool.Label, 15.8f, GachaKindTone(kind), bold: true);
        label.SetLineSpacing(0f, 1.24f);
        head.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var total = UiKit.Text(this, $"{pool.Total} 抽", 10.8f, Palette.Text2, bold: true, mono: true);
        total.SetPadding(UiKit.Dp(7), UiKit.Dp(3), UiKit.Dp(7), UiKit.Dp(3));
        total.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(24), 1);
        head.AddView(total, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(4) });
        outer.AddView(head);
        var card = outer;

        if (gameKey == "arknights" && upIds.Count > 0)
        {
            // 方舟：卡池名之后先完整展示全部 UP 角色；同池每个角色使用相同画框、字号和等宽位置。
            var castRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            castRow.SetGravity(GravityFlags.Top);
            castRow.SetPadding(0, UiKit.Dp(11), 0, 0);
            for (var ui = 0; ui < upIds.Count; ui++)
            {
                var upId = upIds[ui];
                var upName = ui < upNames.Count ? upNames[ui] : string.Empty;
                var upArt = TryGachaOfficialArt(gameKey, upName, upId, 92, GachaKindIcon(kind), tone);
                if (upArt != null) EnableGachaArtworkPreview(upArt, gameKey, upName, upId, topRank);
                var artFrame = new FrameLayout(this);
                artFrame.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.11f), 15, Palette.Alpha(tone, 0.27f), 1);
                if (upArt != null)
                {
                    upArt.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                    artFrame.AddView(upArt);
                }
                else artFrame.AddView(UiKit.Icon(this, GachaKindIcon(kind), 34, tone), new FrameLayout.LayoutParams(UiKit.Dp(34), UiKit.Dp(34)) { Gravity = GravityFlags.Center });
                var cell = new LinearLayout(this) { Orientation = Orientation.Vertical };
                cell.SetGravity(GravityFlags.CenterHorizontal);
                cell.AddView(artFrame, new LinearLayout.LayoutParams(UiKit.Dp(92), UiKit.Dp(92)));
                var captionRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                captionRow.SetGravity(GravityFlags.CenterHorizontal);
                var caption = UiKit.Text(this, string.IsNullOrWhiteSpace(upName) ? "本期 UP" : upName, 13.4f, Palette.Text, bold: true);
                caption.SetSingleLine(true);
                caption.Ellipsize = TextUtils.TruncateAt.End;
                captionRow.AddView(caption, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                var peerTag = UiKit.Text(this, "UP", 9.2f, Palette.Amber, bold: true);
                peerTag.SetPadding(UiKit.Dp(5), UiKit.Dp(1), UiKit.Dp(5), UiKit.Dp(1));
                peerTag.Background = UiKit.RoundRect(Palette.Alpha(Palette.Amber, 0.10f), 999, Palette.Alpha(Palette.Amber, 0.24f), 1);
                captionRow.AddView(peerTag, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(4), TopMargin = UiKit.Dp(1) });
                cell.AddView(captionRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
                var cellLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                if (ui > 0) cellLp.LeftMargin = UiKit.Dp(8);
                castRow.AddView(cell, cellLp);
            }
            outer.AddView(castRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            // 其它游戏：缩小的主视觉居左，名称与最近 UP 标签同一行放在右侧，整体是紧凑的左右结构。
            const int heroArtDp = 76;
            var heroArt = string.IsNullOrWhiteSpace(heroName) && string.IsNullOrWhiteSpace(heroResourceId)
                ? null
                : TryGachaOfficialArt(gameKey, heroName, heroResourceId, heroArtDp, GachaKindIcon(kind), tone);
            if (heroArt != null) EnableGachaArtworkPreview(heroArt, gameKey, heroName, heroResourceId, heroRank);
            var heroFrame = new FrameLayout(this);
            heroFrame.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.11f), 14, Palette.Alpha(tone, 0.27f), 1);
            if (heroArt != null)
            {
                heroArt.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                heroFrame.AddView(heroArt);
            }
            else heroFrame.AddView(UiKit.Icon(this, GachaKindIcon(kind), 32, tone), new FrameLayout.LayoutParams(UiKit.Dp(32), UiKit.Dp(32)) { Gravity = GravityFlags.Center });
            var heroRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            heroRow.SetGravity(GravityFlags.CenterVertical);
            heroRow.SetPadding(0, UiKit.Dp(10), 0, 0);
            heroRow.AddView(heroFrame, new LinearLayout.LayoutParams(UiKit.Dp(heroArtDp), UiKit.Dp(heroArtDp)) { RightMargin = UiKit.Dp(11) });
            var heroIdentity = new LinearLayout(this) { Orientation = Orientation.Vertical };
            heroIdentity.SetGravity(GravityFlags.CenterVertical);
            var heroLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            heroLine.SetGravity(GravityFlags.CenterVertical);
            var heroNameView = UiKit.Text(this, string.IsNullOrWhiteSpace(heroName) ? "UP 美术未收录" : heroName, 15.2f, string.IsNullOrWhiteSpace(heroName) ? Palette.Text3 : Palette.Text, bold: true);
            heroNameView.SetSingleLine(true); heroNameView.Ellipsize = TextUtils.TruncateAt.End;
            heroLine.AddView(heroNameView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            if (!string.IsNullOrWhiteSpace(heroTag))
            {
                var heroTagView = UiKit.Text(this, heroTag, 9.6f, Palette.Amber, bold: true);
                heroTagView.SetSingleLine(true);
                heroTagView.SetPadding(UiKit.Dp(6), UiKit.Dp(2), UiKit.Dp(6), UiKit.Dp(2));
                heroTagView.Background = UiKit.RoundRect(Palette.Alpha(Palette.Amber, 0.10f), 999, Palette.Alpha(Palette.Amber, 0.24f), 1);
                heroLine.AddView(heroTagView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(6) });
            }
            heroIdentity.AddView(heroLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            heroRow.AddView(heroIdentity, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            outer.AddView(heroRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        if (gameKey == "wuwa")
        {
            var wuwaPoolRule = GachaGameCatalog.Get("wuwa")?.Pools.FirstOrDefault(p => p.PoolType == pool.PoolType);
            var wuwaNoteCopy = pool.PoolType == "3"
                ? "常驻池不判断 UP／歪。"
                : pool.PoolType == "12"
                    ? "仅常驻五星可判为歪，其余暂不判断。"
                    : wuwaPoolRule == null
                        ? "新卡池仅展示记录，暂不判断 UP／歪。"
                        : string.Empty;
            if (wuwaNoteCopy.Length > 0)
            {
                var wuwaNote = UiKit.Text(this, wuwaNoteCopy, 10f, Palette.Text3);
                wuwaNote.SetLineSpacing(0f, 1.34f);
                wuwaNote.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
                card.AddView(wuwaNote);
            }
        }
        if (gameKey == "endfield")
        {
            // 官方池型绑定：限定/重构角色池显示单一 UP 六星；武库/重构申领显示单一 UP 六星武器；其余池型明确显示未收录，不套用相邻活动。
            var efInfo = GachaEndfieldPoolCatalog.Find(pool.PoolType);
            var efUpName = efInfo != null && efInfo.HasUpSix ? efInfo.UpSixName : null;
            var efUpIsWeapon = efInfo != null && string.Equals(efInfo.Kind, "weapon", StringComparison.Ordinal);
            var efHasUp = !string.IsNullOrWhiteSpace(efUpName);
            var efCopy = efHasUp
                ? (efUpIsWeapon ? $"本期六星武器：{efUpName}" : $"本期六星角色：{efUpName}")
                : "本期六星名单尚未收录";
            var efNote = UiKit.Text(this, efCopy, 10.5f, efHasUp ? Palette.Amber : Palette.Text3, bold: efHasUp);
            efNote.SetLineSpacing(0f, 1.3f);
            efNote.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
            card.AddView(efNote);
        }
        if (gameKey == "arknights" && pool.Records.Count > 0)
        {
            // 方舟：全部 UP 角色等权展示之后，再给出官方名单介绍；找不到时明确写未收录，不用其它角色顶替。
            var arkInfo = GachaArknightsPoolCatalog.Find(pool.PoolType);
            var arkHasUp = arkInfo != null && arkInfo.UpSixNames.Length > 0;
            var arkCopy = arkHasUp
                ? $"本期六星角色：{string.Join(" / ", arkInfo!.UpSixNames)}"
                : "本期六星名单尚未收录";
            var akNote = UiKit.Text(this, arkCopy, 11.2f, arkHasUp ? Palette.Amber : Palette.Text3, bold: arkHasUp);
            akNote.SetLineSpacing(0f, 1.3f);
            akNote.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
            card.AddView(akNote);
        }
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
            var meter = new GachaMeterView(this, barStart, barEnd, Palette.InkAlpha(19), 10);
            meter.SetValue(Math.Min(pool.CurrentPity, pool.HardPity), pool.HardPity);
            card.AddView(meter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(10)) { TopMargin = UiKit.Dp(9) });
            if (pool.CurrentPityIsLowerBound)
            {
                var lower = UiKit.Text(this, remaining <= 0 ? "尚未见金 · 记录可能未取全" : "尚未出金 · 实际垫抽可能更多", 10f, near ? Palette.Warning : Palette.Text4);
                lower.SetPadding(0, UiKit.Dp(6), 0, 0);
                card.AddView(lower);
            }
            // 特殊保底组由上方「已垫」数字直接表达，不再附加一整段规则说明。

            if (pool.FourHardPity > 0)
            {
                var fourName = topGlyph == "S" ? "A 级及以上" : "四星及以上";
                var fourRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                fourRow.SetGravity(GravityFlags.CenterVertical);
                fourRow.SetPadding(0, UiKit.Dp(10), 0, 0);
                fourRow.AddView(UiKit.Text(this, $"{fourName}垫抽", 10.5f, Palette.Text3), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                fourRow.AddView(UiKit.Text(this, $"{pool.CurrentFourPity} / {pool.FourHardPity}", 10.5f, Palette.Text2, bold: true, mono: true));
                card.AddView(fourRow);
                var fourMeter = new GachaMeterView(this, Palette.Violet, Palette.Info, Palette.InkAlpha(15), 6);
                fourMeter.SetValue(Math.Min(pool.CurrentFourPity, pool.FourHardPity), pool.FourHardPity);
                card.AddView(fourMeter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(6)) { TopMargin = UiKit.Dp(7) });
            }
        }
        else
        {
            var countCopy = sklandRanking
                ? (gameKey == "endfield"
                    ? "武器申领不计入抽数保底。"
                    : "保底规则未收录，暂只统计抽数。")
                : "仅统计抽数与出金";
            var countOnly = UiKit.Text(this, countCopy, 11f, Palette.Text3);
            countOnly.SetLineSpacing(0f, 1.36f);
            countOnly.SetPadding(0, UiKit.Dp(9), 0, 0);
            card.AddView(countOnly);
        }

        // 以下统计、垫抽与记录均沿整张卡片的全宽纵向排列；角色身份只占上方紧凑一行。
        // 卡池指标：四列等宽，每格标签在上、数值在下；常规与判定指标合计最多两行，不再按字数收缩或截断。
        var stats = new List<(string Label, string Value, Color Tone)>();
        void StatItem(string label, string value, Color tone) => stats.Add((label, value, tone));
        var rateLabel = gameKey == "arknights" ? "六星出率" : $"{topName}出货率";
        if (sklandRanking)
        {
            StatItem($"{topName}数量", pool.TopCount.ToString(), Palette.Amber);
            if (gameKey == "endfield")
                StatItem("付费 / 免费", $"{pool.Total - pool.FreeCount} / {pool.FreeCount} 抽", Palette.Text);
            StatItem($"{secondName}数量", pool.FourCount.ToString(), gameKey == "arknights" ? Palette.Amber : Palette.Info);
            StatItem(rateLabel, $"{pool.TopRate:0.00}%", gameKey == "arknights" ? Palette.Text : Palette.Info);
        }
        else
        {
            StatItem($"{topName}数量", pool.TopCount.ToString(), Palette.Amber);
            StatItem("平均出金", pool.AverageTop.HasValue ? $"{pool.AverageTop.Value:0.0} 抽" : "—", Palette.Violet);
            StatItem($"{secondName}数量", pool.FourCount.ToString(), Palette.Info);
            StatItem(rateLabel, $"{pool.TopRate:0.00}%", Palette.Text);
        }
        if (pool.UpWinRate.HasValue || pool.UpCount > 0 || pool.OffBannerCount > 0)
        {
            if (pool.UpWinRate.HasValue) StatItem("不歪率", $"{pool.UpWinRate.Value:0.0}%", Palette.Violet);
            StatItem("UP 命中", $"{pool.UpCount} 次", Palette.Success);
            StatItem("歪（非UP）", $"{pool.OffBannerCount} 次", Palette.Danger);
            if (pool.VerdictUnknownCount > 0) StatItem("未判定", $"{pool.VerdictUnknownCount} 条", Palette.Text3);
        }
        var statsWrap = new LinearLayout(this) { Orientation = Orientation.Vertical };
        statsWrap.SetPadding(0, UiKit.Dp(11), 0, 0);
        statsWrap.AddView(BuildGachaStatGrid(stats), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(statsWrap, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        if (sklandRanking && gameKey == "endfield" && pool.FreeCount > 0)
        {
            var freeNote = UiKit.Text(this, $"免费六星 {pool.FreeTopCount} 次，已计入六星总数", 10f, Palette.Info, bold: true);
            freeNote.SetPadding(0, UiKit.Dp(7), 0, 0);
            card.AddView(freeNote);
        }

        if (pool.VerdictUnknownCount > 0)
        {
            var unknownOnly = UiKit.Text(this, $"未判定 UP／歪 {pool.VerdictUnknownCount} 条 · 该池无固定 UP 或名单未收录", 10f, Palette.Text3);
            unknownOnly.SetPadding(0, UiKit.Dp(7), 0, 0);
            card.AddView(unknownOnly);
        }
        else if (pool.UpWinRate.HasValue)
        {
            // 词语解释只在首次出现时给一行，不再重复计数或堆叠口径说明。
            var upMeaning = UiKit.Text(this, $"「歪」＝本次{topName}不是当期 UP，不一定是常驻。", 9.8f, Palette.Text4);
            upMeaning.SetPadding(0, UiKit.Dp(7), 0, 0);
            card.AddView(upMeaning);
        }

        // 每张池卡只保留一个记录折叠入口（完整记录区的底部按钮）。展开后才同时显示最近五星预览与逐抽清单；关闭完整记录显示时不提供折叠。
        var poolRecordsExpanded = _gachaExpandedRecords.Contains(gameKey + "|" + pool.PoolType);
        var poolRecordsCanFold = displaySettings.ShowFullRecords && pool.Records.Count > 0;
        if (pool.FiveStars.Count > 0 && showTopRecords && (!poolRecordsCanFold || poolRecordsExpanded))
        {
            var recent = pool.FiveStars.Take(3).ToList();
            var recentLabel = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            recentLabel.SetGravity(GravityFlags.CenterVertical);
            recentLabel.SetPadding(0, UiKit.Dp(12), 0, UiKit.Dp(3));
            recentLabel.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 14, Palette.Amber),
                new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(5) });
            recentLabel.AddView(UiKit.Text(this, topName.StartsWith("S", StringComparison.Ordinal) ? $"最近 {topName}" : $"最近{topName}", 12.2f, Palette.Text3, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            if (pool.FiveStars.Count > recent.Count)
                recentLabel.AddView(UiKit.Text(this, $"共 {pool.FiveStars.Count} 条", 10.2f, Palette.Text4, mono: true));
            foreach (var hit in recent)
            {
                var hitKind = GachaRecordKind(gameKey, hit.PoolType, hit.ItemType);
                var hitTone = hitKind == BannerPoolType.Unspecified ? Palette.Text : GachaKindTone(hitKind);
                // 实际美术放大为主体；UP／歪（非UP）徽标固定在行右上角，与名称同行但不挤占出金时间那一行。
                var goldWrap = new FrameLayout(this);
                var goldRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                goldRow.SetGravity(GravityFlags.CenterVertical);
                goldRow.SetPadding(UiKit.Dp(6), UiKit.Dp(6), UiKit.Dp(7), UiKit.Dp(6));
                goldRow.Background = UiKit.RoundRect(Palette.InkAlpha(7), 12, Palette.LineTint(24), 1);
                const int recentArtDp = 64;
                var hitArt = TryGachaOfficialArt(gameKey, hit.Name, hit.ResourceId, recentArtDp,
                    hitKind == BannerPoolType.Unspecified ? Resource.Drawable.ic_star_filled : GachaKindIcon(hitKind),
                    hitKind == BannerPoolType.Unspecified ? Palette.Amber : hitTone);
                if (hitArt != null)
                {
                    EnableGachaArtworkPreview(hitArt, gameKey, hit.Name, hit.ResourceId, topRank);
                    goldRow.AddView(hitArt, new LinearLayout.LayoutParams(UiKit.Dp(recentArtDp), UiKit.Dp(recentArtDp)) { RightMargin = UiKit.Dp(9) });
                }
                else
                    goldRow.AddView(UiKit.Icon(this, hitKind == BannerPoolType.Unspecified ? Resource.Drawable.ic_star_filled : GachaKindIcon(hitKind), 32, hitKind == BannerPoolType.Unspecified ? Palette.Amber : hitTone),
                        new LinearLayout.LayoutParams(UiKit.Dp(recentArtDp), UiKit.Dp(recentArtDp)) { RightMargin = UiKit.Dp(9), Gravity = GravityFlags.Center });
                var mid = new LinearLayout(this) { Orientation = Orientation.Vertical };
                var hitName = UiKit.Text(this, string.IsNullOrWhiteSpace(hit.Name) ? "未命名物品" : hit.Name, 13.8f, hitTone, bold: true);
                hitName.SetSingleLine(true); hitName.Ellipsize = TextUtils.TruncateAt.End;
                mid.AddView(hitName, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                var hitPityCopy = !sklandRanking
                    ? (hit.IntervalComplete ? $"第 {hit.Pity} 抽" : $"可见 {hit.Pity} 抽")
                    : (hit.IsFree ? "免费抽" : hit.IntervalComplete
                        ? (gameKey == "endfield" ? $"付费间隔 {hit.Pity} 抽" : $"本池间隔 {hit.Pity} 抽")
                        : $"可见 {hit.Pity} 抽");
                var hitDetail = UiKit.Text(this, $"{hitPityCopy} · {ShortGachaTime(hit.Time)}", 10.6f, sklandRanking && hit.IsFree ? Palette.Info : Palette.Text3, bold: sklandRanking && hit.IsFree);
                hitDetail.SetPadding(0, UiKit.Dp(3), 0, 0);
                mid.AddView(hitDetail, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                goldRow.AddView(mid, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                goldWrap.AddView(goldRow, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                if (hit.IsFeatured == true || hit.IsFeatured == false)
                {
                    var off = hit.IsFeatured == false;
                    var verdictTone = off ? Palette.Danger : Palette.Success;
                    var verdictCopy = off ? "歪（非UP）" : "UP";
                    var verdict = UiKit.Text(this, verdictCopy, 10.5f, verdictTone, bold: true);
                    verdict.SetPadding(UiKit.Dp(6), UiKit.Dp(2), UiKit.Dp(6), UiKit.Dp(2));
                    verdict.Background = UiKit.RoundRect(Palette.Alpha(verdictTone, 0.10f), 999, Palette.Alpha(verdictTone, 0.24f), 1);
                    // 名称为右侧徽标预留空间；出金抽数/时间仍可使用完整宽度。
                    hitName.SetPadding(0, 0, UiKit.Dp(76), 0);
                    goldWrap.AddView(verdict, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { Gravity = GravityFlags.End | GravityFlags.Top, RightMargin = UiKit.Dp(8), TopMargin = UiKit.Dp(16) });
                }
                card.AddView(goldWrap, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
            }
        }
        else if (showTopRecords)
        {
            var none = UiKit.Text(this, topName.StartsWith("S", StringComparison.Ordinal) ? $"该池可见记录中暂无 {topName}" : $"该池可见记录中暂无{topName}", 10.5f, Palette.Text3);
            none.SetPadding(0, UiKit.Dp(9), 0, 0);
            card.AddView(none);
        }
        // v3.8.01：六款游戏逐池都提供「全部抽卡记录」展开；不再只让森空岛游戏看到高星明细，也不只显示对应出金。
        // 逐抽明细在整张卡片下方全宽展开/折叠，不挤在右侧窄栏里。
        if (pool.Records.Count > 0 && displaySettings.ShowFullRecords) AppendGachaAllRecords(outer, pool, gameKey, displaySettings);
        return outer;
    }

    private static string GachaRankCopy(string gameKey, int rank)
        => GachaDisplayRules.RankName(gameKey, rank) + " " + GachaDisplayRules.RankStars(rank);

    /// <summary>
    /// 六款游戏统一：每张卡池卡片按各自的显示设置展开逐抽记录（最新在前）。
    /// 默认只显示四星及以上（方舟/终末地含六星、五星、四星；绝区零 S/A），可逐游戏设置其他星级。
    /// 展开先渲染最近 60 条，底部可继续追加，也可直接折叠回去。
    /// </summary>
    private void AppendGachaAllRecords(LinearLayout card, GachaPoolStats pool, string gameKey, GachaDisplaySettings displaySettings)
    {
        // Analyzer 已按时间升序保存 Records；倒序即最新在前，不另外按名称或 ID 重排而破坏十连顺序。
        var allNewest = pool.Records.AsEnumerable().Reverse().ToList();
        if (allNewest.Count == 0) return;
        var ordered = allNewest.Where(record => displaySettings.IsRankVisible(record.Rank)).ToList();
        if (ordered.Count == 0) return;
        var hiddenCount = allNewest.Count - ordered.Count;
        var stateKey = gameKey + "|" + pool.PoolType;
        var expanded = _gachaExpandedRecords.Contains(stateKey);
        void Collapse()
        {
            _gachaExpandedRecords.Remove(stateKey);
            _gachaRecordLimits.Remove(stateKey);
            PersistGachaUiSet("expanded_records", _gachaExpandedRecords);
            RenderPage();
        }
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(9), UiKit.Dp(8), UiKit.Dp(9), UiKit.Dp(8));
        // 标题行只展示记录范围；整个面板唯一的展开/收起按钮在底部，避免一框两处开关。
        head.Background = UiKit.RoundRect(Palette.InkAlpha(6), 12, Palette.LineTint(22), 1);
        head.AddView(UiKit.Icon(this, Resource.Drawable.ic_history, 14, Palette.Violet), new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(7) });
        var headText = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var countCopy = expanded && hiddenCount == 0 ? $"全部抽卡记录 {ordered.Count} 条" : $"抽卡记录 {ordered.Count} 条";
        headText.AddView(UiKit.Text(this, countCopy, 11.5f, Palette.Text, bold: true));
        if (hiddenCount > 0)
        {
            var hidden = UiKit.Text(this, $"已隐藏 {hiddenCount} 条未选星级", 9.3f, Palette.Text4);
            hidden.SetPadding(0, UiKit.Dp(2), 0, 0);
            headText.AddView(hidden);
        }
        head.AddView(headText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(head, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(11) });
        if (expanded)
        {
        var expandedCount = _gachaRecordLimits.TryGetValue(stateKey, out var saved) && saved > 0 ? saved : GachaRecordPageSize;
        var visible = ordered.Take(expandedCount).ToList();
        var rule = GachaGameCatalog.Get(gameKey);
        var topRank = rule?.TopRank ?? 5;
        foreach (var record in visible)
        {
            var kind = GachaRecordKind(gameKey, record.PoolType, record.ItemType);
            var kindTone = kind == BannerPoolType.Unspecified ? Palette.Text2 : GachaKindTone(kind);
            var rankTone = GachaRankTone(gameKey, record.Rank);
            var topHit = record.Rank >= topRank;
            // 最高星与方舟五星视作金档；四星/A 级作为高星档单独提亮，低星在开启后完整显示但视觉弱化。
            var goldBand = topHit || (gameKey == "arknights" && record.Rank >= 5);
            var notable = GachaDisplayRules.IsNotableRank(gameKey, record.Rank);
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(UiKit.Dp(5), UiKit.Dp(5), UiKit.Dp(6), UiKit.Dp(5));
            row.Background = UiKit.RoundRect(Palette.InkAlpha(goldBand ? 11 : notable ? 8 : 5), 13, Palette.Alpha(rankTone, goldBand ? 0.30f : notable ? 0.20f : 0.10f), 1);
            var recordName = string.IsNullOrWhiteSpace(record.Name) ? "未命名物品" : record.Name;
            row.ContentDescription = $"{recordName}，{GachaRankCopy(gameKey, record.Rank)}，{GachaDetailTime(record.Time)}" + (record.IsFree && gameKey == "endfield" ? "，免费抽" : string.Empty);
            var artSize = goldBand ? 46 : notable ? 44 : 40;
            var art = TryGachaOfficialArt(gameKey, record.Name, record.ResourceId, artSize, GachaKindIcon(kind), kindTone);
            if (art != null)
            {
                EnableGachaArtworkPreview(art, gameKey, record.Name, record.ResourceId, record.Rank);
                row.AddView(art, new LinearLayout.LayoutParams(UiKit.Dp(artSize), UiKit.Dp(artSize)) { RightMargin = UiKit.Dp(10), LeftMargin = UiKit.Dp(3) });
            }
            else
            {
                var fallback = new FrameLayout(this);
                fallback.Background = UiKit.RoundRect(Palette.Alpha(kindTone, 0.12f), 10, Palette.Alpha(kindTone, 0.24f), 1);
                fallback.AddView(UiKit.Icon(this, GachaKindIcon(kind), 18, kindTone), new FrameLayout.LayoutParams(UiKit.Dp(18), UiKit.Dp(18)) { Gravity = GravityFlags.Center });
                row.AddView(fallback, new LinearLayout.LayoutParams(UiKit.Dp(artSize), UiKit.Dp(artSize)) { RightMargin = UiKit.Dp(10), LeftMargin = UiKit.Dp(3) });
            }
            var mid = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var name = UiKit.Text(this, string.IsNullOrWhiteSpace(record.Name) ? "未命名物品" : record.Name, goldBand ? 14f : 13f, notable ? Palette.Text : Palette.Text2, bold: true);
            name.SetSingleLine(true); name.Ellipsize = TextUtils.TruncateAt.End;
            mid.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var timeText = UiKit.Text(this, GachaDetailTime(record.Time), 10f, Palette.Text3, mono: true);
            timeText.SetSingleLine(true); timeText.Ellipsize = TextUtils.TruncateAt.End;
            timeText.SetPadding(0, UiKit.Dp(3), 0, 0);
            mid.AddView(timeText);
            row.AddView(mid, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
            right.SetGravity(GravityFlags.End);
            var rank = UiKit.Text(this, GachaRankCopy(gameKey, record.Rank), 10.2f, rankTone, bold: true);
            rank.Gravity = GravityFlags.End; right.AddView(rank);
            if (record.IsFree && gameKey == "endfield")
            {
                var free = UiKit.Text(this, "免费抽", 9f, Palette.Success, bold: true);
                free.Gravity = GravityFlags.End; free.SetPadding(0, UiKit.Dp(3), 0, 0); right.AddView(free);
            }
            row.AddView(right, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(6) });
            card.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
        }
        if (ordered.Count > visible.Count)
        {
            var more = UiKit.Text(this, $"再显示 {Math.Min(GachaRecordPageSize, ordered.Count - visible.Count)} 条", 10.5f, Palette.Violet, bold: true);
            more.Gravity = GravityFlags.Center;
            more.SetPadding(0, UiKit.Dp(12), 0, UiKit.Dp(4));
            more.Clickable = true;
            more.Click += (_, _) =>
            {
                _gachaRecordLimits[stateKey] = visible.Count + GachaRecordPageSize;
                RenderPage();
            };
            card.AddView(more, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        }
        // 唯一的展开/收起入口固定在展示区下方：展开后滚到末尾直接收回；折叠时也从同一位置重新展开。
        var toggle = UiKit.Text(this, expanded ? "收起抽卡记录 ▲" : $"展开抽卡记录 · {ordered.Count} 条 ▼", 11f, Palette.Violet, bold: true);
        toggle.Gravity = GravityFlags.Center;
        toggle.SetPadding(0, UiKit.Dp(11), 0, UiKit.Dp(12));
        toggle.Background = UiKit.Ripple(UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.075f), 12), Palette.InkAlpha(18), 12);
        toggle.Clickable = true; toggle.Focusable = true;
        toggle.ContentDescription = expanded ? $"收起 {pool.Label} 的抽卡记录" : $"展开 {pool.Label} 的 {ordered.Count} 条抽卡记录";
        toggle.Click += (_, _) =>
        {
            UiKit.Haptic(toggle);
            if (expanded) { Collapse(); return; }
            _gachaRecordLimits.Remove(stateKey);
            _gachaExpandedRecords.Add(stateKey);
            PersistGachaUiSet("expanded_records", _gachaExpandedRecords);
            RenderPage();
        };
        card.AddView(toggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
    }

    /// <summary>逐抽明细只展示到分钟，去掉秒与内部顺序字段，保持列表清爽。</summary>
    private static string GachaDetailTime(string? time)
    {
        var value = (time ?? string.Empty).Trim();
        return value.Length >= 16 ? value[..16] : value;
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
            _gachaInfoTab = GachaInfoTab.Read;
            _gachaMessage = "请先粘贴分享链接。";
            _gachaMessageError = true;
            JumpToGachaTop();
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

    /// <summary>点击读取后立即把固定进度区域滚到视口上部，方便观察实时进度；只作用于本轮渲染出的标签，不改变记录或页签。</summary>
    private void ScrollGachaProgressIntoView()
    {
        var label = _gachaProgressLabel;
        var scroll = _pageScroll;
        if (label == null || scroll == null) return;
        label.Post(() =>
        {
            if (!ReferenceEquals(_gachaProgressLabel, label) || !ReferenceEquals(_pageScroll, scroll)) return;
            var labelAt = new int[2];
            var scrollAt = new int[2];
            label.GetLocationOnScreen(labelAt);
            scroll.GetLocationOnScreen(scrollAt);
            var target = Math.Max(0, scroll.ScrollY + labelAt[1] - scrollAt[1] - UiKit.Dp(96));
            scroll.SmoothScrollTo(0, target);
        });
    }

    private async Task RunGachaFetchAsync(
        string gameKey, Func<CancellationToken, IProgress<string>, Task<GachaFetchResult>> operation, bool clearLinkInputOnSuccess)
    {
        if (_gachaFetching) return;
        _gachaFetching = true;
        _gachaGame = gameKey;
        _gachaInfoTab = GachaInfoTab.Read;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaProgressText = "正在准备读取…";
        _gachaCts?.Dispose();
        _gachaCts = new CancellationTokenSource();
        var token = _gachaCts.Token;
        var generation = ++_gachaGeneration;
        RenderPage();
        ScrollGachaProgressIntoView();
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
                // v3.15：保存成功后先让用户确认本次读取结果，再由确认按钮进入分析页；失败/取消留在读取页。
                UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
                ShowGachaReadResultConfirmation(gameKey, result.Message, result.AddedCount, () =>
                {
                    _gachaGame = gameKey;
                    _gachaInfoTab = GachaInfoTab.Results;
                    _gachaScrollToTop = true;
                    RenderPage();
                });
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
