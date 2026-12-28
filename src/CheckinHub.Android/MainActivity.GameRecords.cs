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
using Path = System.IO.Path;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private BattleRecordService? _battleService;
    private readonly List<BattleRecordSnapshot> _battleSnapshots = new();
    private bool _battleLoading;
    private DateTimeOffset? _battleLoadedAt;
    private CancellationTokenSource? _battleCts;
    private int _battleGeneration;
    private static readonly TimeSpan BattleCacheWindow = TimeSpan.FromMinutes(10);

    private void EnsureGameRecordServices()
    {
        if (_battleService == null)
            _battleService = new BattleRecordService(_registry);
    }

    /// <summary>战绩只由此处的手动刷新入口触发；没有启动/切页/回前台/资源完成后的自动连锁刷新。</summary>
    private async Task LoadBattleRecordsAsync(bool force = true, bool silent = false)
    {
        EnsureGameRecordServices();
        if (_battleLoading)
            return;
        // 只读取已勾选账号中的已勾选角色；克隆快照不改变原账号的勾选状态。
        var accounts = AccountRefreshScope.Select(_profile.Accounts);
        if (accounts.Count == 0)
        {
            _battleSnapshots.Clear();
            _battleLoadedAt = null;
            return;
        }

        if (!force && _battleLoadedAt.HasValue && DateTimeOffset.Now - _battleLoadedAt.Value < BattleCacheWindow)
            return;

        _battleLoading = true;
        _battleCts?.Dispose();
        _battleCts = new CancellationTokenSource();
        var token = _battleCts.Token;
        var generation = ++_battleGeneration;
        if (!silent)
            SetStatus("正在获取深渊与战绩…");
        SyncAuroraState();
        UpdateStatusBar();
        if (ShouldRenderDataPanels())
            RenderPage();
        _root.PostDelayed(() =>
        {
            if (IsDestroyed || generation != _battleGeneration || !_battleLoading)
                return;
            _networkSlowNotice = "网络较慢，仍在获取深渊与战绩…";
            UpdateSlowStrip();
        }, 2000);

        try
        {
            var results = await _battleService!.QueryAllAsync(accounts, token, snapshots =>
            {
                RunOnUiThread(() =>
                {
                    if (generation != _battleGeneration || IsDestroyed)
                        return;
                    _battleSnapshots.RemoveAll(s => snapshots.Any(p => p.AccountId == s.AccountId));
                    _battleSnapshots.AddRange(snapshots.Select(ToDisplayBattle));
                    _store.Save(_profile);
                    if (ShouldRenderDataPanels())
                        RequestDataPageRender();
                });
            });
            if (generation != _battleGeneration)
                return;
            _battleSnapshots.Clear();
            _battleSnapshots.AddRange(results.Select(ToDisplayBattle));
            SaveContentCache();
            _battleLoadedAt = DateTimeOffset.Now;
            var recordedAt = DateTimeOffset.Now;
            RecordRefreshHealth(ledger => ledger.RecordBattle(results, recordedAt));
            _store.Save(_profile);
            if (!silent)
            {
                var usable = _battleSnapshots.Count(s => s.HasAnyData);
                SetStatus(usable > 0
                    ? $"战绩已更新：{usable} 个角色 · {DateTime.Now:HH:mm}"
                    : "暂时无法获取战绩数据");
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _battleGeneration && !silent)
                SetStatus(UserCopy.Error(ex.Message));
        }
        finally
        {
            if (generation == _battleGeneration)
            {
                _battleLoading = false;
                SyncAuroraState();
                UpdateStatusBar();
                if (!_infoLoading && _networkSlowNotice != null)
                {
                    _networkSlowNotice = null;
                    UpdateSlowStrip();
                }
                if (ShouldRenderDataPanels())
                    RequestDataPageRender();
            }
        }
    }

    // ---------------- 深渊与战绩面板 ----------------

    private View? BuildBattlePanel(Community? community = null, string? collapseKey = null)
    {
        EnsureGameRecordServices();
        if (community == Community.Netease)
            return null;
        if (!HasSelectedRoles(community))
            return null;
        var snapshots = SelectedBattleSnapshots(community);

        var key = collapseKey ?? (community.HasValue ? ScopePrefix(community) + "battle" : "battle");
        var panel = UiKit.GlassPanel(this);
        var usable = snapshots.Count(s => s.HasAnyData);
        var trailing = new List<View>();
        if (_battleLoading)
        {
            var spinner = new SpinnerView(this);
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14));
            trailing.Add(spinner);
        }
        else if (_battleLoadedAt.HasValue)
        {
            var time = UiKit.Text(this, _battleLoadedAt.Value.LocalDateTime.ToString("HH:mm"), 10f, Palette.Text3, mono: true);
            trailing.Add(time);
        }
        var refresh = new AuroraButton(this, "刷新", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        refresh.Enabled = !_battleLoading && !IsBusy;
        refresh.Click += (_, _) => _ = LoadBattleRecordsAsync(force: true);
        trailing.Add(refresh);

        var head = BuildSectionHeader("深渊与战绩", Resource.Drawable.ic_gamepad, Palette.Info,
            usable > 0 ? $"{usable} 个角色" : null, trailing.ToArray());
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.AddView(head);
        panel.AddView(body);
        RegisterSection(key, panel, head, body, quickNav: community == null);

        // 注册区块后再填 body：读取中/超时/无数据都保留区块，显示失败或空状态行与重试入口。
        if (snapshots.Count == 0)
        {
            body.AddView(_battleLoading
                ? BuildInfoLoadingRow("正在获取深渊与终局战绩…")
                : BuildInfoNoticeRow(
                    _battleLoadedAt.HasValue
                        ? "本次没有读到可显示的战绩，可稍后重试"
                        : "尚未读取深渊与终局战绩，点击重试开始读取（也可点右上角刷新）",
                    showRetry: true,
                    // v3.2 起战绩只由手动刷新读取；空状态里的“重试”必须调用战绩加载器，不能走资源的默认回调。
                    retryAction: () => LoadBattleRecordsAsync(force: true),
                    retryStatus: "正在获取深渊与战绩…",
                    retryAlreadyRunning: () => _battleLoading));
            return panel;
        }

        var freshness = BuildFreshnessNotice(snapshots
            .Where(s => s.HasAnyData || s.IsStale)
            .Select(s => (s.FetchedAt, s.IsStale, s.StaleReason)).ToList());
        if (freshness != null)
            body.AddView(freshness, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = UiKit.Dp(4) });

        var first = true;
        foreach (var snapshot in snapshots)
        {
            if (!first)
                body.AddView(UiKit.Divider(this, Palette.LineTint(16)));
            first = false;
            body.AddView(BuildBattleSection(snapshot));
        }

        return panel;
    }

    // 战绩身份区是真正的两列：左边 48dp 游戏头像，右边一整块竖排基本信息（游戏名、账号/区服、上次读取、异常说明）。
    // 深渊名称、进度条与具体层数/星级属于另一层内容，必须另起在身份区下方，不能再塞进头像右侧的窄列或让头像压在明细上。
    private const int BattleRowInsetDp = 12;
    private const int BattleIconSizeDp = 48;
    private const int BattleIconGapDp = 11;

    private View BuildBattleSection(BattleRecordSnapshot snapshot)
    {
        var section = new LinearLayout(this) { Orientation = Orientation.Vertical };
        section.SetPadding(0, 0, 0, UiKit.Dp(4));

        // v3.6.02：头像一个 View，右侧所有基本信息和时间都是它的兄弟列内容。
        // 以前只有标题在横排 head 里，账号/时间/异常是 section 的后续行，只是用左 padding 假装处于右列，
        // 所以它们实际落在头像下方，头像下半部旁留下空白，看起来始终没有「图标右边放信息」。
        // 现在右列自主决定身份区高度，头像在左列居中对齐整块信息；flushToBounds 保持可见左缘落在 12dp 网格。
        var identity = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        identity.SetGravity(GravityFlags.CenterVertical);
        identity.SetPadding(UiKit.Dp(BattleRowInsetDp), UiKit.Dp(9), UiKit.Dp(BattleRowInsetDp), UiKit.Dp(4));
        identity.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), BattleIconSizeDp, flushToBounds: true),
            new LinearLayout.LayoutParams(UiKit.Dp(BattleIconSizeDp), UiKit.Dp(BattleIconSizeDp)) { RightMargin = UiKit.Dp(BattleIconGapDp) });
        var info = new LinearLayout(this) { Orientation = Orientation.Vertical };
        info.SetGravity(GravityFlags.CenterVertical);
        identity.AddView(info, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var titleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        var title = UiKit.Text(this, snapshot.Game, 14.5f, Palette.Text, bold: true);
        title.SetLineSpacing(0f, 1.22f);
        titleRow.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (snapshot.State != InfoState.Ok && !_battleLoading)
        {
            var retry = UiKit.Text(this, "重试", 10.5f, Palette.Accent, bold: true);
            retry.SetPadding(UiKit.Dp(8), UiKit.Dp(3), UiKit.Dp(4), UiKit.Dp(3));
            retry.Clickable = true;
            retry.Click += (_, _) => _ = LoadBattleRecordsAsync(force: true);
            titleRow.AddView(retry);
        }
        info.AddView(titleRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var subtitle = BattleRoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subLine = BuildUidCopyLine(subtitle, snapshot.Uid, snapshot.Game, 10.5f);
            subLine.SetPadding(0, UiKit.Dp(1), 0, UiKit.Dp(1));
            info.AddView(subLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        var overdue = DateTimeOffset.Now - snapshot.FetchedAt > TimeSpan.FromHours(ReminderPrefs.InfoStaleHours(this));
        var readLine = UiKit.Text(this, LastReadText(snapshot.FetchedAt), 10f, overdue ? Palette.Warning : Palette.Text3, mono: true);
        readLine.SetPadding(0, UiKit.Dp(2), 0, 0);
        info.AddView(readLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        if (!snapshot.HasAnyData && !string.IsNullOrWhiteSpace(snapshot.Error))
        {
            var error = UiKit.Text(this, RefreshFailurePresentation(snapshot.State, snapshot.Error, UserCopy.Error(snapshot.Error)), 10.5f, Palette.Danger);
            error.SetLineSpacing(0, 1.4f);
            error.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(3));
            info.AddView(error, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            section.AddView(identity);
            return section;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Error) && snapshot.State == InfoState.Partial)
        {
            var warn = UiKit.Text(this, RefreshFailurePresentation(snapshot.State, snapshot.Error, UserCopy.Error(snapshot.Error)), 10f, Palette.Warning);
            warn.SetPadding(0, UiKit.Dp(3), 0, 0);
            warn.SetLineSpacing(0, 1.3f);
            info.AddView(warn, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        // 基本信息整体结束后才进入深渊/终局明细：它们横跨整张卡，不再依赖头像列缩进。
        section.AddView(identity);
        foreach (var mode in snapshot.Modes)
            section.AddView(BuildEndgameRow(mode));

        return section;
    }

    private View BuildEndgameRow(EndgameMode mode)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Vertical };
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(6), UiKit.Dp(12), UiKit.Dp(6));
        var now = DateTimeOffset.Now;

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        var label = UiKit.Text(this, mode.Name, 12f, Palette.Text);
        label.Ellipsize = TextUtils.TruncateAt.End;
        top.AddView(label);
        if (!string.IsNullOrWhiteSpace(mode.PeriodName) && mode.HasData)
        {
            var period = UiKit.Text(this, mode.PeriodName, 10f, Palette.Text3);
            period.SetPadding(UiKit.Dp(7), 0, 0, 0);
            period.Ellipsize = TextUtils.TruncateAt.End;
            top.AddView(period, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        else
        {
            top.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
        }

        var rightText = mode.HasData ? FormatEndgameValue(mode) : "暂无记录";
        var right = UiKit.Text(this, rightText, 11f, mode.HasData ? Palette.Accent : Palette.Text3, bold: mode.HasData, mono: true);
        right.SetPadding(UiKit.Dp(8), 0, 0, 0);
        top.AddView(right);
        row.AddView(top);

        if (mode.HasData)
        {
            if (mode.MaxStars > 0)
            {
                var color = mode.Stars >= mode.MaxStars ? Palette.Success : Palette.Accent;
                var progress = BuildBattleProgress(mode.Stars, mode.MaxStars, color);
                row.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(8))
                {
                    TopMargin = UiKit.Dp(7),
                });
            }
            else if (mode.MaxScore > 0)
            {
                var color = mode.Score >= mode.MaxScore ? Palette.Success : Palette.Accent;
                var progress = BuildBattleProgress(mode.Score, mode.MaxScore, color);
                row.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(8))
                {
                    TopMargin = UiKit.Dp(7),
                });
            }

            var meta = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            meta.SetGravity(GravityFlags.CenterVertical);
            meta.SetPadding(0, UiKit.Dp(5), 0, 0);
            if (mode.EndTimestamp > 0)
            {
                var deadline = ActivityExpiry.Evaluate(mode.EndTimestamp, now);
                if (deadline.IsSoon || deadline.Urgency == ActivityUrgency.Expired)
                {
                    var color = deadline.Urgency == ActivityUrgency.Expired ? Palette.Text3 : Palette.Warning;
                    var pill = UiKit.Text(this, deadline.Label, 9.5f, color, bold: deadline.IsSoon);
                    pill.SetPadding(UiKit.Dp(6), UiKit.Dp(1), UiKit.Dp(6), UiKit.Dp(1));
                    pill.Background = deadline.IsSoon
                        ? UiKit.RoundRect(Palette.Alpha(Palette.Warning, 0.14f), 999, Palette.Alpha(Palette.Warning, 0.35f), 1)
                        : UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(18), 1);
                    meta.AddView(pill);
                }
            }

            var detailParts = new List<string>();
            var modeDetail = UserCopy.ProgressDetail(mode.Detail, now);
            if (!string.IsNullOrWhiteSpace(modeDetail))
                detailParts.Add(modeDetail);
            if (mode.EndTimestamp > 0)
            {
                var deadline = ActivityExpiry.Evaluate(mode.EndTimestamp, now);
                detailParts.Add(deadline.Urgency == ActivityUrgency.Expired
                    ? "已结束"
                    : "剩余 " + InfoText.Duration(deadline.RemainingSeconds));
                if (detailParts.Count > 0)
                {
                    var detailColor = deadline.IsSoon ? Palette.Warning
                        : deadline.Urgency == ActivityUrgency.Expired ? Palette.Text4 : Palette.Text3;
                    var detail = UiKit.Text(this, string.Join(" · ", detailParts), 10.5f, detailColor);
                    detail.SetPadding(meta.ChildCount > 0 ? UiKit.Dp(7) : 0, 0, 0, 0);
                    detail.Ellipsize = TextUtils.TruncateAt.End;
                    meta.AddView(detail, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                }
            }
            else if (detailParts.Count > 0)
            {
                var detail = UiKit.Text(this, string.Join(" · ", detailParts), 10.5f, Palette.Text3);
                detail.SetPadding(meta.ChildCount > 0 ? UiKit.Dp(7) : 0, 0, 0, 0);
                detail.Ellipsize = TextUtils.TruncateAt.End;
                meta.AddView(detail, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            }

            if (meta.ChildCount > 0)
                row.AddView(meta);
        }
        else if (!string.IsNullOrWhiteSpace(mode.EmptyText))
        {
            var empty = UiKit.Text(this, mode.EmptyText, 10.5f, Palette.Text3);
            empty.SetPadding(0, UiKit.Dp(5), 0, 0);
            empty.SetLineSpacing(0, 1.35f);
            row.AddView(empty);
        }

        return row;
    }

    /// <summary>v3.6.03：深渊/终局成绩专用「玉釉」条，只服务达成度，不复用资源、抽卡、签到或下载的视觉。</summary>
    private BattleProgressView BuildBattleProgress(int current, int max, Color color)
    {
        var safeMax = Math.Max(1, max);
        var progress = new BattleProgressView(this, color) { Max = safeMax };
        progress.Progress = Math.Clamp(current, 0, safeMax);
        // 原指标的一次性补间仍只驱动真实 Progress；低端机/后续增量更新直接显示终值。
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

    private static string FormatEndgameValue(EndgameMode mode)
    {
        if (mode.MaxStars > 0)
            return $"{mode.Stars}/{mode.MaxStars} 星";
        if (mode.MaxScore > 0)
            return $"{mode.Score}/{mode.MaxScore}";
        if (mode.Score > 0)
            return $"积分 {mode.Score}";
        if (mode.Stars > 0)
            return $"{mode.Stars} 星";
        return "已记录";
    }

    private static string BattleRoleSubtitle(BattleRecordSnapshot snapshot)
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
