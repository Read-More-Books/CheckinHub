using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Content.PM;
using Android.Graphics;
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
    WindowSoftInputMode = SoftInput.AdjustResize)]
public partial class MainActivity : Activity
{
    private static readonly AppPage[] NavOrder =
    {
        AppPage.Overview, AppPage.MiHoYo, AppPage.Kuro, AppPage.Skland, AppPage.Netease, AppPage.Records, AppPage.Settings,
    };

    private ProfileStore _store = null!;
    private AppProfile _profile = null!;
    private AdapterRegistry _registry = null!;
    private CheckinService _checkinService = null!;
    private AndroidSklandDeviceIdProvider _deviceIds = null!;
    private NeteaseAndroidExchange _neteaseExchange = null!;
    private HistoryStore _history = null!;
    private ISharedPreferences _prefs = null!;

    private readonly Dictionary<string, SessionState> _sessionState = new();
    private readonly HashSet<string> _collapsed = new();
    private readonly Dictionary<AppPage, int> _scrollPositions = new();

    private bool _motionEnabled = true;
    private bool _completionNotice = true;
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

    private FrameLayout _root = null!;
    private AuroraBackgroundView _aurora = null!;
    private LinearLayout _mainColumn = null!;
    private HorizontalScrollView _navScroll = null!;
    private LinearLayout _navRow = null!;
    private FrameLayout _pageHost = null!;
    private TextView _statusLabel = null!;
    private TextView _statusRight = null!;
    private FrameLayout _modalOverlay = null!;
    private LinearLayout? _modalCard;
    private Action? _onModalClose;
    private int _modalGeneration;
    private View? _toast;

    private PageScrollView? _pageScroll;
    private PulseDeckView? _pulseView;
    private readonly Dictionary<AppPage, NavItemView> _navItems = new();
    private FrameLayout _navHolder = null!;
    private View _navIndicator = null!;
    private AppPage _lastNavPage = AppPage.Overview;
    private bool _indicatorInitialized;
    private string _themeMode = "system";
    private string _roleLayout = "a";
    private bool _hapticsEnabled = true;
    private bool _autoUpdateEnabled = true;
    private bool _entranceAnimate;

    private bool IsBusy => _validating || _running;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        UiKit.Init(this);
        _prefs = GetSharedPreferences("checkinhub", FileCreationMode.Private)!;
        _themeMode = _prefs.GetString("theme", "system") ?? "system";
        _roleLayout = _prefs.GetString("role_layout", "a") == "b" ? "b" : "a";
        Palette.SetTheme(ResolveLightTheme(_themeMode));
        _motionEnabled = _prefs.GetBoolean("motion", true);
        _hapticsEnabled = _prefs.GetBoolean("haptics", true);
        _completionNotice = _prefs.GetBoolean("completion_notice", true);
        _autoUpdateEnabled = _prefs.GetBoolean("auto_update", true);
        UiKit.MotionEnabled = _motionEnabled;
        UiKit.HapticsEnabled = _hapticsEnabled;
        if (Enum.TryParse<AppPage>(_prefs.GetString("page", null), out var savedPage))
            _page = savedPage;
        _lastNavPage = _page;

        Window?.SetStatusBarColor(Palette.Bg);
        Window?.SetNavigationBarColor(Palette.Bg);

        _dataDirectory = Path.Combine(FilesDir!.AbsolutePath, "data");
        _store = new ProfileStore(_dataDirectory, new AndroidSecretProtector());
        _profile = _store.Load();
        _deviceIds = new AndroidSklandDeviceIdProvider(_dataDirectory);
        _neteaseExchange = new NeteaseAndroidExchange(this);
        NeteaseAdapter.SignedLoginExchange = _neteaseExchange.ExchangeAsync;
        NeteaseAdapter.SignedQrExchange = _neteaseExchange.ExchangeQrAsync;
        var miHoYoAdapter = new MiHoYoAdapter(() => _profile.Settings.DeviceId)
        {
            CaptchaSolver = SolveMiHoYoCaptchaAsync,
        };
        _registry = new AdapterRegistry(new ICommunityAdapter[]
        {
            miHoYoAdapter,
            new KuroAdapter(),
            new SklandAdapter(_deviceIds),
            new NeteaseAdapter(),
        });
        _checkinService = new CheckinService(_registry);
        _history = new HistoryStore(_dataDirectory);

        BuildShell();
        SetContentView(_root);
        ApplySystemBars();
        _root.SetOnApplyWindowInsetsListener(new InsetsListener(this));
        RebuildNav();
        RenderPage(animate: _motionEnabled);
        UpdateStatusBar();

        _root.Post(() => _ = OnStartupAsync());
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
        if (_themeMode == "system" && ResolveLightTheme("system") != Palette.IsLight)
            Recreate();
    }

    protected override void OnResume()
    {
        base.OnResume();
        UiKit.MotionEnabled = _motionEnabled;
        UiKit.HapticsEnabled = _hapticsEnabled;
        ResumePendingInstall();
    }

    protected override void OnDestroy()
    {
        _downloadCts?.Cancel();
        base.OnDestroy();
    }

    private async Task OnStartupAsync()
    {
        await Task.Delay(80);
        if (_autoUpdateEnabled)
            _ = CheckForUpdatesAsync(manual: false);
        if (_profile.Accounts.Count > 0)
        {
            SetStatus("正在恢复上次的登录状态…");
            await ValidateAllAsync(silent: true);
            if (_profile.Settings.AutoCheckinOnStartup && _profile.Accounts.Count > 0)
                await RunCheckinAsync(_profile.Accounts.ToList(), "全部社区", null);
        }
        else
        {
            SetStatus("就绪 · 还没有账号，可在社区页添加");
        }
    }

    // ---------------- 外壳 ----------------

    private void BuildShell()
    {
        _root = new FrameLayout(this);
        _root.SetBackgroundColor(Palette.Bg);

        _aurora = new AuroraBackgroundView(this) { MotionEnabled = _motionEnabled };
        _root.AddView(_aurora, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        _mainColumn = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _root.AddView(_mainColumn, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        // 品牌顶栏
        var topBar = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
        };
        topBar.SetGravity(GravityFlags.CenterVertical);
        topBar.SetPadding(UiKit.Dp(16), UiKit.Dp(4), UiKit.Dp(16), UiKit.Dp(2));
        var logo = new ImageView(this);
        logo.SetImageResource(Resource.Drawable.app_icon);
        logo.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28));
        topBar.AddView(logo);

        var brand = UiKit.Text(this, string.Empty, 16f, Palette.Text, bold: true);
        var brandSpan = new SpannableString("CheckinHub");
        brandSpan.SetSpan(new ForegroundColorSpan(Palette.Accent), 7, 10, SpanTypes.ExclusiveExclusive);
        brand.TextFormatted = brandSpan;
        brand.SetPadding(UiKit.Dp(9), 0, 0, 0);
        topBar.AddView(brand);

        var tagline = UiKit.Text(this, "多社区签到 · Aurora", 11f, Palette.Text3);
        tagline.SetPadding(UiKit.Dp(8), UiKit.Dp(3), 0, 0);
        topBar.AddView(tagline);

        var spacer = new View(this);
        topBar.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));

        var now = DateTimeOffset.Now;
        var date = UiKit.Text(this, $"{now.Month}月{now.Day}日 {WeekName(now.DayOfWeek)}", 11f, Palette.Text4, mono: true);
        topBar.AddView(date);
        _mainColumn.AddView(topBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(48)));

        // 导航条（移动端的侧栏替代：横向滑动胶囊 + 左侧亮条 + 底部滑动指示器 + 数量）
        _navScroll = new HorizontalScrollView(this)
        {
            HorizontalScrollBarEnabled = false,
            FillViewport = false,
        };
        _navHolder = new FrameLayout(this);
        _navRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _navRow.SetPadding(UiKit.Dp(10), UiKit.Dp(2), UiKit.Dp(10), UiKit.Dp(4));
        _navHolder.AddView(_navRow, new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent));
        _navIndicator = new View(this);
        _navIndicator.Background = UiKit.Gradient(Palette.Accent2, Palette.Accent, 999);
        var indLp = new FrameLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(3))
        {
            Gravity = GravityFlags.Bottom | GravityFlags.Left,
            LeftMargin = 0,
            BottomMargin = UiKit.Dp(1),
        };
        _navHolder.AddView(_navIndicator, indLp);
        _navIndicator.Alpha = 0f;
        _navScroll.AddView(_navHolder, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.MatchParent));
        _mainColumn.AddView(_navScroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(50)));

        // 页面容器
        _pageHost = new FrameLayout(this);
        _mainColumn.AddView(_pageHost, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

        // 状态栏
        var statusBar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        statusBar.SetGravity(GravityFlags.CenterVertical);
        statusBar.SetPadding(UiKit.Dp(16), 0, UiKit.Dp(16), 0);
        statusBar.SetBackgroundColor(Palette.StatusBarBg);
        var statusIcon = UiKit.Icon(this, Resource.Drawable.ic_check_circle, 13, Palette.Accent);
        statusBar.AddView(statusIcon);
        _statusLabel = UiKit.Text(this, _statusText, 11.5f, Palette.Text3);
        _statusLabel.SetPadding(UiKit.Dp(6), 0, UiKit.Dp(8), 0);
        _statusLabel.Ellipsize = TextUtils.TruncateAt.End;
        statusBar.AddView(_statusLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _statusRight = UiKit.Text(this, string.Empty, 10.5f, Palette.Text4, mono: true);
        statusBar.AddView(_statusRight);
        _mainColumn.AddView(statusBar, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(30)));

        // 弹窗遮罩层与 Toast
        _modalOverlay = new FrameLayout(this);
        _modalOverlay.SetBackgroundColor(Palette.OverlayDim);
        _modalOverlay.Visibility = ViewStates.Gone;
        _modalOverlay.Click += (_, _) => CloseModal();
        _root.AddView(_modalOverlay, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
    }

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

    private void RebuildNav()
    {
        var animateIndicator = _indicatorInitialized && _lastNavPage != _page;
        _lastNavPage = _page;
        _navRow.RemoveAllViews();
        _navItems.Clear();
        foreach (var page in NavOrder)
        {
            if (page == AppPage.MiHoYo)
                AddNavLabel("社区");
            else if (page == AppPage.Records)
                AddNavLabel("工作台");

            var item = BuildNavItem(page);
            _navItems[page] = item;
            _navRow.AddView(item);
        }

        if (_navItems.TryGetValue(_page, out var active))
        {
            active.Post(() =>
            {
                var target = Math.Max(0, active.Left - UiKit.Dp(18));
                _navScroll.SmoothScrollTo(target, 0);
                PositionNavIndicator(active, animateIndicator && _motionEnabled);
            });
        }
    }

    private void PositionNavIndicator(NavItemView active, bool animate)
    {
        if (active.Width <= 0)
        {
            active.Post(() => PositionNavIndicator(active, false));
            return;
        }

        var targetX = active.Left + active.Width / 2f - UiKit.Dpf(10);
        _navIndicator.Alpha = 1f;
        if (!_indicatorInitialized || !animate || !_motionEnabled)
        {
            _navIndicator.TranslationX = targetX;
            _indicatorInitialized = true;
            return;
        }

        var from = _navIndicator.TranslationX;
        var animator = global::Android.Animation.ValueAnimator.OfFloat(from, targetX);
        animator.SetDuration(320);
        animator.SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.05f));
        animator.Update += (_, e) =>
        {
            _navIndicator.TranslationX = (float)(e.Animation?.AnimatedValue ?? targetX);
        };
        animator.Start();
        _indicatorInitialized = true;
    }

    private void AddNavLabel(string text)
    {
        var label = UiKit.Text(this, text, 10f, Palette.Text4);
        label.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(4), 0);
        label.Gravity = GravityFlags.CenterVertical;
        _navRow.AddView(label, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(40)));
    }

    private NavItemView BuildNavItem(AppPage page)
    {
        var active = page == _page;
        var community = CommunityForPage(page);
        int count;
        string title;
        if (community.HasValue)
        {
            count = _profile.Accounts.Count(a => a.Community == community.Value);
            title = community.Value.DisplayName();
        }
        else if (page == AppPage.Overview)
        {
            count = _profile.Accounts.Count;
            title = "总览";
        }
        else if (page == AppPage.Records)
        {
            count = -1;
            title = "签到记录";
        }
        else
        {
            count = -1;
            title = "设置";
        }

        var item = new NavItemView(this, page, title, count, active, _motionEnabled);
        if (community.HasValue)
            item.SetGameIcon(GameCatalog.RepresentativeKey(community.Value));
        else
            item.SetVectorIcon(page == AppPage.Overview ? Resource.Drawable.ic_overview
                : page == AppPage.Records ? Resource.Drawable.ic_history
                : Resource.Drawable.ic_settings);

        item.Click += (_, _) =>
        {
            UiKit.Haptic(item);
            if (_page != page)
                SelectPage(page);
        };
        return item;
    }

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
        _page = page;
        _resultFilter = ResultFilter.All;
        _prefs.Edit()!.PutString("page", _page.ToString())!.Apply();
        if (page == AppPage.Skland)
            _deviceIds.WarmUp();
        RebuildNav();
        RenderPage(animate: _motionEnabled);
    }

    private void SetStatus(string text)
    {
        _statusText = text;
        _statusLabel.Text = text;
    }

    private void UpdateStatusBar()
    {
        _statusLabel.Text = _statusText;
        _statusRight.Text = _lastValidationAt.HasValue
            ? $"上次校验 {_lastValidationAt.Value.LocalDateTime:HH:mm}"
            : string.Empty;
    }

    private void ShowToast(string text)
    {
        if (_toast != null)
        {
            _root.RemoveView(_toast);
            _toast = null;
        }

        var toast = UiKit.Text(this, text, 13f, Palette.Text, bold: true);
        toast.SetPadding(UiKit.Dp(16), UiKit.Dp(10), UiKit.Dp(16), UiKit.Dp(10));
        toast.Gravity = GravityFlags.Center;
        var bg = UiKit.Gradient(Palette.ToastStart, Palette.ToastEnd, 999,
            Palette.AccentTint(90), 1);
        toast.Background = bg;
        toast.Elevation = UiKit.Dpf(8);
        toast.Alpha = 0f;
        toast.TranslationY = UiKit.Dpf(12);
        var lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.Bottom | GravityFlags.CenterHorizontal,
            BottomMargin = UiKit.Dp(48),
            LeftMargin = UiKit.Dp(16),
            RightMargin = UiKit.Dp(16),
        };
        _root.AddView(toast, lp);
        _toast = toast;

        if (_motionEnabled && UiKit.MotionEnabled)
        {
            toast.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(280)
                .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f)).Start();
            toast.PostDelayed(() =>
            {
                if (_toast != toast)
                    return;
                toast.Animate()?.Alpha(0f).TranslationY(UiKit.Dpf(8)).SetDuration(240)
                    .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
                toast.PostDelayed(() =>
                {
                    if (_toast == toast)
                    {
                        _root.RemoveView(toast);
                        _toast = null;
                    }
                }, 250);
            }, 2800);
        }
        else
        {
            toast.Alpha = 1f;
            toast.TranslationY = 0f;
            toast.PostDelayed(() =>
            {
                if (_toast == toast)
                {
                    _root.RemoveView(toast);
                    _toast = null;
                }
            }, 2800);
        }
    }

    // ---------------- 弹窗框架 ----------------

    private void OpenModal(Action<LinearLayout> builder, Action? onClose = null)
    {
        UiKit.HideSoftKeyboard(this);
        _modalCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _modalCard.Background = UiKit.Gradient(Palette.ModalStart, Palette.ModalEnd, 16,
            Palette.AccentTint(107), 1);
        _modalCard.SetPadding(UiKit.Dp(18), UiKit.Dp(16), UiKit.Dp(18), UiKit.Dp(16));
        _modalCard.Clickable = true;
        _modalCard.Elevation = UiKit.Dpf(16);
        builder(_modalCard);
        _onModalClose = onClose;
        _modalGeneration++;
        _modalOverlay.RemoveAllViews();
        _modalOverlay.Alpha = 1f;
        var lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            Gravity = GravityFlags.Center,
            LeftMargin = UiKit.Dp(16),
            RightMargin = UiKit.Dp(16),
        };
        _modalOverlay.AddView(_modalCard, lp);
        _modalOverlay.Visibility = ViewStates.Visible;
        if (_motionEnabled && UiKit.MotionEnabled)
        {
            _modalOverlay.Alpha = 0f;
            _modalCard.Alpha = 0f;
            _modalCard.TranslationY = UiKit.Dpf(14);
            _modalCard.ScaleX = 0.92f;
            _modalCard.ScaleY = 0.92f;
            _modalOverlay.Animate()?.Alpha(1f).SetDuration(180)
                .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f)).Start();
            _modalCard.Animate()?.Alpha(1f).TranslationY(0).ScaleX(1f).ScaleY(1f).SetDuration(280)
                .SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.15f)).Start();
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
        var callback = _onModalClose;
        _onModalClose = null;
        callback?.Invoke();
        if (_motionEnabled && UiKit.MotionEnabled && card != null)
        {
            _modalOverlay.Animate()?.Alpha(0f).SetDuration(160)
                .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            card.Animate()?.Alpha(0f).ScaleX(0.96f).ScaleY(0.96f).SetDuration(160)
                .SetInterpolator(new global::Android.Views.Animations.AccelerateInterpolator(1.6f)).Start();
            _modalOverlay.PostDelayed(() =>
            {
                if (generation == _modalGeneration && _modalCard == null)
                {
                    _modalOverlay.Visibility = ViewStates.Gone;
                    _modalOverlay.RemoveAllViews();
                    _modalOverlay.Alpha = 1f;
                }
            }, 170);
        }
        else
        {
            _modalOverlay.Visibility = ViewStates.Gone;
            _modalOverlay.RemoveAllViews();
        }
    }

    private void CloseModalSilently()
    {
        _modalGeneration++;
        _modalOverlay.Visibility = ViewStates.Gone;
        _modalOverlay.RemoveAllViews();
        _modalOverlay.Alpha = 1f;
        _modalCard = null;
        _onModalClose = null;
    }

    public override void OnBackPressed()
    {
        if (_modalOverlay.Visibility == ViewStates.Visible)
        {
            CloseModal();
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
            .PutBoolean("auto_update", _autoUpdateEnabled)!
            .PutString("theme", _themeMode)!
            .PutString("role_layout", _roleLayout)!
            .PutString("page", _page.ToString())!
            .Apply();
    }

    private void ApplyMotionSetting()
    {
        UiKit.MotionEnabled = _motionEnabled;
        UiKit.HapticsEnabled = _hapticsEnabled;
        _aurora.MotionEnabled = _motionEnabled;
        if (_pulseView != null)
            _pulseView.MotionEnabled = _motionEnabled;
        PersistPrefs();
    }

    private void ApplyThemeMode(string mode)
    {
        _themeMode = mode;
        _prefs.Edit()!.PutString("theme", mode)!.PutString("page", _page.ToString())!.Apply();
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
                v.SetPadding(0, top, 0, bottom);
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

/// <summary>导航项：图标/官方游戏图标 + 文案 + 数量，选中时极光柔光底 + 3px 左亮条。</summary>
public sealed class NavItemView : LinearLayout
{
    private readonly View _bar;
    private readonly ImageView? _vector;
    private readonly GameIconView? _game;
    private readonly TextView _label;
    private readonly bool _active;

    public NavItemView(Context context, AppPage page, string title, int count, bool active, bool motion)
        : base(context)
    {
        _active = active;
        Orientation = Orientation.Horizontal;
        SetGravity(GravityFlags.CenterVertical);
        Clickable = true;
        Focusable = true;
        SetPadding(UiKit.Dp(8), 0, UiKit.Dp(12), 0);
        LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(42))
        {
            RightMargin = UiKit.Dp(4),
        };

        _bar = new View(context);
        _bar.SetBackgroundColor(Palette.Accent);
        _bar.Visibility = active ? ViewStates.Visible : ViewStates.Invisible;
        var barLp = new LinearLayout.LayoutParams(UiKit.Dp(3), UiKit.Dp(20)) { RightMargin = UiKit.Dp(7) };
        AddView(_bar, barLp);

        _vector = new ImageView(context);
        _vector.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(20));
        AddView(_vector);

        _game = new GameIconView(context) { LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) };
        _game.Visibility = ViewStates.Gone;
        AddView(_game);

        _label = UiKit.Text(context, title, 13f, active ? Palette.NavActiveText : Palette.Text2, bold: active);
        _label.SetPadding(UiKit.Dp(7), 0, 0, 0);
        AddView(_label);

        if (count >= 0)
        {
            var badge = UiKit.Text(context, count.ToString(), 11f, active ? Palette.Accent : Palette.Text3, mono: true);
            badge.SetPadding(UiKit.Dp(6), UiKit.Dp(1), UiKit.Dp(6), UiKit.Dp(1));
            badge.Background = UiKit.RoundRect(active ? Palette.AccentTint(33) : Palette.InkAlpha(13), 999,
                active ? Palette.AccentTint(56) : Palette.InkAlpha(13), 1);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                LeftMargin = UiKit.Dp(6),
            };
            AddView(badge, lp);
        }

        if (active)
        {
            Background = UiKit.Ripple(UiKit.Gradient(Palette.AccentTint(46), Palette.AccentTint(9), 9,
                Palette.AccentTint(64), 1), Palette.AccentSoft, 9);
        }
        else
        {
            Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 9), Palette.InkAlpha(18), 9);
        }

    }

    public override bool DispatchTouchEvent(MotionEvent? e)
    {
        if (e != null && !_active && UiKit.MotionEnabled)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    Animate()?.ScaleX(0.96f).ScaleY(0.96f).SetDuration(90).Start();
                    break;
                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    Animate()?.ScaleX(1f).ScaleY(1f).SetDuration(180)
                        .SetInterpolator(new global::Android.Views.Animations.OvershootInterpolator(1.2f)).Start();
                    break;
            }
        }

        return base.DispatchTouchEvent(e);
    }

    public void SetVectorIcon(int resId)
    {
        if (_vector != null)
        {
            _vector.SetImageResource(resId);
            _vector.SetColorFilter(_active ? Palette.Accent : Palette.Text3, PorterDuff.Mode.SrcIn);
            _vector.Visibility = ViewStates.Visible;
        }

        if (_game != null)
            _game.Visibility = ViewStates.Gone;
    }

    public void SetGameIcon(string key)
    {
        if (_vector != null)
            _vector.Visibility = ViewStates.Gone;
        if (_game != null)
        {
            _game.SetGame(key);
            _game.Visibility = ViewStates.Visible;
        }
    }
}
