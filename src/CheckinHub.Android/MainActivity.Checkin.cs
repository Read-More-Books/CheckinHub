using Android.Content.Res;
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

public enum ResultFilter
{
    All,
    Failed,
    Already,
}

public partial class MainActivity
{
    private readonly List<CheckinOutcome> _currentOutcomes = new();
    private CheckinRun? _lastRun;
    private ResultFilter _resultFilter = ResultFilter.All;
    private bool _animateResults;
    private string _activeStage = string.Empty;
    private TextView? _liveLabel;

    private void SetCheckinStage(AccountRecord account, string stage)
    {
        if (!_running || _activeAccountId != account.Id)
            return;
        _activeStage = stage;
        var text = $"正在签到 {_runIndex}/{_runTotal} · {AccountName(account)} · {account.Community.DisplayName()} · {stage}";
        SetStatus(text);
        UpdateStatusBar();
        if (_liveLabel != null)
            _liveLabel.Text = text;
    }

    private static string AccountName(AccountRecord account)
        => string.IsNullOrWhiteSpace(account.DisplayName) ? "未命名账号" : account.DisplayName;

    private SensorStateForSession GetSession(AccountRecord account)
    {
        if (_running && _activeAccountId == account.Id)
            return new SensorStateForSession(SessionPhase.Checking, "签到中…");
        if (_sessionState.TryGetValue(account.Id, out var state))
            return new SensorStateForSession(state.Phase, state.Text);
        return new SensorStateForSession(SessionPhase.Unknown, "待校验");
    }

    private readonly record struct SensorStateForSession(SessionPhase Phase, string Text);

    private void SetSession(string accountId, SessionPhase phase, string text)
        => _sessionState[accountId] = new SessionState(phase, text);

    // ---------------- 登录态校验 ----------------

    private async Task ValidateAllAsync(bool silent = false)
    {
        if (_running || _validating)
            return;
        if (_profile.Accounts.Count == 0)
        {
            if (!silent)
                SetStatus("还没有任何账号");
            return;
        }

        await ValidateAccountsAsync(_profile.Accounts.ToList(), silent);
    }

    private async Task ValidateAccountsAsync(IReadOnlyList<AccountRecord> accounts, bool silent = false)
    {
        if (_running)
            return;
        if (accounts.Count == 0)
        {
            if (!silent)
                SetStatus("还没有任何账号");
            return;
        }

        if (_validating)
        {
            // 慢网提示中的「重试」：取消当前等待并重新发起一次校验。
            _validationRetry = true;
            _validationCts?.Cancel();
            return;
        }

        _validating = true;
        _validationNotice = null;
        _singleValidationAccountId = null;
        _validationRetry = false;
        var generation = ++_validationGeneration;
        var previousStates = accounts.ToDictionary(
            a => a.Id,
            a => _sessionState.TryGetValue(a.Id, out var state) ? state : null);

        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        _validationCts = cts;
        RenderPage();

        if (!IsNetworkAvailable())
        {
            RestoreSessions(previousStates);
            _validating = false;
            _validationCts = null;
            _validationGeneration++;
            cts.Dispose();
            _validationNotice = "offline";
            SetStatus("当前离线，已显示本地数据");
            UpdateStatusBar();
            RenderPage();
            return;
        }

        _root.PostDelayed(() =>
        {
            if (generation != _validationGeneration || !_validating)
                return;
            if (_validationNotice == null)
            {
                _validationNotice = "slow";
                UpdateStatusBar();
            }
        }, 2000);

        var list = accounts.ToList();
        var timedOut = false;
        var retryRequested = false;
        try
        {
            var index = 0;
            foreach (var account in list)
            {
                if (cts.IsCancellationRequested)
                    break;
                index++;
                SetStatus($"正在校验登录态 {index}/{list.Count}：{AccountName(account)}");
                UpdateStatusBar();
                await ValidateAccountAsync(account, cts.Token);
                if (generation != _validationGeneration)
                    return;
                RenderPage();
            }
        }
        catch (OperationCanceledException)
        {
            if (_validationRetry)
                retryRequested = true;
            else
                timedOut = true;
        }

        if (generation != _validationGeneration)
            return;

        if (!timedOut && !retryRequested && cts.IsCancellationRequested)
        {
            if (_validationRetry)
                retryRequested = true;
            else
                timedOut = true;
        }

        _validating = false;
        _validationCts = null;
        cts.Dispose();

        if (retryRequested)
        {
            RestoreSessions(previousStates);
            _validationRetry = false;
            _validationNotice = null;
            UpdateStatusBar();
            RenderPage();
            _ = ValidateAllAsync(silent);
            return;
        }

        if (timedOut)
        {
            RestoreSessions(previousStates);
            _validationNotice = "timeout";
            SetStatus("校验超时 · 当前显示上次缓存状态");
            UpdateStatusBar();
            RenderPage();
            return;
        }

        _validationNotice = null;
        _store.Save(_profile);
        _lastValidationAt = DateTimeOffset.Now;
        var valid = list.Count(a =>
            _sessionState.TryGetValue(a.Id, out var s) && s.Phase == SessionPhase.LoggedIn);
        SetStatus($"登录态校验完成：{valid}/{list.Count} 个账号在线 · {DateTime.Now:HH:mm:ss}");
        UpdateStatusBar();
        RenderPage();
    }

    private void RestoreSessions(Dictionary<string, SessionState?> previousStates)
    {
        foreach (var pair in previousStates)
        {
            if (pair.Value == null)
                _sessionState.Remove(pair.Key);
            else
                _sessionState[pair.Key] = pair.Value;
        }
    }

    private async Task ValidateAccountAsync(AccountRecord account, CancellationToken outerToken = default)
    {
        SetSession(account.Id, SessionPhase.Validating, "校验中…");
        var adapter = _registry.Get(account.Community);
        try
        {
            using var cts = new CancellationTokenSource();
            using var registration = outerToken.Register(() =>
            {
                try
                {
                    cts.Cancel();
                }
                catch
                {
                    // 已释放时忽略
                }
            });
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            var check = await adapter.ValidateAsync(account, cts.Token);
            if (outerToken.IsCancellationRequested)
                throw new OperationCanceledException(outerToken);
            if (check.Valid)
            {
                if (!string.IsNullOrWhiteSpace(check.DisplayName))
                    account.DisplayName = check.DisplayName;
                if (!string.IsNullOrWhiteSpace(check.Identity))
                    account.Identity = check.Identity;
                if (check.Roles.Count > 0)
                {
                    account.Roles = MergeRoles(account.Roles, check.Roles);
                    account.Meta.Remove("roleError");
                }

                SetSession(account.Id, SessionPhase.LoggedIn, "已登录");
            }
            else
            {
                SetSession(account.Id, SessionPhase.Expired, "登录已过期");
                account.LastCheckinSummary = check.Message;
            }
        }
        catch (OperationCanceledException) when (outerToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SetSession(account.Id, SessionPhase.Failed, "校验失败");
            account.LastCheckinSummary = ex.Message;
        }
    }

    private async Task ValidateSelectedAccountAsync(AccountRecord account)
    {
        if (IsBusy)
            return;
        _validating = true;
        _validationNotice = null;
        _singleValidationAccountId = account.Id;
        _validationRetry = false;
        var generation = ++_validationGeneration;
        var previousStates = new Dictionary<string, SessionState?>();
        foreach (var item in _profile.Accounts)
            previousStates[item.Id] = _sessionState.TryGetValue(item.Id, out var state) ? state : null;

        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        _validationCts = cts;
        SetStatus($"正在校验登录态：{AccountName(account)}");
        UpdateStatusBar();
        RenderPage();

        if (!IsNetworkAvailable())
        {
            RestoreSessions(previousStates);
            _validating = false;
            _validationCts = null;
            _validationGeneration++;
            cts.Dispose();
            _validationNotice = "offline";
            SetStatus("当前离线，已显示本地数据");
            UpdateStatusBar();
            RenderPage();
            return;
        }

        _root.PostDelayed(() =>
        {
            if (generation != _validationGeneration || !_validating)
                return;
            if (_validationNotice == null)
            {
                _validationNotice = "slow";
                UpdateStatusBar();
            }
        }, 2000);

        var timedOut = false;
        var retryRequested = false;
        try
        {
            await ValidateAccountAsync(account, cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (_validationRetry)
                retryRequested = true;
            else
                timedOut = true;
        }

        if (generation != _validationGeneration)
            return;

        if (!timedOut && !retryRequested && cts.IsCancellationRequested)
        {
            if (_validationRetry)
                retryRequested = true;
            else
                timedOut = true;
        }

        _validating = false;
        _validationCts = null;
        cts.Dispose();

        if (retryRequested)
        {
            RestoreSessions(previousStates);
            _validationRetry = false;
            _validationNotice = null;
            UpdateStatusBar();
            RenderPage();
            _ = ValidateSelectedAccountAsync(account);
            return;
        }

        if (timedOut)
        {
            RestoreSessions(previousStates);
            _validationNotice = "timeout";
            SetStatus("校验超时 · 当前显示上次缓存状态");
            UpdateStatusBar();
            RenderPage();
            return;
        }

        _validationNotice = null;
        _lastValidationAt = DateTimeOffset.Now;
        _store.Save(_profile);
        SetStatus($"登录态校验完成：{AccountName(account)} · {DateTime.Now:HH:mm:ss}");
        UpdateStatusBar();
        RenderPage();
    }

    private static List<RoleInfo> MergeRoles(IReadOnlyList<RoleInfo> oldRoles, IReadOnlyList<RoleInfo> freshRoles)
    {
        var merged = new List<RoleInfo>();
        foreach (var fresh in freshRoles)
        {
            var old = oldRoles.FirstOrDefault(r =>
                    !string.IsNullOrEmpty(fresh.Uid) && r.Uid == fresh.Uid &&
                    (string.IsNullOrEmpty(r.GameKey) || r.GameKey == fresh.GameKey))
                ?? oldRoles.FirstOrDefault(r => r.Uid == fresh.Uid && r.Game == fresh.Game)
                ?? oldRoles.FirstOrDefault(r => r.GameKey == fresh.GameKey && r.Name == fresh.Name)
                ?? oldRoles.FirstOrDefault(r => r.Game == fresh.Game && r.Name == fresh.Name);
            if (old != null)
                fresh.Selected = fresh.Selected && old.Selected;
            merged.Add(fresh);
        }

        return merged;
    }

    // ---------------- 签到执行 ----------------

    private async Task CheckinAllAsync()
    {
        if (_profile.Accounts.Count == 0)
        {
            SetStatus("还没有任何账号");
            return;
        }

        var scope = AreAllSelectedGamesCompletedToday() ? "重新签到" : "全部社区";
        await RunCheckinAsync(_profile.Accounts.ToList(), scope, null);
    }

    private async Task CheckinCommunityAsync(Community community)
    {
        var accounts = _profile.Accounts.Where(a => a.Community == community).ToList();
        if (accounts.Count == 0)
        {
            SetStatus($"当前还没有{community.DisplayName()}账号");
            return;
        }

        await RunCheckinAsync(accounts, community.DisplayName(), community);
    }

    private async Task CheckinSingleAsync(AccountRecord account)
    {
        await RunCheckinAsync(new[] { account }, AccountName(account), null);
    }

    private async Task RetryFailedAsync()
    {
        if (IsBusy)
            return;
        var failedIds = _currentOutcomes
            .Where(o => !o.Success && (_pageCommunity == null || o.Community == _pageCommunity))
            .Select(o => o.AccountId)
            .Distinct()
            .ToHashSet();
        var accounts = _profile.Accounts.Where(a => failedIds.Contains(a.Id)).ToList();
        if (accounts.Count == 0)
        {
            ShowToast("没有需要重试的失败项");
            return;
        }

        await RunCheckinAsync(accounts, "重试失败项", _pageCommunity);
    }

    private async Task RunCheckinAsync(IReadOnlyList<AccountRecord> accounts, string scope, Community? community)
    {
        if (IsBusy || accounts.Count == 0)
            return;

        _running = true;
        _validationNotice = null;
        _runCts = new CancellationTokenSource();
        _runTotal = accounts.Count;
        _runIndex = 0;
        _runScope = scope;
        _activeAccountId = null;
        _followResults = true;
        _resultFilter = ResultFilter.All;
        _currentOutcomes.Clear();
        var run = new CheckinRun
        {
            StartedAt = DateTimeOffset.Now,
            Scope = scope,
            Community = community,
        };
        _lastRun = run;
        var token = _runCts.Token;
        SetStatus($"开始签到：{scope}");
        UpdateStatusBar();
        _animateResults = false;
        RenderPage();

        var successAccounts = 0;
        var stopped = false;
        foreach (var account in accounts)
        {
            if (token.IsCancellationRequested)
            {
                stopped = true;
                break;
            }

            _runIndex++;
            _activeAccountId = account.Id;
            _activeStage = "正在开始签到…";
            SetSession(account.Id, SessionPhase.Checking, "签到中…");
            SetStatus($"正在签到 {_runIndex}/{accounts.Count}：{AccountName(account)} · {account.Community.DisplayName()} · {_activeStage}");
            UpdateStatusBar();
            RenderPage();

            var accountRunId = run.Id + ":" + account.Id;
            AccountRunLease? accountLease;
            try
            {
                accountLease = _todayCheckins.TryAcquireAccountRun(account.Id, accountRunId);
            }
            catch
            {
                accountLease = null;
            }

            using var leaseScope = accountLease;
            if (accountLease == null)
            {
                // 同一账号已有签到任务在执行（例如并发启动或重复入口），跳过重复请求与重复写入。
                var skipped = new CheckinOutcome
                {
                    AccountId = account.Id,
                    Community = account.Community,
                    AccountName = AccountName(account),
                    Success = false,
                    Message = "该账号已有签到任务正在进行，已跳过重复执行",
                };
                run.Outcomes.Add(skipped);
                _currentOutcomes.Add(skipped);
                _activeAccountId = null;
                _activeStage = string.Empty;
                _animateResults = true;
                RenderPage();
                continue;
            }

            var committed = false;
            try
            {
                IReadOnlyList<CheckinOutcome> outcomes;
                try
                {
                    using (CheckinProgress.Begin(stage => RunOnUiThread(() => SetCheckinStage(account, stage))))
                    {
                        outcomes = await _checkinService.RunAccountAsync(account, token);
                    }
                }
                catch (Exception ex)
                {
                    outcomes = new[]
                    {
                        new CheckinOutcome
                        {
                            AccountId = account.Id,
                            Community = account.Community,
                            AccountName = AccountName(account),
                            Success = false,
                            Message = "签到异常：" + ex.Message,
                        },
                    };
                }

                if (token.IsCancellationRequested)
                {
                    stopped = true;
                    break;
                }

                try
                {
                    committed = _todayCheckins.CommitAccountRun(account, accountRunId, outcomes);
                }
                catch
                {
                    committed = false;
                }

                foreach (var outcome in outcomes)
                {
                    run.Outcomes.Add(outcome);
                    _currentOutcomes.Add(outcome);
                }

                if (outcomes.Count > 0 && outcomes.All(o => o.Success))
                    successAccounts++;

                if (outcomes.Any(o => o.Success))
                {
                    SetSession(account.Id, SessionPhase.LoggedIn, "已登录");
                }
                else if (outcomes.Any(o => o.Message.Contains("过期", StringComparison.Ordinal) ||
                                           o.Message.Contains("重新登录", StringComparison.Ordinal)))
                {
                    SetSession(account.Id, SessionPhase.Expired, "登录已过期");
                }
                else if (GetSession(account).Phase == SessionPhase.Unknown)
                {
                    SetSession(account.Id, SessionPhase.LoggedIn, "已登录");
                }
            }
            finally
            {
                if (!committed)
                    _todayCheckins.AbortAccountRun(account.Id, accountRunId);
            }

            _activeAccountId = null;
            _activeStage = string.Empty;
            _store.Save(_profile);
            _animateResults = true;
            RenderPage();
            if (_followResults)
                ScrollToEnd();
        }

        _activeAccountId = null;
        _activeStage = string.Empty;
        _running = false;
        _runCts?.Dispose();
        _runCts = null;
        run.EndedAt = DateTimeOffset.Now;
        run.Stopped = stopped;
        _store.Save(_profile);
        if (run.Outcomes.Count > 0)
        {
            _history.Add(run);
            _lastRun = run;
        }

        var failedCount = run.Outcomes.Count(o => !o.Success);
        if (stopped)
            SetStatus("已停止 · 保留已完成的结果");
        else if (run.Outcomes.Count == 0)
            SetStatus($"签到结束（{scope}）：没有产生结果 · {DateTime.Now:HH:mm:ss}");
        else if (failedCount > 0)
            SetStatus($"签到完成（{scope}）：{run.Outcomes.Count} 项结果 · {failedCount} 个失败项需处理 · {DateTime.Now:HH:mm:ss}");
        else
            SetStatus($"签到完成（{scope}）：{successAccounts}/{accounts.Count} 个账号全部成功 · {DateTime.Now:HH:mm:ss}");
        UpdateStatusBar();
        _animateResults = false;
        RenderPage();
        if (_followResults)
            ScrollToEnd();

        if (!stopped && failedCount == 0 && run.Outcomes.Count > 0)
        {
            if (_completionNotice)
                _pulseView?.PlayStamp();
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
            ShowToast("签到完成 · 结果已按账号分组");
        }
        else if (failedCount > 0 && !stopped)
        {
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Error);
            ShowToast($"签到完成 · {failedCount} 个失败项可重试");
        }
    }

    private void StopCheckin()
    {
        if (!_running)
            return;
        _runCts?.Cancel();
        SetStatus("正在停止签到…");
    }

    private PulseStats ComputePulseStats()
    {
        var total = _profile.Accounts.Count;
        var success = 0;
        var already = 0;
        var failed = 0;
        var none = 0;
        foreach (var account in _profile.Accounts)
        {
            var outcomes = _currentOutcomes.Where(o => o.AccountId == account.Id).ToList();
            if (outcomes.Count > 0)
            {
                if (outcomes.Any(o => !o.Success))
                    failed++;
                else if (outcomes.All(o => o.AlreadySigned))
                    already++;
                else
                    success++;
                continue;
            }

            if (account.LastCheckinAt.HasValue && account.LastCheckinAt.Value.LocalDateTime.Date == DateTime.Today)
            {
                var summary = account.LastCheckinSummary;
                if (summary.Contains("项已签到", StringComparison.Ordinal))
                    already++;
                else if (summary.Contains("项成功", StringComparison.Ordinal))
                    success++;
                else if (summary.Contains("成功 /", StringComparison.Ordinal) && summary.Contains("失败", StringComparison.Ordinal))
                    failed++;
                else
                    none++;
            }
            else
            {
                none++;
            }
        }

        return new PulseStats(total, success, already, failed, none);
    }

    // ---------------- 结果面板 ----------------

    private LinearLayout BuildResultsPanel(Community? community)
    {
        var panel = UiKit.GlassPanel(this);
        var outcomes = _currentOutcomes
            .Where(o => community == null || o.Community == community.Value)
            .ToList();
        var hasFailures = outcomes.Any(o => !o.Success);
        var title = community.HasValue ? "本社区签到" : "本次签到";
        _liveLabel = null;

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(6), UiKit.Dp(12), UiKit.Dp(6));
        var titleView = UiKit.Text(this, title, 12.5f, Palette.Text, bold: true);
        head.AddView(titleView);
        var summary = BuildRunSummary(outcomes);
        var summaryView = UiKit.Text(this, summary, 10.5f, Palette.Text3);
        summaryView.SetPadding(UiKit.Dp(8), 0, 0, 0);
        summaryView.Ellipsize = TextUtils.TruncateAt.End;
        head.AddView(summaryView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(head);

        var tools = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tools.SetGravity(GravityFlags.CenterVertical);
        tools.SetPadding(UiKit.Dp(10), 0, UiKit.Dp(10), UiKit.Dp(6));
        tools.AddView(BuildFilterChip("全部", ResultFilter.All, outcomes));
        tools.AddView(BuildFilterChip("失败", ResultFilter.Failed, outcomes));
        tools.AddView(BuildFilterChip("已签到", ResultFilter.Already, outcomes));
        var spacer = new View(this);
        tools.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));
        if (hasFailures)
        {
            var retry = new AuroraButton(this, "重试失败项", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true);
            retry.Enabled = !IsBusy;
            retry.Click += async (_, _) => await RetryFailedAsync();
            tools.AddView(retry);
        }

        panel.AddView(tools);
        panel.AddView(UiKit.Divider(this));

        if (_running)
        {
            var active = _profile.Accounts.FirstOrDefault(a => a.Id == _activeAccountId);
            var liveText = active == null
                ? "正在准备签到…"
                : $"正在签到 {_runIndex}/{_runTotal} · {AccountName(active)} · {active.Community.DisplayName()}"
                  + (string.IsNullOrWhiteSpace(_activeStage) ? string.Empty : $" · {_activeStage}");
            var live = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            live.SetGravity(GravityFlags.CenterVertical);
            live.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(8));
            live.Background = UiKit.Gradient(Palette.AccentTint(28), Palette.AccentTint(5), 0, Palette.Alpha(Palette.Accent, 0.13f), 1);
            var spinner = new SpinnerView(this);
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(13), UiKit.Dp(13));
            spinner.SetColor(Palette.Accent);
            live.AddView(spinner);
            var liveLabel = UiKit.Text(this, liveText, 10.5f, Palette.Text2);
            liveLabel.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(10), 0);
            liveLabel.Ellipsize = TextUtils.TruncateAt.End;
            _liveLabel = liveLabel;
            live.AddView(liveLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var progress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal);
            progress.Max = Math.Max(1, _runTotal);
            var fromStep = Math.Max(0, _runIndex - 1);
            progress.Progress = fromStep;
            progress.ProgressTintList = ColorStateList.ValueOf(Palette.Accent);
            progress.ProgressBackgroundTintList = ColorStateList.ValueOf(Palette.InkAlpha(20));
            if (_motionEnabled && UiKit.MotionEnabled)
            {
                var progressAnim = global::Android.Animation.ValueAnimator.OfInt(fromStep, Math.Min(_runIndex, _runTotal));
                progressAnim.SetDuration(300);
                progressAnim.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
                progressAnim.Update += (_, e) => progress.Progress = (int)(e.Animation?.AnimatedValue ?? _runIndex);
                progressAnim.Start();
            }
            else
            {
                progress.Progress = Math.Min(_runIndex, _runTotal);
            }

            live.AddView(progress, new LinearLayout.LayoutParams(UiKit.Dp(76), UiKit.Dp(5)));
            panel.AddView(live);
            panel.AddView(UiKit.Divider(this));
        }

        var filtered = outcomes.Where(o => _resultFilter switch
        {
            ResultFilter.Failed => !o.Success,
            ResultFilter.Already => o.Success && o.AlreadySigned,
            _ => true,
        }).ToList();

        if (filtered.Count == 0)
        {
            string emptyTitle;
            string emptyHint;
            if (outcomes.Count == 0)
            {
                emptyTitle = "还没有签到结果";
                emptyHint = "点击「全部签到」，结果会实时显示在这里。";
            }
            else if (_resultFilter == ResultFilter.Failed)
            {
                emptyTitle = "没有失败项";
                emptyHint = "本次签到的账号都已成功处理。";
            }
            else
            {
                emptyTitle = "没有已签到项";
                emptyHint = "本次签到的结果均为新成功或失败。";
            }

            panel.AddView(BuildEmptyState(Resource.Drawable.ic_history, Palette.Text4, emptyTitle, emptyHint, 150));
            return panel;
        }

        var index = 0;
        foreach (var group in filtered.GroupBy(o => o.AccountId))
        {
            var first = group.First();
            var groupHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            groupHead.SetGravity(GravityFlags.CenterVertical);
            groupHead.SetPadding(UiKit.Dp(12), UiKit.Dp(4), UiKit.Dp(12), UiKit.Dp(4));
            groupHead.Background = UiKit.RoundRect(Palette.InkAlpha(7), 0);
            groupHead.AddView(new CommunityIconView(this, first.Community, 16));
            var name = UiKit.Text(this, $"{first.AccountName}", 10.5f, Palette.Text2, bold: true);
            name.SetPadding(UiKit.Dp(6), 0, 0, 0);
            groupHead.AddView(name);
            var comm = UiKit.Text(this, first.Community.DisplayName(), 9.5f, Palette.Text3);
            comm.SetPadding(UiKit.Dp(6), 0, 0, 0);
            groupHead.AddView(comm);
            var sp = new View(this);
            groupHead.AddView(sp, new LinearLayout.LayoutParams(0, 1, 1f));
            groupHead.AddView(UiKit.Text(this, $"{group.Count()} 项", 9.5f, Palette.Text3, mono: true));
            panel.AddView(groupHead);
            panel.AddView(UiKit.Divider(this, Palette.LineTint(14)));

            foreach (var outcome in group)
            {
                var row = BuildOutcomeRow(outcome, community);
                panel.AddView(row);
                if (_animateResults && _motionEnabled)
                {
                    row.Alpha = 0f;
                    row.TranslationY = UiKit.Dpf(9);
                    var delay = Math.Min(index, 8) * 38;
                    row.PostDelayed(() =>
                    {
                        row.Animate()?.Alpha(1f).TranslationY(0).SetDuration(340)
                            .SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator()).Start();
                    }, delay);
                }

                index++;
            }
        }

        return panel;
    }

    private string BuildRunSummary(List<CheckinOutcome> outcomes)
    {
        if (_lastRun == null || outcomes.Count == 0)
            return string.Empty;
        var accounts = outcomes.Select(o => o.AccountId).Distinct().Count();
        var failedAccounts = outcomes.Where(o => !o.Success).Select(o => o.AccountId).Distinct().Count();
        var settled = accounts - failedAccounts;
        var time = _lastRun.StartedAt.LocalDateTime.ToString("HH:mm");
        if (_lastRun.Stopped)
            return $"{time} · {_lastRun.Scope} · 已停止";
        return failedAccounts > 0
            ? $"{time} · {_lastRun.Scope} · {settled} 个账号落定 · {failedAccounts} 个需处理"
            : $"{time} · {_lastRun.Scope} · {accounts} 个账号落定";
    }

    private View BuildFilterChip(string label, ResultFilter filter, List<CheckinOutcome> outcomes)
    {
        var count = filter switch
        {
            ResultFilter.Failed => outcomes.Count(o => !o.Success),
            ResultFilter.Already => outcomes.Count(o => o.Success && o.AlreadySigned),
            _ => outcomes.Count,
        };
        var active = _resultFilter == filter;
        var text = active && count > 0 ? $"{label} {count}" : label;
        var chip = UiKit.Text(this, text, 10.5f, active ? Palette.Accent : Palette.Text3, bold: active);
        chip.SetPadding(UiKit.Dp(9), UiKit.Dp(4), UiKit.Dp(9), UiKit.Dp(4));
        var bg = active
            ? UiKit.RoundRect(Palette.AccentSoft, 999, Palette.Alpha(Palette.Accent, 0.25f), 1)
            : UiKit.RoundRect(Color.Transparent, 999);
        chip.Background = UiKit.Ripple(bg, Palette.InkAlpha(20), 999);
        chip.Clickable = true;
        chip.Click += (_, _) =>
        {
            _resultFilter = filter;
            _animateResults = true;
            RenderPage();
        };
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            RightMargin = UiKit.Dp(2),
        };
        chip.LayoutParameters = lp;
        return chip;
    }

    private View BuildOutcomeRow(CheckinOutcome outcome, Community? community)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(7), UiKit.Dp(12), UiKit.Dp(7));
        if (!outcome.Success)
            row.Background = UiKit.Gradient(Palette.Alpha(Palette.Danger, 19/255f), Color.Transparent, 0);
        else
            row.Background = UiKit.RoundRect(Color.Transparent, 0);
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);

        int stateIcon;
        Color stateColor;
        string stateLabel;
        if (!outcome.Success)
        {
            stateIcon = Resource.Drawable.ic_x_circle;
            stateColor = Palette.Danger;
            stateLabel = "失败";
        }
        else if (outcome.AlreadySigned)
        {
            stateIcon = Resource.Drawable.ic_calendar_check;
            stateColor = Palette.Info;
            stateLabel = "已签到";
        }
        else
        {
            stateIcon = Resource.Drawable.ic_check_circle;
            stateColor = Palette.Success;
            stateLabel = "成功";
        }

        top.AddView(UiKit.Icon(this, stateIcon, 13, stateColor));
        var state = UiKit.Text(this, stateLabel, 11f, stateColor, bold: true);
        state.SetPadding(UiKit.Dp(4), 0, UiKit.Dp(8), 0);
        top.AddView(state);

        var outcomeCommunity = community ?? outcome.Community;
        // 账号级 / 社区级结果使用社区官方图标；具体游戏级结果保留游戏官方图标。
        var isCommunityLevel = string.IsNullOrWhiteSpace(outcome.Game)
                               || outcome.Game.Contains("社区", StringComparison.Ordinal)
                               || outcome.Game.Equals(outcomeCommunity.DisplayName(), StringComparison.Ordinal)
                               || outcome.Game.Equals("米游社", StringComparison.Ordinal)
                               || outcome.Game.Equals("库街区", StringComparison.Ordinal)
                               || outcome.Game.Equals("森空岛", StringComparison.Ordinal)
                               || outcome.Game.Equals("网易大神", StringComparison.Ordinal);
        if (isCommunityLevel)
        {
            top.AddView(new CommunityIconView(this, outcomeCommunity, 16));
        }
        else
        {
            var gameKey = GameCatalog.IconKeyFor(outcome.Game, string.Empty);
            top.AddView(new GameIconView(this, gameKey, 16));
        }

        var scopeText = string.IsNullOrWhiteSpace(outcome.Game)
            ? (string.IsNullOrWhiteSpace(outcome.Step) ? outcome.Community.DisplayName() + "签到" : outcome.Step)
            : (string.IsNullOrWhiteSpace(outcome.Step) ? outcome.Game : $"{outcome.Step} · {outcome.Game}");
        if (!string.IsNullOrWhiteSpace(outcome.Role))
            scopeText += $" · {outcome.Role}";
        var scope = UiKit.Text(this, scopeText, 11.5f, Palette.Text, bold: true);
        scope.SetPadding(UiKit.Dp(6), 0, UiKit.Dp(6), 0);
        scope.Ellipsize = TextUtils.TruncateAt.End;
        top.AddView(scope, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var time = UiKit.Text(this, outcome.Time.LocalDateTime.ToString("HH:mm:ss"), 10f, Palette.Text3, mono: true);
        top.AddView(time);
        row.AddView(top);

        var message = UiKit.Text(this, outcome.Message, 11f, outcome.Success ? Palette.Text2 : Palette.Danger);
        message.SetPadding(UiKit.Dp(17 + 4 + 8), UiKit.Dp(3), 0, 0);
        message.SetLineSpacing(0, 1.35f);
        row.AddView(message);

        // 奖励明细与签到进度（结果面板与签到记录共用该行，历史记录同样展示）
        var hasRewards = !string.IsNullOrWhiteSpace(outcome.Rewards);
        var hasProgress = !string.IsNullOrWhiteSpace(outcome.Progress);
        if (hasRewards || hasProgress)
        {
            var detail = new LinearLayout(this) { Orientation = Orientation.Vertical };
            detail.SetPadding(UiKit.Dp(17 + 4 + 8), UiKit.Dp(5), 0, 0);
            if (hasRewards)
            {
                var rewardView = UiKit.Text(this, "奖励明细 · " + outcome.Rewards, 11.5f, Palette.Accent, bold: true);
                rewardView.SetLineSpacing(0, 1.35f);
                rewardView.SetPadding(UiKit.Dp(9), UiKit.Dp(5), UiKit.Dp(9), UiKit.Dp(5));
                rewardView.Background = UiKit.RoundRect(Palette.AccentSoft, 8,
                    Palette.Alpha(Palette.Accent, 0.24f), 1);
                detail.AddView(rewardView, new LinearLayout.LayoutParams(
                    ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            }

            if (hasProgress)
            {
                var progressView = UiKit.Text(this, outcome.Progress, 10.5f, Palette.Text3);
                progressView.SetPadding(0, UiKit.Dp(hasRewards ? 4 : 0), 0, 0);
                detail.AddView(progressView);
            }

            row.AddView(detail);
        }

        var divider = UiKit.Divider(this, Palette.LineTint(14));
        var wrapper = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wrapper.AddView(row);
        wrapper.AddView(divider);
        return wrapper;
    }
}
