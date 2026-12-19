using System.Text;
using System.Text.Json;
using CheckinHub.App.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CheckinHub.App;

/// <summary>
/// 网易大神手机号登录（内嵌网易官方 URS 登录组件）。
/// 用户在官方组件里用手机号 + 短信验证码（或密码）登录；扫码登录见 <see cref="NeteaseQrLoginForm"/>。
/// 组件页面由 WebView2 在 https://ds.163.com/urs_helper.html 这个同源地址下加载官方 URS SDK，
/// 登录成功后读取官方颁发给本机的会话 Cookie，再用官方 WASM 签名组件签名后请求 inf.ds.163.com
/// 换取真实的 uid + cst。不经过任何第三方服务器；拿不到真实 uid / cst 时不会伪造账号。
/// </summary>
internal sealed class NeteaseWebLoginForm : Form
{
    private const string HelperUrl = "https://ds.163.com/urs_helper.html";

    private static readonly string HelperHtml = """
        <!DOCTYPE html>
        <html>
        <head>
        <meta charset="utf-8">
        <style>
        html,body{margin:0;padding:0;background:#ffffff;}
        #js-urs-mobile{margin:0 auto;}
        </style>
        __CH_SIG_TAG__
        </head>
        <body>
        <div id="js-urs-mobile" style="width:400px;height:400px;"></div>
        <script src="https://urswebzj.nosdn.127.net/webzj_cdn101/message.js"></script>
        <script>
        window.ursReady = false;
        window.smsSentOk = false;
        window.loginOkUser = "";
        const urs = new URS({
            newCDN: 1,
            version: 4,
            host: "ds.163.com",
            product: "godlike_web",
            promark: "fDydrIe",
            mode: "float",
            isHttps: 1,
            page: "login",
            skin: 1,
            single: 0,
            needMobileLogin: 1,
            mobileFirst: 1,
            smsLoginFirst: 1,
            includeBox: "js-urs-mobile",
            uniteLogin: { isItl: 1, first: 1, clause: 1, needClause: 1, noClauseForce: 1 },
            initReady: function() {
                window.ursReady = true;
            },
            sendSmsOk: function() {
                window.smsSentOk = true;
            },
            logincb: function(u) {
                window.loginOkUser = u || "ok";
            }
        });
        window._urs = urs;
        </script>
        <script>
        __CH_EXCHANGE_SCRIPT__
        </script>
        </body>
        </html>
        """.Replace("__CH_SIG_TAG__", NeteaseWebScript.SigTag).Replace("__CH_EXCHANGE_SCRIPT__", NeteaseWebScript.Exchange);

    private readonly NeteaseAdapter _adapter;
    private readonly string _dataDirectory;
    private readonly WebView2 _web = new();
    private readonly Label _statusLabel = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<MemoryStream> _helperStreams = new();

    private bool _finished;
    private bool _initialized;

    public NeteaseWebLoginForm(NeteaseAdapter adapter, string dataDirectory)
    {
        _adapter = adapter;
        _dataDirectory = dataDirectory;

        Text = "手机号登录 · 网易大神";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Surface;
        Font = Theme.BaseFont;
        ClientSize = new Size(580, 742);

        var title = new Label
        {
            Text = "登录网易大神",
            Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(28, 18),
        };

        var subtitle = new Label
        {
            Text = "使用网易官方登录组件：手机号 + 短信验证码（也可切换密码登录）。凭据只保存在本机。",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(30, 52),
        };

        var webPanel = new Panel
        {
            Location = new Point(28, 84),
            Size = new Size(524, 560),
            BackColor = Color.White,
            BorderStyle = BorderStyle.FixedSingle,
        };
        _web.Dock = DockStyle.Fill;
        webPanel.Controls.Add(_web);

        _statusLabel = new Label
        {
            Text = "正在加载网易官方登录组件…",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            Location = new Point(30, 652),
            Size = new Size(522, 36),
            TextAlign = ContentAlignment.MiddleLeft,
        };

        var cancelButton = Theme.CreateButton("取消", Theme.ButtonKind.Secondary);
        cancelButton.Location = new Point(462, 696);
        cancelButton.Width = 90;
        cancelButton.Click += (_, _) =>
        {
            _cts.Cancel();
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.AddRange(new Control[] { title, subtitle, webPanel, _statusLabel, cancelButton });
        FormClosed += (_, _) =>
        {
            _cts.Cancel();
            foreach (var stream in _helperStreams)
            {
                try
                {
                    stream.Dispose();
                }
                catch
                {
                    // 忽略释放异常
                }
            }
            _helperStreams.Clear();
        };
    }

    public AccountRecord? Account { get; private set; }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        await InitAsync();
    }

    private async Task InitAsync()
    {
        if (_initialized)
            return;
        _initialized = true;
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            var folder = Path.Combine(_dataDirectory, "WebView2");
            Directory.CreateDirectory(folder);
            var env = await CoreWebView2Environment.CreateAsync(null, folder);
            await _web.EnsureCoreWebView2Async(env);
            if (IsDisposed)
                return;

            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            try
            {
                // 每次打开都从干净会话开始，避免自动登进上一个账号
                core.CookieManager.DeleteAllCookies();
            }
            catch
            {
                // 清 Cookie 失败不阻断登录；用户可取消后重开
            }

            core.AddWebResourceRequestedFilter(HelperUrl + "*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += OnWebResourceRequested;
            core.NavigationCompleted += OnNavigationCompleted;
            core.Navigate(HelperUrl);

            SetStatus("请在上方输入手机号并获取验证码，勾选同意协议后登录。", Theme.TextSecondary);
            _ = PollAsync(_cts.Token);
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                SetStatus("官方登录组件初始化失败：" + ex.Message + "。请确认已安装 WebView2 运行时后重试。", Theme.Danger);
        }
    }

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!e.Request.Uri.StartsWith(HelperUrl, StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            var stream = new MemoryStream(Encoding.UTF8.GetBytes(HelperHtml));
            _helperStreams.Add(stream);
            e.Response = _web.CoreWebView2.Environment.CreateWebResourceResponse(
                stream,
                200,
                "OK",
                "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
        }
        catch
        {
            // 导航失败会在 NavigationCompleted 里给出提示
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (IsDisposed || _finished)
            return;
        if (!e.IsSuccess)
            SetStatus("网易官方登录组件加载失败：" + e.WebErrorStatus + "。请检查网络后点击取消重试。", Theme.Danger);
    }

    private async Task PollAsync(CancellationToken token)
    {
        var tick = 0;
        var loginPendingAttempts = 0;
        while (!token.IsCancellationRequested && !IsDisposed && !_finished)
        {
            try
            {
                await Task.Delay(800, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (_finished || IsDisposed)
                return;

            tick++;
            try
            {
                var loginUser = await EvalStringAsync("(window.loginOkUser || '')");
                var shouldExchange = loginUser.Length > 0 || tick % 3 == 0;
                if (!shouldExchange)
                    continue;

                var (info, message) = await TryExchangeAsync(token);
                if (info == null)
                {
                    if (loginUser.Length > 0)
                    {
                        loginPendingAttempts++;
                        if (loginPendingAttempts >= 10)
                            SetStatus("已检测到登录成功，但获取网易大神会话失败：" + message, Theme.Danger);
                        else
                            SetStatus("已检测到登录成功，正在向网易确认会话…", Theme.TextSecondary);
                    }

                    continue;
                }

                var cookies = await CollectCookiesAsync();
                if (cookies.Length == 0)
                {
                    SetStatus("登录成功，但未能读取浏览器 Cookie，请取消后重新登录。", Theme.Danger);
                    continue;
                }

                _finished = true;
                Account = _adapter.CreateAccount(info.Uid, info.Token, info.Nick, cookies);
                SetStatus("登录成功：" + Account.DisplayName + "，正在保存…", Theme.Success);
                DialogResult = DialogResult.OK;
                Close();
                return;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (IsDisposed)
                    return;
                SetStatus("读取登录状态失败：" + ex.Message, Theme.Danger);
            }
        }
    }

    /// <summary>
    /// 在页面同源上下文中调用 window.__chExchange（会等待 sig 组件初始化、生成 GL-* 签名头并请求
    /// inf.ds.163.com 登录接口）。脚本不直接返回 Promise 结果，C# 侧轮询 window.__chExchangeResult。
    /// </summary>
    private async Task<(NeteaseLoginInfo? Info, string Message)> TryExchangeAsync(CancellationToken token)
    {
        await _web.CoreWebView2.ExecuteScriptAsync("window.__chExchange(); 'ok'");

        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            if (token.IsCancellationRequested || IsDisposed)
                return (null, string.Empty);
            await Task.Delay(200, token);
            var done = await EvalStringAsync("(window.__chExchangeResult && window.__chExchangeResult.done) ? '1' : '0'");
            if (done != "1")
                continue;

            var error = await EvalStringAsync("(window.__chExchangeResult ? (window.__chExchangeResult.error || '') : '')");
            if (error.Length > 0)
                return (null, "网易登录接口请求失败：" + error);

            var text = await EvalStringAsync("(window.__chExchangeResult ? (window.__chExchangeResult.text || '') : '')");
            var uid = await EvalStringAsync("(window.__chExchangeResult ? (window.__chExchangeResult.uid || '') : '')");
            var info = NeteaseAdapter.ParseLoginResponse(text, out var message, uid);
            return info != null ? (info, string.Empty) : (null, message);
        }

        return (null, "网易登录接口响应超时");
    }

    private async Task<string> CollectCookiesAsync()
    {
        var jar = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var manager = _web.CoreWebView2.CookieManager;
        foreach (var uri in new[] { "https://ds.163.com/", "https://inf.ds.163.com/", "https://q.reg.163.com/" })
        {
            try
            {
                foreach (var cookie in await manager.GetCookiesAsync(uri))
                    jar[cookie.Name] = cookie.Value;
            }
            catch
            {
                // 某个域没有 Cookie 时继续
            }
        }

        return string.Join("; ", jar.Select(kv => $"{kv.Key}={kv.Value}"));
    }

    private async Task<string> EvalStringAsync(string script)
    {
        var raw = await _web.CoreWebView2.ExecuteScriptAsync(script);
        if (string.IsNullOrEmpty(raw) || raw == "null" || raw == "undefined")
            return string.Empty;
        try
        {
            return JsonSerializer.Deserialize<string>(raw) ?? string.Empty;
        }
        catch (JsonException)
        {
            return raw.Trim('"');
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
