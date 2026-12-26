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
            caption.AddView(UiKit.Text(this, "免复制链接 · 登录直读", 12.5f, Palette.Violet, bold: true));
            block.AddView(caption);

            var candidates = GachaLoginService.FindStoredLogins(_profile, rule.GameKey);
            if (candidates.Count > 0)
            {
                var first = candidates[0];
                var summary = UiKit.Text(this, candidates.Count == 1
                    ? $"已找到本机登录：{first.Account.DisplayName} · {first.Role.Name} · UID {first.Role.Uid}"
                    : $"已找到 {candidates.Count} 个已登录角色，可选择账号读取", 10.5f, Palette.Text2);
                summary.SetLineSpacing(0f, 1.32f);
                summary.SetPadding(0, UiKit.Dp(4), 0, 0);
                block.AddView(summary);
            }

            var loginButton = new AuroraButton(this,
                candidates.Count > 0 ? (candidates.Count == 1 ? "用已登录账号读取" : $"选择已登录账号读取（{candidates.Count}）") : "扫码登录米游社读取",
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
                var relogin = new AuroraButton(this, "扫码登录 / 重新授权", Resource.Drawable.ic_qr_code, ButtonKind.Secondary, small: true);
                relogin.Enabled = !_gachaFetching;
                relogin.Click += (_, _) => { if (!_gachaFetching) ShowGachaQrLoginDialog(rule.GameKey); };
                block.AddView(relogin, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)) { TopMargin = UiKit.Dp(6) });
            }

            var explain = UiKit.Text(this, "复用本 App 已登录的米游社账号时无需再扫码。扫码只读取抽卡记录，不添加签到账号、不保存新登录态；签发的只读授权仅在本次内存中使用。", 10f, Palette.Text3);
            explain.SetLineSpacing(0f, 1.38f);
            explain.SetPadding(0, UiKit.Dp(6), 0, 0);
            block.AddView(explain);
        }
        else if (rule.GameKey == "hsr")
        {
            var note = UiKit.Text(this, "星铁暂不支持登录直读", 12f, Palette.Amber, bold: true);
            block.AddView(note);
            var detail = UiKit.Text(this, "官方 genAuthKey 不能为星铁标准跃迁签发有效记录链接（社区客户端目前也无可用实现）。请继续用下方官方分享链接，或用 UIGF / SRGF 文件离线导入。", 10.5f, Palette.Text2);
            detail.SetLineSpacing(0f, 1.4f);
            detail.SetPadding(0, UiKit.Dp(4), 0, 0);
            block.AddView(detail);
        }
        else if (rule.GameKey == "wuwa")
        {
            var note = UiKit.Text(this, "鸣潮使用官方唤取记录分享链接，或导入其他工具导出的记录文件。", 10.5f, Palette.Text2);
            note.SetLineSpacing(0f, 1.4f);
            block.AddView(note);
        }
        panel.AddView(block);
    }

    private void ShowGachaStoredLoginChooser(IReadOnlyList<GachaStoredLogin> candidates)
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("选择要读取的米游社账号", "使用 App 已保存的加密登录态，仅签发抽卡只读授权", iconRes: Resource.Drawable.ic_log_in));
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
            ShowToast("当前环境不支持米游社扫码读取，请使用链接或文件导入");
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
            status.Text = "正在生成官方登录二维码…";
            hint.Text = "二维码由米游社官方登录接口生成";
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
                hint.Text = "接口没有返回可用的二维码内容，请刷新重试";
                refresh.Enabled = true;
                return;
            }
            qrBitmap = bitmap;
            qrView.SetImage(bitmap, QrVisualState.Waiting);
            hint.Text = "另一台设备：打开米游社 App → 扫一扫 → 确认登录\n同一台手机：保存二维码并打开米游社 App → 扫一扫右上角相册识别 → 确认登录";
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
            card.AddView(BuildModalHeader("米游社登录 · 仅读取抽卡记录",
                $"{rule.DisplayName} · 只读，不添加签到账号、不保存新登录态", iconRes: Resource.Drawable.ic_qr_code, iconColor: Palette.Violet));
            qrView = new QrCodeView(this) { MotionEnabled = _motionEnabled };
            card.AddView(qrView, new LinearLayout.LayoutParams(UiKit.Dp(264), UiKit.Dp(264))
            {
                Gravity = GravityFlags.CenterHorizontal,
                TopMargin = UiKit.Dp(4),
            });
            status = UiKit.Text(this, "正在生成官方登录二维码…", 12f, Palette.Text2, bold: true);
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
                    ShowToast("当前系统未能保存二维码；请用另一台设备扫描本机屏幕上的二维码");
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
                    ? "二维码已存入相册并打开米游社；请在扫一扫右上角从相册识别并确认登录"
                    : "二维码已存入相册；请手动打开米游社 App，在扫一扫右上角从相册识别");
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
                    status.Text = "已扫码，请在米游社手机上确认登录";
                    break;
                case QrPollState.Expired:
                case QrPollState.Cancelled:
                    qrView.SetState(QrVisualState.Expired);
                    status.SetTextColor(Palette.Danger);
                    status.Text = result.State == QrPollState.Cancelled ? "已取消登录" : "二维码已过期";
                    hint.Text = "请点击「刷新二维码」重新获取";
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
                    status.Text = "登录成功，正在签发抽卡只读授权…";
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
                        status.Text = "登录成功，但自动签发未成功";
                        hint.Text = issued.Error + "\n请关闭后用官方分享链接或 UIGF/SRGF 文件导入，已有记录不受影响。";
                        refresh.Enabled = true;
                        return;
                    }
                    status.Text = "只读授权已签发，正在读取抽卡记录…";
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
            hint.Text = "请点击「刷新二维码」重新获取";
            refresh.Enabled = true;
            save.Enabled = false;
        }
    }
}
