using System.Drawing.Drawing2D;
using CheckinHub.App.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using CheckinHub.Core.Services;
using CheckinHub.Core.Storage;

namespace CheckinHub.App;

internal sealed class MainForm : Form
{
    private static readonly Community[] Communities =
    {
        Community.MiHoYo, Community.Kuro, Community.Skland, Community.Netease,
    };

    private readonly ProfileStore _store;
    private readonly AppProfile _profile;
    private readonly AdapterRegistry _registry;
    private readonly CheckinService _checkinService;
    private readonly SklandDeviceIdProvider _deviceIds;
    private readonly Dictionary<Community, CommunityCard> _cards = new();
    private readonly Dictionary<string, SessionState> _sessionState = new();

    private readonly Panel _content = new();
    private readonly Panel _accountsPanel = new();
    private readonly Panel _resultsPanel = new();
    private readonly Panel _headerPanel = new();
    private readonly Panel _sidebarPanel = new();

    private readonly Label _communityTitle = new();
    private readonly Label _statusLabel = new();
    private readonly Label _emptyHint = new();
    private readonly ListView _accountList = new();
    private readonly ListView _resultList = new();
    private readonly Panel _toolbar = new();
    private Button _addButton = null!;
    private Button _checkinButton = null!;
    private Button _checkinAllButton = null!;
    private Button _refreshButton = null!;
    private Button _gameSelectButton = null!;
    private Button _removeButton = null!;
    private CheckBox _autoCheckin = null!;
    private Community _selected = Community.MiHoYo;
    private bool _busy;

    public MainForm()
    {
        _store = new ProfileStore();
        _profile = _store.Load();
        // 提前创建窗口句柄：森空岛设备指纹需要在 UI 线程上用 WebView2 获取
        _ = Handle;
        _deviceIds = new SklandDeviceIdProvider(this, _store.DataDirectory);
        NeteaseSignedExchange.Install(this, _store.DataDirectory);
        _registry = new AdapterRegistry(new ICommunityAdapter[]
        {
            new MiHoYoAdapter(() => _profile.Settings.DeviceId),
            new KuroAdapter(),
            new SklandAdapter(_deviceIds),
            new NeteaseAdapter(),
        });
        _checkinService = new CheckinService(_registry);

        SuspendLayout();
        Text = "CheckinHub · 多社区一键签到";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(1120, 720);
        MinimumSize = new Size(960, 620);
        BackColor = Theme.Background;
        Font = Theme.BaseFont;
        DoubleBuffered = true;

        BuildHeader();
        BuildSidebar();
        BuildContent();
        BuildStatusBar();

        // 停靠顺序：Header(上) → 状态栏(下) → 侧边栏(左) → 内容(Fill)
        Controls.SetChildIndex(_content, 0);
        Controls.SetChildIndex(_statusLabel, 1);
        Controls.SetChildIndex(_sidebarPanel, 2);
        Controls.SetChildIndex(_headerPanel, 3);

        ResumeLayout();

        Resize += (_, _) => LayoutContent();
        Shown += OnShownAsync;
    }

    // ---------------- 界面构建 ----------------

    private void BuildHeader()
    {
        var header = _headerPanel;
        header.Dock = DockStyle.Top;
        header.Height = 86;
        header.BackColor = Theme.Surface;
        header.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, 0, header.Height - 1, header.Width, header.Height - 1);
        };

        var title = new Label
        {
            Text = "CheckinHub",
            Font = Theme.TitleFont,
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(28, 18),
        };

        var subtitle = new Label
        {
            Text = "米游社 · 库街区 · 森空岛 · 网易大神　一键登录与签到",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(30, 54),
        };

        var version = new Label
        {
            Text = "v1.0.0",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextMuted,
            AutoSize = true,
        };

        header.Controls.AddRange(new Control[] { title, subtitle, version });
        header.Resize += (_, _) => version.Location = new Point(header.Width - version.Width - 30, 34);
        Controls.Add(header);
    }

    private void BuildSidebar()
    {
        var sidebar = _sidebarPanel;
        sidebar.Dock = DockStyle.Left;
        sidebar.Width = 248;
        sidebar.BackColor = Theme.Surface;
        sidebar.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawLine(pen, sidebar.Width - 1, 0, sidebar.Width - 1, sidebar.Height);
        };

        var navLabel = new Label
        {
            Text = "社区",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextMuted,
            AutoSize = true,
            Location = new Point(22, 20),
        };

        var cardsPanel = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Location = new Point(12, 46),
            Size = new Size(224, 312),
            BackColor = Theme.Surface,
        };

        foreach (var community in Communities)
        {
            var card = new CommunityCard(community) { Width = 220, Margin = new Padding(0, 0, 0, 8) };
            card.Click += (_, _) => SelectCommunity(community);
            _cards[community] = card;
            cardsPanel.Controls.Add(card);
        }

        _autoCheckin = new CheckBox
        {
            Text = "启动时自动签到",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Checked = _profile.Settings.AutoCheckinOnStartup,
        };
        _autoCheckin.CheckedChanged += (_, _) =>
        {
            _profile.Settings.AutoCheckinOnStartup = _autoCheckin.Checked;
            _store.Save(_profile);
        };

        var dataLabel = new Label
        {
            Text = "凭据使用 Windows DPAPI 加密保存在本地 data 目录",
            Font = new Font("Microsoft YaHei UI", 7.5F),
            ForeColor = Theme.TextMuted,
            AutoSize = false,
            Size = new Size(210, 46),
            Location = new Point(12, 42),
        };

        var autoHost = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 122,
            BackColor = Theme.Surface,
        };
        _autoCheckin.Location = new Point(12, 10);
        autoHost.Controls.Add(_autoCheckin);
        autoHost.Controls.Add(dataLabel);

        sidebar.Controls.Add(autoHost);
        sidebar.Controls.Add(cardsPanel);
        sidebar.Controls.Add(navLabel);
        Controls.Add(sidebar);
    }

    private void BuildContent()
    {
        _content.Dock = DockStyle.Fill;
        _content.BackColor = Theme.Background;
        _content.Padding = new Padding(22, 14, 22, 10);

        // 工具栏
        _toolbar.BackColor = Theme.Background;

        _communityTitle.Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold);
        _communityTitle.ForeColor = Theme.TextPrimary;
        _communityTitle.AutoSize = true;
        _communityTitle.Location = new Point(0, 10);

        _addButton = Theme.CreateButton("添加账号", Theme.ButtonKind.Primary);
        _addButton.Width = 88;
        _addButton.Click += (_, _) => ShowAddMenu();

        _checkinButton = Theme.CreateButton("一键签到", Theme.ButtonKind.Secondary);
        _checkinButton.Width = 80;
        _checkinButton.Click += async (_, _) => await CheckinCommunityAsync();

        _checkinAllButton = Theme.CreateButton("全部签到", Theme.ButtonKind.Secondary);
        _checkinAllButton.Width = 80;
        _checkinAllButton.Click += async (_, _) => await CheckinAllAsync();

        _refreshButton = Theme.CreateButton("校验登录态", Theme.ButtonKind.Secondary);
        _refreshButton.Width = 96;
        _refreshButton.Click += async (_, _) => await ValidateAllAsync();

        _gameSelectButton = Theme.CreateButton("选择游戏", Theme.ButtonKind.Secondary);
        _gameSelectButton.Width = 80;
        _gameSelectButton.Click += (_, _) => SelectGamesForSelectedAccount();

        _removeButton = Theme.CreateButton("删除账号", Theme.ButtonKind.Danger);
        _removeButton.Width = 80;
        _removeButton.Click += (_, _) => RemoveSelectedAccount();

        _toolbar.Controls.AddRange(new Control[]
        {
            _communityTitle, _addButton, _checkinButton, _checkinAllButton, _gameSelectButton, _refreshButton,
            _removeButton,
        });

        // 账号列表
        _accountsPanel.BackColor = Theme.Surface;
        _accountsPanel.Paint += (_, e) => PaintCardBorder(e.Graphics, _accountsPanel);

        var accountHeader = MakeSectionLabel("账号");
        _accountList.Location = new Point(16, 42);
        Theme.StyleListView(_accountList);
        _accountList.Columns.Add("账号", 170);
        _accountList.Columns.Add("游戏角色", 260);
        _accountList.Columns.Add("登录状态", 90);
        _accountList.Columns.Add("上次签到", 110);
        _accountList.Columns.Add("签到结果", 220);
        _accountList.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                ToggleRoleAt(e.X, e.Y);
        };
        _accountList.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Space || _accountList.SelectedItems.Count == 0)
                return;
            if (_accountList.SelectedItems[0].Tag is RowRef { Role: not null } row)
            {
                ToggleRoleSelection(row.Account, row.Role!);
                e.Handled = true;
            }
        };
        _accountList.Resize += (_, _) => FitColumns(_accountList);
        _accountList.SelectedIndexChanged += (_, _) => UpdateButtons();
        _accountList.ContextMenuStrip = BuildAccountMenu();
        _accountList.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Right)
                return;
            var item = _accountList.GetItemAt(e.X, e.Y);
            if (item == null)
                return;
            _accountList.SelectedItems.Clear();
            item.Selected = true;
        };

        _emptyHint.Text = "还没有账号，点击右上角「添加账号」开始";
        _emptyHint.Font = Theme.BaseFont;
        _emptyHint.ForeColor = Theme.TextMuted;
        _emptyHint.TextAlign = ContentAlignment.MiddleCenter;
        _emptyHint.Visible = false;

        _accountsPanel.Controls.Add(accountHeader);
        _accountsPanel.Controls.Add(_emptyHint);
        _accountsPanel.Controls.Add(_accountList);

        // 结果列表
        _resultsPanel.BackColor = Theme.Surface;
        _resultsPanel.Paint += (_, e) => PaintCardBorder(e.Graphics, _resultsPanel);

        var resultHeader = MakeSectionLabel("签到结果");
        _resultList.Location = new Point(16, 42);
        Theme.StyleListView(_resultList);
        _resultList.Columns.Add("时间", 76);
        _resultList.Columns.Add("账号", 130);
        _resultList.Columns.Add("步骤", 86);
        _resultList.Columns.Add("游戏 / 角色", 170);
        _resultList.Columns.Add("结果", 70);
        _resultList.Columns.Add("说明", 360);
        _resultList.Resize += (_, _) => FitColumns(_resultList);

        _resultsPanel.Controls.Add(resultHeader);
        _resultsPanel.Controls.Add(_resultList);

        _content.Controls.AddRange(new Control[] { _toolbar, _accountsPanel, _resultsPanel });
        Controls.Add(_content);
    }

    private void BuildStatusBar()
    {
        _statusLabel.Dock = DockStyle.Bottom;
        _statusLabel.Height = 26;
        _statusLabel.TextAlign = ContentAlignment.MiddleLeft;
        _statusLabel.Font = Theme.SmallFont;
        _statusLabel.ForeColor = Theme.TextMuted;
        _statusLabel.Padding = new Padding(24, 0, 0, 0);
        _statusLabel.Text = "就绪";
        Controls.Add(_statusLabel);
    }

    private static Label MakeSectionLabel(string text) => new()
    {
        Text = text,
        Font = Theme.SectionFont,
        ForeColor = Theme.TextPrimary,
        AutoSize = true,
        Location = new Point(16, 14),
    };

    private static void PaintCardBorder(Graphics graphics, Control control)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Theme.RoundedRect(
            new Rectangle(1, 1, control.Width - 2, control.Height - 2), 10);
        using var pen = new Pen(Theme.Border);
        graphics.DrawPath(pen, path);
    }

    private void LayoutContent()
    {
        if (_content.ClientSize.Width <= 0)
            return;

        var width = _content.ClientSize.Width - _content.Padding.Horizontal;
        var height = _content.ClientSize.Height - _content.Padding.Vertical;
        var left = _content.Padding.Left;
        var top = _content.Padding.Top;

        _toolbar.SetBounds(left, top, width, 46);
        LayoutToolbar();

        var accountsHeight = Math.Max(190, (int)(height * 0.38));
        _accountsPanel.SetBounds(left, top + 50, width, accountsHeight);

        var resultsTop = top + 50 + accountsHeight + 14;
        _resultsPanel.SetBounds(left, resultsTop, width, Math.Max(120, height - (resultsTop - top) - 14));

        _accountList.SetBounds(16, 42, _accountsPanel.Width - 32, _accountsPanel.Height - 58);
        _emptyHint.SetBounds(16, 70, _accountsPanel.Width - 32, _accountsPanel.Height - 86);
        _resultList.SetBounds(16, 42, _resultsPanel.Width - 32, _resultsPanel.Height - 58);

        FitColumns(_accountList);
        FitColumns(_resultList);
    }

    private void LayoutToolbar()
    {
        var right = _toolbar.Width;
        var buttons = new[]
        {
            _removeButton, _refreshButton, _gameSelectButton, _checkinAllButton, _checkinButton, _addButton,
        };
        foreach (var button in buttons)
        {
            right -= button.Width + 8;
            button.Location = new Point(right, 7);
        }

        _communityTitle.Text = _selected.DisplayName() + " 账号";
    }

    private static void FitColumns(ListView listView)
    {
        if (listView.Columns.Count == 0)
            return;

        var total = 0;
        for (var i = 0; i < listView.Columns.Count - 1; i++)
            total += listView.Columns[i].Width;

        var remaining = listView.ClientSize.Width - total - 4;
        listView.Columns[^1].Width = Math.Max(150, remaining);
    }

    // ---------------- 行为 ----------------

    private async void OnShownAsync(object? sender, EventArgs e)
    {
        LayoutContent();
        SelectCommunity(Community.MiHoYo);
        RefreshAccountList();
        UpdateCards();

        _statusLabel.Text = "正在恢复上次的登录状态…";
        await ValidateAllAsync(silent: true);

        if (_profile.Settings.AutoCheckinOnStartup && _profile.Accounts.Count > 0)
            await RunCheckinAsync(_profile.Accounts, "启动自动签到");
    }

    private void SelectCommunity(Community community)
    {
        _selected = community;
        foreach (var (key, card) in _cards)
            card.Selected = key == community;
        RefreshAccountList();
        LayoutToolbar();
        UpdateButtons();
    }

    private void UpdateCards()
    {
        foreach (var (community, card) in _cards)
            card.AccountCount = _profile.Accounts.Count(a => a.Community == community);
    }

    private void RefreshAccountList()
    {
        _accountList.BeginUpdate();
        _accountList.Items.Clear();
        foreach (var account in _profile.Accounts.Where(a => a.Community == _selected))
        {
            var state = _sessionState.TryGetValue(account.Id, out var value)
                ? value
                : new SessionState("待校验", Theme.TextPrimary);

            var item = new ListViewItem(string.IsNullOrEmpty(account.DisplayName) ? "未命名账号" : account.DisplayName)
            {
                Tag = new RowRef(account, null),
                ForeColor = state.Color,
            };
            item.SubItems.Add(RoleColumnText(account));
            item.SubItems.Add(state.Text);
            item.SubItems.Add(account.LastCheckinAt?.ToString("MM-dd HH:mm") ?? "—");
            item.SubItems.Add(string.IsNullOrEmpty(account.LastCheckinSummary) ? "—" : account.LastCheckinSummary);
            _accountList.Items.Add(item);

            foreach (var role in account.Roles)
            {
                var child = new ListViewItem("　" + (role.Selected ? "☑ " : "☐ ") + role.Game)
                {
                    Tag = new RowRef(account, role),
                    ForeColor = role.Selected ? Theme.TextSecondary : Theme.TextMuted,
                };
                child.SubItems.Add(string.Join(" · ", new[] { role.Name, role.Uid, role.Server }
                    .Where(part => !string.IsNullOrWhiteSpace(part))));
                child.SubItems.Add(string.Empty);
                child.SubItems.Add(string.Empty);
                child.SubItems.Add(string.Empty);
                _accountList.Items.Add(child);
            }
        }

        _accountList.EndUpdate();
        _emptyHint.Visible = !_profile.Accounts.Any(a => a.Community == _selected);
        UpdateButtons();
        FitColumns(_accountList);
    }

    private static string RoleColumnText(AccountRecord account)
    {
        if (account.Roles.Count > 0)
        {
            var selectedGames = account.Roles.Where(r => r.Selected).Select(r => r.Game).Distinct().ToList();
            var summary = selectedGames.Count > 0
                ? "已选：" + string.Join("、", selectedGames)
                : "未选择游戏";
            return $"{summary}（共 {account.Roles.Count} 个角色）";
        }

        return account.MetaValue("roleError") is { Length: > 0 } error ? "角色查询失败：" + error : "未读取到角色";
    }

    private void ToggleRoleAt(int x, int y)
    {
        var item = _accountList.GetItemAt(x, y);
        if (item?.Tag is not RowRef { Role: not null } row)
            return;

        // 角色子项的文本以“☑/☐”开头，只有点击勾选框附近才切换，避免误触。
        if (x - item.Bounds.Left > 46)
            return;

        ToggleRoleSelection(row.Account, row.Role!);
    }

    private void ToggleRoleSelection(AccountRecord account, RoleInfo role)
    {
        role.Selected = !role.Selected;
        _store.Save(_profile);
        RefreshAccountList();
        foreach (ListViewItem item in _accountList.Items)
        {
            if (item.Tag is RowRef r &&
                ReferenceEquals(r.Account, account) &&
                ReferenceEquals(r.Role, role))
            {
                item.Selected = true;
                item.Focused = true;
                _accountList.FocusedItem = item;
                break;
            }
        }

        _statusLabel.Text = $"{(role.Selected ? "已勾选" : "已取消勾选")}游戏：{role.Game}（{role.Name}）";
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var hasAccounts = _accountList.Items.Count > 0;
        _checkinButton.Enabled = hasAccounts && !_busy;
        _checkinAllButton.Enabled = _profile.Accounts.Count > 0 && !_busy;
        _refreshButton.Enabled = _profile.Accounts.Count > 0 && !_busy;
        _gameSelectButton.Enabled = hasAccounts && !_busy && _profile.Accounts.Any(a => a.Community == _selected);
        _addButton.Enabled = !_busy;
        _removeButton.Enabled = hasAccounts && !_busy;
    }

    private async Task ValidateAllAsync(bool silent = false)
    {
        if (_busy || _profile.Accounts.Count == 0)
        {
            if (!silent && _profile.Accounts.Count == 0)
                _statusLabel.Text = "还没有任何账号";
            return;
        }

        SetBusy(true);
        var accounts = _profile.Accounts.ToList();
        var index = 0;
        foreach (var account in accounts)
        {
            index++;
            _statusLabel.Text = $"正在校验登录态 {index}/{accounts.Count}：{account.DisplayName}";
            await ValidateAccountAsync(account);
        }

        _store.Save(_profile);
        RefreshAccountList();
        UpdateCards();
        var valid = accounts.Count(a => _sessionState.TryGetValue(a.Id, out var s) && s.Text == "已登录");
        _statusLabel.Text = $"登录态校验完成：{valid}/{accounts.Count} 个账号在线 · {DateTime.Now:HH:mm:ss}";
        SetBusy(false);
    }

    private async Task ValidateAccountAsync(AccountRecord account)
    {
        SetSessionState(account.Id, "校验中…", Theme.TextSecondary);
        var adapter = _registry.Get(account.Community);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var check = await adapter.ValidateAsync(account, cts.Token);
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

                SetSessionState(account.Id, "已登录", Theme.Success);
            }
            else
            {
                SetSessionState(account.Id, "登录已过期", Theme.Danger);
                account.LastCheckinSummary = check.Message;
            }
        }
        catch (Exception ex)
        {
            SetSessionState(account.Id, "校验失败", Theme.Danger);
            account.LastCheckinSummary = ex.Message;
        }

        RefreshAccountRow(account);
    }

    /// <summary>
    /// 合并重新拉取到的角色与本地保存的选择：保留用户对同名角色的勾选，
    /// 但适配器标记为不支持签到的角色（新 RoleInfo.Selected=false）一律不默认勾选。
    /// </summary>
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

    private void SetSessionState(string accountId, string text, Color color)
    {
        _sessionState[accountId] = new SessionState(text, color);
    }

    private AccountRecord? SelectedAccount()
    {
        if (_accountList.SelectedItems.Count == 0)
            return null;
        return _accountList.SelectedItems[0].Tag is RowRef row ? row.Account : null;
    }

    private ContextMenuStrip BuildAccountMenu()
    {
        var menu = new ContextMenuStrip { Font = Theme.BaseFont };

        var selectItem = new ToolStripMenuItem("选择游戏…");
        selectItem.Click += (_, _) => SelectGamesForSelectedAccount();
        menu.Items.Add(selectItem);

        var checkinItem = new ToolStripMenuItem("签到这个账号");
        checkinItem.Click += async (_, _) => await CheckinSelectedAsync();
        menu.Items.Add(checkinItem);

        var validateItem = new ToolStripMenuItem("校验登录态");
        validateItem.Click += async (_, _) => await ValidateSelectedAccountAsync();
        menu.Items.Add(validateItem);

        menu.Items.Add(new ToolStripSeparator());
        var removeItem = new ToolStripMenuItem("删除账号");
        removeItem.Click += (_, _) => RemoveSelectedAccount();
        menu.Items.Add(removeItem);

        return menu;
    }

    private void SelectGamesForSelectedAccount()
    {
        var account = SelectedAccount();
        if (account == null)
        {
            _statusLabel.Text = "请先在账号列表中选择一个账号";
            return;
        }

        if (account.Roles.Count == 0)
        {
            _statusLabel.Text = "该账号还没有读取到游戏角色，请先校验登录态";
            return;
        }

        using var form = new GameSelectionForm(account);
        if (form.ShowDialog(this) != DialogResult.OK)
            return;

        _store.Save(_profile);
        RefreshAccountList();
        var selectedCount = account.Roles.Count(r => r.Selected);
        _statusLabel.Text = $"已更新游戏选择：{account.DisplayName}（已勾选 {selectedCount} 个角色）";
    }

    private async Task ValidateSelectedAccountAsync()
    {
        if (_busy)
            return;

        var account = SelectedAccount();
        if (account == null)
        {
            _statusLabel.Text = "请先在账号列表中选择一个账号";
            return;
        }

        SetBusy(true);
        _statusLabel.Text = $"正在校验登录态：{account.DisplayName}";
        await ValidateAccountAsync(account);
        _store.Save(_profile);
        RefreshAccountList();
        SetBusy(false);
        _statusLabel.Text = $"登录态校验完成：{account.DisplayName} · {DateTime.Now:HH:mm:ss}";
    }

    private void RefreshAccountRow(AccountRecord account)
    {
        foreach (ListViewItem item in _accountList.Items)
        {
            if (item.Tag is RowRef row && row.Role == null && row.Account.Id == account.Id)
            {
                var state = _sessionState.TryGetValue(account.Id, out var value)
                    ? value
                    : new SessionState("待校验", Theme.TextPrimary);
                item.SubItems[0].Text = string.IsNullOrEmpty(account.DisplayName) ? "未命名账号" : account.DisplayName;
                item.SubItems[1].Text = RoleColumnText(account);
                item.SubItems[2].Text = state.Text;
                item.SubItems[4].Text = string.IsNullOrEmpty(account.LastCheckinSummary) ? "—" : account.LastCheckinSummary;
                item.ForeColor = state.Color;
                break;
            }
        }
    }

    private void ShowAddMenu()
    {
        var adapter = _registry.Get(_selected);
        var menu = new ContextMenuStrip { Font = Theme.BaseFont };

        if (adapter is NeteaseAdapter netease)
        {
            var webItem = new ToolStripMenuItem("手机号登录（官方登录组件）");
            webItem.Click += async (_, _) => await AddByNeteaseWebAsync(netease);
            menu.Items.Add(webItem);

            var qrItem = new ToolStripMenuItem("扫码登录（网易大神 App 扫一扫）");
            qrItem.Click += async (_, _) => await AddByQrAsync(adapter);
            menu.Items.Add(qrItem);
        }
        else
        {
            if (adapter is IPhoneLoginAdapter)
            {
                var phoneItem = new ToolStripMenuItem("手机号登录（短信验证码）");
                phoneItem.Click += async (_, _) => await AddByPhoneAsync(adapter);
                menu.Items.Add(phoneItem);
            }

            if (adapter.SupportsQrLogin)
            {
                var qrItem = new ToolStripMenuItem("扫码登录");
                qrItem.Click += async (_, _) => await AddByQrAsync(adapter);
                menu.Items.Add(qrItem);
            }
        }

        var importItem = new ToolStripMenuItem(adapter is IPhoneLoginAdapter or NeteaseAdapter ? "手动导入凭据" : "导入 token");
        importItem.Click += async (_, _) => await AddByManualAsync(adapter);
        menu.Items.Add(importItem);

        menu.Show(_addButton, new Point(0, _addButton.Height + 2));
    }

    private async Task AddByNeteaseWebAsync(NeteaseAdapter adapter)
    {
        using var form = new NeteaseWebLoginForm(adapter, _store.DataDirectory);
        if (form.ShowDialog(this) != DialogResult.OK || form.Account == null)
            return;

        await SaveNewAccountAsync(form.Account);
    }

    private async Task AddByPhoneAsync(ICommunityAdapter adapter)
    {
        if (adapter is not IPhoneLoginAdapter phoneAdapter)
            return;

        using var form = new PhoneLoginForm(adapter, phoneAdapter, _store.DataDirectory);
        if (form.ShowDialog(this) != DialogResult.OK || form.Account == null)
            return;

        await SaveNewAccountAsync(form.Account);
    }

    private async Task AddByQrAsync(ICommunityAdapter adapter)
    {
        using var form = new QrLoginForm(adapter);
        if (form.ShowDialog(this) != DialogResult.OK || form.Account == null)
            return;

        await SaveNewAccountAsync(form.Account);
    }

    private async Task AddByManualAsync(ICommunityAdapter adapter)
    {
        using var form = new ManualImportForm(adapter);
        if (form.ShowDialog(this) != DialogResult.OK || form.Account == null)
            return;

        await SaveNewAccountAsync(form.Account);
    }

    private async Task SaveNewAccountAsync(AccountRecord account)
    {
        var existing = _profile.Accounts.FirstOrDefault(a =>
            a.Community == account.Community &&
            !string.IsNullOrEmpty(account.Identity) &&
            a.Identity == account.Identity);
        if (existing == null)
        {
            existing = _profile.Accounts.FirstOrDefault(a =>
                a.Community == account.Community &&
                account.Roles.Any(role =>
                    !string.IsNullOrEmpty(role.Uid) &&
                    a.Roles.Any(old => old.Uid == role.Uid)));
        }

        if (existing != null)
        {
            existing.Secrets = account.Secrets;
            existing.DisplayName = account.DisplayName;
            existing.Meta = account.Meta;
            existing.LastCheckinSummary = "凭据已更新";
        }
        else
        {
            _profile.Accounts.Add(account);
        }

        _store.Save(_profile);
        UpdateCards();
        RefreshAccountList();
        _statusLabel.Text = $"已保存账号：{account.DisplayName}";

        var target = existing ?? account;
        if (target.Community == _selected)
        {
            SetBusy(true);
            await ValidateAccountAsync(target);
            _store.Save(_profile);
            RefreshAccountList();
            SetBusy(false);
        }
    }

    private async Task CheckinCommunityAsync()
    {
        var accounts = _profile.Accounts.Where(a => a.Community == _selected).ToList();
        if (accounts.Count == 0)
        {
            _statusLabel.Text = "当前社区还没有账号";
            return;
        }

        await RunCheckinAsync(accounts, _selected.DisplayName());
    }

    private async Task CheckinAllAsync()
    {
        if (_profile.Accounts.Count == 0)
        {
            _statusLabel.Text = "还没有任何账号";
            return;
        }

        await RunCheckinAsync(_profile.Accounts.ToList(), "全部社区");
    }

    private async Task CheckinSelectedAsync()
    {
        if (_accountList.SelectedItems.Count == 0)
            return;
        if (_accountList.SelectedItems[0].Tag is not RowRef { } row)
            return;

        await RunCheckinAsync(new[] { row.Account }, row.Account.DisplayName);
    }

    private async Task RunCheckinAsync(IReadOnlyList<AccountRecord> accounts, string scope)
    {
        if (_busy)
            return;

        SetBusy(true);
        _statusLabel.Text = $"开始签到：{scope}";
        var index = 0;
        var successAccounts = 0;

        foreach (var account in accounts)
        {
            index++;
            _statusLabel.Text = $"正在签到 {index}/{accounts.Count}：{account.DisplayName}";
            var outcomes = await _checkinService.RunAccountAsync(account, CancellationToken.None);
            AppendOutcomes(outcomes);
            if (outcomes.Count > 0 && outcomes.All(o => o.Success))
                successAccounts++;

            if (outcomes.Any(o => o.Success))
                SetSessionState(account.Id, "已登录", Theme.Success);
            else if (outcomes.Any(o => o.Message.Contains("过期", StringComparison.Ordinal)))
                SetSessionState(account.Id, "登录已过期", Theme.Danger);

            RefreshAccountRow(account);
        }

        _store.Save(_profile);
        RefreshAccountList();
        SetBusy(false);
        _statusLabel.Text = $"签到完成（{scope}）：{successAccounts}/{accounts.Count} 个账号全部成功 · {DateTime.Now:HH:mm:ss}";
    }

    private void AppendOutcomes(IReadOnlyList<CheckinOutcome> outcomes)
    {
        _resultList.BeginUpdate();
        foreach (var outcome in outcomes)
        {
            var item = new ListViewItem(outcome.Time.ToString("HH:mm:ss"));
            item.SubItems.Add(outcome.AccountName);
            item.SubItems.Add(string.IsNullOrEmpty(outcome.Step) ? "—" : outcome.Step);
            item.SubItems.Add(string.IsNullOrEmpty(outcome.Role)
                ? outcome.Game
                : $"{outcome.Game} · {outcome.Role}");
            item.SubItems.Add(outcome.Success ? (outcome.AlreadySigned ? "已签到" : "成功") : "失败");
            item.SubItems.Add(outcome.Message);
            item.ForeColor = outcome.Success
                ? (outcome.AlreadySigned ? Theme.Info : Theme.Success)
                : Theme.Danger;
            _resultList.Items.Insert(0, item);
        }

        _resultList.EndUpdate();
        while (_resultList.Items.Count > 300)
            _resultList.Items.RemoveAt(_resultList.Items.Count - 1);
    }

    private void RemoveSelectedAccount()
    {
        if (_accountList.SelectedItems.Count == 0)
            return;
        if (_accountList.SelectedItems[0].Tag is not RowRef { } row)
            return;

        var account = row.Account;
        var confirm = MessageBox.Show(
            $"确定要删除账号「{account.DisplayName}」吗？\n本地保存的凭据将一并删除。",
            "删除账号",
            MessageBoxButtons.OKCancel,
            MessageBoxIcon.Warning);
        if (confirm != DialogResult.OK)
            return;

        _profile.Accounts.Remove(account);
        _sessionState.Remove(account.Id);
        _store.Save(_profile);
        RefreshAccountList();
        UpdateCards();
        _statusLabel.Text = "已删除账号：" + account.DisplayName;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        UpdateButtons();
    }

    private readonly record struct SessionState(string Text, Color Color);

    private sealed record RowRef(AccountRecord Account, RoleInfo? Role);
}
