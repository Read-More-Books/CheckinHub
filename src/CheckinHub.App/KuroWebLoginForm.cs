using System.Text;
using System.Text.Json.Nodes;
using CheckinHub.App.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CheckinHub.App;

/// <summary>
/// 库街区网页登录：内嵌官方网页（含官方极验验证码），用户自行完成手机号 + 短信登录，
/// 登录成功后从页面 localStorage / sdkLogin 响应中取出 token 建立账号。
/// </summary>
internal sealed class KuroWebLoginForm : Form
{
    private const string StartUrl = "https://www.kurobbs.com/mc";

    // 库街区会拦截 WebView2 默认 UA，换成普通 Chrome UA 才能正常渲染。
    private const string ChromeUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private const string TokenScript =
        "(function(){try{var v=localStorage.getItem('auth_token');if(!v)return '';var o=v;" +
        "try{o=JSON.parse(v);}catch(e){}if(o&&typeof o==='object'){return String(o.token||'');}" +
        "return typeof o==='string'?o:'';}catch(e){return '';}})()";

    private readonly ICommunityAdapter _adapter;
    private readonly string _dataDirectory;
    private readonly Label _statusLabel;
    private readonly Button _doneButton;
    private WebView2? _web;
    private CoreWebView2? _core;
    private CancellationTokenSource _cts = new();
    private int _completing;

    public KuroWebLoginForm(ICommunityAdapter adapter, string dataDirectory)
    {
        _adapter = adapter;
        _dataDirectory = dataDirectory;

        Text = "库街区网页登录";
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Surface;

        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1024, 768);
        ClientSize = new Size(Math.Min(1000, work.Width - 40), Math.Min(720, work.Height - 60));
        Font = Theme.BaseFont;

        var title = new Label
        {
            Text = "在下方页面登录库街区",
            Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(20, 16),
        };

        var hint = new Label
        {
            Text = "点击页面右上角的「登录」，用手机号 + 短信验证码登录，安全验证直接在页面内完成；登录成功后本窗口会自动保存账号。",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = false,
            Location = new Point(22, 46),
            Size = new Size(ClientSize.Width - 44, 22),
        };

        _statusLabel = new Label
        {
            Text = "正在加载库街区网页…",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = false,
            Location = new Point(22, ClientSize.Height - 52),
            Size = new Size(700, 24),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        _doneButton = Theme.CreateButton("已完成登录", Theme.ButtonKind.Primary);
        _doneButton.Size = new Size(116, 32);
        _doneButton.Location = new Point(ClientSize.Width - 246, ClientSize.Height - 56);
        _doneButton.Click += async (_, _) => await TryCompleteAsync();

        var cancelButton = Theme.CreateButton("取消", Theme.ButtonKind.Secondary);
        cancelButton.Size = new Size(100, 32);
        cancelButton.Location = new Point(ClientSize.Width - 122, ClientSize.Height - 56);
        cancelButton.Click += (_, _) =>
        {
            _cts.Cancel();
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.AddRange(new Control[] { title, hint, _statusLabel, _doneButton, cancelButton });
        FormClosed += (_, _) => _cts.Cancel();
    }

    public AccountRecord? Account { get; private set; }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            var userData = Path.Combine(_dataDirectory, "webview2-kuro");
            Directory.CreateDirectory(userData);
            var environment = await CoreWebView2Environment.CreateAsync(null, userData);

            _web = new WebView2
            {
                Location = new Point(12, 76),
                Size = new Size(ClientSize.Width - 24, ClientSize.Height - 140),
                DefaultBackgroundColor = Color.White,
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom,
            };
            Controls.Add(_web);
            await _web.EnsureCoreWebView2Async(environment);

            _core = _web.CoreWebView2;
            _core.Settings.AreDevToolsEnabled = false;
            _core.Settings.AreDefaultContextMenusEnabled = false;
            _core.Settings.IsStatusBarEnabled = false;
            _core.Settings.UserAgent = ChromeUserAgent;
            _core.WebResourceResponseReceived += OnWebResourceResponse;
            _core.NavigationCompleted += (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    SetStatus($"库街区页面加载失败（{args.WebErrorStatus}），请检查网络后重试", Theme.Danger);
                    return;
                }

                SetStatus("请在页面右上角点击「登录」完成手机号登录", Theme.TextSecondary);
            };

            _core.Navigate(StartUrl);
            _ = PollTokenAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this,
                "无法加载库街区网页：" + ex.Message +
                "\n\n请确认系统已安装 WebView2 运行时，或改用「导入 token」方式登录。",
                "库街区网页登录",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            DialogResult = DialogResult.Cancel;
            Close();
        }
    }

    private async Task PollTokenAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested && !IsDisposed)
        {
            try
            {
                await Task.Delay(1500, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_core == null)
                continue;

            var raw = await ReadTokenAsync();
            if (!string.IsNullOrEmpty(raw))
            {
                await CompleteAsync(raw!);
                return;
            }
        }
    }

    private async Task<string?> ReadTokenAsync()
    {
        if (_core == null)
            return null;

        try
        {
            var json = await _core.ExecuteScriptAsync(TokenScript);
            var value = JsonNode.Parse(json)?.GetValue<string>();
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
        catch
        {
            return null;
        }
    }

    private async void OnWebResourceResponse(object? sender, CoreWebView2WebResourceResponseReceivedEventArgs e)
    {
        if (!e.Request.Uri.Contains("/user/sdkLogin", StringComparison.OrdinalIgnoreCase))
            return;

        try
        {
            using var stream = await e.Response.GetContentAsync();
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var body = await reader.ReadToEndAsync();
            var token = JsonNode.Parse(body)?["data"]?["token"]?.GetValue<string>();
            if (!string.IsNullOrEmpty(token))
                await CompleteAsync(token);
        }
        catch
        {
            // 响应体不可读时交给 localStorage 轮询兜底
        }
    }

    private async Task TryCompleteAsync()
    {
        var token = await ReadTokenAsync();
        if (string.IsNullOrEmpty(token))
        {
            SetStatus("还没有检测到登录状态，请先在页面内完成登录", Theme.Danger);
            return;
        }

        await CompleteAsync(token!);
    }

    private async Task CompleteAsync(string token)
    {
        if (Interlocked.Exchange(ref _completing, 1) == 1)
            return;

        SetStatus("登录成功，正在读取账号与角色信息…", Theme.Success);
        _doneButton.Enabled = false;

        try
        {
            var account = await _adapter.ImportAsync(token, _cts.Token);
            if (account == null)
                throw new InvalidOperationException("未能从登录结果中读取账号");

            Account = account;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            SetStatus("读取账号失败：" + ex.Message, Theme.Danger);
            _doneButton.Enabled = true;
            Interlocked.Exchange(ref _completing, 0);
        }
    }

    private void SetStatus(string text, Color color)
    {
        if (IsDisposed)
            return;

        if (InvokeRequired)
        {
            BeginInvoke(new Action(() => SetStatus(text, color)));
            return;
        }

        _statusLabel.ForeColor = color;
        _statusLabel.Text = text;
    }
}
