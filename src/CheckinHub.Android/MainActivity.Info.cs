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

    /// <summary>总览与各社区页都复用资源/活动/战绩区块；刷新完成后这些页面都需要重绘。</summary>
    private bool ShouldRenderDataPanels() => _page == AppPage.Overview || _pageCommunity.HasValue;

    private bool _dataRenderPending;
    private int _dataRenderVersion;
    private long _lastRenderPageAt;
    private bool _infoRefreshQueued;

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

    private async Task LoadGameInfoAsync(bool force, bool silent = false)
    {
        if (_infoLoading)
        {
            // 正在读取时（例如签到刚结束）要求强制刷新：标记排队，本轮结束后立即再拉一次，避免丢失刷新。
            if (force)
                _infoRefreshQueued = true;
            return;
        }
        var accounts = _profile.Accounts.ToList();
        if (accounts.Count == 0)
        {
            _infoSnapshots.Clear();
            _infoLoadedAt = null;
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
            SetStatus("正在读取游戏内资源与活动…");
        SyncAuroraState();
        UpdateStatusBar();
        if (ShouldRenderDataPanels())
            RequestDataPageRender();
        // LM04/ER02：>2s 仍未完成时显示慢网提示条（不阻塞请求）。
        _root.PostDelayed(() =>
        {
            if (IsDestroyed || generation != _infoGeneration || !_infoLoading)
                return;
            _networkSlowNotice = "网络较慢，仍在读取资源与活动…";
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
                    _infoSnapshots.AddRange(snapshots);
                    _store.Save(_profile);
                    if (ShouldRenderDataPanels())
                        RequestDataPageRender();
                });
            });
            if (generation != _infoGeneration)
                return;
            _infoSnapshots = results.ToList();
            _infoLoadedAt = DateTimeOffset.Now;
            if (_infoSnapshots.Any(s => s.State is InfoState.Ok or InfoState.Partial))
                ReminderPrefs.MarkInfoRefreshSuccess(this);
            _store.Save(_profile);
            var usable = _infoSnapshots.Count(s => s.HasData);
            if (!silent)
                SetStatus(usable > 0
                    ? $"资源与活动已更新：{usable} 个角色 · {DateTime.Now:HH:mm:ss}"
                    : "未读取到游戏内资源与活动");
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _infoGeneration && !silent)
                SetStatus("读取游戏内资源失败：" + ex.Message);
        }
        finally
        {
            if (generation == _infoGeneration)
            {
                _infoLoading = false;
                // 先同步启动战绩刷新（不单独触发重绘），再统一重绘一次，避免「资源完成 + 战绩开始」连续两次整页重建。
                _ = LoadBattleRecordsAsync(force, silent: true, skipInitialRender: true);
                if (ShouldRenderDataPanels())
                    RequestDataPageRender();
                SyncAuroraState();
                UpdateStatusBar();
                if (!_battleLoading && _networkSlowNotice != null)
                {
                    _networkSlowNotice = null;
                    UpdateSlowStrip();
                }
                if (_infoRefreshQueued)
                {
                    _infoRefreshQueued = false;
                    _ = LoadGameInfoAsync(force: true, silent: true);
                }
            }
        }
    }

    private void MaybeAutoRefreshInfo()
    {
        OnAppForegroundForReminders();
        if (_infoLoading || IsBusy)
            return;
        if (_profile.Accounts.Count == 0)
            return;
        if (!AutoRefreshOnResumeEnabled())
            return;
        var cache = InfoCacheWindow;
        if (_infoLoadedAt.HasValue && DateTimeOffset.Now - _infoLoadedAt.Value < cache)
            return;
        var lastSuccess = ReminderPrefs.LastInfoRefreshUnix(this);
        if (lastSuccess > 0 && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - lastSuccess < (long)cache.TotalSeconds)
            return;
        _ = LoadGameInfoAsync(force: false, silent: true);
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
                    : "正在读取各游戏体力和资源…"));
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
                body.AddView(BuildInfoNoticeRow($"读取实时资源失败：{firstError.Error}", showRetry: true));
            }
            else
            {
                body.AddView(BuildInfoNoticeRow("暂未读取到实时资源数据（可能登录态校验超时或接口未返回），可点击重试", showRetry: true));
            }
        }

        return panel;
    }

    private View BuildInfoNoticeRow(string text, bool showRetry)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(14), UiKit.Dp(13), UiKit.Dp(12), UiKit.Dp(13));
        var label = UiKit.Text(this, text, 11.5f, Palette.Text2);
        label.SetLineSpacing(0, 1.35f);
        row.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (showRetry)
            row.AddView(BuildInfoRetryButton("正在重新读取游戏内资源与活动数据…", () => LoadGameInfoAsync(force: true), 90));
        // ER01：错误/空数据行 140ms 淡入；低端机 100ms alpha；关闭瞬时。
        AnimatorUtil.FadeIn(row, 140, 0f, 100);
        return row;
    }

    /// <summary>RF05 重试按钮：原位换文案 + 14dp spinner，不改变宽度；低端/关闭静态 spinner / 瞬时换文案。</summary>
    private AuroraButton BuildInfoRetryButton(string statusText, Func<Task> action, int minWidthDp)
    {
        var retry = new AuroraButton(this, "重试", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        retry.SetMinimumWidth(UiKit.Dp(minWidthDp));
        retry.Click += async (_, _) =>
        {
            if (_infoLoading)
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
        card.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(10));

        var primary = snapshot.Resources.FirstOrDefault(r => r.IsPrimary) ?? snapshot.Resources[0];
        var full = primary.Current.HasValue && primary.Max.HasValue && primary.Max.Value > 0
                   && primary.Current.Value >= primary.Max.Value;
        var primaryColor = full ? Palette.Warning : ResourceAccent(snapshot);

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 26));

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(6), 0);
        var game = UiKit.Text(this, snapshot.Game, 13f, Palette.Text, bold: true);
        game.Ellipsize = TextUtils.TruncateAt.End;
        col.AddView(game);
        var roleText = RoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(roleText))
        {
            var role = UiKit.Text(this, roleText, 10.5f, Palette.Text3);
            role.Ellipsize = TextUtils.TruncateAt.End;
            role.SetPadding(0, UiKit.Dp(2), 0, 0);
            col.AddView(role);
        }

        top.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var primaryCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        primaryCol.SetGravity(GravityFlags.End);
        var label = UiKit.Text(this, primary.Label, 10f, Palette.Text3);
        label.Gravity = GravityFlags.End;
        primaryCol.AddView(label);
        var value = UiKit.Text(this, ResourceValueText(primary), 20f, primaryColor, bold: true, mono: true);
        value.Gravity = GravityFlags.End;
        value.SetPadding(0, UiKit.Dp(1), 0, 0);
        primaryCol.AddView(value);
        top.AddView(primaryCol);
        card.AddView(top);

        if (primary.Current.HasValue && primary.Max.HasValue && primary.Max.Value > 0)
        {
            var progress = BuildInfoProgress(primary.Current.Value, primary.Max.Value, primaryColor);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(5))
            {
                TopMargin = UiKit.Dp(9),
            };
            card.AddView(progress, lp);
        }

        var detailParts = new List<string>();
        if (!primary.Current.HasValue || !primary.Max.HasValue)
            detailParts.Add("未读取到当前数值");
        else if (primary.RecoverSeconds > 0)
            detailParts.Add($"约 {InfoText.Duration(primary.RecoverSeconds)}后回满");
        else if (full)
            detailParts.Add("已回满");
        if (!string.IsNullOrWhiteSpace(primary.Detail))
            detailParts.Add(primary.Detail);
        if (detailParts.Count > 0)
        {
            var detail = UiKit.Text(this, string.Join(" · ", detailParts), 10.5f, full ? Palette.Warning : Palette.Text2);
            detail.SetPadding(0, UiKit.Dp(6), 0, 0);
            card.AddView(detail);
        }

        if (snapshot.Resources.Count > 1)
        {
            var flow = new FlowLayout(this);
            var flowLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                TopMargin = UiKit.Dp(7),
            };
            foreach (var extra in snapshot.Resources.Skip(1))
            {
                var text = $"{extra.Label} {ResourceValueText(extra)}";
                if (!string.IsNullOrWhiteSpace(extra.Detail))
                    text += " · " + extra.Detail;
                else if (extra.RecoverSeconds > 0)
                    text += $" · 约 {InfoText.Duration(extra.RecoverSeconds)}后回满";
                var chip = UiKit.Text(this, text, 10f, Palette.Text2);
                chip.SetPadding(UiKit.Dp(8), UiKit.Dp(3), UiKit.Dp(8), UiKit.Dp(3));
                chip.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(20), 1);
                var lp = new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    RightMargin = UiKit.Dp(5),
                    BottomMargin = UiKit.Dp(4),
                };
                chip.LayoutParameters = lp;
                flow.AddView(chip);
            }

            card.AddView(flow, flowLp);
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Error))
        {
            var error = UiKit.Text(this, snapshot.Error, 10.5f, Palette.Danger);
            error.SetLineSpacing(0, 1.35f);
            error.SetPadding(0, UiKit.Dp(6), 0, 0);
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
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(10));

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 18));
        var titleView = Hierarchy.Truncate(UiKit.Text(this, snapshot.Game, 12.5f, Palette.Text, bold: true));
        titleView.SetPadding(UiKit.Dp(6), 0, UiKit.Dp(6), 0);
        top.AddView(titleView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        top.AddView(BuildInfoRetryButton(
            $"正在重新读取 {snapshot.Community.DisplayName()}（{snapshot.Game}）数据…",
            () => LoadGameInfoAsync(force: true), 78));
        row.AddView(top);

        var subtitle = RoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subLine = Hierarchy.Truncate(UiKit.Text(this, subtitle, 10.5f, Palette.Text2, mono: true));
            subLine.SetPadding(UiKit.Dp(24), UiKit.Dp(2), 0, 0);
            row.AddView(subLine);
        }

        var error = UiKit.Text(this, snapshot.Error, 11f, Palette.Danger);
        error.SetLineSpacing(0, 1.4f);
        error.SetPadding(UiKit.Dp(24), UiKit.Dp(5), 0, 0);
        row.AddView(error);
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
            var deadlines = allStats
                .Where(s => s.EndTimestamp > 0 && !ProgressStatusPresenter.IsFinished(s))
                .Select(s => ActivityExpiry.Evaluate(s, now))
                .ToList();
            var soonCount = deadlines.Count(d => d.IsSoon);
            var todayCount = deadlines.Count(d => d.Urgency == ActivityUrgency.Today);
            var withinDayCount = deadlines.Count(d => d.Urgency == ActivityUrgency.WithinOneDay);
            var withinThreeDaysCount = deadlines.Count(d => d.Urgency == ActivityUrgency.Soon);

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
                        : "正在读取各游戏日常与活动…"));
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
                    body.AddView(BuildInfoNoticeRow("暂未读取到日常 / 活动数据（可能登录态校验超时或接口未返回），可点击重试", showRetry: true));
                }
                return;
            }

            if (soonCount > 0)
            {
                var banner = UiKit.Text(this,
                    $"活动到期提醒：{soonCount} 项即将结束（今天 {todayCount} · 1 天内 {withinDayCount} · 3 天内 {withinThreeDaysCount}）",
                    10.5f, Palette.Warning, bold: true);
                banner.SetPadding(UiKit.Dp(10), UiKit.Dp(6), UiKit.Dp(10), UiKit.Dp(6));
                banner.Background = UiKit.RoundRect(Palette.Alpha(Palette.Warning, 0.12f), 10, Palette.Alpha(Palette.Warning, 0.35f), 1);
                var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = UiKit.Dp(10),
                    RightMargin = UiKit.Dp(10),
                    TopMargin = UiKit.Dp(2),
                    BottomMargin = UiKit.Dp(4),
                };
                body.AddView(banner, lp);
            }

            var filterScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
            filterScroll.SetPadding(UiKit.Dp(8), UiKit.Dp(2), UiKit.Dp(8), UiKit.Dp(2));
            var filterRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            filterRow.SetGravity(GravityFlags.CenterVertical);
            void AddChip(string label, bool active, Action onClick)
            {
                var chip = BuildFilterChipSmall(label, active, onClick);
                if (filterRow.ChildCount > 0)
                {
                    var chipLp = (LinearLayout.LayoutParams)chip.LayoutParameters;
                    chipLp.LeftMargin = UiKit.Dp(6);
                    chip.LayoutParameters = chipLp;
                }
                filterRow.AddView(chip);
            }

            AddChip("全部", !soonOnly && gameFilter.Length == 0, () =>
            {
                SetActivityFilters(community, false, string.Empty);
                RebuildBody();
            });
            AddChip(soonCount > 0 ? $"即将结束 {soonCount}" : "即将结束", soonOnly, () =>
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

            filterScroll.AddView(filterRow, new HorizontalScrollView.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
            body.AddView(filterScroll);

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
                    : "暂未读取到日常 / 活动数据，可点击重试",
                    showRetry: !soonOnly && gameFilter.Length == 0 && !hiddenUnopened));
            // NV03 筛选/数据切换：列表容器 110ms 淡入（不做重排补间、不做逐项移动）。
            AnimatorUtil.FadeIn(body, 110, 0f, 100);
        }

        header.Click += (_, _) =>
        {
            // 点击标题区域也可以展开/折叠，但头部右侧按钮仍各自响应。
            if (_collapsibleSections.TryGetValue(key, out var section) && section.Collapsed)
                ExpandSection(key);
        };

        RebuildBody();
        return panel;
    }

    private bool HasSoonActivity(GameInfoSnapshot snapshot, DateTimeOffset now)
    {
        var unixNow = now.ToUnixTimeSeconds();
        return snapshot.Activities.Any(a => !BannerCatalog.IsBanner(a) && ProgressVisibility.Accepts(a, _showUnopenedActivities, unixNow) && !ProgressStatusPresenter.IsFinished(a) && ActivityExpiry.Evaluate(a, now).IsSoon)
            || snapshot.Events.Any(e => !BannerCatalog.IsBanner(e) && ProgressVisibility.Accepts(e, _showUnopenedActivities, unixNow) && !ProgressStatusPresenter.IsFinished(e) && ActivityExpiry.Evaluate(e, now).IsSoon);
    }

    private View BuildActivitySection(GameInfoSnapshot snapshot, bool soonOnly)
    {
        var section = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var now = DateTimeOffset.Now;

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(4));
        head.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 17));
        var title = UiKit.Text(this, snapshot.Game, 12f, Palette.Text, bold: true);
        title.Ellipsize = TextUtils.TruncateAt.End;
        title.SetPadding(UiKit.Dp(6), 0, 0, 0);
        head.AddView(title);
        head.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
        var subtitle = RoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = Hierarchy.Truncate(UiKit.Text(this, subtitle, 10f, Palette.Text2, mono: false));
            sub.SetPadding(UiKit.Dp(6), 0, 0, 0);
            head.AddView(sub, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));
        }

        section.AddView(head);

        if (snapshot.Community == Community.Netease)
        {
            var note = UiKit.Text(this, "仅网易大神福利任务，不含游戏内体力 / 日常 / 活动", 10f, Palette.Text2);
            note.SetPadding(UiKit.Dp(35), 0, UiKit.Dp(12), UiKit.Dp(4));
            section.AddView(note);
        }

        var unixNow = now.ToUnixTimeSeconds();
        var activities = snapshot.Activities
            .Where(a => !BannerCatalog.IsBanner(a))
            .Where(a => ProgressVisibility.Accepts(a, _showUnopenedActivities, unixNow))
            .Where(a => !soonOnly || (!ProgressStatusPresenter.IsFinished(a) && ActivityExpiry.Evaluate(a, now).IsSoon))
            .OrderBy(a => ActivityExpiry.IsActivityLike(a) ? 1 : 0)
            .ThenBy(a => ActivityExpiry.SortRank(ActivityExpiry.Evaluate(a, now).Urgency))
            .ToList();
        foreach (var activity in activities)
            section.AddView(BuildProgressRow(activity, isEvent: false));

        var events = snapshot.Events
            .Where(e => !BannerCatalog.IsBanner(e))
            .Where(e => ProgressVisibility.Accepts(e, _showUnopenedActivities, unixNow))
            .Where(e => !soonOnly || (!ProgressStatusPresenter.IsFinished(e) && ActivityExpiry.Evaluate(e, now).IsSoon))
            .OrderBy(e =>
            {
                var d = ActivityExpiry.Evaluate(e, now);
                return ActivityExpiry.SortRank(d.Urgency);
            })
            .ThenBy(e =>
            {
                var d = ActivityExpiry.Evaluate(e, now);
                return d.Urgency == ActivityUrgency.Unknown ? 0 : d.RemainingSeconds;
            })
            .ToList();
        if (events.Count > 0)
        {
            var eventHead = UiKit.Text(this, "限时活动", 10f, Palette.Text2, bold: true);
            eventHead.LetterSpacing = 0.08f;
            eventHead.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(2));
            section.AddView(eventHead);
            foreach (var evt in events)
                section.AddView(BuildProgressRow(evt, isEvent: true));
        }

        section.SetPadding(0, 0, 0, UiKit.Dp(4));
        return section;
    }

    private View BuildProgressRow(ProgressStat stat, bool isEvent)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(6), UiKit.Dp(12), UiKit.Dp(6));

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        // 只为有来源的官方图创建视图：活动接口封面优先，本地映射仅指向已核对的真实资源文件。
        // 无图时不添加任何占位 View/间距；ActivityIconView 在下载或解码失败时也会 Gone，不占位也不画色块。
        var iconUrl = (stat.IconUrl ?? string.Empty).Trim();
        var localIconRes = iconUrl.Length == 0 ? LocalActivityIconRes(stat.IconKey) : null;
        if (iconUrl.Length > 0 || localIconRes.HasValue)
        {
            top.AddView(new ActivityIconView(this, iconUrl, 20, localIconRes),
                new LinearLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(20)) { RightMargin = UiKit.Dp(8) });
        }
        var label = UiKit.Text(this, stat.Label, 12f, Palette.Text);
        label.Ellipsize = TextUtils.TruncateAt.End;
        top.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var nowUnix = DateTimeOffset.Now.ToUnixTimeSeconds();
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
            var right = UiKit.Text(this, rightText, 11f, ToneColor(presentation.TextTone), bold: true, mono: true);
            right.SetPadding(UiKit.Dp(8), 0, 0, 0);
            top.AddView(right);
        }

        row.AddView(top);

        if (stat.Max > 0)
        {
            var progress = BuildInfoProgress(stat.Current, stat.Max, ToneColor(presentation.BarTone));
            row.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(4))
            {
                TopMargin = UiKit.Dp(6),
            });
        }

        var meta = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        meta.SetGravity(GravityFlags.CenterVertical);
        meta.SetPadding(0, UiKit.Dp(5), 0, 0);

        if (!string.IsNullOrWhiteSpace(stat.Period))
        {
            var pill = UiKit.Text(this, stat.Period, 9.5f, Palette.Text3);
            pill.SetPadding(UiKit.Dp(6), UiKit.Dp(1), UiKit.Dp(6), UiKit.Dp(1));
            pill.Background = UiKit.RoundRect(Palette.InkAlpha(10), 999, Palette.LineTint(22), 1);
            meta.AddView(pill);
        }

        var nowOffset = DateTimeOffset.Now;
        var activityLike = isEvent || ActivityExpiry.IsActivityLike(stat);
        var deadline = ActivityExpiry.Evaluate(stat, nowOffset);

        if (activityLike && !startsFuture)
        {
            if (deadline.Urgency == ActivityUrgency.Unknown)
            {
                var unknownPill = UiKit.Text(this, "未提供结束时间", 9.5f, Palette.Text3);
                unknownPill.SetPadding(UiKit.Dp(6), UiKit.Dp(1), UiKit.Dp(6), UiKit.Dp(1));
                unknownPill.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(18), 1);
                var unknownLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = meta.ChildCount > 0 ? UiKit.Dp(5) : 0,
                };
                meta.AddView(unknownPill, unknownLp);
            }
            else if (deadline.IsSoon || deadline.Urgency == ActivityUrgency.Expired)
            {
                var color = deadline.Urgency == ActivityUrgency.Expired ? Palette.Text3 : Palette.Warning;
                var urgencyPill = UiKit.Text(this, deadline.Label, 9.5f, color, bold: deadline.IsSoon);
                urgencyPill.SetPadding(UiKit.Dp(6), UiKit.Dp(1), UiKit.Dp(6), UiKit.Dp(1));
                urgencyPill.Background = deadline.Urgency == ActivityUrgency.Expired
                    ? UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(18), 1)
                    : UiKit.RoundRect(Palette.Alpha(Palette.Warning, 0.14f), 999, Palette.Alpha(Palette.Warning, 0.35f), 1);
                var urgencyLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
                {
                    LeftMargin = meta.ChildCount > 0 ? UiKit.Dp(5) : 0,
                };
                meta.AddView(urgencyPill, urgencyLp);
            }
        }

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

        AddDetailPart(stat.Detail);
        AddDetailPart(presentation.DetailSuffix);
        if (startsFuture)
        {
            if (stat.StartTimestamp > 0)
                AddDetailPart("开放 " + InfoText.StartDisplayTime(stat.StartTimestamp));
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
            var detailText = string.Join(" · ", detailParts);
            var urgent = activityLike && deadline.IsSoon;
            var detailColor = urgent ? Palette.Warning
                : activityLike && deadline.Urgency == ActivityUrgency.Expired ? Palette.Text4
                : Palette.Text3;
            var detail = UiKit.Text(this, detailText, 10.5f, detailColor);
            detail.SetPadding(UiKit.Dp(7), 0, 0, 0);
            detail.Ellipsize = TextUtils.TruncateAt.End;
            meta.AddView(detail, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }

        if (meta.ChildCount > 0)
            row.AddView(meta);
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

    private ProgressBar BuildInfoProgress(int current, int max, Color color)
    {
        var safeMax = Math.Max(1, max);
        var progress = new ProgressBar(this, null, global::Android.Resource.Attribute.ProgressBarStyleHorizontal)
        {
            Max = safeMax,
            Indeterminate = false,
        };
        progress.Progress = Math.Clamp(current, 0, safeMax);
        progress.ProgressTintList = ColorStateList.ValueOf(color);
        progress.ProgressBackgroundTintList = ColorStateList.ValueOf(Palette.InkAlpha(18));
        // 进度条过渡只在首次出现时播一次；低端机/后续增量更新直接显示最终数值，不再为每根进度条创建动画器。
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
