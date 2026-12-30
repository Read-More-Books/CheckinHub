using Android.Content;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// v3.7：方舟 / 终末地直接复用已登录的森空岛账号。进入游戏时自动读取一次；多角色由用户点选，不经手任何新密码或 token。
public partial class MainActivity
{
    private readonly HashSet<string> _gachaSklandAutoAttempted = new(StringComparer.Ordinal);

    /// <summary>读取页主入口：只列真实存在、带登录态且有对应角色的候选；没有登录时只引导到森空岛登录。</summary>
    private void AppendSklandGachaLogin(LinearLayout panel, GachaGameRule rule)
    {
        var candidates = GachaLoginService.FindSklandLogins(_profile, rule.GameKey);
        var block = new LinearLayout(this) { Orientation = Orientation.Vertical };
        block.SetPadding(0, UiKit.Dp(12), 0, 0);
        if (candidates.Count == 0)
        {
            var goLogin = new AuroraButton(this, "去登录森空岛", Resource.Drawable.ic_log_in, ButtonKind.Primary, small: true);
            goLogin.Enabled = !_gachaFetching;
            goLogin.ContentDescription = "前往森空岛账号页登录，之后回到这里自动读取抽卡记录";
            goLogin.Click += (_, _) => { if (!_gachaFetching) SelectPage(AppPage.Skland); };
            block.AddView(goLogin, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(2) });
            var guide = UiKit.Text(this, "还没有已登录的森空岛账号。到森空岛页登录后回到这里，会自动读取官方抽卡记录，不用填写 UID、不用粘贴链接，也不需要再次授权。", 10.5f, Palette.Text2);
            guide.SetLineSpacing(0f, 1.38f);
            guide.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
            block.AddView(guide);
        }
        else
        {
            var read = new AuroraButton(this, candidates.Count == 1 ? "从森空岛读取" : $"从森空岛读取（{candidates.Count} 个角色）", Resource.Drawable.ic_refresh, ButtonKind.Primary, small: true);
            read.Enabled = !_gachaFetching;
            read.ContentDescription = candidates.Count == 1 ? "使用已登录的森空岛直接读取官方抽卡记录" : $"已登录森空岛，点按选择要读取的角色，共 {candidates.Count} 个";
            read.Click += (_, _) =>
            {
                if (_gachaFetching) return;
                var fresh = GachaLoginService.FindSklandLogins(_profile, rule.GameKey);
                if (fresh.Count == 1) _ = FetchGachaFromSklandAsync(fresh[0]);
                else if (fresh.Count > 1) ShowSklandGachaLoginChooser(fresh);
                else
                {
                    _gachaMessage = "没有找到已登录的森空岛角色，请到森空岛页登录或刷新角色后再试。已有本机记录不受影响。";
                    _gachaMessageError = true;
                    RenderPage();
                }
            };
            block.AddView(read, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(2) });
            var copy = candidates.Count == 1
                ? $"已复用森空岛登录 · {candidates[0].Account.DisplayName} · {candidates[0].Role.Name} · UID {candidates[0].Role.Uid}"
                : $"已登录森空岛 · 找到 {candidates.Count} 个可读取角色 · 每个角色分别保存在本机";
            var summary = UiKit.Text(this, copy, 10.5f, Palette.Text2);
            summary.SetLineSpacing(0f, 1.38f);
            summary.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
            block.AddView(summary);
            var hint = UiKit.Text(this, candidates.Count == 1
                ? "登录后进入本页会自动读取一次，也可随时点按重新读取。只读取官方记录，不消耗或代抽游戏资源；读取失败不会改动已有记录。"
                : "点按上方按钮选择要读取的角色。同一森空岛账号下的多个角色分别保存在本机，不会混合统计。", 9.8f, Palette.Text3);
            hint.SetLineSpacing(0f, 1.34f);
            hint.SetPadding(UiKit.Dp(2), UiKit.Dp(4), UiKit.Dp(2), 0);
            block.AddView(hint);
        }
        panel.AddView(block);
    }

    /// <summary>仅在已选游戏的森空岛候选恰好一个时自动触发；每次进入/切换仅尝试一次，失败后由用户点按重试，避免渲染循环。</summary>
    private void TryAutoFetchSklandGacha()
    {
        if (_page != AppPage.Gacha || _gachaFetching || _profile == null) return;
        var rule = GachaGameCatalog.Get(_gachaGame);
        if (rule == null || rule.AuthKind != "skland") return;
        var candidates = GachaLoginService.FindSklandLogins(_profile, rule.GameKey);
        if (candidates.Count != 1) return;
        var login = candidates[0];
        var host = _pageHost;
        if (host == null) return;
        host.Post(() =>
        {
            if (_page != AppPage.Gacha || _gachaFetching || _gachaGame != login.GameKey) return;
            var attemptKey = login.GameKey + "|" + login.Account.Id + "|" + login.Role.Uid + "|" + login.Role.Region;
            if (!_gachaSklandAutoAttempted.Add(attemptKey)) return;
            _ = FetchGachaFromSklandAsync(login);
        });
    }

    private async Task FetchGachaFromSklandAsync(GachaStoredLogin login)
    {
        if (_gachaFetching) return;
        EnsureGachaService();
        UiKit.HideSoftKeyboard(this);
        var account = login.Account;
        var role = login.Role;
        var gameKey = login.GameKey;
        await RunGachaFetchAsync(gameKey, (ct, progress) => _gachaService!.FetchSklandAsync(gameKey, account, role, ct, progress), clearLinkInputOnSuccess: false);
    }

    private void ShowSklandGachaLoginChooser(IReadOnlyList<GachaStoredLogin> candidates)
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("选择森空岛角色", "用已登录的森空岛直接读取抽卡记录", iconRes: Resource.Drawable.ic_log_in));
            foreach (var candidate in candidates)
            {
                var login = candidate;
                var button = new AuroraButton(this, login.Label, 0, ButtonKind.Secondary, small: true);
                button.Click += (_, _) =>
                {
                    CloseModal();
                    _ = FetchGachaFromSklandAsync(login);
                };
                card.AddView(button, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(7) });
            }
            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(cancel));
        });
    }
}