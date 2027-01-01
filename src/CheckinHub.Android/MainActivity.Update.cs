using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Updates;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private bool _checkingUpdate;
    // 本轮冷启动的首次自动检查是否已由 OnStartupAsync 接管；首轮 OnResume 不抢先发起或重复弹窗。
    private bool _startupUpdateCheckScheduled;
    private AuroraButton? _manualUpdateButton;
    private TextView? _manualUpdateFeedback;
    private string _manualUpdateNotice = string.Empty;
    private Color _manualUpdateNoticeColor = Palette.Text2;
    private CancellationTokenSource? _downloadCts;
    private string? _pendingInstallPath;

    // 自动检查的到期/退避规则在 Core.UpdateSchedule 中，离线回归直接验证；成功后的 12 小时缓存只为减少匿名 API 配额消耗。
    private const string PrefUpdateLastSuccess = "update_last_success_ts";
    private const string PrefUpdateLastAttempt = "update_last_attempt_ts";
    private const string PrefUpdateFailCount = "update_fail_count";
    private const string PrefUpdateRateLimitUntil = "update_rate_limit_until_ts";

    private string? _versionNameCache;

    private string CurrentVersionName()
    {
        if (!string.IsNullOrWhiteSpace(_versionNameCache))
            return _versionNameCache!;
        try
        {
            var info = PackageManager?.GetPackageInfo(PackageName!, 0);
            var name = info?.VersionName;
            _versionNameCache = string.IsNullOrWhiteSpace(name) ? "0.0.0" : name!;
        }
        catch
        {
            _versionNameCache = "0.0.0";
        }

        return _versionNameCache;
    }

    /// <param name="launch">冷启动或用户刚开启自动检查：绕开上一进程的成功缓存/普通失败退避，只遵守服务端限流窗口。</param>
    private async Task CheckForUpdatesAsync(bool manual, bool launch = false)
    {
        if (_checkingUpdate)
        {
            if (manual)
            {
                _manualUpdateButton?.SetLoading(true, "正在检查更新…");
                ShowToast("正在检查更新，请稍候…");
            }
            return;
        }

        // 手动检查永远放行；冷启动必查一次；抑制只作用于同一进程内回前台的自动检查。
        if (!manual && !IsAutoUpdateCheckDue(launch))
            return;

        _checkingUpdate = true;
        var current = CurrentVersionName();
        if (manual)
        {
            _manualUpdateButton?.SetLoading(true, "正在检查更新…");
            SetManualUpdateNotice("正在检查更新，正在核对 Gitee 与 GitHub 更新源…", Palette.Info);
        }
        else
        {
            // 冷启动必查与回前台到期检查都要让用户看得见：先提示正在核对，发现新版立即弹窗，保持最新则轻提示。
            SetStatus("正在检查更新…");
            ShowToast("正在检查更新…");
        }
        try
        {
            if (manual)
                SetStatus("正在检查更新…");

            var result = await AutoUpdater.CheckAsync(current, CancellationToken.None);
            if (IsDestroyed)
                return;

            if (!string.IsNullOrEmpty(result.Error))
            {
                RecordUpdateFailure(result);
                if (manual)
                {
                    SetManualUpdateNotice($"检查更新失败 · {DateTime.Now:HH:mm} · 请检查网络后重试", Palette.Danger);
                    ShowMessageDialog("检查更新失败", result.Error, browserUrl: result.ReleaseUrl, dismissLabel: "知道了");
                }
                else if (!result.IsRateLimited)
                {
                    SetStatus("检查更新失败：" + result.Error);
                }
                // 自动检查遇到接口限流时静默跳过，等待时间已持久化，避免反复请求。
                return;
            }

            RecordUpdateSuccess();
            if (result.UpToDate || result.Update == null)
            {
                var checkedAt = DateTime.Now.ToString("HH:mm");
                SetManualUpdateNotice($"目前已是最新版 · v{current} · {checkedAt} {(manual ? "手动" : "自动")}核对", Palette.Success);
                if (manual)
                {
                    SetStatus($"目前已是最新版 v{current} · 今天 {checkedAt} 已核对");
                    ShowToast("目前已是最新版");
                    ShowMessageDialog("目前已是最新版",
                        $"当前版本 v{current} 已通过在线更新源核对，无需更新。\n\n最近检查：今天 {checkedAt}",
                        dismissLabel: "知道了");
                }
                else
                {
                    // 自动核对成功且没有新版：不以弹窗打断，但给出带版本号和时间的可见确认；同时保留可复核的状态文本。
                    SetStatus($"当前已是最新版 v{current}");
                    ShowToast($"当前已是最新版 v{current}");
                }
                return;
            }

            if (manual)
                SetManualUpdateNotice($"发现新版本 v{result.Update.Version} · {DateTime.Now:HH:mm} 已检查", Palette.Warning);
            ShowUpdateDialog(result.Update, current);
        }
        catch (Exception ex)
        {
            RecordUpdateFailure(null);
            if (manual)
            {
                SetManualUpdateNotice($"检查更新失败 · {DateTime.Now:HH:mm} · 请检查网络后重试", Palette.Danger);
                var releaseUrl = AutoUpdater.ReleasePageUrl(string.Empty);
                ShowMessageDialog("检查更新失败",
                    $"连不上更新服务器（Gitee / GitHub）：{ex.Message}\n\n下载页面：{releaseUrl}",
                    browserUrl: releaseUrl, dismissLabel: "知道了");
            }
        }
        finally
        {
            _checkingUpdate = false;
            _manualUpdateButton?.SetLoading(false);
            if (!_running && !_validating)
                UpdateStatusBar();
        }
    }

    /// <summary>检查结果是即时且可复核的界面状态：按钮旁的说明必须随每次手动检查更新，不能只闪一下底部状态栏。</summary>
    private void SetManualUpdateNotice(string message, Color color)
    {
        _manualUpdateNotice = message;
        _manualUpdateNoticeColor = color;
        var view = _manualUpdateFeedback;
        if (view == null)
            return;
        view.Text = message;
        view.SetTextColor(color);
        view.Visibility = string.IsNullOrWhiteSpace(message) ? ViewStates.Gone : ViewStates.Visible;
    }

    private bool IsAutoUpdateCheckDue(bool launch = false)
    {
        try
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            // 只有显式开启自动检查才会走到这里。新开启/清数据后没有任何时间戳时应当到期；
            // 旧实现以「两个时间戳都为 0」判断首次启动并直接跳过，却从不写入基线，导致新开启的用户永远不自动检查。
            var rateLimitUntil = _prefs.GetLong(PrefUpdateRateLimitUntil, 0);
            if (launch)
                return UpdateSchedule.IsLaunchCheckDue(now, rateLimitUntil);
            return UpdateSchedule.IsDue(now,
                _prefs.GetLong(PrefUpdateLastSuccess, 0),
                _prefs.GetLong(PrefUpdateLastAttempt, 0),
                rateLimitUntil,
                _prefs.GetInt(PrefUpdateFailCount, 0));
        }
        catch
        {
            // 配置读取失败时按不可自动检查处理，避免误消耗配额
            return false;
        }
    }

    private void RecordUpdateSuccess()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        _prefs.Edit()!
            .PutLong(PrefUpdateLastSuccess, now)!
            .PutLong(PrefUpdateLastAttempt, now)!
            .PutInt(PrefUpdateFailCount, 0)!
            .PutLong(PrefUpdateRateLimitUntil, 0)!
            .Apply();
    }

    private void RecordUpdateFailure(UpdateCheckResult? result)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var failCount = _prefs.GetInt(PrefUpdateFailCount, 0) + 1;
        var edit = _prefs.Edit()!;
        edit.PutInt(PrefUpdateFailCount, failCount);
        edit.PutLong(PrefUpdateLastAttempt, now);
        if (result is { IsRateLimited: true })
        {
            var wait = result.RetryAfterSeconds > 0 ? result.RetryAfterSeconds : 60;
            edit.PutLong(PrefUpdateRateLimitUntil, now + wait);
        }
        edit.Apply();
    }

    private static string UpdateSourceLabel(UpdateFeedKind source)
        => source == UpdateFeedKind.Gitee ? "Gitee 主源 · 国内直连" : "GitHub 备用源";

    private void ShowUpdateDialog(UpdateInfo info, string currentVersion)
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader($"发现新版本 v{info.Version}",
                $"当前 v{currentVersion} → 最新 v{info.Version} · {UpdateSourceLabel(info.Source)}", iconRes: Resource.Drawable.ic_refresh));

            var notesView = new TextView(this);
            notesView.SetTextSize(ComplexUnitType.Sp, 12.5f);
            notesView.SetTextColor(Palette.Text2);
            notesView.SetLineSpacing(0, 1.5f);
            notesView.Text = string.IsNullOrWhiteSpace(info.Notes) ? "本次更新包含问题修复与体验改进。" : info.Notes.Trim();
            var scroll = new ScrollView(this);
            scroll.AddView(notesView);
            var maxHeight = UiKit.Dp(200);
            scroll.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, maxHeight);
            card.AddView(scroll);

            if (info.Apk != null && info.Apk.Size > 0)
            {
                var size = UiKit.Text(this, $"安装包 {info.Apk.Name} · {info.Apk.Size / 1024d / 1024d:F1} MB", 10.5f, Palette.Text3, mono: true);
                size.SetPadding(0, UiKit.Dp(8), 0, 0);
                card.AddView(size);
            }

            var later = new AuroraButton(this, "稍后", 0, ButtonKind.Secondary);
            later.Click += (_, _) => CloseModal();
            var update = new AuroraButton(this, "立即更新", Resource.Drawable.ic_refresh, ButtonKind.Primary);
            update.Click += (_, _) =>
            {
                update.Enabled = false;
                later.Enabled = false;
                CloseModal();
                _ = DownloadAndInstallAsync(info);
            };
            card.AddView(BuildModalFooter(later, update));
        });
    }

    private async Task DownloadAndInstallAsync(UpdateInfo info, bool allowMobileDataThisTime = false)
    {
        if (info.Apk == null)
        {
            ShowMessageDialog("无法更新",
                "该版本没有可下载的 APK 安装包。" + BrowserDownloadNotice,
                browserUrl: info.ReleaseUrl);
            return;
        }
        if (!allowMobileDataThisTime && ReminderPrefs.UpdateWifiOnly(this) && !ReminderPermissions.IsWifiConnected(this))
        {
            ShowWifiRequiredDialog(info);
            return;
        }

        _downloadCts?.Cancel();
        _downloadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _downloadCts = cts;
        var token = cts.Token;
        // v1.5: 每次更新的文件名/URI 必须随版本改变，避免系统安装器复用上一个更新 URI 的缓存而再次装上旧版。
        var safeVersion = new string(info.Version.Where(c => char.IsDigit(c) || c == '.').ToArray());
        if (safeVersion.Length == 0)
            safeVersion = "unknown";
        var updateDirectory = Path.Combine(CacheDir!.AbsolutePath, "updates");
        var updateFileName = "CheckinHub-" + safeVersion + ".apk";
        var destination = Path.Combine(updateDirectory, updateFileName);
        AutoUpdater.RemoveStaleDownloads(updateDirectory, updateFileName);

        DownloadProgressView? progressBar = null;
        TextView? status = null;
        TextView? percentView = null;
        var modalClosed = false;
        long lastReceived = 0;

        void UpdateProgress(UpdateDownloadProgress p)
        {
            lastReceived = p.Received;
            if (modalClosed || IsDestroyed)
                return;
            var receivedMb = p.Received / 1024d / 1024d;
            var totalKnown = p.Total > 0;
            var percent = Math.Clamp(p.Percent, 0, 100);
            if (progressBar != null)
            {
                progressBar.Indeterminate = !totalKnown;
                if (totalKnown)
                    progressBar.Progress = percent;
            }
            if (percentView != null)
                percentView.Text = totalKnown ? $"{percent}%" : "—";
            if (status != null)
            {
                if (totalKnown && percent >= 100)
                    status.Text = $"下载完成（{receivedMb:F1} / {p.Total / 1024d / 1024d:F1} MB），正在校验安装包…";
                else if (totalKnown)
                    status.Text = $"已下载 {receivedMb:F1} / {p.Total / 1024d / 1024d:F1} MB · {percent}%";
                else
                    status.Text = $"已下载 {receivedMb:F1} MB（服务器未提供总大小）";
            }
        }

        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("正在下载更新", $"v{info.Version} · {UpdateSourceLabel(info.Source)} · 请保持网络连接", iconRes: Resource.Drawable.ic_refresh));
            status = UiKit.Text(this, "正在连接下载服务器…", 11.5f, Palette.Text2);
            status.SetLineSpacing(0, 1.4f);
            card.AddView(status);

            // 下载大小未知时会走自绘光片的单向循环；确定大小时显示真实百分比，不把等待误画成完成。
            progressBar = new DownloadProgressView(this);
            progressBar.Max = 100;
            progressBar.Progress = 0;
            progressBar.Indeterminate = false;
            var barLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(12))
            {
                TopMargin = UiKit.Dp(14),
            };
            card.AddView(progressBar, barLp);

            percentView = UiKit.Text(this, "0%", 10.5f, Palette.Text3, mono: true);
            percentView.SetPadding(0, UiKit.Dp(6), 0, 0);
            card.AddView(percentView);

            var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(cancel));
        }, () =>
        {
            modalClosed = true;
            cts.Cancel();
        });

        try
        {
            SetStatus($"正在下载更新 v{info.Version}…");
            var progress = new Progress<UpdateDownloadProgress>(p => RunOnUiThread(() => UpdateProgress(p)));
            var verifiedIntegrity = await AutoUpdater.DownloadAsync(info, destination, progress, token);
            if (IsDestroyed || token.IsCancellationRequested)
                return;

            if (!AutoUpdater.VerifyApkSignature(this, destination, out var verifyError, info.Version, verifiedIntegrity.VersionCode))
            {
                TryDeleteFile(destination);
                modalClosed = true;
                CloseModal();
                ShowMessageDialog("无法安装更新", verifyError + BrowserDownloadNotice,
                    "重新下载", () => _ = DownloadAndInstallAsync(info),
                    browserUrl: info.Apk?.DownloadUrl);
                return;
            }

            modalClosed = true;
            CloseModal();
            SetStatus($"更新 v{info.Version} 已通过大小、SHA-256、版本与签名校验，正在打开系统安装界面…");
            StartInstall(destination);
        }
        catch (System.OperationCanceledException)
        {
            TryDeleteFile(destination + ".part");
            if (ReferenceEquals(_downloadCts, cts))
            {
                SetStatus("已取消下载更新");
                ShowToast($"已取消下载更新（已下载 {lastReceived / 1024d / 1024d:F1} MB）");
            }
        }
        catch (Exception ex)
        {
            TryDeleteFile(destination + ".part");
            if (ReferenceEquals(_downloadCts, cts))
            {
                modalClosed = true;
                CloseModal();
                SetStatus("下载更新失败：" + ex.Message);
                ShowMessageDialog("下载失败", ex.Message + BrowserDownloadNotice,
                    "重试", () => _ = DownloadAndInstallAsync(info),
                    browserUrl: info.Apk?.DownloadUrl);
            }
        }
    }

    /// <summary>
    /// 仅 Wi-Fi 下载设置命中后不再只给一条死路提示：用户可直接去系统 Wi-Fi 面板，
    /// 也可明确选择仅本次使用移动网络（不修改设置），或暂不更新。
    /// </summary>
    private void ShowWifiRequiredDialog(UpdateInfo info)
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("需要 Wi-Fi 才能下载更新",
                $"仅 Wi-Fi 下载已开启 · v{info.Version}", iconRes: Resource.Drawable.ic_wifi, iconColor: Palette.Info));
            var text = UiKit.Text(this, "当前未连接 Wi-Fi，更新尚未下载。", 12.5f, Palette.Text2);
            text.SetLineSpacing(0f, 1.5f);
            card.AddView(text);

            var goWifi = new AuroraButton(this, "去连接 Wi-Fi", Resource.Drawable.ic_wifi, ButtonKind.Primary);
            goWifi.Click += (_, _) =>
            {
                CloseModal();
                if (!ReminderPermissions.TryOpenWifiSettings(this))
                    ShowToast("未能打开 Wi-Fi 设置，请从系统设置进入 WLAN");
            };
            card.AddView(goWifi, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(46)) { TopMargin = UiKit.Dp(16) });

            var mobile = new AuroraButton(this, "本次使用移动网络更新", Resource.Drawable.ic_download, ButtonKind.Secondary);
            mobile.Click += (_, _) =>
            {
                CloseModal();
                _ = DownloadAndInstallAsync(info, allowMobileDataThisTime: true);
            };
            card.AddView(mobile, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(8) });

            var later = new AuroraButton(this, "暂不更新", 0, ButtonKind.Ghost);
            later.Click += (_, _) => CloseModal();
            card.AddView(later, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(4) });

            var note = UiKit.Text(this, "仅本次使用移动网络，不会关闭「仅 Wi-Fi 下载」设置。", 10f, Palette.Text4);
            note.SetLineSpacing(0f, 1.38f);
            note.SetPadding(0, UiKit.Dp(3), 0, 0);
            card.AddView(note);
        });
    }

    private void StartInstall(string apkPath)
    {
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O &&
            PackageManager != null && !PackageManager.CanRequestPackageInstalls())
        {
            _pendingInstallPath = apkPath;
            ShowMessageDialog("需要允许安装应用",
                "请在系统设置中允许 CheckinHub 安装应用，返回后将继续安装。",
                "去设置", () =>
                {
                    try
                    {
                        var intent = new Intent(global::Android.Provider.Settings.ActionManageUnknownAppSources,
                            global::Android.Net.Uri.Parse("package:" + PackageName));
                        intent.AddFlags(ActivityFlags.NewTask);
                        StartActivity(intent);
                    }
                    catch (Exception)
                    {
                        try
                        {
                            StartActivity(new Intent(global::Android.Provider.Settings.ActionSecuritySettings));
                        }
                        catch
                        {
                            // 打不开系统设置时由下方提示引导
                        }
                    }
                });
            return;
        }

        InstallApk(apkPath);
    }

    private void ResumePendingInstall()
    {
        if (string.IsNullOrEmpty(_pendingInstallPath))
            return;
        if (Build.VERSION.SdkInt >= BuildVersionCodes.O &&
            PackageManager != null && !PackageManager.CanRequestPackageInstalls())
            return;
        var path = _pendingInstallPath;
        _pendingInstallPath = null;
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
            InstallApk(path!);
    }

    private void InstallApk(string apkPath)
    {
        try
        {
            if (!File.Exists(apkPath))
            {
                ShowMessageDialog("无法启动安装", "更新包文件不存在，请重新下载更新。");
                return;
            }

            var uri = ApkFileProvider.UriFor(Path.GetFileName(apkPath));
            var intent = new Intent(Intent.ActionView);
            intent.SetDataAndType(uri, "application/vnd.android.package-archive");
            intent.ClipData = ClipData.NewRawUri(Path.GetFileName(apkPath), uri);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.NewTask);
            StartActivity(intent);
            SetStatus("已打开系统安装界面，请按提示完成更新");
        }
        catch (Exception ex)
        {
            ShowMessageDialog("无法启动安装", ex.Message);
        }
    }

    private const string BrowserDownloadNotice =
        "\n\n提示：请确认安装包来自 CheckinHub 的 Gitee 发行版（或 GitHub Releases）。";

    private void ShowMessageDialog(
        string title, string message, string? actionLabel = null, Action? onAction = null, string? browserUrl = null,
        string dismissLabel = "取消")
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader(title, null, iconRes: Resource.Drawable.ic_info_circle));
            var hasUrl = !string.IsNullOrWhiteSpace(browserUrl);
            var bodyText = message;
            if (hasUrl && !message.Contains(browserUrl!, StringComparison.Ordinal))
                bodyText = message + "\n\n下载页面：" + browserUrl;
            var text = UiKit.Text(this, bodyText, 12.5f, Palette.Text2);
            text.SetLineSpacing(0, 1.5f);
            card.AddView(text);

            if (hasUrl)
            {
                var url = browserUrl!.Trim();
                var urlView = UiKit.Text(this, url, 11.5f, Palette.Accent, mono: true);
                urlView.SetLineSpacing(0, 1.35f);
                urlView.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
                urlView.Background = UiKit.RoundRect(Palette.AccentSoft, 10, Palette.Alpha(Palette.Accent, 0.28f), 1);
                urlView.LongClickable = true;
                urlView.Clickable = true;
                void CopyUrl()
                {
                    UiKit.Haptic(urlView);
                    CopyToClipboard("url", url);
                    ShowToast("已复制网址：" + url);
                }
                urlView.Click += (_, _) => CopyUrl();
                urlView.LongClick += (_, e) =>
                {
                    CopyUrl();
                    e.Handled = true;
                };
                card.AddView(urlView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    TopMargin = UiKit.Dp(10),
                });

                var copy = new AuroraButton(this, "复制网址", Resource.Drawable.ic_copy, ButtonKind.Secondary);
                copy.Click += (_, _) => CopyUrl();
                card.AddView(copy, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40))
                {
                    TopMargin = UiKit.Dp(8),
                });

                var browser = new AuroraButton(this, "用浏览器打开", Resource.Drawable.ic_arrow_right, ButtonKind.Secondary);
                browser.Click += (_, _) =>
                {
                    CloseModal();
                    OpenInBrowser(url);
                };
                card.AddView(browser, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40))
                {
                    TopMargin = UiKit.Dp(8),
                });
            }

            var buttons = new List<View>();
            if (actionLabel != null && onAction != null)
            {
                var action = new AuroraButton(this, actionLabel, 0, ButtonKind.Primary);
                action.Click += (_, _) =>
                {
                    CloseModal();
                    onAction();
                };
                buttons.Add(action);
            }

            var close = new AuroraButton(this, dismissLabel, 0, ButtonKind.Secondary);
            close.Click += (_, _) => CloseModal();
            buttons.Insert(0, close);
            card.AddView(BuildModalFooter(buttons.ToArray()));
        });
    }

    private void OpenInBrowser(string url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            ShowMessageDialog("无法打开浏览器",
                "没有可用的下载地址。请手动打开手机浏览器，进入 Gitee 仓库的发行版页面下载最新 APK。");
            return;
        }

        try
        {
            var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse(url)!);
            intent.AddFlags(ActivityFlags.NewTask);
            StartActivity(intent);
        }
        catch (Exception)
        {
            ShowMessageDialog("无法打开浏览器",
                "没有找到可用的浏览器。请手动打开手机浏览器 → 进入 Gitee 发行版页面 → 找到最新版本并下载 APK：\n" + url);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // 忽略清理失败
        }
    }
}
