using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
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

    private GachaService? _gachaService;
    private string _gachaGame = "genshin";
    private string _gachaLinkInput = string.Empty;
    private bool _gachaFetching;
    private string _gachaMessage = string.Empty;
    private bool _gachaMessageError;
    private CancellationTokenSource? _gachaCts;
    private int _gachaGeneration;

    private void EnsureGameRecordServices()
    {
        if (_battleService == null)
            _battleService = new BattleRecordService(_registry);
        if (_gachaService == null)
        {
            var dir = Path.Combine(FilesDir?.AbsolutePath ?? CacheDir?.AbsolutePath ?? ".", "gacha");
            _gachaService = new GachaService(new GachaRecordStore(dir));
        }
    }

    private async Task LoadBattleRecordsAsync(bool force, bool silent = false)
    {
        EnsureGameRecordServices();
        if (_battleLoading)
            return;
        var accounts = _profile.Accounts.ToList();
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
            SetStatus("正在读取深渊与战绩…");
        if (_page == AppPage.Overview)
            RenderPage();

        try
        {
            var results = await _battleService!.QueryAllAsync(accounts, token, snapshots =>
            {
                RunOnUiThread(() =>
                {
                    if (generation != _battleGeneration || IsDestroyed)
                        return;
                    _battleSnapshots.RemoveAll(s => snapshots.Any(p => p.AccountId == s.AccountId));
                    _battleSnapshots.AddRange(snapshots);
                    _store.Save(_profile);
                    if (_page == AppPage.Overview)
                        RenderPage();
                });
            });
            if (generation != _battleGeneration)
                return;
            _battleSnapshots.Clear();
            _battleSnapshots.AddRange(results);
            _battleLoadedAt = DateTimeOffset.Now;
            _store.Save(_profile);
            if (!silent)
            {
                var usable = _battleSnapshots.Count(s => s.HasAnyData);
                SetStatus(usable > 0
                    ? $"战绩已更新：{usable} 个角色 · {DateTime.Now:HH:mm:ss}"
                    : "未读取到可用战绩数据");
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _battleGeneration && !silent)
                SetStatus("读取战绩失败：" + ex.Message);
        }
        finally
        {
            if (generation == _battleGeneration)
            {
                _battleLoading = false;
                if (_page == AppPage.Overview)
                    RenderPage();
            }
        }
    }

    // ---------------- 深渊与战绩面板 ----------------

    private View? BuildBattlePanel()
    {
        EnsureGameRecordServices();
        var snapshots = SelectedBattleSnapshots();
        if (!_battleLoading && snapshots.Count == 0)
            return null;
        if (!_battleLoading && !HasSelectedRoles())
            return null;

        var panel = UiKit.GlassPanel(this);
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(10), UiKit.Dp(8));
        head.AddView(UiKit.Text(this, "深渊与战绩", 12.5f, Palette.Text, bold: true));
        var usable = snapshots.Count(s => s.HasAnyData);
        if (usable > 0)
        {
            var pill = UiKit.Text(this, $"{usable} 个角色", 9.5f, Palette.Text3, mono: true);
            pill.SetPadding(UiKit.Dp(7), UiKit.Dp(1), UiKit.Dp(7), UiKit.Dp(1));
            pill.Background = UiKit.RoundRect(Palette.InkAlpha(13), 999, Palette.Line, 1);
            head.AddView(pill, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
            {
                LeftMargin = UiKit.Dp(7),
            });
        }
        head.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
        if (_battleLoading)
        {
            var spinner = new SpinnerView(this);
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(11), UiKit.Dp(11)) { RightMargin = UiKit.Dp(6) };
            head.AddView(spinner);
        }
        else if (_battleLoadedAt.HasValue)
        {
            var time = UiKit.Text(this, _battleLoadedAt.Value.LocalDateTime.ToString("HH:mm"), 10f, Palette.Text3, mono: true);
            time.SetPadding(0, 0, UiKit.Dp(6), 0);
            head.AddView(time);
        }
        var refresh = new AuroraButton(this, "刷新", Resource.Drawable.ic_refresh, ButtonKind.Ghost, small: true);
        refresh.Enabled = !_battleLoading && !IsBusy;
        refresh.Click += (_, _) => _ = LoadBattleRecordsAsync(force: true);
        head.AddView(refresh, new LinearLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(30)));
        panel.AddView(head);

        if (_battleLoading && snapshots.Count == 0)
        {
            if (!HasSelectedRoles())
                return null;
            panel.AddView(BuildInfoLoadingRow("正在读取深渊 / 终局战绩…"));
            return panel;
        }

        var first = true;
        foreach (var snapshot in snapshots)
        {
            if (!first)
                panel.AddView(UiKit.Divider(this, Palette.LineTint(16)));
            first = false;
            panel.AddView(BuildBattleSection(snapshot));
        }

        return panel;
    }

    private View BuildBattleSection(BattleRecordSnapshot snapshot)
    {
        var section = new LinearLayout(this) { Orientation = Orientation.Vertical };
        section.SetPadding(0, 0, 0, UiKit.Dp(4));

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(9), UiKit.Dp(12), UiKit.Dp(4));
        head.AddView(new GameIconView(this, GameCatalog.IconKeyFor(snapshot.Game, snapshot.GameKey), 17));
        var title = UiKit.Text(this, snapshot.Game, 12f, Palette.Text, bold: true);
        title.SetPadding(UiKit.Dp(6), 0, 0, 0);
        head.AddView(title);
        var subtitle = BattleRoleSubtitle(snapshot);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = UiKit.Text(this, subtitle, 10f, Palette.Text3);
            sub.SetPadding(UiKit.Dp(6), 0, 0, 0);
            sub.Ellipsize = TextUtils.TruncateAt.End;
            head.AddView(sub, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        }
        else
        {
            head.AddView(new View(this), new LinearLayout.LayoutParams(0, 1, 1f));
        }
        if (snapshot.State != InfoState.Ok && !_battleLoading)
        {
            var retry = UiKit.Text(this, "重试", 10.5f, Palette.Accent, bold: true);
            retry.SetPadding(UiKit.Dp(8), UiKit.Dp(3), UiKit.Dp(4), UiKit.Dp(3));
            retry.Clickable = true;
            retry.Click += (_, _) => _ = LoadBattleRecordsAsync(force: true);
            head.AddView(retry);
        }
        section.AddView(head);

        if (!snapshot.HasAnyData && !string.IsNullOrWhiteSpace(snapshot.Error))
        {
            var error = UiKit.Text(this, snapshot.Error, 10.5f, Palette.Danger);
            error.SetLineSpacing(0, 1.4f);
            error.SetPadding(UiKit.Dp(35), UiKit.Dp(2), UiKit.Dp(12), UiKit.Dp(6));
            section.AddView(error);
            return section;
        }

        if (!string.IsNullOrWhiteSpace(snapshot.Error) && snapshot.State == InfoState.Partial)
        {
            var warn = UiKit.Text(this, snapshot.Error, 10f, Palette.Warning);
            warn.SetPadding(UiKit.Dp(35), UiKit.Dp(1), UiKit.Dp(12), UiKit.Dp(3));
            warn.SetLineSpacing(0, 1.3f);
            section.AddView(warn);
        }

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
                var progress = BuildInfoProgress(mode.Stars, mode.MaxStars, color);
                row.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(4))
                {
                    TopMargin = UiKit.Dp(6),
                });
            }
            else if (mode.MaxScore > 0)
            {
                var color = mode.Score >= mode.MaxScore ? Palette.Success : Palette.Accent;
                var progress = BuildInfoProgress(mode.Score, mode.MaxScore, color);
                row.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(4))
                {
                    TopMargin = UiKit.Dp(6),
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
            if (!string.IsNullOrWhiteSpace(mode.Detail))
                detailParts.Add(mode.Detail);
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

    // ---------------- 抽卡分析面板 ----------------

    private View? BuildGachaPanel()
    {
        EnsureGameRecordServices();
        var selectedGames = SelectedGachaGameKeys();
        if (selectedGames.Count == 0)
            return null;
        if (!selectedGames.Contains(_gachaGame))
            _gachaGame = GachaGameCatalog.GameKeys.First(selectedGames.Contains);
        var rule = GachaGameCatalog.Get(_gachaGame) ?? GachaGameCatalog.Get("genshin")!;
        var panel = UiKit.GlassPanel(this);

        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(6));
        head.AddView(UiKit.Text(this, "抽卡分析", 12.5f, Palette.Text, bold: true));
        var tip = UiKit.Text(this, "本地统计 · UID / 记录仅保存在本机", 9.5f, Palette.Text3);
        tip.SetPadding(UiKit.Dp(7), UiKit.Dp(1), UiKit.Dp(7), UiKit.Dp(1));
        tip.Background = UiKit.RoundRect(Palette.InkAlpha(8), 999, Palette.LineTint(18), 1);
        head.AddView(tip);
        panel.AddView(head);

        var chips = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        chips.SetPadding(UiKit.Dp(10), UiKit.Dp(2), UiKit.Dp(10), UiKit.Dp(4));
        foreach (var gameKey in GachaGameCatalog.GameKeys)
        {
            if (!selectedGames.Contains(gameKey))
                continue;
            var gameRule = GachaGameCatalog.Get(gameKey);
            if (gameRule == null)
                continue;
            var key = gameKey;
            var chip = BuildFilterChipSmall(gameRule.DisplayName, _gachaGame == key, () =>
            {
                if (_gachaFetching)
                    return;
                _gachaGame = key;
                _gachaMessage = string.Empty;
                _gachaMessageError = false;
                RenderPage();
            });
            if (chips.ChildCount > 0)
            {
                var lp = (LinearLayout.LayoutParams)chip.LayoutParameters;
                lp.LeftMargin = UiKit.Dp(6);
                chip.LayoutParameters = lp;
            }
            chips.AddView(chip);
        }
        panel.AddView(chips);

        var inputRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        inputRow.SetGravity(GravityFlags.CenterVertical);
        inputRow.SetPadding(UiKit.Dp(10), UiKit.Dp(4), UiKit.Dp(10), UiKit.Dp(2));
        var input = new EditText(this)
        {
            Hint = rule.AuthKind == "wuwa" ? "粘贴唤取记录分享链接（含 record_id / player_id）" : "粘贴抽卡记录分享链接（含 authkey）",
            Text = _gachaLinkInput,
            TextSize = 11.5f,
            InputType = InputTypes.ClassText | InputTypes.TextFlagNoSuggestions,
        };
        input.SetTextColor(Palette.Text);
        input.SetHintTextColor(Palette.Text4);
        input.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
        input.Background = UiKit.RoundRect(Palette.InkAlpha(8), 10, Palette.LineTint(22), 1);
        input.SetSingleLine(false);
        input.SetMaxLines(3);
        input.TextChanged += (_, e) => _gachaLinkInput = e.Text?.ToString() ?? string.Empty;
        inputRow.AddView(input, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var fetchButton = new AuroraButton(this, _gachaFetching ? "读取中" : "拉取分析",
            Resource.Drawable.ic_refresh, ButtonKind.Primary, small: true);
        fetchButton.Enabled = !_gachaFetching;
        fetchButton.Click += (_, _) => _ = FetchGachaAsync();
        var fetchLp = new LinearLayout.LayoutParams(UiKit.Dp(88), UiKit.Dp(36)) { LeftMargin = UiKit.Dp(8) };
        inputRow.AddView(fetchButton, fetchLp);
        panel.AddView(inputRow);

        var hint = UiKit.Text(this,
            rule.AuthHint + (rule.AuthKind == "wuwa"
                ? "；记录保存在本机，链接过期不影响已拉取记录。"
                : "；authkey 约 24 小时过期，仅拉取时使用、不保存到本地。"),
            10f, Palette.Text3);
        hint.SetLineSpacing(0, 1.4f);
        hint.SetPadding(UiKit.Dp(12), UiKit.Dp(2), UiKit.Dp(12), UiKit.Dp(6));
        panel.AddView(hint);

        if (_gachaFetching)
        {
            panel.AddView(BuildInfoLoadingRow("正在读取抽卡记录，请稍候…"));
        }

        if (!string.IsNullOrWhiteSpace(_gachaMessage))
        {
            var msg = UiKit.Text(this, _gachaMessage, 10.5f, _gachaMessageError ? Palette.Danger : Palette.Text2);
            msg.SetLineSpacing(0, 1.4f);
            msg.SetPadding(UiKit.Dp(12), UiKit.Dp(2), UiKit.Dp(12), UiKit.Dp(6));
            panel.AddView(msg);
        }

        var summary = _gachaService!.LoadLatestSummary(_gachaGame);
        if (summary != null && summary.Pools.Count > 0)
        {
            panel.AddView(UiKit.Divider(this, Palette.LineTint(16)));
            var topLabel = summary.TopRank == 4 ? "S" : "金";
            var info = $"UID {summary.Uid} · 更新 {summary.UpdatedAt.LocalDateTime:MM-dd HH:mm} · 共 {summary.TotalPulls} 抽";
            var infoView = UiKit.Text(this, info, 10.5f, Palette.Text3, mono: true);
            infoView.SetPadding(UiKit.Dp(12), UiKit.Dp(7), UiKit.Dp(12), UiKit.Dp(3));
            panel.AddView(infoView);

            foreach (var pool in summary.Pools)
                panel.AddView(BuildGachaPoolCard(pool, topLabel));
        }
        else if (!_gachaFetching && string.IsNullOrWhiteSpace(_gachaMessage))
        {
            var empty = UiKit.Text(this, "还没有本地抽卡记录。粘贴上方分享链接并点击「拉取分析」后，会按卡池统计保底、出金率与平均抽数。", 10.5f, Palette.Text3);
            empty.SetLineSpacing(0, 1.45f);
            empty.SetPadding(UiKit.Dp(12), UiKit.Dp(4), UiKit.Dp(12), UiKit.Dp(12));
            panel.AddView(empty);
        }

        return panel;
    }

    private View BuildGachaPoolCard(GachaPoolStats pool, string topLabel)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetPadding(UiKit.Dp(12), UiKit.Dp(8), UiKit.Dp(12), UiKit.Dp(10));

        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        var label = UiKit.Text(this, pool.Label, 12f, Palette.Text, bold: true);
        label.Ellipsize = TextUtils.TruncateAt.End;
        top.AddView(label, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        var summary = $"{pool.TopCount} {topLabel} · {pool.TopRate:0.00}% · 均 {pool.AverageTop:0.0} 抽";
        var stats = UiKit.Text(this, summary, 10.5f, Palette.Text2, bold: true, mono: true);
        stats.SetPadding(UiKit.Dp(8), 0, 0, 0);
        top.AddView(stats);
        card.AddView(top);

        var subText = pool.HardPity > 0
            ? $"已垫 {pool.CurrentPity}/{pool.HardPity} 保底 · 四星 {pool.FourCount} · 共 {pool.Total} 抽"
            : $"已垫 {pool.CurrentPity} 抽 · 四星 {pool.FourCount} · 共 {pool.Total} 抽";
        var sub = UiKit.Text(this, subText, 10.5f, Palette.Text3);
        sub.SetPadding(0, UiKit.Dp(4), 0, 0);
        card.AddView(sub);

        if (pool.HardPity > 0)
        {
            var nearPity = pool.CurrentPity >= pool.HardPity - 10;
            var progress = BuildInfoProgress(pool.CurrentPity, pool.HardPity, nearPity ? Palette.Warning : Palette.Accent);
            card.AddView(progress, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(4))
            {
                TopMargin = UiKit.Dp(6),
            });
        }

        if (pool.FiveStars.Count == 0)
        {
            var none = UiKit.Text(this, "暂无出金记录", 10f, Palette.Text3);
            none.SetPadding(0, UiKit.Dp(6), 0, 0);
            card.AddView(none);
        }
        else
        {
            var recent = pool.FiveStars.Take(5).ToList();
            var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
            list.SetPadding(0, UiKit.Dp(5), 0, 0);
            foreach (var gold in recent)
            {
                var line = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                line.SetPadding(0, UiKit.Dp(2), 0, UiKit.Dp(2));
                var name = UiKit.Text(this, "· " + gold.Name, 10.5f, Palette.Text);
                name.Ellipsize = TextUtils.TruncateAt.End;
                line.AddView(name, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                var detail = UiKit.Text(this, $"第 {gold.Pity} 抽 · {gold.Time}", 10f, Palette.Text3, mono: true);
                detail.SetPadding(UiKit.Dp(6), 0, 0, 0);
                line.AddView(detail);
                list.AddView(line);
            }
            card.AddView(list);
            if (pool.FiveStars.Count > recent.Count)
            {
                var more = UiKit.Text(this, $"另有 {pool.FiveStars.Count - recent.Count} 条出金记录未展示", 10f, Palette.Text4);
                more.SetPadding(0, UiKit.Dp(3), 0, 0);
                card.AddView(more);
            }
        }

        return card;
    }

    private async Task FetchGachaAsync()
    {
        if (_gachaFetching)
            return;
        EnsureGameRecordServices();
        var rule = GachaGameCatalog.Get(_gachaGame);
        if (rule == null)
            return;

        var input = _gachaLinkInput.Trim();
        if (input.Length == 0)
        {
            _gachaMessage = rule.AuthHint;
            _gachaMessageError = true;
            RenderPage();
            return;
        }

        _gachaFetching = true;
        _gachaMessage = "正在读取抽卡记录…";
        _gachaMessageError = false;
        _gachaCts?.Dispose();
        _gachaCts = new CancellationTokenSource();
        var token = _gachaCts.Token;
        var generation = ++_gachaGeneration;
        var gameKey = _gachaGame;
        RenderPage();

        try
        {
            var result = await _gachaService!.FetchAndUpdateAsync(gameKey, input, token);
            if (generation != _gachaGeneration)
                return;
            _gachaMessage = result.Message;
            _gachaMessageError = result.State is not GachaFetchState.Ok;
            if (result.State == GachaFetchState.Ok)
            {
                _gachaLinkInput = string.Empty;
                UiKit.HideSoftKeyboard(this);
            }
            SetStatus(result.Message);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _gachaGeneration)
            {
                _gachaMessage = "拉取失败：" + ex.Message;
                _gachaMessageError = true;
            }
        }
        finally
        {
            if (generation == _gachaGeneration)
            {
                _gachaFetching = false;
                RenderPage();
            }
        }
    }
}
