using Android.Content;
using Android.Graphics;
using Android.OS;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 抽卡记录的低门槛授权：已有米游社登录态直接签发；没有则只读专用官方扫码，不创建签到账号。
public partial class MainActivity
{
    private void AppendGachaLoginMethods(LinearLayout panel, GachaGameRule rule)
    {
        var block = new LinearLayout(this) { Orientation = Orientation.Vertical };
        block.SetPadding(0, UiKit.Dp(12), 0, 0);
        if (GachaLoginService.SupportsDirectLogin(rule.GameKey))
        {
            var caption = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            caption.SetGravity(GravityFlags.CenterVertical);
            caption.AddView(UiKit.Icon(this, Resource.Drawable.ic_log_in, 19, Palette.Violet),
                new LinearLayout.LayoutParams(UiKit.Dp(19), UiKit.Dp(19)) { RightMargin = UiKit.Dp(7) });
            caption.AddView(UiKit.Text(this, "登录直读", 12.5f, Palette.Violet, bold: true));
            block.AddView(caption);

            var candidates = GachaLoginService.FindStoredLogins(_profile, rule.GameKey);
            if (candidates.Count > 0)
            {
                var first = candidates[0];
                var summary = UiKit.Text(this, candidates.Count == 1
                    ? $"已登录 · {first.Account.DisplayName} · UID {first.Role.Uid}"
                    : $"已登录 {candidates.Count} 个账号", 10.5f, Palette.Text2);
                summary.SetLineSpacing(0f, 1.32f);
                summary.SetPadding(0, UiKit.Dp(4), 0, 0);
                block.AddView(summary);
            }

            var loginButton = new AuroraButton(this,
                candidates.Count > 0 ? (candidates.Count == 1 ? "一键读取" : $"选择账号读取（{candidates.Count}）") : "扫码登录读取",
                candidates.Count > 0 ? Resource.Drawable.ic_log_in : Resource.Drawable.ic_qr_code,
                ButtonKind.Primary, small: true);
            loginButton.Enabled = !_gachaFetching;
            loginButton.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                var fresh = GachaLoginService.FindStoredLogins(_profile, rule.GameKey);
                if (fresh.Count == 1)
                    _ = FetchGachaFromStoredLoginAsync(fresh[0]);
                else if (fresh.Count > 1)
                    ShowGachaStoredLoginChooser(fresh);
                else
                    ShowGachaQrLoginDialog(rule.GameKey);
            };
            block.AddView(loginButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(8) });

            if (candidates.Count > 0)
            {
                var relogin = new AuroraButton(this, "切换账号 / 重新授权", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, small: true);
                relogin.Enabled = !_gachaFetching;
                relogin.Click += (_, _) => { if (!_gachaFetching) ShowGachaQrLoginDialog(rule.GameKey); };
                block.AddView(relogin, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)) { TopMargin = UiKit.Dp(6) });
            }

        }
        else if (rule.GameKey == "hsr")
        {
            block.SetPadding(0, UiKit.Dp(12), 0, 0);
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.AddView(UiKit.Icon(this, Resource.Drawable.ic_info_circle, 16, Palette.Amber),
                new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { RightMargin = UiKit.Dp(6) });
            row.AddView(UiKit.Text(this, "星铁暂不支持登录直读", 11.5f, Palette.Amber, bold: true));
            block.AddView(row);
        }
        if (block.ChildCount > 0) panel.AddView(block);
    }

    private void ShowGachaStoredLoginChooser(IReadOnlyList<GachaStoredLogin> candidates)
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("选择米游社账号", "用已有登录读取抽卡记录", iconRes: Resource.Drawable.ic_log_in));
            foreach (var candidate in candidates)
            {
                var login = candidate;
                var button = new AuroraButton(this, login.Label, 0, ButtonKind.Secondary, small: true);
                button.Click += (_, _) =>
                {
                    CloseModal();
                    _ = FetchGachaFromStoredLoginAsync(login);
                };
                card.AddView(button, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(7) });
            }
            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(cancel));
        });
    }

    private void ShowGachaQrLoginDialog(string gameKey)
    {
        if (_registry.Get(Community.MiHoYo) is not MiHoYoAdapter adapter)
        {
            ShowToast("这里暂不支持扫码读取，请用其他方式");
            return;
        }
        var rule = GachaGameCatalog.Get(gameKey);
        if (rule == null) return;
        var cts = new CancellationTokenSource();
        var closed = false;
        QrCodeView? qrView = null;
        TextView? status = null;
        TextView? hint = null;
        AuroraButton? refresh = null;
        AuroraButton? save = null;
        Bitmap? qrBitmap = null;
        string? savedQrUri = null;

        async Task StartAsync()
        {
            if (closed) return;
            cts.Cancel();
            cts.Dispose();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            if (qrView == null || status == null || hint == null || refresh == null || save == null) return;
            qrBitmap = null;
            refresh.Enabled = false;
            save.Enabled = false;
            qrView.SetLoading();
            status.SetTextColor(Palette.Text2);
            status.Text = "正在生成登录二维码…";
            hint.Text = string.Empty;
            QrLoginSession session;
            try
            {
                session = await adapter.BeginQrLoginAsync(token);
            }
            catch (System.OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (!closed)
                {
                    qrView.SetState(QrVisualState.Error);
                    status.SetTextColor(Palette.Danger);
                    status.Text = "二维码创建失败";
                    hint.Text = ex.Message;
                    refresh.Enabled = true;
                }
                return;
            }
            if (closed || token.IsCancellationRequested) return;
            Bitmap? bitmap = null;
            if (session.ImageBytes is { Length: > 0 } bytes)
                bitmap = BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
            else if (!string.IsNullOrEmpty(session.QrContent))
                bitmap = RenderQrBitmap(session.QrContent);
            if (bitmap == null)
            {
                qrView.SetState(QrVisualState.Error);
                status.SetTextColor(Palette.Danger);
                status.Text = "二维码创建失败";
                hint.Text = "二维码内容为空，请刷新重试";
                refresh.Enabled = true;
                return;
            }
            qrBitmap = bitmap;
            qrView.SetImage(bitmap, QrVisualState.Waiting);
            hint.Text = "另一台设备：用米游社扫一扫并确认\n同一台手机：保存后到米游社相册识别";
            status.SetTextColor(Palette.Text2);
            status.Text = "等待扫码…";
            refresh.Enabled = true;
            save.Enabled = true;
            try
            {
                await PollGachaQrAsync(adapter, gameKey, session, token, qrView, status, hint, refresh, save, () => closed);
            }
            catch (System.OperationCanceledException)
            {
                // 用户刷新或关闭了对话框
            }
            catch (Exception ex)
            {
                if (!closed)
                {
                    qrView.SetState(QrVisualState.Error);
                    status.SetTextColor(Palette.Danger);
                    status.Text = "登录过程出错";
                    hint.Text = ex.Message;
                    refresh.Enabled = true;
                }
            }
        }

        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("米游社扫码登录",
                $"{rule.DisplayName} · 仅读取抽卡记录，不保存新登录", iconRes: Resource.Drawable.ic_qr_code, iconColor: Palette.Violet));
            qrView = new QrCodeView(this) { MotionEnabled = _motionEnabled };
            card.AddView(qrView, new LinearLayout.LayoutParams(UiKit.Dp(264), UiKit.Dp(264))
            {
                Gravity = GravityFlags.CenterHorizontal,
                TopMargin = UiKit.Dp(4),
            });
            status = UiKit.Text(this, "正在生成登录二维码…", 12f, Palette.Text2, bold: true);
            status.Gravity = GravityFlags.CenterHorizontal;
            status.SetPadding(0, UiKit.Dp(12), 0, 0);
            card.AddView(status);
            hint = UiKit.Text(this, string.Empty, 10.5f, Palette.Text3);
            hint.Gravity = GravityFlags.CenterHorizontal;
            hint.SetLineSpacing(0f, 1.4f);
            hint.SetPadding(UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4), 0);
            card.AddView(hint);

            save = new AuroraButton(this, "保存二维码并打开米游社", Resource.Drawable.ic_download, ButtonKind.Secondary, small: true);
            save.Enabled = false;
            save.Click += (_, _) =>
            {
                if (closed || qrBitmap == null) return;
                if (!TrySaveGachaQrToGallery(qrBitmap, out var uri))
                {
                    ShowToast("二维码保存失败，请用另一台设备扫描本机屏幕");
                    return;
                }
                savedQrUri = uri;
                bool opened = false;
                try
                {
                    var launch = PackageManager?.GetLaunchIntentForPackage("com.mihoyo.hyperion");
                    if (launch != null)
                    {
                        launch.AddFlags(ActivityFlags.NewTask);
                        StartActivity(launch);
                        opened = true;
                    }
                }
                catch
                {
                    opened = false;
                }
                ShowToast(opened
                    ? "已存入相册并打开米游社，请从扫一扫右上角识别"
                    : "已存入相册，请到米游社扫一扫右上角从相册识别");
            };
            card.AddView(save, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(10) });
            refresh = new AuroraButton(this, "刷新二维码", Resource.Drawable.ic_refresh, ButtonKind.Secondary);
            refresh.Click += async (_, _) => await StartAsync();
            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(refresh, cancel));

            qrView.Post(async () => await StartAsync());
        }, () =>
        {
            closed = true;
            cts.Cancel();
            // 登录码是短期凭据，流程结束就尝试清掉刚写入相册的临时副本；失败不影响导入。
            if (!string.IsNullOrEmpty(savedQrUri))
            {
                try
                {
                    var mediaUri = global::Android.Net.Uri.Parse(savedQrUri!);
                    if (mediaUri != null) ContentResolver?.Delete(mediaUri, null, null);
                }
                catch { }
                savedQrUri = null;
            }
        });
    }

    private bool TrySaveGachaQrToGallery(Bitmap bitmap, out string? savedUri)
    {
        savedUri = null;
        if (Build.VERSION.SdkInt < BuildVersionCodes.Q) return false; // 旧系统不额外申请存储权限
        try
        {
#pragma warning disable CA1422
            var uri = global::Android.Provider.MediaStore.Images.Media.InsertImage(
                ContentResolver, bitmap, "CheckinHub临时登录码", "仅用于米游社扫码登录抽卡记录；完成或取消后由 CheckinHub 清理");
#pragma warning restore CA1422
            if (string.IsNullOrWhiteSpace(uri)) return false;
            savedUri = uri;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task PollGachaQrAsync(
        MiHoYoAdapter adapter, string gameKey, QrLoginSession session, CancellationToken token,
        QrCodeView qrView, TextView status, TextView hint, AuroraButton refresh, AuroraButton save, Func<bool> isClosed)
    {
        var deadline = DateTimeOffset.Now.AddMinutes(3);
        while (!token.IsCancellationRequested && DateTimeOffset.Now < deadline)
        {
            await Task.Delay(1500, token);
            var result = await adapter.PollQrLoginAsync(session, token);
            if (token.IsCancellationRequested || isClosed()) return;
            switch (result.State)
            {
                case QrPollState.Pending:
                    status.SetTextColor(Palette.Text2);
                    status.Text = string.IsNullOrWhiteSpace(result.Message) ? "等待扫码…" : result.Message;
                    break;
                case QrPollState.Scanned:
                    qrView.SetState(QrVisualState.Scanned);
                    status.SetTextColor(Palette.Info);
                    status.Text = "已扫码，请在手机上确认";
                    break;
                case QrPollState.Expired:
                case QrPollState.Cancelled:
                    qrView.SetState(QrVisualState.Expired);
                    status.SetTextColor(Palette.Danger);
                    status.Text = result.State == QrPollState.Cancelled ? "已取消登录" : "二维码已过期";
                    hint.Text = "请刷新二维码";
                    refresh.Enabled = true;
                    save.Enabled = false;
                    return;
                case QrPollState.Failed:
                    qrView.SetState(QrVisualState.Error);
                    status.SetTextColor(Palette.Danger);
                    status.Text = "登录失败";
                    hint.Text = result.Message;
                    refresh.Enabled = true;
                    save.Enabled = false;
                    return;
                case QrPollState.Confirmed:
                    status.SetTextColor(Palette.Success);
                    status.Text = "登录成功，正在授权…";
                    qrView.SetState(QrVisualState.Done);
                    refresh.Enabled = false;
                    save.Enabled = false;
                    GachaIssuedAuthorization issued;
                    try
                    {
                        issued = await adapter.AuthorizeGachaFromQrAsync(session, result, gameKey, token);
                    }
                    catch (System.OperationCanceledException)
                    {
                        return;
                    }
                    if (token.IsCancellationRequested || isClosed()) return;
                    if (!issued.Ok)
                    {
                        qrView.SetState(QrVisualState.Error);
                        status.SetTextColor(Palette.Danger);
                        status.Text = "已登录，签发未完成";
                        hint.Text = issued.Error + "\n可改用备份导入或分享链接。";
                        refresh.Enabled = true;
                        return;
                    }
                    status.Text = "授权成功，正在读取…";
                    await Task.Delay(_motionEnabled ? 360 : 80);
                    if (isClosed()) return;
                    CloseModal();
                    await FetchGachaFromIssuedAsync(gameKey, issued);
                    return;
            }
        }
        if (!token.IsCancellationRequested && !isClosed())
        {
            qrView.SetState(QrVisualState.Expired);
            status.SetTextColor(Palette.Danger);
            status.Text = "二维码已过期";
            hint.Text = "请刷新二维码";
            refresh.Enabled = true;
            save.Enabled = false;
        }
    }
}
