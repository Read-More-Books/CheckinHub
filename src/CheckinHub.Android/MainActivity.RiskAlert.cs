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
        _riskAlertTitle = UiKit.Text(this, "平台限制了自动请求 · 登录不一定失效", 15.5f, Palette.OnDanger, bold: true);
        _riskAlertTitle.SetLineSpacing(0, 1.25f);
        head.AddView(_riskAlertTitle, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        _riskAlertBar.AddView(head);
        _riskAlertBody = UiKit.Text(this, string.Empty, 12f, Palette.OnDanger);
        _riskAlertBody.SetLineSpacing(0, 1.4f);
        _riskAlertBody.SetPadding(UiKit.Dp(33), UiKit.Dp(6), 0, 0);
        _riskAlertBar.AddView(_riskAlertBody);
        var actionRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        actionRow.SetGravity(GravityFlags.CenterVertical);
        var action = UiKit.Text(this, "今天已手动签到，不再提示", 12.5f, Palette.IsLight ? Color.ParseColor("#842D2B") : Color.ParseColor("#FFE4DF"), bold: true);
        action.Gravity = GravityFlags.Center;
        action.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
        action.Background = UiKit.RoundRect(Palette.IsLight ? Color.ParseColor("#FFF8F0") : Color.ParseColor("#2B0909"), 11);
        action.Clickable = true;
        action.ContentDescription = "今天已在官方 App 手动签到；只标记今天完成并停止自动请求，不发送任何重试";
        action.Click += (_, _) => MarkActiveRiskManuallyCompleted();
        actionRow.AddView(action, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var dismiss = UiKit.Text(this, "知道了", 12.5f, Palette.OnDanger, bold: true);
        dismiss.Gravity = GravityFlags.Center;
        dismiss.SetPadding(UiKit.Dp(14), UiKit.Dp(9), UiKit.Dp(14), UiKit.Dp(9));
        dismiss.Background = UiKit.RoundRect(Palette.Alpha(Color.Black, 0.16f), 11, Palette.Alpha(Palette.OnDanger, 0.35f), 1);
        dismiss.Clickable = true;
        dismiss.ContentDescription = "知道了，收起风控提示；不会解除暂停或自动重试";
        dismiss.Click += (_, _) => DismissRiskAlerts();
        actionRow.AddView(dismiss, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(8) });
        _riskAlertBar.AddView(actionRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(9), LeftMargin = UiKit.Dp(33) });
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
        _riskAlertTitle.Text = active.Count == 1 ? "平台限制了自动请求 · 登录不一定失效" : $"平台限制了 {active.Count} 个账号的自动请求";
        var who = string.Join("、", names.Take(3)) + (names.Count > 3 ? $" 等 {names.Count} 个账号" : string.Empty);
        _riskAlertBody.Text = $"{who} 的自动请求被安全验证或频率限制拦截，登录不一定失效。自动刷新与签到已暂停，不会自动重试。今天已手动签到请点「今天已手动签到」；查看验证步骤请点上方标题。";
        _riskAlertBar.Visibility = ViewStates.Visible;
        _riskAlertBar.Invalidate();
    }

    /// <summary>收起当前风控提示：不清除冷却、不放行自动任务，也不发送任何重试请求；新的风控失败会再次显示。</summary>
    private void DismissRiskAlerts()
    {
        var active = ActiveRiskAccounts();
        if (active.Count == 0) { UpdateRiskAlert(); return; }
        var now = DateTimeOffset.Now;
        RecordRefreshHealth(ledger =>
        {
            foreach (var pair in active) ledger.DismissAlert(pair.Account.Id, now);
        });
        UpdateRiskAlert();
        SetStatus("已收起风控提示；自动任务仍保持暂停，不会自动重试");
        UpdateStatusBar();
        ShowToast("已收起风控提示，暂停状态不变");
    }

    /// <summary>用户确认今天已在官方 App 手动签到：今天不再自动签到该账号，不发送任何请求，也不伪造服务端成功。</summary>
    private void MarkAccountManuallyCompletedToday(AccountRecord account)
    {
        var saved = _todayCheckins.MarkManuallyCompletedToday(account);
        var now = DateTimeOffset.Now;
        RecordRefreshHealth(ledger => ledger.MarkManualResolvedToday(account.Id, now));
        if (saved)
            SetSession(account.Id, SessionPhase.ManualCompleted, "今日已手动签到");
        UpdateRiskAlert();
        var message = saved
            ? "已记录：今天已在官方 App 手动完成，不再自动签到或重试；明天恢复。"
            : "已收起提示，但今日记录未保存；请稍后再试。";
        SetStatus(saved ? "今天已手动完成：今天不再自动重试，明天恢复检查" : "已收起提示，但今日手动完成记录保存失败");
        UpdateStatusBar();
        RenderPage();
        ShowToast(saved ? "今天不再自动签到这个账号" : "提示已收起，记录保存失败");
    }

    private void MarkActiveRiskManuallyCompleted()
    {
        var active = ActiveRiskAccounts();
        if (active.Count == 0) { UpdateRiskAlert(); return; }
        if (active.Count == 1)
        {
            MarkAccountManuallyCompletedToday(active[0].Account);
            return;
        }
        UiKit.Haptic(_riskAlertBar);
        var labels = active.Select(p => $"{p.Account.Community.DisplayName()} · {RiskAccountName(p.Account)} · UID {p.Account.Identity}").ToArray();
        new AlertDialog.Builder(this)
            .SetTitle("选择今天已在官方 App 手动签到的账号")
            .SetItems(labels, (_, e) =>
            {
                if (e.Which >= 0 && e.Which < active.Count) MarkAccountManuallyCompletedToday(active[e.Which].Account);
            })
            .SetNegativeButton("取消", (_, _) => { })
            .Show();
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
            .SetNegativeButton("知道了", (_, _) => DismissRiskAlerts())
            .Show();
    }

    /// <summary>只能由用户点击警示/操作后打开。说明官方人工验证顺序，确认后才发一次有意识的手动签到请求。</summary>
    private void ShowRiskVerificationGuide(AccountRecord account)
    {
        _refreshHealth.TryGet(account.Id, out var health);
        var community = account.Community.DisplayName();
        var stage = string.IsNullOrWhiteSpace(health?.LastFailureStage) ? "平台请求" : health!.LastFailureStage;
        var message = $"「{community} · {RiskAccountName(account)}」在{stage}遇到安全验证或请求频繁。\n\n1. 到{community}官方 App 手动完成签到或验证。\n2. 完成后回到这里，点「已手动验证，重试一次」；仅发送一次，仍受限会继续暂停。\n\n今天已签到请点「今天已手动签到」，今天不再自动请求。\n这不是登录失效，重新登录不会解除限制；网络失败不是风控，稍后普通重试即可。";
        new AlertDialog.Builder(this)
            .SetTitle("平台风控提示 · 请手动验证一次")
            .SetMessage(message)
            .SetNeutralButton("今天已手动签到", (_, _) => MarkAccountManuallyCompletedToday(account))
            .SetNegativeButton("知道了", (_, _) =>
            {
                var now = DateTimeOffset.Now;
                RecordRefreshHealth(ledger => ledger.DismissAlert(account.Id, now));
                UpdateRiskAlert();
                SetStatus("已收起风控提示；暂停状态不变，未发送重试请求");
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
