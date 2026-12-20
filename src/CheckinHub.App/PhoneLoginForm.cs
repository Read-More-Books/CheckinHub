using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CheckinHub.App.Ui;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Models;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CheckinHub.App;

/// <summary>
/// 手机号 + 短信验证码登录。库街区需要先完成官方极验 v4 滑块（内嵌 WebView2），
/// 森空岛不需要滑块。短信验证码只在本机提交给官方登录接口，不经过任何第三方服务器。
/// </summary>
internal sealed class PhoneLoginForm : Form
{
    private readonly ICommunityAdapter _adapter;
    private readonly IPhoneLoginAdapter _phoneAdapter;
    private readonly string _dataDirectory;
    private readonly bool _hasCaptcha;

    private readonly TextBox _phoneBox = new();
    private readonly Panel _captchaPanel = new();
    private readonly WebView2 _web = new();
    private readonly TextBox _codeBox = new();
    private readonly Button _sendButton;
    private readonly Button _loginButton;
    private readonly Label _statusLabel = new();

    private readonly CancellationTokenSource _cts = new();
    private PhoneLoginSession? _session;
    private string? _captchaJson;
    private bool _sending;
    private bool _loggingIn;

    public PhoneLoginForm(ICommunityAdapter adapter, IPhoneLoginAdapter phoneAdapter, string dataDirectory)
    {
        _adapter = adapter;
        _phoneAdapter = phoneAdapter;
        _dataDirectory = dataDirectory;
        _hasCaptcha = phoneAdapter.RequiresCaptcha;

        Text = $"手机号登录 · {adapter.Community.DisplayName()}";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        BackColor = Theme.Surface;
        Font = Theme.BaseFont;

        var y = 20;
        var title = new Label
        {
            Text = "手机号登录",
            Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold),
            ForeColor = Theme.TextPrimary,
            AutoSize = true,
            Location = new Point(28, y),
        };
        y += 38;

        var subtitle = new Label
        {
            Text = $"{adapter.Community.DisplayName()} · 手机号 + 短信验证码，无需 Cookie，凭据只保存在本机",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(30, y),
        };
        y += 34;

        var phoneLabel = new Label
        {
            Text = "手机号",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(30, y),
        };
        y += 20;

        _phoneBox.Location = new Point(30, y);
        _phoneBox.Size = new Size(480, 30);
        _phoneBox.Font = new Font("Microsoft YaHei UI", 10.5F);
        _phoneBox.BorderStyle = BorderStyle.FixedSingle;
        _phoneBox.MaxLength = 11;
        _phoneBox.PlaceholderText = "请输入 11 位手机号";
        _phoneBox.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                e.Handled = true;
        };
        _phoneBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await OnSendClickedAsync();
            }
        };
        y += 42;

        if (_hasCaptcha)
        {
            _captchaPanel.Location = new Point(30, y);
            _captchaPanel.Size = new Size(480, 300);
            _captchaPanel.BackColor = Color.FromArgb(25, 27, 42);
            _captchaPanel.BorderStyle = BorderStyle.FixedSingle;
            _web.Dock = DockStyle.Fill;
            _captchaPanel.Controls.Add(_web);
            y += 312;
        }

        _sendButton = Theme.CreateButton("发送短信验证码", Theme.ButtonKind.Primary);
        _sendButton.Location = new Point(30, y);
        _sendButton.Size = new Size(200, 36);
        _sendButton.Click += async (_, _) => await OnSendClickedAsync();
        y += 48;

        var codeLabel = new Label
        {
            Text = "短信验证码",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextSecondary,
            AutoSize = true,
            Location = new Point(30, y),
        };
        y += 20;

        _codeBox.Location = new Point(30, y);
        _codeBox.Size = new Size(230, 30);
        _codeBox.Font = new Font("Microsoft YaHei UI", 10.5F);
        _codeBox.BorderStyle = BorderStyle.FixedSingle;
        _codeBox.MaxLength = 8;
        _codeBox.PlaceholderText = "请输入短信中的验证码";
        _codeBox.Enabled = false;
        _codeBox.KeyPress += (_, e) =>
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar))
                e.Handled = true;
        };
        _codeBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await OnLoginClickedAsync();
            }
        };

        _loginButton = Theme.CreateButton("登录", Theme.ButtonKind.Primary);
        _loginButton.Location = new Point(276, y);
        _loginButton.Size = new Size(130, 32);
        _loginButton.Enabled = false;
        _loginButton.Click += async (_, _) => await OnLoginClickedAsync();
        y += 46;

        _statusLabel.Location = new Point(30, y);
        _statusLabel.Size = new Size(480, 54);
        _statusLabel.Font = Theme.BaseFont;
        _statusLabel.ForeColor = Theme.TextSecondary;
        _statusLabel.Text = _hasCaptcha ? "正在加载安全验证组件…" : "请输入手机号后获取验证码";
        y += 62;

        var cancelButton = Theme.CreateButton("取消", Theme.ButtonKind.Secondary);
        cancelButton.Location = new Point(30, y);
        cancelButton.Size = new Size(96, 32);
        cancelButton.Click += (_, _) =>
        {
            _cts.Cancel();
            DialogResult = DialogResult.Cancel;
            Close();
        };

        var hint = new Label
        {
            Text = "验证码 10 分钟内有效，只会提交给官方登录接口",
            Font = Theme.SmallFont,
            ForeColor = Theme.TextMuted,
            AutoSize = true,
            Location = new Point(140, y + 8),
        };

        Controls.AddRange(new Control[]
        {
            title, subtitle, phoneLabel, _phoneBox, _captchaPanel, _sendButton,
            codeLabel, _codeBox, _loginButton, _statusLabel, cancelButton, hint,
        });

        ClientSize = new Size(540, y + 32 + 16);
        FormClosed += (_, _) => _cts.Cancel();
    }

    public AccountRecord? Account { get; private set; }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (_hasCaptcha)
            await InitCaptchaAsync();
    }

    private async Task InitCaptchaAsync()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            var folder = Path.Combine(_dataDirectory, "WebView2");
            Directory.CreateDirectory(folder);
            var env = await CoreWebView2Environment.CreateAsync(null, folder);
            await _web.EnsureCoreWebView2Async(env);
            if (IsDisposed)
                return;
            _web.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
            _web.CoreWebView2.Settings.IsStatusBarEnabled = false;
            _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            _web.CoreWebView2.WebMessageReceived += OnWebMessage;
            LoadCaptchaPage();
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
                SetStatus("安全验证组件初始化失败：" + ex.Message + "。请确认已安装 WebView2 运行时后重试。", Theme.Danger);
        }
    }

    private void LoadCaptchaPage()
    {
        _captchaJson = null;
        try
        {
            _web.CoreWebView2?.NavigateToString(CaptchaHtml);
        }
        catch
        {
            // 页面导航失败时状态栏会在滑块打开时提示
        }
    }

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        string text;
        try
        {
            text = e.TryGetWebMessageAsString();
        }
        catch
        {
            return;
        }

        if (string.IsNullOrEmpty(text))
            return;
        JsonObject? msg;
        try
        {
            msg = JsonNode.Parse(text) as JsonObject;
        }
        catch
        {
            return;
        }

        var type = msg?["type"]?.ToString() ?? string.Empty;
        switch (type)
        {
            case "ready":
                if (_session != null && _sendButton.Text == "重新发送验证码")
                {
                    // 短信其实已经发出：重载滑块只是为重发做准备，不要用普通提示覆盖掉绿色成功提示。
                    SetStatus($"短信验证码已发送至 {Mask(_session.Phone)}，请查看手机短信并在 10 分钟内输入。如需重发，请重新完成上方滑块验证。", Theme.Success);
                }
                else
                {
                    SetStatus("请点击上方按钮完成滑块验证，验证通过后会自动发送短信。", Theme.TextSecondary);
                }
                break;
            case "status":
                var statusText = msg?["text"]?.ToString();
                if (!string.IsNullOrEmpty(statusText))
                    SetStatus(statusText!, Theme.TextSecondary);
                break;
            case "error":
                SetStatus(msg?["text"]?.ToString() ?? "安全验证组件加载失败，请检查网络后重试。", Theme.Danger);
                break;
            case "success":
                var payload = msg?["payload"];
                if (payload == null)
                    break;
                _captchaJson = payload.ToJsonString();
                SetStatus("安全验证通过，正在发送短信…", Theme.TextSecondary);
                _ = SendCodeAsync();
                break;
        }
    }

    private async Task OnSendClickedAsync()
    {
        if (_sending)
            return;

        var phone = _phoneBox.Text.Trim();
        if (!Regex.IsMatch(phone, @"^1[3-9]\d{9}$"))
        {
            SetStatus("请输入正确的 11 位手机号", Theme.Danger);
            _phoneBox.Focus();
            return;
        }

        if (_phoneBox.Enabled == false && _session != null && _session.Phone == phone)
        {
            // 已经发过短信：重新发送沿用同一个会话的手机号
        }

        if (_hasCaptcha && string.IsNullOrEmpty(_captchaJson))
        {
            if (_web.CoreWebView2 == null)
            {
                SetStatus("安全验证组件尚未就绪，请稍候再试。", Theme.Danger);
                return;
            }

            SetStatus("请先在上方完成滑块验证，验证通过后会自动发送短信。", Theme.TextSecondary);
            try
            {
                await _web.CoreWebView2.ExecuteScriptAsync("window.__openCaptcha && window.__openCaptcha()");
            }
            catch
            {
                // 脚本执行失败时用户可手动点击页面上的按钮
            }

            return;
        }

        await SendCodeAsync();
    }

    private async Task SendCodeAsync()
    {
        if (_sending)
            return;

        var phone = _phoneBox.Text.Trim();
        if (!Regex.IsMatch(phone, @"^1[3-9]\d{9}$"))
            return;
        if (_hasCaptcha && string.IsNullOrEmpty(_captchaJson))
        {
            SetStatus("请先完成滑块验证，验证通过后会自动发送短信。", Theme.Danger);
            return;
        }

        _sending = true;
        _sendButton.Enabled = false;
        _phoneBox.Enabled = false;
        SetStatus("正在发送短信验证码…", Theme.TextSecondary);
        try
        {
            var session = await _phoneAdapter.SendPhoneCodeAsync(phone, _captchaJson, _cts.Token);
            if (IsDisposed)
                return;
            _session = session;

            _codeBox.Enabled = true;
            _loginButton.Enabled = true;
            _codeBox.Focus();
            SetStatus($"短信验证码已发送至 {Mask(phone)}，请查看手机短信并在 10 分钟内输入。", Theme.Success);
            _sendButton.Text = "重新发送验证码";
            _sendButton.Enabled = true;

            if (_hasCaptcha)
            {
                // 滑块验证结果只能使用一次，重新发送前需要再次完成验证
                _captchaJson = null;
                LoadCaptchaPage();
            }
        }
        catch (OperationCanceledException)
        {
            // 表单已关闭
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                SetStatus(ex.Message, Theme.Danger);
                _sendButton.Enabled = true;
                _phoneBox.Enabled = true;
                if (_hasCaptcha)
                {
                    _captchaJson = null;
                    LoadCaptchaPage();
                }
            }
        }
        finally
        {
            _sending = false;
        }
    }

    private async Task OnLoginClickedAsync()
    {
        if (_loggingIn || _sending || _session == null)
            return;

        var code = _codeBox.Text.Trim();
        if (!Regex.IsMatch(code, @"^\d{4,8}$"))
        {
            SetStatus("请输入短信中的数字验证码", Theme.Danger);
            _codeBox.Focus();
            return;
        }

        _loggingIn = true;
        _loginButton.Enabled = false;
        _sendButton.Enabled = false;
        SetStatus("正在登录…", Theme.TextSecondary);
        try
        {
            var account = await _phoneAdapter.LoginByPhoneAsync(_session, code, _cts.Token);
            if (IsDisposed)
                return;
            Account = account;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException)
        {
            // 表单已关闭
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                SetStatus(ex.Message, Theme.Danger);
                _loginButton.Enabled = true;
                _sendButton.Enabled = true;
            }
        }
        finally
        {
            _loggingIn = false;
        }
    }

    private void SetStatus(string text, Color color)
    {
        if (IsDisposed)
            return;
        _statusLabel.ForeColor = color;
        _statusLabel.Text = text;
    }

    private static string Mask(string phone) => $"{phone[..3]}****{phone[^4..]}";

    private const string CaptchaHtml = """
<!doctype html>
<html lang="zh-CN">
<head>
<meta charset="utf-8">
<style>
  html,body{margin:0;height:100%;overflow:hidden;background:#191b2a;color:#e7ebff;font-family:"Microsoft YaHei UI","Segoe UI",sans-serif}
  body{display:flex;align-items:center;justify-content:center}
  .card{padding:18px 24px;text-align:center;width:100%;box-sizing:border-box}
  h2{margin:0 0 8px;font-size:16px}
  p{margin:0 0 16px;color:#aab1d0;font-size:12.5px;line-height:1.6;min-height:20px}
  button{min-width:220px;min-height:40px;border:0;border-radius:9px;color:#151326;background:linear-gradient(90deg,#aeb7ff,#c7aaff);font-size:14px;font-weight:700;cursor:pointer}
  button:disabled{opacity:.5;cursor:default}
</style>
<script src="https://static.geetest.com/v4/gt4.js"></script>
</head>
<body>
<div class="card">
  <h2>库街区安全验证</h2>
  <p id="status">正在加载极验验证组件…</p>
  <button id="verify" disabled>正在加载验证组件…</button>
</div>
<script>
(function(){
  var btn=document.getElementById('verify');
  var statusBox=document.getElementById('status');
  var captcha=null, solved=false;
  function post(m){ try{ window.chrome.webview.postMessage(JSON.stringify(m)); }catch(e){} }
  function setStatus(t){ statusBox.textContent=t; }
  window.__openCaptcha=function(){
    if(solved){ return; }
    if(!captcha){ setStatus('验证组件尚未就绪，请稍候…'); return; }
    setStatus('请完成滑块验证…');
    captcha.showCaptcha();
  };
  function init(){
    if(typeof initGeetest4!=='function'){
      setStatus('极验组件加载失败，请检查网络后点击按钮重试');
      btn.disabled=false; btn.textContent='重新加载验证组件';
      btn.onclick=function(){ location.reload(); };
      post({type:'error',text:'极验组件加载失败，请检查网络后重试'});
      return;
    }
    initGeetest4({captchaId:'ec4aa4174277d822d73f2442a165a2cd',product:'bind',language:'zho',protocol:'https://',timeout:10000},function(instance){
      captcha=instance;
      captcha.onReady(function(){ btn.disabled=false; btn.textContent='点击完成滑块验证'; setStatus('点击按钮，完成滑块后会自动发送短信'); post({type:'ready'}); })
        .onSuccess(function(){
          var r=captcha.getValidate();
          if(r && !solved){ solved=true; btn.disabled=true; btn.textContent='验证通过'; setStatus('验证通过，正在发送短信…'); post({type:'success',payload:r}); }
          else if(!r){ setStatus('没有取得验证结果，请重试'); }
        })
        .onFail(function(){ setStatus('验证未通过，请重新点击按钮重试'); post({type:'status',text:'验证未通过，请重新打开验证后重试'}); })
        .onError(function(){ setStatus('验证组件出错，请重新点击按钮重试'); })
        .onClose(function(){ if(!solved) setStatus('请点击按钮重新打开验证'); });
    });
  }
  btn.addEventListener('click',function(){ if(captcha){ setStatus('请完成滑块验证…'); captcha.showCaptcha(); } });
  if(document.readyState==='complete'){ init(); } else { window.addEventListener('load',init); }
})();
</script>
</body>
</html>
""";
}
