using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Net;
using Android.OS;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using CheckinHub.Core.Storage;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private enum ShellLayout
    {
        Compact,
        Rail,
        Expanded,
    }

    private ShellLayout _layoutMode = ShellLayout.Compact;
    private LinearLayout _shellRow = null!;
    private LinearLayout _sidebar = null!;
    private LinearLayout _rail = null!;
    private LinearLayout _drawer = null!;
    private FrameLayout _drawerScrim = null!;
    private View? _edgeSwipe;
    private FrameLayout _appbar = null!;
    private LinearLayout _appbarTitleRow = null!;
    private LinearLayout _appbarSubRow = null!;
    private TextView _appbarSub = null!;
    private View _appbarDot = null!;
    private View? _menuDot;
    private IndeterminateLineView _busyLine = null!;
    private LinearLayout _dock = null!;
    private LinearLayout _slowStrip = null!;
    private TextView _slowLabel = null!;
    private LinearLayout _validationStrip = null!;
    private IndeterminateLineView _validationLine = null!;
    private TextView _validationLabel = null!;
    private TextView? _sidebarStatusText;
    private TextView? _drawerStatusText;
    private View? _sidebarStatusDot;
    private View? _drawerStatusDot;
    private LaunchView _launchView = null!;
    private bool _drawerOpen;
    private int _drawerWidth;
    private float _edgeDownX;
    private float _edgeDownY;
    private string? _validationNotice;
    private string? _singleValidationAccountId;
    private bool _validationRetry;
    private CancellationTokenSource? _validationCts;
    private int _validationGeneration;

    private static ShellLayout LayoutForWidth(int widthDp)
    {
        if (widthDp < 600)
            return ShellLayout.Compact;
        return widthDp < 840 ? ShellLayout.Rail : ShellLayout.Expanded;
    }

    private ShellLayout ResolveShellLayout()
    {
        var widthDp = Resources?.Configuration?.ScreenWidthDp ?? 0;
        if (widthDp <= 0 && Resources?.DisplayMetrics != null)
            widthDp = (int)(Resources.DisplayMetrics.WidthPixels / Math.Max(1f, UiKit.Density));
        return LayoutForWidth(widthDp);
    }

    // ---------------- 启动：S0–S3 ----------------

    private async Task BootAsync()
    {
        _launchView = new LaunchView(this) { Tag = "launch" };
        // 传用户总开关；Reduced/LowEnd 仍须保留下面的短透明度交接，不能因 UiKit.MotionEnabled==false 被当成 Off。
        _launchView.SetMotion(_motionEnabled);
        // v1.5: 启动层在未加系统栏 padding 的窗口层上完整铺开；不再作为 _root 的业务子视图被上下 inset 移位。
        _windowRoot.AddView(_launchView, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _launchView.SetCaption("正在整理今日日签");
        _launchView.ShowBrand();

        var localLoad = Task.Run(() => _store.Load());
        var policy = UiKit.MotionMode;
        // Motion v3：完整 540ms 编排；减少动态 120ms 透明度；低端静态品牌帧 160ms；关闭直接交接。
        await Task.Delay(_launchView.BrandDurationMs);
        if (IsDestroyed)
            return;

        // S2：仅当本地读取超过品牌帧仍未就绪时才出现同构骨架，不人为拖延。
        if (!localLoad.IsCompleted)
        {
            _launchView.ShowSkeleton();
            await localLoad;
            if (IsDestroyed)
                return;
        }

        try
        {
            _profile = localLoad.IsCompletedSuccessfully ? localLoad.Result : await localLoad;
        }
        catch
        {
            _profile = new AppProfile();
        }

        // 旧版可能保存了 AutoCheckinOnStartup=true：升级后一次性默认关闭，避免启动即自动请求签到。
        // 迁移只做一次；用户之后在设置里主动打开的值不会被覆盖。
        if (!_profile.Settings.AutoStartDefaultsMigrated)
        {
            _profile.Settings.AutoCheckinOnStartup = false;
            _profile.Settings.AutoStartDefaultsMigrated = true;
            try { _store.Save(_profile); }
            catch { /* 读取成功即可启动；保存失败不阻止本次关闭自动签到 */ }
        }

        if (_profile.Accounts.Count == 0)
            _launchView.SetCaption("准备第一张日签");

        AppDiagnostics.UpdateState(_page.ToString(), _profile.Accounts.Count, CurrentVersionName());
        AppDiagnostics.Log($"[boot] 本地数据已加载 · 账号={_profile.Accounts.Count} · 页面={_page} · lowRam={_lowRamDevice}");
        InitServicesAfterProfile();
        BuildShell();
        RebuildNav();
        RenderPage(animate: false);
        _windowRoot.BringChildToFront(_launchView);
        UpdateStatusBar();

        // Motion v3 品牌→内容手势交接：品牌沿纵轴向上退出 3dp/140ms（Exit 加速），内容从下方 6dp
        // 以 Enter 曲线 240ms 落位；两者共用同一中轴时间起点，内容在品牌仍覆盖时已开始，不出现空窗。
        // Reduced/LowEnd 只保留≤100ms 的透明度交接，Off 直接落终态。
        var fadeOutMs = MotionSpec.BrandExitMs(policy);
        if (policy == MotionPolicy.Off)
        {
            _launchView.StopAnimators();
            _launchView.Alpha = 0f;
            _windowRoot.RemoveView(_launchView);
            _pageHost.Alpha = 1f;
            _pageHost.TranslationY = 0f;
            _pageHost.ScaleX = 1f;
            _pageHost.ScaleY = 1f;
        }
        else
        {
            _pageHost.Alpha = 0f;
            _pageHost.TranslationY = 0f;
            AnimatorUtil.PlayEntrance(_pageHost, MotionSpec.LaunchEnterPlanFor(policy));
            _launchView.BeginFadeOut(fadeOutMs);
            await Task.Delay(fadeOutMs);
            if (IsDestroyed)
                return;
            _launchView.StopAnimators();
            _windowRoot.RemoveView(_launchView);
        }

        _ = OnStartupAsync();
    }

    private void InitServicesAfterProfile()
    {
        ReminderPrefs.MigrateDefaultsV32(this);
        _deviceIds = new AndroidSklandDeviceIdProvider(_dataDirectory);
        _neteaseExchange = new NeteaseAndroidExchange(this);
        NeteaseAdapter.SignedLoginExchange = _neteaseExchange.ExchangeAsync;
        NeteaseAdapter.SignedQrExchange = _neteaseExchange.ExchangeQrAsync;
        NeteaseAdapter.LogSink = message => global::Android.Util.Log.Info("CheckinHubNetease", message);
        try
        {
            // 抽卡分析功能已移除，启动时清理历史本地记录目录，避免无入口死数据残留。
            var legacyGacha = System.IO.Path.Combine(FilesDir?.AbsolutePath ?? CacheDir?.AbsolutePath ?? ".", "gacha");
            if (System.IO.Directory.Exists(legacyGacha))
                System.IO.Directory.Delete(legacyGacha, true);
        }
        catch
        {
            // 清理失败不影响启动
        }
        var miHoYoAdapter = new MiHoYoAdapter(() => _profile.Settings.DeviceId)
        {
            // 登录时用户主动触发的官方滑块仍可弹出；数据刷新禁止自动人机验证。
            CaptchaSolver = SolveMiHoYoCaptchaAsync,
            AllowInteractiveNoteVerification = false,
            SafeCheckinMode = _profile.Settings.SafeCheckinMode,
        };
        _registry = new AdapterRegistry(new ICommunityAdapter[]
        {
            miHoYoAdapter,
            new KuroAdapter(),
            new SklandAdapter(_deviceIds),
            new NeteaseAdapter(),
        });
        _checkinService = new CheckinService(_registry);
        _infoService = new GameInfoService(_registry);
        _history = new HistoryStore(_dataDirectory);
        _todayCheckins = new TodayCheckinStore(_dataDirectory);
        _refreshHealthStore = new RefreshHealthStore(_dataDirectory);
        _refreshHealth = _refreshHealthStore.Load();
        InitializeContentCache();
        _gachaService = new GachaService(new GachaRecordStore(System.IO.Path.Combine(_dataDirectory, "gacha-records")));
    }

    // ---------------- 外壳 ----------------

    private void BuildShell()
    {
        // 启动层已独立挂在 _windowRoot；重建业务壳只清空 _root，绝不把启动层重新塞回带 inset 的根。
        _root.RemoveAllViews();
        _root.SetBackgroundColor(Palette.Bg);

        _aurora = new AuroraBackgroundView(this) { MotionEnabled = _motionEnabled };
        _aurora.SetBackdrop(_hasLocalBackdrop ? _backgroundPath : null, _backdropSoftnessPercent);
        _root.AddView(_aurora, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _shellRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _root.AddView(_shellRow, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _sidebar = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _sidebar.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(232), ViewGroup.LayoutParams.MatchParent);
        _sidebar.Background = UiKit.RoundRect(Palette.Alpha(Palette.Bg2, Palette.PanelOpacity), 0, Palette.Line, 1);
        _shellRow.AddView(_sidebar);

        _rail = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _rail.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(76), ViewGroup.LayoutParams.MatchParent);
        _rail.Background = UiKit.RoundRect(Palette.Alpha(Palette.Bg2, Palette.PanelOpacity), 0, Palette.Line, 1);
        _shellRow.AddView(_rail);

        _mainColumn = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _shellRow.AddView(_mainColumn, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));

        BuildAppbar();
        _mainColumn.AddView(_appbar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(56)));

        // v3.3：平台风控警示跨页面常驻在内容最上方，高对比朱砂底 + 明示人工验证入口；无风控时 Gone 不占位。
        BuildRiskAlertBar();
        _mainColumn.AddView(_riskAlertBar!, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = UiKit.Dp(12),
            RightMargin = UiKit.Dp(12),
            TopMargin = UiKit.Dp(8),
            BottomMargin = UiKit.Dp(2),
        });

        _slowStrip = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _slowStrip.SetGravity(GravityFlags.CenterVertical);
        _slowStrip.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
        _slowStrip.Background = UiKit.RoundRect(Palette.WarningSoft, 12,
            Palette.Alpha(Palette.Warning, 0.22f), 1);
        _slowStrip.Clickable = true;
        _slowStrip.Click += (_, _) =>
        {
            UiKit.Haptic(_slowStrip);
            RetryValidation();
        };
        _slowStrip.Visibility = ViewStates.Gone;
        var slowIcon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 14, Palette.Warning);
        slowIcon.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(7) };
        _slowStrip.AddView(slowIcon);
        _slowLabel = UiKit.Text(this, string.Empty, 10.5f, Palette.Text2);
        _slowLabel.SetLineSpacing(0, 1.35f);
        _slowStrip.AddView(_slowLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var slowRetry = UiKit.Text(this, "重试", 10.5f, Palette.Accent, bold: true);
        slowRetry.SetPadding(UiKit.Dp(8), UiKit.Dp(4), UiKit.Dp(3), UiKit.Dp(4));
        slowRetry.Clickable = true;
        slowRetry.Click += (_, _) =>
        {
            UiKit.Haptic(slowRetry);
            RetryValidation();
        };
        _slowStrip.AddView(slowRetry);
        // 提示条放在主列布局流里（顶栏与页面之间）：出现时把页面顺延，不会覆盖快捷入口/可点击区域。
        _mainColumn.AddView(_slowStrip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = UiKit.Dp(12),
            RightMargin = UiKit.Dp(12),
            TopMargin = UiKit.Dp(6),
            BottomMargin = UiKit.Dp(4),
        });

        // ER02 刷新失败常驻错误条：失败不再只用 Toast，这里提供内联说明与「重试」（RF05）。
        _refreshErrorBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _refreshErrorBar.SetGravity(GravityFlags.CenterVertical);
        _refreshErrorBar.SetPadding(UiKit.Dp(12), UiKit.Dp(7), UiKit.Dp(8), UiKit.Dp(7));
        _refreshErrorBar.Background = UiKit.RoundRect(Palette.DangerSoft, 12,
            Palette.Alpha(Palette.Danger, 0.28f), 1);
        _refreshErrorBar.Visibility = ViewStates.Gone;
        _refreshErrorBar.Alpha = 1f;
        var refreshErrorIcon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 14, Palette.Danger);
        refreshErrorIcon.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(7) };
        _refreshErrorBar.AddView(refreshErrorIcon);
        _refreshErrorLabel = UiKit.Text(this, "刷新登录状态失败", 10.5f, Palette.Text2);
        _refreshErrorLabel.SetLineSpacing(0, 1.35f);
        _refreshErrorBar.AddView(_refreshErrorLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _refreshRetryButton = new AuroraButton(this, "重试", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        _refreshRetryButton.SetMinimumWidth(UiKit.Dp(86));
        _refreshRetryButton.Click += async (_, _) => await RetryRefreshFromErrorBarAsync();
        var retryLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(32)) { LeftMargin = UiKit.Dp(6) };
        _refreshErrorBar.AddView(_refreshRetryButton, retryLp);
        _mainColumn.AddView(_refreshErrorBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = UiKit.Dp(12),
            RightMargin = UiKit.Dp(12),
            TopMargin = UiKit.Dp(6),
            BottomMargin = UiKit.Dp(4),
        });

        // 校验进行中常驻状态条：平台/账号/已等待秒数 + 不确定进度动画 + 重试；校验结束前不消失。
        _validationStrip = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _validationStrip.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(6));
        _validationStrip.Background = UiKit.RoundRect(Palette.AccentSoft, 12,
            Palette.Alpha(Palette.Accent, 0.30f), 1);
        _validationStrip.Visibility = ViewStates.Gone;
        _validationStrip.Alpha = 1f;
        var progressRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        progressRow.SetGravity(GravityFlags.CenterVertical);
        var progressSpinner = new SpinnerView(this);
        progressSpinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(8) };
        progressSpinner.SetColor(Palette.Accent);
        progressRow.AddView(progressSpinner);
        _validationLabel = UiKit.Text(this, "正在校验登录态…", 11f, Palette.Text);
        _validationLabel.SetLineSpacing(0, 1.3f);
        _validationLabel.SetMaxLines(2);
        _validationLabel.Ellipsize = TextUtils.TruncateAt.End;
        progressRow.AddView(_validationLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var progressRetry = UiKit.Text(this, "重试", 11f, Palette.Accent, bold: true);
        progressRetry.SetPadding(UiKit.Dp(8), UiKit.Dp(4), UiKit.Dp(2), UiKit.Dp(4));
        progressRetry.Clickable = true;
        progressRetry.Click += (_, _) =>
        {
            UiKit.Haptic(progressRetry);
            RetryValidation();
        };
        progressRow.AddView(progressRetry);
        _validationStrip.AddView(progressRow);
        _validationLine = new IndeterminateLineView(this);
        _validationLine.SetState(false, AnimatorUtil.FullMotion);
        _validationStrip.AddView(_validationLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(2))
        {
            TopMargin = UiKit.Dp(7),
            LeftMargin = UiKit.Dp(22),
        });
        _mainColumn.AddView(_validationStrip, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = UiKit.Dp(12),
            RightMargin = UiKit.Dp(12),
            TopMargin = UiKit.Dp(6),
            BottomMargin = UiKit.Dp(2),
        });

        _pageHost = new FrameLayout(this);
        _mainColumn.AddView(_pageHost, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _dock = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _dock.SetBackgroundColor(Palette.DockBg);
        _dock.Clickable = true;
        _dock.Visibility = ViewStates.Gone;
        _mainColumn.AddView(_dock, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 抽屉与遮罩（Compact）
        _drawerScrim = new FrameLayout(this);
        _drawerScrim.SetBackgroundColor(Palette.Scrim);
        _drawerScrim.Visibility = ViewStates.Gone;
        _drawerScrim.Clickable = true;
        _drawerScrim.Click += (_, _) => CloseDrawer();
        _root.AddView(_drawerScrim, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _drawer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _drawerWidth = Math.Min(UiKit.Dp(300), (int)(Resources!.DisplayMetrics!.WidthPixels * 0.86f));
        var drawerBg = new GradientDrawable();
        drawerBg.SetColor(Palette.SurfaceGlass);
        var corner = UiKit.Dpf(18);
        drawerBg.SetCornerRadii(new float[] { 0, 0, corner, corner, corner, corner, 0, 0 });
        drawerBg.SetStroke(Math.Max(1, UiKit.Dp(1)), Palette.Line);
        _drawer.Background = drawerBg;
        _drawer.Elevation = UiKit.Dpf(12);
        _drawer.Clickable = true;
        _drawer.TranslationX = -_drawerWidth - UiKit.Dpf(4);
        _root.AddView(_drawer, new FrameLayout.LayoutParams(_drawerWidth, ViewGroup.LayoutParams.MatchParent)
        {
            Gravity = GravityFlags.Left,
        });

        if (_layoutMode == ShellLayout.Compact)
        {
            _edgeSwipe = new View(this);
            _edgeSwipe.SetBackgroundColor(Color.Transparent);
            _edgeSwipe.Clickable = true;
            _edgeSwipe.Touch += OnEdgeSwipeTouch;
            _root.AddView(_edgeSwipe, new FrameLayout.LayoutParams(UiKit.Dp(20), ViewGroup.LayoutParams.MatchParent)
            {
                Gravity = GravityFlags.Left,
            });
        }

        // 弹窗遮罩与 Toast 只在业务根 _root 内；跨窗口层的启动品牌始终在最上方。
        _modalOverlay = new FrameLayout(this);
        _modalOverlay.SetBackgroundColor(Palette.OverlayDim);
        _modalOverlay.Visibility = ViewStates.Gone;
        _modalOverlay.Click += (_, _) => CloseModal();
        _root.AddView(_modalOverlay, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        UpdateShellForLayout();
        UpdateRiskAlert();
    }

    private void OnEdgeSwipeTouch(object? sender, View.TouchEventArgs e)
    {
        var ev = e.Event;
        if (ev == null)
            return;
        switch (ev.ActionMasked)
        {
            case MotionEventActions.Down:
                _edgeDownX = ev.RawX;
                _edgeDownY = ev.RawY;
                e.Handled = true;
                break;
            case MotionEventActions.Move:
                if (_layoutMode == ShellLayout.Compact && !_drawerOpen)
                {
                    var dx = ev.RawX - _edgeDownX;
                    var dy = ev.RawY - _edgeDownY;
                    if (dx > UiKit.Dpf(24) && Math.Abs(dx) > Math.Abs(dy))
                        OpenDrawer();
                }
                e.Handled = true;
                break;
            case MotionEventActions.Up:
            case MotionEventActions.Cancel:
                e.Handled = true;
                break;
            default:
                e.Handled = true;
                break;
        }
    }

    private void BuildAppbar()
    {
        _appbar = new FrameLayout(this);
        _appbar.SetBackgroundColor(Palette.Bg);
        _appbar.Visibility = ViewStates.Gone;

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(4), 0, UiKit.Dp(8), 0);

        var menu = new FrameLayout(this);
        menu.Clickable = true;
        menu.Focusable = true;
        menu.ContentDescription = "打开导航";
        menu.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 12), Palette.InkAlpha(20), 12);
        var menuIcon = new ImageView(this);
        menuIcon.SetImageResource(Resource.Drawable.ic_menu);
        menuIcon.SetColorFilter(Palette.Text2, PorterDuff.Mode.SrcIn);
        menu.AddView(menuIcon, new FrameLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) { Gravity = GravityFlags.Center });
        _menuDot = new View(this);
        _menuDot.Background = UiKit.RoundRect(Palette.Warning, 999);
        _menuDot.Visibility = ViewStates.Gone;
        menu.AddView(_menuDot, new FrameLayout.LayoutParams(UiKit.Dp(7), UiKit.Dp(7))
        {
            Gravity = GravityFlags.Top | GravityFlags.Right,
            TopMargin = UiKit.Dp(9),
            RightMargin = UiKit.Dp(9),
        });
        menu.Click += (_, _) =>
        {
            UiKit.Haptic(menu);
            OpenDrawer();
        };
        row.AddView(menu, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)));

        var titles = new LinearLayout(this) { Orientation = Orientation.Vertical };
        titles.SetGravity(GravityFlags.CenterVertical);
        titles.SetPadding(UiKit.Dp(3), 0, 0, 0);

        _appbarTitleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _appbarTitleRow.SetGravity(GravityFlags.CenterVertical);
        titles.AddView(_appbarTitleRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        _appbarSubRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _appbarSubRow.SetGravity(GravityFlags.CenterVertical);
        _appbarSubRow.SetPadding(0, UiKit.Dp(2), 0, 0);
        _appbarDot = new View(this);
        _appbarDot.Background = UiKit.RoundRect(Palette.Accent, 999);
        _appbarSubRow.AddView(_appbarDot, new LinearLayout.LayoutParams(UiKit.Dp(6), UiKit.Dp(6)) { RightMargin = UiKit.Dp(5) });
        _appbarSub = UiKit.Text(this, string.Empty, 10.5f, Palette.Text3);
        _appbarSub.Ellipsize = TextUtils.TruncateAt.End;
        _appbarSub.SetSingleLine(true);
        _appbarSubRow.AddView(_appbarSub, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        titles.AddView(_appbarSubRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        row.AddView(titles, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f));
        _appbar.AddView(row, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(56)));

        var appbarLine = new View(this);
        appbarLine.SetBackgroundColor(Palette.Line);
        _appbar.AddView(appbarLine, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(1)))
        {
            Gravity = GravityFlags.Bottom,
        });

        _busyLine = new IndeterminateLineView(this);
        _busyLine.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(2))
        {
            Gravity = GravityFlags.Bottom,
        };
        _appbar.AddView(_busyLine);
    }

    private void UpdateShellForLayout()
    {
        var compact = _layoutMode == ShellLayout.Compact;
        if (_sidebar != null)
            _sidebar.Visibility = _layoutMode == ShellLayout.Expanded ? ViewStates.Visible : ViewStates.Gone;
        if (_rail != null)
            _rail.Visibility = _layoutMode == ShellLayout.Rail ? ViewStates.Visible : ViewStates.Gone;
        if (_appbar != null)
            _appbar.Visibility = ViewStates.Gone;
        if (!compact)
            CloseDrawerImmediate();
        if (_edgeSwipe != null)
            _edgeSwipe.Visibility = compact && !_drawerOpen ? ViewStates.Visible : ViewStates.Gone;
        UpdateSlowStripLayout();
    }

    private void UpdateSlowStripLayout()
    {
        if (_slowStrip?.LayoutParameters is not LinearLayout.LayoutParams lp)
            return;
        var compact = _layoutMode == ShellLayout.Compact;
        lp.LeftMargin = UiKit.Dp(compact ? 12 : 24);
        lp.RightMargin = UiKit.Dp(compact ? 12 : 24);
        lp.TopMargin = UiKit.Dp(6);
        lp.BottomMargin = UiKit.Dp(4);
        _slowStrip.LayoutParameters = lp;
    }

    // ---------------- 导航内容 ----------------

    private void RebuildNav()
    {
        if (_sidebar == null || _profile == null)
            return;
        PopulateSidebar();
        PopulateRail();
        PopulateDrawer();
        UpdateShellForLayout();
        UpdateAppbar();
        UpdateSidebarStatus();
        UpdateDock();
    }

    private void PopulateSidebar()
    {
        _sidebar.RemoveAllViews();
        _sidebar.AddView(BuildBrandHeader(compact: false));

        var nav = new LinearLayout(this) { Orientation = Orientation.Vertical };
        nav.SetPadding(UiKit.Dp(10), 0, UiKit.Dp(10), 0);
        nav.AddView(BuildNavItem(AppPage.Overview, SideNavVariant.Sidebar));
        nav.AddView(BuildNavLabel("游戏工具"));
        nav.AddView(BuildNavItem(AppPage.Banners, SideNavVariant.Sidebar));
        nav.AddView(BuildNavItem(AppPage.Gacha, SideNavVariant.Sidebar));
        nav.AddView(BuildNavLabel("社区签到"));
        foreach (var page in new[] { AppPage.MiHoYo, AppPage.Kuro, AppPage.Skland, AppPage.Netease })
            nav.AddView(BuildNavItem(page, SideNavVariant.Sidebar));
        nav.AddView(BuildNavLabel("签到与设置"));
        nav.AddView(BuildNavItem(AppPage.Records, SideNavVariant.Sidebar));
        nav.AddView(BuildNavItem(AppPage.Settings, SideNavVariant.Sidebar));
        _sidebar.AddView(nav, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        var divider = UiKit.Divider(this);
        _sidebar.AddView(divider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, UiKit.Dp(1))));

        var foot = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foot.SetPadding(UiKit.Dp(14), UiKit.Dp(10), UiKit.Dp(14), UiKit.Dp(12));
        var lockLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        lockLine.SetGravity(GravityFlags.CenterVertical);
        var lockIcon = UiKit.Icon(this, Resource.Drawable.ic_lock, 13, Palette.Accent);
        lockLine.AddView(lockIcon);
        var lockText = UiKit.Text(this, "凭据仅保存在本机", 10.5f, Palette.Text3);
        lockText.SetPadding(UiKit.Dp(6), 0, 0, 0);
        lockLine.AddView(lockText);
        foot.AddView(lockLine);

        var statusLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        statusLine.SetGravity(GravityFlags.CenterVertical);
        statusLine.SetPadding(0, UiKit.Dp(5), 0, 0);
        _sidebarStatusDot = new View(this);
        _sidebarStatusDot.Background = UiKit.RoundRect(Palette.Accent, 999);
        statusLine.AddView(_sidebarStatusDot, new LinearLayout.LayoutParams(UiKit.Dp(6), UiKit.Dp(6)) { RightMargin = UiKit.Dp(6) });
        _sidebarStatusText = UiKit.Text(this, string.Empty, 10.5f, Palette.Text3);
        _sidebarStatusText.Ellipsize = TextUtils.TruncateAt.End;
        _sidebarStatusText.SetSingleLine(true);
        statusLine.AddView(_sidebarStatusText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        foot.AddView(statusLine);

        var ver = UiKit.Text(this, $"v{CurrentVersionName()} · CheckinHub", 9.5f, Palette.Text4, mono: true);
        ver.SetPadding(0, UiKit.Dp(5), 0, 0);
        foot.AddView(ver);
        _sidebar.AddView(foot, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    private void PopulateRail()
    {
        _rail.RemoveAllViews();
        _rail.SetGravity(GravityFlags.CenterHorizontal);
        _rail.SetPadding(UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(10));

        var brand = new FrameLayout(this);
        brand.Clickable = true;
        brand.Focusable = true;
        brand.ContentDescription = "CheckinHub 首页";
        brand.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 10), Palette.InkAlpha(18), 10);
        var logo = new ImageView(this);
        logo.SetImageResource(Resource.Drawable.app_icon);
        brand.AddView(logo, new FrameLayout.LayoutParams(UiKit.Dp(30), UiKit.Dp(30)) { Gravity = GravityFlags.Center });
        brand.Click += (_, _) =>
        {
            UiKit.Haptic(brand);
            if (_page != AppPage.Overview)
                SelectPage(AppPage.Overview);
        };
        _rail.AddView(brand, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { BottomMargin = UiKit.Dp(10) });

        var nav = new LinearLayout(this) { Orientation = Orientation.Vertical };
        nav.SetGravity(GravityFlags.CenterHorizontal);
        nav.AddView(BuildNavItem(AppPage.Overview, SideNavVariant.Rail));
        nav.AddView(BuildRailDivider());
        nav.AddView(BuildNavItem(AppPage.Banners, SideNavVariant.Rail));
        nav.AddView(BuildNavItem(AppPage.Gacha, SideNavVariant.Rail));
        nav.AddView(BuildRailDivider());
        foreach (var page in new[] { AppPage.MiHoYo, AppPage.Kuro, AppPage.Skland, AppPage.Netease })
            nav.AddView(BuildNavItem(page, SideNavVariant.Rail));
        nav.AddView(BuildRailDivider());
        nav.AddView(BuildNavItem(AppPage.Records, SideNavVariant.Rail));
        nav.AddView(BuildNavItem(AppPage.Settings, SideNavVariant.Rail));
        _rail.AddView(nav, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, 0, 1f));

        var foot = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foot.SetGravity(GravityFlags.CenterHorizontal);
        foot.SetPadding(0, UiKit.Dp(8), 0, 0);
        foot.AddView(UiKit.Icon(this, Resource.Drawable.ic_lock, 15, Palette.Accent));
        var ver = UiKit.Text(this, $"v{CurrentVersionName()}", 8.5f, Palette.Text4, mono: true);
        ver.SetPadding(0, UiKit.Dp(4), 0, 0);
        foot.AddView(ver);
        _rail.AddView(foot, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
    }

    private View BuildRailDivider()
    {
        var divider = new View(this);
        divider.SetBackgroundColor(Palette.Line);
        var lp = new LinearLayout.LayoutParams(UiKit.Dp(34), Math.Max(1, UiKit.Dp(1)))
        {
            TopMargin = UiKit.Dp(6),
            BottomMargin = UiKit.Dp(6),
        };
        divider.LayoutParameters = lp;
        return divider;
    }

    private void PopulateDrawer()
    {
        _drawer.RemoveAllViews();
        _drawer.SetPadding(UiKit.Dp(12), UiKit.Dp(18), UiKit.Dp(12), UiKit.Dp(12));

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(8), UiKit.Dp(14));
        var logo = new ImageView(this);
        logo.SetImageResource(Resource.Drawable.app_icon);
        head.AddView(logo, new LinearLayout.LayoutParams(UiKit.Dp(32), UiKit.Dp(32)) { RightMargin = UiKit.Dp(10) });
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var word = UiKit.Text(this, string.Empty, 17f, Palette.Text, bold: true);
        var span = new SpannableString("CheckinHub");
        span.SetSpan(new ForegroundColorSpan(Palette.Accent), 7, 10, SpanTypes.ExclusiveExclusive);
        word.TextFormatted = span;
        col.AddView(word);
        var now = DateTimeOffset.Now;
        var sub = UiKit.Text(this, $"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)} · {_profile.Accounts.Count} 个账号", 10.5f, Palette.Text3);
        sub.SetPadding(0, UiKit.Dp(2), 0, 0);
        col.AddView(sub);
        head.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _drawer.AddView(head);

        var nav = new LinearLayout(this) { Orientation = Orientation.Vertical };
        nav.AddView(BuildNavItem(AppPage.Overview, SideNavVariant.Drawer));
        nav.AddView(BuildNavLabel("游戏工具"));
        nav.AddView(BuildNavItem(AppPage.Banners, SideNavVariant.Drawer));
        nav.AddView(BuildNavItem(AppPage.Gacha, SideNavVariant.Drawer));
        nav.AddView(BuildNavLabel("社区签到"));
        foreach (var page in new[] { AppPage.MiHoYo, AppPage.Kuro, AppPage.Skland, AppPage.Netease })
            nav.AddView(BuildNavItem(page, SideNavVariant.Drawer));
        nav.AddView(BuildNavLabel("签到与设置"));
        nav.AddView(BuildNavItem(AppPage.Records, SideNavVariant.Drawer));
        nav.AddView(BuildNavItem(AppPage.Settings, SideNavVariant.Drawer));
        // 小屏幕、大字体或平板横屏时条目可能超过可视高度：导航本体可滚动，不把底部入口裁掉。
        var navScroll = new ScrollView(this) { FillViewport = true, VerticalScrollBarEnabled = false };
        navScroll.AddView(nav);
        _drawer.AddView(navScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        _drawer.AddView(UiKit.Divider(this));
        var foot = new LinearLayout(this) { Orientation = Orientation.Vertical };
        foot.SetPadding(UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(4));
        var lockLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        lockLine.SetGravity(GravityFlags.CenterVertical);
        lockLine.AddView(UiKit.Icon(this, Resource.Drawable.ic_lock, 13, Palette.Accent));
        var lockText = UiKit.Text(this, "凭据仅保存在本机", 10.5f, Palette.Text3);
        lockText.SetPadding(UiKit.Dp(6), 0, 0, 0);
        lockLine.AddView(lockText);
        foot.AddView(lockLine);

        var statusLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        statusLine.SetGravity(GravityFlags.CenterVertical);
        statusLine.SetPadding(0, UiKit.Dp(5), 0, 0);
        _drawerStatusDot = new View(this);
        _drawerStatusDot.Background = UiKit.RoundRect(Palette.Accent, 999);
        statusLine.AddView(_drawerStatusDot, new LinearLayout.LayoutParams(UiKit.Dp(6), UiKit.Dp(6)) { RightMargin = UiKit.Dp(6) });
        _drawerStatusText = UiKit.Text(this, string.Empty, 10.5f, Palette.Text3);
        _drawerStatusText.Ellipsize = TextUtils.TruncateAt.End;
        _drawerStatusText.SetSingleLine(true);
        statusLine.AddView(_drawerStatusText, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        foot.AddView(statusLine);
        var ver = UiKit.Text(this, $"v{CurrentVersionName()} · CheckinHub", 9.5f, Palette.Text4, mono: true);
        ver.SetPadding(0, UiKit.Dp(5), 0, 0);
        foot.AddView(ver);
        _drawer.AddView(foot, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    private View BuildBrandHeader(bool compact)
    {
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(8), UiKit.Dp(6), UiKit.Dp(8), UiKit.Dp(14));
        var logo = new ImageView(this);
        logo.SetImageResource(Resource.Drawable.app_icon);
        head.AddView(logo, new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28)) { RightMargin = UiKit.Dp(9) });
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var word = UiKit.Text(this, string.Empty, 16f, Palette.Text, bold: true);
        var span = new SpannableString("CheckinHub");
        span.SetSpan(new ForegroundColorSpan(Palette.Accent), 7, 10, SpanTypes.ExclusiveExclusive);
        word.TextFormatted = span;
        col.AddView(word);
        var sub = UiKit.Text(this, "多社区签到 · Android", 10f, Palette.Text3);
        sub.SetPadding(0, UiKit.Dp(2), 0, 0);
        col.AddView(sub);
        head.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return head;
    }

    private View BuildNavLabel(string text)
    {
        var label = UiKit.Text(this, text, 10f, Palette.Text4, bold: true);
        label.LetterSpacing = 0.08f;
        label.SetPadding(UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(4));
        return label;
    }

    private View BuildNavItem(AppPage page, SideNavVariant variant)
    {
        var community = CommunityForPage(page);
        int count;
        string title;
        int vectorIcon;
        if (community.HasValue)
        {
            count = _profile.Accounts.Count(a => a.Community == community.Value);
            title = community.Value.DisplayName();
            vectorIcon = 0;
        }
        else if (page == AppPage.Overview)
        {
            count = _profile.Accounts.Count;
            title = "首页";
            vectorIcon = Resource.Drawable.ic_overview;
        }
        else if (page == AppPage.Records)
        {
            count = 0;
            title = "签到记录";
            vectorIcon = Resource.Drawable.ic_history;
        }
        else if (page == AppPage.Banners)
        {
            count = 0;
            title = "卡池";
            vectorIcon = Resource.Drawable.ic_banner;
        }
        else if (page == AppPage.Gacha)
        {
            count = 0;
            title = "抽卡记录";
            vectorIcon = Resource.Drawable.ic_gacha;
        }
        else
        {
            count = 0;
            title = "设置";
            vectorIcon = Resource.Drawable.ic_settings;
        }

        var item = new SideNavItemView(this, title, count, page == _page, _motionEnabled, variant, community, vectorIcon);
        item.Click += (_, _) =>
        {
            UiKit.Haptic(item);
            if (_drawerOpen)
                CloseDrawerImmediate();
            if (_page != page)
                SelectPage(page);
        };
        return item;
    }

    // ---------------- 抽屉交互 ----------------

    private void OpenDrawer()
    {
        if (_layoutMode != ShellLayout.Compact || _drawerOpen || _drawer == null)
            return;
        _drawerOpen = true;
        if (_slowStrip != null)
            _slowStrip.Visibility = ViewStates.Gone;
        if (_edgeSwipe != null)
            _edgeSwipe.Visibility = ViewStates.Gone;
        _drawerScrim.Visibility = ViewStates.Visible;
        _drawer.TranslationX = -_drawerWidth - UiKit.Dpf(4);
        if (_motionEnabled && UiKit.MotionEnabled)
        {
            _drawerScrim.Alpha = 0f;
            _drawerScrim.Animate()?.Alpha(1f).SetDuration(200)
                .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f)).Start();
            _drawer.Animate()?.TranslationX(0f).SetDuration(280)
                .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f)).Start();
        }
        else
        {
            _drawerScrim.Alpha = 1f;
            _drawer.TranslationX = 0f;
        }
    }

    private void CloseDrawer()
    {
        if (!_drawerOpen || _drawer == null)
            return;
        _drawerOpen = false;
        if (_motionEnabled && UiKit.MotionEnabled)
        {
            _drawerScrim.Animate()?.Alpha(0f).SetDuration(200)
                .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            _drawer.Animate()?.TranslationX(-_drawerWidth - UiKit.Dpf(4)).SetDuration(200)
                .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            _drawer.PostDelayed(() =>
            {
                if (!_drawerOpen && _drawerScrim != null)
                {
                    _drawerScrim.Visibility = ViewStates.Gone;
                    _drawerScrim.Alpha = 1f;
                }
            }, 210);
        }
        else
        {
            _drawerScrim.Visibility = ViewStates.Gone;
            _drawerScrim.Alpha = 1f;
            _drawer.TranslationX = -_drawerWidth - UiKit.Dpf(4);
        }
        if (_edgeSwipe != null && _layoutMode == ShellLayout.Compact)
            _edgeSwipe.Visibility = ViewStates.Visible;
        UpdateSlowStrip();
    }

    private void CloseDrawerImmediate()
    {
        _drawerOpen = false;
        if (_drawer != null)
        {
            _drawer.Animate()?.Cancel();
            _drawer.TranslationX = -_drawerWidth - UiKit.Dpf(4);
        }
        if (_drawerScrim != null)
        {
            _drawerScrim.Animate()?.Cancel();
            _drawerScrim.Visibility = ViewStates.Gone;
            _drawerScrim.Alpha = 1f;
        }
        if (_edgeSwipe != null)
            _edgeSwipe.Visibility = _layoutMode == ShellLayout.Compact ? ViewStates.Visible : ViewStates.Gone;
    }

    // ---------------- 顶栏 / 状态 / 提示条 / 底栏 ----------------

    private string PageTitle()
    {
        if (_page == AppPage.Overview) return "首页";
        if (_page == AppPage.Records) return "签到记录";
        if (_page == AppPage.Banners) return "卡池";
        if (_page == AppPage.Gacha) return "抽卡记录";
        if (_page == AppPage.Settings) return "设置";
        return _pageCommunity?.DisplayName() ?? "首页";
    }

    private string ShortStatusText()
    {
        if (_running)
            return _stopping ? "正在停止签到…" : "正在签到…";
        if (_validating)
            return "正在校验登录状态…";
        if (_infoLoading)
            return "正在读取资源与活动…";
        if (_battleLoading)
            return "正在读取深渊与战绩…";
        if (_validationNotice == "timeout")
            return "校验超时 · 点击重试";
        if (_validationNotice == "slow")
            return "网络较慢，仍在校验…";
        if (_validationNotice == "offline")
            return "离线 · 本地数据";
        return _lastValidationAt.HasValue
            ? $"就绪 · 上次校验 {_lastValidationAt.Value.LocalDateTime:HH:mm}"
            : "就绪";
    }

    private Color StatusColor()
    {
        if (_validationNotice is "timeout" or "offline")
            return Palette.Danger;
        if (_validationNotice == "slow")
            return Palette.Warning;
        return Palette.Accent;
    }

    private string BuildSubtitle()
    {
        var busyOrNotice = _validating || _running || _validationNotice != null;
        if (_page == AppPage.Records)
            return busyOrNotice ? ShortStatusText() : "最近 90 天 · 仅保存在本机";
        if (_page == AppPage.Settings)
            return busyOrNotice ? ShortStatusText() : "签到、提醒、外观、更新与安全";
        if (_page == AppPage.Banners)
            return _infoLoading ? "正在刷新卡池…" : "当前与即将开放";
        if (_page == AppPage.Gacha)
            return _gachaFetching ? "正在读取抽卡记录…" : $"{GachaShortGameName(_gachaGame)} · 本机抽卡分析";
        if (_page == AppPage.Overview)
        {
            if (_profile.Accounts.Count == 0)
                return "还没有账号 · 添加第一个社区";
            return $"{_profile.Accounts.Count} 个账号 · {ShortStatusText()}";
        }
        if (_pageCommunity.HasValue)
        {
            var count = _profile.Accounts.Count(a => a.Community == _pageCommunity.Value);
            return $"{count} 个账号 · {ShortStatusText()}";
        }
        return ShortStatusText();
    }

    private void UpdateAppbar()
    {
        if (_appbar == null)
            return;
        // v2.1：手机页头已经进入各页内容（衬线大标题 + 动作），不再在系统栏下重复一条通用 56dp 顶栏。
        // 保留这个视图与隐藏状态更新以兼容状态查询和桌面布局，不占用任何垂直空间。
        _appbar.Visibility = ViewStates.Gone;
        _appbarTitleRow.RemoveAllViews();
        var community = CommunityForPage(_page);
        if (community.HasValue)
        {
            var icon = new CommunityIconView(this, community.Value, 22);
            icon.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) { RightMargin = UiKit.Dp(7) };
            _appbarTitleRow.AddView(icon);
        }
        _appbarTitleRow.AddView(UiKit.Text(this, PageTitle(), 17f, Palette.Text, bold: true));
        _appbarSub.Text = BuildSubtitle();
        _appbarDot.Background = UiKit.RoundRect(StatusColor(), 999);

        if (_menuDot != null)
        {
            var warn = _profile.Accounts.Any(a =>
                          {
                              var session = GetSession(a);
                              return session.Phase is SessionPhase.Expired or SessionPhase.Failed;
                          })
                      || _validationNotice is "timeout" or "offline";
            _menuDot.Visibility = warn ? ViewStates.Visible : ViewStates.Gone;
        }

        var busy = _validating || (_running && !_stopping) || _infoLoading || _battleLoading;
        // 低端机 / 关闭动效：静态 45% 顶线（第二参数为完整动效开关）。
        _busyLine.SetState(busy && _layoutMode == ShellLayout.Compact, AnimatorUtil.FullMotion);
    }

    private void UpdateSidebarStatus()
    {
        var text = ShortStatusText();
        var color = StatusColor();
        if (_sidebarStatusText != null)
            _sidebarStatusText.Text = text;
        if (_drawerStatusText != null)
            _drawerStatusText.Text = text;
        if (_sidebarStatusDot != null)
            _sidebarStatusDot.Background = UiKit.RoundRect(color, 999);
        if (_drawerStatusDot != null)
            _drawerStatusDot.Background = UiKit.RoundRect(color, 999);
    }

    private void UpdateSlowStrip()
    {
        if (_slowStrip == null || _slowLabel == null)
            return;
        UpdateSlowStripLayout();
        var text = _validationNotice switch
        {
            "slow" => string.IsNullOrWhiteSpace(_validationDetail)
                ? "网络较慢，正在后台校验登录状态；你可以先查看本地数据。"
                : _validationDetail,
            "timeout" => string.IsNullOrWhiteSpace(_validationDetail)
                ? "登录态校验超时，当前显示上次缓存的状态。"
                : _validationDetail,
            "offline" => "当前离线，已显示本地数据。",
            _ => _networkSlowNotice,
        };
        // 校验进行中由 _validationStrip 常驻展示进度，黄色提示条不重复出现；抽屉打开时让位。
        if (text == null || _drawerOpen || _validating)
        {
            SetNoticeStripVisible(_slowStrip, false);
            return;
        }

        _slowLabel.Text = text;
        SetNoticeStripVisible(_slowStrip, true);
    }

    /// <summary>校验进行中状态条：只更新文本/可见性，不重建页面。</summary>
    private void UpdateValidationProgress()
    {
        if (_validationStrip == null || _validationLabel == null)
            return;
        if (!_validating)
        {
            _validationLine?.SetState(false, AnimatorUtil.FullMotion);
            SetNoticeStripVisible(_validationStrip, false);
            return;
        }

        _validationLine?.SetState(true, AnimatorUtil.FullMotion);
        var total = Math.Max(1, _validationTotal);
        var elapsed = _validationStartedAt.HasValue
            ? (int)Math.Max(0, (DateTimeOffset.Now - _validationStartedAt.Value).TotalSeconds)
            : 0;
        var pending = _validationItems
            .Where(item => !item.Done)
            .Select(item => $"{item.Community.DisplayName()}（{item.Name}）")
            .ToList();
        string text;
        if (!string.IsNullOrWhiteSpace(_validationProgressNote))
            text = $"{_validationProgressNote} · 已等待 {elapsed} 秒";
        else if (pending.Count > 0)
            text = $"正在校验登录态 {_validationCompleted}/{total} · 等待：{string.Join("、", pending)} · 已等待 {elapsed} 秒";
        else
            text = $"正在校验登录态 {_validationCompleted}/{total} · 正在收尾 · 已等待 {elapsed} 秒";
        if (_validationLabel.Text != text)
            _validationLabel.Text = text;
        SetNoticeStripVisible(_validationStrip, true);
    }

    /// <summary>校验/加载/签到繁忙或内存吃紧时暂停极光持续重绘，减少低端机主线程争用。</summary>
    private void SyncAuroraState()
    {
        if (_aurora == null)
            return;
        _aurora.WorkPaused = _lowRamDevice || _memoryPressure || IsBusy || _infoLoading || _battleLoading;
    }

    /// <summary>
    /// 手机底部的五栏纸质托盘：总览 / 卡池 / 抽卡记录 / 签到记录 / 设置。
    /// 导航始终可见于 compact；选中项以深青图标、文字与短横双重标识，不只靠颜色。
    /// 旧版随页面变化的操作 dock 已由各页内联页头动作取代；平板仍用侧栏/轨道，不显示此栏。
    /// </summary>
    private void UpdateDock()
    {
        if (_dock == null || _mainColumn == null)
            return;
        var show = _layoutMode == ShellLayout.Compact && _modalOverlay.Visibility != ViewStates.Visible;
        _dock.Visibility = show ? ViewStates.Visible : ViewStates.Gone;
        _dock.RemoveAllViews();
        if (!show)
            return;

        _dock.SetBackgroundColor(Color.Transparent);
        _dock.SetPadding(UiKit.Dp(12), UiKit.Dp(5), UiKit.Dp(12), UiKit.Dp(8));
        var paper = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        paper.SetGravity(GravityFlags.CenterVertical);
        paper.SetPadding(UiKit.Dp(3), UiKit.Dp(5), UiKit.Dp(3), UiKit.Dp(4));
        paper.Background = UiKit.RoundRect(Palette.SurfaceGlass, 30, Palette.LineStrong, 1);
        if (Palette.IsLight) paper.Elevation = UiKit.Dpf(6);
        paper.ClipToOutline = false;

        var tabs = new (AppPage Page, int Icon, string Label)[]
        {
            (AppPage.Overview, Resource.Drawable.ic_overview, "首页"),
            (AppPage.Banners, Resource.Drawable.ic_banner, "卡池"),
            (AppPage.Gacha, Resource.Drawable.ic_gacha, "抽卡记录"),
            (AppPage.Records, Resource.Drawable.ic_history, "签到记录"),
            (AppPage.Settings, Resource.Drawable.ic_settings, "设置"),
        };
        foreach (var tab in tabs)
        {
            var active = _page == tab.Page || (tab.Page == AppPage.Overview && _pageCommunity.HasValue);
            var item = BuildBottomNavItem(tab.Page, tab.Icon, tab.Label, active);
            paper.AddView(item, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        _dock.AddView(paper, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
    }

    /// <summary>一个底部导航目标：至少 56dp 高；图标套淡青叶形底，活动态另有实心下标和粗体文字。</summary>
    private View BuildBottomNavItem(AppPage page, int iconRes, string label, bool active)
    {
        var item = new LinearLayout(this) { Orientation = Orientation.Vertical };
        item.SetGravity(GravityFlags.CenterHorizontal);
        item.SetMinimumHeight(UiKit.Dp(54));
        item.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(3));
        item.Clickable = true;
        item.Focusable = true;
        item.ContentDescription = active ? label + "，当前页面" : label;
        item.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 18), Palette.InkAlpha(16), 18);

        var well = new FrameLayout(this);
        well.Background = active
            ? UiKit.RoundRect(Palette.AccentSoft, 999, Palette.AccentTint(56), 1)
            : UiKit.RoundRect(Color.Transparent, 999);
        var iconTone = active ? Palette.Accent : Palette.Text3;
        var glyph = UiKit.Icon(this, iconRes, 21, iconTone);
        well.AddView(glyph, new FrameLayout.LayoutParams(UiKit.Dp(21), UiKit.Dp(21)) { Gravity = GravityFlags.Center });
        item.AddView(well, new LinearLayout.LayoutParams(UiKit.Dp(48), UiKit.Dp(28)));

        var caption = UiKit.Text(this, label, 10.5f, active ? Palette.Accent : Palette.Text3, bold: active);
        caption.Gravity = GravityFlags.CenterHorizontal;
        caption.SetPadding(0, UiKit.Dp(3), 0, 0);
        item.AddView(caption, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var indicator = new View(this);
        indicator.Background = UiKit.RoundRect(active ? Palette.Accent : Color.Transparent, 999);
        item.AddView(indicator, new LinearLayout.LayoutParams(UiKit.Dp(18), UiKit.Dp(3)) { TopMargin = UiKit.Dp(3) });

        item.Click += (_, _) =>
        {
            UiKit.Haptic(item);
            var wasOpen = _drawerOpen;
            if (_drawerOpen)
                CloseDrawerImmediate();
            if (_page == page)
            {
                // 再点当前“总览”可打开全部功能抽屉，解决社区等次级目的地不只靠手势发现的问题。
                if (page == AppPage.Overview && !wasOpen)
                    OpenDrawer();
                return;
            }
            SelectPage(page);
        };
        return item;
    }



    // ---------------- 校验慢网 / 离线 ----------------

    private bool IsNetworkAvailable()
    {
        try
        {
            var manager = GetSystemService(ConnectivityService) as ConnectivityManager;
            if (manager == null)
                return true;
#pragma warning disable CA1422
            var info = manager.ActiveNetworkInfo;
            return info != null && info.IsConnected;
#pragma warning restore CA1422
        }
        catch
        {
            return true;
        }
    }

    private async Task RetryRefreshFromErrorBarAsync()
    {
        var button = _refreshRetryButton;
        if (button == null)
            return;
        if (IsBusy)
        {
            if (_refreshErrorLabel != null)
                _refreshErrorLabel.Text = "正在执行其他任务，完成后可重试";
            return;
        }

        UiKit.Haptic(button);
        button.SetLoading(true, "重试中…");
        var outcome = await PerformRefreshAsync();
        UpdateRefreshErrorBar(outcome);
        if (button.IsAttachedToWindow)
            button.SetLoading(false);
        if (outcome.Success)
            ShowToast("已刷新登录状态");
    }

    private void RetryValidation()
    {
        // 先给出明确的进行中反馈，避免点击后看起来没反应/卡住。
        _validationNotice = "slow";
        _validationProgressNote = _running
            ? "正在签到，完成后会自动重新校验登录状态…"
            : "正在重新校验登录状态，请稍候…";
        _validationDetail = _validationProgressNote;
        SetStatus(_validationDetail);
        UpdateStatusBar();
        if (_running)
        {
            _retryValidationAfterRun = true;
            ShowToast("已加入重试队列，签到结束后自动重新校验");
            return;
        }
        if (_validating)
        {
            _validationRetry = true;
            _keepValidationNoticeOnRetry = true;
            _validationCts?.Cancel();
            UpdateValidationProgress();
            return;
        }
        _keepValidationNoticeOnRetry = true;
        if (_singleValidationAccountId != null)
        {
            var target = _profile.Accounts.FirstOrDefault(a => a.Id == _singleValidationAccountId);
            if (target != null)
            {
                _ = ValidateSelectedAccountAsync(target);
                return;
            }
        }

        _ = ValidateAllAsync();
    }

    private void ApplyShellTheme()
    {
        // 主题重建前先更新窗口底色，避免深色用户重启闪白。
        var light = ResolveLightTheme(_themeMode);
        var bg = light ? Color.ParseColor("#F4F8F6") : Color.ParseColor("#060C10");
        Window?.SetBackgroundDrawable(new ColorDrawable(bg));
        Window?.SetStatusBarColor(bg);
        Window?.SetNavigationBarColor(bg);
    }
}
