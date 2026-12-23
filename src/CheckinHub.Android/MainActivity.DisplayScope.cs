using Android.Text;
using Android.Views;
using Android.Widget;
using CheckinHub.Android.Ui;
using CheckinHub.Core.Models;
using Orientation = Android.Widget.Orientation;

namespace CheckinHub.Android;

public partial class MainActivity
{
    private bool IsSnapshotSelected(GameInfoSnapshot snapshot)
    {
        var account = _profile.Accounts.FirstOrDefault(a => a.Id == snapshot.AccountId);
        if (account == null)
            return false;
        if (account.Roles.Count == 0)
            return true;
        var match = account.Roles.FirstOrDefault(r =>
                        r.Uid == snapshot.Uid &&
                        (string.IsNullOrWhiteSpace(snapshot.RoleName) || r.Name == snapshot.RoleName))
                    ?? account.Roles.FirstOrDefault(r =>
                        !string.IsNullOrWhiteSpace(r.Name) && r.Name == snapshot.RoleName);
        return match?.Selected ?? false;
    }

    private List<GameInfoSnapshot> SelectedInfoSnapshots(Community? community = null)
        => _infoSnapshots.Where(s => (!community.HasValue || s.Community == community.Value) && IsSnapshotSelected(s)).ToList();

    private List<BattleRecordSnapshot> SelectedBattleSnapshots(Community? community = null)
        => _battleSnapshots.Where(s =>
        {
            if (community.HasValue && s.Community != community.Value)
                return false;
            var account = _profile.Accounts.FirstOrDefault(a => a.Id == s.AccountId);
            if (account == null)
                return false;
            if (account.Roles.Count == 0)
                return true;
            var match = account.Roles.FirstOrDefault(r =>
                            r.Uid == s.Uid && (string.IsNullOrWhiteSpace(s.RoleName) || r.Name == s.RoleName))
                        ?? account.Roles.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.Name) && r.Name == s.RoleName);
            return match?.Selected ?? false;
        }).ToList();

    private bool HasSelectedRoles(Community? community = null)
        => _profile.Accounts.Any(a => (!community.HasValue || a.Community == community.Value) && a.Roles.Any(r => r.Selected));

    private int TotalRoleCount()
        => _profile.Accounts.Sum(a => a.Roles.Count);

    private int SelectedRoleCount()
        => _profile.Accounts.Sum(a => a.Roles.Count(r => r.Selected));

    private HashSet<string> SelectedGachaGameKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var account in _profile.Accounts)
        {
            var roles = account.Roles.Count > 0
                ? account.Roles.Where(r => r.Selected).ToList()
                : account.Roles.ToList();
            foreach (var role in roles)
            {
                if (account.Community == Community.Kuro)
                {
                    if (role.GameKey == "3" || (role.Game ?? string.Empty).Contains("鸣潮", StringComparison.Ordinal))
                        keys.Add("wuwa");
                    continue;
                }
                if (account.Community != Community.MiHoYo)
                    continue;
                var biz = role.GameKey;
                var game = role.Game ?? string.Empty;
                if (biz == "hk4e_cn" || game.Contains("原神", StringComparison.Ordinal))
                    keys.Add("genshin");
                else if (biz == "hkrpg_cn" || game.Contains("星穹", StringComparison.Ordinal))
                    keys.Add("hsr");
                else if (biz == "nap_cn" || game.Contains("绝区零", StringComparison.Ordinal))
                    keys.Add("zzz");
            }
        }
        return keys;
    }

    // ---------------- 总览顶部：选择显示游戏 ----------------

    private View BuildDisplaySelectionEntry()
    {
        var total = TotalRoleCount();
        var selected = SelectedRoleCount();
        var panel = UiKit.GlassPanel(this);
        var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetPadding(UiKit.Dp(12), UiKit.Dp(10), UiKit.Dp(10), UiKit.Dp(10));
        row.Clickable = true;
        row.Background = UiKit.Ripple(null, Palette.InkAlpha(14), 14);

        var iconBox = new FrameLayout(this);
        iconBox.Background = UiKit.RoundRect(Palette.AccentSoft, 10, Palette.Alpha(Palette.Accent, 0.2f), 1);
        var icon = UiKit.Icon(this, Resource.Drawable.ic_check, 15, Palette.Accent);
        iconBox.AddView(icon, new FrameLayout.LayoutParams(UiKit.Dp(15), UiKit.Dp(15)) { Gravity = GravityFlags.Center });
        row.AddView(iconBox, new LinearLayout.LayoutParams(UiKit.Dp(30), UiKit.Dp(30)) { RightMargin = UiKit.Dp(9) });

        var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
        col.AddView(UiKit.Text(this, "选择显示游戏", 12.5f, Palette.Text, bold: true));
        var subtitle = total == 0
            ? "还没有可选角色，先刷新登录状态。"
            : $"已选 {selected} / {total} 个角色 · 总览只显示勾选内容";
        var sub = UiKit.Text(this, subtitle, 10.5f, Palette.Text3);
        sub.SetPadding(0, UiKit.Dp(2), 0, 0);
        col.AddView(sub);
        row.AddView(col, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));

        var action = UiKit.Text(this, "调整", 11f, Palette.Accent, bold: true);
        action.SetPadding(UiKit.Dp(8), UiKit.Dp(4), UiKit.Dp(4), UiKit.Dp(4));
        row.AddView(action);
        row.AddView(UiKit.Icon(this, Resource.Drawable.ic_arrow_right, 14, Palette.Text3));

        row.Click += (_, _) =>
        {
            UiKit.Haptic(row);
            OpenDisplayGameSelectionDialog();
        };
        panel.AddView(row);
        return panel;
    }

    private void OpenDisplayGameSelectionDialog()
    {
        var roles = _profile.Accounts.SelectMany(a => a.Roles).ToList();
        if (roles.Count == 0)
        {
            ShowToast("还没有读取到游戏角色，请先刷新登录状态");
            return;
        }

        var pending = roles.ToDictionary(r => r, r => r.Selected);
        var rows = new List<(RoleInfo Role, CheckBoxView Box)>();
        var groupBoxes = new List<(List<RoleInfo> Roles, CheckBoxView Parent, TextView Count)>();
        OpenModal(card =>
        {
            var header = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            header.SetGravity(GravityFlags.CenterVertical);
            header.AddView(UiKit.Icon(this, Resource.Drawable.ic_check, 23, Palette.Accent));
            var hcol = new LinearLayout(this) { Orientation = Orientation.Vertical };
            hcol.SetPadding(UiKit.Dp(10), 0, 0, 0);
            hcol.AddView(UiKit.Text(this, "选择显示游戏", 15f, Palette.Text, bold: true));
            hcol.AddView(UiKit.Text(this, "总览只显示勾选的角色；与社区页勾选保持同步", 10.5f, Palette.Text3));
            header.AddView(hcol, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            card.AddView(header);

            var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            bar.SetPadding(0, UiKit.Dp(10), 0, UiKit.Dp(6));
            var selectAll = new AuroraButton(this, "全选", Resource.Drawable.ic_check, ButtonKind.Secondary, true);
            var selectNone = new AuroraButton(this, "全不选", 0, ButtonKind.Ghost, true);
            bar.AddView(selectAll);
            bar.AddView(selectNone, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(30))
            {
                LeftMargin = UiKit.Dp(6),
            });
            card.AddView(bar);
            card.AddView(UiKit.Divider(this));

            var scroll = new MaxHeightScrollView(this)
            {
                MaxHeight = UiKit.Dp(330),
                VerticalScrollBarEnabled = false,
            };
            var list = new LinearLayout(this) { Orientation = Orientation.Vertical };
            scroll.AddView(list, new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent));
            card.AddView(scroll);

            var footerCount = UiKit.Text(this, string.Empty, 10.5f, Palette.Text2, mono: true);
            void RefreshState()
            {
                foreach (var (role, box) in rows)
                    box.SetState(pending[role], animate: true);
                foreach (var group in groupBoxes)
                {
                    var selected = group.Roles.Count(r => pending[r]);
                    var all = selected == group.Roles.Count;
                    var partial = selected > 0 && !all;
                    group.Parent.SetState(all, partial, animate: true);
                    group.Count.Text = $"已选 {selected}/{group.Roles.Count}";
                }
                var totalSelected = pending.Count(p => p.Value);
                footerCount.Text = $"已选 {totalSelected} / {pending.Count} 个角色";
            }

            foreach (var account in _profile.Accounts)
            {
                if (account.Roles.Count == 0)
                    continue;
                var accHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                accHead.SetGravity(GravityFlags.CenterVertical);
                accHead.SetPadding(UiKit.Dp(2), UiKit.Dp(8), UiKit.Dp(4), UiKit.Dp(4));
                accHead.AddView(new CommunityIconView(this, account.Community, 18));
                var accName = UiKit.Text(this, $"{account.Community.DisplayName()} · {AccountName(account)}", 11.5f, Palette.Text2, bold: true);
                accName.SetPadding(UiKit.Dp(7), 0, 0, 0);
                accHead.AddView(accName);
                list.AddView(accHead);

                foreach (var group in account.Roles.GroupBy(r => string.IsNullOrEmpty(r.GameKey) ? r.Game : r.GameKey))
                {
                    var groupRoles = group.ToList();
                    var gameName = string.IsNullOrWhiteSpace(groupRoles[0].Game) ? group.Key : groupRoles[0].Game;
                    var gameRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                    gameRow.SetGravity(GravityFlags.CenterVertical);
                    gameRow.SetPadding(UiKit.Dp(8), UiKit.Dp(5), UiKit.Dp(8), UiKit.Dp(5));
                    var parent = new CheckBoxView(this);
                    parent.SetMotion(_motionEnabled);
                    gameRow.AddView(parent);
                    gameRow.AddView(new GameIconView(this, GameCatalog.IconKeyFor(groupRoles[0].Game, groupRoles[0].GameKey), 20),
                        new LinearLayout.LayoutParams(UiKit.Dp(20), UiKit.Dp(20)) { LeftMargin = UiKit.Dp(8) });
                    var gname = UiKit.Text(this, gameName, 12.5f, Palette.Text, bold: true);
                    gname.SetPadding(UiKit.Dp(7), 0, 0, 0);
                    gameRow.AddView(gname, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                    var count = UiKit.Text(this, string.Empty, 10f, Palette.Text3, mono: true);
                    gameRow.AddView(count);
                    list.AddView(gameRow);

                    foreach (var role in groupRoles)
                    {
                        var roleRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                        roleRow.SetGravity(GravityFlags.CenterVertical);
                        roleRow.SetPadding(UiKit.Dp(30), UiKit.Dp(3), UiKit.Dp(8), UiKit.Dp(3));
                        var cb = new CheckBoxView(this);
                        cb.SetMotion(_motionEnabled);
                        roleRow.AddView(cb);
                        var meta = string.Join(" · ", new[] { role.Name, role.Server, role.Uid }
                            .Where(p => !string.IsNullOrWhiteSpace(p)));
                        var metaView = UiKit.Text(this, string.IsNullOrWhiteSpace(meta) ? "角色" : meta, 11.5f, Palette.Text2);
                        metaView.SetPadding(UiKit.Dp(6), 0, 0, 0);
                        metaView.Ellipsize = TextUtils.TruncateAt.End;
                        roleRow.AddView(metaView, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
                        list.AddView(roleRow);
                        rows.Add((role, cb));
                        var r = role;
                        roleRow.Click += (_, _) =>
                        {
                            pending[r] = !pending[r];
                            RefreshState();
                        };
                        cb.Click += (_, _) =>
                        {
                            pending[r] = !pending[r];
                            RefreshState();
                        };
                    }

                    groupBoxes.Add((groupRoles, parent, count));
                    parent.Click += (_, _) =>
                    {
                        var selected = groupRoles.Count(r => pending[r]);
                        var target = selected != groupRoles.Count;
                        foreach (var role in groupRoles)
                            pending[role] = target;
                        RefreshState();
                    };
                    list.AddView(UiKit.Divider(this, Palette.LineTint(14)));
                }
            }

            var footer = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            footer.SetGravity(GravityFlags.CenterVertical);
            footer.SetPadding(0, UiKit.Dp(10), 0, 0);
            footer.AddView(footerCount, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f));
            var cancel = new AuroraButton(this, "取消", 0, ButtonKind.Secondary);
            cancel.Click += (_, _) => CloseModal();
            footer.AddView(cancel);
            var save = new AuroraButton(this, "保存选择", Resource.Drawable.ic_check, ButtonKind.Primary);
            footer.AddView(save, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, UiKit.Dp(36))
            {
                LeftMargin = UiKit.Dp(8),
            });
            card.AddView(footer);

            selectAll.Click += (_, _) =>
            {
                foreach (var role in roles)
                    pending[role] = true;
                RefreshState();
            };
            selectNone.Click += (_, _) =>
            {
                foreach (var role in roles)
                    pending[role] = false;
                RefreshState();
            };
            save.Click += (_, _) =>
            {
                foreach (var (role, value) in pending)
                    role.Selected = value;
                _store.Save(_profile);
                CloseModal();
                SetStatus($"已更新总览显示范围：{SelectedRoleCount()}/{TotalRoleCount()} 个角色");
                UpdateStatusBar();
                RenderPage();
                ShowToast("已保存显示范围");
            };
            RefreshState();
        });
    }
}
