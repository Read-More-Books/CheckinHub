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
    Unfinished,
    Completed,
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
        // 本地优先：冷启动不探测登录态。先显示今天的手动完成标记，再显示上次真实成功确认的时间与已知暂停状态。
        var today = _todayCheckins.LoadToday();
        if (today.TryGetValue(account.Id, out var record)
            && record.ManuallyCompletedAt.HasValue
            && TodayCheckinStore.LocalDateKey(record.ManuallyCompletedAt) == TodayCheckinStore.LocalDateKey())
            return new SensorStateForSession(SessionPhase.ManualCompleted, "今日已手动签到");
        if (_refreshHealth != null && _refreshHealth.TryGet(account.Id, out var health))
        {
            var limited = health.LastFailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit
                          && health.CooldownUntil.HasValue && health.CooldownUntil.Value > DateTimeOffset.Now;
            if (limited) return new SensorStateForSession(SessionPhase.PlatformLimited, "平台限制 · 自动任务已暂停");
            if (health.LastSuccessAt.HasValue)
                return new SensorStateForSession(SessionPhase.Unknown, $"上次确认在线 · {LastOnlineText(health.LastSuccessAt.Value)}");
            if (health.LastFailureKind == RefreshFailureKind.LoginExpired)
                return new SensorStateForSession(SessionPhase.Expired, "上次校验：登录已失效");
        }
        return new SensorStateForSession(SessionPhase.Unknown,
            account.Secrets.Count > 0 ? "凭据已保存 · 尚未联网确认" : "待校验");
    }

    private static string LastOnlineText(DateTimeOffset at)
    {
        var local = at.ToLocalTime();
        return local.Date == DateTime.Today ? $"今天 {local:HH:mm}" : $"{local:MM-dd HH:mm}";
    }

    private static string OnlineLabel(DateTimeOffset now) => "在线 · " + LastOnlineText(now);

    private readonly record struct SensorStateForSession(SessionPhase Phase, string Text);

    private void SetSession(string accountId, SessionPhase phase, string text)
        => _sessionState[accountId] = new SessionState(phase, text);

    // ---------------- 登录态校验 ----------------

    private bool _retryValidationAfterRun;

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

    private enum ValidationOutcome
    {
        LoggedIn,
        Expired,
        PlatformLimited,
        Failed,
        Timeout,
    }

    private string _validationDetail = string.Empty;
    // 点击「重试」后保留进行中提示条，避免刚显示「正在重新校验…」就被新一轮校验初始化清掉。
    private bool _keepValidationNoticeOnRetry;
    // 弱网/低端机下单个平台校验可能包含多步请求与 TLS 建连；从 15 秒放宽到 35 秒，并配合持续进行中提示。
    private static readonly TimeSpan PerAccountValidationTimeout = TimeSpan.FromSeconds(35);

    private sealed class ValidationProgressItem
    {
        public Community Community;
        public string Name = string.Empty;
        public bool Done;
    }

    private readonly List<ValidationProgressItem> _validationItems = new();
    private DateTimeOffset? _validationStartedAt;
    private int _validationCompleted;
    private int _validationTotal;
    private string _validationProgressNote = string.Empty;

    private void BeginValidationProgress(IReadOnlyList<AccountRecord> accounts)
    {
        _validationItems.Clear();
        foreach (var account in accounts)
        {
            _validationItems.Add(new ValidationProgressItem
            {
                Community = account.Community,
                Name = AccountName(account),
            });
        }
        _validationTotal = accounts.Count;
        _validationCompleted = 0;
        _validationStartedAt = DateTimeOffset.Now;
    }

    private void MarkValidationProgressDone(AccountRecord account)
    {
        var item = _validationItems.FirstOrDefault(i =>
            !i.Done && i.Community == account.Community && i.Name == AccountName(account));
        if (item != null)
            item.Done = true;
        _validationCompleted = _validationItems.Count(i => i.Done);
    }

    private void ResetValidationProgress()
    {
        _validationItems.Clear();
        _validationStartedAt = null;
        _validationCompleted = 0;
        _validationTotal = 0;
        _validationProgressNote = string.Empty;
    }

    /// <summary>每 1 秒刷新一次进行中状态条上的已等待秒数；只更新一行文字，绝不重建页面。</summary>
    private void ScheduleValidationProgressTick(int generation)
    {
        _root.PostDelayed(() =>
        {
            if (generation != _validationGeneration || !_validating || IsDestroyed)
                return;
            UpdateValidationProgress();
            ScheduleValidationProgressTick(generation);
        }, 1000);
    }

    private async Task<(ValidationOutcome Outcome, string Detail)> ValidateAccountForDisplayAsync(
        AccountRecord account, TimeSpan timeout, CancellationToken globalToken)
    {
        SetSession(account.Id, SessionPhase.Validating, "校验中…");
        var adapter = _registry.Get(account.Community);
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(globalToken, timeoutCts.Token);
        try
        {
            using var accountGate = await AccountOperationGate.EnterAsync(account.Id, linked.Token);
            var validateTask = adapter.ValidateAsync(account, linked.Token);
            var delayTask = Task.Delay(Timeout.Infinite, linked.Token);
            var completed = await Task.WhenAny(validateTask, delayTask);
            if (completed != validateTask)
            {
                if (globalToken.IsCancellationRequested)
                    throw new OperationCanceledException(globalToken);
                SetSession(account.Id, SessionPhase.Failed, "校验超时");
                RecordRefreshHealth(ledger => ledger.RecordValidation(account.Id, false, false, "读取登录状态超时", DateTimeOffset.Now));
                return (ValidationOutcome.Timeout, "登录态校验");
            }

            var check = await validateTask;
            if (globalToken.IsCancellationRequested)
                throw new OperationCanceledException(globalToken);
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
                SetSession(account.Id, SessionPhase.LoggedIn, OnlineLabel(DateTimeOffset.Now));
                RecordRefreshHealth(ledger => ledger.RecordValidation(account.Id, true, false, null, DateTimeOffset.Now));
                return (ValidationOutcome.LoggedIn, "登录态校验");
            }

            var kind = check.FailureKind != RefreshFailureKind.None ? check.FailureKind : RefreshHealthLedger.ClassifyMessage(check.Message);
            if (kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
            account.LastCheckinSummary = check.Message;
            RecordRefreshHealth(ledger => ledger.RecordValidation(account.Id, false, kind == RefreshFailureKind.LoginExpired, check.Message, DateTimeOffset.Now, kind));
            if (kind == RefreshFailureKind.PlatformVerificationOrRateLimit)
            {
                // 1034/10035/限流不是登录失效：保留登录凭据，只暂停自动请求并引导人工处理。
                SetSession(account.Id, SessionPhase.PlatformLimited, "平台限制 · 自动任务已暂停");
                return (ValidationOutcome.PlatformLimited, "平台风控/限流");
            }
            if (kind == RefreshFailureKind.LoginExpired)
            {
                SetSession(account.Id, SessionPhase.Expired, "登录已过期");
                return (ValidationOutcome.Expired, "登录态校验");
            }
            SetSession(account.Id, SessionPhase.Failed, "校验失败");
            return (ValidationOutcome.Failed, "登录态校验");
        }
        catch (OperationCanceledException) when (globalToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            SetSession(account.Id, SessionPhase.Failed, "校验超时");
            RecordRefreshHealth(ledger => ledger.RecordValidation(account.Id, false, false, "读取登录状态超时", DateTimeOffset.Now));
            return (ValidationOutcome.Timeout, "登录态校验");
        }
        catch (Exception ex)
        {
            var kind = RefreshHealthLedger.ClassifyMessage(ex.Message);
            if (kind == RefreshFailureKind.None) kind = RefreshFailureKind.Other;
            account.LastCheckinSummary = ex.Message;
            RecordRefreshHealth(ledger => ledger.RecordValidation(account.Id, false, kind == RefreshFailureKind.LoginExpired, ex.Message, DateTimeOffset.Now, kind));
            if (kind == RefreshFailureKind.PlatformVerificationOrRateLimit)
            {
                SetSession(account.Id, SessionPhase.PlatformLimited, "平台限制 · 自动任务已暂停");
                return (ValidationOutcome.PlatformLimited, "平台风控/限流");
            }
            SetSession(account.Id, kind == RefreshFailureKind.LoginExpired ? SessionPhase.Expired : SessionPhase.Failed,
                kind == RefreshFailureKind.LoginExpired ? "登录已过期" : "校验失败");
            return (ValidationOutcome.Failed, ex.Message);
        }
    }

    private void RestoreOneSession(Dictionary<string, SessionState?> previousStates, string accountId)
    {
        if (previousStates.TryGetValue(accountId, out var state))
        {
            if (state == null)
                _sessionState.Remove(accountId);
            else
                _sessionState[accountId] = state;
        }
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
        if (_keepValidationNoticeOnRetry)
        {
            _keepValidationNoticeOnRetry = false;
            _validationNotice = "slow";
            if (string.IsNullOrWhiteSpace(_validationProgressNote))
                _validationProgressNote = "正在重新校验登录状态，请稍候…";
            _validationDetail = _validationProgressNote;
        }
        else
        {
            _validationNotice = null;
            _validationDetail = string.Empty;
            _validationProgressNote = string.Empty;
        }
        _singleValidationAccountId = null;
        _validationRetry = false;
        var generation = ++_validationGeneration;
        var list = accounts.ToList();
        var previousStates = list.ToDictionary(
            a => a.Id,
            a => _sessionState.TryGetValue(a.Id, out var state) ? state : null);

        var cts = new CancellationTokenSource();
        _validationCts = cts;
        BeginValidationProgress(list);
        SetStatus($"正在并行校验 {list.Count} 个账号的登录态…");
        RenderPage();
        SyncAuroraState();
        ScheduleValidationProgressTick(generation);

        if (!IsNetworkAvailable())
        {
            RestoreSessions(previousStates);
            _validating = false;
            _validationCts = null;
            _validationGeneration++;
            cts.Dispose();
            ResetValidationProgress();
            _validationNotice = "offline";
            _validationDetail = string.Empty;
            SetStatus("当前离线，已显示本地数据");
            UpdateStatusBar();
            RenderPage();
            SyncAuroraState();
            return;
        }

        var tasks = list
            .Select(account => new
            {
                Account = account,
                Task = ValidateAccountForDisplayAsync(account, PerAccountValidationTimeout, cts.Token),
            })
            .ToList();
        var timedOut = new List<string>();
        var failed = new List<string>();
        var completed = 0;
        var retryRequested = false;
        try
        {
            while (tasks.Count > 0)
            {
                var done = await Task.WhenAny(tasks.Select(item => item.Task));
                var entry = tasks.First(item => item.Task == done);
                tasks.Remove(entry);
                var result = await done;
                var account = entry.Account;
                completed++;
                if (result.Outcome == ValidationOutcome.Timeout)
                {
                    RestoreOneSession(previousStates, account.Id);
                    timedOut.Add($"{account.Community.DisplayName()}（{AccountName(account)}）");
                }
                else if (result.Outcome == ValidationOutcome.Failed)
                {
                    failed.Add($"{account.Community.DisplayName()}（{AccountName(account)}）");
                }

                MarkValidationProgressDone(account);
                if (generation != _validationGeneration || IsDestroyed)
                    return;
                _store.Save(_profile);
                if (completed < list.Count)
                {
                    // 校验过程中只更新状态文字与进度条，不重建整页列表（低端机避免多次重排卡死）。
                    SetStatus($"已校验 {completed}/{list.Count}：{account.Community.DisplayName()} {AccountName(account)} {OutcomeText(result.Outcome)}");
                    UpdateStatusBar();
                }
            }
        }
        catch (OperationCanceledException)
        {
            if (_validationRetry)
                retryRequested = true;
        }

        if (generation != _validationGeneration || IsDestroyed)
            return;

        _validating = false;
        _validationCts = null;
        cts.Dispose();
        ResetValidationProgress();
        SyncAuroraState();

        if (retryRequested)
        {
            RestoreSessions(previousStates);
            _validationRetry = false;
            _keepValidationNoticeOnRetry = true;
            _validationNotice = "slow";
            _validationProgressNote = "正在重新校验登录状态，请稍候…";
            _validationDetail = _validationProgressNote;
            _ = ValidateAllAsync(silent);
            return;
        }

        if (timedOut.Count > 0)
        {
            _validationNotice = "timeout";
            _validationDetail = $"登录态校验超时：{string.Join("、", timedOut)}（单账号 {PerAccountValidationTimeout.TotalSeconds:0} 秒未返回）"
                                + "；其余平台已更新，超时平台暂显示上次缓存状态";
            if (failed.Count > 0)
                _validationDetail += $"；另有校验失败：{string.Join("、", failed)}";
            SetStatus(_validationDetail);
            UpdateStatusBar();
            RenderPage();
            return;
        }

        _validationNotice = null;
        _validationDetail = string.Empty;
        _lastValidationAt = DateTimeOffset.Now;
        _store.Save(_profile);
        var valid = list.Count(a =>
            _sessionState.TryGetValue(a.Id, out var s) && s.Phase == SessionPhase.LoggedIn);
        SetStatus($"登录态校验完成：{valid}/{list.Count} 个账号在线"
                  + (failed.Count > 0 ? $" · 失败 {failed.Count} 个" : string.Empty)
                  + $" · {DateTime.Now:HH:mm}");
        UpdateStatusBar();
        RenderPage();
    }

    private static string OutcomeText(ValidationOutcome outcome) => outcome switch
    {
        ValidationOutcome.LoggedIn => "在线",
        ValidationOutcome.Expired => "登录已过期",
        ValidationOutcome.PlatformLimited => "平台风控/限流，已暂停",
        ValidationOutcome.Timeout => "超时",
        _ => "校验失败",
    };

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
            cts.CancelAfter(TimeSpan.FromSeconds(35));
            using var accountGate = await AccountOperationGate.EnterAsync(account.Id, cts.Token);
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

                SetSession(account.Id, SessionPhase.LoggedIn, OnlineLabel(DateTimeOffset.Now));
            }
            else
            {
                var kind = check.FailureKind != RefreshFailureKind.None ? check.FailureKind : RefreshHealthLedger.ClassifyMessage(check.Message);
                SetSession(account.Id, kind == RefreshFailureKind.PlatformVerificationOrRateLimit
                    ? SessionPhase.PlatformLimited
                    : kind == RefreshFailureKind.LoginExpired ? SessionPhase.Expired : SessionPhase.Failed,
                    kind == RefreshFailureKind.PlatformVerificationOrRateLimit ? "平台限制 · 自动任务已暂停"
                    : kind == RefreshFailureKind.LoginExpired ? "登录已过期" : "校验失败");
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
        if (_keepValidationNoticeOnRetry)
        {
            _keepValidationNoticeOnRetry = false;
            _validationNotice = "slow";
            if (string.IsNullOrWhiteSpace(_validationProgressNote))
                _validationProgressNote = "正在重新校验登录状态，请稍候…";
            _validationDetail = _validationProgressNote;
        }
        else
        {
            _validationNotice = null;
            _validationDetail = string.Empty;
            _validationProgressNote = string.Empty;
        }
        _singleValidationAccountId = account.Id;
        _validationRetry = false;
        var generation = ++_validationGeneration;
        var previousStates = _profile.Accounts.ToDictionary(
            a => a.Id,
            a => _sessionState.TryGetValue(a.Id, out var state) ? state : null);

        var cts = new CancellationTokenSource();
        _validationCts = cts;
        BeginValidationProgress(new[] { account });
        SetStatus($"正在校验登录态：{AccountName(account)}");
        UpdateStatusBar();
        RenderPage();
        SyncAuroraState();
        ScheduleValidationProgressTick(generation);

        if (!IsNetworkAvailable())
        {
            RestoreSessions(previousStates);
            _validating = false;
            _validationCts = null;
            _validationGeneration++;
            cts.Dispose();
            ResetValidationProgress();
            _validationNotice = "offline";
            _validationDetail = string.Empty;
            SetStatus("当前离线，已显示本地数据");
            UpdateStatusBar();
            RenderPage();
            SyncAuroraState();
            return;
        }

        var outcome = ValidationOutcome.Timeout;
        var retryRequested = false;
        try
        {
            var result = await ValidateAccountForDisplayAsync(account, PerAccountValidationTimeout, cts.Token);
            outcome = result.Outcome;
        }
        catch (OperationCanceledException)
        {
            retryRequested = _validationRetry;
        }

        if (generation != _validationGeneration || IsDestroyed)
            return;

        _validating = false;
        _validationCts = null;
        var canceledByRetry = cts.IsCancellationRequested;
        cts.Dispose();
        ResetValidationProgress();
        SyncAuroraState();

        if (retryRequested || (canceledByRetry && _validationRetry))
        {
            RestoreSessions(previousStates);
            _validationRetry = false;
            _keepValidationNoticeOnRetry = true;
            _validationNotice = "slow";
            _validationProgressNote = "正在重新校验登录状态，请稍候…";
            _validationDetail = _validationProgressNote;
            _ = ValidateSelectedAccountAsync(account);
            return;
        }

        if (outcome == ValidationOutcome.Timeout)
        {
            RestoreSessions(previousStates);
            _validationNotice = "timeout";
            _validationDetail = $"{account.Community.DisplayName()}（{AccountName(account)}）登录态校验超时（{PerAccountValidationTimeout.TotalSeconds:0} 秒未返回）；当前显示上次缓存状态";
            SetStatus(_validationDetail);
            UpdateStatusBar();
            RenderPage();
            return;
        }

        _validationNotice = null;
        _validationDetail = string.Empty;
        _lastValidationAt = DateTimeOffset.Now;
        _store.Save(_profile);
        SetStatus($"登录态校验完成：{AccountName(account)} · {DateTime.Now:HH:mm}");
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
        var failed = _currentOutcomes
            .Where(o => !o.Success && (_pageCommunity == null || o.Community == _pageCommunity))
            .ToList();
        var blockedIds = failed
            .Where(o => o.FailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit || o.RequiresVerification || o.UpstreamVerificationBlocked)
            .Select(o => o.AccountId)
            .Distinct()
            .ToList();
        var failedIds = failed
            .Select(o => o.AccountId)
            .Distinct()
            .Where(id => !blockedIds.Contains(id))
            .Where(id => !_refreshHealth.IsCoolingDown(id, DateTimeOffset.Now))
            .ToHashSet();
        var accounts = _profile.Accounts.Where(a => failedIds.Contains(a.Id)).ToList();
        if (accounts.Count == 0)
        {
            ShowToast(blockedIds.Count > 0
                ? "平台验证/限流或登录冷却中的账号不重试。请先主动到官方 App 处理，完成后手动重试一次"
                : "没有需要重试的普通失败项");
            return;
        }

        await RunCheckinAsync(accounts, "重试普通失败项", _pageCommunity);
    }

    /// <summary>已确认完成的账号不直接发第二次写请求。默认动作是跳过；只有用户在明确风险提示后选择仍要重签才可继续。</summary>
    private void PromptCompletedResign(IReadOnlyList<AccountRecord> requested, IReadOnlyList<AccountRecord> completed, string scope, Community? community)
    {
        var remaining = requested.Where(a => !completed.Any(c => c.Id == a.Id)).ToList();
        var names = string.Join("、", completed.Select(AccountName));
        var message = $"{names} 已由服务端确认完成今天的任务。重复签到不会增加今日奖励，反而可能增加平台频率限制/安全验证风险。\n\n默认跳过已完成账号和重复写请求。";
        new global::Android.App.AlertDialog.Builder(this)
            .SetTitle("今天已完成，仍要重新签到？")
            .SetMessage(message)
            .SetNegativeButton(remaining.Count > 0 ? $"跳过已完成，只签其余 {remaining.Count} 个" : "跳过，不重新签到", (_, _) =>
            {
                if (remaining.Count > 0)
                {
                    _ = RunCheckinAsync(remaining, remaining.Count == requested.Count ? scope : "仅未完成账号", community);
                }
                else
                {
                    SetStatus("已跳过：今天已确认完成，无需重复签到");
                    UpdateStatusBar();
                    ShowToast("今日已完成，已跳过重复签到");
                }
            })
            .SetPositiveButton("仍要重新签到已完成项", (_, _) =>
            {
                // 用户已看到明确提示后仍主动选择；这是一次新的显式操作，仍受运行租约保护。
                _ = RunCheckinAsync(completed, "重新签到（已确认）", community, allowCompletedResign: true);
            })
            .SetOnCancelListener(new DialogCancelListener(() =>
            {
                SetStatus("已跳过：今天已确认完成，无需重复签到");
                UpdateStatusBar();
            }))
            .Show();
    }

    private sealed class DialogCancelListener : Java.Lang.Object, global::Android.Content.IDialogInterfaceOnCancelListener
    {
        private readonly Action _cancel;
        public DialogCancelListener(Action cancel) => _cancel = cancel;
        public void OnCancel(global::Android.Content.IDialogInterface? dialog) => _cancel();
    }

    private void PromptCooldownManualRetry(AccountRecord account)
    {
        _refreshHealth.TryGet(account.Id, out var health);
        var kind = health?.LastFailureKind ?? RefreshFailureKind.PlatformVerificationOrRateLimit;
        var isLogin = kind == RefreshFailureKind.LoginExpired;
        if (!isLogin)
        {
            // 风控/频率限制统一走跨页面醒目警示同款的人工验证指导，避免在普通小弹窗里被忽略。
            ShowRiskVerificationGuide(account);
            return;
        }
        var title = isLogin ? "登录已失效，自动任务已暂停" : "平台要求验证 / 频率限制，自动任务已暂停";
        var message = isLogin
            ? "该账号处于登录失效冷却，后台与启动自动任务会直接跳过。请重新登录并主动到官方 App 核对账号状态；恢复后只手动重试一次。"
            : "该账号仍处于平台安全验证或频率限制冷却，应用不会自动弹验证，也不会周期性重试。请主动到米游社官方 App 完成验证并手动处理；确认完成后，只点一次下方手动重试。再次被拦截会继续暂停。";
        var positive = isLogin ? "已重新登录，重试一次" : "已到官方 App 处理，重试一次";
        new global::Android.App.AlertDialog.Builder(this)
            .SetTitle(title)
            .SetMessage(message)
            .SetNegativeButton("先不重试", (_, _) =>
            {
                SetStatus("保留冷却，未发送任何重试请求");
                UpdateStatusBar();
            })
            .SetPositiveButton(positive, (_, _) =>
            {
                _ = RunCheckinAsync(new[] { account }, "人工确认后重试一次", null, allowCoolingRetry: true);
            })
            .Show();
    }

    private async Task RunCheckinAsync(IReadOnlyList<AccountRecord> accounts, string scope, Community? community,
        bool allowCompletedResign = false, bool allowCoolingRetry = false)
    {
        if (IsBusy || accounts.Count == 0)
            return;

        // 双重保险：即使有新入口忘记过滤，自动启动也不得碰今日已完成或尚在验证/登录冷却的账号。
        if (scope == "启动自动签到")
        {
            var snap = _todayCheckins.LoadToday();
            accounts = accounts
                .Where(a => !IsAccountCompletedToday(a, snap))
                .Where(a => !_refreshHealth.IsCoolingDown(a.Id, DateTimeOffset.Now))
                .ToList();
            if (accounts.Count == 0)
            {
                SetStatus("自动签到已跳过：账号今日已完成或仍处于验证/登录冷却");
                UpdateStatusBar();
                RenderPage();
                return;
            }
        }

        if (!allowCompletedResign)
        {
            var completed = accounts.Where(a => IsAccountCompletedToday(a)).ToList();
            if (completed.Count > 0)
            {
                PromptCompletedResign(accounts, completed, scope, community);
                return;
            }
        }

        if (!allowCoolingRetry)
        {
            var cooling = accounts.Where(a => _refreshHealth.IsCoolingDown(a.Id, DateTimeOffset.Now)).ToList();
            if (cooling.Count > 0)
            {
                if (accounts.Count == 1)
                {
                    PromptCooldownManualRetry(cooling[0]);
                    return;
                }
                accounts = accounts.Where(a => !cooling.Any(c => c.Id == a.Id)).ToList();
                ShowToast($"已跳过 {cooling.Count} 个验证/登录冷却账号；不会向它们发送请求");
                if (accounts.Count == 0)
                {
                    SetStatus("已跳过：账号仍在平台验证或登录失效冷却，请主动到官方 App 处理后手动重试一次");
                    UpdateStatusBar();
                    RenderPage();
                    return;
                }
            }
        }

        _running = true;
        _stopping = false;
        _pulseView?.ResetStamp();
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
                var recordedAt = DateTimeOffset.Now;
                RecordRefreshHealth(ledger => ledger.RecordCheckin(account.Id, outcomes, recordedAt));

                if (outcomes.Count > 0 && outcomes.All(o => o.Success))
                    successAccounts++;

                var outcomeRisk = outcomes.Any(o => o.FailureKind == RefreshFailureKind.PlatformVerificationOrRateLimit
                                                     || (o.FailureKind == RefreshFailureKind.None && (o.RequiresVerification || o.UpstreamVerificationBlocked))
                                                     || (o.FailureKind == RefreshFailureKind.None && RefreshHealthLedger.ClassifyMessage(o.Message) == RefreshFailureKind.PlatformVerificationOrRateLimit));
                var outcomeLogin = outcomes.Any(o => o.FailureKind == RefreshFailureKind.LoginExpired
                                                     || (o.FailureKind == RefreshFailureKind.None && RefreshHealthLedger.ClassifyMessage(o.Message) == RefreshFailureKind.LoginExpired));
                if (outcomeRisk)
                {
                    // 平台拦截了自动请求，不代表凭据失效；不要显示“已过期”引导重复登录。
                    SetSession(account.Id, SessionPhase.PlatformLimited, "平台限制 · 自动任务已暂停");
                }
                else if (outcomeLogin)
                {
                    SetSession(account.Id, SessionPhase.Expired, "登录已过期");
                }
                else if (outcomes.Any(o => o.Success))
                {
                    SetSession(account.Id, SessionPhase.LoggedIn, OnlineLabel(recordedAt));
                }
                else if (GetSession(account).Phase == SessionPhase.Unknown)
                {
                    SetSession(account.Id, SessionPhase.LoggedIn, OnlineLabel(DateTimeOffset.Now));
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
        _stopping = false;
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
            SetStatus($"已停止 · 保留已完成 {run.Outcomes.Count} 个结果");
        else if (run.Outcomes.Count == 0)
            SetStatus($"签到结束（{scope}）：没有产生结果 · {DateTime.Now:HH:mm}");
        else if (failedCount > 0)
            SetStatus($"签到完成（{scope}）：{run.Outcomes.Count} 项结果 · {failedCount} 个未完成项需处理 · {DateTime.Now:HH:mm}");
        else
            SetStatus($"签到完成（{scope}）：{successAccounts}/{accounts.Count} 个账号全部成功 · {DateTime.Now:HH:mm}");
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
            // CK04：失败不放庆祝印章、不弹错误 Toast；普通失败行与「重试普通失败项」按钮承接，验证/限流只显示人工指引。
            UiKit.Haptic(_pageHost, UiKit.HapticKind.Error);
        }

        // 签到结束不自动重拉资源，更不连锁刷新战绩。资源与战绩各有独立缓存和手动刷新，
        // 同一账号的重复写入也不会因收尾刷新被放大。

        if (_retryValidationAfterRun)
        {
            _retryValidationAfterRun = false;
            _keepValidationNoticeOnRetry = true;
            _validationNotice = "slow";
            _validationProgressNote = "正在重新校验登录状态，请稍候…";
            _validationDetail = _validationProgressNote;
            UpdateStatusBar();
            _ = ValidateAllAsync();
        }
    }

    private void StopCheckin()
    {
        if (!_running || _stopping)
            return;
        // CK05：停止中按钮原位换文案 + 呼吸/顶线立即停；不播印章，保留已完成结果。
        _stopping = true;
        _runCts?.Cancel();
        SetStatus("正在停止签到…");
        UpdateStatusBar();
        UpdateDock();
        RenderPage();
    }

    private PulseStats ComputePulseStats()
    {
        var total = _profile.Accounts.Count;
        var success = 0;
        var already = 0;
        var failed = 0;
        var none = 0;
        // 当天完成台账按账号原子提交。升级后旧历史可能缺失或仍停在先前的失败运行；
        // 账号摘要也可能被登录校验错误覆盖。首页先读这份最接近真实签到结果的本地事实，
        // 没有台账证据的旧安装才回退到当天结构化历史与旧摘要。
        var todayLedger = _todayCheckins.LoadToday();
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

            TodayAccountRecord? stored = todayLedger.TryGetValue(account.Id, out var record) ? record : null;
            var ledger = TodayCheckinStore.GetTodayStatus(account, stored);
            if (ledger.HasEvidence)
            {
                if (ledger.IsComplete)
                {
                    if (ledger.AllAlreadySigned)
                        already++;
                    else
                        success++;
                }
                else if (ledger.HasFailure || ledger.HasProgress)
                {
                    // 未确认、失败或只完成了一部分都还没有落定，不能因为先前曾成功过就显示完成。
                    failed++;
                }
                else
                {
                    none++;
                }
                continue;
            }

            var history = GetLatestTodayHistoryAccountState(account.Id);
            if (history.HasValue)
            {
                if (!history.Value.Success)
                    failed++;
                else if (history.Value.AllAlreadySigned)
                    already++;
                else
                    success++;
                continue;
            }

            if (account.LastCheckinAt.HasValue && account.LastCheckinAt.Value.LocalDateTime.Date == DateTime.Today)
            {
                var persisted = CheckinDayStatus.ClassifyPersistedSummary(account.LastCheckinSummary);
                if (persisted == PersistedCheckinState.AlreadySigned)
                    already++;
                else if (persisted == PersistedCheckinState.Success)
                    success++;
                else if (persisted == PersistedCheckinState.Failed)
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

    private LinearLayout BuildResultsPanel(Community? community = null, string? collapseKey = null)
    {
        var panel = UiKit.GlassPanel(this);
        var key = collapseKey ?? (community.HasValue ? ScopePrefix(community) + "results" : "results");
        var outcomes = _currentOutcomes
            .Where(o => community == null || o.Community == community.Value)
            .ToList();
        var hasFailures = outcomes.Any(o => !o.Success);
        var hasRetryableFailures = outcomes.Any(o => !o.Success && !o.RequiresVerification && !o.UpstreamVerificationBlocked
            && !_refreshHealth.IsCoolingDown(o.AccountId, DateTimeOffset.Now));
        var title = community.HasValue ? "本社区签到" : "本次签到";
        _liveLabel = null;

        var summary = BuildRunSummary(outcomes);
        var head = BuildSectionHeader(title, Resource.Drawable.ic_checkin, Palette.Success,
            string.IsNullOrWhiteSpace(summary) ? null : summary);
        panel.AddView(head);
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.AddView(body);
        RegisterSection(key, panel, head, body, quickNav: community == null);

        var tools = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        tools.SetGravity(GravityFlags.CenterVertical);
        tools.SetPadding(UiKit.Dp(10), 0, UiKit.Dp(10), UiKit.Dp(6));
        tools.AddView(BuildFilterChip("全部", ResultFilter.All, outcomes));
        tools.AddView(BuildFilterChip("未完成", ResultFilter.Unfinished, outcomes));
        tools.AddView(BuildFilterChip("已完成", ResultFilter.Completed, outcomes));
        var spacer = new View(this);
        tools.AddView(spacer, new LinearLayout.LayoutParams(0, 1, 1f));
        if (hasRetryableFailures)
        {
            // 只重试普通失败；验证/限流、登录冷却及被上游熔断未提交的行没有重试按钮，只显示官方 App 人工指引。
            var retry = new AuroraButton(this, "重试普通失败项", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true);
            retry.SetMinimumWidth(UiKit.Dp(118));
            retry.Enabled = !IsBusy;
            retry.Click += async (_, _) =>
            {
                retry.SetLoading(true, "重试中…");
                await RetryFailedAsync();
                if (retry.IsAttachedToWindow)
                    retry.SetLoading(false);
            };
            tools.AddView(retry);
            // CK04：按钮出现时做一次 300ms alpha 轻提示（低端 100ms；关闭瞬时），不抖动、不闪红。
            if (!_running && _animateResults)
                AnimatorUtil.FadeIn(retry, 300, 0f, 100);
        }

        body.AddView(tools);
        body.AddView(UiKit.Divider(this));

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
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14));
            spinner.SetColor(Palette.Accent);
            live.AddView(spinner);
            var liveLabel = UiKit.Text(this, liveText, 10.5f, Palette.Text2);
            liveLabel.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(10), 0);
            liveLabel.Ellipsize = TextUtils.TruncateAt.End;
            _liveLabel = liveLabel;
            live.AddView(liveLabel, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            // v3.6.03：签到进行中使用独立的「珠串/露珠」步骤指示，与资源、战绩等数据条的语义和外观分开。
            var progress = new RunProgressView(this);
            progress.Max = Math.Max(1, _runTotal);
            var fromStep = Math.Max(0, _runIndex - 1);
            progress.Progress = fromStep;
            if (_motionEnabled && UiKit.MotionEnabled && !UiKit.LowEndDevice && _animateProgressBarsOnce)
            {
                var progressAnim = global::Android.Animation.ValueAnimator.OfInt(fromStep, Math.Min(_runIndex, _runTotal));
                progressAnim.SetDuration(300);
                progressAnim.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
                progressAnim.Update += (_, e) => progress.Progress = (int)(e.Animation?.AnimatedValue ?? _runIndex);
                progressAnim.AnimationEnd += (_, _) => AnimatorUtil.CancelAndDispose(progressAnim);
                AnimatorUtil.Start(progressAnim);
            }
            else
            {
                progress.Progress = Math.Min(_runIndex, _runTotal);
            }

            live.AddView(progress, new LinearLayout.LayoutParams(UiKit.Dp(82), UiKit.Dp(8)));
            body.AddView(live);
            body.AddView(UiKit.Divider(this));
        }

        var filtered = outcomes.Where(o => _resultFilter switch
        {
            ResultFilter.Unfinished => !o.Success,
            ResultFilter.Completed => o.Success,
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
            else if (_resultFilter == ResultFilter.Unfinished)
            {
                emptyTitle = "没有未完成项";
                emptyHint = "本次产生的签到结果均已完成。";
            }
            else
            {
                emptyTitle = "没有已完成项";
                emptyHint = "请先处理「未完成」里的项目。";
            }

            body.AddView(BuildEmptyState(Resource.Drawable.ic_history, Palette.Text4, emptyTitle, emptyHint, 150));
            return panel;
        }

        // CK02：只允许最新 1–2 条做行入场；滚动中/不在底部时跳过入场与自动跟随。
        var totalRows = filtered.Count;
        var rowIndex = 0;
        foreach (var group in filtered.GroupBy(o => o.AccountId))
        {
            var groupRows = group.ToList();
            var first = groupRows[0];
            var groupTotals = CheckinResultPresentation.Count(groupRows);
            var groupHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            groupHead.SetGravity(GravityFlags.CenterVertical);
            groupHead.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(9));
            groupHead.Background = UiKit.RoundRect(Palette.InkAlpha(7), 10);
            // 账号头像与三行身份/结果状态一样贯穿整个分组头，不在右侧挤一段可能被截断的小字。
            groupHead.AddView(new CommunityIconView(this, first.Community, 42),
                new LinearLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)));
            var groupInfo = new LinearLayout(this) { Orientation = Orientation.Vertical };
            groupInfo.SetPadding(UiKit.Dp(10), 0, 0, 0);
            var name = UiKit.Text(this, first.AccountName, 13f, Palette.Text, bold: true);
            name.SetLineSpacing(0f, 1.2f);
            groupInfo.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var metaLine = UiKit.Text(this, $"{first.Community.DisplayName()} · {groupRows.Count} 项结果", 10.5f, Palette.Text3);
            metaLine.SetPadding(0, UiKit.Dp(3), 0, 0);
            groupInfo.AddView(metaLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            var statusColor = groupTotals.Unfinished == 0
                ? Palette.Success
                : groupTotals.VerificationRequired > 0 ? Palette.Warning : Palette.Danger;
            var groupStatus = UiKit.Text(this, CheckinResultPresentation.AccountStatus(groupRows), 11f, statusColor, bold: true);
            groupStatus.SetLineSpacing(0f, 1.25f);
            groupStatus.SetPadding(0, UiKit.Dp(4), 0, 0);
            groupInfo.AddView(groupStatus, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            groupHead.AddView(groupInfo, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            body.AddView(groupHead);
            body.AddView(UiKit.Divider(this, Palette.LineTint(14)));

            foreach (var outcome in groupRows)
            {
                var row = BuildOutcomeRow(outcome, community);
                body.AddView(row);
                var isLatest = rowIndex >= totalRows - 2;
                var allowEntrance = _animateResults && _motionEnabled && UiKit.MotionEnabled
                                    && isLatest && (!_running || _followResults);
                if (allowEntrance)
                {
                    var delay = Math.Max(0, rowIndex - (totalRows - 2)) * 32;
                    AnimatorUtil.FadeIn(row, 160, 6f, 100, delay);
                }

                rowIndex++;
            }
        }

        return panel;
    }

    private string BuildRunSummary(List<CheckinOutcome> outcomes)
    {
        if (_lastRun == null || outcomes.Count == 0)
            return string.Empty;
        return CheckinResultPresentation.Headline(outcomes, _lastRun.StartedAt.LocalDateTime, _lastRun.Scope, _lastRun.Stopped);
    }

    private View BuildFilterChip(string label, ResultFilter filter, List<CheckinOutcome> outcomes)
    {
        var count = filter switch
        {
            ResultFilter.Unfinished => outcomes.Count(o => !o.Success),
            ResultFilter.Completed => outcomes.Count(o => o.Success),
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
        if (active)
            AnimatorUtil.FadeDrawableIn(chip.Background, 140, 100);
        chip.Clickable = true;
        chip.Click += (_, _) =>
        {
            if (_resultFilter == filter)
                return;
            UiKit.Haptic(chip);
            _resultFilter = filter;
            _animateResults = false;
            _filterTransition = true;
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
        // 大图标占据整个结果块左侧，右侧的状态、步骤/游戏、角色、说明、奖励与进度自然分层；
        // 奖励胶囊不再决定颜色语义：只有真正的成功状态才能显示「已完成」。
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(10));
        var riskBlocked = outcome.RequiresVerification || outcome.UpstreamVerificationBlocked;
        var failureKind = outcome.Success ? RefreshFailureKind.None : RefreshHealthLedger.ClassifyMessage(outcome.Message);
        if (riskBlocked)
            row.Background = UiKit.Gradient(Palette.Alpha(Palette.Warning, 26/255f), Color.Transparent, 0);
        else if (!outcome.Success)
            row.Background = UiKit.Gradient(Palette.Alpha(Palette.Danger, 19/255f), Color.Transparent, 0);
        else
            row.Background = UiKit.RoundRect(Color.Transparent, 0);

        int stateIcon;
        Color stateColor;
        string stateLabel;
        if (outcome.RequiresVerification)
        {
            stateIcon = Resource.Drawable.ic_alert_triangle;
            stateColor = Palette.Warning;
            stateLabel = "未完成 · 待安全验证";
        }
        else if (outcome.UpstreamVerificationBlocked)
        {
            stateIcon = Resource.Drawable.ic_alert_triangle;
            stateColor = Palette.Warning;
            stateLabel = "未提交 · 验证保护";
        }
        else if (!outcome.Success)
        {
            stateIcon = Resource.Drawable.ic_x_circle;
            stateColor = Palette.Danger;
            stateLabel = failureKind == RefreshFailureKind.Network ? "未完成 · 网络失败"
                : failureKind == RefreshFailureKind.PlatformVerificationOrRateLimit ? "未完成 · 平台验证 / 限流"
                : "未完成";
        }
        else if (outcome.AlreadySigned)
        {
            stateIcon = Resource.Drawable.ic_calendar_check;
            stateColor = Palette.Info;
            stateLabel = "已完成 · 已签到";
        }
        else
        {
            stateIcon = Resource.Drawable.ic_check_circle;
            stateColor = Palette.Success;
            stateLabel = "已完成 · 本次成功";
        }

        var layout = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        layout.SetGravity(GravityFlags.Top);
        var outcomeCommunity = community ?? outcome.Community;
        var isCommunityLevel = string.IsNullOrWhiteSpace(outcome.Game)
                               || outcome.Game.Contains("社区", StringComparison.Ordinal)
                               || outcome.Game.Equals(outcomeCommunity.DisplayName(), StringComparison.Ordinal)
                               || outcome.Game.Equals("米游社", StringComparison.Ordinal)
                               || outcome.Game.Equals("库街区", StringComparison.Ordinal)
                               || outcome.Game.Equals("森空岛", StringComparison.Ordinal)
                               || outcome.Game.Equals("网易大神", StringComparison.Ordinal);
        View iconView = isCommunityLevel
            ? new CommunityIconView(this, outcomeCommunity, 52)
            : new GameIconView(this, GameCatalog.IconKeyFor(outcome.Game, string.Empty), 52);
        layout.AddView(iconView, new LinearLayout.LayoutParams(UiKit.Dp(52), UiKit.Dp(52)) { TopMargin = UiKit.Dp(2) });

        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var stateRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        stateRow.SetGravity(GravityFlags.CenterVertical);
        stateRow.AddView(UiKit.Icon(this, stateIcon, 15, stateColor));
        var state = UiKit.Text(this, stateLabel, 11.5f, stateColor, bold: true);
        state.SetLineSpacing(0f, 1.2f);
        state.SetPadding(UiKit.Dp(4), 0, UiKit.Dp(8), 0);
        stateRow.AddView(state, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        var stateSpacer = new View(this);
        stateRow.AddView(stateSpacer, new LinearLayout.LayoutParams(0, 1, 1f));
        stateRow.AddView(UiKit.Text(this, UserTime.Format(outcome.Time, DateTimeOffset.Now), 10f, Palette.Text3, mono: true));
        content.AddView(stateRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var scopeText = string.IsNullOrWhiteSpace(outcome.Game)
            ? (string.IsNullOrWhiteSpace(outcome.Step) ? outcome.Community.DisplayName() + "签到" : outcome.Step)
            : (string.IsNullOrWhiteSpace(outcome.Step) ? outcome.Game : $"{outcome.Step} · {outcome.Game}");
        var scope = UiKit.Text(this, scopeText, 13.5f, Palette.Text, bold: true);
        scope.SetLineSpacing(0f, 1.25f);
        scope.SetPadding(0, UiKit.Dp(5), 0, 0);
        content.AddView(scope, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (!string.IsNullOrWhiteSpace(outcome.Role))
        {
            var roleView = UiKit.Text(this, outcome.Role, 11.5f, Palette.Text2, mono: true);
            roleView.SetLineSpacing(0f, 1.25f);
            roleView.SetPadding(0, UiKit.Dp(3), 0, 0);
            content.AddView(roleView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        var message = UiKit.Text(this, outcome.Message, 12f, outcome.Success ? Palette.Text2 : riskBlocked ? Palette.Warning : Palette.Danger);
        message.SetPadding(0, UiKit.Dp(4), 0, 0);
        message.SetLineSpacing(0, 1.38f);
        if (!outcome.Success) message.SetTypeface(message.Typeface, global::Android.Graphics.TypefaceStyle.Bold);
        content.AddView(message, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        // 奖励胶囊只给已完成项：游戏签到成功/已签到时显示今日奖励，社区打卡未完成时不显示奖励。
        // 米游社奖励名称来自当日奖励日历；已完成是基于服务端 is_sign/签到来确认，奖励不会被改写成“仅排期预览”。
        var rewardBadge = CheckinResultPresentation.RewardBadge(outcome);
        if (rewardBadge.Length > 0)
        {
            var rewardView = UiKit.Text(this, rewardBadge, 11.5f, Palette.Accent, bold: true);
            rewardView.SetLineSpacing(0, 1.35f);
            rewardView.SetPadding(UiKit.Dp(9), UiKit.Dp(6), UiKit.Dp(9), UiKit.Dp(6));
            rewardView.Background = UiKit.RoundRect(Palette.AccentSoft, 8,
                Palette.Alpha(Palette.Accent, 0.24f), 1);
            content.AddView(rewardView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
        }
        else
        {
            content.AddView(new View(this), new LinearLayout.LayoutParams(1, UiKit.Dp(6)));
        }

        if (!string.IsNullOrWhiteSpace(outcome.Progress))
        {
            var progressView = UiKit.Text(this, outcome.Progress, 11f, Palette.Text3);
            progressView.SetLineSpacing(0f, 1.3f);
            progressView.SetPadding(0, UiKit.Dp(5), 0, 0);
            content.AddView(progressView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        else
        {
            content.AddView(new View(this), new LinearLayout.LayoutParams(1, UiKit.Dp(2)));
        }

        layout.AddView(content, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(11) });
        row.AddView(layout, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var wrapper = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wrapper.AddView(row);
        wrapper.AddView(UiKit.Divider(this, Palette.LineTint(14)));
        return wrapper;
    }
}
