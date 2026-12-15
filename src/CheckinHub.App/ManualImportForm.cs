using CheckinHub.App.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;

namespace CheckinHub.App;

internal sealed class ManualImportForm : Form
{
    private readonly ICommunityAdapter _adapter;
    private readonly TextBox _input;
    private readonly Label _errorLabel;
    private readonly Button _okButton;

    public ManualImportForm(ICommunityAdapter adapter)
    {
        _adapter = adapter;

        Text = $"手动导入凭据 · {adapter.Community.DisplayName()}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Surface;
        ClientSize = new Size(560, 400);
        Font = Theme.BaseFont;

        var title = new Label
        {
            Text = "粘贴 " + adapter.Community.DisplayName() + " 的登录凭据",
            Font = new Font("Microsoft YaHei UI", 12F, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(26, 20),
        };

        var hint = new Label
        {
            Text = adapter.ImportHint,
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            Location = new Point(26, 52),
            Size = new Size(508, 74),
        };

        _input = new TextBox
        {
            Multiline = true,
            ScrollBars = ScrollBars.Vertical,
            Location = new Point(26, 132),
            Size = new Size(508, 170),
            Font = Theme.MonoFont,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = ColorTranslator.FromHtml("#FBFCFE"),
            AcceptsReturn = true,
        };

        _errorLabel = new Label
        {
            Text = string.Empty,
            Font = Theme.SmallFont,
            ForeColor = Theme.Danger,
            Location = new Point(26, 308),
            Size = new Size(508, 34),
        };

        _okButton = Theme.CreateButton("校验并保存", Theme.ButtonKind.Primary);
        _okButton.Width = 112;
        _okButton.Location = new Point(314, 352);
        _okButton.Click += async (_, _) => await SubmitAsync();

        var cancel = Theme.CreateButton("取消", Theme.ButtonKind.Secondary);
        cancel.Width = 88;
        cancel.Location = new Point(446, 352);
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.AddRange(new Control[] { title, hint, _input, _errorLabel, _okButton, cancel });
        AcceptButton = _okButton;
        Shown += (_, _) => _input.Focus();
    }

    public AccountRecord? Account { get; private set; }

    private async Task SubmitAsync()
    {
        var text = _input.Text.Trim();
        if (text.Length == 0)
        {
            _errorLabel.Text = "请先粘贴凭据内容";
            return;
        }

        _okButton.Enabled = false;
        _okButton.Text = "校验中…";
        _errorLabel.Text = string.Empty;
        try
        {
            var account = await _adapter.ImportAsync(text, CancellationToken.None);
            if (account == null)
            {
                _errorLabel.Text = "凭据内容无法解析，请检查后重试";
                return;
            }

            Account = account;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _errorLabel.Text = ex.Message;
        }
        finally
        {
            _okButton.Enabled = true;
            _okButton.Text = "校验并保存";
        }
    }
}
