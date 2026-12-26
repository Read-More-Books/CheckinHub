using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// v3.3 风控人工接管：平台验证/限流出现时跨页面常驻高对比警示，明确引导到官方 App 手动验证，
// 再由用户显式点一次重试。网络失败、其他错误不会触发此警示，不自动弹人机验证。
public partial class MainActivity
{
    private LinearLayout? _riskAlertBar;
    private TextView? _riskAlertTitle;
    private TextView? _riskAlertBody;

    private void BuildRiskAlertBar()
    {
        _riskAlertBar = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _riskAlertBar.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        _riskAlertBar.Background = UiKit.Gradient(Palette.DangerStart, Palette.DangerEnd, 16, Palette.Amber, 1.8f);
        if (Palette.IsLight) _riskAlertBar.Elevation = UiKit.Dpf(5);
        _riskAlertBar.Clickable = true;
        _riskAlertBar.Focusable = true;
        _riskAlertBar.ContentDescription = "平台风控提示，点按查看手动验证步骤";
        _riskAlertBar.Click += (_, _) => ShowRiskVerificationChooser();
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        var icon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 24, Palette.OnDanger);
        head.AddView(icon, new LinearLayout.LayoutParams(UiKit.Dp(24), UiKit.Dp(24)) { RightMargin = UiKit.Dp(9) });
        _riskAlertTitle = UiKit.Text(this, "平台风控提示 · 请手动验证一次", 15.5f, Palette.OnDanger, bold: true);
        _riskAlertTitle.SetLineSpacing(0, 1.25f);
        head.AddView(_riskAlertTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _riskAlertBar.AddView(head);
        _riskAlertBody = UiKit.Text(this, string.Empty, 12f, Palette.OnDanger);
        _riskAlertBody.SetLineSpacing(0, 1.4f);
        _riskAlertBody.SetPadding(UiKit.Dp(33), UiKit.Dp(6), 0, 0);
        _riskAlertBar.AddView(_riskAlertBody);
        var action = UiKit.Text(this, "查看手动验证步骤并重试一次  ›", 12.5f, Palette.IsLight ? Color.ParseColor("#842D2B") : Color.ParseColor("#FFE4DF"), bold: true);
        action.Gravity = GravityFlags.Center;
        action.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
        action.Background = UiKit.RoundRect(Palette.IsLight ? Color.ParseColor("#FFF8F0") : Color.ParseColor("#2B0909"), 11);
        action.Clickable = true;
        action.Click += (_, _) => ShowRiskVerificationChooser();
        _riskAlertBar.AddView(action, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(9), LeftMargin = UiKit.Dp(33) });
        _riskAlertBar.Visibility = ViewStates.Gone;
    }

    private List<(AccountRecord Account, AccountRefreshHealth Health)> ActiveRiskAccounts()
    {
        var result = new List<(AccountRecord, AccountRefreshHealth)>();
        if (_profile == null || _refreshHealth == null) return result;
        foreach (var health in _refreshHealth.ActivePlatformAlerts(DateTimeOffset.Now))
        {
            var account = _profile.Accounts.FirstOrDefault(a => a.Id == health.AccountId);
            if (account != null) result.Add((account, health));
        }
        return result;
    }

    /// <summary>由健康记录变更与外壳重建调用；无风控时完全隐藏，不占版面。</summary>
    private void UpdateRiskAlert()
    {
        if (_riskAlertBar == null || _riskAlertTitle == null || _riskAlertBody == null) return;
        var active = ActiveRiskAccounts();
        if (active.Count == 0)
        {
            _riskAlertBar.Visibility = ViewStates.Gone;
            return;
        }
        var names = active.Select(p => $"{p.Account.Community.DisplayName()} · {RiskAccountName(p.Account)}").ToList();
        _riskAlertTitle.Text = active.Count == 1 ? "平台风控提示 · 请手动验证一次" : $"平台风控提示 · {active.Count} 个账号需要手动验证";
        var who = string.Join("、", names.Take(3)) + (names.Count > 3 ? $" 等 {names.Count} 个账号" : string.Empty);
        _riskAlertBody.Text = $"{who} 最近遇到平台安全验证或频率限制。请主动打开对应官方 App 手动完成签到/滑块验证，再回本应用点下方按钮只重试一次。自动刷新与自动签到已暂停，不会自动弹验证或循环重试。";
        _riskAlertBar.Visibility = ViewStates.Visible;
        _riskAlertBar.Invalidate();
    }

    private static string RiskAccountName(AccountRecord account)
        => string.IsNullOrWhiteSpace(account.DisplayName) ? "未命名账号" : account.DisplayName.Trim();

    private void ShowRiskVerificationChooser()
    {
        UiKit.Haptic(_riskAlertBar);
        var active = ActiveRiskAccounts();
        if (active.Count == 0) { UpdateRiskAlert(); return; }
        if (active.Count == 1) { ShowRiskVerificationGuide(active[0].Account); return; }
        var labels = active.Select(p => $"{p.Account.Community.DisplayName()} · {RiskAccountName(p.Account)} · UID {p.Account.Identity}").ToArray();
        new AlertDialog.Builder(this)
            .SetTitle("选择要手动验证的账号")
            .SetItems(labels, (_, e) =>
            {
                if (e.Which >= 0 && e.Which < active.Count) ShowRiskVerificationGuide(active[e.Which].Account);
            })
            .SetNegativeButton("暂不处理", (_, _) => SetStatus("保留风控暂停，未发送重试请求"))
            .Show();
    }

    /// <summary>只能由用户点击警示/操作后打开。说明官方人工验证顺序，确认后才发一次有意识的手动签到请求。</summary>
    private void ShowRiskVerificationGuide(AccountRecord account)
    {
        _refreshHealth.TryGet(account.Id, out var health);
        var community = account.Community.DisplayName();
        var stage = string.IsNullOrWhiteSpace(health?.LastFailureStage) ? "平台请求" : health!.LastFailureStage;
        var message = $"检测到「{community} · {RiskAccountName(account)}」在{stage}时遇到平台安全验证或频率限制。\n\n请按顺序手动处理：\n1. 打开 {community} 官方 App，进入这个账号，自己手动完成签到，或在官方 App 出现安全验证时由你亲自完成滑块/人机验证。\n2. 确认官方 App 已正常完成，再回到 CheckinHub。\n3. 点下方「已手动验证，重试一次」。应用只发送这一次签到请求；若仍被拦截会重新进入冷却，自动任务继续暂停，不会循环重试。\n\n注意：本提示是平台风控，不是网络故障，也不是登录已失效。网络失败请稍后普通重试，无需做验证。";
        new AlertDialog.Builder(this)
            .SetTitle("平台风控提示 · 请手动验证一次")
            .SetMessage(message)
            .SetNegativeButton("暂不处理", (_, _) =>
            {
                SetStatus("保留风控暂停，未发送重试请求");
                UpdateStatusBar();
            })
            .SetPositiveButton("已手动验证，重试一次", (_, _) =>
            {
                if (IsBusy)
                {
                    ShowToast("当前有任务正在进行，请稍后再手动重试一次");
                    return;
                }
                _ = RunCheckinAsync(new[] { account }, "人工确认后重试一次", null, allowCoolingRetry: true);
            })
            .Show();
    }
}
