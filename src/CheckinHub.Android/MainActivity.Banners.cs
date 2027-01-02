using System.Text;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// R9：卡池是独立的呈现层。只接收 Core 中显式标注为 Banner 的条目，
// 不在 UI 中按活动标题猜类型，也不把没有提供卡池字段的来源补成卡池。
public partial class MainActivity
{
    private string BannerIdentity(GameInfoSnapshot snapshot, ProgressStat stat)
        => ActivityGameKey(snapshot) + "\u001f" + stat.Label + "\u001f" + (int)stat.BannerType
           + "\u001f" + stat.StartTimestamp + "\u001f" + stat.EndTimestamp;

    /// <summary>
    /// 到期的「截止时刻」与「剩余时长」是两条独立信息，各占一行，不拼成同一句。
    /// 即将开始/已结束时同样把起止或结束说明做成独立行；未知时间仍如实说明。
    /// </summary>
    private static List<string> BannerTimeLines(ProgressStat stat, BannerTiming timing, DateTimeOffset now)
    {
        var lines = new List<string>();
        var start = stat.StartTimestamp;
        var end = stat.EndTimestamp;
        var nowUnix = now.ToUnixTimeSeconds();
        switch (timing.Phase)
        {
            case BannerPhase.Open:
                if (end > 0)
                {
                    var remaining = end - nowUnix;
                    lines.Add("至 " + UserTime.Format(end, now));
                    if (remaining > 0) lines.Add("剩余 " + InfoText.Duration(remaining));
                    return lines;
                }
                lines.Add(start > 0 ? UserTime.Format(start, now) + " 起" : "结束时间待确认");
                return lines;
            case BannerPhase.Upcoming:
                if (start > 0)
                {
                    var opens = UserTime.Format(start, now);
                    lines.Add(opens + " 开放");
                    if (end > 0) lines.Add(UserTime.Format(end, now) + " 结束");
                    return lines;
                }
                lines.Add("开放时间待定");
                return lines;
            case BannerPhase.Ended:
                lines.Add("结束于 " + UserTime.Format(end, now));
                return lines;
            default:
                lines.Add("起止时间待确认");
                return lines;
        }
    }

    /// <summary>每一条时间信息放进独立 TextView 纵向排列，截止时间与倒计时永远不挤回同一行。</summary>
    private void AddBannerTimeLines(LinearLayout content, ProgressStat stat, BannerTiming timing, DateTimeOffset now, int topMarginDp)
    {
        var lines = BannerTimeLines(stat, timing, now);
        if (lines.Count == 0) return;
        // 时间是与名单分开的辅助信息：使用独立的淡色页脚，留出内边距，不再把几行字挤在立绘右侧。
        var tone = BannerTone(timing.Phase);
        var block = new LinearLayout(this) { Orientation = Orientation.Vertical };
        block.Background = UiKit.RoundRect(Palette.Alpha(tone, Palette.IsLight ? 0.085f : 0.11f), 12, Palette.Alpha(tone, 0.15f), 1);
        block.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(9));
        var outer = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(topMarginDp) };
        for (var i = 0; i < lines.Count; i++)
        {
            var row = UiKit.Text(this, lines[i], 11.5f, Palette.Text2);
            row.SetLineSpacing(0f, 1.38f);
            if (i > 0) row.SetPadding(0, UiKit.Dp(3), 0, 0);
            block.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        content.AddView(block, outer);
    }

    private Color BannerTone(BannerPhase phase) => phase switch
    {
        BannerPhase.Open => Palette.Accent,
        BannerPhase.Upcoming => Palette.Sky,
        BannerPhase.Ended => Palette.Text3,
        _ => Palette.Text2,
    };

    /// <summary>
    /// 在立绘头部下方全宽列出官方 UP 名单。每组先用小号彩色标签说明星级与类型，再单独一行排名字：
    /// 标签不与名字争抢首行宽度，长名单用舒展的行距自然换行。只读带官方星级核对的 FeaturedNameGroups；
    /// 旧缓存只有未分级 FeaturedNames 时留空等待刷新，不猜测、不制造占位。
    /// </summary>
    private void AddBannerFeaturedNames(LinearLayout content, ProgressStat stat, int topMarginDp)
    {
        var groups = (stat.FeaturedNameGroups ?? new List<FeaturedNameGroup>())
            .Where(g => g != null && g.Names != null && g.Names.Any(n => !string.IsNullOrWhiteSpace(n)))
            .ToList();
        if (groups.Count == 0) return;
        var block = new LinearLayout(this) { Orientation = Orientation.Vertical };
        block.SetPadding(0, UiKit.Dp(topMarginDp), 0, 0);
        foreach (var group in groups)
        {
            var names = group.Names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim())
                .Distinct(StringComparer.Ordinal).ToList();
            if (names.Count == 0) continue;
            var entry = new LinearLayout(this) { Orientation = Orientation.Vertical };
            if (block.ChildCount > 0) entry.SetPadding(0, UiKit.Dp(10), 0, 0);
            var label = BannerCatalog.FeaturedGroupLabel(group.Rarity, group.ItemType);
            var labelView = UiKit.Text(this, label, 10.8f, GachaKindTone(group.ItemType), bold: true);
            labelView.LetterSpacing = 0.05f;
            entry.AddView(labelView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var namesView = UiKit.Text(this, string.Join(" · ", names), 13.2f, Palette.Text);
            namesView.SetLineSpacing(0f, 1.48f);
            namesView.SetPadding(0, UiKit.Dp(3), 0, 0);
            entry.AddView(namesView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            block.AddView(entry, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        if (block.ChildCount > 0)
            content.AddView(block, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    private LinearLayout BuildBannerCard(ProgressStat stat, BannerTiming timing, DateTimeOffset now, GameInfoSnapshot? snapshot = null)
    {
        var featured = (stat.FeaturedArtworks ?? new()).Where(a => !string.IsNullOrWhiteSpace(a.IconUrl)).ToList();
        if (featured.Count > 1) return BuildMultiFeaturedBannerCard(stat, timing, now, snapshot, featured);
        var tone = BannerTone(timing.Phase);
        // 窄屏单列：上部只放立绘、类型状态和池名；名单与时间各自占满整行，避免在立绘右侧挤成窄条。
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.Background = UiKit.RoundRect(Palette.Surface2Glass, 16, Palette.Alpha(tone, 0.26f), 1);
        card.SetPadding(UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(13));

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);

        // 单图用 96dp 方框，把更多宽度留给右侧的标题；游戏图标只在无图或加载失败时兜底。
        // 官方立绘常是透明 PNG，绝不能把它常驻在底层——否则会透出来变成“图标水印”。
        var artFrame = new FrameLayout(this);
        artFrame.Background = UiKit.RoundRect(Palette.Alpha(tone, 0.15f), 14, Palette.Alpha(tone, 0.18f), 1);
        GameIconView? fallbackIcon = null;
        if (snapshot != null)
        {
            fallbackIcon = new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 64);
            artFrame.AddView(fallbackIcon, new FrameLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(64)) { Gravity = GravityFlags.Center });
        }
        var iconUrl = (stat.IconUrl ?? string.Empty).Trim();
        int? localIcon = iconUrl.Length == 0 ? LocalActivityIconRes(stat.IconKey) : null;
        var hasArtSource = iconUrl.Length > 0 || localIcon.HasValue;
        TextView? noArtNote = null;
        if (hasArtSource)
        {
            var art = new ActivityIconView(this, iconUrl, 96, localIcon) { FillBounds = true };
            // 先订阅再入树：命中内存/本地图时已经可绘制，立刻撤掉兜底图标。
            art.LoadStateChanged += loaded =>
            {
                if (fallbackIcon != null)
                    fallbackIcon.Visibility = loaded ? ViewStates.Gone : ViewStates.Visible;
                if (noArtNote != null)
                    noArtNote.Visibility = loaded ? ViewStates.Gone : ViewStates.Visible;
            };
            artFrame.AddView(art, new FrameLayout.LayoutParams(UiKit.Dp(96), UiKit.Dp(96)));
            if (art.HasBitmap && fallbackIcon != null)
                fallbackIcon.Visibility = ViewStates.Gone;
        }
        header.AddView(artFrame, new LinearLayout.LayoutParams(UiKit.Dp(96), UiKit.Dp(96)) { RightMargin = UiKit.Dp(12) });

        var heading = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heading.SetGravity(GravityFlags.CenterVertical);
        header.AddView(heading, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var meta = UiKit.Text(this, timing.TypeLabel + "  /  " + timing.StatusLabel, 10.5f, tone, bold: true);
        meta.LetterSpacing = 0.06f;
        heading.AddView(meta, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var title = UiKit.Text(this, stat.Label, 16.5f, GachaKindTone(stat.BannerType), bold: true);
        title.SetLineSpacing(0f, 1.28f);
        title.SetPadding(0, UiKit.Dp(5), 0, 0);
        heading.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(header, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        AddBannerFeaturedNames(card, stat, 12);

        AddBannerTimeLines(card, stat, timing, now, 12);
        noArtNote = UiKit.Text(this, hasArtSource ? "图片加载失败" : "暂无图片", 9.5f, Palette.Text4);
        noArtNote.SetLineSpacing(0f, 1.25f);
        noArtNote.SetPadding(0, UiKit.Dp(7), 0, 0);
        noArtNote.Visibility = hasArtSource ? ViewStates.Gone : ViewStates.Visible;
        card.AddView(noArtNote, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return card;
    }

    /// <summary>同一卡池的多个当期 UP（原神武器池通常两把五星）：等宽画框并排，各自独立加载，名称按角色冷蓝 / 武器暖金区分。</summary>
    private LinearLayout BuildMultiFeaturedBannerCard(ProgressStat stat, BannerTiming timing, DateTimeOffset now, GameInfoSnapshot? snapshot, List<BannerArtworkItem> featured)
    {
        var statusTone = BannerTone(timing.Phase);
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.Background = UiKit.RoundRect(Palette.Surface2Glass, 16, Palette.Alpha(statusTone, 0.26f), 1);
        card.SetPadding(UiKit.Dp(12), UiKit.Dp(11), UiKit.Dp(12), UiKit.Dp(12));

        var meta = UiKit.Text(this, timing.TypeLabel + "  ·  " + timing.StatusLabel, 10.5f, statusTone, bold: true);
        meta.SetLineSpacing(0f, 1.3f);
        card.AddView(meta, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var titleTone = GachaKindTone(stat.BannerType);
        var title = UiKit.Text(this, stat.Label, 16.5f, titleTone, bold: true);
        title.SetLineSpacing(0f, 1.22f);
        title.SetPadding(0, UiKit.Dp(5), 0, 0);
        card.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        AddBannerFeaturedNames(card, stat, 12);

        AddBannerTimeLines(card, stat, timing, now, 12);

        var gallery = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        gallery.SetPadding(0, UiKit.Dp(11), 0, 0);
        foreach (var item in featured)
        {
            var kind = item.BannerType != BannerPoolType.Unspecified ? item.BannerType : stat.BannerType;
            var itemTone = GachaKindTone(kind);
            if (kind == BannerPoolType.Unspecified) itemTone = Palette.Text2;
            var tile = new LinearLayout(this) { Orientation = Orientation.Vertical };
            var artFrame = new FrameLayout(this);
            artFrame.Background = UiKit.RoundRect(Palette.Alpha(itemTone, 0.12f), 14, Palette.Alpha(itemTone, 0.22f), 1);
            GameIconView? fallback = null;
            if (snapshot != null)
            {
                fallback = new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 64);
                artFrame.AddView(fallback, new FrameLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(64)) { Gravity = GravityFlags.Center });
            }
            var art = new ActivityIconView(this, item.IconUrl.Trim(), 140) { FillBounds = true };
            var tileFallback = fallback;
            art.LoadStateChanged += loaded =>
            {
                if (tileFallback != null) tileFallback.Visibility = loaded ? ViewStates.Gone : ViewStates.Visible;
            };
            artFrame.AddView(art, new FrameLayout.LayoutParams(UiKit.Dp(136), UiKit.Dp(132)));
            if (art.HasBitmap && tileFallback != null) tileFallback.Visibility = ViewStates.Gone;
            tile.AddView(artFrame, new LinearLayout.LayoutParams(UiKit.Dp(136), UiKit.Dp(132)));

            var itemKind = kind == BannerPoolType.Character ? BannerPoolType.Character : GachaIsWeaponKind(kind) ? BannerPoolType.Weapon : BannerPoolType.Unspecified;
            var nameTone = itemKind == BannerPoolType.Unspecified ? Palette.Text2 : GachaKindTone(itemKind);
            var label = UiKit.Text(this, string.IsNullOrWhiteSpace(item.Name) ? (itemKind == BannerPoolType.Character ? "UP 角色" : "UP 武器") : item.Name, 12f, nameTone, bold: true);
            label.Gravity = GravityFlags.CenterHorizontal;
            label.SetMaxLines(1);
            label.Ellipsize = TextUtils.TruncateAt.End;
            label.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
            tile.AddView(label, new LinearLayout.LayoutParams(UiKit.Dp(136), ViewGroup.LayoutParams.WrapContent));
            gallery.AddView(tile, new LinearLayout.LayoutParams(UiKit.Dp(136), ViewGroup.LayoutParams.WrapContent) { RightMargin = UiKit.Dp(8) });
        }
        var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        scroll.AddView(gallery, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return card;
    }

    /// <summary>独立「卡池」侧栏页：从总览/社区页移出，打开即可专门浏览当前与即将开放的卡池。</summary>
    private void BuildBannersPage(LinearLayout content)
    {
        var header = BuildPageHeader("卡池", "当前与即将开放", null);
        if (header != null)
        {
            content.AddView(header);
            if (_entranceAnimate) UiKit.StaggerIn(header, 0, true);
        }

        if (_profile.Accounts.Count == 0)
        {
            var empty = UiKit.GlassPanel(this);
            empty.SetPadding(UiKit.Dp(18), UiKit.Dp(24), UiKit.Dp(18), UiKit.Dp(24));
            empty.AddView(UiKit.Icon(this, Resource.Drawable.ic_banner, 40, Palette.Accent), new LinearLayout.LayoutParams(UiKit.Dp(40), UiKit.Dp(40)) { Gravity = GravityFlags.CenterHorizontal });
            var title = UiKit.Text(this, "添加账号后查看卡池", 15f, Palette.Text, bold: true);
            title.Gravity = GravityFlags.CenterHorizontal;
            title.SetPadding(0, UiKit.Dp(12), 0, 0);
            empty.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var desc = UiKit.Text(this, "登录社区账号即可同步角色与当前卡池。", 11.5f, Palette.Text2);
            desc.SetLineSpacing(0f, 1.45f);
            desc.Gravity = GravityFlags.CenterHorizontal;
            desc.SetPadding(0, UiKit.Dp(7), 0, 0);
            empty.AddView(desc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            AddWithTopMargin(content, empty, 12);
            return;
        }

        var panel = BuildBannerPanel(null, "banner_page");
        if (panel != null)
            AddWithTopMargin(content, panel, 12);
    }

    // 卡池页的「卡池」面板。过滤只应用全局「显示未开放活动」。
    private View? BuildBannerPanel(Community? community = null, string? collapseKey = null)
    {
        var scopeAccounts = _profile.Accounts
            .Where(a => !community.HasValue || a.Community == community.Value)
            .ToList();
        if (scopeAccounts.Count == 0)
            return null;

        var snapshots = SelectedInfoSnapshots(community);
        var key = collapseKey ?? (community.HasValue ? ScopePrefix(community) + "banners" : "banners");
        var panel = UiKit.GlassPanel(this);
        var now0 = DateTimeOffset.Now;
        var unixNow0 = now0.ToUnixTimeSeconds();
        var seen0 = new HashSet<string>(StringComparer.Ordinal);
        foreach (var snapshot in snapshots)
        {
            foreach (var banner in BannerCatalog.Partition(snapshot.Activities.Concat(snapshot.Events), now0).Banners)
            {
                if (ProgressVisibility.Accepts(banner, _showUnopenedActivities, unixNow0))
                    seen0.Add(BannerIdentity(snapshot, banner));
            }
        }
        var trailing = new List<View>();
        if (_infoLoading || _validating)
        {
            var spinner = new SpinnerView(this);
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14));
            trailing.Add(spinner);
        }
        else if (_infoLoadedAt.HasValue)
        {
            trailing.Add(UiKit.Text(this, _infoLoadedAt.Value.LocalDateTime.ToString("HH:mm"), 10f, Palette.Text3, mono: true));
        }
        var refresh = new AuroraButton(this, "刷新", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        refresh.Enabled = !_infoLoading && !IsBusy;
        refresh.Click += (_, _) => _ = LoadGameInfoAsync(force: true);
        trailing.Add(refresh);

        var header = BuildSectionHeader("卡池", Resource.Drawable.ic_banner, Palette.Accent,
            seen0.Count > 0 ? seen0.Count + " 项" : null, trailing.ToArray());
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.AddView(header);
        panel.AddView(body);
        RegisterSection(key, panel, header, body, quickNav: false);

        var animateEntry = _entranceAnimate;
        void RebuildBody()
        {
            body.RemoveAllViews();
            var freshness = BuildFreshnessNotice(snapshots
                .Where(s => s.HasData || s.IsStale)
                .Select(s => (s.FetchedAt, s.IsStale, s.StaleReason)).ToList());
            if (freshness != null)
                body.AddView(freshness, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(4) });
            var now = DateTimeOffset.Now;
            var unixNow = now.ToUnixTimeSeconds();
            var rows = new List<(GameInfoSnapshot Snapshot, ProgressStat Banner)>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var rawAny = false;
            var hiddenUnopened = false;
            foreach (var snapshot in snapshots)
            {
                var banners = BannerCatalog.Partition(snapshot.Activities.Concat(snapshot.Events), now).Banners;
                if (banners.Count > 0)
                    rawAny = true;
                foreach (var banner in banners)
                {
                    if (!ProgressVisibility.Accepts(banner, _showUnopenedActivities, unixNow))
                    {
                        hiddenUnopened = true;
                        continue;
                    }
                    if (seen.Add(BannerIdentity(snapshot, banner)))
                        rows.Add((snapshot, banner));
                }
            }

            if (rows.Count == 0)
            {
                var scopeSnapshots = _infoSnapshots
                    .Where(s => !community.HasValue || s.Community == community.Value)
                    .ToList();
                if (_infoLoading || _validating)
                    body.AddView(BuildInfoLoadingRow("正在加载卡池…"));
                else if (scopeSnapshots.Count > 0 && snapshots.Count == 0)
                    body.AddView(BuildInfoNoticeRow("先在「选择显示游戏」勾选要看的游戏", showRetry: false));
                else if (hiddenUnopened && !_showUnopenedActivities)
                    body.AddView(BuildInfoNoticeRow("已隐藏未开放卡池，可在设置中开启「显示未开放活动」", showRetry: false));
                else if (rawAny && !_showUnopenedActivities)
                    body.AddView(BuildInfoNoticeRow("已隐藏未开放卡池，可在设置中开启「显示未开放活动」", showRetry: false));
                else
                    body.AddView(BuildInfoNoticeRow("暂未获取到卡池信息", showRetry: false));
                AnimatorUtil.FadeIn(body, 110, 0f, 100);
                return;
            }

            // 先完成全局后置再分组：某款游戏只有预告时，也不能排到其他游戏正在开放的卡池前面。
            var orderedRows = rows
                .OrderBy(r => BannerCatalog.Describe(r.Banner, now).Phase == BannerPhase.Upcoming ? 1 : 0)
                .ToList();
            var index = 0;
            var firstGroup = true;
            var renderedGames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var group in orderedRows.GroupBy(r => ActivityGameKey(r.Snapshot)))
            {
                var first = group.First().Snapshot;
                var section = new LinearLayout(this) { Orientation = Orientation.Vertical };
                if (!firstGroup)
                {
                    var divider = new View(this);
                    divider.SetBackgroundColor(Palette.LineTint(30));
                    var dlp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(1));
                    dlp.SetMargins(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(2));
                    body.AddView(divider, dlp);
                }
                firstGroup = false;

                var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                head.SetGravity(GravityFlags.CenterVertical);
                head.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(6));
                var gameIcon = new GameIconView(this, GameCatalog.IconKeyFor(first.Game, first.GameKey), 48);
                head.AddView(gameIcon, new LinearLayout.LayoutParams(UiKit.Dp(48), UiKit.Dp(48)) { RightMargin = UiKit.Dp(11) });
                var gameKey = ActivityGameKey(first);
                var repeatedGame = !renderedGames.Add(gameKey);
                var gameTitle = UiKit.Text(this, repeatedGame ? first.Game + " · 即将开始" : first.Game, 14.5f, Palette.Text, bold: true);
                gameTitle.SetLineSpacing(0f, 1.22f);
                head.AddView(gameTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                section.AddView(head);

                foreach (var (snapshot, banner) in group)
                {
                    var timing = BannerCatalog.Describe(banner, now);
                    var card = BuildBannerCard(banner, timing, now, snapshot);
                    var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                    lp.SetMargins(UiKit.Dp(12), UiKit.Dp(2), UiKit.Dp(12), UiKit.Dp(4));
                    section.AddView(card, lp);
                    if (animateEntry)
                        AnimatorUtil.PlayEntrance(card, MotionSpec.BannerEnterPlanFor(UiKit.MotionMode, index));
                    index++;
                }
                var slp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
                slp.SetMargins(0, 0, 0, UiKit.Dp(4));
                body.AddView(section, slp);
            }
            AnimatorUtil.FadeIn(body, 110, 0f, 100);
        }

        RebuildBody();
        return panel;
    }

    private string ComputeBannerSectionSignature(Community? community)
    {
        var sb = new StringBuilder(256);
        var now = DateTimeOffset.Now;
        var hasContent = _infoSnapshots.Any(s => (!community.HasValue || s.Community == community.Value)
            && (s.Activities.Any(BannerCatalog.IsBanner) || s.Events.Any(BannerCatalog.IsBanner)));
        if (!hasContent)
            sb.Append(_infoLoading ? '1' : '0').Append(_validating ? '1' : '0').Append('|');
        sb.Append(_infoLoadedAt?.Ticks ?? 0).Append('|').Append(_showUnopenedActivities ? '1' : '0').Append('|');
        foreach (var snapshot in _infoSnapshots)
        {
            if (community.HasValue && snapshot.Community != community.Value)
                continue;
            sb.Append(snapshot.AccountId).Append(':').Append(snapshot.Uid).Append(':').Append(snapshot.RoleName).Append(':')
              .Append(snapshot.Game).Append(':').Append(snapshot.GameKey).Append(':').Append(snapshot.State).Append(':')
              .Append(snapshot.Error).Append(':').Append(IsSnapshotSelected(snapshot) ? '1' : '0').Append('|');
            var banners = BannerCatalog.Partition(snapshot.Activities.Concat(snapshot.Events), now).Banners;
            ProgressSignature.AppendStats(sb, banners);
            sb.Append(';');
        }
        return sb.ToString();
    }
}
