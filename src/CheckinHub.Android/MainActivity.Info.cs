using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private GameInfoService _infoService = null!;
    private List<GameInfoSnapshot> _infoSnapshots = new();
    private bool _infoLoading;
    private DateTimeOffset? _infoLoadedAt;
    private CancellationTokenSource? _infoCts;
    private int _infoGeneration;
    private bool _activitySoonOnly;
    private ContentCacheStore _contentCacheStore = null!;
    private readonly Dictionary<string, GameInfoSnapshot> _infoCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BattleRecordSnapshot> _battleCache = new(StringComparer.Ordinal);
    private const string CachedDisplayReason = "显示上次读取的本地缓存";

    private static string InfoSlotKey(GameInfoSnapshot s)
        => string.Join("\u001f", s.AccountId, s.Uid, s.GameKey, s.Game, s.RoleName, s.Server);

    private static string BattleSlotKey(BattleRecordSnapshot s)
        => string.Join("\u001f", s.AccountId, s.Uid, s.GameKey, s.Game, s.RoleName, s.Server);

    private static GameInfoSnapshot CopyInfo(GameInfoSnapshot s, bool stale, string reason) => new()
    {
        AccountId = s.AccountId, Community = s.Community, AccountName = s.AccountName, Game = s.Game, GameKey = s.GameKey,
        RoleName = s.RoleName, Uid = s.Uid, Server = s.Server, FetchedAt = s.FetchedAt, State = s.State, Error = s.Error,
        IsStale = stale, StaleReason = reason, Resources = s.Resources, Activities = s.Activities, Events = s.Events,
    };

    private static BattleRecordSnapshot CopyBattle(BattleRecordSnapshot s, bool stale, string reason) => new()
    {
        AccountId = s.AccountId, Community = s.Community, AccountName = s.AccountName, Game = s.Game, GameKey = s.GameKey,
        RoleName = s.RoleName, Uid = s.Uid, Server = s.Server, FetchedAt = s.FetchedAt, State = s.State, Error = s.Error,
        IsStale = stale, StaleReason = reason, Modes = s.Modes,
    };

    /// <summary>启动时载入上次成功读取的资源 / 活动 / 战绩：离线或刷新失败也能先看到上次的真实数据与读取时间。</summary>
    private void InitializeContentCache()
    {
        _contentCacheStore = new ContentCacheStore(_dataDirectory);
        ContentCacheDocument document;
        try { document = _contentCacheStore.Load(); } catch { document = new ContentCacheDocument(); }
        // 只恢复当前仍存在的账号：已删除/重置的账号不应从旧缓存里“复活”成幽灵卡片。
        var currentAccountIds = _profile.Accounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var snapshot in document.Info)
        {
            if (snapshot != null && snapshot.HasData && currentAccountIds.Contains(snapshot.AccountId)) _infoCache[InfoSlotKey(snapshot)] = CopyInfo(snapshot, false, string.Empty);
        }
        foreach (var snapshot in document.Battle)
        {
            if (snapshot != null && snapshot.HasAnyData && currentAccountIds.Contains(snapshot.AccountId)) _battleCache[BattleSlotKey(snapshot)] = CopyBattle(snapshot, false, string.Empty);
        }
        _infoSnapshots.AddRange(_infoCache.Values.Select(s => CopyInfo(s, true, CachedDisplayReason)));
        _battleSnapshots.AddRange(_battleCache.Values.Select(s => CopyBattle(s, true, CachedDisplayReason)));
    }

    private GameInfoSnapshot ToDisplayInfo(GameInfoSnapshot incoming)
    {
        var key = InfoSlotKey(incoming);
        if (incoming.HasData)
        {
            _infoCache[key] = CopyInfo(incoming, false, string.Empty);
            return incoming;
        }
        if (!_infoCache.TryGetValue(key, out var cached)) return incoming;
        var reason = string.IsNullOrWhiteSpace(incoming.Error) ? "本次未刷新成功" : incoming.Error;
        var display = CopyInfo(cached, true, reason);
        display.State = incoming.State == InfoState.Ok ? InfoState.Partial : incoming.State;
        display.Error = incoming.Error;
        return display;
    }

    private BattleRecordSnapshot ToDisplayBattle(BattleRecordSnapshot incoming)
    {
        var key = BattleSlotKey(incoming);
        if (incoming.HasAnyData)
        {
            _battleCache[key] = CopyBattle(incoming, false, string.Empty);
            return incoming;
        }
        if (!_battleCache.TryGetValue(key, out var cached)) return incoming;
        var reason = string.IsNullOrWhiteSpace(incoming.Error) ? "本次未刷新成功" : incoming.Error;
        var display = CopyBattle(cached, true, reason);
        display.State = incoming.State == InfoState.Ok ? InfoState.Partial : incoming.State;
        display.Error = incoming.Error;
        return display;
    }

    private void SaveContentCache()
    {
        try
        {
            var accountIds = _profile.Accounts.Select(a => a.Id).ToHashSet(StringComparer.Ordinal);
            var document = new ContentCacheDocument();
            document.Info.AddRange(_infoCache.Values.Where(s => accountIds.Contains(s.AccountId)).Select(s => CopyInfo(s, false, string.Empty)));
            document.Battle.AddRange(_battleCache.Values.Where(s => accountIds.Contains(s.AccountId)).Select(s => CopyBattle(s, false, string.Empty)));
            _contentCacheStore.Save(document);
        }
        catch
        {
            // 缓存写盘失败不影响本次已取得的数据与界面。
        }
    }

    private static string LastReadText(DateTimeOffset fetchedAt)
        => "上次读取 " + fetchedAt.ToLocalTime().ToString("MM-dd HH:mm");

    /// <summary>未刷新 / 超过阈值时的统一提示：直接说明正在显示上次读取的数据、读取时间，并引导点刷新及时更新。</summary>
    private View? BuildFreshnessNotice(IReadOnlyList<(DateTimeOffset FetchedAt, bool IsStale, string StaleReason)> items)
    {
        if (items.Count == 0) return null;
        var hours = ReminderPrefs.InfoStaleHours(this);
        var now = DateTimeOffset.Now;
        var oldest = items.Min(i => i.FetchedAt);
        var newest = items.Max(i => i.FetchedAt);
        var anyStale = items.Any(i => i.IsStale);
        var failureReason = items
            .Where(i => i.IsStale && !string.IsNullOrWhiteSpace(i.StaleReason) && i.StaleReason != CachedDisplayReason)
            .Select(i => i.StaleReason.Replace('\r', ' ').Replace('\n', ' ').Trim())
            .FirstOrDefault();
        var newestOverdue = now - newest > TimeSpan.FromHours(hours);
        var oldestOverdue = now - oldest > TimeSpan.FromHours(hours);
        if (!anyStale && !oldestOverdue) return null;

        var range = oldest == newest
            ? LastReadText(oldest)
            : $"上次读取 {oldest.ToLocalTime():MM-dd HH:mm} 至 {newest.ToLocalTime():MM-dd HH:mm}";
        // 冷启动直接读缓存时并没有发过请求，不能说「本次刷新失败」；只有本次确实带有失败原因时才用失败措辞。
        var text = anyStale
            ? failureReason != null
                ? $"本次刷新没有成功（{(failureReason.Length > 60 ? failureReason[..60] + "…" : failureReason)}），正在直接显示上次读取的数据（{range}）。"
                : $"正在直接显示上次读取的数据（{range}），不是本次实时刷新结果。"
            : $"{range}。";
        if (newestOverdue)
            text += $"已超过 {hours} 小时未更新，请点「刷新」及时更新。";
        else if (oldestOverdue)
            text += $"部分数据已超过 {hours} 小时未更新，请点「刷新」及时更新。";

        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetPadding(UiKit.Dp(14), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(9));
        row.SetGravity(GravityFlags.Top);
        row.Background = UiKit.RoundRect(Palette.WarningSoft, 10);
        var icon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 16f, Palette.Warning);
        row.AddView(icon, new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { TopMargin = UiKit.Dp(2), RightMargin = UiKit.Dp(8) });
        var label = UiKit.Text(this, text, 11.5f, Palette.Warning);
        label.SetLineSpacing(0, 1.4f);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        AnimatorUtil.FadeIn(row, 140, 0f, 100);
        return row;
    }

    // R13：默认折叠是每次进入/刷新的状态；本轮会话内记住用户主动展开的组。
    private readonly HashSet<string> _expandedInfoGroups = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expandedEndingSummaries = new(StringComparer.Ordinal);

    /// <summary>总览、各社区页与单独卡池页都复用资源/活动/战绩数据；刷新完成后这些页面都需要重绘。</summary>
    private bool ShouldRenderDataPanels() => _page == AppPage.Overview || _page == AppPage.Banners || _pageCommunity.HasValue;

    private bool _dataRenderPending;
    private int _dataRenderVersion;
    private long _lastRenderPageAt;

    /// <summary>合并数据加载过程中的页面重绘：最小间隔限定 + 延迟合并，避免多次回调连续整页重建卡住主线程。</summary>
    private void RequestDataPageRender()
    {
        if (_dataRenderPending || IsDestroyed)
            return;
        _dataRenderPending = true;
        var version = _dataRenderVersion;
        var now = System.Environment.TickCount64;
        var minGap = UiKit.LowEndDevice ? 450 : 220;
        var delay = (int)Math.Max(0, minGap - (now - _lastRenderPageAt));
        _root.PostDelayed(() =>
        {
            _dataRenderPending = false;
            if (version != _dataRenderVersion || IsDestroyed || !ShouldRenderDataPanels())
                return;
            RenderPage();
        }, delay);
    }

    private void RecordRefreshHealth(Action<RefreshHealthLedger> record)
    {
        try
        {
            record(_refreshHealth);
            _refreshHealthStore.Save(_refreshHealth);
        }
        catch
        {
            // 非敏感健康记录落盘失败不影响当前界面结果。
        }
        // 风控警示由同一份健康账本驱动：任何阶段第一次检测到平台验证/限流都立即醒目显示。
        _root?.Post(() => UpdateRiskAlert());
    }

    private async Task LoadGameInfoAsync(bool force, bool silent = false, Community? communityScope = null,
        bool respectCooldown = false, IReadOnlyCollection<string>? onlyAccountIds = null)
    {
        // 一次只执行一个读取。正在读取时再次点击直接忽略，不排队补发第二次请求。
        if (_infoLoading)
            return;
        var now = DateTimeOffset.Now;
        var accounts = AccountRefreshScope.Select(_profile.Accounts, communityScope)
            .Where(a => !respectCooldown || !_refreshHealth.IsCoolingDown(a.Id, now))
            .Where(a => onlyAccountIds == null || onlyAccountIds.Contains(a.Id))
            .ToList();
        if (accounts.Count == 0)
        {
            if (!respectCooldown && !_infoLoading)
            {
                _infoSnapshots.Clear();
                _infoLoadedAt = null;
            }
            return;
        }

        if (!force && _infoLoadedAt.HasValue && DateTimeOffset.Now - _infoLoadedAt.Value < InfoCacheWindow)
            return;

        _infoLoading = true;
        _infoCts?.Dispose();
        _infoCts = new CancellationTokenSource();
        var token = _infoCts.Token;
        var generation = ++_infoGeneration;
        if (!silent)
            SetStatus("正在获取游戏内资源与活动…");
        SyncAuroraState();
        UpdateStatusBar();
        if (ShouldRenderDataPanels())
            RequestDataPageRender();
        // LM04/ER02：>2s 仍未完成时显示慢网提示条（不阻塞请求）。
        _root.PostDelayed(() =>
        {
            if (IsDestroyed || generation != _infoGeneration || !_infoLoading)
                return;
            _networkSlowNotice = "网络较慢，仍在获取资源与活动…";
            UpdateSlowStrip();
        }, 2000);

        try
        {
            var results = await _infoService.QueryAllAsync(accounts, token, snapshots =>
            {
                RunOnUiThread(() =>
                {
                    if (generation != _infoGeneration || IsDestroyed)
                        return;
                    _infoSnapshots.RemoveAll(s => snapshots.Any(p => p.AccountId == s.AccountId));
                    _infoSnapshots.AddRange(snapshots.Select(ToDisplayInfo));
                    _store.Save(_profile);
                    if (ShouldRenderDataPanels())
                        RequestDataPageRender();
                });
            });
            if (generation != _infoGeneration)
                return;
            _infoSnapshots = results.Select(ToDisplayInfo).ToList();
            SaveContentCache();
            _infoLoadedAt = DateTimeOffset.Now;
            var recordedAt = DateTimeOffset.Now;
            RecordRefreshHealth(ledger => ledger.RecordInfo(_infoSnapshots, recordedAt));
            if (!_running && !_validating)
            {
                foreach (var group in _infoSnapshots.GroupBy(s => s.AccountId))
                {
                    var items = group.ToList();
                    if (items.Any(s => s.State == InfoState.VerificationRequired || RefreshHealthLedger.ClassifyMessage(s.Error) == RefreshFailureKind.PlatformVerificationOrRateLimit))
                        SetSession(group.Key, SessionPhase.PlatformLimited, "平台限制 · 自动任务已暂停");
                    else if (items.Any(s => s.State is InfoState.Ok or InfoState.Partial && s.HasData))
                        SetSession(group.Key, SessionPhase.LoggedIn, OnlineLabel(recordedAt));
                    else if (items.Any(s => s.State == InfoState.AuthExpired))
                        SetSession(group.Key, SessionPhase.Expired, "登录已过期");
                }
            }
            if (_infoSnapshots.Any(s => s.State is InfoState.Ok or InfoState.Partial))
                ReminderPrefs.MarkInfoRefreshSuccess(this);
            _store.Save(_profile);
            var usable = _infoSnapshots.Count(s => s.State is InfoState.Ok or InfoState.Partial && s.HasData);
            if (!silent)
                SetStatus(usable > 0
                    ? $"资源与活动已更新：{usable} 个角色 · {DateTime.Now:HH:mm}"
                    : "暂时无法获取游戏内资源与活动");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _infoGeneration && !silent)
                SetStatus(UserCopy.Error(ex.Message));
        }
        finally
        {
            if (generation == _infoGeneration)
            {
                _infoLoading = false;
                // 资源与战绩是独立缓存、独立手动刷新：这里绝不启动战绩请求，也不排队第二次资源请求。
                if (ShouldRenderDataPanels())
                    RequestDataPageRender();
                SyncAuroraState();
                UpdateStatusBar();
                if (!_battleLoading && _networkSlowNotice != null)
                {
                    _networkSlowNotice = null;
                    UpdateSlowStrip();
                }
            }
        }
    }

    private (bool Visible, Community? Community) StartupInfoVisibility() => _page switch
    {
        AppPage.Overview or AppPage.Banners => (true, null),
        AppPage.MiHoYo or AppPage.Kuro or AppPage.Skland or AppPage.Netease => (true, CommunityForPage(_page)),
        _ => (false, null),
    };

    /// <summary>
    /// 仅启动时调用，且必须由用户显式开启「打开 App 自动刷新」：默认关闭时启动只展示本地缓存，不校验登录态。
    /// 开启后当前页必须真的展示资源/活动；只查询该页可见的社区、已选账号和已勾选角色。回前台/切页不再调用。
    /// </summary>
    private async Task AutoRefreshVisibleInfoOnStartupAsync()
    {
        if (!AutoRefreshOnOpenEnabled() || _infoLoading || IsBusy)
            return;
        var (visible, community) = StartupInfoVisibility();
        if (!visible)
            return;
        var now = DateTimeOffset.Now;
        var targets = AccountRefreshScope.Select(_profile.Accounts, community)
            .Where(a => !_refreshHealth.IsCoolingDown(a.Id, now))
            .Where(a => !_refreshHealth.TryGet(a.Id, out var health)
                        || !health.LastInfoSuccessAt.HasValue
                        || now - health.LastInfoSuccessAt.Value >= InfoCacheWindow
                        // 成功时间是持久账本，但本进程若没有该账号的内存快照（冷启动/重建），缓存不能当作可展示数据。
                        || !_infoSnapshots.Any(s => s.AccountId == a.Id))
            .Select(a => a.Id).ToList();
        if (targets.Count == 0)
            return;
        if (_infoLoadedAt.HasValue && DateTimeOffset.Now - _infoLoadedAt.Value < InfoCacheWindow)
            return;
        await LoadGameInfoAsync(force: false, silent: true, communityScope: community, respectCooldown: true, onlyAccountIds: targets);
    }

    // ---------------- 资源面板 ----------------

    private View? BuildResourcePanel(Community? community = null, string? collapseKey = null)
    {
        var scopeAccounts = _profile.Accounts
            .Where(a => !community.HasValue || a.Community == community.Value)
            .ToList();
        if (scopeAccounts.Count == 0)
            return null;

        var allSnapshots = _infoSnapshots
            .Where(s => (!community.HasValue || s.Community == community.Value) && s.Community != Community.Netease)
            .ToList();
        var snapshots = allSnapshots.Where(IsSnapshotSelected).ToList();

        var key = collapseKey ?? (community.HasValue ? ScopePrefix(community) + "resource" : "resource");
        var panel = UiKit.GlassPanel(this);
        var usable = snapshots.Count(s => s.Resources.Count > 0);
        var header = BuildInfoPanelHeader("实时资源", usable > 0 ? $"{usable} 个角色" : string.Empty, key);
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.AddView(header);
        panel.AddView(body);
        // 始终填充 body；折叠只改可见性。区块本身在失败/超时/无数据时也保留。
        RegisterSection(key, panel, header, body, quickNav: community == null);

        var freshness = BuildFreshnessNotice(snapshots
            .Where(s => s.HasData || s.IsStale)
            .Select(s => (s.FetchedAt, s.IsStale, s.StaleReason)).ToList());
        if (freshness != null)
            body.AddView(freshness, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(4) });

        var hasContent = false;
        foreach (var snapshot in snapshots)
        {
            var hasResources = snapshot.Resources.Count > 0;
            var hasError = !hasResources && !string.IsNullOrWhiteSpace(snapshot.Error);
            if (!hasResources && !hasError)
                continue;

            if (hasContent)
                body.AddView(UiKit.Divider(this, Palette.LineTint(16)));
            if (hasResources)
                body.AddView(BuildResourceCard(snapshot));
            else
                body.AddView(BuildInfoFailureRow(snapshot));
            hasContent = true;
        }

        if (!hasContent)
        {
            var scopeSnapshots = _infoSnapshots
                .Where(s => !community.HasValue || s.Community == community.Value)
                .ToList();
            if (_infoLoading || _validating)
            {
                body.AddView(BuildInfoLoadingRow(_validating && !_infoLoading
                    ? "正在校验登录状态，完成后读取各游戏体力和资源…"
                    : "正在获取各游戏体力和资源…"));
            }
            else if (scopeSnapshots.Count > 0 && scopeSnapshots.All(s => s.Community == Community.Netease))
            {
                body.AddView(BuildInfoNoticeRow("网易大神不提供游戏内体力 / 实时资源数据", showRetry: false));
            }
            else if (allSnapshots.Count > 0 && snapshots.Count == 0)
            {
                body.AddView(BuildInfoNoticeRow("当前没有勾选任何游戏，调整上方「选择显示游戏」后可显示对应资源", showRetry: false));
            }
            else if (allSnapshots.Any(s => !string.IsNullOrWhiteSpace(s.Error)))
            {
                var firstError = allSnapshots.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s.Error))!;
                body.AddView(BuildInfoNoticeRow(RefreshFailurePresentation(firstError.State, firstError.Error), showRetry: true));
            }
            else
            {
                body.AddView(BuildInfoNoticeRow("暂时无法获取实时资源，请稍后重试", showRetry: true));
            }
        }

        return panel;
    }

    private View BuildInfoNoticeRow(string text, bool showRetry, Func<Task>? retryAction = null,
        string retryStatus = "正在重新获取资源与活动数据…", int retryMinWidthDp = 90, Func<bool>? retryAlreadyRunning = null)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(12), UiKit.Dp(13));
        var label = UiKit.Text(this, text, 11.5f, Palette.Text2);
        label.SetLineSpacing(0, 1.35f);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (showRetry)
        {
            // 空/失败提示行的重试必须执行对应面板的读取；资源、活动与战绩不能共用写死的资源回调。
            retryAction ??= () => LoadGameInfoAsync(force: true);
            row.AddView(BuildInfoRetryButton(retryStatus, retryAction, retryMinWidthDp, retryAlreadyRunning));
        }
        // ER01：错误/空数据行 140ms 淡入；低端机 100ms alpha；关闭瞬时。
        AnimatorUtil.FadeIn(row, 140, 0f, 100);
        return row;
    }

    /// <summary>部分读取失败（例如便笺被风控、活动日历可用）时的可见告警；不能把缺失误呈现为没有数据。</summary>
    private View BuildInfoPartialNotice(string rawError)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetPadding(UiKit.Dp(14), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(9));
        row.SetGravity(GravityFlags.Top);
        row.Background = UiKit.RoundRect(Palette.Alpha(Palette.Warning, 18/255f), 10);
        var icon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 16f, Palette.Warning);
        row.AddView(icon, new LinearLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { TopMargin = UiKit.Dp(2), RightMargin = UiKit.Dp(8) });
        var label = UiKit.Text(this, "部分实时数据未读到：" + RefreshFailurePresentation(InfoState.Partial, rawError) + "。以下仅显示已读取内容。", 11.5f, Palette.Warning);
        label.SetLineSpacing(0, 1.4f);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        return row;
    }

    /// <summary>RF05 重试按钮：原位换文案 + 14dp spinner，不改变宽度；低端/关闭静态 spinner / 瞬时换文案。</summary>
    private AuroraButton BuildInfoRetryButton(string statusText, Func<Task> action, int minWidthDp, Func<bool>? alreadyRunning = null)
    {
        var retry = new AuroraButton(this, "重试", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        retry.SetMinimumWidth(UiKit.Dp(minWidthDp));
        retry.Click += async (_, _) =>
        {
            if (alreadyRunning?.Invoke() ?? _infoLoading)
                return;
            if (IsBusy)
            {
                SetStatus("正在执行其他任务，完成后可重试");
                UpdateStatusBar();
                return;
            }

            UiKit.Haptic(retry);
            SetStatus(statusText);
            UpdateStatusBar();
            retry.SetLoading(true, "重试中…");
            try
            {
                await action();
            }
            finally
            {
                if (retry.IsAttachedToWindow)
                    retry.SetLoading(false);
            }
        };
        return retry;
    }

    private LinearLayout BuildInfoPanelHeader(string title, string countText, string collapseKey)
    {
        var isActivity = title.Contains("活动", StringComparison.Ordinal);
        var icon = isActivity ? Resource.Drawable.ic_history : Resource.Drawable.ic_circle_dashed;
        var accent = isActivity ? Palette.Amber : Palette.Sky;
        var trailing = new List<View>();
        if (_infoLoading || _validating)
        {
            var spinner = new SpinnerView(this);
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14));
            trailing.Add(spinner);
        }
        else if (_infoLoadedAt.HasValue)
        {
            var time = UiKit.Text(this, _infoLoadedAt.Value.LocalDateTime.ToString("HH:mm"), 10f, Palette.Text3, mono: true);
            trailing.Add(time);
        }

        var refresh = new AuroraButton(this, "刷新", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        refresh.Enabled = !_infoLoading && !IsBusy;
        refresh.Click += (_, _) => _ = LoadGameInfoAsync(force: true);
        trailing.Add(refresh);

        return BuildSectionHeader(title, icon, accent, string.IsNullOrWhiteSpace(countText) ? null : countText, trailing.ToArray());
    }

    /// <summary>LM04 行内同构骨架：静态三色块（骨架行与真实行共用行高/头像/两行文字度量），头部只保留一个 spinner。</summary>
    private View BuildInfoLoadingRow(string text)
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.SetPadding(UiKit.Dp(14), UiKit.Dp(8), UiKit.Dp(14), UiKit.Dp(10));
        for (var i = 0; i < 2; i++)
            box.AddView(BuildSkeletonInfoRow());
        var label = UiKit.Text(this, text, 10.5f, Palette.Text3);
        label.SetPadding(UiKit.Dp(2), UiKit.Dp(4), 0, 0);
        box.AddView(label);
        box.Tag = "skeleton";
        AnimatorUtil.FadeIn(box, 160, 0f, 100);
        return box;
    }

    private View BuildSkeletonInfoRow()
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(UiKit.Dp(58));
        row.SetPadding(0, UiKit.Dp(8), 0, UiKit.Dp(8));
        var avatar = new View(this);
        avatar.Background = UiKit.RoundRect(Palette.Skeleton, 8);
        row.AddView(avatar, new LinearLayout.LayoutParams(UiKit.Dp(26), UiKit.Dp(26)) { RightMargin = UiKit.Dp(10) });
        var lines = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var line1 = new View(this);
        line1.Background = UiKit.RoundRect(Palette.Skeleton, 999);
        lines.AddView(line1, new LinearLayout.LayoutParams(UiKit.Dp(96), UiKit.Dp(10)));
        var line2 = new View(this);
        line2.Background = UiKit.RoundRect(Palette.Skeleton, 999);
        lines.AddView(line2, new LinearLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(8)) { TopMargin = UiKit.Dp(7) });
        row.AddView(lines, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var chip = new View(this);
        chip.Background = UiKit.RoundRect(Palette.Skeleton, 999);
        row.AddView(chip, new LinearLayout.LayoutParams(UiKit.Dp(48), UiKit.Dp(18)));
        return row;
    }

    private View BuildResourceCard(GameInfoSnapshot snapshot)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetPadding(UiKit.Dp(14), UiKit.Dp(12), UiKit.Dp(14), UiKit.Dp(12));
        var now = DateTimeOffset.Now;

        var primary = snapshot.Resources.FirstOrDefault(r => r.IsPrimary) ?? snapshot.Resources[0];
        var full = primary.Current.HasValue && primary.Max.HasValue && primary.Max.Value > 0
                   && primary.Current.Value >= primary.Max.Value;
        var primaryColor = full ? Palette.Warning : ResourceAccent(snapshot);

        // 头部只负责身份：大图标贯穿游戏名与角色/区服两行；数值另起一个视觉区块。
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 56),
            new LinearLayout.LayoutParams(UiKit.Dp(56), UiKit.Dp(56)));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.SetPadding(UiKit.Dp(11), 0, 0, 0);
        var game = UiKit.Text(this, snapshot.Game, 15f, Palette.Text, bold: true);
        game.SetLineSpacing(0f, 1.2f);
        col.AddView(game, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var roleText = RoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(roleText))
        {
            var role = UiKit.Text(this, roleText, 11.5f, Palette.Text2);
            role.SetLineSpacing(0f, 1.28f);
            role.SetPadding(0, UiKit.Dp(3), 0, 0);
            col.AddView(role, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        top.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        card.AddView(top);

        var valueRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        valueRow.SetGravity(GravityFlags.CenterVertical);
        valueRow.SetPadding(0, UiKit.Dp(11), 0, 0);
        var label = UiKit.Text(this, primary.Label, 12f, Palette.Text2, bold: true);
        valueRow.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var value = UiKit.Text(this, ResourceValueText(primary), 21f, primaryColor, bold: true, mono: true);
        value.Gravity = GravityFlags.End;
        valueRow.AddView(value, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        card.AddView(valueRow);

        if (primary.Current.HasValue && primary.Max.HasValue && primary.Max.Value > 0)
        {
            var progress = BuildResourceGauge(primary.Current.Value, primary.Max.Value, primaryColor);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(10))
            {
                TopMargin = UiKit.Dp(8),
            };
            card.AddView(progress, lp);
        }

        var detailParts = new List<string>();
        if (!primary.Current.HasValue || !primary.Max.HasValue)
            detailParts.Add("当前数值暂缺");
        else if (primary.RecoverSeconds > 0)
            detailParts.Add($"约 {InfoText.Duration(primary.RecoverSeconds)}后回满");
        else if (full)
            detailParts.Add("已回满");
        var primaryDetail = UserCopy.ResourceDetail(primary.Detail, now);
        if (!string.IsNullOrWhiteSpace(primaryDetail))
            detailParts.Add(primaryDetail);
        if (detailParts.Count > 0)
        {
            var detail = UiKit.Text(this, string.Join(" · ", detailParts), 11.5f, full ? Palette.Warning : Palette.Text2);
            detail.SetLineSpacing(0f, 1.28f);
            detail.SetPadding(0, UiKit.Dp(6), 0, 0);
            card.AddView(detail, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        if (snapshot.Resources.Count > 1)
        {
            // 次要资源各自成段：名称/数值一行，说明另起可换行；不把长句压进不可读的胶囊。
            foreach (var extra in snapshot.Resources.Skip(1))
            {
                var divider = new View(this);
                divider.SetBackgroundColor(Palette.LineTint(22));
                card.AddView(divider, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(1)) { TopMargin = UiKit.Dp(10) });

                var extraRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
                extraRow.SetPadding(0, UiKit.Dp(8), 0, 0);
                var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                titleRow.SetGravity(GravityFlags.CenterVertical);
                titleRow.AddView(UiKit.Text(this, extra.Label, 12f, Palette.Text2, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                titleRow.AddView(UiKit.Text(this, ResourceValueText(extra), 14f, Palette.Text, bold: true, mono: true));
                extraRow.AddView(titleRow);

                var parts = new List<string>();
                var extraDetail = UserCopy.ResourceDetail(extra.Detail, now);
                if (!string.IsNullOrWhiteSpace(extraDetail))
                    parts.Add(extraDetail);
                else if (extra.RecoverSeconds > 0)
                    parts.Add($"约 {InfoText.Duration(extra.RecoverSeconds)}后回满");
                if (parts.Count > 0)
                {
                    var extraLine = UiKit.Text(this, string.Join(" · ", parts), 11f, Palette.Text2);
                    extraLine.SetLineSpacing(0f, 1.28f);
                    extraLine.SetPadding(0, UiKit.Dp(4), 0, 0);
                    extraRow.AddView(extraLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                }
                card.AddView(extraRow);
            }
        }

        var overdue = DateTimeOffset.Now - snapshot.FetchedAt > TimeSpan.FromHours(ReminderPrefs.InfoStaleHours(this));
        var readLine = UiKit.Text(this, LastReadText(snapshot.FetchedAt), 10f, overdue ? Palette.Warning : Palette.Text3, mono: true);
        readLine.SetPadding(0, UiKit.Dp(8), 0, 0);
        card.AddView(readLine);

        if (!snapshot.IsStale && !string.IsNullOrWhiteSpace(snapshot.Error))
        {
            var error = UiKit.Text(this, RefreshFailurePresentation(snapshot.State, snapshot.Error), 11.5f, Palette.Danger);
            error.SetLineSpacing(0, 1.35f);
            error.SetPadding(0, UiKit.Dp(7), 0, 0);
            card.AddView(error);
        }

        return card;
    }

    private static string ResourceValueText(ResourceStat stat)
    {
        if (!string.IsNullOrWhiteSpace(stat.Text))
            return stat.Text;
        if (stat.Current.HasValue && stat.Max.HasValue && stat.Max.Value > 0)
            return $"{stat.Current.Value}/{stat.Max.Value}";
        if (stat.Current.HasValue)
            return stat.Current.Value.ToString();
        return "—";
    }

    /// <summary>资源主色：有官方便笺语义的游戏用其代表色，其余用游戏主题色。</summary>
    private static Color ResourceAccent(GameInfoSnapshot snapshot)
    {
        var key = (snapshot.GameKey ?? string.Empty).ToLowerInvariant();
        var game = snapshot.Game ?? string.Empty;
        if (key.Contains("hk4e") || game.Contains("原神", StringComparison.Ordinal))
            return Palette.Amber;
        if (key.Contains("hkrpg") || game.Contains("星穹", StringComparison.Ordinal))
            return Palette.Violet;
        if (key.Contains("nap") || game.Contains("绝区零", StringComparison.Ordinal))
            return Palette.Success;
        if (key.Contains("arknights") || game.Contains("明日方舟", StringComparison.Ordinal) && !game.Contains("终末地", StringComparison.Ordinal))
            return Palette.Amber;
        if (key.Contains("endfield") || game.Contains("终末地", StringComparison.Ordinal))
            return Palette.Sky;
        if (key.Contains("wuwa") || key == "3" && game.Contains("鸣潮", StringComparison.Ordinal) || game.Contains("鸣潮", StringComparison.Ordinal))
            return Palette.Info;
        if (key == "2" || game.Contains("战双", StringComparison.Ordinal))
            return Palette.Coral;
        return Palette.Accent;
    }

    private View BuildInfoFailureRow(GameInfoSnapshot snapshot)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.Top);
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(11), UiKit.Dp(12), UiKit.Dp(11));
        // 失败态也使用大号游戏图标；右列承载标题、重试、角色与原因。
        row.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 48),
            new LinearLayout.LayoutParams(UiKit.Dp(48), UiKit.Dp(48)) { TopMargin = UiKit.Dp(2) });
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.SetPadding(UiKit.Dp(11), 0, 0, 0);
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        var titleView = UiKit.Text(this, snapshot.Game, 14.5f, Palette.Text, bold: true);
        top.AddView(titleView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        top.AddView(BuildInfoRetryButton($"正在重新获取 {snapshot.Game} 数据…", () => LoadGameInfoAsync(force: true), 78));
        col.AddView(top, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var subtitle = RoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subLine = UiKit.Text(this, subtitle, 11f, Palette.Text2, mono: true);
            subLine.SetLineSpacing(0f, 1.3f);
            col.AddView(subLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(4) });
        }
        var error = UiKit.Text(this, RefreshFailurePresentation(snapshot.State, snapshot.Error), 11.5f, Palette.Danger);
        error.SetLineSpacing(0, 1.4f);
        var errLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) };
        col.AddView(error, errLp);
        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        // ER01：加载失败行 140ms 淡入；不抖动、不闪红。
        AnimatorUtil.FadeIn(row, 140, 0f, 100);
        return row;
    }

    // ---------------- 日常与活动面板 ----------------

    private View? BuildActivityPanel(Community? community = null, string? collapseKey = null)
    {
        var scopeAccounts = _profile.Accounts
            .Where(a => !community.HasValue || a.Community == community.Value)
            .ToList();
        if (scopeAccounts.Count == 0)
            return null;

        var snapshots = SelectedInfoSnapshots(community);
        var key = collapseKey ?? (community.HasValue ? ScopePrefix(community) + "activity" : "activity");
        var panel = UiKit.GlassPanel(this);
        bool IsShown(ProgressStat stat, long unixNow) => ProgressVisibility.Accepts(stat, _showUnopenedActivities, unixNow);
        static bool IsPlain(ProgressStat stat) => !BannerCatalog.IsBanner(stat);
        bool HasShown(GameInfoSnapshot snapshot, long unixNow) => snapshot.Activities.Any(a => IsPlain(a) && IsShown(a, unixNow)) || snapshot.Events.Any(e => IsPlain(e) && IsShown(e, unixNow));
        var usable = snapshots.Count(s => HasShown(s, DateTimeOffset.Now.ToUnixTimeSeconds()));
        var header = BuildInfoPanelHeader("日常与活动", $"{usable} 个角色", key);
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.AddView(header);
        panel.AddView(body);
        RegisterSection(key, panel, header, body, quickNav: community == null);

        void RebuildBody()
        {
            body.RemoveAllViews();
            var soonOnly = GetActivitySoonFilter(community);
            var gameFilter = GetActivityGameFilter(community);
            var now = DateTimeOffset.Now;
            var unixNow = now.ToUnixTimeSeconds();
            // R9：Events 中显式标为 Banner 的条目归专用「卡池」面板；本处只保留玩法 / 日常 / 常规活动。
            var allStats = snapshots.SelectMany(s => s.Activities.Concat(s.Events)).Where(s => IsPlain(s) && IsShown(s, unixNow)).ToList();
            var hiddenUnopened = !_showUnopenedActivities && snapshots.Any(s => s.Activities.Concat(s.Events).Any(x => IsPlain(x) && !IsShown(x, unixNow)));
            var hasBanners = snapshots.Any(s => s.Activities.Concat(s.Events).Any(BannerCatalog.IsBanner));
            var ending = ActivityEndingDigest.Build(
                snapshots.SelectMany(snapshot => snapshot.Activities.Concat(snapshot.Events)
                    .Where(s => IsPlain(s) && IsShown(s, unixNow) && !ProgressStatusPresenter.IsFinished(s) && !ProgressVisibility.IsUnopened(s, unixNow))
                    .Select(stat => (snapshot.Game, stat))), now);
            var soonCount = ending.Sum(g => g.Count);

            var freshness = BuildFreshnessNotice(snapshots
                .Where(s => s.HasData || s.IsStale)
                .Select(s => (s.FetchedAt, s.IsStale, s.StaleReason)).ToList());
            if (freshness != null)
                body.AddView(freshness, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(4) });

            var anyError = snapshots.Any(s => !string.IsNullOrWhiteSpace(s.Error));
            if (allStats.Count == 0 && !anyError)
            {
                var scopeSnapshots = _infoSnapshots
                    .Where(s => !community.HasValue || s.Community == community.Value)
                    .ToList();
                if (_infoLoading || _validating)
                {
                    body.AddView(BuildInfoLoadingRow(_validating && !_infoLoading
                        ? "正在校验登录状态，完成后读取各游戏日常与活动…"
                        : "正在获取各游戏日常与活动…"));
                }
                else if (scopeSnapshots.Count > 0 && snapshots.Count == 0)
                {
                    body.AddView(BuildInfoNoticeRow("当前没有勾选任何游戏，调整上方「选择显示游戏」后可显示对应活动", showRetry: false));
                }
                else if (hiddenUnopened)
                {
                    body.AddView(BuildInfoNoticeRow("已隐藏尚未开放的活动，可在「设置 → 显示未开放活动」重新开启", showRetry: false));
                }
                else if (hasBanners)
                {
                    body.AddView(BuildInfoNoticeRow("当前没有日常或活动；限时卡池已单列在「卡池」区", showRetry: false));
                }
                else
                {
                    body.AddView(BuildInfoNoticeRow("暂时无法获取日常与活动，请稍后重试", showRetry: true));
                }
                return;
            }

            if (ending.Count > 0)
                body.AddView(BuildEndingDigest(ending, key, now), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = UiKit.Dp(10), RightMargin = UiKit.Dp(10), TopMargin = UiKit.Dp(4), BottomMargin = UiKit.Dp(4),
                });

            // v3.15：活动筛选不再挤在一条细小可横向滚动的胶囊里。改为自动换行的大号分段按钮：
            // 44dp 以上可点区域、12.5sp 主标签、选中使用实心强调色与高对比文字；游戏多时自然换行，不藏选项。
            var filterRow = new FlowLayout(this);
            filterRow.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(5));
            filterRow.Background = UiKit.RoundRect(Palette.InkAlpha(5), 16, Palette.LineTint(24), 1);
            void AddChip(string label, bool active, Action onClick)
            {
                var chip = UiKit.Text(this, label, 12.5f, active ? Palette.OnAccent : Palette.Text2, bold: active);
                chip.Gravity = GravityFlags.Center;
                chip.SetSingleLine(true);
                chip.Ellipsize = TextUtils.TruncateAt.End;
                chip.SetPadding(UiKit.Dp(14), 0, UiKit.Dp(14), 0);
                chip.SetMinHeight(UiKit.Dp(38));
                chip.Background = UiKit.Ripple(active
                    ? UiKit.RoundRect(Palette.Accent, 12, Palette.Accent, 0)
                    : UiKit.RoundRect(Palette.ButtonSecondaryBg, 12, Palette.LineTint(38), 1), active ? Palette.AccentInk : Palette.InkAlpha(18), 12);
                chip.Selected = active;
                chip.ContentDescription = label + (active ? "，当前筛选已选中" : "，点按筛选");
                chip.Clickable = true; chip.Focusable = true;
                chip.Click += (_, _) => { UiKit.Haptic(chip); onClick(); };
                var lp = new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(38)) { RightMargin = UiKit.Dp(8), BottomMargin = UiKit.Dp(5) };
                chip.LayoutParameters = lp;
                filterRow.AddView(chip);
            }

            AddChip("全部活动", !soonOnly && gameFilter.Length == 0, () =>
            {
                SetActivityFilters(community, false, string.Empty);
                RebuildBody();
            });
            AddChip(soonCount > 0 ? $"即将结束 · {soonCount}" : "即将结束", soonOnly, () =>
            {
                SetActivityFilters(community, true, string.Empty);
                RebuildBody();
            });

            var gameOptions = snapshots
                .Where(s => HasShown(s, unixNow))
                .GroupBy(ActivityGameKey)
                .Select(g => new { Key = g.Key, Name = g.First().Game })
                .ToList();
            foreach (var option in gameOptions)
            {
                var optionKey = option.Key;
                AddChip(string.IsNullOrWhiteSpace(option.Name) ? option.Key : option.Name,
                    !soonOnly && gameFilter == optionKey, () =>
                    {
                        SetActivityFilters(community, false, optionKey);
                        RebuildBody();
                    });
            }

            body.AddView(filterRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(8), RightMargin = UiKit.Dp(8), BottomMargin = UiKit.Dp(4) });

            var first = true;
            var rendered = 0;
            foreach (var snapshot in snapshots)
            {
                var hasData = HasShown(snapshot, unixNow);
                var hasSnapshotError = !hasData && !string.IsNullOrWhiteSpace(snapshot.Error);
                if (!hasData && !hasSnapshotError)
                    continue;
                if (hasData)
                {
                    if (gameFilter.Length > 0 && ActivityGameKey(snapshot) != gameFilter)
                        continue;
                    if (soonOnly && !HasSoonActivity(snapshot, now))
                        continue;
                }
                if (!first)
                    body.AddView(UiKit.Divider(this, Palette.LineTint(16)));
                first = false;
                rendered++;
                body.AddView(hasData ? BuildActivitySection(snapshot, soonOnly) : BuildInfoFailureRow(snapshot));
            }

            if (rendered == 0)
                body.AddView(BuildInfoNoticeRow(soonOnly
                    ? "当前没有即将结束的活动"
                    : gameFilter.Length > 0 ? "当前游戏筛选下没有活动"
                    : hasBanners && !soonOnly && gameFilter.Length == 0 ? "当前没有日常或活动；限时卡池已单列在「卡池」区"
                    : hiddenUnopened ? "已隐藏尚未开放的活动，可在「设置 → 显示未开放活动」重新开启"
                    : "暂时无法获取日常与活动，请稍后重试",
                    showRetry: !soonOnly && gameFilter.Length == 0 && !hiddenUnopened));
            // NV03 筛选/数据切换：列表容器 110ms 淡入（不做重排补间、不做逐项移动）。
            AnimatorUtil.FadeIn(body, 110, 0f, 100);
        }

        // RegisterSection 已统一把整条标题栏设为展开/折叠开关（右侧刷新等独立按钮保留自己的点击）。

        RebuildBody();
        return panel;
    }

    /// <summary>
    /// R13 到期提醒：默认只报「哪款游戏有几项」；点开才有逐项名称与截止。标题不出现 0/1/3 天内部桶。
    /// </summary>
    private View BuildEndingDigest(IReadOnlyList<EndingGameNotice> ending, string panelKey, DateTimeOffset now)
    {
        var digestKey = panelKey + ":ending";
        var expanded = _expandedEndingSummaries.Contains(digestKey);
        var container = new LinearLayout(this) { Orientation = Orientation.Vertical };
        container.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(8), UiKit.Dp(9));
        container.Background = UiKit.RoundRect(Palette.Alpha(Palette.Warning, 0.09f), 14,
            Palette.Alpha(Palette.Warning, 0.26f), 1);

        var details = new LinearLayout(this) { Orientation = Orientation.Vertical };
        details.SetPadding(UiKit.Dp(26), UiKit.Dp(6), UiKit.Dp(4), UiKit.Dp(2));
        details.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone;
        foreach (var notice in ending)
        {
            var gameLine = UiKit.Text(this, notice.Title, 12f, Palette.Warning, bold: true);
            gameLine.SetPadding(0, UiKit.Dp(7), 0, UiKit.Dp(2));
            details.AddView(gameLine);
            foreach (var stat in notice.Items)
            {
                var deadline = ActivityExpiry.Evaluate(stat, now);
                var item = new LinearLayout(this) { Orientation = Orientation.Vertical };
                item.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(4));
                item.AddView(UiKit.Text(this, stat.Label, 12f, Palette.Text));
                var meta = UiKit.Text(this, deadline.Label + " 结束", 10.5f, Palette.Warning);
                meta.SetPadding(0, UiKit.Dp(2), 0, 0);
                item.AddView(meta);
                details.AddView(item);
            }
        }

        var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        header.SetGravity(GravityFlags.CenterVertical);
        header.SetMinimumHeight(UiKit.Dp(36));
        header.Clickable = true;
        header.Focusable = true;
        header.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 8), Palette.InkAlpha(12), 0);
        var bell = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 16f, Palette.Warning);
        header.AddView(bell);
        var summary = UiKit.Text(this, string.Join(" · ", ending.Select(g => g.Title)), 12f, Palette.Warning, bold: true);
        summary.SetLineSpacing(0f, 1.18f);
        header.AddView(summary, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(7) });
        var arrow = UiKit.Icon(this, Resource.Drawable.ic_chevron_down, 18f, Palette.Warning);
        arrow.Rotation = expanded ? 180f : 0f;
        header.AddView(arrow, new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28)));
        header.ContentDescription = summary.Text + (expanded ? "，已展开，点按收起" : "，已折叠，点按查看详情");
        header.Click += (_, _) =>
        {
            var open = details.Visibility != ViewStates.Visible;
            if (open) _expandedEndingSummaries.Add(digestKey); else _expandedEndingSummaries.Remove(digestKey);
            details.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
            arrow.Rotation = open ? 180f : 0f;
            header.ContentDescription = summary.Text + (open ? "，已展开，点按收起" : "，已折叠，点按查看详情");
        };
        container.AddView(header);
        container.AddView(details);
        return container;
    }

    private bool HasSoonActivity(GameInfoSnapshot snapshot, DateTimeOffset now)
    {
        var unixNow = now.ToUnixTimeSeconds();
        return snapshot.Activities.Any(a => !BannerCatalog.IsBanner(a) && ProgressVisibility.Accepts(a, _showUnopenedActivities, unixNow) && !ProgressVisibility.IsUnopened(a, unixNow) && !ProgressStatusPresenter.IsFinished(a) && ActivityExpiry.Evaluate(a, now).IsSoon)
            || snapshot.Events.Any(e => !BannerCatalog.IsBanner(e) && ProgressVisibility.Accepts(e, _showUnopenedActivities, unixNow) && !ProgressVisibility.IsUnopened(e, unixNow) && !ProgressStatusPresenter.IsFinished(e) && ActivityExpiry.Evaluate(e, now).IsSoon);
    }

    private View BuildActivitySection(GameInfoSnapshot snapshot, bool soonOnly)
    {
        var section = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var now = DateTimeOffset.Now;

        // 游戏身份是这一段的主标题：图标与标题同一基线，角色/区服另起一行，不再被挤到右侧小字。
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(12), UiKit.Dp(6));
        head.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 52),
            new LinearLayout.LayoutParams(UiKit.Dp(52), UiKit.Dp(52)));
        var heading = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heading.SetPadding(UiKit.Dp(11), 0, 0, 0);
        var gameHeading = UiKit.Text(this, snapshot.Game, 16f, Palette.Text, bold: true);
        gameHeading.SetLineSpacing(0f, 1.22f);
        heading.AddView(gameHeading, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        var subtitle = RoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = UiKit.Text(this, subtitle, 11f, Palette.Text2, mono: false);
            sub.SetLineSpacing(0f, 1.25f);
            sub.SetPadding(0, UiKit.Dp(3), 0, 0);
            heading.AddView(sub);
        }
        head.AddView(heading, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        section.AddView(head);

        if (snapshot.Community == Community.Netease)
        {
            var note = UiKit.Text(this, "仅网易大神福利任务，不含游戏内体力 / 日常 / 活动", 11f, Palette.Text2);
            note.SetLineSpacing(0f, 1.25f);
            note.SetPadding(UiKit.Dp(50), 0, UiKit.Dp(12), UiKit.Dp(6));
            section.AddView(note);
        }

        // 实时便笺失败但活动日历仍可用时，过去这里只画日历活动，把便笺错误吞掉了。
        // 现在在活动区内保留可见告警，解释为何体力/探索派遣等实时项目缺失，且不把它们显示为 0 或已完成。
        if (snapshot.State != InfoState.Ok && !string.IsNullOrWhiteSpace(snapshot.Error))
            section.AddView(BuildInfoPartialNotice(snapshot.Error));

        var unixNow = now.ToUnixTimeSeconds();
        var activities = ProgressOrdering.OrderActivities(snapshot.Activities
            .Where(a => !BannerCatalog.IsBanner(a))
            .Where(a => ProgressVisibility.Accepts(a, _showUnopenedActivities, unixNow))
            .Where(a => !soonOnly || (!ProgressVisibility.IsUnopened(a, unixNow) && !ProgressStatusPresenter.IsFinished(a) && ActivityExpiry.Evaluate(a, now).IsSoon)), now);
        foreach (var group in ProgressDisplayGrouping.Group(activities))
        {
            if (!group.IsGrouped)
            {
                if (group.Aggregate != null)
                    section.AddView(BuildProgressRow(group.Aggregate, isEvent: false));
                continue;
            }
            section.AddView(BuildCollapsibleProgressGroup(group, snapshot, isEvent: false));
        }

        var events = ProgressOrdering.OrderEvents(snapshot.Events
            .Where(e => !BannerCatalog.IsBanner(e))
            .Where(e => ProgressVisibility.Accepts(e, _showUnopenedActivities, unixNow))
            .Where(e => !soonOnly || (!ProgressVisibility.IsUnopened(e, unixNow) && !ProgressStatusPresenter.IsFinished(e) && ActivityExpiry.Evaluate(e, now).IsSoon)), now);
        if (events.Count > 0)
        {
            var eventHead = UiKit.Text(this, "限时活动", 10.5f, Palette.Text2, bold: true);
            eventHead.LetterSpacing = 0.08f;
            eventHead.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(3));
            section.AddView(eventHead);
            foreach (var group in ProgressDisplayGrouping.Group(events))
            {
                if (!group.IsGrouped)
                {
                    if (group.Aggregate != null)
                        section.AddView(BuildProgressRow(group.Aggregate, isEvent: true));
                    continue;
                }
                section.AddView(BuildCollapsibleProgressGroup(group, snapshot, isEvent: true));
            }
        }

        section.SetPadding(0, 0, 0, UiKit.Dp(6));
        return section;
    }

    /// <summary>同栏多项目（探索派遣、公开招募栏位等）默认折叠，只保留名称与总数/权威汇总；展开后才创建逐条细节。</summary>
    private View BuildCollapsibleProgressGroup(ProgressDisplayGroup group, GameInfoSnapshot snapshot, bool isEvent)
    {
        var stateKey = $"progress|{snapshot.AccountId}|{snapshot.Uid}|{(isEvent ? "event" : "activity")}|{group.Title}";
        var expanded = _expandedInfoGroups.Contains(stateKey);
        var shell = new LinearLayout(this) { Orientation = Orientation.Vertical };
        shell.SetPadding(UiKit.Dp(10), UiKit.Dp(3), UiKit.Dp(10), UiKit.Dp(3));

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetMinimumHeight(UiKit.Dp(48));
        head.SetPadding(UiKit.Dp(10), UiKit.Dp(8), UiKit.Dp(6), UiKit.Dp(8));
        head.Clickable = true;
        head.Focusable = true;
        head.Background = UiKit.Ripple(UiKit.RoundRect(Palette.InkAlpha(6), 13, Palette.LineTint(24), 1), Palette.InkAlpha(12), 0);
        var title = UiKit.Text(this, group.Title, 13.5f, Palette.Text, bold: true);
        head.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var summaryText = ProgressDisplayGrouping.CollapsedSummary(group);
        var summary = UiKit.Text(this, summaryText, 11.5f, Palette.Text2, bold: true);
        summary.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(2), 0);
        head.AddView(summary, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        var arrow = UiKit.Icon(this, Resource.Drawable.ic_chevron_down, 18f, Palette.Text2);
        arrow.Rotation = expanded ? 180f : 0f;
        head.AddView(arrow, new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28)));
        head.ContentDescription = ProgressDisplayGrouping.ExpandedAriaLabel(group, expanded);

        var details = new LinearLayout(this) { Orientation = Orientation.Vertical };
        details.Visibility = expanded ? ViewStates.Visible : ViewStates.Gone;
        details.SetPadding(UiKit.Dp(4), UiKit.Dp(3), UiKit.Dp(4), UiKit.Dp(4));
        // v1.0.23 修复：明细必须在创建时就填充。之前只在默认展开时创建子行，
        // 首次点击虽然把空容器设为 Visible，却没有任何角色/栏位内容，造成“派遣读取不到、点开也是空的”假象。
        // 折叠只控制可见性，不丢弃、不延迟创建已解析的真实条目。
        foreach (var item in group.Items)
            details.AddView(BuildProgressRow(item, isEvent));
        head.Click += (_, _) =>
        {
            var open = details.Visibility != ViewStates.Visible;
            if (open) _expandedInfoGroups.Add(stateKey); else _expandedInfoGroups.Remove(stateKey);
            details.Visibility = open ? ViewStates.Visible : ViewStates.Gone;
            arrow.Rotation = open ? 180f : 0f;
            head.ContentDescription = ProgressDisplayGrouping.ExpandedAriaLabel(group, open);
        };
        shell.AddView(head);
        shell.AddView(details);
        return shell;
    }

    private View BuildProgressRow(ProgressStat stat, bool isEvent)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(7), UiKit.Dp(12), UiKit.Dp(8));

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.Top);
        // 只为有来源的官方图创建视图；无图时不添加任何占位，也不给标题留下假缩进。
        var iconUrl = (stat.IconUrl ?? string.Empty).Trim();
        var localIconRes = iconUrl.Length == 0 ? LocalActivityIconRes(stat.IconKey) : null;
        var hasIcon = iconUrl.Length > 0 || localIconRes.HasValue;
        if (hasIcon)
        {
            top.AddView(new ActivityIconView(this, iconUrl, 56, localIconRes),
                new LinearLayout.LayoutParams(UiKit.Dp(56), UiKit.Dp(56)) { RightMargin = UiKit.Dp(12), TopMargin = UiKit.Dp(1) });
        }
        var content = new LinearLayout(this) { Orientation = Orientation.Vertical };
        // 标题自然换行，状态另起一行；不把长活动名和状态挤在同一条不可换行的横排里。
        var label = UiKit.Text(this, stat.Label, 14.5f, Palette.Text, bold: true);
        label.SetLineSpacing(0f, 1.24f);
        content.AddView(label, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var nowOffset = DateTimeOffset.Now;
        var nowUnix = nowOffset.ToUnixTimeSeconds();
        var startsFuture = ProgressVisibility.IsUnopened(stat, nowUnix);
        // 状态只由显式语义决定：积分达标 ≠ 已完成 ≠ 奖励已领取；历战余响只表达剩余可获取奖励次数，不推断已领取或已完成。
        var presentation = ProgressStatusPresenter.Describe(stat, isEvent, startsFuture);
        Color ToneColor(ProgressTone tone) => tone switch
        {
            ProgressTone.Success => Palette.Success,
            ProgressTone.Accent => Palette.Accent,
            ProgressTone.Muted => Palette.Text3,
            _ => Palette.Text2,
        };
        var rightText = presentation.RightText;
        if (!string.IsNullOrWhiteSpace(rightText))
        {
            var right = UiKit.Text(this, rightText, 12f, ToneColor(presentation.TextTone), bold: true, mono: true);
            right.SetLineSpacing(0f, 1.2f);
            right.SetPadding(0, UiKit.Dp(3), 0, 0);
            content.AddView(right, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        // A · 分段打卡轨：仅替换实时信息普通进度行的指示器；状态文案、领奖口径、周期与期限等原样保留。
        var railPlan = ProgressRailPresenter.Build(stat, presentation, isEvent, startsFuture);
        if (railPlan.Visible)
        {
            var animateRail = _animateProgressBarsOnce && _motionEnabled && UiKit.MotionEnabled && !UiKit.LowEndDevice
                              && !_validating && !_infoLoading && !_battleLoading && stat.Current > 0;
            var rail = new ProgressRailView(this, railPlan,
                ProgressRailPresenter.AccessibilityText(stat, presentation, isEvent, startsFuture), animateRail);
            var railHeight = railPlan.Style == ProgressRailStyle.Segmented ? ProgressRailView.SegmentedHeightDp : ProgressRailView.ContinuousHeightDp;
            content.AddView(rail, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(railHeight))
            {
                TopMargin = UiKit.Dp(8),
            });
        }

        var meta = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        meta.SetGravity(GravityFlags.CenterVertical);
        meta.SetPadding(0, UiKit.Dp(7), 0, 0);

        if (!string.IsNullOrWhiteSpace(stat.Period))
        {
            var pill = UiKit.Text(this, stat.Period, 10f, Palette.Text2);
            pill.SetPadding(UiKit.Dp(7), UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2));
            pill.Background = UiKit.RoundRect(Palette.InkAlpha(10), 999, Palette.LineTint(22), 1);
            meta.AddView(pill);
        }

        var activityLike = isEvent || ActivityExpiry.IsActivityLike(stat);
        var deadline = ActivityExpiry.Evaluate(stat, nowOffset);

        if (activityLike && !startsFuture)
        {
            if (deadline.Urgency == ActivityUrgency.Unknown)
            {
                var unknownPill = UiKit.Text(this, "未提供结束时间", 10f, Palette.Text3);
                unknownPill.SetPadding(UiKit.Dp(7), UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2));
                unknownPill.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(18), 1);
                var unknownLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = meta.ChildCount > 0 ? UiKit.Dp(6) : 0,
                };
                meta.AddView(unknownPill, unknownLp);
            }
            else if (deadline.IsSoon || deadline.Urgency == ActivityUrgency.Expired)
            {
                var color = deadline.Urgency == ActivityUrgency.Expired ? Palette.Text3 : Palette.Warning;
                var urgencyPill = UiKit.Text(this, deadline.Label, 10f, color, bold: deadline.IsSoon);
                urgencyPill.SetPadding(UiKit.Dp(7), UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2));
                urgencyPill.Background = deadline.Urgency == ActivityUrgency.Expired
                    ? UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(18), 1)
                    : UiKit.RoundRect(Palette.Alpha(Palette.Warning, 0.14f), 999, Palette.Alpha(Palette.Warning, 0.35f), 1);
                var urgencyLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = meta.ChildCount > 0 ? UiKit.Dp(6) : 0,
                };
                meta.AddView(urgencyPill, urgencyLp);
            }
        }
        if (meta.ChildCount > 0)
            content.AddView(meta);

        var detailParts = new List<string>();
        void AddDetailPart(string part)
        {
            if (string.IsNullOrWhiteSpace(part))
                return;
            // 去重：同一状态文案（如「已完成」「已领取」）不能因为平台 Detail 与状态字段同时给出而重复出现。
            if (detailParts.Any(existing => existing.Contains(part, StringComparison.Ordinal)))
                return;
            if (detailParts.Any(existing => part.Contains(existing, StringComparison.Ordinal)))
                detailParts.RemoveAll(existing => part.Contains(existing, StringComparison.Ordinal));
            detailParts.Add(part);
        }

        AddDetailPart(UserCopy.ProgressDetail(stat, nowOffset));
        AddDetailPart(presentation.DetailSuffix);
        if (startsFuture)
        {
            if (stat.StartTimestamp > 0)
                AddDetailPart("开放 " + UserTime.Format(stat.StartTimestamp, nowOffset));
        }
        else if (isEvent && stat.EndTimestamp > 0)
        {
            if (deadline.Urgency == ActivityUrgency.Expired)
                AddDetailPart("已结束");
            else
                AddDetailPart("剩余 " + InfoText.Duration(deadline.RemainingSeconds));
        }
        else if (isEvent && stat.EndTimestamp <= 0 && stat.StartTimestamp > 0)
        {
            AddDetailPart("进行中");
        }

        if (detailParts.Count > 0)
        {
            var urgent = activityLike && deadline.IsSoon;
            var detailColor = urgent ? Palette.Warning
                : activityLike && deadline.Urgency == ActivityUrgency.Expired ? Palette.Text4
                : Palette.Text3;
            // 明细独立成段并自然换行：不再挂在徽标横排尾部被 Ellipsize 截掉。
            foreach (var part in detailParts)
            {
                var detail = UiKit.Text(this, part, 11.5f, detailColor);
                detail.SetLineSpacing(0f, 1.26f);
                detail.SetPadding(0, UiKit.Dp(4), 0, 0);
                content.AddView(detail, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
        }

        top.AddView(content, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row.AddView(top);
        return row;
    }

    private static int? LocalActivityIconRes(string? iconKey) => iconKey switch
    {
        "gi_daily" => Resource.Drawable.act_gi_daily,
        "gi_weekly" => Resource.Drawable.act_gi_weekly,
        "gi_expedition" => Resource.Drawable.act_gi_expedition,
        "gi_abyss" => Resource.Drawable.act_gi_abyss,
        "gi_rolecombat" => Resource.Drawable.act_gi_rolecombat,
        "hsr_simulated" => Resource.Drawable.act_hsr_simulated,
        "hsr_divergent" => Resource.Drawable.act_hsr_divergent,
        "hsr_moc" => Resource.Drawable.act_hsr_moc,
        "hsr_pf" => Resource.Drawable.act_hsr_pf,
        "hsr_apc" => Resource.Drawable.act_hsr_apc,
        "hsr_daily" => Resource.Drawable.act_hsr_daily,
        "hsr_peak" => Resource.Drawable.act_hsr_peak,
        "hsr_cocoon" => Resource.Drawable.act_hsr_cocoon,
        "hsr_assignment" => Resource.Drawable.act_hsr_assignment,
        "zzz_survey" => Resource.Drawable.act_zzz_survey,
        "zzz_fund" => Resource.Drawable.act_zzz_fund,
        "ww_active" => Resource.Drawable.act_ww_active,
        "ww_tower" => Resource.Drawable.act_ww_tower,
        "ww_weekly" => Resource.Drawable.act_ww_weekly,
        "ww_battlepass" => Resource.Drawable.act_ww_battlepass,
        "ak_annihilate" => Resource.Drawable.act_ak_annihilate,
        "ak_stronghold" => Resource.Drawable.act_ak_stronghold,
        "bh3_elysian" => Resource.Drawable.act_bh3_elysian,
        _ => null,
    };

    /// <summary>v3.6.03：实时资源主卡改用专属「凝露」液面槽；深渊成绩另用 BattleProgressView，普通进度行仍是带分段/语义的 ProgressRailView。</summary>
    private ResourceGaugeView BuildResourceGauge(int current, int max, Color color)
    {
        var safeMax = Math.Max(1, max);
        var progress = new ResourceGaugeView(this, color) { Max = safeMax };
        progress.Progress = Math.Clamp(current, 0, safeMax);
        // 一次性补间仍只驱动真实 Progress，绘制层不自行编造填充；低端机/后续增量更新直接显示终值。
        if (_animateProgressBarsOnce && _motionEnabled && UiKit.MotionEnabled && !UiKit.LowEndDevice
            && !_validating && !_infoLoading && !_battleLoading && current > 0)
        {
            var anim = global::Android.Animation.ValueAnimator.OfInt(0, progress.Progress);
            anim.SetDuration(420);
            anim.SetInterpolator(new global::Android.Views.Animations.DecelerateInterpolator(1.8f));
            anim.Update += (_, e) => progress.Progress = (int)(e.Animation?.AnimatedValue ?? progress.Progress);
            anim.AnimationEnd += (_, _) => AnimatorUtil.CancelAndDispose(anim);
            AnimatorUtil.Start(anim);
        }

        return progress;
    }

    private static string RoleSubtitle(GameInfoSnapshot snapshot)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(snapshot.RoleName))
            parts.Add(snapshot.RoleName.Trim());
        if (!string.IsNullOrWhiteSpace(snapshot.Server) && snapshot.Server.Length <= 12 &&
            !string.Equals(snapshot.Server, snapshot.Uid, StringComparison.Ordinal))
            parts.Add(snapshot.Server.Trim());
        if (parts.Count == 0 && !string.IsNullOrWhiteSpace(snapshot.Uid))
            parts.Add("UID " + snapshot.Uid);
        return string.Join(" · ", parts);
    }
}
