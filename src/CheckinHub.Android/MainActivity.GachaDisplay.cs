using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// v3.11：抽卡记录显示设置（每个游戏独立）。只控制呈现，不修改档案、总抽或概率统计。
public partial class MainActivity
{
    private const int GachaDisplayPrefsVersion = 1;
    private readonly Dictionary<string, GachaDisplaySettings> _gachaDisplaySettings = new(StringComparer.Ordinal);

    private static string GachaDisplayPrefKey(string gameKey, string suffix)
        => $"gacha_display_v{GachaDisplayPrefsVersion}_{gameKey}_{suffix}";

    private GachaDisplaySettings GachaDisplay(string gameKey)
    {
        if (_gachaDisplaySettings.TryGetValue(gameKey, out var cached)) return cached;
        var defaults = GachaDisplayRules.Defaults(gameKey);
        var summary = _gachaService?.LoadLatestSummary(gameKey);
        var savedMask = _prefs.GetInt(GachaDisplayPrefKey(gameKey, "rank_mask"), defaults.RankMask);
        // 旧版本曾把方舟的“三星”选项错误给终末地；读取时按当前游戏实际档位与已有记录纠偏，不能保留无效位。
        var mask = GachaDisplayRules.SanitizeMask(gameKey, savedMask, summary);
        var showFull = _prefs.GetBoolean(GachaDisplayPrefKey(gameKey, "show_full"), defaults.ShowFullRecords);
        var settings = new GachaDisplaySettings { ShowFullRecords = showFull, RankMask = mask };
        _gachaDisplaySettings[gameKey] = settings;
        return settings;
    }

    private void SaveGachaDisplay(string gameKey, GachaDisplaySettings settings)
    {
        _gachaDisplaySettings[gameKey] = settings.Clone();
        _prefs.Edit()
            .PutBoolean(GachaDisplayPrefKey(gameKey, "show_full"), settings.ShowFullRecords)
            .PutInt(GachaDisplayPrefKey(gameKey, "rank_mask"), settings.RankMask)
            .Apply();
        // 筛选变化后重新从第一页展开，避免沿用旧筛选下的条数或展开状态。
        var prefix = gameKey + "|";
        foreach (var key in _gachaExpandedRecords.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _gachaExpandedRecords.Remove(key);
        PersistGachaUiSet("expanded_records", _gachaExpandedRecords);
        foreach (var key in _gachaRecordLimits.Keys.Where(key => key.StartsWith(prefix, StringComparison.Ordinal)).ToList())
            _gachaRecordLimits.Remove(key);
    }

    /// <summary>记录明细与星级的统一配色：最高星金、方舟五星也金、四星/A 级紫、三星/B 级蓝、低星弱化。</summary>
    private static Color GachaRankTone(string gameKey, int rank)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        var topRank = rule?.TopRank ?? 5;
        if (rank >= topRank) return Palette.Amber;
        if (gameKey == "arknights" && rank >= 5) return Palette.Amber;
        if (rank == 5) return Palette.Violet;
        if (rank == 4 && gameKey != "zzz") return Palette.Violet;
        if (gameKey == "zzz" && rank == 3) return Palette.Violet;
        if (rank == 3 || (gameKey == "zzz" && rank == 2)) return Palette.Info;
        return Palette.Text3;
    }

    private static string GachaRankBadge(string gameKey, int rank)
        => GachaDisplayRules.RankName(gameKey, rank) + " " + GachaDisplayRules.RankStars(rank);

    /// <summary>结果页顶部的显示设置入口：随时看出当前显示哪些星级、是否显示完整记录。</summary>
    private View BuildGachaDisplayBar(GachaGameRule rule, GachaSummary? summary)
    {
        var settings = GachaDisplay(rule.GameKey);
        var visibleRanks = GachaDisplayRules.AvailableRanks(rule.GameKey, summary)
            .Where(settings.IsRankVisible).ToList();
        var titleCopy = "记录显示";
        var detailCopy = !settings.ShowFullRecords
            ? "逐抽明细已关闭 · 只保留概览、出金与卡池统计"
            : visibleRanks.Count == 0
                ? "明细未选择星级"
                : "显示：" + string.Join(" / ", visibleRanks.Select(rank => GachaDisplayRules.RankName(rule.GameKey, rank)));
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10));
        bar.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.075f), 15, Palette.Alpha(Palette.Violet, 0.22f), 1);
        bar.ContentDescription = $"记录显示设置，{detailCopy}，点按调整";
        bar.AddView(UiKit.Icon(this, Resource.Drawable.ic_settings, 18, Palette.Violet),
            new LinearLayout.LayoutParams(UiKit.Dp(18), UiKit.Dp(18)) { RightMargin = UiKit.Dp(9) });
        var lines = new LinearLayout(this) { Orientation = Orientation.Vertical };
        lines.AddView(UiKit.Text(this, titleCopy, 12.5f, Palette.Text, bold: true));
        var detail = UiKit.Text(this, detailCopy, 10.2f, Palette.Text2);
        detail.SetLineSpacing(0f, 1.3f);
        detail.SetPadding(0, UiKit.Dp(3), 0, 0);
        lines.AddView(detail);
        bar.AddView(lines, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var adjust = new AuroraButton(this, "调整", Resource.Drawable.ic_settings, ButtonKind.Secondary, small: true);
        adjust.ContentDescription = "调整这个游戏的记录显示设置";
        adjust.Click += (_, _) => { if (!_gachaFetching) ShowGachaDisplaySettings(rule.GameKey); };
        bar.AddView(adjust, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(38)) { LeftMargin = UiKit.Dp(8) });
        bar.Clickable = true;
        bar.Click += (_, _) => { if (!_gachaFetching) ShowGachaDisplaySettings(rule.GameKey); };
        return bar;
    }

    private void ShowGachaDisplaySettings(string gameKey)
    {
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null) return;
        var summary = _gachaService?.LoadLatestSummary(gameKey);
        var ranks = GachaDisplayRules.AvailableRanks(gameKey, summary).ToList();
        var defaults = GachaDisplayRules.Defaults(gameKey);
        var current = GachaDisplay(gameKey).Clone();
        var mask = current.RankMask;
        var showFull = current.ShowFullRecords;
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("抽卡记录显示", $"{rule.DisplayName} · 只影响记录怎么显示，不改变抽卡统计", iconRes: Resource.Drawable.ic_settings, iconColor: Palette.Violet));

            // 主开关：是否展示逐抽明细。关闭只收起明细，概览、出金与卡池进度照常保留。
            var fullRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            fullRow.SetGravity(GravityFlags.CenterVertical);
            fullRow.SetPadding(UiKit.Dp(11), UiKit.Dp(10), UiKit.Dp(7), UiKit.Dp(10));
            fullRow.Background = UiKit.RoundRect(Palette.Alpha(Palette.Violet, 0.07f), 14, Palette.Alpha(Palette.Violet, 0.20f), 1);
            var fullText = new LinearLayout(this) { Orientation = Orientation.Vertical };
            fullText.AddView(UiKit.Text(this, "显示完整记录", 13f, Palette.Text, bold: true));
            var fullDesc = UiKit.Text(this, "开启后可在每个卡池下方展开逐抽明细；关闭后不再显示明细。", 10.2f, Palette.Text2);
            fullDesc.SetLineSpacing(0f, 1.32f);
            fullDesc.SetPadding(0, UiKit.Dp(3), UiKit.Dp(8), 0);
            fullText.AddView(fullDesc);
            fullRow.AddView(fullText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var fullSwitch = new ToggleSwitch(this);
            fullSwitch.SetMotion(_motionEnabled);
            fullSwitch.SetOn(showFull);
            fullSwitch.ContentDescription = "显示完整记录";
            fullSwitch.Toggled += (_, _) => showFull = fullSwitch.IsOn;
            fullRow.AddView(fullSwitch);
            card.AddView(fullRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var rankTitle = new LinearLayout(this) { Orientation = Orientation.Vertical };
            rankTitle.SetPadding(UiKit.Dp(2), UiKit.Dp(15), UiKit.Dp(2), UiKit.Dp(3));
            rankTitle.AddView(UiKit.Text(this, "显示哪些星级", 11.5f, Palette.Text3, bold: true));
            var rankTip = UiKit.Text(this, rule.TopRank >= 6 ? "这个游戏有六星；可分别选择六星、五星、四星、三星等。" : rule.TopRank == 4 ? "绝区零以 S / A / B 分级。" : "可分别选择五星、四星、三星等；这个游戏没有六星。", 9.8f, Palette.Text4);
            rankTip.SetLineSpacing(0f, 1.3f);
            rankTip.SetPadding(0, UiKit.Dp(3), 0, 0);
            rankTitle.AddView(rankTip);
            card.AddView(rankTitle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var checks = new Dictionary<int, CheckBoxView>();
            foreach (var rank in ranks)
            {
                var localRank = rank;
                var bit = 1 << localRank;
                var tone = GachaRankTone(gameKey, localRank);
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetMinimumHeight(UiKit.Dp(46));
                row.SetPadding(UiKit.Dp(6), UiKit.Dp(2), UiKit.Dp(9), UiKit.Dp(2));
                row.Background = UiKit.Ripple(UiKit.RoundRect(Palette.InkAlpha(5), 11, Palette.LineTint(18), 1), Palette.InkAlpha(16), 11);
                row.Clickable = true; row.Focusable = true;
                var check = new CheckBoxView(this);
                check.SetMotion(_motionEnabled);
                check.SetState((mask & bit) != 0);
                // 整行是唯一点击目标：自绘方块不拦截触摸，点方块、星级名或计数都会触发同一个切换，避免“点勾选框没反应”。
                check.Clickable = false;
                check.Focusable = false;
                row.ContentDescription = (check.Checked ? "已勾选，" : "未勾选，") + "显示" + GachaDisplayRules.RankName(gameKey, localRank);
                void Toggle()
                {
                    var next = !check.Checked;
                    if (!next && (mask & ~bit) == 0)
                    {
                        ShowToast("至少保留一个星级；不想看明细可以关闭「显示完整记录」");
                        return;
                    }
                    check.SetState(next, false, true);
                    mask = next ? (mask | bit) : (mask & ~bit);
                }
                row.Click += (_, _) => { Toggle(); row.ContentDescription = (check.Checked ? "已勾选，" : "未勾选，") + "显示" + GachaDisplayRules.RankName(gameKey, localRank); };
                row.AddView(check);
                var label = UiKit.Text(this, GachaRankBadge(gameKey, localRank), 13f, tone, bold: true);
                row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(4) });
                if (summary != null)
                {
                    var count = GachaDisplayRules.CountRank(summary, localRank);
                    if (count > 0) row.AddView(UiKit.Text(this, $"{count} 条", 10f, Palette.Text3, mono: true));
                }
                checks[localRank] = check;
                card.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(5) });
            }

            var scope = UiKit.Text(this, "星级选择同时作用于逐抽明细和最近出金列表；总抽数、卡池统计与概率分析始终使用完整记录。每个游戏分别记住自己的设置。", 9.8f, Palette.Text3);
            scope.SetLineSpacing(0f, 1.35f);
            scope.SetPadding(UiKit.Dp(2), UiKit.Dp(9), UiKit.Dp(2), 0);
            card.AddView(scope);

            var reset = new AuroraButton(this, "恢复默认", 0, ButtonKind.Ghost, small: true);
            reset.Click += (_, _) =>
            {
                mask = defaults.RankMask;
                showFull = defaults.ShowFullRecords;
                fullSwitch.SetOn(showFull, true);
                foreach (var pair in checks)
                    pair.Value.SetState((mask & (1 << pair.Key)) != 0, false, true);
            };
            var done = new AuroraButton(this, "完成", 0, ButtonKind.Primary, small: true);
            done.Click += (_, _) =>
            {
                if (mask == 0)
                {
                    ShowToast("至少保留一个星级；不想看明细可以关闭「显示完整记录」");
                    return;
                }
                SaveGachaDisplay(gameKey, new GachaDisplaySettings { ShowFullRecords = showFull, RankMask = mask });
                CloseModal();
                RenderPage();
            };
            card.AddView(BuildModalFooter(reset, done));
        });
    }
}
