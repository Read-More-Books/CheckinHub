using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Webkit;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    // ---------------- 弹窗标题 / 通用块 ----------------

    private LinearLayout BuildModalHeader(string title, string? subtitle, int? iconRes = null, Color? iconColor = null)
    {
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(0, 0, 0, UiKit.Dp(12));

        if (iconRes.HasValue)
        {
            var box = new FrameLayout(this);
            box.Background = UiKit.RoundRect(Palette.AccentSoft, 12, Palette.Alpha(Palette.Accent, 0.22f), 1);
            var icon = UiKit.Icon(this, iconRes.Value, 26, iconColor ?? Palette.Accent);
            icon.LayoutParameters = new FrameLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { Gravity = GravityFlags.Center };
            box.AddView(icon);
            header.AddView(box, new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)));
        }

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.SetPadding(iconRes.HasValue ? UiKit.Dp(12) : 0, 0, 0, 0);
        col.AddView(UiKit.Text(this, title, Hierarchy.ModalTitleSize, Palette.Text, bold: true));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = UiKit.Text(this, subtitle!, Hierarchy.DescriptionSize, Palette.Text2);
            sub.SetLineSpacing(0, 1.4f);
            sub.SetPadding(0, UiKit.Dp(3), 0, 0);
            col.AddView(sub);
        }

        header.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return header;
    }

    private LinearLayout BuildModalHeader(string title, string? subtitle, Community community)
    {
        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetPadding(0, 0, 0, UiKit.Dp(12));
        header.AddView(new CommunityIconView(this, community, 32));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.SetPadding(UiKit.Dp(10), 0, 0, 0);
        col.AddView(UiKit.Text(this, title, Hierarchy.ModalTitleSize, Palette.Text, bold: true));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = UiKit.Text(this, subtitle!, Hierarchy.DescriptionSize, Palette.Text2);
            sub.SetLineSpacing(0, 1.4f);
            sub.SetPadding(0, UiKit.Dp(3), 0, 0);
            col.AddView(sub);
        }

        header.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return header;
    }

    private LinearLayout BuildModalFooter(params View[] views)
    {
        var footer = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        footer.SetGravity(GravityFlags.End | GravityFlags.CenterVertical);
        footer.SetPadding(0, UiKit.Dp(16), 0, 0);
        foreach (var view in views)
        {
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(44))
            {
                LeftMargin = UiKit.Dp(8),
            };
            if (view is TextView textView && textView.TextSize > 12f)
                lp.Height = ViewGroup.LayoutParams.WrapContent;
            footer.AddView(view, lp);
        }

        return footer;
    }

    // ---------------- 添加账号入口 ----------------

    private void ShowAddCommunityDialog()
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("添加账号", "选择要登录的社区", iconRes: Resource.Drawable.ic_plus));
            card.AddView(UiKit.Divider(this));
            foreach (var community in new[] { Community.MiHoYo, Community.Kuro, Community.Skland, Community.Netease })
            {
                var count = _profile.Accounts.Count(a => a.Community == community);
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(UiKit.Dp(6), UiKit.Dp(10), UiKit.Dp(6), UiKit.Dp(10));
                row.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 9), Palette.InkAlpha(20), 9);
                row.Clickable = true;
                row.AddView(new CommunityIconView(this, community, 28));
                var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
                col.SetPadding(UiKit.Dp(10), 0, 0, 0);
                col.AddView(UiKit.Text(this, community.DisplayName(), 12.5f, Palette.Text, bold: true));
                col.AddView(UiKit.Text(this, community.Subtitle(), 10.5f, Palette.Text3));
                row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                if (count > 0)
                {
                    var badge = BuildBadge($"{count} 个账号", true);
                    row.AddView(badge);
                }

                row.AddView(UiKit.Icon(this, Resource.Drawable.ic_arrow_right, 16, Palette.Text3));
                var target = community;
                row.Click += (_, _) =>
                {
                    CloseModal();
                    ShowAddMethodDialog(target, null);
                };
                card.AddView(row);
            }
        });
    }

    private void ShowAddMethodDialog(Community community, AccountRecord? target)
    {
        var adapter = _registry.Get(community);
        OpenModal(card =>
        {
            var title = target == null ? $"添加{community.DisplayName()}账号" : $"重新登录 · {community.DisplayName()}";
            var subtitle = target == null ? $"选择登录方式 · {community.DisplayName()}" : $"更新「{AccountName(target)}」的登录凭据";
            card.AddView(BuildModalHeader(title, subtitle, community));
            card.AddView(UiKit.Divider(this));

            void AddMethod(int iconRes, string name, string desc, Action action)
            {
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(UiKit.Dp(8), UiKit.Dp(11), UiKit.Dp(8), UiKit.Dp(11));
                row.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 9), Palette.InkAlpha(20), 9);
                row.Clickable = true;
                row.AddView(UiKit.Icon(this, iconRes, 18, Palette.Accent));
                var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
                col.SetPadding(UiKit.Dp(10), 0, 0, 0);
                col.AddView(UiKit.Text(this, name, 12.5f, Palette.Text, bold: true));
                var descView = UiKit.Text(this, desc, 10.5f, Palette.Text3);
                descView.SetLineSpacing(0, 1.35f);
                col.AddView(descView);
                row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                row.AddView(UiKit.Icon(this, Resource.Drawable.ic_arrow_right, 15, Palette.Text4));
                row.Click += (_, _) =>
                {
                    CloseModal();
                    action();
                };
                card.AddView(row);
            }

            void AddImportMethod()
            {
                var importLabel = community == Community.MiHoYo ? "导入 Token" : "手动导入凭据";
                var importDesc = community switch
                {
                    Community.MiHoYo => "手动导入 · 粘贴米游社 Cookie（仅 Token 只能游戏签到）",
                    Community.Kuro => "手动导入 · 粘贴库街区 JSON、用户ID Token 或 JWT",
                    Community.Skland => "手动导入 · 粘贴森空岛 cred / token JSON 或鹰角登录 token",
                    _ => "手动导入 · 粘贴包含 uid、token、cookies 的 JSON",
                };
                AddMethod(Resource.Drawable.ic_key, importLabel, importDesc, () => ShowManualImportDialog(community, target));
            }

            void AddQrMethod()
            {
                if (!adapter.SupportsQrLogin)
                    return;
                var qrDesc = community switch
                {
                    Community.MiHoYo => "备用 · 需用另一台设备扫描本机屏幕（获取完整会话）",
                    Community.Skland => "备用 · 需用另一台设备打开森空岛 App 扫描本机屏幕",
                    _ => "备用 · 需用另一台设备打开网易大神 App 扫描本机屏幕",
                };
                AddMethod(Resource.Drawable.ic_qr_code, "扫码登录", qrDesc, () => ShowQrLoginDialog(community, target));
            }

            // 手机端登录路径排序：同机完成的手机号登录为主路径，手动导入次之，扫码放最末位。
            if (adapter is IPasswordLoginAdapter passwordAdapter && passwordAdapter.SupportsPasswordLogin)
            {
                var passwordDesc = community == Community.MiHoYo
                    ? "官方已提供 · 米游社账号 / 手机号 / 邮箱 + 密码，同机完成（必要时弹出官方滑块验证）"
                    : "官方已提供 · 账号 + 密码，同机完成";
                AddMethod(Resource.Drawable.ic_key, "账号密码登录", passwordDesc, () => ShowPasswordLoginDialog(community, target));
            }

            if (adapter is IPhoneLoginAdapter phoneAdapter)
            {
                var desc = community switch
                {
                    Community.Netease => "手机号 + 验证码 / 邮箱 + 密码，后台自动登录；异常时切换官方登录页",
                    Community.MiHoYo => "推荐 · 手机号 + 短信验证码，同机完成（必要时弹出官方滑块验证）",
                    _ when phoneAdapter.RequiresCaptcha => "推荐 · 手机号 + 短信验证码（需完成官方滑块验证，不会挤掉手机 App）",
                    _ => "推荐 · 手机号 + 短信验证码，同机即可完成并自动拉取游戏角色",
                };
                var label = community == Community.Netease ? "手机号 / 邮箱登录" : "手机号登录";
                AddMethod(Resource.Drawable.ic_phone, label, desc, () => ShowPhoneLoginDialog(community, target));
                AddImportMethod();
                AddQrMethod();
            }
            else
            {
                AddImportMethod();
                AddQrMethod();
            }

            var secure = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            secure.SetGravity(GravityFlags.CenterVertical);
            secure.SetPadding(UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(8), 0);
            secure.AddView(UiKit.Icon(this, Resource.Drawable.ic_lock, 13, Palette.Accent));
            var secureText = UiKit.Text(this, "凭据使用 Android Keystore（AES-256-GCM）加密保存在本机", 10f, Palette.Text3);
            secureText.SetPadding(UiKit.Dp(6), 0, 0, 0);
            secure.AddView(secureText);
            card.AddView(secure);

            card.AddView(BuildModalFooter(BuildCancelButton()));
        });
    }

    private AuroraButton BuildCancelButton()
    {
        var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
        cancel.Click += (_, _) => CloseModal();
        return cancel;
    }

    // ---------------- 手动导入 ----------------

    private void ShowManualImportDialog(Community community, AccountRecord? target)
    {
        var adapter = _registry.Get(community);
        var cts = new CancellationTokenSource();
        var closed = false;

        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("手动导入凭据", adapter.ImportHint.Replace("DPAPI", "Android Keystore"), community));

            var input = new EditText(this);
            input.SetTextSize(ComplexUnitType.Sp, 12f);
            input.Typeface = UiKit.Mono(false);
            input.SetTextColor(Palette.Text);
            input.SetHintTextColor(Palette.Text4);
            input.Hint = "在此粘贴凭据内容…";
            input.Gravity = GravityFlags.Top | GravityFlags.Start;
            input.SetPadding(UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10));
            input.InputType = InputTypes.ClassText | InputTypes.TextFlagMultiLine;
            input.SetMinLines(5);
            input.SetMaxLines(8);
            input.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            var inputLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(136))
            {
                TopMargin = UiKit.Dp(4),
            };
            card.AddView(input, inputLp);

            var error = UiKit.Text(this, string.Empty, 11f, Palette.Danger);
            error.SetPadding(0, UiKit.Dp(6), 0, 0);
            error.Visibility = ViewStates.Gone;
            card.AddView(error);

            var pasteRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            pasteRow.SetGravity(GravityFlags.End);
            pasteRow.SetPadding(0, UiKit.Dp(8), 0, 0);
            var paste = new AuroraButton(this, "从剪贴板粘贴", Resource.Drawable.ic_copy, ButtonKind.Secondary, true);
            paste.Click += (_, _) =>
            {
                var manager = GetSystemService(ClipboardService) as global::Android.Content.ClipboardManager;
                var text = manager?.PrimaryClip?.GetItemAt(0)?.CoerceToText(this)?.ToString() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(text))
                {
                    ShowToast("剪贴板为空");
                    return;
                }

                input.Text = text.Trim();
                input.SetSelection(input.Text.Length);
                error.Visibility = ViewStates.Gone;
            };
            pasteRow.AddView(paste);
            card.AddView(pasteRow);

            var cancel = BuildCancelButton();
            var save = new AuroraButton(this, "校验并保存", Resource.Drawable.ic_check, ButtonKind.Primary);
            save.Click += async (_, _) =>
            {
                var text = input.Text?.Trim() ?? string.Empty;
                if (text.Length == 0)
                {
                    error.Text = "请先粘贴凭据内容";
                    error.Visibility = ViewStates.Visible;
                    return;
                }

                error.Visibility = ViewStates.Gone;
                save.SetLoading(true, "校验中…");
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(50));
                    var account = await adapter.ImportAsync(text, timeout.Token);
                    if (closed)
                        return;
                    if (account == null)
                    {
                        error.Text = "凭据内容无法解析，请检查后重试";
                        error.Visibility = ViewStates.Visible;
                        save.SetLoading(false);
                        return;
                    }

                    closed = true;
                    CloseModal();
                    await SaveNewAccountAsync(account, target);
                }
                catch (System.OperationCanceledException) when (cts.IsCancellationRequested)
                {
                    // 弹窗已关闭
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        error.Text = ex.Message;
                        error.Visibility = ViewStates.Visible;
                        save.SetLoading(false);
                    }
                }
            };
            card.AddView(BuildModalFooter(cancel, save));
            input.Post(() => input.RequestFocus());
        }, () =>
        {
            closed = true;
            cts.Cancel();
        });
    }

    private async Task SaveNewAccountAsync(AccountRecord account, AccountRecord? replaceTarget = null)
    {
        var existing = _profile.Accounts.FirstOrDefault(a =>
            a.Community == account.Community &&
            !string.IsNullOrEmpty(account.Identity) &&
            a.Identity == account.Identity);
        if (existing == null)
        {
            existing = _profile.Accounts.FirstOrDefault(a =>
                a.Community == account.Community &&
                account.Roles.Any(role =>
                    !string.IsNullOrEmpty(role.Uid) &&
                    a.Roles.Any(old => old.Uid == role.Uid)));
        }

        // 从已有账号的「重新登录」进入时，把新会话写回用户指定的账号槽。
        // 若完整登录返回的是另一个已有/新的身份，仍按身份或角色 UID 归并，不覆盖原账号。
        if (existing == null && replaceTarget != null &&
            replaceTarget.Community == account.Community && _profile.Accounts.Contains(replaceTarget) &&
            (string.IsNullOrWhiteSpace(account.Identity) || string.IsNullOrWhiteSpace(replaceTarget.Identity) ||
             account.Identity == replaceTarget.Identity))
        {
            existing = replaceTarget;
        }

        if (existing != null)
        {
            existing.Secrets = account.Secrets;
            existing.DisplayName = account.DisplayName;
            existing.Meta = account.Meta;
            existing.LastCheckinSummary = "凭据已更新";
            if (string.IsNullOrWhiteSpace(existing.Identity) && !string.IsNullOrWhiteSpace(account.Identity))
                existing.Identity = account.Identity;
            if (ReferenceEquals(existing, replaceTarget) && existing.Roles.Count == 0 && account.Roles.Count > 0)
                existing.Roles = account.Roles;
        }
        else
        {
            _profile.Accounts.Add(account);
        }

        SetStatus($"正在保存账号：{AccountName(account)}…");
        UpdateStatusBar();
        _store.Save(_profile);
        RebuildNav();
        var target = existing ?? account;

        // 网易大神刚完成官方签名登录，uid/cst/cookies 已在手中；再次走签名交换校验只会让保存后再卡 10 秒以上。
        if (account.Community == Community.Netease)
        {
            SetSession(target.Id, SessionPhase.LoggedIn, OnlineLabel(DateTimeOffset.Now));
            _lastValidationAt = DateTimeOffset.Now;
            _store.Save(_profile);
            SetStatus($"账号已保存：{AccountName(target)}（已登录）· {DateTime.Now:HH:mm}");
            UpdateStatusBar();
            RenderPage();
            ShowToast(existing != null ? "已更新已有账号凭据" : "账号已添加");
            return;
        }

        SetStatus($"已保存账号：{AccountName(target)}");
        UpdateStatusBar();
        RenderPage();

        if (IsBusy)
            return;
        _validating = true;
        SetStatus($"正在校验登录态并拉取角色：{AccountName(target)}…");
        UpdateStatusBar();
        RenderPage();
        await ValidateAccountAsync(target);
        _validating = false;
        _lastValidationAt = DateTimeOffset.Now;
        _store.Save(_profile);
        SetStatus($"账号已保存：{AccountName(target)}（{GetSession(target).Text}）· {DateTime.Now:HH:mm}");
        UpdateStatusBar();
        RenderPage();
        ShowToast(existing != null ? "已更新已有账号凭据" : "账号已添加");
    }

    // ---------------- 扫码登录 ----------------

    private void ShowQrLoginDialog(Community community, AccountRecord? target)
    {
        var adapter = _registry.Get(community);
        if (!adapter.SupportsQrLogin)
        {
            ShowToast($"{community.DisplayName()}不支持扫码登录");
            return;
        }

        var cts = new CancellationTokenSource();
        var closed = false;
        QrCodeView? qrView = null;
        TextView? status = null;
        TextView? hint = null;
        AuroraButton? refresh = null;

        async Task StartAsync()
        {
            if (closed)
                return;
            cts.Cancel();
            cts.Dispose();
            cts = new CancellationTokenSource();
            var token = cts.Token;
            if (qrView == null || status == null || hint == null || refresh == null)
                return;

            refresh.Enabled = false;
            qrView.SetLoading();
            status.SetTextColor(Palette.Text2);
            status.Text = "正在生成二维码…";
            hint.Text = adapter.ImportHint.Split('\n')[0];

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

            if (closed || token.IsCancellationRequested)
                return;

            Bitmap? bitmap = null;
            if (session.ImageBytes is { Length: > 0 } imageBytes)
                bitmap = BitmapFactory.DecodeByteArray(imageBytes, 0, imageBytes.Length);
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

            qrView.SetImage(bitmap, QrVisualState.Waiting);
            hint.Text = session.Hint;
            status.SetTextColor(Palette.Text2);
            status.Text = "等待扫码…";
            refresh.Enabled = true;

            try
            {
                await PollQrAsync(adapter, session, token, qrView, status, hint, refresh, () => closed, target);
            }
            catch (System.OperationCanceledException)
            {
                // 用户刷新或关闭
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
            card.AddView(BuildModalHeader("使用另一台设备扫码登录",
                $"备用方式 · 需要用另一台设备拍摄本机屏幕 · {community.DisplayName()}", community));

            qrView = new QrCodeView(this) { MotionEnabled = _motionEnabled };
            var qrLp = new LinearLayout.LayoutParams(UiKit.Dp(264), UiKit.Dp(264))
            {
                Gravity = GravityFlags.CenterHorizontal,
                TopMargin = UiKit.Dp(4),
            };
            card.AddView(qrView, qrLp);

            status = UiKit.Text(this, "正在生成二维码…", 12f, Palette.Text2, bold: true);
            status.Gravity = GravityFlags.CenterHorizontal;
            status.SetPadding(0, UiKit.Dp(12), 0, 0);
            card.AddView(status);

            hint = UiKit.Text(this, string.Empty, 10.5f, Palette.Text3);
            hint.Gravity = GravityFlags.CenterHorizontal;
            hint.SetLineSpacing(0, 1.4f);
            hint.SetPadding(UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4), 0);
            card.AddView(hint);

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
        });
    }

    private async Task PollQrAsync(
        ICommunityAdapter adapter, QrLoginSession session, CancellationToken token,
        QrCodeView qrView, TextView status, TextView hint, AuroraButton refresh, Func<bool> isClosed,
        AccountRecord? target)
    {
        var deadline = DateTimeOffset.Now.AddMinutes(3);
        while (!token.IsCancellationRequested && DateTimeOffset.Now < deadline)
        {
            await Task.Delay(1500, token);
            QrPollResult result;
            try
            {
                result = await adapter.PollQrLoginAsync(session, token);
            }
            catch (Exception ex) when (ex is not System.OperationCanceledException)
            {
                if (!isClosed())
                {
                    qrView.SetState(QrVisualState.Error);
                    status.SetTextColor(Palette.Danger);
                    status.Text = "状态查询失败";
                    hint.Text = ex.Message;
                    refresh.Enabled = true;
                }

                return;
            }

            if (token.IsCancellationRequested || isClosed())
                return;

            switch (result.State)
            {
                case QrPollState.Pending:
                    status.SetTextColor(Palette.Text2);
                    status.Text = string.IsNullOrWhiteSpace(result.Message) ? "等待扫码…" : result.Message;
                    break;
                case QrPollState.Scanned:
                    qrView.SetState(QrVisualState.Scanned);
                    status.SetTextColor(Palette.Info);
                    status.Text = string.IsNullOrWhiteSpace(result.Message) ? "已扫码，请在手机上确认登录" : result.Message;
                    break;
                case QrPollState.Expired:
                case QrPollState.Cancelled:
                    qrView.SetState(QrVisualState.Expired);
                    status.SetTextColor(Palette.Danger);
                    status.Text = "二维码已过期";
                    hint.Text = "请点击「刷新二维码」重新获取";
                    refresh.Enabled = true;
                    return;
                case QrPollState.Failed:
                    qrView.SetState(QrVisualState.Error);
                    status.SetTextColor(Palette.Danger);
                    status.Text = "登录失败";
                    hint.Text = result.Message;
                    refresh.Enabled = true;
                    return;
                case QrPollState.Confirmed:
                    status.SetTextColor(Palette.Success);
                    status.Text = "登录成功，正在保存…";
                    qrView.SetState(QrVisualState.Done);
                    AccountRecord account;
                    try
                    {
                        account = await adapter.CompleteQrLoginAsync(session, result, token);
                    }
                    catch (Exception ex) when (ex is not System.OperationCanceledException)
                    {
                        if (!isClosed())
                        {
                            qrView.SetState(QrVisualState.Error);
                            status.SetTextColor(Palette.Danger);
                            status.Text = "凭据保存失败";
                            hint.Text = ex.Message;
                            refresh.Enabled = true;
                        }

                        return;
                    }

                    await Task.Delay(_motionEnabled ? 560 : 120);
                    if (!isClosed())
                        CloseModal();
                    await SaveNewAccountAsync(account, target);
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
        }
    }

    private static Bitmap? RenderQrBitmap(string content)
    {
        try
        {
            using var generator = new QRCoder.QRCodeGenerator();
            using var data = generator.CreateQrCode(content, QRCoder.QRCodeGenerator.ECCLevel.M);
            var matrix = data.ModuleMatrix;
            var count = matrix.Count;
            const int quiet = 4;
            var total = count + quiet * 2;
            var module = Math.Max(4, 720 / total);
            var dimension = total * module;
            var bitmap = Bitmap.CreateBitmap(dimension, dimension, Bitmap.Config.Argb8888!);
            using var canvas = new Canvas(bitmap);
            canvas.DrawColor(Color.White);
            using var paint = new Paint(PaintFlags.AntiAlias) { Color = Color.Black };
            for (var y = 0; y < count; y++)
            {
                for (var x = 0; x < count; x++)
                {
                    if (matrix[y][x])
                    {
                        canvas.DrawRect((quiet + x) * module, (quiet + y) * module,
                            (quiet + x + 1) * module, (quiet + y + 1) * module, paint);
                    }
                }
            }

            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    // ---------------- 手机号登录 ----------------

    private const string AndroidCaptchaHtml = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no">
<style>
  html,body{margin:0;height:100%;overflow:hidden;background:#191b2a;color:#e7ebff;font-family:sans-serif}
  body{display:flex;align-items:center;justify-content:center}
  .card{padding:10px 14px;text-align:center;width:100%;box-sizing:border-box}
  h2{margin:0 0 4px;font-size:14px}
  p{margin:0 0 10px;color:#aab1d0;font-size:11.5px;line-height:1.5;min-height:18px}
  button{min-width:200px;min-height:36px;border:0;border-radius:9px;color:#151326;background:linear-gradient(90deg,#aeb7ff,#c7aaff);font-size:13px;font-weight:700}
  button:disabled{opacity:.5}
</style>
<script src="https://static.geetest.com/v4/gt4.js"></script>
</head>
<body>
<div class="card">
  <h2>库街区安全验证</h2>
  <p id="status">正在加载极验验证组件…</p>
  <button id="verify" disabled>正在加载验证组件…</button>
</div>
<script>
(function(){
  var btn=document.getElementById('verify');
  var statusBox=document.getElementById('status');
  var captcha=null, solved=false;
  function post(m){ try{ window.__chNative.post(JSON.stringify(m)); }catch(e){} }
  function setStatus(t){ statusBox.textContent=t; }
  window.__openCaptcha=function(){
    if(solved){ return; }
    if(!captcha){ setStatus('验证组件尚未就绪，请稍候…'); return; }
    setStatus('请完成滑块验证…');
    captcha.showCaptcha();
  };
  function init(){
    if(typeof initGeetest4!=='function'){
      setStatus('极验组件加载失败，请检查网络后点击按钮重试');
      btn.disabled=false; btn.textContent='重新加载验证组件';
      btn.onclick=function(){ location.reload(); };
      post({type:'error',text:'极验组件加载失败，请检查网络后重试'});
      return;
    }
    initGeetest4({captchaId:'ec4aa4174277d822d73f2442a165a2cd',product:'bind',language:'zho',protocol:'https://',timeout:10000},function(instance){
      captcha=instance;
      captcha.onReady(function(){ btn.disabled=false; btn.textContent='点击完成滑块验证'; setStatus('点击按钮，完成滑块后会自动发送短信'); post({type:'ready'}); })
        .onSuccess(function(){
          var r=captcha.getValidate();
          if(r && !solved){ solved=true; btn.disabled=true; btn.textContent='验证通过'; setStatus('验证通过，正在发送短信…'); post({type:'success',payload:r}); }
          else if(!r){ setStatus('没有取得验证结果，请重试'); }
        })
        .onFail(function(){ setStatus('验证未通过，请重新点击按钮重试'); post({type:'status',text:'验证未通过，请重新打开验证后重试'}); })
        .onError(function(){ setStatus('验证组件出错，请重新点击按钮重试'); })
        .onClose(function(){ if(!solved) setStatus('请点击按钮重新打开验证'); });
    });
  }
  btn.addEventListener('click',function(){ if(captcha){ setStatus('请完成滑块验证…'); captcha.showCaptcha(); } });
  if(document.readyState==='complete'){ init(); } else { window.addEventListener('load',init); }
})();
</script>
</body>
</html>
""";

    private void ShowPhoneLoginDialog(Community community, AccountRecord? target)
    {
        if (_registry.Get(community) is not IPhoneLoginAdapter phoneAdapter)
        {
            ShowToast($"{community.DisplayName()}暂不支持手机号登录");
            return;
        }

        if (community == Community.Netease)
        {
            ShowNeteasePhoneLoginDialog(target);
            return;
        }

        if (community == Community.Skland)
            _deviceIds.WarmUp();

        var needsCaptcha = phoneAdapter.RequiresCaptcha;
        var allowEmail = community == Community.Netease;
        var cts = new CancellationTokenSource();
        var closed = false;
        var sending = false;
        var loggingIn = false;
        var countdownGen = 0;
        PhoneLoginSession? session = null;
        string? captchaJson = null;
        WebView? web = null;
        CaptchaBridge? captchaBridge = null;
        AuroraButton? sendButton = null;
        AuroraButton? loginButton = null;
        EditText? phoneInput = null;
        EditText? codeInput = null;
        TextView? status = null;

        void SetStatus(string text, Color color)
        {
            if (closed || status == null)
                return;
            status.SetTextColor(color);
            status.Text = text;
        }

        void LoadCaptcha()
        {
            if (web == null)
                return;
            try
            {
                web.LoadDataWithBaseURL("https://static.geetest.com/", AndroidCaptchaHtml, "text/html", "utf-8", null);
            }
            catch
            {
                // 页面导航失败时，点击发送按钮会提示
            }
        }

        // JavaBridge 线程回调必须切回 UI 线程，否则在真机上操作 View 会抛
        // CalledFromWrongThreadException 导致提交输入框后闪退。
        void OnCaptchaMessage(string text)
        {
            if (closed || string.IsNullOrEmpty(text))
                return;
            RunOnUiThread(() => HandleCaptchaMessage(text));
        }

        void HandleCaptchaMessage(string text)
        {
            if (closed || string.IsNullOrEmpty(text))
                return;
            JsonObject? msg;
            try
            {
                msg = JsonNode.Parse(text) as JsonObject;
            }
            catch
            {
                return;
            }

            var type = msg?["type"]?.ToString() ?? string.Empty;
            switch (type)
            {
                case "ready":
                    if (session != null)
                        SetStatus($"短信验证码已发送至 {Mask(session.Phone)}，请查看手机短信并在 10 分钟内输入。如需重发，请重新完成上方滑块验证。", Palette.Success);
                    else
                        SetStatus("请点击上方按钮完成滑块验证，验证通过后会自动发送短信。", Palette.Text2);
                    break;
                case "status":
                    SetStatus(msg?["text"]?.ToString() ?? "请完成滑块验证", Palette.Text2);
                    break;
                case "error":
                    SetStatus(msg?["text"]?.ToString() ?? "安全验证组件加载失败，请检查网络后重试。", Palette.Danger);
                    break;
                case "success":
                    var payload = msg?["payload"];
                    if (payload == null)
                        break;
                    captchaJson = payload.ToJsonString();
                    SetStatus("安全验证通过，正在发送短信…", Palette.Text2);
                    _ = SendCodeAsync();
                    break;
            }
        }

        static bool IsValidAccount(string value, bool emailAllowed)
        {
            if (Regex.IsMatch(value, @"^1[3-9]\d{9}$"))
                return true;
            return emailAllowed && Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");
        }

        static string MaskAccount(string value)
        {
            var at = value.IndexOf('@');
            if (at > 0)
                return (at <= 2 ? value[..1] : value[..2]) + "***" + value[at..];
            return Mask(value);
        }

        async Task SendCodeAsync()
        {
            if (sending || closed || phoneAdapter == null || phoneInput == null || sendButton == null || codeInput == null || loginButton == null)
                return;
            var phone = phoneInput.Text?.Trim() ?? string.Empty;
            if (!IsValidAccount(phone, allowEmail))
            {
                SetStatus(allowEmail ? "请输入正确的手机号或邮箱" : "请输入正确的 11 位手机号", Palette.Danger);
                return;
            }

            if (needsCaptcha && string.IsNullOrEmpty(captchaJson))
            {
                SetStatus("请先完成滑块验证，验证通过后会自动发送短信。", Palette.Danger);
                return;
            }

            sending = true;
            sendButton.Enabled = false;
            sendButton.Text = "发送中…";
            phoneInput.Enabled = false;
            SetStatus("正在发送短信验证码…", Palette.Text2);
            var sendWatch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                session = await phoneAdapter.SendPhoneCodeAsync(phone, needsCaptcha ? captchaJson : null, cts.Token);
                global::Android.Util.Log.Info("CHTiming", $"{community} SendPhoneCode ok elapsed={sendWatch.ElapsedMilliseconds}ms");
                if (closed)
                    return;
                codeInput.Enabled = true;
                loginButton.Enabled = true;
                codeInput.RequestFocus();
                SetStatus($"验证码已发送至 {MaskAccount(phone)}，10 分钟内有效。", Palette.Success);
                sendButton.Text = "重新发送验证码";
                sendButton.Enabled = true;
                StartCountdown();
                if (needsCaptcha)
                {
                    captchaJson = null;
                    LoadCaptcha();
                }
            }
            catch (System.OperationCanceledException)
            {
                // 弹窗已关闭
            }
            catch (Exception ex)
            {
                global::Android.Util.Log.Info("CHTiming", $"{community} SendPhoneCode fail elapsed={sendWatch.ElapsedMilliseconds}ms msg={ex.Message}");
                if (!closed)
                {
                    SetStatus(ex.Message, Palette.Danger);
                    sendButton.Text = "获取验证码";
                    sendButton.Enabled = true;
                    phoneInput.Enabled = true;
                    if (needsCaptcha)
                    {
                        captchaJson = null;
                        LoadCaptcha();
                    }
                }
            }
            finally
            {
                sending = false;
            }
        }

        void StartCountdown()
        {
            var gen = ++countdownGen;
            _ = Task.Run(async () =>
            {
                for (var seconds = 59; seconds >= 0; seconds--)
                {
                    await Task.Delay(1000);
                    if (closed || gen != countdownGen)
                        return;
                    var remaining = seconds;
                    RunOnUiThread(() =>
                    {
                        if (closed || sendButton == null)
                            return;
                        if (remaining > 0)
                        {
                            sendButton.Text = $"重新发送 ({remaining}s)";
                            sendButton.Enabled = false;
                        }
                        else
                        {
                            sendButton.Text = "重新发送验证码";
                            sendButton.Enabled = true;
                        }
                    });
                }
            });
        }

        OpenModal(card =>
        {
            card.AddView(BuildModalHeader(allowEmail ? "手机号 / 邮箱登录" : "手机号登录",
                allowEmail
                    ? "网易大神 · 手机号或邮箱 + 验证码，凭据只保存在本机"
                    : $"{community.DisplayName()} · 手机号 + 短信验证码，凭据只保存在本机",
                community));

            if (needsCaptcha)
            {
                web = new WebView(this);
                web.Settings.JavaScriptEnabled = true;
                web.Settings.DomStorageEnabled = true;
                web.Settings.AllowFileAccess = false;
                captchaBridge = new CaptchaBridge(OnCaptchaMessage);
                web.AddJavascriptInterface(captchaBridge, "__chNative");
                web.SetWebViewClient(new HiddenWebViewClient());
                web.SetBackgroundColor(Color.ParseColor("#191B2A"));
                var host = new FrameLayout(this);
                host.Background = UiKit.RoundRect(Color.ParseColor("#191B2A"), 9, Palette.LineStrong, 1);
                host.AddView(web, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
                var hostLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(170))
                {
                    BottomMargin = UiKit.Dp(10),
                };
                card.AddView(host, hostLp);
            }

            var phoneLabel = UiKit.Text(this, allowEmail ? "手机号 / 邮箱" : "手机号", 10.5f, Palette.Text2);
            card.AddView(phoneLabel);
            var phoneRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            phoneRow.SetGravity(GravityFlags.CenterVertical);
            phoneRow.SetPadding(0, UiKit.Dp(5), 0, 0);

            if (!allowEmail)
            {
                var prefix = UiKit.Text(this, "+86", 12f, Palette.Text2, bold: true, mono: true);
                prefix.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
                prefix.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.LineStrong, 1);
                phoneRow.AddView(prefix);
            }

            phoneInput = new EditText(this);
            phoneInput.SetTextSize(ComplexUnitType.Sp, 13f);
            phoneInput.SetTextColor(Palette.Text);
            phoneInput.SetHintTextColor(Palette.Text4);
            phoneInput.Hint = allowEmail ? "请输入手机号或邮箱" : "请输入 11 位手机号";
            phoneInput.InputType = allowEmail
                ? InputTypes.ClassText | InputTypes.TextVariationVisiblePassword
                : InputTypes.ClassPhone;
            phoneInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(allowEmail ? 64 : 11) });
            phoneInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            phoneInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            var inputLp = new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f) { LeftMargin = allowEmail ? 0 : UiKit.Dp(6) };
            phoneRow.AddView(phoneInput, inputLp);

            sendButton = new AuroraButton(this, "获取验证码", 0, ButtonKind.Secondary);
            sendButton.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(40))
            {
                LeftMargin = UiKit.Dp(6),
            };
            sendButton.Click += async (_, _) =>
            {
                if (sending || closed)
                    return;
                var phone = phoneInput.Text?.Trim() ?? string.Empty;
                if (!IsValidAccount(phone, allowEmail))
                {
                    SetStatus(allowEmail ? "请输入正确的手机号或邮箱" : "请输入正确的 11 位手机号", Palette.Danger);
                    phoneInput.RequestFocus();
                    return;
                }

                if (needsCaptcha && string.IsNullOrEmpty(captchaJson))
                {
                    if (web == null)
                    {
                        SetStatus("安全验证组件尚未就绪，请稍候再试。", Palette.Danger);
                        return;
                    }

                    SetStatus("请在上方完成滑块验证，验证通过后会自动发送短信。", Palette.Text2);
                    try
                    {
                        web.EvaluateJavascript("window.__openCaptcha && window.__openCaptcha()", null);
                    }
                    catch
                    {
                        // 脚本执行失败时用户可手动点击页面上的按钮
                    }

                    return;
                }

                await SendCodeAsync();
            };
            phoneRow.AddView(sendButton);
            card.AddView(phoneRow);

            var codeLabel = UiKit.Text(this, "短信验证码", 10.5f, Palette.Text2);
            codeLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            card.AddView(codeLabel);
            var codeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            codeRow.SetGravity(GravityFlags.CenterVertical);
            codeRow.SetPadding(0, UiKit.Dp(5), 0, 0);

            codeInput = new EditText(this);
            codeInput.SetTextSize(ComplexUnitType.Sp, 13f);
            codeInput.SetTextColor(Palette.Text);
            codeInput.SetHintTextColor(Palette.Text4);
            codeInput.Hint = "请输入短信中的验证码";
            codeInput.InputType = InputTypes.ClassNumber;
            codeInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(8) });
            codeInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            codeInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            codeInput.Enabled = false;
            codeInput.Alpha = 0.65f;
            codeInput.TextChanged += (_, _) =>
            {
                if (codeInput == null)
                    return;
                var ready = codeInput.Enabled && Regex.IsMatch(codeInput.Text?.Trim() ?? string.Empty, @"^\d{4,8}$");
                if (loginButton != null)
                    loginButton.Enabled = ready && !loggingIn && !sending;
            };
            codeRow.AddView(codeInput, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f));

            loginButton = new AuroraButton(this, "登录", 0, ButtonKind.Primary);
            loginButton.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(40))
            {
                LeftMargin = UiKit.Dp(6),
            };
            loginButton.Enabled = false;
            loginButton.Click += async (_, _) =>
            {
                if (loggingIn || sending || closed || session == null || codeInput == null || loginButton == null)
                    return;
                var code = codeInput.Text?.Trim() ?? string.Empty;
                if (!Regex.IsMatch(code, @"^\d{4,8}$"))
                {
                    SetStatus("请输入短信中的数字验证码", Palette.Danger);
                    codeInput.RequestFocus();
                    return;
                }

                loggingIn = true;
                loginButton.Enabled = false;
                if (sendButton != null)
                    sendButton.Enabled = false;
                loginButton.Text = "登录中…";
                SetStatus("正在登录…", Palette.Text2);
                try
                {
                    var account = await phoneAdapter.LoginByPhoneAsync(session, code, cts.Token);
                    if (closed)
                        return;
                    closed = true;
                    CloseModal();
                    await SaveNewAccountAsync(account, target);
                }
                catch (System.OperationCanceledException)
                {
                    // 弹窗已关闭
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        SetStatus(ex.Message, Palette.Danger);
                        loginButton.Enabled = true;
                        if (sendButton != null)
                            sendButton.Enabled = true;
                    }
                }
                finally
                {
                    loggingIn = false;
                    if (loginButton != null)
                        loginButton.Text = "登录";
                }
            };
            codeRow.AddView(loginButton);
            card.AddView(codeRow);

            status = UiKit.Text(this, needsCaptcha ? "正在加载安全验证组件…" : allowEmail ? "请输入手机号或邮箱后获取验证码" : "请输入手机号后获取验证码", 11f, Palette.Text2);
            status.SetLineSpacing(0, 1.45f);
            status.SetPadding(0, UiKit.Dp(10), 0, 0);
            card.AddView(status);

            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(cancel));

            if (needsCaptcha && web != null)
                web.Post(LoadCaptcha);
        }, () =>
        {
            closed = true;
            countdownGen++;
            cts.Cancel();
            if (web != null)
            {
                try
                {
                    web.StopLoading();
                    web.Destroy();
                }
                catch
                {
                    // WebView 清理失败忽略
                }

                web = null;
            }
        }, maxWidthDp: allowEmail ? 520 : 420);
    }

    // ---------------- 网易大神：隐藏 WebView 后台驱动官方 URS 登录 ----------------

    private void ShowNeteasePhoneLoginDialog(AccountRecord? target)
    {
        var adapter = _registry.Get(Community.Netease) as NeteaseAdapter;
        var cts = new CancellationTokenSource();
        var closed = false;
        var sending = false;
        var loggingIn = false;
        var fallbackActive = false;
        var finishing = false;
        var countdownGen = 0;
        var emailMode = false;
        PhoneLoginSession? session = null;
        NeteaseUrsDriver? driver = null;
        AuroraButton? sendButton = null;
        AuroraButton? loginButton = null;
        AuroraButton? emailLoginButton = null;
        AuroraButton? retrySaveButton = null;
        EditText? accountInput = null;
        EditText? codeInput = null;
        EditText? emailInput = null;
        EditText? passwordInput = null;
        TextView? status = null;
        TextView? fallbackBanner = null;
        TextView? phoneTab = null;
        TextView? emailTab = null;
        FrameLayout? fallbackHost = null;
        LinearLayout? nativeBody = null;
        LinearLayout? phoneSection = null;
        LinearLayout? emailSection = null;
        var metrics = Resources.DisplayMetrics;
        var fallbackHeightPx = Math.Min(UiKit.Dp(340), (int)(metrics.HeightPixels * 0.50f));

        void SetStatus(string text, Color color)
        {
            if (closed || status == null)
                return;
            status.SetTextColor(color);
            status.Text = text;
        }

        static string MaskAccount(string value)
        {
            var at = value.IndexOf('@');
            if (at > 0)
                return (at <= 2 ? value[..1] : value[..2]) + "***" + value[at..];
            return value.Length >= 7 ? value[..3] + "****" + value[^4..] : "***";
        }

        static bool IsValidPhone(string value) => Regex.IsMatch(value, @"^1[3-9]\d{9}$");

        static bool IsValidEmail(string value) => Regex.IsMatch(value, @"^[^@\s]+@[^@\s]+\.[^@\s]+$");

        TextView MakeModeTab(string label)
        {
            var tab = UiKit.Text(this, label, 12f, Palette.Text2, bold: true);
            tab.Gravity = GravityFlags.Center;
            tab.SetPadding(0, UiKit.Dp(8), 0, UiKit.Dp(8));
            tab.Clickable = true;
            return tab;
        }

        void StyleModeTab(TextView? tab, bool active)
        {
            if (tab == null)
                return;
            tab.SetTextColor(active ? Palette.Accent : Palette.Text2);
            tab.Background = UiKit.RoundRect(active ? Palette.AccentSoft : Palette.InputBg, 9,
                active ? Palette.Accent : Palette.BorderStrong, 1);
        }

        void UpdatePhoneLoginButton()
        {
            if (loginButton == null)
                return;
            loginButton.Enabled = codeInput?.Enabled == true && !loggingIn && !sending && !fallbackActive
                                  && Regex.IsMatch(codeInput.Text?.Trim() ?? string.Empty, @"^\d{4,8}$");
        }

        void UpdateEmailLoginButton()
        {
            if (emailLoginButton == null)
                return;
            var email = emailInput?.Text?.Trim() ?? string.Empty;
            var password = passwordInput?.Text ?? string.Empty;
            emailLoginButton.Enabled = emailInput?.Enabled == true && passwordInput?.Enabled == true
                                       && !loggingIn && !sending && !fallbackActive
                                       && IsValidEmail(email) && password.Length > 0;
        }

        void ResetIdleStatus()
        {
            if (closed || fallbackActive || sending || loggingIn || finishing)
                return;
            if (driver?.IsReady == true)
                SetStatus(emailMode ? "请输入邮箱账号和密码" : "请输入手机号后获取验证码", Palette.Text2);
            else
                SetStatus("正在加载官方登录页…", Palette.Text2);
        }

        void ApplyModeUi()
        {
            if (phoneSection != null)
                phoneSection.Visibility = emailMode ? ViewStates.Gone : ViewStates.Visible;
            if (emailSection != null)
                emailSection.Visibility = emailMode ? ViewStates.Visible : ViewStates.Gone;
            StyleModeTab(phoneTab, !emailMode);
            StyleModeTab(emailTab, emailMode);
            ResetIdleStatus();
        }

        void SwitchMode(bool toEmail)
        {
            if (closed || fallbackActive || sending || loggingIn || emailMode == toEmail)
                return;
            emailMode = toEmail;
            if (codeInput != null)
            {
                codeInput.Text = string.Empty;
                codeInput.Enabled = false;
                codeInput.Alpha = 0.65f;
            }

            if (loginButton != null)
            {
                loginButton.Text = "登录";
                loginButton.Enabled = false;
            }

            if (passwordInput != null)
                passwordInput.Text = string.Empty;
            UiKit.HideSoftKeyboard(this);
            ApplyModeUi();
            UpdatePhoneLoginButton();
            UpdateEmailLoginButton();
        }

        void StartCountdown()
        {
            var gen = ++countdownGen;
            _ = Task.Run(async () =>
            {
                for (var seconds = 59; seconds >= 0; seconds--)
                {
                    await Task.Delay(1000);
                    if (closed || gen != countdownGen)
                        return;
                    var remaining = seconds;
                    RunOnUiThread(() =>
                    {
                        if (closed || fallbackActive || sendButton == null)
                            return;
                        if (remaining > 0)
                        {
                            sendButton.Text = $"重新发送 ({remaining}s)";
                            sendButton.Enabled = false;
                        }
                        else
                        {
                            sendButton.Text = "重新发送验证码";
                            sendButton.Enabled = true;
                        }
                    });
                }
            });
        }

        async Task<bool> FinishLoginAsync()
        {
            if (finishing || closed || driver == null || adapter == null)
                return false;
            finishing = true;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                SetStatus("登录成功，正在换取网易大神登录会话…", Palette.Text2);
                var signed = await driver.ExchangeAsync(cts.Token);
                if (signed == null)
                    throw new InvalidOperationException("未取得登录会话");
                var account = adapter.CompleteSignedLogin(signed, driver.CollectCookies());
                if (closed)
                    return false;
                Log.Info("CHNeteaseUrs", $"exchange+parse done elapsed={sw.ElapsedMilliseconds}ms");
                SetStatus("正在保存账号…", Palette.Text2);
                closed = true;
                CloseModal();
                await SaveNewAccountAsync(account, target);
                Log.Info("CHNeteaseUrs", $"login saved elapsed={sw.ElapsedMilliseconds}ms");
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
            catch (Exception ex)
            {
                finishing = false;
                if (!closed)
                {
                    Log.Info("CHNeteaseUrs", "exchange fail: " + ex.Message);
                    if (fallbackActive)
                    {
                        SetStatus("官方页面已登录，但保存会话失败：" + ex.Message, Palette.Danger);
                        if (retrySaveButton != null)
                            retrySaveButton.Visibility = ViewStates.Visible;
                    }
                    else
                    {
                        var reason = "官方登录已完成，但换取大神会话失败：" + ex.Message;
                        EnterFallback(reason + "。请点击「重新保存登录」重试。", "换取登录会话", ex.Message, startWatcher: false);
                        if (retrySaveButton != null)
                            retrySaveButton.Visibility = ViewStates.Visible;
                    }
                }

                return false;
            }
        }

        async Task WatchManualLoginAsync()
        {
            while (!closed && fallbackActive && !cts.IsCancellationRequested)
            {
                var user = string.Empty;
                try
                {
                    if (driver != null)
                        user = await driver.ReadLoginUserAsync(cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch
                {
                    // 页面切换或脚本暂不可用时继续轮询
                }

                if (!string.IsNullOrWhiteSpace(user))
                {
                    await FinishLoginAsync();
                    return;
                }

                try
                {
                    await Task.Delay(700, cts.Token);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }

        void EnterFallback(string reason, string step, string detail, bool startWatcher = true)
        {
            if (closed)
                return;
            if (fallbackActive)
            {
                RunOnUiThread(() =>
                {
                    if (!closed && fallbackBanner != null && !string.IsNullOrWhiteSpace(reason))
                        fallbackBanner.Text = "已切换到官方登录页：" + reason;
                });
                return;
            }

            fallbackActive = true;
            Log.Info("CHNeteaseUrs", $"fallback step={step} detail={detail}");
            RunOnUiThread(() =>
            {
                if (closed)
                    return;
                sending = false;
                loggingIn = false;
                if (nativeBody != null)
                    nativeBody.Visibility = ViewStates.Gone;
                if (fallbackBanner != null)
                {
                    fallbackBanner.Text = "已切换到官方登录页：" + reason;
                    fallbackBanner.Visibility = ViewStates.Visible;
                }

                if (fallbackHost != null)
                    fallbackHost.Visibility = ViewStates.Visible;
                if (retrySaveButton != null)
                    retrySaveButton.Visibility = ViewStates.Gone;
                driver?.ShowIn(fallbackHost!, fallbackHeightPx);
                SetStatus("请在官方登录页完成登录，完成后会自动保存账号。", Palette.Text2);
            });
            if (startWatcher)
                _ = WatchManualLoginAsync();
        }

        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("手机号 / 邮箱登录", "网易大神 · 后台自动登录，异常时切换官方登录页",
                Community.Netease));
            card.AddView(UiKit.Divider(this));

            fallbackBanner = UiKit.Text(this, string.Empty, 11f, Palette.Danger);
            fallbackBanner.SetLineSpacing(0, 1.4f);
            fallbackBanner.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
            fallbackBanner.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.LineStrong, 1);
            fallbackBanner.Visibility = ViewStates.Gone;
            var bannerLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = UiKit.Dp(10),
                BottomMargin = UiKit.Dp(8),
            };
            card.AddView(fallbackBanner, bannerLp);

            fallbackHost = new FrameLayout(this);
            fallbackHost.SetBackgroundColor(Color.White);
            fallbackHost.SetClipChildren(true);
            fallbackHost.Visibility = ViewStates.Gone;
            var fallbackLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, fallbackHeightPx)
            {
                BottomMargin = UiKit.Dp(8),
            };
            card.AddView(fallbackHost, fallbackLp);

            nativeBody = new LinearLayout(this) { Orientation = Orientation.Vertical };
            card.AddView(nativeBody);

            var modeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            modeRow.SetPadding(0, UiKit.Dp(8), 0, UiKit.Dp(8));
            phoneTab = MakeModeTab("手机号登录");
            emailTab = MakeModeTab("邮箱登录");
            StyleModeTab(phoneTab, true);
            StyleModeTab(emailTab, false);
            phoneTab.Click += (_, _) => SwitchMode(false);
            emailTab.Click += (_, _) => SwitchMode(true);
            modeRow.AddView(phoneTab, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            modeRow.AddView(emailTab, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
            {
                LeftMargin = UiKit.Dp(6),
            });
            nativeBody.AddView(modeRow);

            phoneSection = new LinearLayout(this) { Orientation = Orientation.Vertical };
            nativeBody.AddView(phoneSection);

            phoneSection.AddView(UiKit.Text(this, "手机号", 10.5f, Palette.Text2));
            var accountRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            accountRow.SetGravity(GravityFlags.CenterVertical);
            accountRow.SetPadding(0, UiKit.Dp(5), 0, 0);

            accountInput = new EditText(this);
            accountInput.SetTextSize(ComplexUnitType.Sp, 13f);
            accountInput.SetTextColor(Palette.Text);
            accountInput.SetHintTextColor(Palette.Text4);
            accountInput.Hint = "请输入 11 位手机号";
            accountInput.InputType = InputTypes.ClassPhone;
            accountInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(11) });
            accountInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            accountInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            accountRow.AddView(accountInput, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f));

            sendButton = new AuroraButton(this, "获取验证码", 0, ButtonKind.Secondary);
            sendButton.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(40))
            {
                LeftMargin = UiKit.Dp(6),
            };
            accountRow.AddView(sendButton);
            phoneSection.AddView(accountRow);

            var codeLabel = UiKit.Text(this, "短信验证码", 10.5f, Palette.Text2);
            codeLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            phoneSection.AddView(codeLabel);
            var codeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            codeRow.SetGravity(GravityFlags.CenterVertical);
            codeRow.SetPadding(0, UiKit.Dp(5), 0, 0);

            codeInput = new EditText(this);
            codeInput.SetTextSize(ComplexUnitType.Sp, 13f);
            codeInput.SetTextColor(Palette.Text);
            codeInput.SetHintTextColor(Palette.Text4);
            codeInput.Hint = "请输入短信中的验证码";
            codeInput.InputType = InputTypes.ClassNumber;
            codeInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(8) });
            codeInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            codeInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            codeInput.Enabled = false;
            codeInput.Alpha = 0.65f;
            codeRow.AddView(codeInput, new LinearLayout.LayoutParams(0, UiKit.Dp(40), 1f));

            loginButton = new AuroraButton(this, "登录", 0, ButtonKind.Primary);
            loginButton.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(40))
            {
                LeftMargin = UiKit.Dp(6),
            };
            loginButton.Enabled = false;
            codeRow.AddView(loginButton);
            phoneSection.AddView(codeRow);

            emailSection = new LinearLayout(this) { Orientation = Orientation.Vertical };
            emailSection.Visibility = ViewStates.Gone;
            nativeBody.AddView(emailSection);

            emailSection.AddView(UiKit.Text(this, "邮箱账号", 10.5f, Palette.Text2));
            var emailRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            emailRow.SetPadding(0, UiKit.Dp(5), 0, 0);
            emailInput = new EditText(this);
            emailInput.SetTextSize(ComplexUnitType.Sp, 13f);
            emailInput.SetTextColor(Palette.Text);
            emailInput.SetHintTextColor(Palette.Text4);
            emailInput.Hint = "请输入网易邮箱地址";
            emailInput.InputType = InputTypes.ClassText | InputTypes.TextVariationEmailAddress;
            emailInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(64) });
            emailInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            emailInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            emailRow.AddView(emailInput, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)));
            emailSection.AddView(emailRow);

            var passwordLabel = UiKit.Text(this, "密码", 10.5f, Palette.Text2);
            passwordLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            emailSection.AddView(passwordLabel);
            var passwordRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            passwordRow.SetPadding(0, UiKit.Dp(5), 0, 0);
            passwordInput = new EditText(this);
            passwordInput.SetTextSize(ComplexUnitType.Sp, 13f);
            passwordInput.SetTextColor(Palette.Text);
            passwordInput.SetHintTextColor(Palette.Text4);
            passwordInput.Hint = "请输入邮箱密码";
            passwordInput.InputType = InputTypes.ClassText | InputTypes.TextVariationPassword;
            passwordInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(64) });
            passwordInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            passwordInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            passwordRow.AddView(passwordInput, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)));
            emailSection.AddView(passwordRow);

            emailLoginButton = new AuroraButton(this, "登录", 0, ButtonKind.Primary);
            emailLoginButton.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40))
            {
                TopMargin = UiKit.Dp(12),
            };
            emailLoginButton.Enabled = false;
            emailSection.AddView(emailLoginButton);
            emailInput.TextChanged += (_, _) => UpdateEmailLoginButton();
            passwordInput.TextChanged += (_, _) => UpdateEmailLoginButton();

            codeInput.TextChanged += (_, _) => UpdatePhoneLoginButton();

            sendButton.Click += async (_, _) =>
            {
                if (sending || closed || fallbackActive || emailMode || accountInput == null || sendButton == null)
                    return;
                var account = accountInput.Text?.Trim() ?? string.Empty;
                if (!IsValidPhone(account))
                {
                    SetStatus("请输入正确的 11 位手机号", Palette.Danger);
                    accountInput.RequestFocus();
                    return;
                }

                sending = true;
                accountInput.Enabled = false;
                sendButton.Enabled = false;
                sendButton.Text = "发送中…";
                if (loginButton != null)
                    loginButton.Enabled = false;
                SetStatus("正在后台填写手机号并发送验证码…", Palette.Text2);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var sentOk = false;
                try
                {
                    var d = driver ?? throw new InvalidOperationException("登录组件尚未初始化");
                    await d.LoadAsync(cts.Token);
                    if (closed)
                        return;

                    await d.SendCodeAsync(account, cts.Token);
                    if (closed)
                        return;
                    session = new PhoneLoginSession
                    {
                        Phone = account,
                        DeviceCode = "urs-hidden",
                        ExpiresAt = DateTimeOffset.Now.AddMinutes(10),
                    };
                    sentOk = true;
                    Log.Info("CHNeteaseUrs", $"send code ok elapsed={sw.ElapsedMilliseconds}ms");
                    if (codeInput != null)
                    {
                        codeInput.Enabled = true;
                        codeInput.Alpha = 1f;
                        codeInput.Text = string.Empty;
                        codeInput.RequestFocus();
                    }

                    if (loginButton != null)
                    {
                        loginButton.Text = "登录";
                        loginButton.Enabled = false;
                    }

                    sendButton.Text = "重新发送验证码";
                    sendButton.Enabled = true;
                    SetStatus($"验证码已发送至 {MaskAccount(account)}，请查看短信并在 10 分钟内输入。", Palette.Success);
                    StartCountdown();
                }
                catch (OperationCanceledException)
                {
                    // 弹窗已关闭
                }
                catch (NeteaseUrsFallbackException ex)
                {
                    Log.Info("CHNeteaseUrs", $"send code fallback step={ex.Step} reason={ex.Reason}");
                    if (!closed)
                    {
                        SetStatus(ex.Message, Palette.Danger);
                        EnterFallback(ex.Reason, ex.Step, ex.Reason);
                    }
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        SetStatus("发送验证码失败：" + ex.Message, Palette.Danger);
                        EnterFallback("后台发送验证码失败：" + ex.Message, "触发发送验证码", ex.Message);
                    }
                }
                finally
                {
                    sending = false;
                    if (!closed && !fallbackActive && !sentOk)
                    {
                        sendButton.Text = "获取验证码";
                        sendButton.Enabled = true;
                        accountInput.Enabled = true;
                        UpdatePhoneLoginButton();
                    }
                }
            };

            loginButton.Click += async (_, _) =>
            {
                if (loggingIn || sending || closed || fallbackActive || emailMode || driver == null || session == null
                    || codeInput == null || loginButton == null)
                    return;
                var code = codeInput.Text?.Trim() ?? string.Empty;
                if (!Regex.IsMatch(code, @"^\d{4,8}$"))
                {
                    SetStatus("请输入短信中的数字验证码", Palette.Danger);
                    codeInput.RequestFocus();
                    return;
                }

                loggingIn = true;
                loginButton.Enabled = false;
                if (sendButton != null)
                    sendButton.Enabled = false;
                loginButton.Text = "登录中…";
                SetStatus("正在后台填写验证码并提交登录…", Palette.Text2);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await driver.SubmitCodeAsync(code, cts.Token);
                    if (closed)
                        return;
                    Log.Info("CHNeteaseUrs", $"submit login ok elapsed={sw.ElapsedMilliseconds}ms");
                    await FinishLoginAsync();
                }
                catch (OperationCanceledException)
                {
                    // 弹窗已关闭
                }
                catch (NeteaseUrsFallbackException ex)
                {
                    Log.Info("CHNeteaseUrs", $"submit login fallback step={ex.Step} reason={ex.Reason}");
                    if (!closed)
                    {
                        SetStatus(ex.Message, Palette.Danger);
                        EnterFallback(ex.Reason, ex.Step, ex.Reason);
                    }
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        SetStatus("登录失败：" + ex.Message, Palette.Danger);
                        EnterFallback("后台提交登录失败：" + ex.Message, "提交验证码", ex.Message);
                    }
                }
                finally
                {
                    loggingIn = false;
                    if (!closed && !fallbackActive && loginButton != null)
                    {
                        loginButton.Text = "登录";
                        UpdatePhoneLoginButton();
                        if (sendButton != null)
                            sendButton.Enabled = true;
                    }
                }
            };

            emailLoginButton!.Click += async (_, _) =>
            {
                if (loggingIn || sending || closed || fallbackActive || !emailMode || driver == null
                    || emailInput == null || passwordInput == null || emailLoginButton == null)
                    return;
                var email = emailInput.Text?.Trim() ?? string.Empty;
                var password = passwordInput.Text ?? string.Empty;
                if (!IsValidEmail(email))
                {
                    SetStatus("请输入正确的邮箱地址", Palette.Danger);
                    emailInput.RequestFocus();
                    return;
                }

                if (password.Length == 0)
                {
                    SetStatus("请输入邮箱密码", Palette.Danger);
                    passwordInput.RequestFocus();
                    return;
                }

                loggingIn = true;
                emailInput.Enabled = false;
                passwordInput.Enabled = false;
                emailLoginButton.Enabled = false;
                emailLoginButton.Text = "登录中…";
                SetStatus("正在后台填写邮箱和密码并提交登录…", Palette.Text2);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    await driver.LoginWithEmailAsync(email, password, cts.Token);
                    if (closed)
                        return;
                    Log.Info("CHNeteaseUrs", $"email login ok elapsed={sw.ElapsedMilliseconds}ms");
                    await FinishLoginAsync();
                }
                catch (OperationCanceledException)
                {
                    // 弹窗已关闭
                }
                catch (NeteaseUrsFallbackException ex)
                {
                    Log.Info("CHNeteaseUrs", $"email login fallback step={ex.Step} reason={ex.Reason}");
                    if (!closed)
                    {
                        SetStatus(ex.Message, Palette.Danger);
                        EnterFallback(ex.Reason, ex.Step, ex.Reason);
                    }
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        SetStatus("登录失败：" + ex.Message, Palette.Danger);
                        EnterFallback("后台邮箱登录失败：" + ex.Message, "提交邮箱登录", ex.Message);
                    }
                }
                finally
                {
                    loggingIn = false;
                    if (!closed && !fallbackActive && emailLoginButton != null)
                    {
                        emailInput!.Enabled = true;
                        passwordInput!.Enabled = true;
                        emailLoginButton.Text = "登录";
                        UpdateEmailLoginButton();
                    }
                }
            };

            status = UiKit.Text(this, "正在准备网易登录组件…", 11f, Palette.Text2);
            status.SetLineSpacing(0, 1.45f);
            status.SetPadding(0, UiKit.Dp(10), 0, 0);
            card.AddView(status);
            ApplyModeUi();

            retrySaveButton = new AuroraButton(this, "重新保存登录", 0, ButtonKind.Secondary);
            retrySaveButton.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40))
            {
                TopMargin = UiKit.Dp(8),
            };
            retrySaveButton.Visibility = ViewStates.Gone;
            retrySaveButton.Click += (_, _) => { _ = FinishLoginAsync(); };
            card.AddView(retrySaveButton);

            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(cancel));
        }, () =>
        {
            closed = true;
            countdownGen++;
            cts.Cancel();
            try
            {
                driver?.Dispose();
            }
            catch
            {
                // 清理失败忽略
            }

            driver = null;
        }, maxWidthDp: 520);

        driver = new NeteaseUrsDriver(this);
        _ = PrepareDriverAsync();

        async Task PrepareDriverAsync()
        {
            var d = driver;
            if (d == null)
                return;
            d.StageChanged = text => RunOnUiThread(() =>
            {
                if (!closed && !fallbackActive)
                    SetStatus(text, Palette.Text2);
            });
            try
            {
                await d.LoadAsync(cts.Token);
                if (!closed && !fallbackActive)
                    ResetIdleStatus();
            }
            catch (OperationCanceledException)
            {
                // 弹窗已关闭
            }
            catch (NeteaseUrsFallbackException ex)
            {
                if (!closed)
                {
                    Log.Info("CHNeteaseUrs", $"load fallback step={ex.Step} reason={ex.Reason}");
                    EnterFallback(ex.Reason, ex.Step, ex.Reason);
                }
            }
            catch (Exception ex)
            {
                if (!closed)
                {
                    Log.Info("CHNeteaseUrs", "load fail: " + ex.Message);
                    EnterFallback("后台登录组件初始化失败：" + ex.Message, "加载官方登录页", ex.Message);
                }
            }
        }
    }

    // ---------------- 米游社风控滑块（X-Rpc-Aigis → 官方极验组件） ----------------

    private async Task<string?> SolveMiHoYoCaptchaAsync(PhoneCaptchaChallenge challenge, CancellationToken cancellationToken)
    {
        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = false;
        WebView? web = null;
        CaptchaBridge? bridge = null;
        FrameLayout? overlay = null;
        TextView? status = null;

        void Finish(string? payload)
        {
            if (closed)
                return;
            closed = true;
            RunOnUiThread(() =>
            {
                try
                {
                    if (overlay != null && overlay.Parent != null)
                    {
                        web?.StopLoading();
                        _root.RemoveView(overlay);
                    }

                    web?.Destroy();
                }
                catch
                {
                    // 验证层清理失败忽略
                }

                web = null;
                overlay = null;
            });
            tcs.TrySetResult(payload);
        }

        using var registration = cancellationToken.Register(() => Finish(null));

        RunOnUiThread(() =>
        {
            if (closed || cancellationToken.IsCancellationRequested)
            {
                tcs.TrySetResult(null);
                return;
            }

            var layer = new FrameLayout(this);
            layer.SetBackgroundColor(Palette.Alpha(Color.Black, 0.58f));
            layer.Clickable = true;

            var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
            card.Background = UiKit.Gradient(Palette.ModalStart, Palette.ModalEnd, 16, Palette.AccentTint(107), 1);
            card.SetPadding(UiKit.Dp(16), UiKit.Dp(14), UiKit.Dp(16), UiKit.Dp(14));
            card.Clickable = true;
            card.Elevation = UiKit.Dpf(18);
            card.AddView(BuildModalHeader("安全验证", "完成官方极验验证后继续", iconRes: Resource.Drawable.ic_lock));

            var host = new FrameLayout(this);
            host.Background = UiKit.RoundRect(Color.White, 10, Palette.LineStrong, 1);
            host.SetClipChildren(true);
            var view = new WebView(this);
            web = view;
            view.Settings.JavaScriptEnabled = true;
            view.Settings.DomStorageEnabled = true;
            view.Settings.AllowFileAccess = false;
            view.Settings.BuiltInZoomControls = false;
            view.Settings.DisplayZoomControls = false;
            view.SetBackgroundColor(Color.White);
            view.SetWebViewClient(new HiddenWebViewClient());

            void OnBridgeMessage(string text)
            {
                if (closed || string.IsNullOrEmpty(text))
                    return;
                RunOnUiThread(() =>
                {
                    if (closed)
                        return;
                    try
                    {
                        var msg = System.Text.Json.Nodes.JsonNode.Parse(text) as System.Text.Json.Nodes.JsonObject;
                        var type = msg?["type"]?.ToString() ?? string.Empty;
                        switch (type)
                        {
                            case "success":
                                var payload = msg?["payload"];
                                Finish(payload == null ? null : payload.ToJsonString());
                                break;
                            case "cancel":
                                Finish(null);
                                break;
                            case "status":
                                if (status != null)
                                {
                                    status.SetTextColor(Palette.Text2);
                                    status.Text = msg?["text"]?.ToString() ?? "请完成滑块验证…";
                                }

                                break;
                            case "error":
                                if (status != null)
                                {
                                    status.SetTextColor(Palette.Danger);
                                    status.Text = msg?["text"]?.ToString() ?? "安全验证组件加载失败，请重试";
                                }

                                break;
                        }
                    }
                    catch
                    {
                        // 忽略无法解析的消息
                    }
                });
            }

            bridge = new CaptchaBridge(OnBridgeMessage);
            view.AddJavascriptInterface(bridge, "__chNative");
            host.AddView(view, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            var visibleCaptcha = GetVisibleContentHeight();
            var hostHeight = Math.Min(UiKit.Dp(340), Math.Max(UiKit.Dp(150), visibleCaptcha - UiKit.Dp(210)));
            card.AddView(host, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, hostHeight));

            status = UiKit.Text(this, "正在加载安全验证组件…", 11f, Palette.Text2);
            status.SetLineSpacing(0, 1.4f);
            status.SetPadding(0, UiKit.Dp(10), 0, 0);
            card.AddView(status);

            var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
            cancel.Click += (_, _) => Finish(null);
            card.AddView(BuildModalFooter(cancel));

            FrameLayout.LayoutParams lp;
            if (_layoutMode == ShellLayout.Compact)
            {
                lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    Gravity = GravityFlags.Center,
                    LeftMargin = UiKit.Dp(16),
                    RightMargin = UiKit.Dp(16),
                };
            }
            else
            {
                var screenWidth = Resources?.DisplayMetrics == null
                    ? UiKit.Dp(420 + 48)
                    : Resources.DisplayMetrics.WidthPixels;
                var width = Math.Min(UiKit.Dp(420), Math.Max(UiKit.Dp(280), screenWidth - UiKit.Dp(48)));
                lp = new FrameLayout.LayoutParams(width, ViewGroup.LayoutParams.WrapContent)
                {
                    Gravity = GravityFlags.Center,
                };
            }
            layer.AddView(card, lp);
            _root.AddView(layer, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));
            overlay = layer;

            var html = BuildMiHoYoCaptchaHtml(challenge);
            view.LoadDataWithBaseURL("https://static.geetest.com/", html, "text/html", "utf-8", null);
        });

        return await tcs.Task;
    }

    private static string BuildMiHoYoCaptchaHtml(PhoneCaptchaChallenge challenge)
    {
        var dataJson = string.IsNullOrWhiteSpace(challenge.DataJson) ? "{}" : challenge.DataJson;
        var dataLiteral = System.Text.Json.JsonSerializer.Serialize(dataJson);
        var sessionLiteral = System.Text.Json.JsonSerializer.Serialize(challenge.SessionId ?? string.Empty);
        return """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no">
<style>
  html,body{margin:0;height:100%;overflow:hidden;background:#ffffff;color:#1f2430;font-family:sans-serif}
  #verify,#geetest{width:100%;height:100%;display:flex;align-items:center;justify-content:center}
</style>
</head>
<body>
<div id="verify"><div id="geetest"></div></div>
<script>
(function(){
  var props = {};
  try { props = JSON.parse(__DATA__); } catch (e) { props = {}; }
  var sessionId = __SESSION__;
  var done = false;
  function post(m){ try { window.__chNative.post(JSON.stringify(m)); } catch (e) { } }
  function ok(validate){
    if (done) return;
    if (!validate) { done = true; post({type:'cancel'}); return; }
    done = true; post({type:'success', payload: validate});
  }
  function fail(text){
    if (done) return;
    done = true;
    post({type:'error', text: text || '安全验证组件加载失败，请重试'});
  }
  function start(){
    try {
      if ('challenge' in props) {
        if (typeof initGeetest !== 'function') { fail('极验组件加载失败，请检查网络后重试'); return; }
        initGeetest({
          gt: props.gt, challenge: props.challenge, offline: false, new_captcha: true,
          product: 'custom', area: '#verify', width: '250px', https: true
        }, function(captcha){
          var el = document.getElementById('geetest');
          if (el) el.innerHTML = '';
          captcha.appendTo('#geetest');
          captcha.onReady(function(){ post({type:'status', text:'请完成滑块验证…'}); });
          captcha.onSuccess(function(){ ok(captcha.getValidate()); });
          captcha.onClose(function(){
            var v = captcha.getValidate();
            if (v) { ok(v); } else if (!done) { done = true; post({type:'cancel'}); }
          });
          post({type:'status', text:'请完成滑块验证…'});
        });
      } else {
        if (typeof initGeetest4 !== 'function') { fail('极验组件加载失败，请检查网络后重试'); return; }
        initGeetest4({
          captchaId: props.gt, riskType: props.risk_type, product: 'popup', nextWidth: '250px',
          lang: 'zho', userInfo: JSON.stringify({session_id: sessionId}), https: true, protocol: 'https'
        }, function(captcha){
          try { captcha.appendTo('#geetest'); } catch (e) { }
          captcha.onReady(function(){
            post({type:'status', text:'请完成滑块验证…'});
            try {
              var r = captcha.showCaptcha();
              if (r && typeof r.catch === 'function') {
                r.catch(function(err){ fail('安全验证打开失败：' + (err && err.message || err)); });
              }
            } catch (e) {
              fail('安全验证打开失败：' + (e && e.message || e));
            }
          });
          captcha.onSuccess(function(){ ok(captcha.getValidate()); });
          captcha.onError(function(){ fail('安全验证组件出错，请重试'); });
          captcha.onFail(function(){ post({type:'status', text:'验证未通过，请重新完成验证'}); });
          captcha.onClose(function(){ if (!done) { done = true; post({type:'cancel'}); } });
        });
      }
    } catch (e) {
      fail(String(e && e.message || e));
    }
  }
  var script = document.createElement('script');
  script.onerror = function(){ fail('极验验证组件加载失败，请检查网络后重试'); };
  script.onload = start;
  script.src = ('challenge' in props)
    ? 'https://static.geetest.com/static/js/gt.0.4.9.js'
    : 'https://static.geetest.com/v4/gt4.js';
  document.head.appendChild(script);
})();
</script>
</body>
</html>
""".Replace("__DATA__", dataLiteral).Replace("__SESSION__", sessionLiteral);
    }

    private static string Mask(string phone)
        => phone.Length >= 7 ? $"{phone[..3]}****{phone[^4..]}" : phone;

    private sealed class HiddenWebViewClient : WebViewClient
    {
    }

    private sealed class CaptchaBridge : Java.Lang.Object
    {
        private readonly Action<string> _onMessage;

        public CaptchaBridge(Action<string> onMessage) => _onMessage = onMessage;

        [JavascriptInterface]
        [Java.Interop.Export("post")]
        public void Post(string message) => _onMessage(message);
    }
}
