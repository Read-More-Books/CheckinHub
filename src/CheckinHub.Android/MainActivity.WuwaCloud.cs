using System.Diagnostics;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// v3.4：鸣潮云工具页的内置只读获取。C#/.NET Android 沿用现有工程，不另起 Kotlin/Room 应用；
// 本地仍由 GachaRecordStore 按 game+uid 原子持久化，预览未确认前不写文件。
public partial class MainActivity
{
    private const string WuwaKeepLoginPreference = "wuwa_cloud_keep_login";
    private const string WuwaPendingImportPreference = "wuwa_cloud_pending_import";
    private WuwaCloudImportSession? _wuwaCloudSession;

    /// <summary>登录/读取被系统回收后再次打开 App：直接回到鸣潮云工具页继续，不要求用户重新找入口。</summary>
    private void TryResumeInterruptedWuwaImport()
    {
        try
        {
            if (!_prefs.GetBoolean(WuwaPendingImportPreference, false)) return;
            if (_wuwaCloudSession != null || _gachaFetching) return;
            _page = AppPage.Gacha;
            _gachaGame = "wuwa";
            _gachaInfoTab = GachaInfoTab.Read;
            RenderPage();
            _root.PostDelayed(() =>
            {
                if (IsDestroyed || IsFinishing || _wuwaCloudSession != null || _gachaFetching) return;
                StartWuwaCloudImport();
            }, 450);
        }
        catch { }
    }

    private void StartWuwaCloudImport()
    {
        if (_gachaFetching || _gachaGame != "wuwa" || _wuwaCloudSession != null) return;
        UiKit.HideSoftKeyboard(this);
        // 先记为「进行中」：若登录时切到短信 App 导致进程/页面被系统回收，下次打开直接恢复到这里。
        _prefs.Edit()!.PutBoolean(WuwaPendingImportPreference, true)!.Apply();
        _wuwaCloudSession = new WuwaCloudImportSession(this);
        _wuwaCloudSession.Open();
    }

    private void OnWuwaCloudManualFallback(string? notice = null)
    {
        _gachaGame = "wuwa";
        _gachaInfoTab = GachaInfoTab.Read;
        _gachaShowLinkImport = true;
        _gachaMessage = notice ?? "需要手动粘贴：没有自动取得唤取记录读取授权，请把官方唤取记录分享链接粘贴到下方输入框，再点「读取到本机」。";
        _gachaMessageError = true;
        RenderPage();
    }

    private void ClearWuwaCloudSavedLogin()
    {
        if (_wuwaCloudSession != null) return;
        WuwaCloudWebData.ClearEphemeral();
        _prefs.Edit()!.PutBoolean(WuwaKeepLoginPreference, false)!.Apply();
        _gachaMessage = "已清除保留的网页登录状态；本机已有的抽卡记录不受影响。";
        _gachaMessageError = false;
        RenderPage();
    }

    private static string WuwaCloudFailureCopy(WuwaSyncPreview preview) => preview.State switch
    {
        GachaFetchState.Empty => "本次没有读到可显示的唤取记录。请确认登录的是有抽卡记录的库洛账号，或稍后重试。已有记录不受影响。",
        GachaFetchState.AuthKeyExpired => "读取授权已过期或无效。请重新点「云工具页自动获取」，登录后再打开一次「唤取记录」。本次同步失败，已有记录不受影响。",
        GachaFetchState.RateLimited => "官方记录接口返回 403/请求较多（拒绝访问或限流）。这通常是刚登录后一次读取多个卡池过快、或临时读取授权失效；请等待几分钟，重新从官方页面打开一次「唤取记录」，不要连续点重试。本次同步失败，已有记录不受影响。",
        GachaFetchState.NetworkError => "网络连接没有完成，请检查网络后重试。本次同步失败，已有记录不受影响。",
        GachaFetchState.InvalidLink => "没有取得完整的官方读取授权，请重新登录并手动点击「唤取记录」一次；也可以改用下方的手动粘贴。本次同步失败，已有记录不受影响。",
        _ => "官方记录接口暂时没有正常返回，请稍后重试。本次同步失败，已有记录不受影响。",
    };

    private void OnWuwaCloudPreviewReady(WuwaSyncPreview preview)
    {
        if (!preview.IsReady)
        {
            _gachaGame = "wuwa";
            _gachaInfoTab = GachaInfoTab.Read;
            _gachaMessage = WuwaCloudFailureCopy(preview);
            _gachaMessageError = true;
            _gachaProgressText = string.Empty;
            _gachaFetching = false;
            SetStatus(_gachaMessage);
            RenderPage();
            return;
        }

        var lines = new List<string>
        {
            $"新增 {preview.AddedCount} 条 · 跳过重复 {preview.SkippedCount} 条",
            "这是保存前预览，本机记录还没有改动。",
            string.Empty,
            "各卡池摘要：",
        };
        var activePools = preview.Pools.Where(p => p.IncomingCount > 0 || p.AddedCount > 0).ToList();
        if (activePools.Count == 0) lines.Add("• 本次没有读到可新增的卡池记录");
        foreach (var pool in activePools)
        {
            var latest = string.IsNullOrWhiteSpace(pool.LatestTime) ? "暂无时间" : pool.LatestTime;
            lines.Add($"• {pool.Label}：新增 {pool.AddedCount}，重复 {pool.SkippedCount}，最新 {latest}");
        }
        lines.Add(string.Empty);
        lines.Add(preview.AddedCount > 0
            ? "点「确认保存到本机」后只追加新增记录；原有记录不会删除。"
            : "没有新增记录，无需写盘；取消即可。");

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("同步预览 · 鸣潮");
        builder.SetMessage(string.Join("\n", lines));
        builder.SetNegativeButton("取消", (_, _) => { });
        if (preview.AddedCount > 0)
        {
            builder.SetPositiveButton("确认保存到本机", (_, _) => CommitWuwaCloudPreview(preview));
        }
        else
        {
            builder.SetPositiveButton("完成", (_, _) => { });
        }
        builder.Show();
    }

    private void CommitWuwaCloudPreview(WuwaSyncPreview preview)
    {
        try
        {
            EnsureGachaService();
            var result = _gachaService!.CommitWuwaPreview(preview);
            if (result.State != GachaFetchState.Ok)
            {
                _gachaMessage = "保存没有完成，已有记录不受影响，请稍后重新同步。";
                _gachaMessageError = true;
            }
            else
            {
                _gachaGame = "wuwa";
                _gachaMessage = $"同步完成：新增 {result.AddedCount} 条，跳过重复 {preview.SkippedCount} 条，共 {result.TotalCount} 条。";
                _gachaMessageError = false;
                _gachaShowAllGold = false;
                _gachaShowAllMonths = false;
                // 仅「确认保存到本机」成功写入后离开读取页；取消、零新增、失败都不切页。
                _gachaInfoTab = GachaInfoTab.Results;
                _gachaScrollToTop = true;
                UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
                ShowToast($"同步完成 · 新增 {result.AddedCount} 条");
            }
            _gachaProgressText = string.Empty;
            _gachaFetching = false;
            SetStatus(_gachaMessage);
            RenderPage();
        }
        catch
        {
            _gachaInfoTab = GachaInfoTab.Read;
            _gachaMessage = "保存没有完成，已有记录不受影响，请稍后重试。";
            _gachaMessageError = true;
            _gachaFetching = false;
            RenderPage();
        }
    }

    /// <summary>官方登录页与云工具页都在同一个 Activity 的内置 WebView 中；只读监听，不注入响应、不抓包。</summary>
    private sealed class WuwaCloudImportSession
    {
        private readonly MainActivity _owner;
        private readonly WuwaCloudPageConfig _config;
        private readonly Dialog _dialog;
        private readonly WebView _web;
        private readonly TextView _status;
        private readonly CheckBox _keepBox;
        private readonly Handler _handler = new(Looper.MainLooper!);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly Action _onTick;
        private readonly Action<int> _onProbe;
        private bool _disposed;
        private bool _evaluating;
        private bool _loadStarted;
        private bool _fetching;
        private bool _manualAnnounced;
        private bool _keep;
        private bool _loginVisible;
        private bool _pageFinished;
        private int _clickAttempts;
        private double _activeMs;
        private double _lastSampleMs;
        private double _lastClickMs = -10000;
        private double _lastLoginSeenMs = -100000;
        private bool _pendingClickWithoutLogin;
        private const int MaxAutoClicks = 6;
        private const double LoginAppearGraceMs = 15000;
        private WuwaCloudCapture? _capture;
        private GachaLinkInfo? _link;
        private CancellationTokenSource? _fetchCts;

        public WuwaCloudImportSession(MainActivity owner)
        {
            _owner = owner;
            _config = WuwaCloudPageConfig.Load(owner);
            _keep = owner._prefs.GetBoolean(WuwaKeepLoginPreference, false);

            _dialog = new Dialog(owner);
            var root = new LinearLayout(owner) { Orientation = Orientation.Vertical };
            root.SetBackgroundColor(Palette.Bg);
            root.SetPadding(UiKit.Dp(16), UiKit.Dp(12), UiKit.Dp(16), UiKit.Dp(12));

            var head = new LinearLayout(owner) { Orientation = Orientation.Horizontal };
            head.SetGravity(GravityFlags.CenterVertical);
            head.AddView(new GameIconView(owner, "wuwa", 30), new LinearLayout.LayoutParams(UiKit.Dp(30), UiKit.Dp(30)) { RightMargin = UiKit.Dp(8) });
            var heading = UiKit.Text(owner, "云工具页自动获取 · 鸣潮", 17f, Palette.Text, bold: true);
            head.AddView(heading, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            // v3.15：关闭按钮给明确描边底和 16dp 关闭图标，避免透明 Ghost 按钮在部分 ROM 深色 Dialog 主题下只剩文字。
            var close = new AuroraButton(owner, "关闭", Resource.Drawable.ic_close, ButtonKind.Secondary, small: true);
            close.SetIcon(Resource.Drawable.ic_close);
            close.ContentDescription = "关闭云工具读取页面";
            close.Click += (_, _) => CloseInternal(cancelFetch: true, clearPending: true);
            head.AddView(close, new LinearLayout.LayoutParams(UiKit.Dp(92), UiKit.Dp(40)));
            root.AddView(head);

            var privacy = UiKit.Text(owner,
                "登录在官方页面完成，抽卡记录只保存在本机，临时链接不会上传。本应用不读取或保存账号密码、短信验证码。",
                11.5f, Palette.Text2);
            privacy.SetLineSpacing(0f, 1.35f);
            privacy.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(6));
            root.AddView(privacy);

            _status = UiKit.Text(owner, "等待登录：请在内置官方页面完成登录；若官方登录窗口超时关闭会自动重新打开。验证码可下拉通知栏查看，尽量不要切走应用。", 12f, Palette.Violet, bold: true);
            _status.SetLineSpacing(0f, 1.38f);
            root.AddView(_status, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(7) });

            _web = new WebView(owner);
            _web.SetBackgroundColor(Palette.Bg);
            var settings = _web.Settings!;
            settings.JavaScriptEnabled = true;
            settings.DomStorageEnabled = true;
            settings.DatabaseEnabled = true;
            settings.AllowFileAccess = false;
            settings.AllowContentAccess = false;
            settings.JavaScriptCanOpenWindowsAutomatically = false;
            settings.MediaPlaybackRequiresUserGesture = true;
            settings.LoadWithOverviewMode = true;
            settings.UseWideViewPort = true;
            settings.BuiltInZoomControls = false;
            settings.DisplayZoomControls = false;
            // 官方登录组件在 usercenter 的跨源 iframe 内；必须允许第三方 Cookie 才可能完成官方登录。
            var cookies = CookieManager.Instance!;
            cookies.SetAcceptCookie(true);
            cookies.SetAcceptThirdPartyCookies(_web, true);
            _web.SetWebViewClient(new CloudWebClient(this));
            root.AddView(_web, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f));

            _keepBox = new CheckBox(owner)
            {
                Text = "保留官方网页登录（两游戏共用·默认关闭）",
                Checked = _keep,
                TextSize = 11f,
            };
            _keepBox.SetTextColor(Palette.Text2);
            _keepBox.CheckedChange += (_, e) =>
            {
                _keep = e.IsChecked;
                _owner._prefs.Edit()!.PutBoolean(WuwaKeepLoginPreference, _keep)!.Apply();
                if (!_keep) _status.Text = "关闭后，本次结束时会清除网页登录状态；已读取的抽卡记录不受影响。";
            };
            root.AddView(_keepBox, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(3) });

            var actions = new LinearLayout(owner) { Orientation = Orientation.Horizontal };
            actions.SetGravity(GravityFlags.CenterVertical);
            var manual = new AuroraButton(owner, "改用粘贴链接", Resource.Drawable.ic_folder_open, ButtonKind.Secondary, small: true);
            manual.Enabled = !_fetching;
            manual.Click += (_, _) =>
            {
                var message = _manualAnnounced
                    ? null
                    : "需要手动粘贴：可把官方唤取记录分享链接粘贴到下方输入框，再点「读取到本机」。";
                CloseInternal(cancelFetch: true, clearPending: true);
                _owner.OnWuwaCloudManualFallback(message);
            };
            actions.AddView(manual, new LinearLayout.LayoutParams(0, UiKit.Dp(42), 1f));
            var retry = new AuroraButton(owner, "重新加载", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
            retry.Click += (_, _) => ReloadFromOfficial();
            actions.AddView(retry, new LinearLayout.LayoutParams(UiKit.Dp(112), UiKit.Dp(42)) { LeftMargin = UiKit.Dp(6) });
            root.AddView(actions, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(4) });

            _dialog.SetContentView(root);
            _dialog.SetCanceledOnTouchOutside(false);
            _dialog.SetOnCancelListener(new WuwaCancelListener(() => CloseInternal(cancelFetch: true, clearPending: true)));

            _onTick = Tick;
            _onProbe = HandleProbe;
        }

        public void Open()
        {
            if (_disposed) return;
            _dialog.Show();
            try
            {
                var window = _dialog.Window;
                window?.SetLayout(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                window?.SetBackgroundDrawable(new ColorDrawable(Palette.Bg));
                window?.SetSoftInputMode(SoftInput.AdjustResize);
            }
            catch
            {
                // 不同 ROM 的窗格装饰可拒绝改布局；内容仍由 Dialog 默认尺寸承载。
            }

            if (_keep)
            {
                BeginOfficialPageLoad();
                return;
            }
            // 默认不持久化：开始前清掉上一次可能残留的 WebView cookies / localStorage，再加载官方页面。
            WuwaCloudWebData.DeleteWebStorage();
            try
            {
                var cookieManager = CookieManager.Instance!;
                cookieManager.SetAcceptCookie(true);
                cookieManager.RemoveAllCookies(new OnceValueCallback(_ => BeginOfficialPageLoad()));
                _handler.PostDelayed(BeginOfficialPageLoad, 1500);
            }
            catch
            {
                BeginOfficialPageLoad();
            }
        }

        private void BeginOfficialPageLoad()
        {
            if (_disposed || _loadStarted) return;
            _loadStarted = true;
            _status.Text = "等待登录：官方页面正在加载，请稍候…";
            _lastSampleMs = _clock.Elapsed.TotalMilliseconds;
            _handler.PostDelayed(_onTick, _config.PollIntervalMs);
            _web.LoadUrl(_config.EntryUrl);
        }

        private void ReloadFromOfficial()
        {
            if (_disposed || _fetching || _capture != null) return;
            _clickAttempts = 0;
            _activeMs = 0;
            _lastSampleMs = _clock.Elapsed.TotalMilliseconds;
            _lastClickMs = -10000;
            _lastLoginSeenMs = -100000;
            _pendingClickWithoutLogin = false;
            _manualAnnounced = false;
            _loginVisible = false;
            _pageFinished = false;
            _status.Text = "等待登录：正在重新加载官方页面，请稍候…";
            try { _web.Reload(); } catch { _status.Text = "官方页面没有加载成功，请检查网络；也可以改用「粘贴链接」。"; }
        }

        private void Tick()
        {
            if (_disposed || _fetching || _capture != null) return;
            _handler.PostDelayed(_onTick, _config.PollIntervalMs);
            if (_evaluating || _manualAnnounced) return;
            if (_web == null || !_loadStarted) return;
            _evaluating = true;
            try
            {
                _web.EvaluateJavascript(WuwaCloudPageScripts.Probe(_config), new JsValueCallback(raw =>
                {
                    _evaluating = false;
                    if (_disposed || _fetching) return;
                    if (int.TryParse(raw.Trim().Trim('"'), out var flags)) _onProbe(flags);
                }));
            }
            catch
            {
                _evaluating = false;
            }
        }

        private void HandleProbe(int flags)
        {
            if (_disposed || _fetching || _manualAnnounced) return;
            var now = _clock.Elapsed.TotalMilliseconds;
            var elapsed = Math.Max(0, now - _lastSampleMs);
            _lastSampleMs = now;
            var pageOk = (flags & 1) != 0;
            var targetVisible = (flags & 2) != 0;
            var loginVisible = (flags & 4) != 0;
            if (!pageOk)
            {
                if (_pageFinished && _clock.Elapsed.TotalSeconds > 6 && _status.Text != "官方页面暂时没有准备好。请检查网络后点「重新加载」，或改用「粘贴链接」。")
                {
                    _status.Text = "官方页面暂时没有准备好。请检查网络后点「重新加载」，或改用「粘贴链接」。";
                }
                return;
            }

            if (loginVisible)
            {
                // 登录验证由官方 iframe 承担；这段时间暂停自动点击计时，不触碰、不读取其输入。
                // 官方云页面自己的登录组件在 iframe 加载/初始化过慢时会于约 12 秒后自行隐藏；
                // 若它消失且尚未登录，下一次自动点击会重新调用官方 login() 打开登录窗，而不是停在空白状态。
                _loginVisible = true;
                _lastLoginSeenMs = now;
                _pendingClickWithoutLogin = false;
                _status.SetTextColor(Palette.Violet);
                _status.Text = "等待登录：请在官方页面完成登录、短信或扫码验证。官方登录窗口若超时关闭会自动重新打开；验证码可下拉通知栏查看。";
                return;
            }

            if (_loginVisible)
            {
                _loginVisible = false;
                _pendingClickWithoutLogin = false;
                _lastSampleMs = now;
                _status.SetTextColor(Palette.Violet);
                _status.Text = "官方登录窗口已关闭，正在继续打开「唤取记录」…若刚才未登录成功，会自动重新打开登录窗口。";
            }

            if (!targetVisible)
            {
                if (_pageFinished && !string.IsNullOrEmpty(_status.Text) && _status.Text.StartsWith("等待登录：官方页面正在加载", StringComparison.Ordinal))
                    _status.Text = "官方页面已加载，正在寻找「唤取记录」卡片…";
                return;
            }

            _activeMs += elapsed;
            if (_activeMs >= _config.AutoClickWindowMs)
            {
                AnnounceManualClick();
                return;
            }

            // 刚点过卡片时给官方 SDK 时间创建登录 iframe（它自己的初始化超时约 12 秒）；
            // 不要连续点击卡片，否则会把官方组件的 loginPedding 占住并掩盖真正的超时。
            var graceMs = now - _lastLoginSeenMs < 5000 ? 4000 : LoginAppearGraceMs;
            if (_pendingClickWithoutLogin && now - _lastClickMs < graceMs) return;
            if (_clickAttempts >= MaxAutoClicks || now - _lastClickMs < 1300) return;
            if (_clickAttempts == 0) _status.Text = "正在打开唤取记录…";
            _evaluating = true;
            try
            {
                _web.EvaluateJavascript(WuwaCloudPageScripts.Click(_config), new JsValueCallback(raw =>
                {
                    _evaluating = false;
                    if (_disposed || _fetching || _capture != null) return;
                    var clicked = raw.Trim().Trim('"').Equals("true", StringComparison.OrdinalIgnoreCase);
                    if (clicked)
                    {
                        _clickAttempts++;
                        _lastClickMs = _clock.Elapsed.TotalMilliseconds;
                        _pendingClickWithoutLogin = true;
                    }
                    if (!clicked && _clickAttempts >= MaxAutoClicks - 1)
                        AnnounceManualClick();
                }));
            }
            catch
            {
                _evaluating = false;
                _status.Text = "暂时无法操作官方页面，请点「重新加载」或改用「粘贴链接」。";
            }
        }

        private void AnnounceManualClick()
        {
            if (_manualAnnounced || _disposed) return;
            _manualAnnounced = true;
            _status.Text = "没有检测到唤取记录页面，请手动点击页面中的「唤取记录」卡片一次，其余由 App 完成。";
            _status.SetTextColor(Palette.Amber);
        }

        private void AcceptCapture(WuwaCloudCapture capture)
        {
            if (_disposed || _fetching) return;
            if (Interlocked.CompareExchange(ref _capture, capture, null) == null)
                _owner.RunOnUiThread(OnCaptured);
        }

        private void OnCaptured()
        {
            if (_disposed || _fetching) return;
            var capture = Interlocked.Exchange(ref _capture, null);
            if (capture == null) return;
            _handler.RemoveCallbacks(_onTick);
            _fetching = true;
            _owner._prefs.Edit()!.PutBoolean(WuwaPendingImportPreference, false)!.Apply();
            _status.SetTextColor(Palette.Violet);
            _status.Text = "已找到唤取记录，正在拉取记录…";
            try
            {
                _web.StopLoading();
                _web.Visibility = ViewStates.Invisible;
            }
            catch { }
            _ = FetchPreviewAsync(capture);
        }

        private async Task FetchPreviewAsync(WuwaCloudCapture capture)
        {
            _fetchCts?.Dispose();
            _fetchCts = new CancellationTokenSource();
            var cts = _fetchCts;
            try
            {
                _link = capture.ToLinkInfo();
                _owner.EnsureGachaService();
                var progress = new Progress<string>(text =>
                {
                    if (!_disposed) _status.Text = "正在拉取记录… " + text.Replace("正在拉取记录 · ", string.Empty, StringComparison.Ordinal);
                });
                var preview = await _owner._gachaService!.PreviewWuwaCloudAsync(_link, cts.Token, progress);
                _link = null;
                capture = null!;
                if (_disposed || cts.IsCancellationRequested) return;
                _status.Text = preview.IsReady ? "同步完成：记录已读取，等待你确认保存。" : WuwaCloudFailureCopy(preview);
                CloseInternal(cancelFetch: false);
                _owner.OnWuwaCloudPreviewReady(preview);
            }
            catch (System.OperationCanceledException)
            {
                _link = null;
            }
            catch
            {
                _link = null;
                if (!_disposed)
                {
                    CloseInternal(cancelFetch: false);
                    _owner.OnWuwaCloudPreviewReady(new WuwaSyncPreview { State = GachaFetchState.Error, Message = "failed" });
                }
            }
            finally
            {
                _link = null;
            }
        }

        private void CloseInternal(bool cancelFetch, bool clearPending = false)
        {
            if (_disposed) return;
            _disposed = true;
            _handler.RemoveCallbacks(_onTick);
            _handler.RemoveCallbacks(BeginOfficialPageLoad);
            if (cancelFetch)
            {
                try { _fetchCts?.Cancel(); } catch { }
            }
            if (clearPending)
            {
                try { _owner._prefs.Edit()!.PutBoolean(WuwaPendingImportPreference, false)!.Apply(); } catch { }
            }
            try
            {
                _web.StopLoading();
                _web.SetWebViewClient(new WebViewClient());
                _web.LoadUrl("about:blank");
                _web.Visibility = ViewStates.Gone;
                _web.RemoveAllViews();
                _web.Destroy();
            }
            catch { }
            try { _dialog.Dismiss(); } catch { }
            if (_keep) WuwaCloudWebData.Flush();
            else WuwaCloudWebData.ClearEphemeral();
            if (ReferenceEquals(_owner._wuwaCloudSession, this)) _owner._wuwaCloudSession = null;
        }

        public void Dispose() => CloseInternal(cancelFetch: true);

        private sealed class CloudWebClient : WebViewClient
        {
            private readonly WuwaCloudImportSession _session;
            public CloudWebClient(WuwaCloudImportSession session) => _session = session;

            /// <summary>
            /// 只读旁路：查看 URL 副本，命中官方唤取记录地址时记入内存，然后返回 null 让 WebView 正常加载。
            /// 不改请求头/请求体、不返回伪造响应、不阻断渲染，也绝不把完整 URL 写入日志。
            /// </summary>
            public override WebResourceResponse? ShouldInterceptRequest(WebView? view, IWebResourceRequest? request)
            {
                try
                {
                    var requested = request?.Url?.ToString();
                    if (!string.IsNullOrWhiteSpace(requested) && WuwaCloudCapturePolicy.TryCapture(requested, out var capture))
                        _session.AcceptCapture(capture);
                }
                catch
                {
                    // 监听失败只能落回手动点击/手动粘贴，不能影响官方页面继续渲染。
                }
                return null;
            }

            public override void OnPageFinished(WebView? view, string? url)
            {
                base.OnPageFinished(view, url);
                if (url != null && url.StartsWith("https://mc.kurogames.com/cloud/", StringComparison.OrdinalIgnoreCase))
                {
                    _session._pageFinished = true;
                    if (!_session._manualAnnounced && !_session._loginVisible && _session._clock.Elapsed.TotalSeconds < 4)
                        _session._status.Text = "等待登录：请在内置官方页面完成登录；登录后会自动打开「唤取记录」。";
                }
            }

            public override void OnReceivedError(WebView? view, IWebResourceRequest? request, WebResourceError? error)
            {
                base.OnReceivedError(view, request, error);
                if (request?.IsForMainFrame == true && !_session._disposed)
                    _session._status.Text = "官方页面加载不完整。请检查网络后点「重新加载」，或改用「粘贴链接」。";
            }

            public override void OnReceivedHttpError(WebView? view, IWebResourceRequest? request, WebResourceResponse? errorResponse)
            {
                base.OnReceivedHttpError(view, request, errorResponse);
                if (_session._disposed || request?.IsForMainFrame != true || errorResponse == null) return;
                var status = errorResponse.StatusCode;
                if (status != 403 && status != 429) return;
                _session._loginVisible = false;
                _session._pendingClickWithoutLogin = false;
                _session._status.SetTextColor(Palette.Amber);
                _session._status.Text = status == 429
                    ? "官方页面返回 HTTP 429（请求过多）。请等待几分钟，再点「重新加载」或改用「粘贴链接」。"
                    : "官方页面返回 HTTP 403（拒绝访问）：可能是临时风控或网页会话失效。请先点「重新加载」；仍失败请改用「粘贴链接」，不要连续重试。";
            }
        }
    }

    private sealed class WuwaCancelListener : Java.Lang.Object, IDialogInterfaceOnCancelListener
    {
        private readonly Action _cancel;
        public WuwaCancelListener(Action cancel) => _cancel = cancel;
        public void OnCancel(IDialogInterface? dialog) => _cancel();
    }

    private sealed class OnceValueCallback : Java.Lang.Object, IValueCallback
    {
        private readonly Action<string> _done;
        private int _called;
        public OnceValueCallback(Action<string> done) => _done = done;
        public void OnReceiveValue(Java.Lang.Object? value)
        {
            if (Interlocked.Exchange(ref _called, 1) == 0) _done(value?.ToString() ?? string.Empty);
        }
    }

    private sealed class JsValueCallback : Java.Lang.Object, IValueCallback
    {
        private readonly Action<string> _done;
        public JsValueCallback(Action<string> done) => _done = done;
        public void OnReceiveValue(Java.Lang.Object? value) => _done(value?.ToString() ?? string.Empty);
    }
}

/// <summary>WebView 登录态仅由系统 CookieManager/WebStorage 持有；本应用不读取、不复制、不落自己的偏好或日志。</summary>
internal static class WuwaCloudWebData
{
    public static void DeleteWebStorage()
    {
        try { WebStorage.Instance?.DeleteAllData(); } catch { }
    }

    public static void ClearEphemeral()
    {
        DeleteWebStorage();
        try
        {
            var manager = CookieManager.Instance;
            manager?.RemoveAllCookies(null);
            manager?.Flush();
        }
        catch { }
    }

    public static void Flush()
    {
        try { CookieManager.Instance?.Flush(); } catch { }
    }
}
