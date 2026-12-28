using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Platform;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private string? _selectedAccountId;

    private Community? _pageCommunity => CommunityForPage(_page);

    private LinearLayout BuildAccountsPanel(Community? community)
    {
        var panel = UiKit.GlassPanel(this);
        var key = community.HasValue ? ScopePrefix(community) + "accounts" : "accounts";
        var accounts = community.HasValue
            ? _profile.Accounts.Where(a => a.Community == community.Value).ToList()
            : _profile.Accounts.ToList();

        var add = new AuroraButton(this, "添加", Resource.Drawable.ic_plus, ButtonKind.Secondary, small: true);
        add.Enabled = !IsBusy;
        add.Click += (_, _) =>
        {
            if (community.HasValue)
                ShowAddMethodDialog(community.Value, null);
            else
                ShowAddCommunityDialog();
        };
        var header = BuildSectionHeader("账号", Resource.Drawable.ic_key, Palette.Violet,
            accounts.Count > 0 ? $"{accounts.Count} 个" : null, add);
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.AddView(header);
        panel.AddView(body);
        // 始终把内容填进 body；折叠只控制 body 可见性，不能因为初始折叠就跳过往 body 添加内容。
        RegisterSection(key, panel, header, body, quickNav: community == null);
        body.AddView(UiKit.Divider(this, Palette.LineTint(16)));

        if (accounts.Count == 0)
        {
            body.AddView(BuildOverviewAccountsEmpty());
            return panel;
        }

        foreach (var account in accounts)
            body.AddView(BuildAccountItem(account, community == null));

        return panel;
    }

    private View BuildOverviewAccountsEmpty()
    {
        var box = new LinearLayout(this) { Orientation = Orientation.Vertical };
        box.SetPadding(UiKit.Dp(12), UiKit.Dp(16), UiKit.Dp(12), UiKit.Dp(14));
        var title = UiKit.Text(this, "还没有签到账号", 13.5f, Palette.Text, bold: true);
        title.Gravity = GravityFlags.CenterHorizontal;
        box.AddView(title);
        var hint = UiKit.Text(this, "选择一个社区登录并添加账号，账号与凭据只保存在本机。", 11f, Palette.Text2);
        hint.Gravity = GravityFlags.CenterHorizontal;
        hint.SetPadding(0, UiKit.Dp(4), 0, UiKit.Dp(10));
        box.AddView(hint);

        foreach (var community in new[] { Community.MiHoYo, Community.Kuro, Community.Skland, Community.Netease })
        {
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.Clickable = true;
            row.SetPadding(UiKit.Dp(10), UiKit.Dp(9), UiKit.Dp(10), UiKit.Dp(9));
            row.Background = UiKit.Ripple(UiKit.Gradient(Palette.InkAlpha(20), Palette.InkAlpha(6), 10,
                Palette.Line, 1), Palette.InkAlpha(20), 10);
            var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = UiKit.Dp(6),
            };
            row.LayoutParameters = lp;
            row.AddView(new CommunityIconView(this, community, 34), new LinearLayout.LayoutParams(UiKit.Dp(34), UiKit.Dp(34)));
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            col.SetPadding(UiKit.Dp(10), 0, 0, 0);
            col.AddView(UiKit.Text(this, $"添加{community.DisplayName()}账号", 13.5f, Palette.Text, bold: true));
            col.AddView(UiKit.Text(this, community.Subtitle(), 10f, Palette.Text3));
            row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            row.AddView(UiKit.Icon(this, Resource.Drawable.ic_arrow_right, 16, Palette.Text3));
            var target = community;
            row.Click += (_, _) => ShowAddMethodDialog(target, null);
            box.AddView(row);
        }

        return box;
    }

    private View BuildAccountItem(AccountRecord account, bool showCommunity)
    {
        var session = GetSession(account);
        var selected = _selectedAccountId == account.Id && _page == AppPage.Overview;
        var collapsed = _collapsed.Contains(account.Id);
        var container = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var parent = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        parent.SetGravity(GravityFlags.CenterVertical);
        parent.SetMinimumHeight(UiKit.Dp(60));
        parent.SetPadding(UiKit.Dp(4), UiKit.Dp(6), UiKit.Dp(4), UiKit.Dp(6));
        var checking = session.Phase == SessionPhase.Checking && !_stopping;
        if (checking)
        {
            parent.Background = UiKit.Gradient(Palette.AccentTint(34), Palette.AccentTint(8), 10, Palette.AccentTint(80), 1);
            var pulseBar = new PulseBarView(this);
            if (!_stopping)
                _checkingPulseBar = pulseBar;
            parent.AddView(pulseBar, new LinearLayout.LayoutParams(UiKit.Dp(3), UiKit.Dp(40)) { RightMargin = UiKit.Dp(2) });
        }
        else if (selected)
        {
            parent.Background = UiKit.RoundRect(Palette.AccentSoft, 0);
        }
        else
        {
            parent.Clickable = true;
            parent.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 0), Palette.InkAlpha(14), 0);
        }

        if (selected && !checking)
        {
            var bar = new View(this);
            bar.SetBackgroundColor(Palette.Accent);
            parent.AddView(bar, new LinearLayout.LayoutParams(UiKit.Dp(3), ViewGroup.LayoutParams.MatchParent));
        }

        var chevronWrap = new FrameLayout(this);
        chevronWrap.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(36), UiKit.Dp(40));
        var chevron = new ImageView(this);
        chevron.SetImageResource(Resource.Drawable.ic_chevron_down);
        chevron.SetColorFilter(Palette.Text3, PorterDuff.Mode.SrcIn);
        chevron.Rotation = collapsed ? -90f : 0f;
        chevronWrap.AddView(chevron, new FrameLayout.LayoutParams(UiKit.Dp(16), UiKit.Dp(16)) { Gravity = GravityFlags.Center });
        chevronWrap.Visibility = account.Roles.Count > 0 ? ViewStates.Visible : ViewStates.Invisible;
        if (account.Roles.Count > 0)
        {
            chevronWrap.Clickable = true;
            chevronWrap.Focusable = true;
            chevronWrap.ContentDescription = collapsed ? "展开角色" : "折叠角色";
            chevronWrap.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 10), Palette.InkAlpha(18), 10);
        }

        parent.AddView(chevronWrap);
        parent.AddView(new CommunityIconView(this, account.Community, 32), new LinearLayout.LayoutParams(UiKit.Dp(32), UiKit.Dp(32)));

        var info = new LinearLayout(this) { Orientation = Orientation.Vertical };
        info.SetPadding(UiKit.Dp(8), 0, UiKit.Dp(6), 0);

        // 分行结构：账号名 / UID（等宽、可复制）/ 社区与已选游戏等状态；不在同一行硬塞。
        var nameView = Hierarchy.Truncate(UiKit.Text(this, AccountName(account), 14f, Palette.Text, bold: true));
        info.AddView(nameView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var identity = string.IsNullOrWhiteSpace(account.Identity) ? "账号 UID 暂缺" : account.Identity.Trim();
        var uidLine = BuildUidCopyLine(
            string.IsNullOrWhiteSpace(account.Identity) ? identity : "UID " + identity,
            account.Identity, "账号", 11f);
        uidLine.SetPadding(0, UiKit.Dp(2), 0, 0);
        info.AddView(uidLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

        var summary = AccountSummary(account, session, showCommunity);
        var summaryView = UiKit.Text(this, summary, 11.5f, Palette.Text2);
        summaryView.SetLineSpacing(0, 1.35f);
        summaryView.SetPadding(0, UiKit.Dp(2), 0, 0);
        // 摘要（社区、游戏进度、账号状态等）可自然换行，保留所有信息而不是两行截断。
        info.AddView(summaryView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        // 状态属于账号信息流，不再与身份摘要争抢同一横行的剩余宽度。
        // 「上次确认在线 · 今天 19:14」等真实提示变长后，旧 trailing 会把名字与摘要挤成每行两三个字；
        // 移到 info 列内自然换行，右侧只保留固定宽度的「更多」按钮。
        var statusBlock = new LinearLayout(this) { Orientation = Orientation.Vertical };
        statusBlock.SetGravity(GravityFlags.Start | GravityFlags.CenterVertical);
        statusBlock.SetPadding(0, UiKit.Dp(5), 0, 0);
        statusBlock.AddView(BuildStatusChip(session));
        if (session.Phase is SessionPhase.Expired or SessionPhase.Failed)
        {
            var relogin = UiKit.Text(this, "重新登录", 10f, Palette.Danger, bold: true);
            relogin.SetPadding(UiKit.Dp(4), UiKit.Dp(3), UiKit.Dp(4), 0);
            relogin.Clickable = true;
            relogin.Click += (_, _) =>
            {
                if (!IsBusy)
                    ShowAddMethodDialog(account.Community, account);
            };
            statusBlock.AddView(relogin);
        }
        else
        {
            var time = account.LastCheckinAt.HasValue
                ? UserTime.Format(account.LastCheckinAt.Value, DateTimeOffset.Now)
                : "—";
            var timeView = UiKit.Text(this, time, 9.5f, Palette.Text3, mono: true);
            timeView.SetPadding(0, UiKit.Dp(3), 0, 0);
            statusBlock.AddView(timeView);
        }
        info.AddView(statusBlock, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent));

        var refreshHealthLine = AccountRefreshHealthText(account.Id);
        if (!string.IsNullOrWhiteSpace(refreshHealthLine))
        {
            var cooling = _refreshHealth.IsCoolingDown(account.Id, DateTimeOffset.Now);
            var healthView = UiKit.Text(this, refreshHealthLine, 10f, cooling ? Palette.Warning : Palette.Text3);
            healthView.SetLineSpacing(0, 1.3f);
            healthView.SetPadding(0, UiKit.Dp(5), 0, 0);
            info.AddView(healthView, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
        }
        parent.AddView(info, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var more = new ImageView(this);
        more.SetImageResource(Resource.Drawable.ic_more);
        more.SetColorFilter(Palette.Text3, PorterDuff.Mode.SrcIn);
        more.SetPadding(UiKit.Dp(7), UiKit.Dp(7), UiKit.Dp(7), UiKit.Dp(7));
        more.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 8), Palette.InkAlpha(24), 8);
        more.Clickable = true;
        var moreLp = new LinearLayout.LayoutParams(UiKit.Dp(40), UiKit.Dp(40))
        {
            LeftMargin = UiKit.Dp(2),
        };
        more.LayoutParameters = moreLp;
        more.Click += (_, _) => ShowAccountMenu(account);
        parent.AddView(more);

        parent.Click += (_, _) =>
        {
            _selectedAccountId = account.Id;
            SetStatus($"已选择账号：{AccountName(account)}");
            UpdateStatusBar();
            RenderPage();
        };

        container.AddView(parent);
        container.AddView(UiKit.Divider(this, Palette.LineTint(16)));

        if (account.Roles.Count > 0)
        {
            var roleBody = new LinearLayout(this) { Orientation = Orientation.Vertical };
            roleBody.Visibility = collapsed ? ViewStates.Gone : ViewStates.Visible;
            roleBody.Alpha = collapsed ? 0f : 1f;
            foreach (var role in account.Roles)
                roleBody.AddView(BuildRoleRow(account, role));
            container.AddView(roleBody);

            if (chevronWrap.Clickable)
            {
                chevronWrap.Click += (_, _) => ToggleRoleCollapse(account, chevron, roleBody);
            }
        }

        return container;
    }

    /// <summary>
    /// NV02 账号角色折叠/展开：展开淡入 160ms + 上移 4dp（-4dp→0）；收起 90ms 淡出后一次收起；
    /// 箭头 180ms 旋转；不做高度补间；隐藏用定时器提交，不依赖动画结束回调。
    /// </summary>
    private void ToggleRoleCollapse(AccountRecord account, ImageView chevron, View body)
    {
        UiKit.Haptic(chevron);
        var nowCollapsed = !_collapsed.Remove(account.Id);
        if (nowCollapsed)
            _collapsed.Add(account.Id);
        var generation = (_collapseGenerations.TryGetValue(account.Id, out var current) ? current : 0) + 1;
        _collapseGenerations[account.Id] = generation;

        AnimatorUtil.CancelView(chevron);
        AnimatorUtil.CancelView(body);
        var targetRotation = nowCollapsed ? -90f : 0f;
        if (AnimatorUtil.FullMotion)
        {
            try
            {
                chevron.Animate()?.Rotation(targetRotation).SetDuration(180)
                    .SetInterpolator(AnimatorUtil.Decel1).Start();
            }
            catch
            {
                chevron.Rotation = targetRotation;
            }
        }
        else
        {
            chevron.Rotation = targetRotation;
        }

        if (!nowCollapsed)
        {
            // 展开：先 Visible 完成一次布局，再 alpha 0→1 + translationY -4dp→0。
            body.Visibility = ViewStates.Visible;
            if (!UiKit.MotionEnabled)
            {
                body.Alpha = 1f;
                body.TranslationY = 0f;
            }
            else if (UiKit.LowEndDevice)
            {
                body.Alpha = 0f;
                body.TranslationY = 0f;
                AnimatorUtil.FadeTo(body, 1f, 100, 100);
            }
            else
            {
                body.Alpha = 0f;
                body.TranslationY = -UiKit.Dpf(4);
                try
                {
                    body.Animate()?.Alpha(1f).TranslationY(0f).SetDuration(160)
                        .SetInterpolator(AnimatorUtil.Decel1).Start();
                }
                catch
                {
                    body.Alpha = 1f;
                    body.TranslationY = 0f;
                }
            }

            return;
        }

        // 收起：先淡出，再由定时器一次收起（不逐帧改高度）。
        if (!UiKit.MotionEnabled)
        {
            AnimatorUtil.CancelView(body);
            body.Visibility = ViewStates.Gone;
            body.Alpha = 1f;
            body.TranslationY = 0f;
            return;
        }

        var duration = UiKit.LowEndDevice ? 100 : 90;
        try
        {
            body.Animate()?.Alpha(0f).SetDuration(duration).SetInterpolator(AnimatorUtil.Decel1).Start();
        }
        catch
        {
            body.Alpha = 0f;
        }

        body.PostDelayed(() =>
        {
            if (IsDestroyed)
                return;
            if (!_collapseGenerations.TryGetValue(account.Id, out var latest) || latest != generation)
                return;
            if (!_collapsed.Contains(account.Id))
                return;
            AnimatorUtil.CancelView(body);
            body.Visibility = ViewStates.Gone;
            body.Alpha = 1f;
            body.TranslationY = 0f;
        }, duration);
    }

    private View BuildRoleRow(AccountRecord account, RoleInfo role)
    {
        var gameName = string.IsNullOrWhiteSpace(role.Game) ? "未知游戏" : role.Game;
        var roleName = role.Name?.Trim() ?? string.Empty;
        var server = role.Server?.Trim() ?? string.Empty;
        var uid = role.Uid?.Trim() ?? string.Empty;
        var serverUid = string.Join(" ", new[] { server, uid }.Where(p => !string.IsNullOrWhiteSpace(p)));
        var primary = role.Selected ? Palette.Text : Palette.Text2;
        var secondary = role.Selected ? Palette.Text2 : Palette.Text3;

        // 详细默认用大图标跨三行；紧凑仍保留同一图标主体（38dp），不把头名信息挤在图标右侧第一行。
        var threeLine = _roleLayout != "b";
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(UiKit.Dp(threeLine ? 96 : 78));
        row.SetPadding(UiKit.Dp(30), UiKit.Dp(7), UiKit.Dp(12), UiKit.Dp(7));
        row.Clickable = true;
        row.Focusable = true;
        var bounds = UiKit.RoundRect(role.Selected ? Palette.AccentSoft : Color.Transparent, 14,
            role.Selected ? Palette.LineTint(38) : Color.Transparent, 1);
        row.Background = UiKit.Ripple(bounds, Palette.InkAlpha(14), 14);

        var check = new CheckBoxView(this);
        check.SetMotion(_motionEnabled);
        check.SetState(role.Selected);
        row.AddView(check);

        var key = GameCatalog.IconKeyFor(role.Game, role.GameKey);
        var iconSize = threeLine ? 52f : 44f;
        var icon = new GameIconView(this, key, iconSize);
        row.AddView(icon, new LinearLayout.LayoutParams(UiKit.Dp(iconSize), UiKit.Dp(iconSize)) { LeftMargin = UiKit.Dp(6) });

        var lines = new LinearLayout(this) { Orientation = Orientation.Vertical };
        lines.SetPadding(UiKit.Dp(11), 0, 0, 0);

        if (threeLine)
        {
            // 游戏 / 角色 / 区服与 UID 各司其职；大图标在左侧贯穿三行，后两行不再对着一块空白。
            var game = UiKit.Text(this, gameName, 13f, primary, bold: true);
            game.SetLineSpacing(0f, 1.2f);
            lines.AddView(game, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            if (!string.IsNullOrWhiteSpace(roleName))
            {
                var nameLine = UiKit.Text(this, roleName, 13f, secondary, bold: role.Selected);
                nameLine.SetLineSpacing(0f, 1.22f);
                nameLine.SetPadding(0, UiKit.Dp(3), 0, 0);
                lines.AddView(nameLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
            if (!string.IsNullOrWhiteSpace(serverUid))
            {
                var serverLine = BuildUidCopyLine(serverUid, uid, gameName, 11f);
                serverLine.SetPadding(0, UiKit.Dp(4), 0, 0);
                lines.AddView(serverLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
        }
        else
        {
            // 紧凑两行：游戏与角色同一行但可换行；区服/UID 独立下一行。图标仍覆盖两行高度。
            var titleLine = UiKit.Text(this, string.IsNullOrWhiteSpace(roleName) ? gameName : gameName + " · " + roleName, 13f, primary, bold: true);
            titleLine.SetLineSpacing(0f, 1.22f);
            lines.AddView(titleLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            if (!string.IsNullOrWhiteSpace(serverUid))
            {
                var serverLine = BuildUidCopyLine(serverUid, uid, gameName, 12.5f);
                serverLine.SetPadding(0, UiKit.Dp(5), 0, 0);
                lines.AddView(serverLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            }
        }

        row.AddView(lines, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        void Toggle()
        {
            role.Selected = !role.Selected;
            _store.Save(_profile);
            SetStatus($"{(role.Selected ? "已勾选" : "已取消勾选")}游戏：{role.Game}（{role.Name}）");
            UpdateStatusBar();
            RenderPage();
        }

        check.Click += (_, _) => Toggle();
        row.Click += (_, _) => Toggle();
        return row;
    }

    /// <summary>UID 文本点击或长按复制：只复制 UID 本身，消费事件避免触发行勾选/账号选择。</summary>
    private void AttachUidCopy(TextView view, string uid, string label)
    {
        var value = (uid ?? string.Empty).Trim();
        if (value.Length == 0)
            return;
        view.Clickable = true;
        view.LongClickable = true;
        view.Focusable = true;
        void Copy()
        {
            UiKit.Haptic(view);
            CopyToClipboard("UID", value);
            ShowToast($"已复制 UID：{value}");
        }
        view.Click += (_, _) => Copy();
        view.LongClick += (_, e) =>
        {
            Copy();
            e.Handled = true;
        };
    }

    /// <summary>可发现的 UID 复制行：等宽文本（点击/长按复制）+ 明确的复制图标按钮。</summary>
    private LinearLayout BuildUidCopyLine(string display, string uidValue, string label, float fontSize = 11f)
    {
        var value = (uidValue ?? string.Empty).Trim();
        var line = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        line.SetGravity(GravityFlags.CenterVertical);
        var text = Hierarchy.Truncate(UiKit.Text(this, display, fontSize, Palette.Text2, mono: true));
        if (value.Length > 0)
        {
            text.Clickable = true;
            text.LongClickable = true;
            text.Focusable = true;
            void CopyText()
            {
                UiKit.Haptic(text);
                CopyToClipboard("UID", value);
                ShowToast($"已复制 UID：{value}");
            }
            text.Click += (_, _) => CopyText();
            text.LongClick += (_, e) =>
            {
                CopyText();
                e.Handled = true;
            };
        }
        line.AddView(text, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        if (value.Length > 0)
        {
            var copy = new FrameLayout(this);
            copy.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(28), UiKit.Dp(28))
            {
                LeftMargin = UiKit.Dp(4),
            };
            copy.Clickable = true;
            copy.Focusable = true;
            copy.ContentDescription = "复制 UID";
            copy.Background = UiKit.Ripple(
                UiKit.RoundRect(Palette.AccentSoft, 8, Palette.Alpha(Palette.Accent, 0.28f), 1),
                Palette.InkAlpha(18), 8);
            var icon = UiKit.Icon(this, Resource.Drawable.ic_copy, 14, Palette.Accent);
            copy.AddView(icon, new FrameLayout.LayoutParams(UiKit.Dp(14), UiKit.Dp(14)) { Gravity = GravityFlags.Center });
            copy.Click += (_, _) =>
            {
                UiKit.Haptic(copy);
                CopyToClipboard("UID", value);
                ShowToast($"已复制 UID：{value}");
            };
            line.AddView(copy);
        }
        return line;
    }

    private string AccountSummary(AccountRecord account, SensorStateForSession session, bool showCommunity)
    {
        string body;
        if (account.Community == Community.Netease)
        {
            // 网易校验失败/过期时把接口返回的步骤与 code/msg 直接显示在账号行，避免只剩「校验失败」四个字。
            if (session.Phase == SessionPhase.Failed && !string.IsNullOrWhiteSpace(account.LastCheckinSummary))
                body = "校验失败：" + account.LastCheckinSummary;
            else if (session.Phase == SessionPhase.Expired && !string.IsNullOrWhiteSpace(account.LastCheckinSummary))
                body = "登录已过期：" + account.LastCheckinSummary;
            else
                body = "无需选择角色 · 自动读取已绑定阴阳师角色";
        }
        else if (account.Roles.Count > 0)
        {
            var totalGames = account.Roles.Select(r => string.IsNullOrEmpty(r.GameKey) ? r.Game : r.GameKey).Distinct().Count();
            var selectedGames = account.Roles.Where(r => r.Selected)
                .Select(r => string.IsNullOrEmpty(r.GameKey) ? r.Game : r.GameKey).Distinct().Count();
            var pick = selectedGames == 0 ? "未选择游戏" : $"已选 {selectedGames}/{totalGames} 个游戏";
            string state;
            if (session.Phase is SessionPhase.Expired or SessionPhase.Failed)
            {
                state = "登录状态需要更新";
            }
            else if (account.LastCheckinAt.HasValue && account.LastCheckinAt.Value.LocalDateTime.Date == DateTime.Today)
            {
                var last = account.LastCheckinSummary;
                state = last.Contains("失败", StringComparison.Ordinal) || last.Contains("异常", StringComparison.Ordinal)
                    ? "今日签到需处理"
                    : last.Contains("成功", StringComparison.Ordinal) || last.Contains("已签到", StringComparison.Ordinal)
                        ? "今日已签到"
                        : "待签到";
            }
            else
            {
                state = "待签到";
            }

            body = $"{pick} · {state}";
        }
        else
        {
            var error = account.MetaValue("roleError");
            body = string.IsNullOrWhiteSpace(error) ? "暂未获取到角色" : "角色查询失败：" + error;
        }

        return showCommunity ? $"{account.Community.DisplayName()} · {body}" : body;
    }

    private LinearLayout BuildStatusChip(SensorStateForSession session)
    {
        int icon = 0;
        Color color;
        Color bg;
        Color border;
        var text = session.Text;
        var showSpinner = false;
        switch (session.Phase)
        {
            case SessionPhase.LoggedIn:
                icon = Resource.Drawable.ic_check_circle;
                color = Palette.Success;
                bg = Palette.SuccessSoft;
                border = Palette.Alpha(Palette.Success, 56/255f);
                break;
            case SessionPhase.Expired:
                icon = Resource.Drawable.ic_alert_triangle;
                color = Palette.Danger;
                bg = Palette.DangerSoft;
                border = Palette.Alpha(Palette.Danger, 56/255f);
                break;
            case SessionPhase.Failed:
                icon = Resource.Drawable.ic_x_circle;
                color = Palette.Danger;
                bg = Palette.DangerSoft;
                border = Palette.Alpha(Palette.Danger, 56/255f);
                break;
            case SessionPhase.PlatformLimited:
                icon = Resource.Drawable.ic_alert_triangle;
                color = Palette.Warning;
                bg = Palette.WarningSoft;
                border = Palette.Alpha(Palette.Warning, 70/255f);
                break;
            case SessionPhase.ManualCompleted:
                icon = Resource.Drawable.ic_check_circle;
                color = Palette.Success;
                bg = Palette.SuccessSoft;
                border = Palette.Alpha(Palette.Success, 56/255f);
                break;
            case SessionPhase.Validating:
            case SessionPhase.Checking:
                color = Palette.Accent;
                bg = Palette.AccentSoft;
                border = Palette.AccentTint(71);
                showSpinner = true;
                break;
            default:
                icon = Resource.Drawable.ic_circle_dashed;
                color = Palette.Text2;
                bg = Palette.InkAlpha(13);
                border = Palette.Line;
                break;
        }

        var chip = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        chip.SetGravity(GravityFlags.CenterVertical);
        chip.SetPadding(UiKit.Dp(7), 0, UiKit.Dp(7), 0);
        chip.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(24));
        chip.Background = UiKit.RoundRect(bg, 999, border, 1);
        if (showSpinner)
        {
            var spinner = new SpinnerView(this);
            spinner.SetColor(color);
            spinner.LayoutParameters = new LinearLayout.LayoutParams(UiKit.Dp(10), UiKit.Dp(10));
            chip.AddView(spinner);
        }
        else
        {
            chip.AddView(UiKit.Icon(this, icon, 11, color));
        }

        var label = UiKit.Text(this, text, 11f, color, bold: true);
        label.SetPadding(UiKit.Dp(4), 0, 0, 0);
        chip.AddView(label);
        return chip;
    }

    // ---------------- 账号菜单 / 游戏选择 / 删除 ----------------

    private void ShowAccountMenu(AccountRecord account)
    {
        OpenModal(card =>
        {
            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            header.SetPadding(0, 0, 0, UiKit.Dp(8));
            header.AddView(new CommunityIconView(this, account.Community, 30));
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            col.SetPadding(UiKit.Dp(10), 0, 0, 0);
            col.AddView(UiKit.Text(this, AccountName(account), 13f, Palette.Text, bold: true));
            col.AddView(UiKit.Text(this, $"{account.Community.DisplayName()} · UID {account.Identity}", 10.5f, Palette.Text3));
            header.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            card.AddView(header);
            card.AddView(UiKit.Divider(this));

            if (account.Community != Community.Netease)
            {
                card.AddView(BuildMenuRow(Resource.Drawable.ic_gamepad, "选择签到游戏…", "勾选要参与签到的角色",
                    null, false, () =>
                    {
                        CloseModal();
                        ShowGameSelectionDialog(account);
                    }));
            }

            card.AddView(BuildMenuRow(Resource.Drawable.ic_checkin,
                IsAccountCompletedToday(account) ? "重新签到这个账号" : "签到这个账号",
                "只签当前账号的已勾选角色",
                null, IsBusy, () =>
                {
                    CloseModal();
                    _ = CheckinSingleAsync(account);
                }));
            card.AddView(BuildMenuRow(Resource.Drawable.ic_refresh, "刷新登录状态", "校验会话并同步昵称与角色",
                null, IsBusy, () =>
                {
                    CloseModal();
                    _ = ValidateSelectedAccountAsync(account);
                }));
            card.AddView(BuildMenuRow(Resource.Drawable.ic_log_in, "重新登录…", "使用新的凭据覆盖当前登录态",
                null, IsBusy, () =>
                {
                    CloseModal();
                    ShowAddMethodDialog(account.Community, account);
                }));
            card.AddView(BuildMenuRow(Resource.Drawable.ic_copy, "复制 UID", account.Identity,
                null, false, () =>
                {
                    CloseModal();
                    CopyToClipboard("UID", account.Identity);
                    ShowToast("已复制 UID");
                }));
            card.AddView(UiKit.Divider(this));
            card.AddView(BuildMenuRow(Resource.Drawable.ic_trash, "删除账号…", "移除账号与本地凭据，不可撤销",
                Palette.Danger, IsBusy, () =>
                {
                    CloseModal();
                    ShowDeleteConfirmDialog(account);
                }));
        });
    }

    private View BuildMenuRow(int iconRes, string title, string subtitle, Color? color, bool disabled, Action onClick)
    {
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(10), UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(12));
        row.SetMinimumHeight(UiKit.Dp(52));
        row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        var tint = color ?? Palette.Text;
        row.AddView(UiKit.Icon(this, iconRes, 20, disabled ? Palette.Text3 : (color ?? Palette.Text2)));
        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.SetPadding(UiKit.Dp(12), 0, 0, 0);
        col.AddView(UiKit.Text(this, title, 14f, disabled ? Palette.Text3 : tint, bold: color.HasValue));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var sub = UiKit.Text(this, subtitle!, 12f, Palette.Text3);
            sub.Ellipsize = TextUtils.TruncateAt.End;
            col.AddView(sub);
        }

        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
        row.Enabled = !disabled;
        row.Background = UiKit.Ripple(UiKit.RoundRect(Color.Transparent, 9), Palette.InkAlpha(20), 9);
        row.Clickable = true;
        row.Click += (_, _) =>
        {
            if (!disabled)
            {
                UiKit.Haptic(row);
                onClick();
            }
        };
        return row;
    }

    private void ShowGameSelectionDialog(AccountRecord account)
    {
        if (account.Roles.Count == 0)
        {
            ShowToast("尚未获取到游戏角色，请先刷新登录状态");
            return;
        }

        var pending = account.Roles.ToDictionary(r => r, r => r.Selected);
        var groups = new List<(string Key, CheckBoxView Parent, List<RoleInfo> Roles, TextView Count)>();

        OpenModal(card =>
        {
            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            header.AddView(new CommunityIconView(this, account.Community, 28));
            var hcol = new LinearLayout(this) { Orientation = Orientation.Vertical };
            hcol.SetPadding(UiKit.Dp(10), 0, 0, 0);
            hcol.AddView(UiKit.Text(this, "选择签到游戏", 15f, Palette.Text, bold: true));
            hcol.AddView(UiKit.Text(this, $"{AccountName(account)} · 勾选要参与签到的游戏角色", 10.5f, Palette.Text3));
            header.AddView(hcol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            card.AddView(header);

            var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            bar.SetPadding(0, UiKit.Dp(10), 0, UiKit.Dp(6));
            var selectAll = new AuroraButton(this, "全选", Resource.Drawable.ic_check, ButtonKind.Secondary, true);
            var selectNone = new AuroraButton(this, "全不选", 0, ButtonKind.Ghost, true);
            bar.AddView(selectAll);
            var noneLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(30)) { LeftMargin = UiKit.Dp(6) };
            bar.AddView(selectNone, noneLp);
            card.AddView(bar);
            card.AddView(UiKit.Divider(this));

            var scroll = new MaxHeightScrollView(this)
            {
                MaxHeight = UiKit.Dp(320),
                VerticalScrollBarEnabled = false,
            };
            var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
            scroll.AddView(list, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));

            var footerCount = UiKit.Text(this, string.Empty, 10.5f, Palette.Text2, mono: true);
            void RefreshState()
            {
                foreach (var group in groups)
                {
                    var selected = group.Roles.Count(r => pending[r]);
                    var all = selected == group.Roles.Count;
                    var partial = selected > 0 && !all;
                    group.Parent.SetState(all, partial, animate: true);
                    group.Count.Text = $"已选 {selected}/{group.Roles.Count}";
                }

                var total = pending.Count(p => p.Value);
                footerCount.Text = $"已选 {total} / {pending.Count} 个角色";
            }

            foreach (var group in account.Roles.GroupBy(r => string.IsNullOrEmpty(r.GameKey) ? r.Game : r.GameKey))
            {
                var roles = group.ToList();
                var gameName = string.IsNullOrWhiteSpace(roles[0].Game) ? group.Key : roles[0].Game;
                var gameRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                gameRow.SetGravity(GravityFlags.CenterVertical);
                gameRow.SetPadding(UiKit.Dp(4), UiKit.Dp(5), UiKit.Dp(8), UiKit.Dp(5));
                var parentCheck = new CheckBoxView(this);
                parentCheck.SetMotion(_motionEnabled);
                gameRow.AddView(parentCheck);
                var iconKey = GameCatalog.IconKeyFor(roles[0].Game, roles[0].GameKey);
                gameRow.AddView(new GameIconView(this, iconKey, 44), new LinearLayout.LayoutParams(UiKit.Dp(44), UiKit.Dp(44)) { LeftMargin = UiKit.Dp(4) });
                var gname = UiKit.Text(this, gameName, 14f, Palette.Text, bold: true);
                gname.SetPadding(UiKit.Dp(9), 0, 0, 0);
                gameRow.AddView(gname, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                var countView = UiKit.Text(this, string.Empty, 10f, Palette.Text3, mono: true);
                gameRow.AddView(countView);
                list.AddView(gameRow);

                foreach (var role in roles)
                {
                    var roleRow = new LinearLayout(this) { Orientation = Orientation.Vertical };
                    // 与 38 dp 游戏图标右缘自然对齐；角色/区服仍各占自己的行。
                    roleRow.SetPadding(UiKit.Dp(66), UiKit.Dp(4), UiKit.Dp(8), UiKit.Dp(4));
                    var roleName = string.IsNullOrWhiteSpace(role.Name) ? "角色" : role.Name;
                    roleRow.AddView(Hierarchy.Truncate(UiKit.Text(this, roleName, 11.5f, Palette.Text)),
                        new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                    var uidDisplay = string.Join(" · ", new[] { role.Server, role.Uid }
                        .Where(p => !string.IsNullOrWhiteSpace(p)));
                    if (!string.IsNullOrWhiteSpace(uidDisplay) || !string.IsNullOrWhiteSpace(role.Uid))
                    {
                        var uidLine = BuildUidCopyLine(
                            string.IsNullOrWhiteSpace(uidDisplay) ? "UID " + role.Uid : uidDisplay,
                            role.Uid, gameName, 10.5f);
                        uidLine.SetPadding(0, UiKit.Dp(2), 0, 0);
                        roleRow.AddView(uidLine, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
                    }
                    list.AddView(roleRow);
                }

                groups.Add((group.Key, parentCheck, roles, countView));
                void ToggleGroup()
                {
                    var selected = roles.Count(r => pending[r]);
                    var target = selected != roles.Count;
                    foreach (var role in roles)
                        pending[role] = target;
                    RefreshState();
                }
                parentCheck.Click += (_, _) => ToggleGroup();
                gameRow.Clickable = true;
                gameRow.Click += (_, _) => ToggleGroup();
                list.AddView(UiKit.Divider(this, Palette.LineTint(14)));
            }

            card.AddView(scroll);

            card.AddView(UiKit.Divider(this));
            var footer = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            footer.SetGravity(GravityFlags.CenterVertical);
            footer.SetPadding(0, UiKit.Dp(10), 0, 0);
            footer.AddView(footerCount, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
            cancel.Click += (_, _) => CloseModal();
            footer.AddView(cancel);
            var save = new AuroraButton(this, "保存选择", Resource.Drawable.ic_check, ButtonKind.Primary);
            var saveLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36)) { LeftMargin = UiKit.Dp(8) };
            footer.AddView(save, saveLp);
            card.AddView(footer);

            selectAll.Click += (_, _) =>
            {
                foreach (var role in account.Roles)
                    pending[role] = true;
                RefreshState();
            };
            selectNone.Click += (_, _) =>
            {
                foreach (var role in account.Roles)
                    pending[role] = false;
                RefreshState();
            };
            save.Click += (_, _) =>
            {
                var snapshot = pending.ToList();
                foreach (var (role, value) in snapshot)
                    role.Selected = value;
                _store.Save(_profile);
                CloseModal();
                var selectedCount = account.Roles.Count(r => r.Selected);
                SetStatus($"已更新游戏选择：{AccountName(account)}（已勾选 {selectedCount} 个角色）");
                UpdateStatusBar();
                _pageHost.Post(() =>
                {
                    if (!IsDestroyed)
                        RenderPage();
                });
                ShowToast("已保存游戏选择");
            };

            RefreshState();
        });
    }

    private void ShowDeleteConfirmDialog(AccountRecord account)
    {
        OpenModal(card =>
        {
            var iconBox = new FrameLayout(this);
            iconBox.Background = UiKit.RoundRect(Palette.DangerSoft, 12, Palette.Alpha(Palette.Danger, 0.22f), 1);
            var icon = UiKit.Icon(this, Resource.Drawable.ic_alert_triangle, 22, Palette.Danger);
            icon.LayoutParameters = new FrameLayout.LayoutParams(UiKit.Dp(22), UiKit.Dp(22)) { Gravity = GravityFlags.Center };
            iconBox.AddView(icon);
            var boxLp = new FrameLayout.LayoutParams(UiKit.Dp(42), UiKit.Dp(42)) { BottomMargin = UiKit.Dp(12) };
            card.AddView(iconBox, boxLp);

            card.AddView(UiKit.Text(this, "删除账号？", 16f, Palette.Text, bold: true));
            var message = UiKit.Text(this,
                $"将删除「{AccountName(account)}」（{account.Community.DisplayName()}）及本地保存的登录凭据。此操作无法撤销。",
                11.5f, Palette.Text2);
            message.SetPadding(0, UiKit.Dp(8), 0, 0);
            message.SetLineSpacing(0, 1.45f);
            card.AddView(message);

            var actions = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            actions.SetGravity(GravityFlags.End);
            actions.SetPadding(0, UiKit.Dp(16), 0, 0);
            var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
            cancel.Click += (_, _) => CloseModal();
            actions.AddView(cancel);
            var delete = new AuroraButton(this, "删除账号", Resource.Drawable.ic_trash, ButtonKind.DangerFilled);
            var delLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36)) { LeftMargin = UiKit.Dp(8) };
            actions.AddView(delete, delLp);
            card.AddView(actions);
            delete.Click += (_, _) =>
            {
                _profile.Accounts.Remove(account);
                _sessionState.Remove(account.Id);
                _collapsed.Remove(account.Id);
                _infoSnapshots.RemoveAll(s => s.AccountId == account.Id);
                _battleSnapshots.RemoveAll(s => s.AccountId == account.Id);
                StaminaReminderNotifier.RemoveAccountState(this, account.Id);
                _refreshHealth.Remove(account.Id);
                try { _refreshHealthStore.Save(_refreshHealth); } catch { /* 清理失败不影响删除账号 */ }
                if (_selectedAccountId == account.Id)
                    _selectedAccountId = null;
                _store.Save(_profile);
                CloseModal();
                RebuildNav();
                SetStatus("已删除账号：" + AccountName(account));
                UpdateStatusBar();
                RenderPage();
                ShowToast("已删除账号");
            };
        });
    }

    private void CopyToClipboard(string label, string value)
    {
        var manager = GetSystemService(ClipboardService) as global::Android.Content.ClipboardManager;
        if (manager != null)
            manager.PrimaryClip = ClipData.NewPlainText(label, value);
    }
}
