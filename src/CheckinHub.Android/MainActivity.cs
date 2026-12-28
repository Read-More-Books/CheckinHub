using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Text.Style;
using Android.Views;
using Path = System.IO.Path;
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

public enum AppPage
{
    Overview,
    MiHoYo,
    Kuro,
    Skland,
    Netease,
    Records,
    Banners,
    Gacha,
    Settings,
}

public enum SessionPhase
{
    Unknown,
    Validating,
    LoggedIn,
    Expired,
    Failed,
    Checking,
}

public sealed record SessionState(SessionPhase Phase, string Text);

[Activity(
    Name = "com.checkinhub.app.MainActivity",
    Label = "CheckinHub",
    MainLauncher = true,
    Exported = true,
    Theme = "@style/AppTheme",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode,
    WindowSoftInputMode = SoftInput.AdjustResize,
    LaunchMode = LaunchMode.SingleTop)]
public partial class MainActivity : Activity
{
    private static readonly AppPage[] NavOrder =
    {
        AppPage.Overview, AppPage.MiHoYo, AppPage.Kuro, AppPage.Skland, AppPage.Netease, AppPage.Records, AppPage.Banners, AppPage.Gacha, AppPage.Settings,
    };

    private ProfileStore _store = null!;
    private AppProfile _profile = new();
    private AdapterRegistry _registry = null!;
    private CheckinService _checkinService = null!;
    private AndroidSklandDeviceIdProvider _deviceIds = null!;
    private NeteaseAndroidExchange _neteaseExchange = null!;
    private HistoryStore _history = null!;
    private TodayCheckinStore _todayCheckins = null!;
    private RefreshHealthStore _refreshHealthStore = null!;
    private RefreshHealthLedger _refreshHealth = new();
    private ISharedPreferences _prefs = null!;

    private readonly Dictionary<string, SessionState> _sessionState = new();
    private readonly HashSet<string> _collapsed = new();
    private readonly Dictionary<AppPage, int> _scrollPositions = new();

    private bool _motionEnabled = true;
    private bool _completionNotice = true;
    private bool _showUnopenedActivities = ProgressVisibility.DefaultShowUnopened;
    private AppPage _page = AppPage.Overview;
    private string _dataDirectory = string.Empty;

    private bool _validating;
    private bool _running;
    private CancellationTokenSource? _runCts;
    private string? _activeAccountId;
    private int _runIndex;
    private int _runTotal;
    private string _runScope = string.Empty;
    private bool _followResults = true;

    private string _statusText = "就绪";
    private DateTimeOffset? _lastValidationAt;

    private FrameLayout _windowRoot = null!;
    private FrameLayout _root = null!;
    private AuroraBackgroundView _aurora = null!;
    private LinearLayout _mainColumn = null!;
    private FrameLayout _pageHost = null!;
    private FrameLayout _modalOverlay = null!;
    private LinearLayout? _modalCard;
    private MaxHeightScrollView? _modalScroll;
    private LinearLayout? _modalContent;
    private bool _modalIsSheet;
    private Action? _onModalClose;
    private int _modalGeneration;
    private View? _toast;
    private int _toastGeneration;
    private readonly Dictionary<View, int> _stripTokens = new();
    private readonly HashSet<View> _stripShown = new();
    private int _stripTokenSeq;
    private LinearLayout? _refreshErrorBar;
    private TextView? _refreshErrorLabel;
    private AuroraButton? _refreshRetryButton;
    private bool _stopping;
    private readonly Dictionary<string, int> _collapseGenerations = new(StringComparer.Ordinal);
    private bool _filterTransition;
    private string? _networkSlowNotice;
    private EmptyArtView? _emptyArt;
    private PulseBarView? _checkingPulseBar;

    private PageScrollView? _pageScroll;
    private PulseDeckView? _pulseView;
    private string _themeMode = "light";
    private string _roleLayout = "a";
    private bool _hapticsEnabled = true;
    private bool _autoUpdateEnabled;
    private const int PrefSchemaCurrent = 2;
    private bool _entranceAnimate;
    private bool _lowRamDevice;
    private bool _memoryPressure;

    private bool IsBusy => _validating || _running;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        UiKit.Init(this);
        try
        {
            var am = GetSystemService(ActivityService) as global::Android.App.ActivityManager;
            _lowRamDevice = am?.IsLowRamDevice ?? false;
        }
        catch
        {
            _lowRamDevice = false;
        }
        UiKit.LowEndDevice = _lowRamDevice;
        AppDiagnostics.Init(this);
        _prefs = GetSharedPreferences("checkinhub", FileCreationMode.Private)!;
        _themeMode = _prefs.GetString("theme", "light") ?? "light";
        _roleLayout = _prefs.GetString("role_layout", "a") == "b" ? "b" : "a";
        LoadAppearancePreferences();
        SyncApplicationNightMode(_themeMode);
        var lightTheme = ResolveLightTheme(_themeMode);
        SetTheme(lightTheme ? Resource.Style.AppTheme_Light : Resource.Style.AppTheme_Dark);
        Palette.SetTheme(lightTheme);
        Palette.SetAppearance(_panelOpacityPercent, _backdropSoftnessPercent);
        _motionEnabled = _prefs.GetBoolean("motion", true);
        _hapticsEnabled = _prefs.GetBoolean("haptics", true);
        _completionNotice = _prefs.GetBoolean("completion_notice", true);
        _showUnopenedActivities = _prefs.GetBoolean(ProgressVisibility.PreferenceKey, ProgressVisibility.DefaultShowUnopened);
        // 1.0.22 及更早版本默认开启且每次保存都会把 true 写回。schema<2 时执行一次迁移，
        // 尊重用户本次升级后的主动选择：之后只在用户自己打开设置开关时启用。
        var prefSchema = _prefs.GetInt("pref_schema", 0);
        if (prefSchema < PrefSchemaCurrent)
        {
            _autoUpdateEnabled = false;
            _prefs.Edit()!.PutBoolean("auto_update", false)!.PutInt("pref_schema", PrefSchemaCurrent)!.Apply();
        }
        else
        {
            _autoUpdateEnabled = _prefs.GetBoolean("auto_update", false);
        }
        RefreshMotionPolicy();
        UiKit.HapticsEnabled = _hapticsEnabled;
        // 按反馈要求：冷启动固定进入总览，不沿用上次停留的页面。
        // 仅外观滑块/主题触发的同进程配置重建一次回到设置页，避免把用户弹回总览。
        _page = _reopenSettingsAfterRecreate ? AppPage.Settings : AppPage.Overview;
        _reopenSettingsAfterRecreate = false;

        _layoutMode = ResolveShellLayout();
        Window?.SetBackgroundDrawable(new ColorDrawable(Palette.Bg));
        Window?.SetStatusBarColor(Palette.Bg);
        Window?.SetNavigationBarColor(Palette.Bg);

        _dataDirectory = Path.Combine(FilesDir!.AbsolutePath, "data");
        InitializeLocalBackgroundPath();
        _store = new ProfileStore(_dataDirectory, new AndroidSecretProtector());

        // S0/S1 启动帧：先铺底显示品牌首屏，再在后台读取本地数据（S2 骨架按需出现）。
        // v1.5: 窗口层不接收内容区 inset；业务根 _root 仍按系统栏/输入法加 padding。
        // 启动品牌层挂在 _windowRoot 上，既不改变业务页面的安全区布局，也不会被非对称的系统栏 padding 推离屏幕中心。
        _windowRoot = new FrameLayout(this);
        _windowRoot.SetBackgroundColor(Palette.Bg);
        _root = new FrameLayout(this);
        _root.SetBackgroundColor(Palette.Bg);
        _windowRoot.AddView(_root, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
        SetContentView(_windowRoot);
        ApplySystemBars();
        _root.SetOnApplyWindowInsetsListener(new InsetsListener(this));
        _root.LayoutChange += (_, _) =>
        {
            if (_modalScroll == null)
                return;
            _root.Post(() =>
            {
                UpdateModalMaxHeight();
                EnsureFocusedVisibleInModal();
            });
        };

        _root.Post(() => _ = BootAsync());
    }

    private bool ResolveLightTheme(string mode)
    {
        if (mode == "light")
            return true;
        if (mode == "dark")
            return false;
        var nightMask = Resources?.Configuration?.UiMode & UiMode.NightMask;
        return nightMask == UiMode.NightYes;
    }

    /// <summary>
    /// 让系统冷启动/闪屏与保存的主题一致：API 31+ 持久化应用级 night 模式，
    /// 配合 values / values-night 的 AppTheme 拆分，深色用户不再先闪浅色。
    /// </summary>
    private void SyncApplicationNightMode(string mode)
    {
        if (Build.VERSION.SdkInt < BuildVersionCodes.S)
            return;
        try
        {
            var manager = GetSystemService(UiModeService) as global::Android.App.UiModeManager;
            if (manager == null)
                return;
            var night = mode == "dark"
                ? (int)global::Android.App.UiNightMode.Yes
                : mode == "light"
                    ? (int)global::Android.App.UiNightMode.No
                    : (int)global::Android.App.UiNightMode.Auto;
            manager.SetApplicationNightMode(night);
        }
        catch
        {
            // 个别 ROM 不支持应用级 night 模式时退回代码内 SetTheme / 窗口底色
        }
    }

    private void ApplySystemBars()
    {
        Window?.SetStatusBarColor(Palette.Bg);
        Window?.SetNavigationBarColor(Palette.Bg);
        if (Window?.DecorView == null)
            return;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.R && Window?.InsetsController != null)
        {
            Window.InsetsController.SetSystemBarsAppearance(Palette.IsLight ? 24 : 0, 24);
        }
        else
        {
#pragma warning disable CA1422
            Window!.DecorView.SystemUiVisibility = (StatusBarVisibility)(Palette.IsLight ? 8192 : 0);
#pragma warning restore CA1422
        }
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        // 星铁云游戏在同一个 Activity 上临时切到横屏并隐藏系统栏；此时不能让业务壳因宽度档位变化而 Recreate，
        // 否则正在登录/排队的 WebView 会被销毁。关闭云窗恢复竖屏后，_layoutMode 仍是原值，尺寸相同则无需重建。
        if (LayoutForWidth(newConfig.ScreenWidthDp) != _layoutMode)
        {
            Recreate();
            return;
        }
        if (_themeMode == "system" && ResolveLightTheme("system") != Palette.IsLight)
            Recreate();
    }

    protected override void OnResume()
    {
        base.OnResume();
        AppDiagnostics.SetForeground(true);
        if (_aurora != null)
            _aurora.AppActive = true;
        RefreshMotionPolicy();
        UiKit.HapticsEnabled = _hapticsEnabled;
        ResumePendingInstall();
        // 回前台不刷新资源/活动/战绩；只做提醒调度、通知跳转与权限状态同步。
        OnAppForegroundForReminders();
        if (_autoUpdateEnabled)
            _ = CheckForUpdatesAsync(manual: false);
    }

    protected override void OnPause()
    {
        AppDiagnostics.SetForeground(false);
        if (_aurora != null)
            _aurora.AppActive = false;
        base.OnPause();
    }

    /// <summary>系统内存压力回调：及时释放活动图标内存缓存，并停掉极光背景持续动画。</summary>
    public override void OnTrimMemory(TrimMemory level)
    {
        base.OnTrimMemory(level);
        var value = (int)level;
        if (value >= 15)
            ActivityIconView.TrimMemory(true);
        else if (value > 0)
            ActivityIconView.TrimMemory(false);
        if (value >= 10)
        {
            _memoryPressure = true;
            SyncAuroraState();
        }
        AppDiagnostics.Log($"[memory] OnTrimMemory level={level}({value}) memoryPressure={_memoryPressure}");
    }

    public override void OnLowMemory()
    {
        base.OnLowMemory();
        ActivityIconView.TrimMemory(true);
        _memoryPressure = true;
        SyncAuroraState();
        AppDiagnostics.Log("[memory] OnLowMemory");
    }

    protected override void OnDestroy()
    {
        AppDiagnostics.SetForeground(false);
        _downloadCts?.Cancel();
        _infoCts?.Cancel();
        _infoGeneration++;
        _validationCts?.Cancel();
        _validationGeneration++;
        _gachaGeneration++;
        _wuwaCloudSession?.Dispose();
        _wuwaCloudSession = null;
        _gachaCts?.Cancel();
        _gachaCts?.Dispose();
        _gachaCts = null;
        _stripTokenSeq++;
        _stripTokens.Clear();
        _stripShown.Clear();
        _toastGeneration++;
        AnimatorUtil.CancelAll();
        AnimatorUtil.CancelView(_toast);
        if (_launchView != null)
            _launchView.StopAnimators();
        base.OnDestroy();
    }

    private async Task OnStartupAsync()
    {
        await Task.Delay(80);
        if (_autoUpdateEnabled)
            _ = CheckForUpdatesAsync(manual: false);
        if (_profile.Accounts.Count == 0)
        {
            SetStatus("就绪 · 还没有账号，可在社区页添加");
            UpdateStatusBar();
            RenderPage();
            TryResumeInterruptedWuwaImport();
            return;
        }

        // 启动时的网络工作分两类且范围明确：
        // 1) 只有用户显式开启了启动自动签到，才校验将被签到的已选账号；完成/冷却账号不请求。
        // 2) 资源刷新只针对当前可见页面与已勾选角色；没有可见数据面板的页面不发资源请求。
        // 默认不自动签到的普通启动只做 2)，不再全量 ValidateAll，也不刷新任何战绩；
        // 且「打开 App 自动刷新」默认关闭，因此默认冷启动只读本地缓存，不校验登录态、不请求任何游戏平台接口。
        var autoSigninOn = _profile.Settings.AutoCheckinOnStartup;
        var snapshot = _todayCheckins.LoadToday();
        var now = DateTimeOffset.Now;
        var dueCandidates = autoSigninOn
            ? _profile.Accounts
                .Where(a => a.Roles.Any(r => r.Selected))
                .Where(a => !IsAccountCompletedToday(a, snapshot))
                .Where(a => !_refreshHealth.IsCoolingDown(a.Id, now))
                .ToList()
            : new List<AccountRecord>();

        if (autoSigninOn && dueCandidates.Count > 0)
        {
            SetStatus("正在恢复上次的登录状态…");
            UpdateStatusBar();
            await ValidateAccountsAsync(dueCandidates, silent: true);
            if (_validationNotice is "timeout" or "offline")
            {
                SetStatus(_validationNotice == "offline"
                    ? "当前离线 · 已显示本地数据，已跳过自动签到"
                    : "校验超时 · 当前显示上次缓存状态，已跳过自动签到");
                UpdateStatusBar();
                return;
            }

            var refreshed = _todayCheckins.LoadToday();
            var due = dueCandidates
                .Where(account => !IsAccountCompletedToday(account, refreshed))
                .Where(account => !_refreshHealth.IsCoolingDown(account.Id, DateTimeOffset.Now))
                .ToList();
            if (due.Count > 0)
            {
                await RunCheckinAsync(due, "启动自动签到", null);
            }
            else
            {
                var waiting = dueCandidates.Count(account => _refreshHealth.IsCoolingDown(account.Id, DateTimeOffset.Now));
                SetStatus(waiting > 0
                    ? $"自动签到已跳过：{waiting} 个账号处于平台验证或登录失效冷却，请手动处理"
                    : $"今日签到已完成 · {DateTime.Now:HH:mm}");
                UpdateStatusBar();
                RenderPage();
            }
        }
        else if (autoSigninOn)
        {
            var waiting = _profile.Accounts.Count(a => a.Roles.Any(r => r.Selected) && _refreshHealth.IsCoolingDown(a.Id, now));
            SetStatus(waiting > 0
                ? $"自动签到已跳过：{waiting} 个账号处于平台验证或登录失效冷却，请手动处理"
                : $"就绪 · 无需自动签到 · {DateTime.Now:HH:mm}");
            UpdateStatusBar();
            RenderPage();
        }
        else
        {
            SetStatus($"就绪 · {DateTime.Now:HH:mm}");
            UpdateStatusBar();
        }

        // 只有当前页面真实展示资源且用户显式开启「打开 App 自动刷新」时才执行一次可见/选中范围读取。
        await AutoRefreshVisibleInfoOnStartupAsync();
        TryResumeInterruptedWuwaImport();
    }

    private bool IsAccountCompletedToday(
        AccountRecord account,
        Dictionary<string, TodayAccountRecord>? snapshot = null)
    {
        snapshot ??= _todayCheckins.LoadToday();
        snapshot.TryGetValue(account.Id, out var record);
        return TodayCheckinStore.IsAccountCompleteToday(account, record, out _, out _);
    }

    private bool AreAllSelectedGamesCompletedToday()
    {
        if (_profile.Accounts.Count == 0)
            return false;
        var snapshot = _todayCheckins.LoadToday();
        return _profile.Accounts.All(account => IsAccountCompletedToday(account, snapshot));
    }

    // ---------------- 外壳 ----------------
    // 自适应壳层（侧栏 / 轨道 / 抽屉 / 顶栏 / 底栏 / 启动）见 MainActivity.Shell.cs。

    private static string WeekName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    private static Community? CommunityForPage(AppPage page) => page switch
    {
        AppPage.MiHoYo => Community.MiHoYo,
        AppPage.Kuro => Community.Kuro,
        AppPage.Skland => Community.Skland,
        AppPage.Netease => Community.Netease,
        _ => null,
    };

    private static AppPage PageForCommunity(Community community) => community switch
    {
        Community.MiHoYo => AppPage.MiHoYo,
        Community.Kuro => AppPage.Kuro,
        Community.Skland => AppPage.Skland,
        _ => AppPage.Netease,
    };

    private void SelectPage(AppPage page)
    {
        if (_pageScroll != null)
            _scrollPositions[_page] = _pageScroll.ScrollY;
        // 每次进入抽卡页按当前所选游戏的本机记录决定先看读取还是结果；停留在页内时保留用户手选的页签。
        if (page == AppPage.Gacha && _page != AppPage.Gacha)
            _gachaInfoTab = GachaDefaultInfoTab(_gachaGame);
        _page = page;
        _resultFilter = ResultFilter.All;
        if (page != AppPage.Gacha)
        {
            // 分享链接含短期凭据：只在抽卡页存活于内存，离开即清空。
            _gachaLinkInput = string.Empty;
            _gachaProgressText = string.Empty;
        }
        _prefs.Edit()!.PutString("page", _page.ToString())!.Apply();
        if (page == AppPage.Skland)
            _deviceIds.WarmUp();
        CloseDrawerImmediate();
        RebuildNav();
        RenderPage(animate: _motionEnabled);
        // 侧栏/抽屉切页后再次确保抽屉收起（含动画/遮罩残留）。
        CloseDrawerImmediate();
        // 切页只展示已有独立缓存，不发网络请求；资源/战绩分别由各自的手动刷新触发。
    }

    private void SetStatus(string text)
    {
        _statusText = text;
        if (_appbar != null)
            UpdateStatusBar();
    }

    private void UpdateStatusBar()
    {
        if (_appbar == null)
            return;
        UpdateAppbar();
        UpdateSidebarStatus();
        UpdateSlowStrip();
        UpdateValidationProgress();
        SyncAuroraState();
    }

    /// <summary>TS01 Toast：单实例胶囊，入场 200ms（alpha + 上移 8dp）→ 停留 2.2s → 退场 160ms；低端/关闭按三档降级。</summary>
    private void ShowToast(string text)
    {
        if (_toast != null)
        {
            AnimatorUtil.CancelView(_toast);
            if (ReferenceEquals(_toast.Parent, _root))
                _root.RemoveView(_toast);
            _toast = null;
        }

        var generation = ++_toastGeneration;
        var toast = UiKit.Text(this, text, 13f, Palette.Text, bold: true);
        toast.SetPadding(UiKit.Dp(16), UiKit.Dp(10), UiKit.Dp(16), UiKit.Dp(10));
        toast.Gravity = GravityFlags.Center;
        var bg = UiKit.Gradient(Palette.ToastStart, Palette.ToastEnd, 999,
            Palette.AccentTint(90), 1);
        toast.Background = bg;
        toast.Elevation = UiKit.Dpf(8);
        toast.Alpha = 0f;
        var dockShowing = _dock != null && _dock.Visibility == ViewStates.Visible;
        var lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal,
            BottomMargin = UiKit.Dp(dockShowing ? 86 : 40),
            LeftMargin = UiKit.Dp(16),
            RightMargin = UiKit.Dp(16),
        };
        _root.AddView(toast, lp);
        _toast = toast;

        if (!UiKit.MotionEnabled)
        {
            toast.Alpha = 1f;
            toast.TranslationY = 0f;
        }
        else if (UiKit.LowEndDevice)
        {
            toast.Alpha = 0f;
            toast.TranslationY = 0f;
            AnimatorUtil.FadeTo(toast, 1f, 100, 100);
        }
        else
        {
            toast.TranslationY = UiKit.Dpf(8);
            AnimatorUtil.CancelView(toast);
            toast.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(200)
                .SetInterpolator(AnimatorUtil.Decel1).Start();
        }

        toast.PostDelayed(() =>
        {
            if (IsDestroyed || generation != _toastGeneration || _toast != toast)
                return;
            if (!UiKit.MotionEnabled)
            {
                RemoveToast(toast, generation);
                return;
            }

            var exitMs = UiKit.LowEndDevice ? 100 : 160;
            AnimatorUtil.CancelView(toast);
            try
            {
                var anim = toast.Animate()?.Alpha(0f);
                if (!UiKit.LowEndDevice)
                    anim = anim?.TranslationY(UiKit.Dpf(6));
                anim?.SetDuration(exitMs).SetInterpolator(AnimatorUtil.Decel1).Start();
            }
            catch
            {
                // 视图已分离
            }

            toast.PostDelayed(() => RemoveToast(toast, generation), exitMs);
        }, 2200);
    }

    private void RemoveToast(View toast, int generation)
    {
        if (generation != _toastGeneration || _toast != toast || _root == null)
            return;
        AnimatorUtil.CancelView(toast);
        if (ReferenceEquals(toast.Parent, _root))
            _root.RemoveView(toast);
        _toast = null;
    }

    /// <summary>ER02 顶部提示条显隐：入场 180ms（alpha + 上移 4dp），退场 140ms 淡出后一次收起；低端/关闭降级。</summary>
    private void SetNoticeStripVisible(View? strip, bool visible)
    {
        if (strip == null)
            return;
        if (visible)
        {
            // 已在显示/淡入中：不重复从头播淡入，避免校验进度等高频刷新时提示条闪烁。
            if (strip.Visibility == ViewStates.Visible
                && (_stripShown.Contains(strip) || strip.Alpha >= 0.99f))
                return;
            _stripShown.Add(strip);
            var token = ++_stripTokenSeq;
            _stripTokens[strip] = token;
            strip.Visibility = ViewStates.Visible;
            AnimatorUtil.FadeIn(strip, 180, 4f, 100);
            return;
        }

        _stripShown.Remove(strip);
        if (strip.Visibility != ViewStates.Visible)
            return;
        var hideToken = ++_stripTokenSeq;
        _stripTokens[strip] = hideToken;
        AnimatorUtil.CancelView(strip);
        if (!UiKit.MotionEnabled)
        {
            strip.Visibility = ViewStates.Gone;
            strip.Alpha = 1f;
            strip.TranslationY = 0f;
            return;
        }

        var duration = AnimatorUtil.Ms(140, 100);
        try
        {
            strip.Animate()?.Alpha(0f).SetDuration(duration).SetInterpolator(AnimatorUtil.Decel1).Start();
        }
        catch
        {
            // 视图已分离
        }

        strip.PostDelayed(() =>
        {
            if (IsDestroyed || !_stripTokens.TryGetValue(strip, out var current) || current != hideToken)
                return;
            AnimatorUtil.CancelView(strip);
            strip.Visibility = ViewStates.Gone;
            strip.Alpha = 1f;
            strip.TranslationY = 0f;
        }, duration);
    }

    // ---------------- 弹窗框架 ----------------

    private void OpenModal(Action<LinearLayout> builder, Action? onClose = null, int maxWidthDp = 420)
    {
        UiKit.HideSoftKeyboard(this);
        var sheet = _layoutMode == ShellLayout.Compact;
        _modalIsSheet = sheet;
        _modalCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var cardBg = new GradientDrawable();
        cardBg.SetColor(Palette.Surface);
        var radius = UiKit.Dpf(20);
        if (sheet)
        {
            // Compact 底部弹层：仅上方圆角，贴底显示；内容统一放进内部滚动容器。
            cardBg.SetCornerRadii(new float[] { radius, radius, radius, radius, 0, 0, 0, 0 });
        }
        else
        {
            cardBg.SetCornerRadius(radius);
        }

        cardBg.SetStroke(Math.Max(1, UiKit.Dp(1)), Palette.AccentTint(72));
        _modalCard.Background = cardBg;
        _modalCard.Clickable = true;
        _modalCard.Elevation = UiKit.Dpf(16);

        if (sheet)
        {
            var grabber = new View(this);
            grabber.Background = UiKit.RoundRect(Palette.LineStrong, 999);
            var grabLp = new LinearLayout.LayoutParams(UiKit.Dp(34), UiKit.Dp(4))
            {
                Gravity = GravityFlags.CenterHorizontal,
                BottomMargin = UiKit.Dp(12),
            };
            _modalCard.AddView(grabber, grabLp);
        }

        _modalScroll = new MaxHeightScrollView(this)
        {
            VerticalScrollBarEnabled = false,
            FillViewport = false,
        };
        _modalContent = new LinearLayout(this) { Orientation = Orientation.Vertical };
        if (sheet)
            _modalContent.SetPadding(UiKit.Dp(16), 0, UiKit.Dp(16), UiKit.Dp(18));
        else
            _modalContent.SetPadding(UiKit.Dp(18), UiKit.Dp(16), UiKit.Dp(18), UiKit.Dp(16));
        _modalScroll.AddView(_modalContent, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        _modalCard.AddView(_modalScroll, new LinearLayout.LayoutParams(
            ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        builder(_modalContent);
        _onModalClose = onClose;
        _modalGeneration++;
        // 关闭旧弹层后立刻打开新弹层（更新弹窗 → 下载进度、失败弹窗 → 重试下载）时，
        // 先取消旧遮罩上仍在跑的淡出动画，避免它继续把新弹层遮罩拉到透明。
        _modalOverlay.Animate()?.Cancel();
        _modalOverlay.RemoveAllViews();
        _modalOverlay.Alpha = 1f;

        FrameLayout.LayoutParams lp;
        if (sheet)
        {
            lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                Gravity = GravityFlags.Bottom,
            };
        }
        else
        {
            var maxWidth = UiKit.Dp(maxWidthDp);
            var screenWidth = Resources?.DisplayMetrics == null
                ? maxWidth + UiKit.Dp(48)
                : Resources.DisplayMetrics.WidthPixels;
            var width = Math.Min(maxWidth, Math.Max(UiKit.Dp(280), screenWidth - UiKit.Dp(48)));
            lp = new FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.WrapContent)
            {
                Gravity = GravityFlags.Center,
            };
        }

        _modalOverlay.AddView(_modalCard, lp);
        _modalOverlay.Visibility = ViewStates.Visible;
        UpdateDock();
        UpdateModalMaxHeight();
        _root.Post(() =>
        {
            UpdateModalMaxHeight();
            EnsureFocusedVisibleInModal();
        });
        if (_motionEnabled && UiKit.MotionEnabled)
        {
            _modalOverlay.Alpha = 0f;
            _modalCard.Alpha = 0f;
            if (sheet)
            {
                _modalCard.TranslationY = UiKit.Dpf(26);
                _modalCard.ScaleX = 1f;
                _modalCard.ScaleY = 1f;
            }
            else
            {
                _modalCard.TranslationY = UiKit.Dpf(14);
                _modalCard.ScaleX = 0.92f;
                _modalCard.ScaleY = 0.92f;
            }

            _modalOverlay.Animate()?.Alpha(1f).SetDuration(180)
                .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f)).Start();
            var cardAnim = _modalCard.Animate()?.Alpha(1f).TranslationY(0).SetDuration(280);
            if (sheet)
            {
                cardAnim?.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f)).Start();
            }
            else
            {
                cardAnim?.ScaleX(1f).ScaleY(1f)
                    .SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.15f)).Start();
            }
        }
        else
        {
            _modalCard.Alpha = 1f;
            _modalCard.TranslationY = 0;
            _modalCard.ScaleX = 1f;
            _modalCard.ScaleY = 1f;
        }
    }

    private void CloseModal()
    {
        if (_modalOverlay.Visibility != ViewStates.Visible)
            return;
        UiKit.HideSoftKeyboard(this);
        var generation = ++_modalGeneration;
        var card = _modalCard;
        _modalCard = null;
        _modalScroll = null;
        _modalContent = null;
        var callback = _onModalClose;
        _onModalClose = null;
        callback?.Invoke();
        if (_motionEnabled && UiKit.MotionEnabled && card != null)
        {
            _modalOverlay.Animate()?.Alpha(0f).SetDuration(160)
                .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            if (_modalIsSheet)
            {
                card.Animate()?.Alpha(0f).TranslationY(UiKit.Dpf(24)).SetDuration(160)
                    .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            }
            else
            {
                card.Animate()?.Alpha(0f).ScaleX(0.96f).ScaleY(0.96f).SetDuration(160)
                    .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            }

            _modalOverlay.PostDelayed(() =>
            {
                if (generation == _modalGeneration && _modalCard == null)
                {
                    _modalOverlay.Visibility = ViewStates.Gone;
                    _modalOverlay.RemoveAllViews();
                    _modalOverlay.Alpha = 1f;
                    UpdateDock();
                }
            }, 170);
        }
        else
        {
            _modalOverlay.Visibility = ViewStates.Gone;
            _modalOverlay.RemoveAllViews();
            UpdateDock();
        }
    }

    private void CloseModalSilently()
    {
        _modalGeneration++;
        _modalOverlay.Visibility = ViewStates.Gone;
        _modalOverlay.RemoveAllViews();
        _modalOverlay.Alpha = 1f;
        _modalCard = null;
        _modalScroll = null;
        _modalContent = null;
        _modalIsSheet = false;
        _onModalClose = null;
        UpdateDock();
    }

    /// <summary>弹层最大高度：不超过可视区（已扣除系统栏 / 安全区 / 软键盘），内容在内部滚动。</summary>
    private int GetVisibleContentHeight()
    {
        if (_root != null)
        {
            var height = _root.Height - _root.PaddingTop - _root.PaddingBottom;
            if (height > 0)
                return height;
            var metrics = Resources?.DisplayMetrics;
            return metrics == null
                ? UiKit.Dp(480)
                : Math.Max(UiKit.Dp(160), metrics.HeightPixels - _root.PaddingTop - _root.PaddingBottom);
        }

        var fallback = Resources?.DisplayMetrics;
        return fallback == null ? UiKit.Dp(480) : fallback.HeightPixels;
    }

    private void UpdateModalMaxHeight()
    {
        if (_modalScroll == null)
            return;
        var visible = GetVisibleContentHeight();
        var gap = UiKit.Dp(_modalIsSheet ? 24 : 32);
        var grabber = _modalIsSheet ? UiKit.Dp(16) : 0;
        var max = Math.Max(UiKit.Dp(160), visible - gap - grabber);
        if (_modalScroll.MaxHeight != max)
        {
            _modalScroll.MaxHeight = max;
            _modalScroll.RequestLayout();
        }
    }

    private void OnRootInsetsChanged()
    {
        if (_root == null)
            return;
        _root.Post(() =>
        {
            UpdateModalMaxHeight();
            _root.Post(EnsureFocusedVisibleInModal);
        });
    }

    /// <summary>软键盘弹出 / 弹层高度变化后，把当前聚焦的输入框滚回可见区。</summary>
    private void EnsureFocusedVisibleInModal()
    {
        if (_modalScroll == null)
            return;
        var focused = CurrentFocus;
        if (focused == null || !IsDescendantOf(focused, _modalScroll))
            return;
        var viewport = _modalScroll.Height;
        if (viewport <= 0)
            return;
        var rect = new Rect();
        focused.GetDrawingRect(rect);
        _modalScroll.OffsetDescendantRectToMyCoords(focused, rect);
        var margin = UiKit.Dp(12);
        var targetY = _modalScroll.ScrollY;
        if (rect.Bottom > targetY + viewport - margin)
            targetY = rect.Bottom - viewport + margin;
        else if (rect.Top < targetY + margin)
            targetY = rect.Top - margin;
        targetY = Math.Max(0, targetY);
        if (targetY == _modalScroll.ScrollY)
            return;
        if (_motionEnabled && UiKit.MotionEnabled)
            _modalScroll.SmoothScrollTo(0, targetY);
        else
            _modalScroll.ScrollTo(0, targetY);
    }

    private static bool IsDescendantOf(View view, ViewGroup ancestor)
    {
        var parent = view.Parent as View;
        while (parent != null)
        {
            if (ReferenceEquals(parent, ancestor))
                return true;
            parent = parent.Parent as View;
        }

        return false;
    }

    public override void OnBackPressed()
    {
        if (_modalOverlay.Visibility == ViewStates.Visible)
        {
            CloseModal();
            return;
        }

        if (_drawerOpen)
        {
            CloseDrawer();
            return;
        }

        base.OnBackPressed();
    }

    private void PersistPrefs()
    {
        _prefs.Edit()!
            .PutBoolean("motion", _motionEnabled)
            .PutBoolean("haptics", _hapticsEnabled)
            .PutBoolean("completion_notice", _completionNotice)!
            .PutBoolean(ProgressVisibility.PreferenceKey, _showUnopenedActivities)!
            .PutBoolean("auto_update", _autoUpdateEnabled)!
            .PutInt("pref_schema", PrefSchemaCurrent)!
            .PutString("theme", _themeMode)!
            .PutString("role_layout", _roleLayout)!
            .PutInt("panel_opacity", _panelOpacityPercent)!
            .PutInt("backdrop_softness", _backdropSoftnessPercent)!
            .PutString("page", _page.ToString())!
            .Apply();
    }

    private void ApplyMotionSetting()
    {
        RefreshMotionPolicy();
        UiKit.HapticsEnabled = _hapticsEnabled;
        if (_aurora != null)
            _aurora.MotionEnabled = _motionEnabled;
        if (_pulseView != null)
            _pulseView.MotionEnabled = _motionEnabled;
        if (_overviewCachePulse != null && !ReferenceEquals(_overviewCachePulse, _pulseView))
            _overviewCachePulse.MotionEnabled = _motionEnabled;
        _emptyArt?.SetMotion(_motionEnabled);
        if (_launchView != null)
            _launchView.SetMotion(_motionEnabled);
        PersistPrefs();
        if (_appbar != null)
            UpdateStatusBar();
    }

    /// <summary>
    /// Motion v3 档位解析：读取系统动画倍率与省电模式；用户关闭或系统动画=0 → Off，低内存 → LowEnd，
    /// 省电/系统调快 → Reduced（仅 100ms 透明度），其余 Full。UiKit.MotionEnabled 仅表示完整档，
    /// 让旧的装饰循环自动静止；新 token 路径读取 MotionMode 以保留必要的反馈。
    /// </summary>
    private void RefreshMotionPolicy()
    {
        var scale = 1f;
        var powerSave = false;
        try
        {
            scale = global::Android.Provider.Settings.Global.GetFloat(
                ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f);
        }
        catch { scale = 1f; }
        try
        {
            powerSave = (GetSystemService(PowerService) as PowerManager)?.IsPowerSaveMode ?? false;
        }
        catch { powerSave = false; }
        UiKit.MotionMode = MotionSpec.Resolve(_motionEnabled, scale, _lowRamDevice, powerSave);
        UiKit.MotionEnabled = UiKit.MotionMode == MotionPolicy.Full;
    }

    private void ApplyThemeMode(string mode)
    {
        _themeMode = mode;
        _prefs.Edit()!.PutString("theme", mode)!.PutString("page", _page.ToString())!.Apply();
        SyncApplicationNightMode(mode);
        ApplyShellTheme();
        _reopenSettingsAfterRecreate = true;
        Recreate();
    }

    private sealed class InsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private readonly MainActivity _activity;

        public InsetsListener(MainActivity activity) => _activity = activity;

        public WindowInsets? OnApplyWindowInsets(View? v, WindowInsets? insets)
        {
            if (v != null && insets != null)
            {
#pragma warning disable CA1422
                int top = insets.SystemWindowInsetTop;
                int bottom = insets.SystemWindowInsetBottom;
#pragma warning restore CA1422
                if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                {
                    try
                    {
#pragma warning disable CA1416
                        var ime = insets.GetInsets(WindowInsets.Type.Ime());
#pragma warning restore CA1416
                        bottom = Math.Max(bottom, ime.Bottom);
                    }
                    catch
                    {
                        // IME insets 不可用时退回系统栏 inset
                    }
                }

                v.SetPadding(0, top, 0, bottom);
                _activity.OnRootInsetsChanged();
            }

            return insets;
        }
    }
}

/// <summary>带滚动回调的 ScrollView，用于结果自动跟随。</summary>
public sealed class PageScrollView : ScrollView
{
    public event Action<int, int>? Scrolled;

    public PageScrollView(Context context) : base(context)
    {
    }

    protected override void OnScrollChanged(int l, int t, int oldl, int oldt)
    {
        base.OnScrollChanged(l, t, oldl, oldt);
        Scrolled?.Invoke(t, oldt);
    }
}
