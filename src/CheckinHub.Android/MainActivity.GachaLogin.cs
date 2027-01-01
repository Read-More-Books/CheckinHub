using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 抽卡记录使用与账号页完全相同的登录中心：任何一处登录都提供全部方式、保存完整凭据并复用。
public partial class MainActivity
{
    private void AppendGachaLoginMethods(LinearLayout panel, GachaGameRule rule)
    {
        // 方舟 / 终末地沿用森空岛完整账号登录，读取时再按角色取官方记录。
        if (rule.AuthKind == "skland")
        {
            AppendSklandGachaLogin(panel, rule);
            return;
        }

        var block = new LinearLayout(this) { Orientation = Orientation.Vertical };
        block.SetPadding(0, UiKit.Dp(12), 0, 0);
        if (GachaLoginService.SupportsDirectLogin(rule.GameKey))
        {
            var candidates = GachaLoginService.FindStoredLogins(_profile, rule.GameKey);
            var loginButton = new AuroraButton(this, "登录直读", Resource.Drawable.ic_log_in, ButtonKind.Primary, small: true);
            loginButton.Enabled = !_gachaFetching;
            loginButton.ContentDescription = candidates.Count switch
            {
                0 => "登录直读，打开米游社完整登录：账号密码、手机号、导入 Token 或扫码",
                1 => "登录直读，一键读取已登录账号",
                _ => $"登录直读，选择已登录账号（{candidates.Count} 个）",
            };
            loginButton.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                var fresh = GachaLoginService.FindStoredLogins(_profile, rule.GameKey);
                if (fresh.Count == 1)
                    _ = FetchGachaFromStoredLoginAsync(fresh[0]);
                else if (fresh.Count > 1)
                    ShowGachaStoredLoginChooser(fresh);
                else
                    ShowAddMethodDialog(Community.MiHoYo, null);
            };
            block.AddView(loginButton, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(10) });

            var statusCopy = candidates.Count switch
            {
                0 => "首次使用会打开与账号页相同的完整米游社登录，可选账号密码、手机号、导入 Token 或扫码。登录成功会加密保存完整账号并拉取角色，之后「登录直读」直接复用，不再重复登录。",
                1 => $"已登录 · {candidates[0].Account.DisplayName} · UID {candidates[0].Role.Uid} · 点按直接读取",
                _ => $"已登录 {candidates.Count} 个账号 · 点按选择要读取的账号",
            };
            var summary = UiKit.Text(this, statusCopy, 10.5f, Palette.Text2);
            summary.SetLineSpacing(0f, 1.38f);
            summary.SetPadding(UiKit.Dp(2), UiKit.Dp(6), UiKit.Dp(2), 0);
            block.AddView(summary);
            if (candidates.Count > 0)
            {
                var relogin = new AuroraButton(this, "切换账号 / 重新授权", Resource.Drawable.ic_log_in, ButtonKind.Secondary, small: true);
                relogin.Enabled = !_gachaFetching;
                relogin.Click += (_, _) =>
                {
                    if (_gachaFetching) return;
                    // 单个账号时作为重新授权目标；登录成其他账号会按身份新增，不会覆盖原账号。
                    ShowAddMethodDialog(Community.MiHoYo, candidates.Count == 1 ? candidates[0].Account : null);
                };
                block.AddView(relogin, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)) { TopMargin = UiKit.Dp(6) });
            }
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
}
