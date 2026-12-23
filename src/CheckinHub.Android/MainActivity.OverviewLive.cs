using System.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private readonly Dictionary<string, View> _ovSectionViews = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _ovSectionSigs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ovProgressIntroDone = new(StringComparer.Ordinal);
    private LinearLayout? _ovContent;
    private View? _ovDisplayEntry;
    private string _ovScopeSig = string.Empty;
    private TextView? _ovPulseBadge;
    private string _ovPulseSig = string.Empty;
    private bool _ovBuilt;
    private string _ovStructureSignature = string.Empty;
    private bool _animateProgressBarsOnce;
    private AuroraButton? _ovHeaderRefresh;
    private AuroraButton? _ovHeaderStop;
    private AuroraButton? _ovHeaderCheckin;

    private void ResetOverviewLive()
    {
        _ovSectionViews.Clear();
        _ovSectionSigs.Clear();
        _ovProgressIntroDone.Clear();
        _ovContent = null;
        _ovDisplayEntry = null;
        _ovScopeSig = string.Empty;
        _ovPulseBadge = null;
        _ovPulseSig = string.Empty;
        _ovBuilt = false;
        _ovStructureSignature = string.Empty;
        _animateProgressBarsOnce = false;
    }

    private string ComputeOverviewStructureSignature()
    {
        var sb = new StringBuilder(128);
        sb.Append(_layoutMode).Append('|').Append(_themeMode).Append('|').Append(_roleLayout).Append('|')
            .Append(UiKit.LowEndDevice ? '1' : '0').Append('|')
            .Append(_profile.Accounts.Count).Append('|')
            .Append(HasSelectedRoles(null) ? '1' : '0').Append('|');
        // 应用内降级提示条属于页头区域，未纳入区块增量更新，纳入结构签名以随出现/清除重建。
        var inAppHint = StaminaReminderNotifier.GetInAppHint(this);
        sb.Append(inAppHint?.Text ?? string.Empty).Append('|').Append(inAppHint?.Page ?? string.Empty).Append('|');
        foreach (var community in _profile.Accounts.Select(a => a.Community).Distinct().OrderBy(c => c))
            sb.Append((int)community).Append(',');
        return sb.ToString();
    }

    private void RegisterOverviewHost(string key, View view, string signature)
    {
        _ovSectionViews[key] = view;
        _ovSectionSigs[key] = signature;
    }

    /// <summary>常驻总览不重建表头：原位同步刷新/停止/签到按钮的可用态与文案。</summary>
    private void SyncOverviewHeader()
    {
        if (_ovHeaderRefresh == null && _ovHeaderStop == null && _ovHeaderCheckin == null)
            return;
        var hasAccounts = _profile.Accounts.Count > 0;
        if (_ovHeaderRefresh != null)
            _ovHeaderRefresh.Enabled = hasAccounts && !IsBusy;
        if (_ovHeaderStop != null)
            _ovHeaderStop.Visibility = _running && !_stopping ? ViewStates.Visible : ViewStates.Gone;
        if (_ovHeaderCheckin != null)
        {
            if (_running)
            {
                var text = _stopping ? "停止中…" : "签到中…";
                if (_ovHeaderCheckin.Text != text)
                    _ovHeaderCheckin.SetLoading(true, text);
            }
            else
            {
                _ovHeaderCheckin.SetIdleText(AreAllSelectedGamesCompletedToday() ? "重新签到" : "全部签到");
                _ovHeaderCheckin.SetLoading(false);
                _ovHeaderCheckin.Enabled = hasAccounts && !IsBusy;
            }
        }
    }

    private void UpdateOverviewInPlace()
    {
        var content = _ovContent;
        if (content == null)
        {
            SyncOverviewHeader();
            return;
        }
        var started = System.Environment.TickCount64;
        var changed = new List<string>();
        _animateProgressBarsOnce = false;

        if (UpdateOverviewSection(content, "accounts", ComputeAccountsSectionSignature(), () => BuildAccountsPanel(null)))
            changed.Add("accounts");

        var pulseSig = ComputePulseSectionSignature();
        if (pulseSig != _ovPulseSig)
        {
            var stats = ComputePulseStats();
            if (_pulseView != null)
            {
                _pulseView.MotionEnabled = _motionEnabled;
                // CK02：进度环 360ms 补间（仅完整模式；低端/关闭直接跳目标值）。
                _pulseView.Update(stats, _running, animate: true, dayStates: ComputeSevenDayStates());
            }
            SetSectionBadge(_ovPulseBadge, stats.Total > 0 ? $"{stats.Settled}/{stats.Total}" : "0/0");
            _ovPulseSig = pulseSig;
            changed.Add("pulse");
        }

        var scopeSig = $"{SelectedRoleCount()}/{TotalRoleCount()}";
        if (scopeSig != _ovScopeSig)
        {
            ReplaceOverviewDisplayEntry(content);
            _ovScopeSig = scopeSig;
            changed.Add("display");
        }

        if (UpdateOverviewSection(content, "resource", ComputeResourceSectionSignature(null),
                () => BuildResourcePanel(null, "resource"), mayAnimate: true))
            changed.Add("resource");
        if (UpdateOverviewSection(content, "activity", ComputeActivitySectionSignature(null),
                () => BuildActivityPanel(null, "activity"), mayAnimate: true))
            changed.Add("activity");
        if (_ovSectionViews.ContainsKey("battle")
            && UpdateOverviewSection(content, "battle", ComputeBattleSectionSignature(null),
                () => BuildBattlePanel(null, "battle"), mayAnimate: true))
            changed.Add("battle");
        if (UpdateOverviewSection(content, "results", ComputeResultsSectionSignature(), () => BuildResultsPanel(null, "results")))
            changed.Add("results");

        SyncOverviewHeader();
        if (changed.Count > 0)
        {
            AppDiagnostics.Log(
                $"[Perf] UpdateOverview changed={string.Join(",", changed)} elapsed={System.Environment.TickCount64 - started}ms");
        }
    }

    private bool UpdateOverviewSection(
        LinearLayout content, string key, string signature, Func<View?> builder, bool mayAnimate = false)
    {
        if (_ovSectionSigs.TryGetValue(key, out var oldSignature) && oldSignature == signature)
            return false;
        _lastSectionBadgeView = null;
        var intro = mayAnimate && !_ovProgressIntroDone.Contains(key)
                    && _infoSnapshots.Any(s => s.Resources.Count > 0 || s.Activities.Count > 0 || s.Events.Count > 0);
        _animateProgressBarsOnce = intro;
        var view = builder();
        _animateProgressBarsOnce = false;
        if (view == null)
            return false;

        var oldWasSkeleton = false;
        if (_ovSectionViews.TryGetValue(key, out var oldView) && content.IndexOfChild(oldView) >= 0)
        {
            oldWasSkeleton = string.Equals(oldView.Tag?.ToString(), "skeleton", StringComparison.Ordinal);
            var index = content.IndexOfChild(oldView);
            var lp = oldView.LayoutParameters;
            content.RemoveView(oldView);
            if (lp != null)
            {
                view.LayoutParameters = lp;
                content.AddView(view, index, lp);
            }
            else
            {
                content.AddView(view, index);
            }
        }

        _ovSectionViews[key] = view;
        _ovSectionSigs[key] = signature;
        if (key == "results" && _filterTransition)
        {
            // NV03 筛选：结果列表 110ms 淡入。
            _filterTransition = false;
            AnimatorUtil.FadeIn(view, 110, 0f, 100);
        }
        else if (mayAnimate || oldWasSkeleton)
        {
            // LM05 加载 → 内容：同区域同高度位置直接换内容，160ms 淡入（不做高度补间）。
            AnimatorUtil.FadeIn(view, 160, 0f, 100);
        }

        if (intro && _lastSectionBadgeView != null)
            _ovProgressIntroDone.Add(key);
        return true;
    }

    private void ReplaceOverviewDisplayEntry(LinearLayout content)
    {
        var view = BuildDisplaySelectionEntry();
        var old = _ovDisplayEntry;
        if (old != null && content.IndexOfChild(old) >= 0)
        {
            var index = content.IndexOfChild(old);
            var lp = old.LayoutParameters;
            content.RemoveView(old);
            if (lp != null)
            {
                view.LayoutParameters = lp;
                content.AddView(view, index, lp);
            }
            else
            {
                content.AddView(view, index);
            }
        }

        _ovDisplayEntry = view;
    }

    private static void SetSectionBadge(TextView? badge, string? text)
    {
        if (badge == null)
            return;
        var value = text ?? string.Empty;
        if (badge.Text == value)
            return;
        badge.Text = value;
        badge.Visibility = string.IsNullOrWhiteSpace(value) ? ViewStates.Gone : ViewStates.Visible;
    }

    private string ComputeAccountsSectionSignature()
    {
        var sb = new StringBuilder(256);
        sb.Append(_page).Append('|').Append(_roleLayout).Append('|').Append(_selectedAccountId).Append('|')
            .Append(IsBusy ? '1' : '0').Append('|');
        foreach (var id in _collapsed.OrderBy(x => x, StringComparer.Ordinal))
            sb.Append(id).Append(',');
        sb.Append('|');
        foreach (var account in _profile.Accounts)
        {
            sb.Append(account.Id).Append(':').Append((int)account.Community).Append(':')
                .Append(account.DisplayName).Append(':').Append(account.Identity).Append(':')
                .Append(account.LastCheckinAt?.Ticks ?? 0).Append(':').Append(account.LastCheckinSummary).Append(':');
            foreach (var role in account.Roles)
            {
                sb.Append(role.GameKey).Append(',').Append(role.Game).Append(',').Append(role.Name).Append(',')
                    .Append(role.Uid).Append(',').Append(role.Server).Append(',').Append(role.Selected ? 1 : 0).Append(';');
            }
            var session = GetSession(account);
            sb.Append('|').Append(session.Phase).Append(':').Append(session.Text).Append(';');
        }

        return sb.ToString();
    }

    private string ComputePulseSectionSignature()
    {
        var stats = ComputePulseStats();
        var sb = new StringBuilder(64);
        sb.Append(stats.Total).Append(',').Append(stats.Success).Append(',').Append(stats.Already).Append(',')
            .Append(stats.Failed).Append(',').Append(stats.None).Append('|')
            .Append(_running ? '1' : '0').Append('|').Append(_motionEnabled ? '1' : '0').Append('|')
            .Append(DateTime.Today.Ticks).Append('|');
        foreach (var state in ComputeSevenDayStates())
            sb.Append((int)state);
        return sb.ToString();
    }

    private string ComputeResourceSectionSignature(Community? community)
    {
        var sb = new StringBuilder(256);
        var hasContent = _infoSnapshots.Any(s =>
            (!community.HasValue || s.Community == community.Value) && s.Community != Community.Netease
            && (s.Resources.Count > 0 || !string.IsNullOrWhiteSpace(s.Error)));
        // 有数据时忽略 loading/validating 标记：刷新状态变化不再重建已有内容区块（只更新变化的数据本身）。
        if (!hasContent)
            sb.Append(_infoLoading ? '1' : '0').Append(_validating ? '1' : '0');
        sb.Append('|').Append(_infoLoadedAt?.Ticks ?? 0).Append('|');
        foreach (var snapshot in _infoSnapshots)
        {
            if (community.HasValue && snapshot.Community != community.Value)
                continue;
            if (snapshot.Community == Community.Netease)
                continue;
            sb.Append(snapshot.AccountId).Append(':').Append(snapshot.Uid).Append(':')
                .Append(snapshot.RoleName).Append(':').Append(snapshot.Server).Append(':')
                .Append(snapshot.Game).Append(':').Append(snapshot.GameKey).Append(':')
                .Append(snapshot.State).Append(':').Append(snapshot.Error).Append(':')
                .Append(IsSnapshotSelected(snapshot) ? '1' : '0').Append('|');
            foreach (var resource in snapshot.Resources)
            {
                sb.Append(resource.Label).Append(',').Append(resource.Current).Append('/').Append(resource.Max).Append(',')
                    .Append(resource.Text).Append(',').Append(resource.Detail).Append(',')
                    .Append(resource.RecoverSeconds).Append(',').Append(resource.IsPrimary ? 1 : 0).Append(';');
            }
        }

        return sb.ToString();
    }

    private string ComputeActivitySectionSignature(Community? community)
    {
        var sb = new StringBuilder(256);
        var hasContent = _infoSnapshots.Any(s =>
            (!community.HasValue || s.Community == community.Value)
            && (s.Activities.Count > 0 || s.Events.Count > 0 || !string.IsNullOrWhiteSpace(s.Error)));
        if (!hasContent)
            sb.Append(_infoLoading ? '1' : '0').Append(_validating ? '1' : '0');
        sb.Append('|').Append(_infoLoadedAt?.Ticks ?? 0).Append('|')
            .Append(GetActivityGameFilter(community)).Append('|')
            .Append(GetActivitySoonFilter(community) ? '1' : '0').Append('|');
        foreach (var snapshot in _infoSnapshots)
        {
            if (community.HasValue && snapshot.Community != community.Value)
                continue;
            sb.Append(snapshot.AccountId).Append(':').Append(snapshot.Uid).Append(':')
                .Append(snapshot.RoleName).Append(':').Append(snapshot.Game).Append(':')
                .Append(snapshot.GameKey).Append(':').Append(snapshot.State).Append(':')
                .Append(snapshot.Error).Append(':').Append(IsSnapshotSelected(snapshot) ? '1' : '0').Append('|');
            AppendProgressStats(sb, snapshot.Activities);
            AppendProgressStats(sb, snapshot.Events);
        }

        return sb.ToString();
    }

    private static void AppendProgressStats(StringBuilder sb, List<ProgressStat> list)
    {
        foreach (var stat in list)
        {
            sb.Append(stat.Label).Append(',').Append(stat.Current).Append('/').Append(stat.Max).Append(',')
                .Append(stat.Detail).Append(',').Append(stat.Period).Append(',')
                .Append(stat.Completed ? 1 : 0).Append(stat.Claimed ? 1 : 0).Append(',')
                .Append(stat.StartTimestamp).Append(',').Append(stat.EndTimestamp).Append(',')
                .Append(stat.IconUrl).Append(';');
        }
    }

    private string ComputeBattleSectionSignature(Community? community)
    {
        var sb = new StringBuilder(256);
        var hasContent = _battleSnapshots.Any(s =>
            (!community.HasValue || s.Community == community.Value)
            && (s.Modes.Count > 0 || !string.IsNullOrWhiteSpace(s.Error)));
        if (!hasContent)
            sb.Append(_battleLoading ? '1' : '0').Append('|');
        sb.Append(_battleLoadedAt?.Ticks ?? 0).Append('|');
        foreach (var snapshot in _battleSnapshots)
        {
            if (community.HasValue && snapshot.Community != community.Value)
                continue;
            sb.Append(snapshot.AccountId).Append(':').Append(snapshot.Uid).Append(':')
                .Append(snapshot.Game).Append(':').Append(snapshot.RoleName).Append(':')
                .Append(snapshot.State).Append(':').Append(snapshot.Error).Append('|');
            foreach (var mode in snapshot.Modes)
            {
                sb.Append(mode.Key).Append(',').Append(mode.Name).Append(',').Append(mode.PeriodName).Append(',')
                    .Append(mode.HasData ? 1 : 0).Append(',').Append(mode.Stars).Append('/').Append(mode.MaxStars).Append(',')
                    .Append(mode.Score).Append('/').Append(mode.MaxScore).Append(',').Append(mode.Detail).Append(';');
            }
        }

        return sb.ToString();
    }

    private string ComputeResultsSectionSignature()
    {
        var sb = new StringBuilder(256);
        sb.Append((int)_resultFilter).Append('|').Append(_running ? '1' : '0').Append('|')
            .Append(_runIndex).Append('/').Append(_runTotal).Append('|').Append(_activeAccountId).Append('|')
            .Append(_activeStage).Append('|');
        if (_lastRun != null)
        {
            sb.Append(_lastRun.Id).Append(',').Append(_lastRun.Scope).Append(',').Append(_lastRun.Stopped ? 1 : 0)
                .Append(',').Append(_lastRun.StartedAt.Ticks).Append('|');
        }

        foreach (var outcome in _currentOutcomes)
        {
            sb.Append(outcome.AccountId).Append(':').Append((int)outcome.Community).Append(':')
                .Append(outcome.AccountName).Append(':').Append(outcome.Step).Append(':')
                .Append(outcome.Game).Append(':').Append(outcome.Role).Append(':')
                .Append(outcome.Success ? '1' : '0').Append(outcome.AlreadySigned ? '1' : '0').Append(':')
                .Append(outcome.Message).Append(':').Append(outcome.Rewards).Append(':')
                .Append(outcome.Progress).Append('|');
        }

        return sb.ToString();
    }
}
