using System.Text;
using Android.Graphics;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using Path = System.IO.Path;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private bool _recordFilterFailed;
    private View? _settingsCacheRoot;
    private PageScrollView? _settingsCacheScroll;
    private bool _settingsDirty;
    private string _settingsCacheSignature = string.Empty;

    private string ComputeSettingsSignature()
        => $"{_motionEnabled}|{_hapticsEnabled}|{_autoUpdateEnabled}|{_completionNotice}|{_roleLayout}|{_themeMode}|{_permStatusKey}|{_showUnopenedActivities}|{_panelOpacityPercent}|{_backdropSoftnessPercent}|{_hasLocalBackdrop}|{_appearanceBusy}";

    private void AttachPageRoot(View root)
    {
        if (ReferenceEquals(root.Parent, _pageHost))
            return;
        _pageHost.RemoveAllViews();
        if (root.Parent is ViewGroup parent)
            parent.RemoveView(root);
        _pageHost.AddView(root, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

    private void RenderPage(bool animate = false)
    {
        if (IsDestroyed || _pageHost == null || _profile == null || _store == null)
            return;
        var perfStart = SystemClock.ElapsedRealtime();
        _dataRenderVersion++;
        _lastRenderPageAt = System.Environment.TickCount64;
        AppDiagnostics.UpdateState(_page.ToString(), _profile.Accounts.Count, CurrentVersionName());
        var savedScroll = _filterTransition || (_page == AppPage.Gacha && _gachaScrollToTop) ? 0 : _pageScroll?.ScrollY ?? 0;

        // 总览常驻视图：结构未变时不再拆整棵视图树，只做区块级增量更新（只改变化的区块）。
        if (_page == AppPage.Overview && _ovBuilt && _overviewCacheRoot != null
            && _overviewCacheScroll != null && _overviewCachePulse != null
            && _ovStructureSignature == ComputeOverviewStructureSignature())
        {
            AttachPageRoot(_overviewCacheRoot);
            _pageScroll = _overviewCacheScroll;
            _pulseView = _overviewCachePulse;
            _entranceAnimate = false;
            // NV03 筛选切换时滚动位置归零；其余保持上次位置。
            var overviewScroll = _filterTransition
                ? 0
                : (_scrollPositions.TryGetValue(AppPage.Overview, out var overviewY) ? overviewY : 0);
            _overviewCacheScroll.Post(() =>
            {
                if (ReferenceEquals(_pageScroll, _overviewCacheScroll))
                    _overviewCacheScroll.ScrollTo(0, overviewScroll);
            });
            using (AppDiagnostics.Measure("UpdateOverview"))
                UpdateOverviewInPlace();
            AnimatePageRoot(_overviewCacheRoot, animate);
            Log.Info("CheckinHubPerf",
                $"RenderPage page=Overview reuse=1 elapsed={SystemClock.ElapsedRealtime() - perfStart}ms");
            _animateResults = false;
            UpdateStatusBar();
            UpdateDock();
            return;
        }

        // 设置页常驻视图：设置未变化时直接复用，避免校验完成/切页每次都重建 400ms+。
        if (_page == AppPage.Settings && !_settingsDirty && _settingsCacheRoot != null && _settingsCacheScroll != null
            && _settingsCacheSignature == ComputeSettingsSignature())
        {
            AttachPageRoot(_settingsCacheRoot);
            _pageScroll = _settingsCacheScroll;
            _pulseView = null;
            _entranceAnimate = false;
            var storedSettingsScroll = _scrollPositions.TryGetValue(AppPage.Settings, out var settingsPos) ? settingsPos : 0;
            _settingsCacheScroll.Post(() =>
            {
                if (ReferenceEquals(_pageScroll, _settingsCacheScroll))
                    _settingsCacheScroll.ScrollTo(0, storedSettingsScroll);
            });
            AnimatePageRoot(_settingsCacheRoot, animate);
            Log.Info("CheckinHubPerf",
                $"RenderPage page=Settings reuse=1 elapsed={SystemClock.ElapsedRealtime() - perfStart}ms");
            _animateResults = false;
            UpdateStatusBar();
            UpdateDock();
            return;
        }

        _pageHost.RemoveAllViews();
        _pageScroll = null;
        _pulseView = null;
        // AM08 区块错落已删除：页面只做一次容器淡入（NV01），不再叠加入场错落。
        _entranceAnimate = false;
        using var buildMeasure = AppDiagnostics.Measure($"BuildPage:{_page}");

        var scroll = new PageScrollView(this)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = false,
        };
        var compact = _layoutMode == ShellLayout.Compact;
        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.SetPadding(UiKit.Dp(compact ? 16 : 24), UiKit.Dp(compact ? 10 : 18), UiKit.Dp(compact ? 16 : 24), UiKit.Dp(compact ? 24 : 36));

        switch (_page)
        {
            case AppPage.Overview:
                BuildOverviewPage(content);
                break;
            case AppPage.Records:
                BuildRecordsPage(content);
                break;
            case AppPage.Banners:
                BuildBannersPage(content);
                break;
            case AppPage.Gacha:
                BuildGachaPage(content);
                break;
            case AppPage.Settings:
                BuildSettingsPage(content);
                break;
            default:
                BuildCommunityPage(content, _pageCommunity!.Value);
                break;
        }

        var contentParams = new FrameLayout.LayoutParams(
            compact ? ViewGroup.LayoutParams.MatchParent : UiKit.Dp(720),
            ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.Top | GravityFlags.CenterHorizontal,
        };
        scroll.AddView(content, contentParams);
        scroll.Scrolled += (y, oldY) =>
        {
            _scrollPositions[_page] = y;
            // 滚动时冻结极光与循环（删除滚动视差/装饰驱动）。
            _aurora.NotifyScrollActivity();
            _emptyArt?.PauseBriefly();
            _checkingPulseBar?.PauseBriefly();
            if (!_running)
                return;
            var child = scroll.GetChildAt(0);
            if (child == null)
                return;
            var max = Math.Max(0, child.MeasuredHeight - scroll.Height);
            _followResults = y >= max - UiKit.Dp(96);
        };
        _pageScroll = scroll;
        var refresher = new PullRefreshLayout(this, scroll, RefreshFromPullAsync);
        _pageHost.AddView(refresher, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        if (_page == AppPage.Overview)
        {
            _overviewCacheRoot = refresher;
            _overviewCacheScroll = scroll;
            _overviewCachePulse = _pulseView;
            _overviewCacheSignature = string.Empty;
        }
        else if (_page == AppPage.Settings)
        {
            _settingsCacheRoot = refresher;
            _settingsCacheScroll = scroll;
            _settingsDirty = false;
            _settingsCacheSignature = ComputeSettingsSignature();
        }

        AnimatePageRoot(refresher, animate);

        var targetScroll = animate
            ? (_scrollPositions.TryGetValue(_page, out var stored) ? stored : 0)
            : savedScroll;
        if (_page == AppPage.Gacha && _gachaScrollToTop)
            targetScroll = 0;
        _gachaScrollToTop = false;
        scroll.Post(() =>
        {
            if (ReferenceEquals(_pageScroll, scroll))
                scroll.ScrollTo(0, targetScroll);
        });

        if (_pulseView != null)
        {
            _pulseView.MotionEnabled = _motionEnabled;
            _pulseView.Update(ComputePulseStats(), _running, animate: true, dayStates: ComputeSevenDayStates());
        }

        Log.Info("CheckinHubPerf",
            $"RenderPage page={_page} reuse=0 elapsed={SystemClock.ElapsedRealtime() - perfStart}ms");
        _animateResults = false;
        _entranceAnimate = false;
        UpdateStatusBar();
        UpdateDock();
    }

    /// <summary>NV01 页面切换：先完成布局，再对容器做 160ms alpha + 4dp 上移；低端机 100ms alpha；关闭瞬时。</summary>
    private void AnimatePageRoot(View root, bool animate)
    {
        if (_filterTransition)
        {
            // NV03 筛选：列表 110ms 淡入（低端 100ms alpha；关闭瞬时）。
            _filterTransition = false;
            AnimatorUtil.FadeIn(root, 110, 0f, 100);
            return;
        }

        if (!animate || !_motionEnabled || UiKit.MotionMode == MotionPolicy.Off)
        {
            AnimatorUtil.CancelView(root);
            root.Alpha = 1f;
            root.TranslationY = 0f;
            return;
        }

        // NV01 / motion-v3：页面沿共享纵轴在 220ms 内落位 6dp，只动 transform/alpha；
        // Reduced/LowEnd 退为 100ms 纯淡入，Off 直接呈现；重入由 PlayEntrance 的 epoch 拦截。
        AnimatorUtil.PlayEntrance(root, MotionSpec.PageEnterPlanFor(UiKit.MotionMode));
    }

    private async Task<RefreshOutcome> PerformRefreshAsync()
    {
        if (IsBusy)
            return new RefreshOutcome(false, false, "正在执行其他任务");
        if (_profile.Accounts.Count == 0)
        {
            ShowToast("还没有账号可刷新");
            return new RefreshOutcome(true, true, "已是最新");
        }

        SetStatus("正在刷新登录状态…");
        await ValidateAllAsync();
        _infoLoadedAt = null;
        await LoadGameInfoAsync(force: true);
        if (_validationNotice is "timeout" or "offline")
            return new RefreshOutcome(false, false, "刷新失败，请检查网络后重试");
        return new RefreshOutcome(true, false, $"已刷新 · {DateTime.Now:HH:mm}");
    }

    private async Task<RefreshOutcome> RefreshFromPullAsync()
    {
        if (_page == AppPage.Gacha)
            return new RefreshOutcome(true, true, "抽卡记录仅保存在本机，请在对应游戏页读取新记录。");
        var outcome = await PerformRefreshAsync();
        UpdateRefreshErrorBar(outcome);
        return outcome;
    }

    /// <summary>RF03/RF05：刷新失败显示常驻内联错误条（带重试），成功时 140ms 淡出收起；不再用错误 Toast。</summary>
    private void UpdateRefreshErrorBar(RefreshOutcome outcome)
    {
        if (_refreshErrorBar == null || _refreshErrorLabel == null)
            return;
        if (outcome.Success)
        {
            SetNoticeStripVisible(_refreshErrorBar, false);
            return;
        }

        _refreshErrorLabel.Text = string.IsNullOrWhiteSpace(outcome.Message)
            ? "刷新登录状态失败，请检查网络后重试"
            : outcome.Message!;
        if (_refreshRetryButton != null && _refreshRetryButton.IsAttachedToWindow)
            _refreshRetryButton.SetLoading(false);
        SetNoticeStripVisible(_refreshErrorBar, true);
    }

    private void ScrollToEnd()
    {
        _pageScroll?.Post(() =>
        {
            if (_pageScroll == null)
                return;
            var child = _pageScroll.GetChildAt(0);
            if (child == null)
                return;
            var max = Math.Max(0, child.MeasuredHeight - _pageScroll.Height);
            _pageScroll.SmoothScrollTo(0, max);
        });
    }

    // ---------------- 通用组件 ----------------

    /// <summary>
    /// 青笺页头。手机不再用一条通用顶栏替所有页面报幕：每页在自己的滚动内容里拥有衬线大标题、
    /// 就绪状态、圆形辅助动作与主操作，右侧保留系统滚动条安全距离。总览的两个动作在标题右侧，
    /// 其余带多个动作的工具页把动作放到下一行并允许横向滚动，窄屏也不挤坏标题。
    /// </summary>
    private LinearLayout? BuildPageHeader(string title, string subtitle, Community? community, params View[] actions)
    {
        var compact = _layoutMode == ShellLayout.Compact;
        var header = new LinearLayout(this) { Orientation = compact ? Orientation.Vertical : Orientation.Horizontal };
        header.SetGravity(compact ? GravityFlags.NoGravity : GravityFlags.CenterVertical);
        header.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        header.SetPadding(0, 0, 0, UiKit.Dp(compact ? 8 : 12));

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        if (compact)
        {
            // 抽屉仍是次级社区页的入口；主五页用底部导航，不需要汉堡抢占标题左侧。
            var leading = BuildHeaderMenuButton();
            top.AddView(leading, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { RightMargin = UiKit.Dp(4) });
        }

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        if (community.HasValue)
        {
            var icon = new CommunityIconView(this, community.Value, compact ? 27 : 28);
            icon.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(compact ? 27 : 28), UiKit.Dp(compact ? 27 : 28)) { RightMargin = UiKit.Dp(9) };
            titleRow.AddView(icon);
        }

        var titleView = UiKit.Text(this, title, compact ? 23f : 24f, Palette.Text, bold: true);
        titleView.Typeface = UiKit.Serif(true);
        titleRow.AddView(Hierarchy.Truncate(titleView));
        if (compact && actions.Length == 0)
        {
            var sprig = new SprigView(this, 22f, 14f, Palette.Accent);
            var sprigLp = new LinearLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(14)) { LeftMargin = UiKit.Dp(5) };
            titleRow.AddView(sprig, sprigLp);
        }
        col.AddView(titleRow);

        var subRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        subRow.SetGravity(GravityFlags.CenterVertical);
        subRow.SetPadding(0, UiKit.Dp(compact ? 5 : 4), 0, 0);
        var dot = new View(this);
        dot.Background = UiKit.RoundRect(StatusColor(), 999);
        subRow.AddView(dot, new LinearLayout.LayoutParams(UiKit.Dp(6), UiKit.Dp(6)));
        var sub = UiKit.Text(this, subtitle, Hierarchy.DescriptionSize, Palette.Text2);
        sub.SetPadding(UiKit.Dp(6), 0, 0, 0);
        sub.Ellipsize = TextUtils.TruncateAt.End;
        subRow.AddView(sub, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        col.AddView(subRow);

        LinearLayout? bar = null;
        if (actions.Length > 0)
        {
            bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            bar.SetGravity(GravityFlags.CenterVertical);
            foreach (var action in actions)
            {
                if (action.LayoutParameters == null)
                    action.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(44));
                else if (action.LayoutParameters is LinearLayout.LayoutParams lp && lp.Height == ViewGroup.LayoutParams.WrapContent)
                    lp.Height = UiKit.Dp(44);
                if (action.LayoutParameters is ViewGroup.MarginLayoutParams mlp)
                    mlp.LeftMargin = UiKit.Dp(compact ? 4 : 8);
                bar.AddView(action);
            }
        }

        if (compact && bar != null && title == "签到首页")
        {
            // 总览：标题、刷新圆钮、深青主按钮在同一行，拇指区只留给五栏导航。
            top.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            top.AddView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            header.AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            return header;
        }

        if (compact)
        {
            top.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            header.AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            if (bar != null)
            {
                var scroller = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
                scroller.AddView(bar, new HorizontalScrollView.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
                header.AddView(scroller, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(8) });
            }
            return header;
        }

        top.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        header.AddView(top, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (bar != null)
            header.AddView(bar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        return header;
    }

    /// <summary>页头的抽屉入口：与纸张同色的圆形按钮，不用生硬的系统悬浮条。</summary>
    private View BuildHeaderMenuButton()
    {
        var button = new FrameLayout(this);
        button.Clickable = true;
        button.Focusable = true;
        button.ContentDescription = "打开全部功能导航";
        button.Background = UiKit.Ripple(UiKit.RoundRect(Palette.InputBg, 22, Palette.LineStrong, 1), Palette.InkAlpha(22), 22);
        var glyph = new ImageView(this);
        glyph.SetImageResource(Resource.Drawable.ic_menu);
        glyph.SetColorFilter(Palette.Text2, PorterDuff.Mode.SrcIn);
        button.AddView(glyph, new FrameLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(20)) { Gravity = GravityFlags.Center });
        button.Click += (_, _) =>
        {
            UiKit.Haptic(button);
            OpenDrawer();
        };
        return button;
    }

    private static void AddWithTopMargin(LinearLayout parent, View child, int topDp = 10)
    {
        if (child.LayoutParameters == null)
            child.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        if (child.LayoutParameters is ViewGroup.MarginLayoutParams lp)
        {
            lp.TopMargin = UiKit.Dp(topDp);
            child.LayoutParameters = lp;
        }

        parent.AddView(child);
    }

    private AuroraButton BuildHeaderButton(string text, int iconRes, ButtonKind kind, bool enabled, Action onClick)
    {
        var button = new AuroraButton(this, text, iconRes, kind);
        button.Enabled = enabled;
        button.Click += (_, _) => onClick();
        return button;
    }

    private View BuildEmptyState(int iconRes, Color iconColor, string title, string hint, int minHeightDp)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.SetGravity(GravityFlags.CenterHorizontal);
        box.SetMinimumHeight(UiKit.Dp(minHeightDp));
        box.SetPadding(UiKit.Dp(14), UiKit.Dp(22), UiKit.Dp(14), UiKit.Dp(22));

        var art = new EmptyArtView(this) { MotionEnabled = _motionEnabled };
        // EM01：空状态中间是静态日印 + 虚线环（仅完整模式可见空闲时慢转）。
        art.SetDaymark();
        _emptyArt = art;
        var artLp = new LinearLayout.LayoutParams(UiKit.Dp(72), UiKit.Dp(72))
        {
            Gravity = GravityFlags.CenterHorizontal,
        };
        box.AddView(art, artLp);

        var titleView = UiKit.Text(this, title, 13f, Palette.Text, bold: true);
        titleView.Gravity = GravityFlags.CenterHorizontal;
        titleView.SetPadding(0, UiKit.Dp(10), 0, 0);
        box.AddView(titleView);

        var hintView = UiKit.Text(this, hint, 11f, Palette.Text2);
        hintView.Gravity = GravityFlags.CenterHorizontal;
        hintView.SetLineSpacing(0, 1.5f);
        hintView.SetPadding(UiKit.Dp(10), UiKit.Dp(5), UiKit.Dp(10), 0);
        box.AddView(hintView);
        AnimatorUtil.FadeIn(box, 160, 0f, 100);
        return box;
    }

    // ---------------- 总览 ----------------

    private void BuildOverviewPage(LinearLayout content)
    {
        var now = DateTimeOffset.Now;
        var communityCount = _profile.Accounts.Select(a => a.Community).Distinct().Count();
        var subtitle = $"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)} · {communityCount} 个社区 · {_profile.Accounts.Count} 个账号";
        // 手机在标题右侧还要放刷新圆钮与主操作，第二行只用“日期 · 当前状态”保持清晰；
        // 社区与账号总数在下方账号区和桌面标题中仍有完整显示，不丢信息。
        var compactSubtitle = $"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)} · {ShortStatusText().Split('·')[0].Trim()}";
        var hasAccounts = _profile.Accounts.Count > 0;

        var compactHeader = _layoutMode == ShellLayout.Compact;
        var refreshButton = BuildHeaderButton(compactHeader ? "刷新" : "刷新登录状态", Resource.Drawable.ic_refresh, ButtonKind.Secondary,
            hasAccounts && !IsBusy, () => _ = ValidateAllAsync());
        if (compactHeader)
        {
            refreshButton.SetIconOnly(true, "刷新登录状态");
            if (_running) refreshButton.Visibility = ViewStates.Gone;
        }
        var stopButton = BuildHeaderButton("停止", Resource.Drawable.ic_stop, compactHeader ? ButtonKind.Danger : ButtonKind.Ghost, true, StopCheckin);
        if (compactHeader) stopButton.SetIconOnly(true, "停止签到");
        stopButton.Visibility = _running && !_stopping ? ViewStates.Visible : ViewStates.Gone;
        var actions = new List<View>
        {
            refreshButton,
            stopButton,
        };

        var allCompletedToday = hasAccounts && AreAllSelectedGamesCompletedToday();
        var checkinAllButton = BuildHeaderButton(allCompletedToday ? "重新签到" : "全部签到",
            Resource.Drawable.ic_checkin_all, ButtonKind.Primary, hasAccounts && !IsBusy,
            () => _ = CheckinAllAsync());
        if (_running)
            checkinAllButton.SetLoading(true, _stopping ? "停止中…" : "签到中…");
        actions.Add(checkinAllButton);

        var header = BuildPageHeader(compactHeader ? "签到首页" : "首页", compactHeader ? compactSubtitle : subtitle, null, actions.ToArray());
        if (header != null)
        {
            // 常驻复用不重建表头，这里保留引用供 SyncOverviewHeader 原位更新按钮状态。
            _ovHeaderRefresh = refreshButton;
            _ovHeaderStop = stopButton;
            _ovHeaderCheckin = checkinAllButton;
            content.AddView(header);
        }

        foreach (var key in OverviewSectionOrder)
        {
            _overviewSections.Remove(key);
            _collapsibleSections.Remove(key);
        }

        ResetOverviewLive();
        _ovContent = content;
        _animateProgressBarsOnce = false;

        var staggerViews = new List<View>();
        if (header != null)
            staggerViews.Add(header);
        var quickNavHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        content.AddView(quickNavHost);

        // v2.1 参考结构：先回答“今天签到了多少”，再看账号列表。日签 hero 卡片置顶，
        // 七日本周节奏与圆环都在同一张卡片里；账号列表及其他区块沿用统一增量外壳。
        var pulseStats = ComputePulseStats();
        var pulsePanel = UiKit.GlassPanel(this);
        var pulseBadgeText = pulseStats.Total > 0 ? $"{pulseStats.Settled}/{pulseStats.Total}" : "0/0";
        var pulseHeader = BuildSectionHeader("今日日签", Resource.Drawable.ic_calendar_check, Palette.Accent,
            pulseBadgeText);
        _ovPulseBadge = _lastSectionBadgeView;
        var pulseBody = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _pulseView = new PulseDeckView(this) { MotionEnabled = _motionEnabled };
        pulseBody.AddView(_pulseView, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, UiKit.Dp(PulseDeckView.CardHeightDp)));
        pulsePanel.AddView(pulseHeader);
        pulsePanel.AddView(pulseBody);
        RegisterSection("pulse", pulsePanel, pulseHeader, pulseBody, quickNav: true);
        AddWithTopMargin(content, pulsePanel, 4);
        _ovPulseSig = ComputePulseSectionSignature();
        RegisterOverviewHost("pulse", pulsePanel, _ovPulseSig);
        staggerViews.Add(pulsePanel);

        _lastSectionBadgeView = null;
        var accountsPanel = BuildAccountsPanel(null);
        AddWithTopMargin(content, accountsPanel, 12);
        RegisterOverviewHost("accounts", accountsPanel, ComputeAccountsSectionSignature());
        staggerViews.Add(accountsPanel);

        var displayScopeEntry = BuildDisplaySelectionEntry();
        AddWithTopMargin(content, displayScopeEntry, 12);
        _ovDisplayEntry = displayScopeEntry;
        _ovScopeSig = $"{SelectedRoleCount()}/{TotalRoleCount()}";
        staggerViews.Add(displayScopeEntry);

        _lastSectionBadgeView = null;
        var resourcePanel = BuildResourcePanel(null, "resource");
        if (resourcePanel != null)
        {
            AddWithTopMargin(content, resourcePanel, 12);
            RegisterOverviewHost("resource", resourcePanel, ComputeResourceSectionSignature(null));
            staggerViews.Add(resourcePanel);
        }

        _lastSectionBadgeView = null;
        var activityPanel = BuildActivityPanel(null, "activity");
        if (activityPanel != null)
        {
            AddWithTopMargin(content, activityPanel, 12);
            RegisterOverviewHost("activity", activityPanel, ComputeActivitySectionSignature(null));
            staggerViews.Add(activityPanel);
        }

        var reminderHint = BuildReminderHintBanner();
        if (reminderHint != null)
        {
            AddWithTopMargin(content, reminderHint, 12);
            staggerViews.Add(reminderHint);
        }

        _lastSectionBadgeView = null;
        var battlePanel = BuildBattlePanel(null, "battle");
        if (battlePanel != null)
        {
            AddWithTopMargin(content, battlePanel, 12);
            RegisterOverviewHost("battle", battlePanel, ComputeBattleSectionSignature(null));
            staggerViews.Add(battlePanel);
        }

        _lastSectionBadgeView = null;
        var resultsPanel = BuildResultsPanel(null, "results");
        AddWithTopMargin(content, resultsPanel, 12);
        RegisterOverviewHost("results", resultsPanel, ComputeResultsSectionSignature());
        staggerViews.Add(resultsPanel);

        var quickNav = BuildOverviewQuickNav();
        if (quickNav != null)
        {
            quickNavHost.AddView(quickNav);
            staggerViews.Insert(header != null ? 1 : 0, quickNav);
        }

        _ovBuilt = true;
        _ovStructureSignature = ComputeOverviewStructureSignature();

        if (_entranceAnimate)
        {
            var stagger = 0;
            foreach (var view in staggerViews)
                UiKit.StaggerIn(view, stagger++, true);
        }
    }

    // ---------------- 社区页 ----------------

    private void BuildCommunityPage(LinearLayout content, Community community)
    {
        var accounts = _profile.Accounts.Where(a => a.Community == community).ToList();
        var actions = new List<View>
        {
            BuildHeaderButton("添加账号", Resource.Drawable.ic_plus, ButtonKind.Secondary, !IsBusy,
                () => ShowAddMethodDialog(community, null)),
        };
        if (_running && !_stopping && _runScope == community.DisplayName())
            actions.Add(BuildHeaderButton("停止", Resource.Drawable.ic_stop, ButtonKind.Ghost, true, StopCheckin));

        var checkinCommunityButton = BuildHeaderButton("签到本社区", Resource.Drawable.ic_checkin, ButtonKind.Primary,
            accounts.Count > 0 && !IsBusy, () => _ = CheckinCommunityAsync(community));
        if (_running && _runScope == community.DisplayName())
            checkinCommunityButton.SetLoading(true, _stopping ? "停止中…" : "签到中…");
        actions.Add(checkinCommunityButton);

        var header = BuildPageHeader(community.DisplayName(), community.Subtitle(), community, actions.ToArray());
        if (header != null)
            content.AddView(header);

        var strip = BuildSupportGamesStrip(community);
        AddWithTopMargin(content, strip, header == null ? 0 : 10);
        var staggerIndex = 0;
        if (_entranceAnimate)
        {
            if (header != null)
                UiKit.StaggerIn(header, staggerIndex, true);
            UiKit.StaggerIn(strip, staggerIndex + (header != null ? 1 : 0), true);
        }
        staggerIndex = (header != null ? 1 : 0) + 1;
        if (community == Community.Netease)
        {
            var banner = BuildInfoBanner(
                "网易大神仅支持福利任务，请先在网易大神中绑定阴阳师角色。");
            AddWithTopMargin(content, banner, 10);
            if (_entranceAnimate)
                UiKit.StaggerIn(banner, staggerIndex++, true);
        }

        if (accounts.Count == 0)
        {
            var emptyPanel = BuildCommunityEmptyPanel(community);
            AddWithTopMargin(content, emptyPanel, 12);
            if (_entranceAnimate)
                UiKit.StaggerIn(emptyPanel, staggerIndex, true);
            return;
        }

        // 社区页与总览共用同一套区块组件与数据，只传入社区范围；各区块可独立折叠。
        var scope = ScopePrefix(community);
        var sectionIndex = staggerIndex;
        var accountsPanel = BuildAccountsPanel(community);
        AddWithTopMargin(content, accountsPanel, 12);
        if (_entranceAnimate)
            UiKit.StaggerIn(accountsPanel, sectionIndex++, true);

        var resourcePanel = BuildResourcePanel(community, scope + "resource");
        if (resourcePanel != null)
        {
            AddWithTopMargin(content, resourcePanel, 12);
            if (_entranceAnimate)
                UiKit.StaggerIn(resourcePanel, sectionIndex++, true);
        }

        var activityPanel = BuildActivityPanel(community, scope + "activity");
        if (activityPanel != null)
        {
            AddWithTopMargin(content, activityPanel, 12);
            if (_entranceAnimate)
                UiKit.StaggerIn(activityPanel, sectionIndex++, true);
        }

        var battlePanel = BuildBattlePanel(community, scope + "battle");
        if (battlePanel != null)
        {
            AddWithTopMargin(content, battlePanel, 12);
            if (_entranceAnimate)
                UiKit.StaggerIn(battlePanel, sectionIndex++, true);
        }

        var resultsPanel = BuildResultsPanel(community, scope + "results");
        AddWithTopMargin(content, resultsPanel, 12);
        if (_entranceAnimate)
            UiKit.StaggerIn(resultsPanel, sectionIndex, true);
    }

    private View BuildSupportGamesStrip(Community community)
    {
        var wrap = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var label = UiKit.Text(this, "支持游戏", 10f, Palette.Text3, bold: true);
        label.LetterSpacing = 0.07f;
        label.SetPadding(0, 0, 0, UiKit.Dp(6));
        wrap.AddView(label);

        var flow = new FlowLayout(this);
        foreach (var game in GameCatalog.SupportedGames(community))
        {
            var pill = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            pill.SetGravity(GravityFlags.CenterVertical);
            pill.SetPadding(UiKit.Dp(6), 0, UiKit.Dp(11), 0);
            pill.Background = UiKit.RoundRect(Palette.Surface, 999, Palette.Line, 1);
            pill.AddView(new GameIconView(this, game.IconKey, 24), new LinearLayout.LayoutParams(UiKit.Dp(24), UiKit.Dp(24)));
            var name = UiKit.Text(this, game.Name, 11.5f, Palette.Text2);
            name.SetPadding(UiKit.Dp(6), 0, 0, 0);
            pill.AddView(name);
            var lp = new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36));
            lp.RightMargin = UiKit.Dp(6);
            lp.BottomMargin = UiKit.Dp(6);
            pill.LayoutParameters = lp;
            flow.AddView(pill);
        }

        wrap.AddView(flow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return wrap;
    }

    private View BuildInfoBanner(string text)
    {
        var banner = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        banner.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(9));
        banner.Background = UiKit.Gradient(Palette.Alpha(Palette.Info, 33/255f), Palette.Alpha(Palette.Info, 10/255f), 10,
            Palette.Alpha(Palette.Info, 51/255f), 1);
        var icon = UiKit.Icon(this, Resource.Drawable.ic_info_circle, 15, Palette.Info);
        var lpIcon = new LinearLayout.LayoutParams(UiKit.Dp(15), UiKit.Dp(15)) { TopMargin = UiKit.Dp(2), RightMargin = UiKit.Dp(8) };
        banner.AddView(icon, lpIcon);
        var textView = UiKit.Text(this, text, 11f, Palette.Text);
        textView.SetLineSpacing(0, 1.45f);
        banner.AddView(textView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return banner;
    }

    private View BuildCommunityEmptyPanel(Community community)
    {
        var panel = UiKit.GlassPanel(this);
        panel.SetGravity(GravityFlags.CenterHorizontal);
        panel.SetPadding(UiKit.Dp(16), UiKit.Dp(24), UiKit.Dp(16), UiKit.Dp(24));

        var art = new EmptyArtView(this) { MotionEnabled = _motionEnabled };
        art.SetDaymark();
        _emptyArt = art;
        panel.AddView(art, new LinearLayout.LayoutParams(UiKit.Dp(72), UiKit.Dp(72)) { Gravity = GravityFlags.CenterHorizontal });

        var title = UiKit.Text(this, $"还没有{community.DisplayName()}账号", 14f, Palette.Text, bold: true);
        title.Gravity = GravityFlags.CenterHorizontal;
        title.SetPadding(0, UiKit.Dp(12), 0, 0);
        panel.AddView(title);

        string desc;
        (string Label, int Icon, ButtonKind Kind, Action OnClick)[] methods;
        switch (community)
        {
            case Community.MiHoYo:
                desc = "手机号登录，也支持 Token 或扫码。";
                methods = new[]
                {
                    ("手机号登录", Resource.Drawable.ic_phone, ButtonKind.Primary, (Action)(() => ShowPhoneLoginDialog(community, null))),
                    ("导入 Token", Resource.Drawable.ic_key, ButtonKind.Secondary, (Action)(() => ShowManualImportDialog(community, null))),
                    ("扫码登录", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, (Action)(() => ShowQrLoginDialog(community, null))),
                };
                break;
            case Community.Kuro:
                desc = "手机号验证码登录。";
                methods = new[]
                {
                    ("手机号登录", Resource.Drawable.ic_phone, ButtonKind.Primary, (Action)(() => ShowPhoneLoginDialog(community, null))),
                    ("手动导入凭据", Resource.Drawable.ic_key, ButtonKind.Secondary, (Action)(() => ShowManualImportDialog(community, null))),
                };
                break;
            case Community.Skland:
                desc = "手机号验证码登录。";
                methods = new[]
                {
                    ("手机号登录", Resource.Drawable.ic_phone, ButtonKind.Primary, (Action)(() => ShowPhoneLoginDialog(community, null))),
                    ("手动导入凭据", Resource.Drawable.ic_key, ButtonKind.Secondary, (Action)(() => ShowManualImportDialog(community, null))),
                    ("扫码登录", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, (Action)(() => ShowQrLoginDialog(community, null))),
                };
                break;
            default:
                desc = "手机号或邮箱登录，也支持导入凭据或扫码。";
                methods = new[]
                {
                    ("手机号 / 邮箱登录", Resource.Drawable.ic_phone, ButtonKind.Primary, (Action)(() => ShowPhoneLoginDialog(community, null))),
                    ("手动导入凭据", Resource.Drawable.ic_key, ButtonKind.Secondary, (Action)(() => ShowManualImportDialog(community, null))),
                    ("扫码登录", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, (Action)(() => ShowQrLoginDialog(community, null))),
                };
                break;
        }

        var descView = UiKit.Text(this, desc, 11.5f, Palette.Text2);
        descView.Gravity = GravityFlags.CenterHorizontal;
        descView.SetLineSpacing(0, 1.55f);
        descView.SetPadding(UiKit.Dp(6), UiKit.Dp(6), UiKit.Dp(6), UiKit.Dp(14));
        panel.AddView(descView);

        var actions = new FlowLayout(this);
        foreach (var method in methods)
        {
            var target = community;
            var action = method.OnClick;
            var button = new AuroraButton(this, method.Label, method.Icon, method.Kind);
            button.Click += (_, _) => action();
            var lp = new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(44));
            lp.RightMargin = UiKit.Dp(8);
            lp.BottomMargin = UiKit.Dp(6);
            button.LayoutParameters = lp;
            actions.AddView(button);
        }

        panel.AddView(actions, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.CenterHorizontal,
        });
        AnimatorUtil.FadeIn(panel, 160, 0f, 100);
        return panel;
    }

    // ---------------- 签到记录 ----------------

    private void BuildRecordsPage(LinearLayout content)
    {
        var actions = new List<View>
        {
            BuildFilterChipSmall("全部", !_recordFilterFailed, () =>
            {
                _recordFilterFailed = false;
                _filterTransition = true;
                RenderPage();
            }),
            BuildFilterChipSmall("只看未完成", _recordFilterFailed, () =>
            {
                _recordFilterFailed = true;
                _filterTransition = true;
                RenderPage();
            }),
            BuildHeaderButton("导出", Resource.Drawable.ic_copy, ButtonKind.Secondary, true, ExportHistory),
        };
        var header = BuildPageHeader("签到记录", "最近 90 天 · 保存在本机", null, actions.ToArray());
        if (header != null)
        {
            content.AddView(header);
            if (_entranceAnimate)
                UiKit.StaggerIn(header, 0, true);
        }
        else
        {
            var toolbar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            toolbar.SetGravity(GravityFlags.CenterVertical);
            toolbar.SetPadding(0, 0, 0, UiKit.Dp(8));
            toolbar.AddView(BuildFilterChipSmall("全部", !_recordFilterFailed, () =>
            {
                _recordFilterFailed = false;
                _filterTransition = true;
                RenderPage();
            }));
            var failedChip = BuildFilterChipSmall("只看未完成", _recordFilterFailed, () =>
            {
                _recordFilterFailed = true;
                _filterTransition = true;
                RenderPage();
            });
            var failedLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(30)) { LeftMargin = UiKit.Dp(6) };
            toolbar.AddView(failedChip, failedLp);
            var toolbarSpacer = new View(this);
            toolbar.AddView(toolbarSpacer, new LinearLayout.LayoutParams(0, 1, 1f));
            var compactExport = new AuroraButton(this, "导出", Resource.Drawable.ic_copy, ButtonKind.Secondary, small: true);
            compactExport.Click += (_, _) => ExportHistory();
            toolbar.AddView(compactExport, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36)));
            content.AddView(toolbar);
        }

        var runs = _history.Runs
            .Where(r => !_recordFilterFailed || r.Outcomes.Any(o => !o.Success))
            .Take(40)
            .ToList();
        if (runs.Count == 0)
        {
            var empty = UiKit.GlassPanel(this);
            empty.AddView(BuildEmptyState(Resource.Drawable.ic_history, Palette.Text4,
                _recordFilterFailed ? "没有未完成记录" : "还没有签到记录",
                _recordFilterFailed ? "最近 90 天没有未完成项。" : "完成一次签到后，结果会显示在这里。", 180));
            AddWithTopMargin(content, empty, 12);
            return;
        }

        foreach (var day in runs.GroupBy(r => r.StartedAt.LocalDateTime.Date))
        {
            var dayHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            dayHead.SetGravity(GravityFlags.CenterVertical);
            dayHead.SetPadding(0, UiKit.Dp(12), 0, 0);
            dayHead.AddView(UiKit.Text(this, $"{day.Key.Month}月{day.Key.Day}日 {WeekName(day.Key.DayOfWeek)}", 12.5f, Palette.Text, bold: true));
            var daySpacer = new View(this);
            dayHead.AddView(daySpacer, new LinearLayout.LayoutParams(0, 1, 1f));
            dayHead.AddView(UiKit.Text(this, $"{day.Count()} 次运行", 10.5f, Palette.Text3, mono: true));
            content.AddView(dayHead);

            foreach (var run in day)
            {
                var card = UiKit.GlassPanel(this);
                var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                head.SetGravity(GravityFlags.CenterVertical);
                head.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(8));
                var dot = new View(this);
                dot.Background = UiKit.RoundRect(Palette.Accent, 999);
                head.AddView(dot, new LinearLayout.LayoutParams(UiKit.Dp(7), UiKit.Dp(7)));
                var time = UiKit.Text(this, run.StartedAt.LocalDateTime.ToString("HH:mm"), 11f, Palette.Text, bold: true, mono: true);
                time.SetPadding(UiKit.Dp(7), 0, 0, 0);
                head.AddView(time);
                var scope = UiKit.Text(this, run.Scope, 11f, Palette.Text2);
                scope.SetPadding(UiKit.Dp(8), 0, 0, 0);
                head.AddView(scope);
                var sp = new View(this);
                head.AddView(sp, new LinearLayout.LayoutParams(0, 1, 1f));
                var unfinishedRows = run.Outcomes.Where(o => !o.Success).ToList();
                if (unfinishedRows.Count > 0)
                {
                    var allPendingVerification = unfinishedRows.All(o => o.RequiresVerification);
                    var badge = BuildBadge(allPendingVerification ? $"{unfinishedRows.Count} 项待验证" : $"{unfinishedRows.Count} 项未完成",
                        false, allPendingVerification ? Palette.Warning : Palette.Danger);
                    head.AddView(badge);
                }

                card.AddView(head);
                var summary = UiKit.Text(this, (run.Stopped ? "已停止 · " : string.Empty) + run.Summary, 10.5f, Palette.Text3);
                summary.SetPadding(UiKit.Dp(12), 0, UiKit.Dp(12), UiKit.Dp(8));
                card.AddView(summary);
                card.AddView(UiKit.Divider(this));

                if (run.Outcomes.Count == 0)
                {
                    var none = UiKit.Text(this, "本次运行没有产生结果", 11f, Palette.Text3);
                    none.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(10));
                    card.AddView(none);
                }
                else
                {
                    foreach (var outcome in run.Outcomes)
                        card.AddView(BuildOutcomeRow(outcome, run.Community));
                }

                AddWithTopMargin(content, card, 8);
            }
        }
    }

    private View BuildFilterChipSmall(string label, bool active, Action onClick)
    {
        var chip = UiKit.Text(this, label, 10.5f, active ? Palette.Accent : Palette.Text3, bold: active);
        chip.SetPadding(UiKit.Dp(10), UiKit.Dp(5), UiKit.Dp(10), UiKit.Dp(5));
        chip.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(30));
        var bg = active
            ? UiKit.RoundRect(Palette.AccentSoft, 999, Palette.Alpha(Palette.Accent, 0.25f), 1)
            : UiKit.RoundRect(Palette.ButtonSecondaryBg, 999, Palette.BorderStrong, 1);
        chip.Background = UiKit.Ripple(bg, Palette.InkAlpha(20), 999);
        if (active)
            AnimatorUtil.FadeDrawableIn(chip.Background, 140, 100);
        chip.Clickable = true;
        chip.Click += (_, _) => onClick();
        return chip;
    }

    private void ExportHistory()
    {
        var builder = new StringBuilder();
        builder.AppendLine("时间,账号,社区,步骤,游戏,角色,结果,说明,奖励信息,进度");
        var hasRows = false;
        foreach (var run in _history.Runs)
        {
            foreach (var o in run.Outcomes)
            {
                hasRows = true;
                var result = !o.Success ? (o.RequiresVerification ? "未完成（待安全验证）" : "未完成") : o.AlreadySigned ? "已完成（已签到）" : "已完成（本次成功）";
                // 导出保留成功项的真实今日奖励；未完成/待验证项不把残留奖励写成获得物。
                var rewardCell = o.Success && !string.IsNullOrWhiteSpace(o.Rewards) ? o.Rewards : string.Empty;
                builder.AppendLine(string.Join(",",
                    Csv(o.Time.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss")),
                    Csv(o.AccountName),
                    Csv(o.Community.DisplayName()),
                    Csv(o.Step),
                    Csv(o.Game),
                    Csv(o.Role),
                    Csv(result),
                    Csv(o.Message),
                    Csv(rewardCell),
                    Csv(o.Progress)));
            }
        }

        if (!hasRows)
        {
            ShowToast("还没有可导出的签到记录");
            return;
        }

        try
        {
            var path = Path.Combine(_dataDirectory, "history-export.csv");
            File.WriteAllText(path, builder.ToString(), System.Text.Encoding.UTF8);
        }
        catch
        {
            // 导出失败时仍复制到剪贴板
        }

        CopyToClipboard("CheckinHub 签到记录", builder.ToString());
        ShowToast("已导出签到记录 CSV（已复制到剪贴板）");
    }

    private void CopyDiagnosticsLog()
    {
        ShowToast("正在整理诊断日志…");
        _ = Task.Run(() =>
        {
            string text;
            var summary = "";
            try
            {
                var report = AppDiagnostics.BuildExportReport();
                text = report.Text;
                summary = $"（{report.ByteCount:N0} 字节 · {report.CrashGroupCount} 组异常）";
            }
            catch (Exception ex)
            {
                text = "诊断日志生成失败：" + ex.Message;
            }

            RunOnUiThread(() =>
            {
                if (IsDestroyed)
                    return;
                CopyToClipboard("CheckinHub 诊断日志", text);
                ShowToast($"已复制精简诊断日志{summary}");
            });
        });
    }

    private void ExportDiagnosticsLog()
    {
        ShowToast("正在导出诊断日志…");
        _ = Task.Run(() =>
        {
            string? path = null;
            var summary = "";
            try
            {
                var report = AppDiagnostics.BuildExportReport();
                path = AppDiagnostics.WriteExportFile(report.Text);
                summary = $"（{report.ByteCount:N0} 字节 · {report.CrashGroupCount} 组异常）";
            }
            catch (Exception ex)
            {
                AppDiagnostics.Log("[diag] export failed: " + ex.Message);
            }

            RunOnUiThread(() =>
            {
                if (IsDestroyed)
                    return;
                if (string.IsNullOrEmpty(path))
                {
                    ShowToast("导出失败，请改用「复制日志」");
                    return;
                }
                ShareDiagnosticsFile(path!, summary);
            });
        });
    }

    private void ShareDiagnosticsFile(string path, string summary)
    {
        try
        {
            var name = Path.GetFileName(path);
            var uri = ApkFileProvider.DiagnosticsUriFor(name);
            var intent = new global::Android.Content.Intent(global::Android.Content.Intent.ActionSend);
            intent.SetType("text/plain");
            intent.PutExtra(global::Android.Content.Intent.ExtraStream, uri);
            intent.PutExtra(global::Android.Content.Intent.ExtraSubject, "CheckinHub 诊断日志");
            intent.ClipData = global::Android.Content.ClipData.NewRawUri("CheckinHub 诊断日志", uri);
            intent.AddFlags(global::Android.Content.ActivityFlags.GrantReadUriPermission);
            StartActivity(global::Android.Content.Intent.CreateChooser(intent, "发送诊断日志"));
            ShowToast($"已生成精简诊断日志{summary}，可选择应用发送");
        }
        catch (Exception ex)
        {
            ShowMessageDialog("诊断日志已导出",
                $"文件：{path}\n\n已精简为 {summary}。原始日志保留在应用日志目录。\n可复制到剪贴板后发送给开发者。\n（分享面板打开失败：{ex.Message}）");
        }
    }

    private static string Csv(string value)
    {
        if (value.Contains(',') || value.Contains('"') || value.Contains('\n'))
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        return value;
    }

    // ---------------- 设置 ----------------

    private void BuildSettingsPage(LinearLayout content)
    {
        var versionName = CurrentVersionName();
        var header = BuildPageHeader("设置", "签到、提醒、外观、更新与安全", null);
        var settingsNavIndex = header != null ? 1 : 0;
        if (header != null)
        {
            content.AddView(header);
            if (_entranceAnimate)
                UiKit.StaggerIn(header, 0, true);
        }

        // 签到
        var signGroup = BuildSettingsGroup("签到");
        var autoSwitch = new ToggleSwitch(this);
        autoSwitch.SetMotion(_motionEnabled);
        autoSwitch.SetOn(_profile.Settings.AutoCheckinOnStartup);
        autoSwitch.Toggled += (_, _) =>
        {
            _profile.Settings.AutoCheckinOnStartup = autoSwitch.IsOn;
            _store.Save(_profile);
            SetStatus($"启动时自动签到已{(_profile.Settings.AutoCheckinOnStartup ? "开启" : "关闭")}");
            UpdateStatusBar();
        };
        AddSettingRow(signGroup, "启动时自动签到", "每次打开应用时自动签到已选角色。", autoSwitch);
        AddSettingRow(signGroup, "启动时校验登录状态", "打开应用时刷新登录状态。", BuildBadge("始终开启", true));
        var noticeSwitch = new ToggleSwitch(this);
        noticeSwitch.SetMotion(_motionEnabled);
        noticeSwitch.SetOn(_completionNotice);
        noticeSwitch.Toggled += (_, _) =>
        {
            _completionNotice = noticeSwitch.IsOn;
            PersistPrefs();
            SetStatus($"签到完成提示已{(_completionNotice ? "开启" : "关闭")}");
            UpdateStatusBar();
        };
        AddSettingRow(signGroup, "签到完成后提示", "全部完成时显示完成提示。", noticeSwitch);
        var unopenedSwitch = new ToggleSwitch(this);
        unopenedSwitch.SetMotion(_motionEnabled);
        unopenedSwitch.SetOn(_showUnopenedActivities);
        unopenedSwitch.Toggled += (_, _) =>
        {
            _showUnopenedActivities = unopenedSwitch.IsOn;
            PersistPrefs();
            _settingsDirty = true;
            SetStatus($"未开放活动已{(_showUnopenedActivities ? "显示" : "隐藏")}");
            UpdateStatusBar();
            RenderPage();
        };
        AddSettingRow(signGroup, "显示未开放活动", "在概览、社区与即将结束列表中显示尚未开始的活动。", unopenedSwitch);
        var launchFocusSwitch = new ToggleSwitch(this);
        launchFocusSwitch.SetMotion(_motionEnabled);
        launchFocusSwitch.SetOn(_launchCollapseSecondarySections);
        launchFocusSwitch.Toggled += (_, _) =>
        {
            _launchCollapseSecondarySections = launchFocusSwitch.IsOn;
            PersistPrefs();
            SetStatus(_launchCollapseSecondarySections ? "启动时已设为仅展开今日日签与签到结果" : "启动时保留各板块上次折叠状态");
            UpdateStatusBar();
        };
        AddSettingRow(signGroup, "启动时聚焦签到", "开启后每次打开仅展开今日日签与本次签到结果，其他板块折叠；可在首页手动展开，关闭后沿用各板块上次状态。", launchFocusSwitch);
        AddWithTopMargin(content, signGroup, 12);

        // 刷新与提醒
        var refreshGroup = BuildRefreshSettingsGroup();
        AddWithTopMargin(content, refreshGroup, 12);
        var reminderGroup = BuildReminderSettingsGroup();
        AddWithTopMargin(content, reminderGroup, 12);

        // 外观与动效
        var lookGroup = BuildSettingsGroup("外观与动效");
        var motionSwitch = new ToggleSwitch(this);
        motionSwitch.SetMotion(_motionEnabled);
        motionSwitch.SetOn(_motionEnabled);
        motionSwitch.Toggled += (_, _) =>
        {
            _motionEnabled = motionSwitch.IsOn;
            ApplyMotionSetting();
            SetStatus($"界面动效已{(_motionEnabled ? "开启" : "关闭")}");
            _settingsDirty = true;
            RenderPage();
        };
        AddSettingRow(lookGroup, "界面动效", "开启入场、按压与过渡动画；关闭后即时切换。", motionSwitch);
        var hapticSwitch = new ToggleSwitch(this);
        hapticSwitch.SetMotion(_motionEnabled);
        hapticSwitch.SetOn(_hapticsEnabled);
        hapticSwitch.Toggled += (_, _) =>
        {
            _hapticsEnabled = hapticSwitch.IsOn;
            ApplyMotionSetting();
            if (_hapticsEnabled)
                UiKit.Haptic(hapticSwitch);
            SetStatus($"触感反馈已{(_hapticsEnabled ? "开启" : "关闭")}");
            UpdateStatusBar();
        };
        AddSettingRow(lookGroup, "触感反馈", "操作时提供轻微震动。", hapticSwitch);

        var themeRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
        themeRow.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        themeRow.AddView(UiKit.Text(this, "主题", 14f, Palette.Text, bold: true));
        var themeDesc = UiKit.Text(this, "默认浅色「晨光纸」，可切换深色「极光墨」或跟随系统。", 12f, Palette.Text3);
        themeDesc.SetLineSpacing(0, 1.45f);
        themeDesc.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(10));
        themeRow.AddView(themeDesc);
        themeRow.AddView(BuildThemeSelector());
        lookGroup.AddView(themeRow);
        lookGroup.AddView(UiKit.Divider(this));
        lookGroup.AddView(BuildBackgroundBoardSettings());
        lookGroup.AddView(UiKit.Divider(this));

        var roleLayoutRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
        roleLayoutRow.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        roleLayoutRow.AddView(UiKit.Text(this, "角色信息排版", 14f, Palette.Text, bold: true));
        var roleDesc = UiKit.Text(this, "角色信息显示为三行或两行。", 12f, Palette.Text3);
        roleDesc.SetLineSpacing(0, 1.45f);
        roleDesc.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(10));
        roleLayoutRow.AddView(roleDesc);
        roleLayoutRow.AddView(BuildRoleLayoutSelector());
        lookGroup.AddView(roleLayoutRow);
        lookGroup.AddView(UiKit.Divider(this));
        AddWithTopMargin(content, lookGroup, 12);
        if (_entranceAnimate)
        {
            UiKit.StaggerIn(signGroup, 1, true);
            UiKit.StaggerIn(refreshGroup, 2, true);
            UiKit.StaggerIn(reminderGroup, 3, true);
            UiKit.StaggerIn(lookGroup, 4, true);
        }

        // 更新
        var updateGroup = BuildSettingsGroup("更新");
        var updateSwitch = new ToggleSwitch(this);
        updateSwitch.SetMotion(_motionEnabled);
        updateSwitch.SetOn(_autoUpdateEnabled);
        updateSwitch.Toggled += (_, _) =>
        {
            _autoUpdateEnabled = updateSwitch.IsOn;
            PersistPrefs();
            SetStatus($"自动检查更新已{(_autoUpdateEnabled ? "开启" : "关闭")}");
            UpdateStatusBar();
            // 显式开启就是一次用户授权：立即检查一次，不等下一次冷启动；之后仍按 12 小时/失败退避节流。
            if (_autoUpdateEnabled)
                _ = CheckForUpdatesAsync(manual: false);
        };
        AddSettingRow(updateGroup, "自动检查更新", "启动或回到前台时检查；开启后立即检查一次。", updateSwitch);
        var wifiSwitch = new ToggleSwitch(this);
        wifiSwitch.SetMotion(_motionEnabled);
        wifiSwitch.SetOn(ReminderPrefs.UpdateWifiOnly(this));
        wifiSwitch.Toggled += (_, _) =>
        {
            ReminderPrefs.SaveBool(this, ReminderPrefs.KeyUpdateWifiOnly, wifiSwitch.IsOn);
            SetStatus($"仅 Wi-Fi 下载更新已{(wifiSwitch.IsOn ? "开启" : "关闭")}");
        };
        AddSettingRow(updateGroup, "仅 Wi-Fi 下载", "移动网络下先确认；可去连 Wi-Fi，或仅本次用流量。", wifiSwitch);
        var checkButton = new AuroraButton(this, "检查更新", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true);
        _manualUpdateButton = checkButton;
        checkButton.Click += (_, _) => _ = CheckForUpdatesAsync(manual: true);
        if (_checkingUpdate)
            checkButton.SetLoading(true, "正在检查更新…");
        AddSettingRow(updateGroup, "检查更新", $"当前版本 v{versionName}", checkButton);
        // 每次手动核对的结果都留在按钮下方；特别是“目前已是最新版”不只依赖可能被忽略的瞬时弹窗。
        _manualUpdateFeedback = UiKit.Text(this, _manualUpdateNotice, 11.5f, _manualUpdateNoticeColor, bold: true);
        _manualUpdateFeedback.SetLineSpacing(0f, 1.35f);
        _manualUpdateFeedback.SetPadding(UiKit.Dp(59), 0, UiKit.Dp(14), UiKit.Dp(12));
        _manualUpdateFeedback.Visibility = string.IsNullOrWhiteSpace(_manualUpdateNotice)
            ? ViewStates.Gone
            : ViewStates.Visible;
        updateGroup.AddView(_manualUpdateFeedback, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        AddWithTopMargin(content, updateGroup, 12);

        // 数据与安全
        var dataGroup = BuildSettingsGroup("数据与安全");
        var pathRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
        pathRow.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        pathRow.AddView(UiKit.Text(this, "数据目录", 14f, Palette.Text, bold: true));
        var pathDesc = UiKit.Text(this, "账号、设置与记录仅保存在本机。", 12f, Palette.Text3);
        pathDesc.SetLineSpacing(0, 1.45f);
        pathDesc.SetPadding(0, UiKit.Dp(3), 0, 0);
        pathRow.AddView(pathDesc);
        var pathLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        pathLine.SetGravity(GravityFlags.CenterVertical);
        pathLine.SetPadding(0, UiKit.Dp(8), 0, 0);
        var pathText = UiKit.Text(this, _dataDirectory, 10f, Palette.Text2, mono: true);
        pathText.Ellipsize = TextUtils.TruncateAt.Middle;
        pathText.SetPadding(UiKit.Dp(8), UiKit.Dp(6), UiKit.Dp(8), UiKit.Dp(6));
        pathText.Background = UiKit.RoundRect(Palette.InputBg, 7, Palette.Line, 1);
        pathLine.AddView(pathText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var copyPath = new AuroraButton(this, "复制", Resource.Drawable.ic_copy, ButtonKind.Secondary, true);
        copyPath.Click += (_, _) =>
        {
            CopyToClipboard("数据目录", _dataDirectory);
            ShowToast("已复制数据目录");
        };
        var copyLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(30)) { LeftMargin = UiKit.Dp(8) };
        pathLine.AddView(copyPath, copyLp);
        pathRow.AddView(pathLine);
        dataGroup.AddView(pathRow);
        dataGroup.AddView(UiKit.Divider(this));

        var diagRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
        diagRow.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        diagRow.AddView(UiKit.Text(this, "诊断日志", 14f, Palette.Text, bold: true));
        var diagDesc = UiKit.Text(this,
            "记录崩溃、卡顿和关键操作耗时，仅保存在本机。复制/导出的日志会附上已开启的结构化读取诊断（脱敏）。",
            12f, Palette.Text3);
        diagDesc.SetLineSpacing(0, 1.45f);
        diagDesc.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(8));
        diagRow.AddView(diagDesc);
        var diagButtons = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var copyDiag = new AuroraButton(this, "复制日志", Resource.Drawable.ic_copy, ButtonKind.Secondary, true);
        copyDiag.Click += (_, _) => CopyDiagnosticsLog();
        diagButtons.AddView(copyDiag);
        var exportDiag = new AuroraButton(this, "导出文件", Resource.Drawable.ic_arrow_right, ButtonKind.Secondary, true);
        exportDiag.Click += (_, _) => ExportDiagnosticsLog();
        var exportLp = exportDiag.LayoutParameters as LinearLayout.LayoutParams
                       ?? new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36));
        exportLp.LeftMargin = UiKit.Dp(8);
        exportDiag.LayoutParameters = exportLp;
        diagButtons.AddView(exportDiag);
        diagRow.AddView(diagButtons);
        dataGroup.AddView(diagRow);
        dataGroup.AddView(UiKit.Divider(this));

        // 结构化读取诊断（默认关闭）：只记脱敏元数据，不含令牌、Cookie、手机号或 UID；导出/复制诊断日志时附在末尾。
        var structuredDiagSwitch = new ToggleSwitch(this);
        structuredDiagSwitch.SetMotion(_motionEnabled);
        structuredDiagSwitch.SetOn(StructuredDiagnosticsHost.Enabled);
        structuredDiagSwitch.Toggled += (_, _) =>
        {
            var on = structuredDiagSwitch.IsOn;
            StructuredDiagnosticsHost.SetEnabled(on);
            _prefs.Edit()!.PutBoolean(StructuredDiagnosticsHost.PrefKey, on)!.Apply();
            SetStatus($"结构化读取诊断已{(on ? "开启" : "关闭")}");
        };
        AddSettingRow(dataGroup, "结构化读取诊断", "开启后记录最近几次读取的接口主机/路径、HTTP/业务码、返回条目数、字段名、官方卡池/物品 ID 与判定分支，仅保存在本机；令牌、Cookie、手机号与 UID 不入记录。", structuredDiagSwitch);

        AddSettingRow(dataGroup, "凭据保护", "登录凭据加密保存在本机。", BuildBadge("已加密", true));
        AddSettingRow(dataGroup, "关于", "CheckinHub Android", BuildBadge($"v{versionName}", true));
        dataGroup.AddView(UiKit.Divider(this));
        var resetRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
        resetRow.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        resetRow.AddView(UiKit.Text(this, "恢复默认设置", 14f, Palette.Text, bold: true));
        var resetDesc = UiKit.Text(this, "一键恢复软件原本的设置，包括主题、壁纸、透明度、排版、动效、提醒与更新。不会删除账号、签到历史或抽卡记录。", 12f, Palette.Text3);
        resetDesc.SetLineSpacing(0, 1.45f);
        resetDesc.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(8));
        resetRow.AddView(resetDesc);
        var resetSettings = new AuroraButton(this, "恢复默认设置", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true);
        resetSettings.ContentDescription = "恢复全部默认设置，不影响账号和历史记录";
        resetSettings.Click += (_, _) => ShowResetAllSettingsConfirmDialog();
        resetRow.AddView(resetSettings, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)));
        dataGroup.AddView(resetRow);
        AddWithTopMargin(content, dataGroup, 12);
        if (_entranceAnimate)
            UiKit.StaggerIn(dataGroup, 3, true);

        var settingsNav = BuildSettingsQuickNav(
            ("签到", Resource.Drawable.ic_checkin, signGroup),
            ("刷新", Resource.Drawable.ic_refresh, refreshGroup),
            ("提醒", Resource.Drawable.ic_alarm, reminderGroup),
            ("外观", Resource.Drawable.ic_moon, lookGroup),
            ("更新", Resource.Drawable.ic_download, updateGroup),
            ("数据", Resource.Drawable.ic_lock, dataGroup));
        content.AddView(settingsNav, Math.Min(settingsNavIndex, content.ChildCount),
            new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(1) });

        var footer = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        footer.SetGravity(GravityFlags.CenterHorizontal);
        footer.SetPadding(0, UiKit.Dp(18), 0, UiKit.Dp(4));
        footer.AddView(UiKit.Icon(this, Resource.Drawable.ic_lock, 14, Palette.Accent));
        var lockText = UiKit.Text(this, "凭据仅保存在本机", 11.5f, Palette.Text3);
        lockText.SetPadding(UiKit.Dp(6), 0, 0, 0);
        footer.AddView(lockText);
        content.AddView(footer);
        var version = UiKit.Text(this, $"v{versionName} · CheckinHub", 10.5f, Palette.Text4, mono: true);
        version.Gravity = GravityFlags.CenterHorizontal;
        content.AddView(version);
    }

    private LinearLayout BuildRoleLayoutSelector()
    {
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetPadding(UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4));
        bar.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(46));
        bar.Background = UiKit.RoundRect(Palette.InputBg, 12, Palette.Line, 1);
        var options = new[]
        {
            ("a", "三行"),
            ("b", "两行"),
        };
        foreach (var (mode, label) in options)
        {
            var active = _roleLayout == mode;
            var item = UiKit.Text(this, label, 13f, active ? Palette.Accent : Palette.Text2, bold: active);
            item.Gravity = GravityFlags.Center;
            item.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
            if (active)
                item.Background = UiKit.RoundRect(Palette.AccentSoft, 9, Palette.Alpha(Palette.Accent, 0.25f), 1);
            item.Clickable = true;
            item.Click += (_, _) =>
            {
                if (_roleLayout == mode)
                    return;
                UiKit.Haptic(item);
                _roleLayout = mode;
                PersistPrefs();
                SetStatus($"角色信息排版：{(mode == "a" ? "三行" : "两行")}");
                UpdateStatusBar();
                _settingsDirty = true;
                RenderPage();
            };
            bar.AddView(item);
        }

        return bar;
    }

    private LinearLayout BuildThemeSelector()
    {
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.SetPadding(UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4));
        bar.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(46));
        bar.Background = UiKit.RoundRect(Palette.InputBg, 12, Palette.Line, 1);
        var options = new[]
        {
            ("light", "浅色 · 默认"),
            ("dark", "深色"),
            ("system", "跟随系统"),
        };
        foreach (var (mode, label) in options)
        {
            var active = _themeMode == mode;
            var item = UiKit.Text(this, label, 13f, active ? Palette.Accent : Palette.Text2, bold: active);
            item.Gravity = GravityFlags.Center;
            item.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
            if (active)
                item.Background = UiKit.RoundRect(Palette.AccentSoft, 9, Palette.Alpha(Palette.Accent, 0.25f), 1);
            item.Clickable = true;
            item.Click += (_, _) =>
            {
                if (_themeMode == mode)
                    return;
                UiKit.Haptic(item);
                ApplyThemeMode(mode);
            };
            bar.AddView(item);
        }

        return bar;
    }

    private LinearLayout BuildSettingsGroup(
        string title, int? iconRes = null, Color? accent = null, string? subtitle = null)
    {
        var group = UiKit.GlassPanel(this);
        var theme = Hierarchy.ThemeForGroup(title);
        group.AddView(Hierarchy.BuildGroupHeader(this, title, subtitle ?? theme.Subtitle,
            iconRes ?? theme.Icon, accent ?? theme.Accent));
        group.AddView(UiKit.Divider(this, Palette.LineTint(18)));
        return group;
    }

    /// <summary>R13：每个设置项都有与其含义相关的图标；不以随机装饰填充「全是文字」的页面。</summary>
    private static (int Icon, Color Tint) SettingGlyphFor(string title)
    {
        return title switch
        {
            "启动时自动签到" => (Resource.Drawable.ic_checkin, Palette.Accent),
            "启动时校验登录状态" => (Resource.Drawable.ic_check_circle, Palette.Sky),
            "签到完成后提示" => (Resource.Drawable.ic_info_circle, Palette.Accent),
            "显示未开放活动" => (Resource.Drawable.ic_eye, Palette.Violet),
            "界面动效" => (Resource.Drawable.ic_motion, Palette.Violet),
            "触感反馈" => (Resource.Drawable.ic_vibrate, Palette.Violet),
            "打开 App 自动刷新" or "后台刷新" => (Resource.Drawable.ic_refresh, Palette.Sky),
            "后台周期" => (Resource.Drawable.ic_history, Palette.Sky),
            "缓存有效期" => (Resource.Drawable.ic_lock, Palette.Sky),
            "未刷新提醒阈值" => (Resource.Drawable.ic_history, Palette.Warning),
            "满体提醒" or "体力已满通知" => (Resource.Drawable.ic_bolt, Palette.Warning),
            "提前提醒" or "精确闹钟" => (Resource.Drawable.ic_alarm, Palette.Warning),
            "夜间免打扰" or "免打扰时段" => (Resource.Drawable.ic_moon, Palette.Violet),
            "活动到期提醒" or "提前天数" => (Resource.Drawable.ic_calendar_check, Palette.Warning),
            "活动即将结束通知" => (Resource.Drawable.ic_alarm, Palette.Warning),
            "通知权限" => (Resource.Drawable.ic_phone, Palette.Info),
            "后台运行" => (Resource.Drawable.ic_settings, Palette.Info),
            "自动检查更新" => (Resource.Drawable.ic_refresh, Palette.Info),
            "仅 Wi-Fi 下载" => (Resource.Drawable.ic_wifi, Palette.Info),
            "检查更新" => (Resource.Drawable.ic_download, Palette.Info),
            "凭据保护" => (Resource.Drawable.ic_key, Palette.Success),
            "关于" => (Resource.Drawable.ic_info_circle, Palette.Success),
            _ when title.EndsWith("渠道", StringComparison.Ordinal) => (Resource.Drawable.ic_alert_triangle, Palette.Info),
            _ => (Resource.Drawable.ic_settings, Palette.Text2),
        };
    }

    private FrameLayout BuildSettingGlyph(string title, float sizeDp = 34f)
    {
        var visual = SettingGlyphFor(title);
        var box = new FrameLayout(this);
        box.Background = UiKit.RoundRect(Hierarchy.Soft(visual.Tint), 10, Hierarchy.Border(visual.Tint), 1);
        var icon = UiKit.Icon(this, visual.Icon, 18f, visual.Tint);
        box.AddView(icon, new FrameLayout.LayoutParams(UiKit.Dp(18), UiKit.Dp(18)) { Gravity = GravityFlags.Center });
        box.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(sizeDp), UiKit.Dp(sizeDp));
        return box;
    }

    private void AddSettingRow(LinearLayout group, string title, string description, View trailing)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(UiKit.Dp(68));
        row.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(12), UiKit.Dp(13));

        // 可交互项（开关 / 按钮 / 选择器）保留控件形态；纯展示项使用 Badge，不伪装成可点击行。
        var interactive = trailing is ToggleSwitch or AuroraButton || trailing.Clickable;
        if (interactive)
            row.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 0), Palette.InkAlpha(10), 0);

        row.AddView(BuildSettingGlyph(title), new LinearLayout.LayoutParams(UiKit.Dp(34), UiKit.Dp(34)) { RightMargin = UiKit.Dp(11) });
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var titleView = UiKit.Text(this, title, Hierarchy.ItemTitleSize, Palette.Text, bold: true);
        titleView.SetLineSpacing(0f, 1.24f);
        col.AddView(titleView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var desc = UiKit.Text(this, description, Hierarchy.DescriptionSize, Palette.Text2);
        desc.SetLineSpacing(0, 1.4f);
        desc.SetPadding(0, UiKit.Dp(4), 0, 0);
        col.AddView(desc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (trailing.LayoutParameters is LinearLayout.LayoutParams existingLp)
        {
            existingLp.LeftMargin = UiKit.Dp(10);
            existingLp.Gravity = GravityFlags.CenterVertical;
            row.AddView(trailing, existingLp);
        }
        else
        {
            row.AddView(trailing, new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                LeftMargin = UiKit.Dp(10),
                Gravity = GravityFlags.CenterVertical,
            });
        }

        group.AddView(row);
        group.AddView(UiKit.Divider(this, Palette.LineTint(16)));
    }

    private TextView BuildBadge(string text, bool accent, Color? colorOverride = null)
    {
        var color = colorOverride ?? (accent ? Palette.Accent : Palette.Text3);
        var badge = UiKit.Text(this, text, 11f, color, bold: accent);
        badge.SetPadding(UiKit.Dp(9), UiKit.Dp(3), UiKit.Dp(9), UiKit.Dp(3));
        badge.Background = accent
            ? UiKit.RoundRect(Palette.AccentSoft, 999, Palette.Alpha(Palette.Accent, 0.25f), 1)
            : UiKit.RoundRect(Palette.InkAlpha(13), 999, Palette.Line, 1);
        if (colorOverride.HasValue)
        {
            badge.Background = UiKit.RoundRect(Palette.DangerSoft, 999, Palette.Alpha(Palette.Danger, 0.22f), 1);
        }

        return badge;
    }
}
