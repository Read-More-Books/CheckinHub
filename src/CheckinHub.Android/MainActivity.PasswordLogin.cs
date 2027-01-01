using Android.Graphics;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 官方社区已有、但此前本应用未提供的账号 + 密码登录入口。
// 目前接入米游社通行证（账号 / 手机号 / 邮箱 + 密码）；密码只用于本次官方请求，从不落盘或写日志。
public partial class MainActivity
{
    private void ShowPasswordLoginDialog(Community community, AccountRecord? target)
    {
        if (_registry.Get(community) is not IPasswordLoginAdapter adapter || !adapter.SupportsPasswordLogin)
        {
            ShowToast($"{community.DisplayName()}暂不支持账号密码登录");
            return;
        }

        var cts = new CancellationTokenSource();
        var closed = false;
        var loggingIn = false;
        AuroraButton? loginButton = null;
        EditText? accountInput = null;
        EditText? passwordInput = null;
        TextView? status = null;

        void SetStatus(string text, Color color)
        {
            if (closed || status == null) return;
            status.SetTextColor(color);
            status.Text = text;
        }

        void UpdateLoginEnabled()
        {
            if (loginButton == null || accountInput == null || passwordInput == null) return;
            loginButton.Enabled = !loggingIn && !closed
                && (accountInput.Text?.Trim().Length ?? 0) > 0
                && (passwordInput.Text?.Length ?? 0) > 0;
        }

        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("账号密码登录",
                target == null ? $"{community.DisplayName()} · 官方通行证账号 / 手机号 / 邮箱 + 密码" : $"重新登录 · {AccountName(target)}",
                community));

            var accountLabel = UiKit.Text(this, "官方账号", 10.5f, Palette.Text2);
            card.AddView(accountLabel);
            accountInput = new EditText(this);
            accountInput.SetTextSize(ComplexUnitType.Sp, 13f);
            accountInput.SetTextColor(Palette.Text);
            accountInput.SetHintTextColor(Palette.Text4);
            accountInput.Hint = "米游社账号 / 手机号 / 邮箱";
            accountInput.InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions;
            accountInput.SetSingleLine(true);
            accountInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(128) });
            accountInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            accountInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            card.AddView(accountInput, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40))
            {
                TopMargin = UiKit.Dp(5),
            });

            var passwordLabel = UiKit.Text(this, "通行证密码", 10.5f, Palette.Text2);
            passwordLabel.SetPadding(0, UiKit.Dp(10), 0, 0);
            card.AddView(passwordLabel);
            passwordInput = new EditText(this);
            passwordInput.SetTextSize(ComplexUnitType.Sp, 13f);
            passwordInput.SetTextColor(Palette.Text);
            passwordInput.SetHintTextColor(Palette.Text4);
            passwordInput.Hint = "请输入密码";
            passwordInput.InputType = InputTypes.ClassText | InputTypes.TextVariationPassword;
            passwordInput.SetSingleLine(true);
            passwordInput.SetFilters(new IInputFilter[] { new InputFilterLengthFilter(128) });
            passwordInput.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
            passwordInput.Background = UiKit.RoundRect(Palette.InputBg, 9, Palette.BorderStrong, 1);
            card.AddView(passwordInput, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40))
            {
                TopMargin = UiKit.Dp(5),
            });
            accountInput.TextChanged += (_, _) => UpdateLoginEnabled();
            passwordInput.TextChanged += (_, _) => UpdateLoginEnabled();

            status = UiKit.Text(this, "密码只用于本次官方登录，不会保存到本机或写入日志。首次在新设备登录可能弹出官方滑块验证。", 11f, Palette.Text2);
            status.SetLineSpacing(0, 1.45f);
            status.SetPadding(0, UiKit.Dp(10), 0, 0);
            card.AddView(status);

            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            loginButton = new AuroraButton(this, "登录", 0, ButtonKind.Primary);
            loginButton.Enabled = false;
            loginButton.Click += async (_, _) =>
            {
                if (closed || loggingIn || accountInput == null || passwordInput == null || loginButton == null) return;
                var accountName = accountInput.Text?.Trim() ?? string.Empty;
                var password = passwordInput.Text ?? string.Empty;
                if (accountName.Length == 0)
                {
                    SetStatus("请输入米游社账号、手机号或邮箱", Palette.Danger);
                    accountInput.RequestFocus();
                    return;
                }
                if (password.Length == 0)
                {
                    SetStatus("请输入通行证密码", Palette.Danger);
                    passwordInput.RequestFocus();
                    return;
                }

                loggingIn = true;
                loginButton.Enabled = false;
                loginButton.Text = "登录中…";
                accountInput.Enabled = false;
                passwordInput.Enabled = false;
                SetStatus("正在向米游社官方通行证验证，必要时请完成滑块验证…", Palette.Text2);
                try
                {
                    var account = await adapter.LoginByPasswordAsync(accountName, password, cts.Token);
                    if (closed) return;
                    closed = true;
                    CloseModal();
                    await SaveNewAccountAsync(account, target);
                }
                catch (System.OperationCanceledException)
                {
                    // 弹窗已关闭或用户取消验证
                }
                catch (Exception ex)
                {
                    if (!closed)
                    {
                        SetStatus(ex.Message, Palette.Danger);
                        accountInput.Enabled = true;
                        passwordInput.Enabled = true;
                        passwordInput.Text = string.Empty;
                        loginButton.Text = "登录";
                        UpdateLoginEnabled();
                    }
                }
                finally
                {
                    loggingIn = false;
                }
            };
            card.AddView(BuildModalFooter(cancel, loginButton));
            accountInput.Post(() => accountInput.RequestFocus());
        }, () =>
        {
            closed = true;
            cts.Cancel();
        }, maxWidthDp: 440);
    }
}
