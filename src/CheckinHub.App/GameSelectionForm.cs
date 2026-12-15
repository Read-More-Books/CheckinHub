using CheckinHub.App.Ui;
using CheckinHub.Core.Models;

namespace CheckinHub.App;

/// <summary>按游戏 / 角色勾选要参与签到的项目（例如只玩原神时只勾原神）。</summary>
internal sealed class GameSelectionForm : Form
{
    private readonly AccountRecord _account;
    private readonly TreeView _tree = new();
    private bool _updating;

    public GameSelectionForm(AccountRecord account)
    {
        _account = account;

        Text = "选择游戏 · " + (string.IsNullOrEmpty(account.DisplayName) ? "账号" : account.DisplayName);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(520, 440);
        BackColor = Theme.Background;
        Font = Theme.BaseFont;

        var hint = new Label
        {
            Text = "勾选要参与签到的游戏角色。取消勾选后，签到时不会处理该角色。",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = false,
            Location = new Point(18, 14),
            Size = new Size(484, 36),
        };

        _tree.CheckBoxes = true;
        _tree.Font = Theme.BaseFont;
        _tree.BorderStyle = BorderStyle.None;
        _tree.FullRowSelect = true;
        _tree.HideSelection = false;
        _tree.ShowLines = true;
        _tree.ShowRootLines = true;
        _tree.ShowPlusMinus = true;
        _tree.Location = new Point(18, 54);
        _tree.Size = new Size(484, 318);
        _tree.AfterCheck += OnAfterCheck;

        var optionBar = new Panel
        {
            Location = new Point(18, 380),
            Size = new Size(484, 42),
            BackColor = Theme.Background,
        };

        var selectAll = Theme.CreateButton("全选", Theme.ButtonKind.Secondary);
        selectAll.Size = new Size(76, 32);
        selectAll.Location = new Point(0, 4);
        selectAll.Click += (_, _) => SetAll(true);

        var selectNone = Theme.CreateButton("全不选", Theme.ButtonKind.Secondary);
        selectNone.Size = new Size(80, 32);
        selectNone.Location = new Point(84, 4);
        selectNone.Click += (_, _) => SetAll(false);

        var okButton = Theme.CreateButton("确定", Theme.ButtonKind.Primary);
        okButton.Size = new Size(80, 32);
        okButton.Location = new Point(314, 4);
        okButton.DialogResult = DialogResult.OK;

        var cancelButton = Theme.CreateButton("取消", Theme.ButtonKind.Secondary);
        cancelButton.Size = new Size(76, 32);
        cancelButton.Location = new Point(404, 4);
        cancelButton.DialogResult = DialogResult.Cancel;

        optionBar.Controls.AddRange(new Control[] { selectAll, selectNone, okButton, cancelButton });

        Controls.AddRange(new Control[] { hint, _tree, optionBar });
        CancelButton = cancelButton;
        AcceptButton = okButton;

        BuildTree();
        FormClosing += (_, e) =>
        {
            if (DialogResult == DialogResult.OK)
                ApplySelection();
        };
    }

    private void BuildTree()
    {
        _updating = true;
        _tree.BeginUpdate();
        _tree.Nodes.Clear();

        foreach (var group in _account.Roles.GroupBy(r => string.IsNullOrEmpty(r.GameKey) ? r.Game : r.GameKey))
        {
            var roles = group.ToList();
            var gameName = string.IsNullOrEmpty(roles[0].Game) ? group.Key : roles[0].Game;
            var gameNode = new TreeNode($"{gameName}（{roles.Count} 个角色）")
            {
                Tag = null,
                Checked = roles.All(r => r.Selected),
            };

            foreach (var role in roles)
            {
                var parts = new[] { role.Name, role.Server, role.Uid }
                    .Where(p => !string.IsNullOrWhiteSpace(p));
                var roleNode = new TreeNode(string.Join(" · ", parts))
                {
                    Tag = role,
                    Checked = role.Selected,
                };
                gameNode.Nodes.Add(roleNode);
            }

            _tree.Nodes.Add(gameNode);
            gameNode.ExpandAll();
        }

        _tree.EndUpdate();
        _updating = false;
    }

    private void OnAfterCheck(object? sender, TreeViewEventArgs e)
    {
        if (_updating)
            return;

        _updating = true;
        try
        {
            if (e.Node == null)
                return;

            if (e.Node.Tag == null)
            {
                // 游戏节点：联动所有子角色
                foreach (TreeNode child in e.Node.Nodes)
                    child.Checked = e.Node.Checked;
            }
            else if (e.Node.Parent != null)
            {
                // 角色节点：父节点仅在全部选中时显示为勾选
                e.Node.Parent.Checked = e.Node.Parent.Nodes.Cast<TreeNode>().All(n => n.Checked);
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void SetAll(bool checkedState)
    {
        _updating = true;
        try
        {
            foreach (TreeNode gameNode in _tree.Nodes)
            {
                gameNode.Checked = checkedState;
                foreach (TreeNode roleNode in gameNode.Nodes)
                    roleNode.Checked = checkedState;
            }
        }
        finally
        {
            _updating = false;
        }
    }

    private void ApplySelection()
    {
        foreach (TreeNode gameNode in _tree.Nodes)
        {
            foreach (TreeNode roleNode in gameNode.Nodes)
            {
                if (roleNode.Tag is RoleInfo role)
                    role.Selected = roleNode.Checked;
            }
        }
    }
}
