using System.Text;
using Android.Graphics;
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

    private static string BannerTimeLine(ProgressStat stat, BannerTiming timing, DateTimeOffset now)
    {
        var start = stat.StartTimestamp;
        var end = stat.EndTimestamp;
        var nowUnix = now.ToUnixTimeSeconds();
        switch (timing.Phase)
        {
            case BannerPhase.Open:
                if (end > 0)
                {
                    var remaining = end - nowUnix;
                    return "至 " + UserTime.Format(end, now) + (remaining > 0 ? " · 剩余 " + InfoText.Duration(remaining) : string.Empty);
                }
                return start > 0 ? UserTime.Format(start, now) + " 起" : "结束时间待确认";
            case BannerPhase.Upcoming:
                if (start > 0)
                {
                    var opens = UserTime.Format(start, now);
                    if (end <= 0) return opens + " 开放";
                    var closes = UserTime.Format(end, now);
                    var openDay = opens.LastIndexOf(' ') is var gap && gap > 0 ? opens[..gap] : string.Empty;
                    var closeDay = closes.LastIndexOf(' ') is var closeGap && closeGap > 0 ? closes[..closeGap] : string.Empty;
                    if (openDay.Length > 0 && openDay == closeDay) closes = closes[(closeGap + 1)..];
                    return opens + " 开放 · " + closes + " 结束";
                }
                return "开放时间待定";
            case BannerPhase.Ended:
                return "结束于 " + UserTime.Format(end, now);
            default:
                return "起止时间待确认";
        }
    }

    private Color BannerTone(BannerPhase phase) => phase switch
    {
        BannerPhase.Open => Palette.Accent,
        BannerPhase.Upcoming => Palette.Sky,
        BannerPhase.Ended => Palette.Text3,
        _ => Palette.Text2,
    };

    private LinearLayout BuildBannerCard(ProgressStat stat, BannerTiming timing, DateTimeOffset now)
    {
        var tone = BannerTone(timing.Phase);
        var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        card.Background = UiKit.RoundRect(Palette.Surface2, 12, Palette.LineTint(20), 1);
        var spine = new View(this);
        spine.Background = UiKit.RoundRect(tone, 1.5f);
        card.AddView(spine, new LinearLayout.LayoutParams(UiKit.Dp(3), ViewGroup.LayoutParams.MatchParent));

        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(UiKit.Dp(13), UiKit.Dp(11), UiKit.Dp(12), UiKit.Dp(11));
        card.AddView(content, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var meta = UiKit.Text(this, timing.TypeLabel + "  /  " + timing.StatusLabel, 10f, tone, bold: true);
        meta.LetterSpacing = 0.06f;
        content.AddView(meta);

        var title = UiKit.Text(this, stat.Label, 13.5f, Palette.Text, bold: true);
        title.SetMaxLines(2);
        title.Ellipsize = global::Android.Text.TextUtils.TruncateAt.End;
        var iconUrl = (stat.IconUrl ?? string.Empty).Trim();
        int? localIcon = iconUrl.Length == 0 ? LocalActivityIconRes(stat.IconKey) : null;
        if (iconUrl.Length > 0 || localIcon.HasValue)
        {
            var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            titleRow.SetPadding(0, UiKit.Dp(6), 0, 0);
            titleRow.SetGravity(GravityFlags.CenterVertical);
            var art = new ActivityIconView(this, iconUrl, 22, localIcon);
            titleRow.AddView(art, new LinearLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) { RightMargin = UiKit.Dp(8) });
            title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            titleRow.AddView(title);
            content.AddView(titleRow);
        }
        else
        {
            title.SetPadding(0, UiKit.Dp(5), 0, 0);
            content.AddView(title);
        }

        var clock = UiKit.Text(this, BannerTimeLine(stat, timing, now), 10.5f, Palette.Text2);
        clock.SetPadding(0, UiKit.Dp(5), 0, 0);
        content.AddView(clock);
        return card;
    }

    // 概览与社区共用的「卡池」面板。过滤只应用全局「显示未开放活动」；
    // 活动面板内的「即将结束 / 游戏」是活动列表的局部筛选，不会悄悄改写卡池区。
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
        RegisterSection(key, panel, header, body, quickNav: community == null);

        var animateEntry = _entranceAnimate;
        void RebuildBody()
        {
            body.RemoveAllViews();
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
                    body.AddView(BuildInfoNoticeRow("当前没有勾选任何游戏，调整上方「选择显示游戏」后可显示对应卡池", showRetry: false));
                else if (hiddenUnopened && !_showUnopenedActivities)
                    body.AddView(BuildInfoNoticeRow("已隐藏尚未开放的卡池，可在「设置 → 显示未开放活动」重新开启", showRetry: false));
                else if (rawAny && !_showUnopenedActivities)
                    body.AddView(BuildInfoNoticeRow("已隐藏尚未开放的卡池，可在「设置 → 显示未开放活动」重新开启", showRetry: false));
                else
                    body.AddView(BuildInfoNoticeRow("当前所选游戏暂未提供可展示的卡池信息", showRetry: false));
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
                var gameIcon = new GameIconView(this, GameCatalog.IconKeyFor(first.Game, first.GameKey), 40);
                head.AddView(gameIcon, new LinearLayout.LayoutParams(UiKit.Dp(40), UiKit.Dp(40)) { RightMargin = UiKit.Dp(11) });
                var gameKey = ActivityGameKey(first);
                var repeatedGame = !renderedGames.Add(gameKey);
                var gameTitle = UiKit.Text(this, repeatedGame ? first.Game + " · 即将开始" : first.Game, 14.5f, Palette.Text, bold: true);
                gameTitle.SetLineSpacing(0f, 1.22f);
                head.AddView(gameTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                section.AddView(head);

                foreach (var (snapshot, banner) in group)
                {
                    var timing = BannerCatalog.Describe(banner, now);
                    var card = BuildBannerCard(banner, timing, now);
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
