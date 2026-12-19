using System.Drawing.Imaging;
using CheckinHub.App.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using QRCoder;

namespace CheckinHub.App;

internal sealed class QrLoginForm : Form
{
    private readonly ICommunityAdapter _adapter;
    private readonly PictureBox _qrBox;
    private readonly Label _statusLabel;
    private readonly Label _hintLabel;
    private readonly Button _refreshButton;
    private CancellationTokenSource _cts = new();

    public QrLoginForm(ICommunityAdapter adapter)
    {
        _adapter = adapter;

        Text = $"扫码登录 · {adapter.Community.DisplayName()}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Surface;
        ClientSize = new Size(400, 556);
        Font = Theme.BaseFont;

        var title = new Label
        {
            Text = "使用手机 App 扫码登录",
            Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(36, 26),
        };

        var subtitle = new Label
        {
            Text = adapter.Community.DisplayName() + " · " + adapter.Community.Subtitle(),
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(38, 56),
        };

        _qrBox = new PictureBox
        {
            Size = new Size(280, 280),
            Location = new Point(60, 90),
            SizeMode = PictureBoxSizeMode.Zoom,
            BackColor = Color.White,
        };
        _qrBox.Paint += (_, e) =>
        {
            using var pen = new Pen(Theme.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, _qrBox.Width - 1, _qrBox.Height - 1);
        };

        _statusLabel = new Label
        {
            Text = "正在生成二维码…",
            Font = Theme.BaseFont,
            ForeColor = Theme.TextSecondary,
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(20, 386),
            Size = new Size(360, 24),
        };

        _hintLabel = new Label
        {
            Text = "二维码有效期约 3 分钟，请使用对应社区 App 扫描",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextMuted,
            TextAlign = ContentAlignment.MiddleCenter,
            Location = new Point(20, 412),
            Size = new Size(360, 36),
        };

        _refreshButton = Theme.CreateButton("刷新二维码", Theme.ButtonKind.Secondary);
        _refreshButton.Location = new Point(96, 468);
        _refreshButton.Width = 104;
        _refreshButton.Click += async (_, _) => await StartSessionAsync();

        var cancelButton = Theme.CreateButton("取消", Theme.ButtonKind.Secondary);
        cancelButton.Location = new Point(210, 468);
        cancelButton.Width = 92;
        cancelButton.Click += (_, _) =>
        {
            _cts.Cancel();
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.AddRange(new Control[] { title, subtitle, _qrBox, _statusLabel, _hintLabel, _refreshButton, cancelButton });
        FormClosed += (_, _) => _cts.Cancel();
    }

    public AccountRecord? Account { get; private set; }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await StartSessionAsync();
    }

    private async Task StartSessionAsync()
    {
        _cts.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _refreshButton.Enabled = false;
        _qrBox.Image = null;
        _hintLabel.Text = "正在请求二维码…";
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = "正在生成二维码…";

        QrLoginSession session;
        try
        {
            session = await _adapter.BeginQrLoginAsync(token);
        }
        catch (Exception ex)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "二维码创建失败";
            _hintLabel.Text = ex.Message;
            _refreshButton.Enabled = true;
            return;
        }

        if (token.IsCancellationRequested)
            return;

        _qrBox.Image?.Dispose();
        if (session.ImageBytes is { Length: > 0 } imageBytes)
        {
            // 网易大神等平台的二维码由官方接口直接下发图片，直接显示原图，不再二次编码。
            try
            {
                _qrBox.Image = Image.FromStream(new MemoryStream(imageBytes));
            }
            catch (Exception ex)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "二维码图片无法显示";
                _hintLabel.Text = ex.Message;
                _refreshButton.Enabled = true;
                return;
            }
        }
        else if (session.QrContent.Length > 0)
        {
            _qrBox.Image = RenderQr(session.QrContent);
        }
        else
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "二维码创建失败";
            _hintLabel.Text = "接口没有返回二维码内容，请刷新重试";
            _refreshButton.Enabled = true;
            return;
        }

        _hintLabel.Text = session.Hint;
        _statusLabel.Text = "等待扫码…";
        _refreshButton.Enabled = true;

        try
        {
            await PollAsync(session, token);
        }
        catch (OperationCanceledException)
        {
            // 用户关闭或刷新
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "登录过程出错";
                _hintLabel.Text = ex.Message;
            }
        }
    }

    private async Task PollAsync(QrLoginSession session, CancellationToken token)
    {
        var deadline = DateTimeOffset.Now.AddMinutes(3);
        while (!token.IsCancellationRequested && DateTimeOffset.Now < deadline)
        {
            await Task.Delay(1500, token);
            QrPollResult result;
            try
            {
                result = await _adapter.PollQrLoginAsync(session, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _statusLabel.ForeColor = Theme.Danger;
                _statusLabel.Text = "状态查询失败";
                _hintLabel.Text = ex.Message;
                return;
            }

            if (token.IsCancellationRequested)
                return;

            switch (result.State)
            {
                case QrPollState.Pending:
                    _statusLabel.ForeColor = Theme.TextSecondary;
                    _statusLabel.Text = result.Message;
                    break;
                case QrPollState.Scanned:
                    _statusLabel.ForeColor = Theme.Info;
                    _statusLabel.Text = result.Message;
                    break;
                case QrPollState.Expired:
                case QrPollState.Cancelled:
                    _statusLabel.ForeColor = Theme.Danger;
                    _statusLabel.Text = result.Message;
                    _hintLabel.Text = "请点击「刷新二维码」重新获取";
                    return;
                case QrPollState.Failed:
                    _statusLabel.ForeColor = Theme.Danger;
                    _statusLabel.Text = "登录失败";
                    _hintLabel.Text = result.Message;
                    return;
                case QrPollState.Confirmed:
                    _statusLabel.ForeColor = Theme.Success;
                    _statusLabel.Text = "登录成功，正在保存凭据…";
                    try
                    {
                        Account = await _adapter.CompleteQrLoginAsync(session, result, token);
                        DialogResult = DialogResult.OK;
                        Close();
                    }
                    catch (Exception ex)
                    {
                        _statusLabel.ForeColor = Theme.Danger;
                        _statusLabel.Text = "凭据保存失败";
                        _hintLabel.Text = ex.Message;
                    }

                    return;
            }
        }

        if (!token.IsCancellationRequested && !IsDisposed)
        {
            _statusLabel.ForeColor = Theme.Danger;
            _statusLabel.Text = "二维码已过期";
            _hintLabel.Text = "请点击「刷新二维码」重新获取";
        }
    }

    private static Image RenderQr(string content)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(content, QRCodeGenerator.ECCLevel.M);
        var matrix = data.ModuleMatrix;
        var size = matrix.Count;
        var module = Math.Max(4, 280 / Math.Max(size, 21));
        var bitmap = new Bitmap(size * module + 24, size * module + 24, PixelFormat.Format24bppRgb);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.Clear(Color.White);
            using var brush = new SolidBrush(Color.Black);
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    if (matrix[y][x])
                        g.FillRectangle(brush, 12 + x * module, 12 + y * module, module, module);
                }
            }
        }

        return bitmap;
    }
}
