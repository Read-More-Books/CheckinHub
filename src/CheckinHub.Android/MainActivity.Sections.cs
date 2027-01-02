using System.Text;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private sealed class CollapsibleSection
    {
        public string Key = string.Empty;
        public LinearLayout Root = null!;
        public LinearLayout Body = null!;
        public FrameLayout Toggle = null!;
        public ImageView Chevron = null!;
        public bool Collapsed;
        public int Generation;
    }

    private static readonly string[] OverviewSectionOrder =
    {
        "accounts", "pulse", "resource", "activity", "battle", "results",
    };

    private readonly Dictionary<string, CollapsibleSection> _collapsibleSections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, View> _overviewSections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _activityGameFilters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _activitySoonFilters = new(StringComparer.Ordinal);
    private string? _pendingOverviewJump;

    private View? _overviewCacheRoot;
    private PageScrollView? _overviewCacheScroll;
    private PulseDeckView? _overviewCachePulse;
    private string _overviewCacheSignature = string.Empty;

    private static readonly string SectionCollapsedPrefix = "overview_section_collapsed_";

    private TextView? _lastSectionBadgeView;

    private void InvalidateOverviewCache()
    {
        _overviewCacheRoot = null;
        _overviewCacheScroll = null;
        _overviewCachePulse = null;
        _overviewCacheSignature = string.Empty;
        _overviewSections.Clear();
        ResetOverviewLive();
    }

    private bool IsSectionCollapsed(string key)
        => _prefs.GetBoolean(SectionCollapsedPrefix + key, false);

    /// <summary>冷启动聚焦每日签到：仅保留今日日签与本次签到结果，其余概览板块默认折叠；不删除用户设置里的手动折叠记录。</summary>
    private void ApplyLaunchSectionVisibility()
    {
        if (!_launchCollapseSecondarySections) return;
        var edit = _prefs.Edit()!;
        foreach (var key in OverviewSectionOrder)
            edit.PutBoolean(SectionCollapsedPrefix + key, key is not ("pulse" or "results"));
        edit.Apply();
    }

    private void SetSectionCollapsed(string key, bool collapsed)
        => _prefs.Edit()!.PutBoolean(SectionCollapsedPrefix + key, collapsed)!.Apply();

    private static string ScopePrefix(Community? community)
        => community.HasValue ? $"community_{community.Value}_" : string.Empty;

    private (string Title, int IconRes, Color Accent) OverviewSectionMeta(string key)
    {
        return key switch
        {
            "accounts" => ("账号", Resource.Drawable.ic_key, Palette.Violet),
            "pulse" => ("今日日签", Resource.Drawable.ic_calendar_check, Palette.Accent),
            "resource" => ("实时资源", Resource.Drawable.ic_circle_dashed, Palette.Sky),
            "banners" => ("卡池", Resource.Drawable.ic_banner, Palette.Accent),
            "activity" => ("日常与活动", Resource.Drawable.ic_history, Palette.Amber),
            "battle" => ("深渊与战绩", Resource.Drawable.ic_gamepad, Palette.Info),
            "results" => ("签到结果", Resource.Drawable.ic_checkin, Palette.Success),
            _ => ("区块", Resource.Drawable.ic_overview, Palette.Accent),
        };
    }

    private LinearLayout BuildSectionHeader(
        string title, int iconRes, Color accent, string? badge, params View[] trailing)
    {
        var header = Hierarchy.BuildSectionHeaderRow(this, title, badge, iconRes, accent, out var badgeView, trailing);
        _lastSectionBadgeView = badgeView;
        return header;
    }

    /// <summary>
    /// 注册可折叠区块：折叠只切换 body 的可见性并持久化，不重建整页、不触发数据刷新。
    /// </summary>
    private CollapsibleSection RegisterSection(
        string key, LinearLayout root, LinearLayout header, LinearLayout body, bool quickNav = false)
    {
        var wrap = new FrameLayout(this);
        wrap.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(34), UiKit.Dp(34));
        wrap.Clickable = true;
        wrap.Focusable = true;
        wrap.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 10), Palette.InkAlpha(18), 10);
        var chevron = new ImageView(this);
        chevron.SetImageResource(Resource.Drawable.ic_chevron_down);
        chevron.SetColorFilter(Palette.Text2, PorterDuff.Mode.SrcIn);
        wrap.AddView(chevron, new FrameLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { Gravity = GravityFlags.Center });

        var section = new CollapsibleSection
        {
            Key = key,
            Root = root,
            Body = body,
            Toggle = wrap,
            Chevron = chevron,
        };

        // 初始状态不播动画
        section.Collapsed = IsSectionCollapsed(key);
        body.Visibility = section.Collapsed ? ViewStates.Gone : ViewStates.Visible;
        body.Alpha = section.Collapsed ? 0f : 1f;
        chevron.Rotation = section.Collapsed ? -90f : 0f;
        wrap.ContentDescription = section.Collapsed ? "展开区块" : "折叠区块";

        void ToggleSection(View source)
        {
            UiKit.Haptic(source);
            var started = global::Android.OS.SystemClock.ElapsedRealtime();
            ApplySectionCollapse(section, !section.Collapsed, persist: true);
            var elapsed = global::Android.OS.SystemClock.ElapsedRealtime() - started;
            global::Android.Util.Log.Info("CheckinHubPerf",
                $"SectionToggle key={key} collapsed={section.Collapsed} elapsed={elapsed}ms");
        }
        wrap.Click += (_, _) => ToggleSection(chevron);
        // v3.15：不仅右下角小箭头，整条标题横栏（包括标题、计数和留白）都可展开/折叠；
        // 右侧刷新/跳转等独立按钮仍是子视图点击，不会被父级误触。
        header.Clickable = true;
        header.Focusable = true;
        header.Click += (_, _) => ToggleSection(header);
        header.AddView(wrap, new LinearLayout.LayoutParams(UiKit.Dp(34), UiKit.Dp(34)) { LeftMargin = UiKit.Dp(2) });
        _collapsibleSections[key] = section;
        if (quickNav)
            _overviewSections[key] = root;
        return section;
    }

    /// <summary>
    /// NV02 区块折叠/展开：展开淡入 160ms + 上移 4dp（-4dp→0）；收起 90ms 淡出后一次收起；
    /// 箭头 180ms 旋转；不做高度补间；定时器提交可见性，不依赖动画结束回调。
    /// </summary>
    private void ApplySectionCollapse(CollapsibleSection section, bool collapsed, bool persist)
    {
        section.Collapsed = collapsed;
        var body = section.Body;
        var chevron = section.Chevron;
        var wrap = section.Toggle;
        wrap.ContentDescription = collapsed ? "展开区块" : "折叠区块";
        if (persist)
            SetSectionCollapsed(section.Key, collapsed);

        var generation = ++section.Generation;
        AnimatorUtil.CancelView(body);
        AnimatorUtil.CancelView(chevron);
        var targetRotation = collapsed ? -90f : 0f;
        if (AnimatorUtil.FullMotion)
        {
            try
            {
                chevron.Animate()?.Rotation(targetRotation).SetDuration(180)
                    .SetInterpolator(AnimatorUtil.Decel1).Start();
            }
            catch
            {
                chevron.Rotation = targetRotation;
            }
        }
        else
        {
            chevron.Rotation = targetRotation;
        }

        if (!collapsed)
        {
            body.Visibility = ViewStates.Visible;
            if (!UiKit.MotionEnabled)
            {
                body.Alpha = 1f;
                body.TranslationY = 0f;
            }
            else if (UiKit.LowEndDevice)
            {
                body.Alpha = 0f;
                body.TranslationY = 0f;
                AnimatorUtil.FadeTo(body, 1f, 100, 100);
            }
            else
            {
                body.Alpha = 0f;
                body.TranslationY = -UiKit.Dpf(4);
                try
                {
                    body.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(160)
                        .SetInterpolator(AnimatorUtil.Decel1).Start();
                }
                catch
                {
                    body.Alpha = 1f;
                    body.TranslationY = 0f;
                }
            }

            return;
        }

        if (!UiKit.MotionEnabled)
        {
            body.Visibility = ViewStates.Gone;
            body.Alpha = 1f;
            body.TranslationY = 0f;
            return;
        }

        var duration = UiKit.LowEndDevice ? 100 : 90;
        try
        {
            body.Animate()?.Alpha(0f).SetDuration(duration).SetInterpolator(AnimatorUtil.Decel1).Start();
        }
        catch
        {
            body.Alpha = 0f;
        }

        body.PostDelayed(() =>
        {
            if (IsDestroyed || section.Generation != generation || !section.Collapsed)
                return;
            AnimatorUtil.CancelView(body);
            body.Visibility = ViewStates.Gone;
            body.Alpha = 1f;
            body.TranslationY = 0f;
        }, duration);
    }

    private void ExpandSection(string key)
    {
        if (!_collapsibleSections.TryGetValue(key, out var section) || !section.Collapsed)
            return;
        ApplySectionCollapse(section, false, persist: true);
    }

    private void JumpToOverviewSection(string key)
    {
        if (!_collapsibleSections.ContainsKey(key))
            return;
        ExpandSection(key);
        ScrollToOverviewSection(key);
    }

    private void ScrollToOverviewSection(string key)
    {
        _pageScroll?.Post(() =>
        {
            if (_pageScroll == null || !_collapsibleSections.TryGetValue(key, out var section))
                return;
            var top = section.Root.Top;
            _pageScroll.SmoothScrollTo(0, Math.Max(0, top - UiKit.Dp(8)));
        });
    }

    private View? BuildOverviewQuickNav()
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(9));
        var label = UiKit.Text(this, "快捷入口 · 卡池与抽卡记录各有独立页面", 10f, Palette.Text3, bold: true);
        label.SetPadding(UiKit.Dp(2), 0, 0, UiKit.Dp(6));
        panel.AddView(label);

        var scroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var first = true;
        void AddChip(string title, int iconRes, Color accent, Action onClick)
        {
            var chip = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            chip.SetGravity(GravityFlags.CenterVertical);
            chip.SetPadding(UiKit.Dp(9), UiKit.Dp(7), UiKit.Dp(11), UiKit.Dp(7));
            chip.Background = UiKit.Ripple(
                UiKit.RoundRect(Palette.Surface2, 999, Hierarchy.Border(accent), 1),
                Palette.InkAlpha(18), 999);
            chip.AddView(UiKit.Icon(this, iconRes, 19, accent));
            var text = Hierarchy.Truncate(UiKit.Text(this, title, 11.5f, Palette.Text, bold: true));
            text.SetPadding(UiKit.Dp(6), 0, 0, 0);
            chip.AddView(text);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(34));
            if (!first) lp.LeftMargin = UiKit.Dp(6);
            first = false;
            chip.Click += (_, _) =>
            {
                UiKit.Haptic(chip);
                onClick();
            };
            row.AddView(chip, lp);
        }

        // 两个独立功能不再藏在长总览里：即使不打开侧栏，也能在总览顶部一眼看到并直达。
        AddChip("卡池", Resource.Drawable.ic_banner, Palette.Accent, () => SelectPage(AppPage.Banners));
        AddChip("抽卡记录", Resource.Drawable.ic_gacha, Palette.Violet, () => SelectPage(AppPage.Gacha));
        foreach (var key in OverviewSectionOrder)
        {
            if (!_overviewSections.ContainsKey(key))
                continue;
            var (title, iconRes, accent) = OverviewSectionMeta(key);
            var target = key;
            AddChip(title, iconRes, accent, () => JumpToOverviewSection(target));
        }

        scroll.AddView(row, new HorizontalScrollView.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        panel.AddView(scroll);
        return panel;
    }

    private string ActivityFilterScope(Community? community)
        => community.HasValue ? community.Value.ToString() : "overview";

    private string GetActivityGameFilter(Community? community)
        => _activityGameFilters.TryGetValue(ActivityFilterScope(community), out var value) ? value : string.Empty;

    private bool GetActivitySoonFilter(Community? community)
        => _activitySoonFilters.TryGetValue(ActivityFilterScope(community), out var value) && value;

    private void SetActivityFilters(Community? community, bool soonOnly, string gameFilter)
    {
        var scope = ActivityFilterScope(community);
        _activitySoonFilters[scope] = soonOnly;
        _activityGameFilters[scope] = gameFilter;
    }

    private static string ActivityGameKey(GameInfoSnapshot snapshot)
        => string.IsNullOrWhiteSpace(snapshot.GameKey) ? snapshot.Game : snapshot.GameKey;

    private string ComputeOverviewSignature()
    {
        if (_infoLoading || _battleLoading || _running || _validating)
            return string.Empty;

        var sb = new StringBuilder(512);
        sb.Append(_themeMode).Append('|').Append(_motionEnabled ? '1' : '0').Append('|').Append(_roleLayout).Append('|').Append(_showUnopenedActivities ? '1' : '0').Append('|');
        sb.Append(_profile.Accounts.Count).Append('|');
        foreach (var account in _profile.Accounts)
        {
            sb.Append(account.Id).Append(':').Append(account.DisplayName).Append(':').Append(account.Community)
              .Append(':').Append(account.LastCheckinAt?.Ticks ?? 0).Append(':').Append(account.LastCheckinSummary).Append(':');
            foreach (var role in account.Roles)
                sb.Append(role.Uid).Append(',').Append(role.Name).Append(',').Append(role.Game).Append(',')
                  .Append(role.Selected ? '1' : '0').Append(',');
            var session = GetSession(account);
            sb.Append(session.Phase).Append(':').Append(session.Text).Append('|');
        }

        foreach (var id in _collapsed)
            sb.Append('c').Append(id).Append(',');
        foreach (var snapshot in _infoSnapshots)
        {
            sb.Append(snapshot.AccountId).Append(':').Append(snapshot.Uid).Append(':').Append(snapshot.State)
              .Append(':').Append(snapshot.Error).Append(':')
              .Append(snapshot.Resources.Count).Append(',').Append(snapshot.Activities.Count).Append(',')
              .Append(snapshot.Events.Count).Append(':');
            foreach (var r in snapshot.Resources)
                sb.Append(r.Label).Append('=').Append(r.Current).Append('/').Append(r.Max).Append(',');
            // Length-prefixed fields keep the cached overview unambiguous even when API text contains delimiters.
            ProgressSignature.AppendStats(sb, snapshot.Events);
            ProgressSignature.AppendStats(sb, snapshot.Activities);
        }

        foreach (var snapshot in _battleSnapshots)
            sb.Append('b').Append(snapshot.AccountId).Append(':').Append(snapshot.Uid).Append(':')
              .Append(snapshot.State).Append(':').Append(snapshot.Modes.Count).Append(',');
        foreach (var outcome in _currentOutcomes)
            sb.Append('o').Append(outcome.AccountId).Append(':').Append(outcome.Success ? '1' : '0')
              .Append(':').Append(outcome.Message).Append(',');
        foreach (var key in OverviewSectionOrder)
            sb.Append(key).Append(IsSectionCollapsed(key) ? '1' : '0');
        sb.Append('|').Append(GetActivityGameFilter(null)).Append('|').Append(GetActivitySoonFilter(null) ? '1' : '0');
        sb.Append('|').Append(_selectedAccountId).Append('|').Append(DateTime.Now.ToString("yyyyMMddHHmm"));
        return sb.ToString();
    }
}