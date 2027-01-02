using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

// 星铁路线 A：官方跃迁统计（免游戏、免云游戏）。只复用已保存的米游社登录态与统计凭证，不每次重新登录。
public partial class MainActivity
{
    private HsrWarpStatsStore? _hsrStatsStore;
    private HsrWarpStatsSnapshot? _hsrStatsSnapshot;
    private string _hsrStatsMessage = string.Empty;
    private bool _hsrStatsMessageError;
    private readonly HashSet<string> _hsrStatsExpandedTypes = new(StringComparer.Ordinal);
    // v3.12：星铁统计面板也支持折叠；默认展开保留原有密集信息，可在标题或底部收起。
    private readonly HashSet<string> _hsrStatsCollapsedTypes = new(StringComparer.Ordinal);
    private const int HsrOfficialPageSize = 20;

    private void EnsureHsrStatsStore()
    {
        if (_hsrStatsStore != null) return;
        EnsureGachaUiPreferencesLoaded();
        _hsrStatsStore = new HsrWarpStatsStore(System.IO.Path.Combine(_dataDirectory, "hsr-official-warp"));
        _hsrStatsSnapshot = _hsrStatsStore.LoadLatest();
    }

    private IReadOnlyList<GachaStoredLogin> HsrOfficialStatsCandidates()
        => GachaLoginService.FindHsrOfficialStatsLogins(_profile);

    private void AppendHsrOfficialReadMethods(LinearLayout importPanel, GachaGameRule rule)
    {
        EnsureHsrStatsStore();
        var candidates = HsrOfficialStatsCandidates();
        var button = new AuroraButton(this, "读取五星统计 · 免进游戏", Resource.Drawable.ic_star_filled, ButtonKind.Primary, small: true);
        button.Enabled = !_gachaFetching;
        button.ContentDescription = candidates.Count switch
        {
            0 => "读取五星统计，登录米游社账号",
            1 => "读取五星统计，复用已保存登录，不重新登录",
            _ => $"读取五星统计，选择一个已登录的米游社账号（{candidates.Count} 个）",
        };
        button.Click += (_, _) => { if (!_gachaFetching) StartHsrOfficialFetchFlow(); };
        importPanel.AddView(button, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(10) });

        var statusCopy = candidates.Count switch
        {
            0 => "登录一次并保存后，后续直接读取，不用反复登录。点按上方按钮可用账号密码、手机号、导入 Token 或扫码登录。",
            1 => $"已登录 · {candidates[0].Account.DisplayName} · {candidates[0].Role.Name} · UID {candidates[0].Role.Uid} · 直接读取，无需重新登录",
            _ => $"已登录 {candidates.Count} 个米游社账号 · 点按选择要读取的角色，无需重新登录",
        };
        var status = UiKit.Text(this, statusCopy, 10.5f, Palette.Text2);
        status.SetLineSpacing(0f, 1.38f);
        status.SetPadding(UiKit.Dp(2), UiKit.Dp(6), UiKit.Dp(2), 0);
        importPanel.AddView(status);

        if (candidates.Count == 0)
        {
            var go = new AuroraButton(this, "登录 / 添加米游社账号", Resource.Drawable.ic_log_in, ButtonKind.Secondary, small: true);
            go.Enabled = !_gachaFetching;
            go.Click += (_, _) => { if (!_gachaFetching) ShowAddMethodDialog(Community.MiHoYo, null); };
            importPanel.AddView(go, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(7) });
        }
        else
        {
            var manage = new AuroraButton(this, "查看 / 管理已保存的米游社账号", Resource.Drawable.ic_log_in, ButtonKind.Ghost, small: true);
            manage.Enabled = !_gachaFetching;
            manage.Click += (_, _) => { if (!_gachaFetching) SelectPage(AppPage.MiHoYo); };
            importPanel.AddView(manage, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(38)) { TopMargin = UiKit.Dp(4) });
        }

        var mechanism = UiKit.Text(this, "这里只读取五星记录（是否 UP、该五星垫了多少抽）、当前垫抽与各池统计，不含四星/三星逐抽。首次读取会复用已保存登录，后续直接读取；遇到验证或限流会立即停止，不会反复登录或重试。", 10f, Palette.Text2);
        mechanism.SetLineSpacing(0f, 1.38f);
        mechanism.SetPadding(UiKit.Dp(2), UiKit.Dp(6), UiKit.Dp(2), 0);
        importPanel.AddView(mechanism);

        if (_hsrStatsSnapshot != null)
        {
            var last = _hsrStatsSnapshot.FetchedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
            var view = new AuroraButton(this, $"查看五星统计 · {last} · 五星 {_hsrStatsSnapshot.FiveStarCount} 条", Resource.Drawable.ic_history, ButtonKind.Secondary, small: true);
            view.Enabled = !_gachaFetching;
            view.Click += (_, _) => { if (_gachaFetching) return; _gachaInfoTab = GachaInfoTab.Results; JumpToGachaTop(); };
            importPanel.AddView(view, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)) { TopMargin = UiKit.Dp(6) });
        }
    }

    private void StartHsrOfficialFetchFlow(string? preferUid = null)
    {
        if (_gachaFetching) return;
        var candidates = HsrOfficialStatsCandidates();
        if (!string.IsNullOrWhiteSpace(preferUid))
        {
            var same = candidates.Where(c => c.Role.Uid == preferUid).ToList();
            if (same.Count == 1) { _ = FetchHsrOfficialStatsAsync(same[0]); return; }
            if (same.Count > 1) { ShowHsrOfficialAccountChooser(same); return; }
        }
        if (candidates.Count == 1) { _ = FetchHsrOfficialStatsAsync(candidates[0]); return; }
        if (candidates.Count > 1) { ShowHsrOfficialAccountChooser(candidates); return; }
        // 与账号页「添加账号」共用同一个登录中心：全部方式、保存完整会话、统一拉取角色。
        ShowAddMethodDialog(Community.MiHoYo, null);
    }

    private void ShowHsrOfficialAccountChooser(IReadOnlyList<GachaStoredLogin> candidates)
    {
        OpenModal(card =>
        {
            card.AddView(BuildModalHeader("选择米游社账号", "直接复用已保存登录读取五星统计，无需重新登录", iconRes: Resource.Drawable.ic_star_filled));
            foreach (var candidate in candidates)
            {
                var login = candidate;
                var button = new AuroraButton(this, login.Label, 0, ButtonKind.Secondary, small: true);
                button.Click += (_, _) => { CloseModal(); _ = FetchHsrOfficialStatsAsync(login); };
                card.AddView(button, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(7) });
            }
            var cancel = BuildCancelButton();
            cancel.Click += (_, _) => CloseModal();
            card.AddView(BuildModalFooter(cancel));
        });
    }

    private async Task FetchHsrOfficialStatsAsync(GachaStoredLogin login)
    {
        if (_gachaFetching) return;
        if (_registry.Get(Community.MiHoYo) is not MiHoYoAdapter adapter)
        {
            _gachaMessage = "这里暂无法使用米游社登录状态读取五星统计。";
            _gachaMessageError = true;
            RenderPage();
            return;
        }
        EnsureHsrStatsStore();
        _gachaFetching = true;
        _gachaGame = "hsr";
        _gachaInfoTab = GachaInfoTab.Read;
        _gachaMessage = string.Empty;
        _gachaMessageError = false;
        _gachaProgressText = "正在复用已保存的米游社登录…";
        _gachaCts?.Dispose();
        _gachaCts = new CancellationTokenSource();
        var token = _gachaCts.Token;
        var generation = ++_gachaGeneration;
        RenderPage();
        ScrollGachaProgressIntoView();
        var progress = new Progress<string>(text =>
        {
            if (generation != _gachaGeneration) return;
            _gachaProgressText = text;
            if (_gachaProgressLabel != null) _gachaProgressLabel.Text = text;
        });
        try
        {
            var service = new HsrWarpStatsService();
            var result = await service.FetchAsync(login.Account, login.Role.Uid, login.Role.Region,
                adapter.EnsureHsrWarpCookieAsync, adapter.RefreshHsrWarpCookieAsync, token, progress);
            if (generation != _gachaGeneration) return;
            _hsrStatsMessage = result.Message;
            _hsrStatsMessageError = result.Outcome != HsrWarpStatsOutcome.Ok;
            if (result.Outcome == HsrWarpStatsOutcome.Ok && result.Snapshot != null)
            {
                _hsrStatsStore!.Save(result.Snapshot);
                _hsrStatsSnapshot = result.Snapshot;
                // 不重置用户已折叠的卡池；只等用户确认读数后再进入分析页。
                _gachaMessage = result.Message;
                _gachaMessageError = false;
                SetStatus(result.Message);
                UiKit.Haptic(_pageHost, UiKit.HapticKind.Success);
                var confirmedSnapshot = result.Snapshot;
                ShowGachaReadResultConfirmation("hsr", $"星铁五星统计已更新：{confirmedSnapshot.FiveStarCount} 条五星记录，已保存总抽数 {confirmedSnapshot.OfficialTotalPulls} 抽。", 0, () =>
                {
                    _gachaGame = "hsr";
                    _gachaInfoTab = GachaInfoTab.Results;
                    _gachaScrollToTop = true;
                    RenderPage();
                });
            }
            else
            {
                _gachaMessage = result.Message;
                _gachaMessageError = true;
                SetStatus(result.Message);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (generation == _gachaGeneration)
            {
                _gachaMessage = "读取五星统计没有完成：" + ex.Message;
                _gachaMessageError = true;
                _hsrStatsMessage = _gachaMessage;
                _hsrStatsMessageError = true;
            }
        }
        finally
        {
            if (generation == _gachaGeneration)
            {
                // 即使随后被取消/异常，也要保存已轮换的米游社登录态与统计凭证缓存，避免下次重复换取。
                try { _store.Save(_profile); } catch { /* 持久化失败不丢弃本次已取回的统计 */ }
                _gachaFetching = false;
                _gachaProgressText = string.Empty;
                _gachaProgressLabel = null;
                if (_page == AppPage.Gacha)
                {
                    UpdateStatusBar();
                    RenderPage();
                }
            }
        }
    }

    /// <summary>把星铁五星统计直接追加到「记录与分析」中；调用方已渲染本游戏的记录显示设置。</summary>
    private void AppendHsrOfficialStatsSections(LinearLayout content, GachaDisplaySettings displaySettings)
    {
        EnsureHsrStatsStore();
        var tone = GachaGameTone("hsr");
        if (_hsrStatsSnapshot == null)
        {
            var empty = UiKit.GlassPanel(this);
            empty.SetPadding(UiKit.Dp(18), UiKit.Dp(24), UiKit.Dp(18), UiKit.Dp(22));
            empty.AddView(new GameIconView(this, "hsr", 74), new LinearLayout.LayoutParams(UiKit.Dp(74), UiKit.Dp(74)) { Gravity = GravityFlags.CenterHorizontal });
            var title = UiKit.Text(this, "星铁五星统计 · 暂未读取", 15.5f, Palette.Text, bold: true);
            title.Gravity = GravityFlags.CenterHorizontal;
            empty.AddView(title, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(12) });
            var desc = UiKit.Text(this, "不用进入游戏或云游戏，查看五星记录、是否 UP、出金抽数与当前垫抽。登录一次米游社账号后直接复用，不必反复登录。", 11.5f, Palette.Text2);
            desc.SetLineSpacing(0f, 1.42f);
            desc.Gravity = GravityFlags.CenterHorizontal;
            empty.AddView(desc, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
            var go = new AuroraButton(this, "去读取五星统计", Resource.Drawable.ic_star_filled, ButtonKind.Primary, small: true);
            go.Enabled = !_gachaFetching;
            go.Click += (_, _) => { if (_gachaFetching) return; _gachaInfoTab = GachaInfoTab.Read; JumpToGachaTop(); };
            empty.AddView(go, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(44)) { TopMargin = UiKit.Dp(14) });
            AddWithTopMargin(content, empty, 12);
            return;
        }

        var snapshot = _hsrStatsSnapshot;
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(16), UiKit.Dp(16), UiKit.Dp(16), UiKit.Dp(15));
        var top = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        top.SetGravity(GravityFlags.CenterVertical);
        top.AddView(new GameIconView(this, "hsr", 54), new LinearLayout.LayoutParams(UiKit.Dp(54), UiKit.Dp(54)) { RightMargin = UiKit.Dp(11) });
        var identity = new LinearLayout(this) { Orientation = Orientation.Vertical };
        identity.AddView(UiKit.Text(this, "星铁五星统计 · 不用进游戏", 16.5f, Palette.Text, bold: true));
        var meta = UiKit.Text(this, $"UID {snapshot.Uid} · 更新 {snapshot.FetchedAt.ToLocalTime():MM-dd HH:mm}", 10.2f, Palette.Text3, mono: true);
        meta.SetPadding(0, UiKit.Dp(4), 0, 0);
        identity.AddView(meta);
        top.AddView(identity, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        panel.AddView(top);

        var scope = UiKit.Text(this, "这里只包含五星记录（是否 UP、该五星垫了多少抽）、当前垫抽与各池统计，不含四星、三星逐抽。数据可能有 1～2 小时延迟，可查看范围以实际返回为准；想看四星、三星逐抽，请使用「完整逐抽」。", 10.4f, Palette.Text2);
        scope.SetLineSpacing(0f, 1.4f);
        scope.SetPadding(0, UiKit.Dp(10), 0, 0);
        panel.AddView(scope);

        var metrics = new LinearLayout(this) { Orientation = Orientation.Vertical };
        metrics.SetPadding(0, UiKit.Dp(12), 0, 0);
        var row1 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row1.AddView(BuildGachaMetricTile("记录总抽数", snapshot.OfficialTotalPulls.ToString("N0", CultureInfo.InvariantCulture), Resource.Drawable.ic_history, tone), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row1.AddView(BuildGachaMetricTile("五星总数", snapshot.FiveStarCount.ToString(CultureInfo.InvariantCulture), Resource.Drawable.ic_star_filled, Palette.Amber), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(8) });
        metrics.AddView(row1);
        var row2 = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row2.SetPadding(0, UiKit.Dp(8), 0, 0);
        row2.AddView(BuildGachaMetricTile("命中 UP", snapshot.OfficialUpCount.ToString(CultureInfo.InvariantCulture), Resource.Drawable.ic_check_circle, Palette.Success), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row2.AddView(BuildGachaMetricTile("歪（非 UP）", snapshot.OfficialOffCount.ToString(CultureInfo.InvariantCulture), Resource.Drawable.ic_alert_triangle, Palette.Violet), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = UiKit.Dp(8) });
        metrics.AddView(row2);
        panel.AddView(metrics);
        var unknownIsUp = snapshot.FiveStarCount - snapshot.OfficialUpCount - snapshot.OfficialOffCount;
        var upNote = unknownIsUp > 0 ? $" · 另有 {unknownIsUp} 条未标注是否 UP" : string.Empty;
        var counts = UiKit.Text(this, $"卡池统计 {snapshot.PoolStatCount} 个{upNote}", 9.8f, Palette.Text4);
        counts.SetLineSpacing(0f, 1.34f);
        counts.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
        panel.AddView(counts);

        var refresh = new AuroraButton(this, "刷新五星统计（复用已保存登录）", Resource.Drawable.ic_refresh, ButtonKind.Secondary, small: true);
        refresh.Enabled = !_gachaFetching;
        refresh.Click += (_, _) => { if (!_gachaFetching) StartHsrOfficialFetchFlow(snapshot.Uid); };
        panel.AddView(refresh, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(42)) { TopMargin = UiKit.Dp(10) });
        if (!string.IsNullOrWhiteSpace(_hsrStatsMessage))
        {
            var noteTone = _hsrStatsMessageError ? Palette.Danger : Palette.Success;
            var message = UiKit.Text(this, _hsrStatsMessage, 10.2f, noteTone, bold: _hsrStatsMessageError);
            message.SetLineSpacing(0f, 1.36f);
            message.SetPadding(UiKit.Dp(2), UiKit.Dp(7), UiKit.Dp(2), 0);
            panel.AddView(message);
        }
        AddWithTopMargin(content, panel, 12);

        // 使用本页顶部的记录显示设置：五星明细受五星勾选与完整记录开关控制，卡池统计与保底始终保留。
        var showFiveDetails = displaySettings.ShowFullRecords && displaySettings.IsRankVisible(5);

        if (snapshot.BriefItems.Count > 0 && displaySettings.IsRankVisible(5))
        {
            var briefPanel = UiKit.GlassPanel(this);
            briefPanel.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(12));
            var briefFoldKey = "hsr|brief";
            var briefCollapsed = _gachaCollapsedRecent.Contains(briefFoldKey);
            var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            head.SetGravity(GravityFlags.CenterVertical);
            head.Clickable = true; head.Focusable = true;
            head.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 12), Palette.InkAlpha(16), 12);
            head.SetPadding(0, UiKit.Dp(2), 0, UiKit.Dp(2));
            head.ContentDescription = "最近五星" + (briefCollapsed ? "，已折叠，点按展开" : "，已展开，点按折叠");
            head.Click += (_, _) =>
            {
                UiKit.Haptic(head);
                if (!_gachaCollapsedRecent.Add(briefFoldKey)) _gachaCollapsedRecent.Remove(briefFoldKey);
                PersistGachaUiSet("collapsed_recent", _gachaCollapsedRecent);
                RenderPage();
            };
            head.AddView(UiKit.Icon(this, Resource.Drawable.ic_star_filled, 15, Palette.Amber), new LinearLayout.LayoutParams(UiKit.Dp(15), UiKit.Dp(15)) { RightMargin = UiKit.Dp(6) });
            head.AddView(UiKit.Text(this, "最近五星", 14.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            head.AddView(UiKit.Text(this, $"{snapshot.BriefItems.Count} 项", 10f, Palette.Text3, mono: true));
            head.AddView(UiKit.Text(this, briefCollapsed ? "展开 ▼" : "收起 ▲", 11f, Palette.Violet, bold: true), new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(8) });
            briefPanel.AddView(head);
            if (briefCollapsed) { AddWithTopMargin(content, briefPanel, 10); }
            else {
            foreach (var brief in snapshot.BriefItems)
            {
                var kind = GachaRecordKind("hsr", string.Empty, brief.Item.ItemType);
                var itemTone = GachaItemClassifier.IsWeapon(kind) ? Palette.Amber : Palette.Info;
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(0, UiKit.Dp(8), 0, 0);
                var art = TryGachaOfficialArt("hsr", brief.Item.Name, brief.Item.ItemId, 48, GachaKindIcon(kind), itemTone);
                if (art != null)
                {
                    EnableGachaArtworkPreview(art, "hsr", brief.Item.Name, brief.Item.ItemId, 5);
                    row.AddView(art, new LinearLayout.LayoutParams(UiKit.Dp(48), UiKit.Dp(48)) { RightMargin = UiKit.Dp(9) });
                }
                else row.AddView(UiKit.Icon(this, GachaKindIcon(kind), 20, itemTone), new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28)) { RightMargin = UiKit.Dp(9) });
                row.AddView(UiKit.Text(this, brief.Item.Name, 12.5f, Palette.Text, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                row.AddView(UiKit.Text(this, $"×{brief.Count}", 11f, Palette.Text3, bold: true, mono: true));
                briefPanel.AddView(row);
            }
            AddWithTopMargin(content, briefPanel, 10);
            }
        }

        var shownTypes = 0;
        foreach (var type in snapshot.Types)
        {
            var hasAny = type.PoolStats.Count > 0 || type.FiveStars.Count > 0 || type.PityReturned;
            if (!hasAny) continue;
            shownTypes++;
            AddWithTopMargin(content, BuildHsrTypePanel(type, showFiveDetails), 10);
        }
        if (shownTypes == 0)
        {
            var none = UiKit.Text(this, "本次暂无可显示的记录：该账号在统计窗口内暂无跃迁记录。", 11f, Palette.Text3);
            none.SetLineSpacing(0f, 1.4f);
            none.SetPadding(UiKit.Dp(6), UiKit.Dp(12), UiKit.Dp(6), 0);
            content.AddView(none);
        }

        var lower = UiKit.GlassPanel(this);
        lower.SetPadding(UiKit.Dp(15), UiKit.Dp(13), UiKit.Dp(15), UiKit.Dp(13));
        lower.AddView(UiKit.Text(this, "需要四星 / 三星逐抽完整记录？", 13.5f, Palette.Text, bold: true));
        var lowerNote = UiKit.Text(this, "这里的统计不含低星逐抽。可到「读取记录」查看完整逐抽入口：用手机在本机星铁打开一次跃迁历史，以开源工具取链后粘贴；不需要电脑，也不需要云游戏。", 10.5f, Palette.Text2);
        lowerNote.SetLineSpacing(0f, 1.4f);
        lowerNote.SetPadding(0, UiKit.Dp(5), 0, 0);
        lower.AddView(lowerNote);
        var openGuide = new AuroraButton(this, "查看完整逐抽取链方法", Resource.Drawable.ic_arrow_right, ButtonKind.Ghost, small: true);
        openGuide.Enabled = !_gachaFetching;
        openGuide.Click += (_, _) => { if (_gachaFetching) return; _gachaInfoTab = GachaInfoTab.Read; _gachaShowLinkImport = true; JumpToGachaTop(); };
        lower.AddView(openGuide, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(40)) { TopMargin = UiKit.Dp(7) });
        AddWithTopMargin(content, lower, 10);
    }

    private View BuildHsrTypePanel(HsrWarpTypeStats type, bool showFiveDetails)
    {
        var tone = GachaGameTone("hsr");
        var hardPity = GachaGameCatalog.HardPity("hsr", type.GachaType);
        var panel = UiKit.GlassPanel(this);
        panel.SetPadding(UiKit.Dp(15), UiKit.Dp(14), UiKit.Dp(15), UiKit.Dp(13));
        var collapsed = _hsrStatsCollapsedTypes.Contains(type.GachaType);
        var kind = GachaRecordKind("hsr", type.GachaType, string.Empty);
        var kindTone = kind == BannerPoolType.Unspecified ? tone : GachaKindTone(kind);
        var typeTotal = type.PoolStats.Sum(p => p.TotalCount);
        void ToggleCollapsed()
        {
            if (!_hsrStatsCollapsedTypes.Add(type.GachaType)) _hsrStatsCollapsedTypes.Remove(type.GachaType);
            PersistGachaUiSet("hsr_collapsed_types", _hsrStatsCollapsedTypes);
            RenderPage();
        }

        // 标题行：与抽卡记录其它卡片同级的图标 + 放大标题 + 明确的可点折叠箭头。
        var head = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        head.SetGravity(GravityFlags.CenterVertical);
        head.SetPadding(0, UiKit.Dp(2), 0, UiKit.Dp(2));
        head.Clickable = true; head.Focusable = true;
        head.ContentDescription = type.Label + (collapsed ? "，已折叠，点按展开" : "，已展开，点按收起");
        head.Click += (_, _) => { UiKit.Haptic(head); ToggleCollapsed(); };
        head.AddView(UiKit.Icon(this, GachaKindIcon(kind), 24, kindTone), new LinearLayout.LayoutParams(UiKit.Dp(24), UiKit.Dp(24)) { RightMargin = UiKit.Dp(9) });
        var title = UiKit.Text(this, type.Label, 16.5f, Palette.Text, bold: true);
        title.SetLineSpacing(0f, 1.2f);
        head.AddView(title, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        head.AddView(UiKit.Text(this, $"{typeTotal} 抽 · 五星 {type.FiveStars.Count}", 11.2f, Palette.Text3, mono: true));
        var arrow = UiKit.Text(this, collapsed ? "展开 ▼" : "收起 ▲", 11.2f, Palette.Violet, bold: true);
        arrow.SetPadding(UiKit.Dp(9), UiKit.Dp(6), UiKit.Dp(2), UiKit.Dp(6));
        head.AddView(arrow);
        panel.AddView(head);
        if (collapsed) return panel;

        // 本类型的 UP / 歪（非 UP） / 未标注统计：来源是每条五星自带的官方标记，不把未知当歪。
        if (type.FiveStars.Count > 0)
        {
            var up = type.FiveStars.Count(hit => hit.IsUp == true);
            var off = type.FiveStars.Count(hit => hit.IsUp == false);
            var unknown = type.FiveStars.Count(hit => hit.IsUp == null);
            var chips = new FlowLayout(this);
            chips.SetPadding(0, UiKit.Dp(10), 0, 0);
            void Chip(string copy, Color chipTone, int iconRes)
            {
                var chip = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                chip.SetGravity(GravityFlags.CenterVertical);
                chip.SetPadding(UiKit.Dp(9), 0, UiKit.Dp(11), 0);
                chip.Background = UiKit.RoundRect(Palette.Alpha(chipTone, 0.10f), 999, Palette.Alpha(chipTone, 0.24f), 1);
                chip.AddView(UiKit.Icon(this, iconRes, 14, chipTone), new LinearLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { RightMargin = UiKit.Dp(5) });
                chip.AddView(UiKit.Text(this, copy, 11.5f, chipTone, bold: true));
                var lp = new ViewGroup.MarginLayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(32)) { RightMargin = UiKit.Dp(7), BottomMargin = UiKit.Dp(5) };
                chip.LayoutParameters = lp; chips.AddView(chip);
            }
            Chip($"UP {up} 次", Palette.Success, Resource.Drawable.ic_check_circle);
            Chip($"歪（非UP） {off} 次", Palette.Danger, Resource.Drawable.ic_alert_triangle);
            if (unknown > 0) Chip($"未标注 {unknown} 次", Palette.Text3, Resource.Drawable.ic_history);
            panel.AddView(chips, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }

        if (type.PityReturned && type.CurrentPity.HasValue)
        {
            var pity = Math.Max(0, type.CurrentPity.Value);
            var hard = hardPity > 0 ? hardPity : Math.Max(pity, 1);
            var remaining = Math.Max(0, hard - pity);
            var pityLine = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            pityLine.SetGravity(GravityFlags.CenterVertical);
            pityLine.SetPadding(0, UiKit.Dp(12), 0, 0);
            pityLine.AddView(UiKit.Text(this, $"已垫 {pity} 抽", 14f, Palette.Amber, bold: true, mono: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var remainCopy = hardPity > 0 ? $"距 {hard} 抽硬保底还差 {remaining} 抽" : $"已垫 {pity} 抽";
            pityLine.AddView(UiKit.Text(this, remainCopy, 11.8f, Palette.Text2, bold: true));
            panel.AddView(pityLine);
            var meter = new GachaMeterView(this, Palette.Amber, Palette.Violet, Palette.InkAlpha(18), 9);
            meter.SetValue(Math.Min(pity, hard), hard);
            panel.AddView(meter, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, UiKit.Dp(9)) { TopMargin = UiKit.Dp(8) });
            // 当前垫抽采用官方在途 gacha_count，不用本机可见记录估算；可见文案不暴露内部字段名。
            var pityNote = UiKit.Text(this, "当前垫抽采用在途记录，不是按本机可见记录自行计算；每条五星的出金抽数也以返回记录为准。", 10.2f, Palette.Text4);
            pityNote.SetLineSpacing(0f, 1.34f);
            pityNote.SetPadding(0, UiKit.Dp(7), 0, 0);
            panel.AddView(pityNote);
        }
        else
        {
            var unknown = UiKit.Text(this, "暂未返回当前垫抽，因此不计算进度；不会用本机可见记录代替，也不显示猜测的进度条。", 11.5f, Palette.Text3);
            unknown.SetLineSpacing(0f, 1.38f);
            unknown.SetPadding(0, UiKit.Dp(10), 0, 0);
            panel.AddView(unknown);
        }

        if (type.PoolStats.Count > 0)
        {
            var sub = UiKit.Text(this, "卡池统计", 13.2f, kindTone, bold: true);
            sub.SetPadding(0, UiKit.Dp(15), 0, UiKit.Dp(3));
            panel.AddView(sub);
            foreach (var pool in type.PoolStats)
            {
                // 每个具体卡池是一条独立的横向媒体记录：左边放大后的实际 UP 图占满整个方形展示框，右边逐行展示该池统计。
                var card = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                card.SetPadding(UiKit.Dp(8), UiKit.Dp(8), UiKit.Dp(11), UiKit.Dp(8));
                card.Background = UiKit.RoundRect(Palette.Surface2Glass, 14, Palette.LineTint(24), 1);
                var upKind = GachaRecordKind("hsr", type.GachaType, pool.UpItem?.ItemType ?? string.Empty);
                var upTone = GachaItemClassifier.IsWeapon(upKind) ? Palette.Amber : Palette.Info;
                var left = new LinearLayout(this) { Orientation = Orientation.Vertical };
                var artFrame = new FrameLayout(this);
                artFrame.Background = UiKit.RoundRect(Palette.Alpha(upTone, 0.10f), 12, Palette.Alpha(upTone, 0.25f), 1);
                var art = pool.UpItem == null ? null : TryGachaOfficialArt("hsr", pool.UpItem.Name, pool.UpItem.ItemId, 104, GachaKindIcon(upKind), upTone);
                if (art != null)
                {
                    EnableGachaArtworkPreview(art, "hsr", pool.UpItem?.Name, pool.UpItem?.ItemId, 5);
                    art.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
                    artFrame.AddView(art);
                }
                else
                {
                    artFrame.AddView(UiKit.Icon(this, GachaKindIcon(upKind), 42, upTone), new FrameLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)) { Gravity = GravityFlags.Center });
                }
                left.AddView(artFrame, new LinearLayout.LayoutParams(UiKit.Dp(104), UiKit.Dp(104)));
                var artName = UiKit.Text(this, pool.UpItem == null ? "本期 UP 未收录" : pool.UpItem.Name, 12.8f, pool.UpItem == null ? Palette.Text3 : upTone, bold: pool.UpItem != null);
                artName.Gravity = GravityFlags.CenterHorizontal; artName.SetSingleLine(true); artName.Ellipsize = TextUtils.TruncateAt.End;
                artName.SetPadding(0, UiKit.Dp(5), 0, 0);
                left.AddView(artName, new LinearLayout.LayoutParams(UiKit.Dp(108), ViewGroup.LayoutParams.WrapContent));
                card.AddView(left, new LinearLayout.LayoutParams(UiKit.Dp(108), ViewGroup.LayoutParams.WrapContent) { RightMargin = UiKit.Dp(11) });

                var right = new LinearLayout(this) { Orientation = Orientation.Vertical };
                var poolTitle = string.IsNullOrWhiteSpace(pool.Version) ? pool.PoolName : $"{pool.PoolName} · {pool.Version}";
                var titleRow = UiKit.Text(this, poolTitle, 14.8f, Palette.Text, bold: true);
                titleRow.SetLineSpacing(0f, 1.22f);
                right.AddView(titleRow, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                var kindCopy = pool.UpItem == null ? "本期 UP 名单未返回" : $"本期五星{(GachaItemClassifier.IsWeapon(upKind) ? "光锥" : "角色")}：{pool.UpItem.Name}";
                var upLine = UiKit.Text(this, kindCopy, 11.8f, pool.UpItem == null ? Palette.Text3 : upTone, bold: pool.UpItem != null);
                upLine.SetLineSpacing(0f, 1.3f); upLine.SetPadding(0, UiKit.Dp(4), 0, 0);
                right.AddView(upLine);
                var rows = new LinearLayout(this) { Orientation = Orientation.Vertical };
                rows.SetPadding(0, UiKit.Dp(7), 0, 0);
                void StatRow(string label, string value, Color valueTone)
                {
                    var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                    row.SetGravity(GravityFlags.CenterVertical);
                    row.SetPadding(0, UiKit.Dp(3), 0, UiKit.Dp(3));
                    row.AddView(UiKit.Text(this, label, 11.8f, Palette.Text3), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                    row.AddView(UiKit.Text(this, value, 12.8f, valueTone, bold: true, mono: true));
                    rows.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                }
                StatRow("累计抽数", $"{pool.TotalCount} 抽", Palette.Text);
                StatRow("命中 UP", $"{pool.UpCount} 次", Palette.Success);
                right.AddView(rows, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                card.AddView(right, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                panel.AddView(card, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(7) });
            }
        }

        if (type.FiveStars.Count > 0 && showFiveDetails)
        {
            var sub = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            sub.SetGravity(GravityFlags.CenterVertical);
            sub.SetPadding(0, UiKit.Dp(15), 0, UiKit.Dp(3));
            sub.AddView(UiKit.Text(this, "五星记录", 13.2f, kindTone, bold: true), new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            sub.AddView(UiKit.Text(this, $"{type.FiveStars.Count} 条 · 按时间倒序", 10.5f, Palette.Text3, mono: true));
            panel.AddView(sub);
            var expanded = _hsrStatsExpandedTypes.Contains(type.GachaType);
            var visible = expanded ? type.FiveStars : type.FiveStars.Take(HsrOfficialPageSize).ToList();
            foreach (var hit in visible)
            {
                var hitKind = GachaRecordKind("hsr", type.GachaType, hit.Item.ItemType);
                var itemTone = GachaItemClassifier.IsWeapon(hitKind) ? Palette.Amber : Palette.Info;
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(UiKit.Dp(9), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
                row.Background = UiKit.RoundRect(Palette.InkAlpha(7), 14, Palette.LineTint(24), 1);
                var art = TryGachaOfficialArt("hsr", hit.Item.Name, hit.Item.ItemId, 64, GachaKindIcon(hitKind), itemTone);
                if (art != null)
                {
                    EnableGachaArtworkPreview(art, "hsr", hit.Item.Name, hit.Item.ItemId, 5);
                    row.AddView(art, new LinearLayout.LayoutParams(UiKit.Dp(64), UiKit.Dp(64)) { RightMargin = UiKit.Dp(11) });
                }
                else row.AddView(UiKit.Icon(this, GachaKindIcon(hitKind), 24, itemTone), new LinearLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)) { RightMargin = UiKit.Dp(11) });
                var mid = new LinearLayout(this) { Orientation = Orientation.Vertical };
                var name = UiKit.Text(this, hit.Item.Name, 14.8f, Palette.Text, bold: true);
                name.SetSingleLine(true); name.Ellipsize = TextUtils.TruncateAt.End;
                mid.AddView(name, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                var detail = UiKit.Text(this, $"第 {hit.GachaCount} 抽出金", 11.3f, Palette.Text3);
                detail.SetPadding(0, UiKit.Dp(4), 0, 0);
                mid.AddView(detail);
                row.AddView(mid, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                var verdict = hit.IsUp == true ? "UP" : hit.IsUp == false ? "歪（非UP）" : "未标注";
                var verdictTone = hit.IsUp == true ? Palette.Success : hit.IsUp == false ? Palette.Danger : Palette.Text3;
                var tag = UiKit.Text(this, verdict, 11.5f, verdictTone, bold: true);
                tag.SetPadding(UiKit.Dp(7), UiKit.Dp(4), UiKit.Dp(7), UiKit.Dp(4));
                tag.Background = UiKit.RoundRect(Palette.Alpha(verdictTone, 0.10f), 999, Palette.Alpha(verdictTone, 0.24f), 1);
                row.AddView(tag, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = UiKit.Dp(6) });
                panel.AddView(row, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { TopMargin = UiKit.Dp(6) });
            }
            if (type.FiveStars.Count > HsrOfficialPageSize)
            {
                var remaining = expanded ? 0 : type.FiveStars.Count - HsrOfficialPageSize;
                var toggle = UiKit.Text(this, expanded ? "收起到前 20 条" : $"显示全部 {type.FiveStars.Count} 条（另有 {remaining} 条）", 11.5f, Palette.Violet, bold: true);
                toggle.Gravity = GravityFlags.Center;
                toggle.SetPadding(0, UiKit.Dp(11), 0, UiKit.Dp(5));
                toggle.Clickable = true;
                toggle.Click += (_, _) => { UiKit.Haptic(toggle); if (!_hsrStatsExpandedTypes.Add(type.GachaType)) _hsrStatsExpandedTypes.Remove(type.GachaType); PersistGachaUiSet("hsr_expanded_types", _hsrStatsExpandedTypes); RenderPage(); };
                panel.AddView(toggle, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
        }
        // 列表末尾同样可收起，和其余五游戏逐抽卡池的折叠习惯一致。
        var collapse = UiKit.Text(this, "收起完整记录 ▲", 11.5f, Palette.Violet, bold: true);
        collapse.Gravity = GravityFlags.Center;
        collapse.SetPadding(0, UiKit.Dp(12), 0, UiKit.Dp(4));
        collapse.Clickable = true; collapse.Focusable = true;
        collapse.ContentDescription = $"收起 {type.Label} 的完整记录";
        collapse.Click += (_, _) => { UiKit.Haptic(collapse); ToggleCollapsed(); };
        panel.AddView(collapse, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        return panel;
    }
}
