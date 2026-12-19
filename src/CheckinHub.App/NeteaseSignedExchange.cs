using System.Drawing;
using System.Text;
using System.Text.Json;
using CheckinHub.Core.Adapters;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace CheckinHub.App;

/// <summary>
/// 网易大神官方网页登录的安全组件（WASM 签名）交换窗口。
/// 把 Core 扫码/URS 手机号登录拿到的 Cookie 注入 WebView2，加载 ds.163.com 同源的 sig 组件，
/// 按真实前端规则签名后请求 POST /v1/web/base/login，换回 uid + cst 等完整会话 Cookie。
/// 窗口在屏幕外运行，不打断用户操作；单次交换完成后自动关闭。
/// </summary>
internal sealed class NeteaseSignedExchangeForm : Form
{
    private const string HelperUrl = "https://ds.163.com/";

    private static readonly string HelperHtml =
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
        NeteaseWebScript.SigTag +
        "</head><body><script>" + NeteaseWebScript.Exchange + "\n" + NeteaseWebScript.QrCookie + "</script></body></html>";

    private readonly IReadOnlyDictionary<string, string> _cookies;
    private readonly string _dataDirectory;
    private readonly string _qrUuid;
    private readonly WebView2 _web = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly List<MemoryStream> _streams = new();
    private bool _finished;

    public NeteaseSignedExchangeForm(IReadOnlyDictionary<string, string> cookies, string dataDirectory, string qrUuid = "")
    {
        _cookies = cookies;
        _dataDirectory = dataDirectory;
        _qrUuid = qrUuid ?? string.Empty;

        Text = "网易大神 · 正在确认登录";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Size = new Size(480, 360);
        ShowInTaskbar = false;
        MinimizeBox = false;
        MaximizeBox = false;
        BackColor = Color.White;

        _web.Dock = DockStyle.Fill;
        Controls.Add(_web);

        Shown += async (_, _) => await RunAsync();
        FormClosed += (_, _) =>
        {
            _cts.Cancel();
            foreach (var stream in _streams)
            {
                try { stream.Dispose(); } catch { }
            }
            _streams.Clear();
        };
    }

    /// <summary>成功时为接口原始响应体与合并后的 Cookie；失败或超时为 null。</summary>
    public NeteaseSignedLogin? Result { get; private set; }

    public string ErrorMessage { get; private set; } = string.Empty;

    private void OnWebResourceRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        try
        {
            var request = e.Request;
            var uri = new Uri(request.Uri);
            if (!string.Equals(uri.AbsolutePath, "/", StringComparison.OrdinalIgnoreCase))
                return;

            var stream = new MemoryStream(Encoding.UTF8.GetBytes(HelperHtml));
            _streams.Add(stream);
            e.Response = _web.CoreWebView2.Environment.CreateWebResourceResponse(
                stream, 200, "OK", "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store");
        }
        catch
        {
            // 构造响应失败时交由 WebView2 默认处理，最终会以超时/错误呈现给上层
        }
    }

    private async Task RunAsync()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            var folder = Path.Combine(_dataDirectory, "WebView2");
            Directory.CreateDirectory(folder);
            var env = await CoreWebView2Environment.CreateAsync(null, folder);
            await _web.EnsureCoreWebView2Async(env);
            if (IsDisposed || _finished)
                return;

            var core = _web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            try { core.CookieManager.DeleteAllCookies(); } catch { }

            // 把扫码会话 Cookie 注入 .163.com 域，页面里的 fetch 与 document.cookie 都能看到。
            foreach (var (name, value) in _cookies)
            {
                if (string.IsNullOrWhiteSpace(name))
                    continue;
                try
                {
                    var cookie = core.CookieManager.CreateCookie(name, value ?? string.Empty, ".163.com", "/");
                    cookie.IsSecure = true;
                    core.CookieManager.AddOrUpdateCookie(cookie);
                }
                catch
                {
                    // 个别 Cookie 名/值浏览器不接受时跳过，是否登录成功以接口响应为准
                }
            }

            core.AddWebResourceRequestedFilter(HelperUrl + "*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += OnWebResourceRequested;
            core.Navigate(HelperUrl);

            var token = _cts.Token;
            if (!await WaitForScriptAsync(token, "typeof window.__chExchange === 'function'", 15))
            {
                ErrorMessage = "网易安全组件页面加载超时";
                return;
            }

            if (_qrUuid.Length > 0)
            {
                // 扫码确认后必须由浏览器原生执行 qrcodeSetCookie（JSONP）：服务端用 Set-Cookie 在 .163.com 域种下登录态，
                // 之前用 HttpClient 抓取再手工注入会丢 Cookie，导致后面的签名登录一直是未登录（code 836）。
                await core.ExecuteScriptAsync("window.__chQrCookie(" + JsonSerializer.Serialize(_qrUuid) + "); 'ok'");
                if (!await WaitForScriptAsync(token, "!!(window.__chQrCookieResult && window.__chQrCookieResult.done)", 20))
                {
                    ErrorMessage = "网易扫码凭据换取超时";
                    return;
                }

                var qrError = await EvalStringAsync("(window.__chQrCookieResult.error || '')");
                if (qrError.Length > 0)
                {
                    ErrorMessage = qrError;
                    return;
                }
            }

            await core.ExecuteScriptAsync("window.__chExchange(); 'ok'");
            if (!await WaitForScriptAsync(token, "!!(window.__chExchangeResult && window.__chExchangeResult.done)", 20))
            {
                ErrorMessage = "网易安全组件响应超时";
                return;
            }

            var error = await EvalStringAsync("(window.__chExchangeResult.error || '')");
            if (error.Length > 0)
            {
                ErrorMessage = "网易登录接口请求失败：" + error;
                return;
            }

            var text = await EvalStringAsync("(window.__chExchangeResult.text || '')");

            // 读回 WebView2 里的 Cookie（页面写入的 cst 与服务端 Set-Cookie 的 GOD_UUID 等）
            var jar = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (name, value) in _cookies)
                jar[name] = value;
            foreach (var uri in new[] { "https://ds.163.com/", "https://inf.ds.163.com/", "https://q.reg.163.com/" })
            {
                try
                {
                    foreach (var cookie in await core.CookieManager.GetCookiesAsync(uri))
                    {
                        if (!string.IsNullOrEmpty(cookie.Name))
                            jar[cookie.Name] = cookie.Value;
                    }
                }
                catch
                {
                    // 某个域没有 Cookie 时继续
                }
            }

            var cst = await EvalStringAsync("(window.__chCookie ? window.__chCookie('cst') : '')");
            if (cst.Length > 0 && !jar.ContainsKey("cst"))
                jar["cst"] = cst;

            Result = new NeteaseSignedLogin(text, jar);
        }
        catch (OperationCanceledException)
        {
            // 取消：Result 保持为 null，由调用方提示
        }
        catch (Exception ex)
        {
            ErrorMessage = "网易签名组件初始化失败：" + ex.Message;
        }
        finally
        {
            if (!IsDisposed)
            {
                _finished = true;
                try { DialogResult = Result != null ? DialogResult.OK : DialogResult.Abort; } catch { }
                Close();
            }
        }
    }

    private async Task<bool> WaitForScriptAsync(CancellationToken token, string condition, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline && !token.IsCancellationRequested && !IsDisposed)
        {
            try
            {
                var core = _web.CoreWebView2;
                if (core != null)
                {
                    var raw = await core.ExecuteScriptAsync("(" + condition + ") ? '1' : '0'");
                    if (raw != null && raw.Trim().Trim('"') == "1")
                        return true;
                }
            }
            catch
            {
                // 页面还在加载时脚本可能暂不可用
            }

            try { await Task.Delay(250, token); } catch (OperationCanceledException) { return false; }
        }

        return false;
    }

    private async Task<string> EvalStringAsync(string expression)
    {
        try
        {
            var raw = await _web.CoreWebView2.ExecuteScriptAsync(expression);
            if (string.IsNullOrEmpty(raw) || raw == "null" || raw == "undefined")
                return string.Empty;
            try { return JsonSerializer.Deserialize<string>(raw) ?? string.Empty; }
            catch { return raw.Trim('"'); }
        }
        catch
        {
            return string.Empty;
        }
    }
}

/// <summary>
/// 把 WebView2 签名交换接入 <see cref="NeteaseAdapter.SignedLoginExchange"/>，负责在 UI 线程调度签名窗口。
/// </summary>
internal static class NeteaseSignedExchange
{
    private static Control? _anchor;
    private static string _dataDirectory = string.Empty;

    /// <summary>在 MainForm 创建句柄后调用：记录 UI 线程调度锚点与数据目录，并挂上签名交换。</summary>
    public static void Install(Control anchor, string dataDirectory)
    {
        _anchor = anchor;
        _dataDirectory = dataDirectory;
        NeteaseAdapter.SignedLoginExchange = ExchangeAsync;
        NeteaseAdapter.SignedQrExchange = ExchangeQrAsync;
    }

    private static Task<NeteaseSignedLogin?> ExchangeAsync(IReadOnlyDictionary<string, string> cookies, CancellationToken cancellationToken)
        => Dispatch(() => ExchangeOnUiAsync(cookies, cancellationToken), cancellationToken);

    private static Task<NeteaseSignedLogin?> ExchangeQrAsync(string uuid, IReadOnlyDictionary<string, string> cookies, CancellationToken cancellationToken)
        => Dispatch(() => ExchangeQrOnUiAsync(uuid, cookies, cancellationToken), cancellationToken);

    private static Task<NeteaseSignedLogin?> Dispatch(Func<Task<NeteaseSignedLogin?>> work, CancellationToken cancellationToken)
    {
        var anchor = _anchor;
        if (anchor == null || anchor.IsDisposed)
            return Task.FromException<NeteaseSignedLogin?>(new InvalidOperationException("网易安全组件尚未初始化"));

        if (cancellationToken.IsCancellationRequested)
            return Task.FromCanceled<NeteaseSignedLogin?>(cancellationToken);

        if (!anchor.InvokeRequired)
            return work();

        var tcs = new TaskCompletionSource<NeteaseSignedLogin?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            anchor.BeginInvoke(new Action(async () =>
            {
                try
                {
                    tcs.TrySetResult(await work());
                }
                catch (OperationCanceledException oce)
                {
                    tcs.TrySetCanceled(oce.CancellationToken);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
            }));
        }
        catch (Exception ex)
        {
            tcs.TrySetException(ex);
        }

        return tcs.Task;
    }

    private static Task<NeteaseSignedLogin?> ExchangeOnUiAsync(IReadOnlyDictionary<string, string> cookies, CancellationToken cancellationToken)
        => ShowExchangeFormAsync(new NeteaseSignedExchangeForm(cookies, _dataDirectory), cancellationToken);

    private static Task<NeteaseSignedLogin?> ExchangeQrOnUiAsync(string uuid, IReadOnlyDictionary<string, string> cookies, CancellationToken cancellationToken)
        => ShowExchangeFormAsync(new NeteaseSignedExchangeForm(cookies, _dataDirectory, uuid), cancellationToken);

    private static Task<NeteaseSignedLogin?> ShowExchangeFormAsync(NeteaseSignedExchangeForm form, CancellationToken cancellationToken)
    {
        using var owned = form;
        try
        {
            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!form.IsDisposed && form.IsHandleCreated)
                    {
                        form.BeginInvoke(new Action(() =>
                        {
                            if (!form.IsDisposed)
                                form.Close();
                        }));
                    }
                }
                catch
                {
                    // 表单可能已关闭
                }
            });
            form.ShowDialog();
            if (form.Result == null)
            {
                var message = form.ErrorMessage.Length > 0 ? form.ErrorMessage : "网易安全组件未能完成签名登录";
                return Task.FromException<NeteaseSignedLogin?>(new InvalidOperationException(message));
            }

            return Task.FromResult<NeteaseSignedLogin?>(form.Result);
        }
        catch (Exception ex)
        {
            return Task.FromException<NeteaseSignedLogin?>(ex);
        }
    }
}
