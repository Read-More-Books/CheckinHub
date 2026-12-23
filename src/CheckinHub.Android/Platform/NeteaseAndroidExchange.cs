using System.Text;
using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Webkit;
using CheckinHub.Core.Adapters;

namespace CheckinHub.Android.Platform;

/// <summary>
/// 网易大神登录在 Android 系统 WebView 中的官方组件页面与签名交换。
/// 复用桌面端验证过的官方 URS 网页登录组件（https://urswebzj.nosdn.127.net/webzj_cdn101/message.js）
/// 与 ds.163.com 的 sig WASM 签名组件（https://g.166.net/opd/latest/sig/bootstrap.js）。
/// 通过 ShouldInterceptRequest 在 https://ds.163.com/urs_helper.html 同源地址提供页面内容，
/// 不需要 WebView2。
/// </summary>
public sealed class NeteaseAndroidExchange
{
    public const string HelperUrl = "https://ds.163.com/urs_helper.html";
    public const string SigTag = "<script src=\"https://g.166.net/opd/latest/sig/bootstrap.js\"></script>";

    public const string ExchangeScript = """
        window.__chExchangeResult = { done: false, text: "", error: "", uid: "" };
        window.__chBusy = false;
        window.__chDeviceId = function () {
            var id = "";
            try { id = localStorage.getItem("ds-website-uuid") || ""; } catch (e) { }
            if (!id) {
                id = "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g, function (c) {
                    var r = Math.random() * 16 | 0;
                    return (c === "x" ? r : (r & 0x3 | 0x8)).toString(16);
                });
                try { localStorage.setItem("ds-website-uuid", id); } catch (e) { }
            }
            return id;
        };
        window.__chCookie = function (name) {
            var m = document.cookie.match(new RegExp("(?:^|;\\s*)" + name + "=([^;]*)"));
            if (!m) return "";
            try { return decodeURIComponent(m[1]); } catch (e) { return m[1]; }
        };
        window.__chExchange = async function () {
            if (window.__chBusy) return false;
            window.__chBusy = true;
            var result = window.__chExchangeResult = { done: false, text: "", error: "", uid: "" };
            var timer = null;
            var ctrl = null;
            try {
                if (!window.sig || typeof window.sig.default !== "function") throw new Error("网易安全组件 sig 未加载完成");
                var loadSig = function () {
                    return window.sig.default().then(function (s) {
                        window.__chSig = s;
                        return s;
                    });
                };
                var sigPromise = (window.__chSig ? Promise.resolve(window.__chSig) : loadSig()).catch(function () {
                    window.__chSig = null;
                    return loadSig();
                });
                var signer = await Promise.race([sigPromise, new Promise(function (_, reject) {
                    setTimeout(function () { reject(new Error("网易安全组件初始化超时")); }, 8000);
                })]);
                var csv = signer.get_version();
                var body = "null";
                var signed = JSON.parse(signer.gen_sign(body));
                var uid = window.__chCookie("GOD_UUID");
                var xsrf = window.__chCookie("GL-XSRF-TOKEN");
                ctrl = typeof AbortController !== "undefined" ? new AbortController() : null;
                if (ctrl) timer = setTimeout(function () { try { ctrl.abort(); } catch (e) { } }, 10000);
                var resp = await fetch("https://inf.ds.163.com/v1/web/base/login?csv=" + encodeURIComponent(csv), {
                    method: "POST",
                    credentials: "include",
                    signal: ctrl ? ctrl.signal : undefined,
                    headers: {
                        "Accept": "application/json, text/plain, */*",
                        "Content-Type": "application/json;charset=UTF-8",
                        "GL-ClientType": "61",
                        "GL-DeviceId": window.__chDeviceId(),
                        "GL-Uid": uid,
                        "GL-X-XSRF-TOKEN": xsrf,
                        "GL-Nonce": String(signed.timestamp),
                        "GL-CheckSum": String(signed.sign)
                    },
                    body: body
                });
                var text = await resp.text();
                result.text = text;
                try {
                    var json = JSON.parse(text);
                    if (json && json.code === 200 && json.result && json.result.cst) {
                        var cst = String(json.result.cst);
                        document.cookie = "cst=" + cst + "; domain=.ds.163.com; path=/; SameSite=Lax";
                        try { localStorage.setItem("cst", cst); } catch (e) { }
                    }
                } catch (e) { }
                result.uid = window.__chCookie("GOD_UUID");
            } catch (e) {
                result.error = String((e && e.message) || e);
            } finally {
                if (timer) { try { clearTimeout(timer); } catch (e) { } }
                result.done = true;
                window.__chBusy = false;
            }
            return true;
        };
        """;

    private const string QrCookieScript = """
        window.__chQrCookieResult = { done: false, code: "", desc: "", error: "" };
        window.__chQrCookie = function (uuid) {
            var result = window.__chQrCookieResult = { done: false, code: "", desc: "", error: "" };
            try {
                var cb = "_chq" + Date.now();
                var script = document.createElement("script");
                var timer = setTimeout(function () {
                    if (result.done) return;
                    result.error = "网易扫码凭据换取超时";
                    result.done = true;
                    try { script.remove(); } catch (e) { }
                }, 15000);
                window[cb] = function (data) {
                    clearTimeout(timer);
                    result.code = data && data.retCode ? String(data.retCode) : "";
                    result.desc = data && data.retDesc ? String(data.retDesc) : "";
                    if (result.code !== "200") {
                        result.error = "网易扫码凭据换取失败（retCode " + (result.code || "?") + (result.desc ? "：" + result.desc : "") + "）";
                    }
                    result.done = true;
                    try { delete window[cb]; } catch (e) { window[cb] = undefined; }
                    try { script.remove(); } catch (e) { }
                };
                script.onerror = function () {
                    clearTimeout(timer);
                    if (result.done) return;
                    result.error = "网易扫码凭据换取请求失败";
                    result.done = true;
                };
                script.src = "https://q.reg.163.com/qrcode/qrcodeSetCookie?product=godlike_web&uuid=" + encodeURIComponent(uuid)
                    + "&url=" + encodeURIComponent(window.location.href) + "&url2=" + encodeURIComponent(window.location.href) + "&callback=" + cb;
                document.body.appendChild(script);
            } catch (e) {
                result.error = String((e && e.message) || e);
                result.done = true;
            }
        };
        """;

    /// <summary>只有签名交换的最小页面（隐藏 WebView 使用）。</summary>
    public static readonly string ExchangeHtml =
        "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" + SigTag +
        "</head><body><script>" + ExchangeScript + "\n" + QrCookieScript + "</script></body></html>";

    /// <summary>官方 URS 手机号 / 邮箱登录组件 + 签名交换（可见登录弹窗使用）。</summary>
    public static readonly string UrsHtml = """
        <!DOCTYPE html>
        <html>
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width,initial-scale=1,maximum-scale=1,user-scalable=no">
        <style>
        html,body{margin:0;padding:0;background:#ffffff;}
        #js-urs-mobile{margin:0 auto;width:100%;max-width:420px;padding-top:6px;}
        </style>
        __CH_SIG_TAG__
        </head>
        <body>
        <div id="js-urs-mobile"></div>
        <script src="https://urswebzj.nosdn.127.net/webzj_cdn101/message.js"></script>
        <script>
        window.ursReady = false;
        window.smsSentOk = false;
        window.loginOkUser = "";
        window.ursInitError = "";
        try {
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
        } catch (e) {
            window.ursInitError = String((e && e.message) || e);
        }
        </script>
        <script>
        __CH_EXCHANGE_SCRIPT__
        </script>
        </body>
        </html>
        """.Replace("__CH_SIG_TAG__", SigTag)
        .Replace("__CH_EXCHANGE_SCRIPT__", ExchangeScript + "\n" + QrCookieScript);

    private readonly Activity _activity;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public NeteaseAndroidExchange(Activity activity)
    {
        _activity = activity;
    }

    public Task<NeteaseSignedLogin?> ExchangeAsync(IReadOnlyDictionary<string, string> cookies, CancellationToken ct)
        => RunExchangeAsync(cookies, null, ct);

    public Task<NeteaseSignedLogin?> ExchangeQrAsync(string uuid, IReadOnlyDictionary<string, string> cookies, CancellationToken ct)
        => RunExchangeAsync(cookies, uuid, ct);

    private Task<NeteaseSignedLogin?> RunExchangeAsync(
        IReadOnlyDictionary<string, string> cookies, string? qrUuid, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<NeteaseSignedLogin?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = ct.Register(() => tcs.TrySetCanceled(ct));
        _activity.RunOnUiThread(async () =>
        {
            try
            {
                await _gate.WaitAsync(ct).ConfigureAwait(true);
                try
                {
                    var result = await ExchangeOnUiAsync(cookies, qrUuid, ct).ConfigureAwait(true);
                    tcs.TrySetResult(result);
                }
                finally
                {
                    _gate.Release();
                }
            }
            catch (System.OperationCanceledException)
            {
                tcs.TrySetCanceled(ct);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }

    private static void LogWebView(string message)
        => global::Android.Util.Log.Info("CheckinHubNetease", "[Netease] webview " + message);

    private async Task<NeteaseSignedLogin?> ExchangeOnUiAsync(
        IReadOnlyDictionary<string, string> cookies, string? qrUuid, CancellationToken ct)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(25));
        var token = timeoutCts.Token;
        var web = CreateWebView(ExchangeHtml);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var stage = "创建隐藏 WebView";
        try
        {
            PrepareFreshCookies(cookies);
            Attach(web);
            web.LoadUrl(HelperUrl);

            stage = "等待安全组件脚本加载";
            if (!await WaitForScriptAsync(web, "typeof window.__chExchange === 'function'", 8, token).ConfigureAwait(true))
            {
                LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms TIMEOUT 8s");
                throw new InvalidOperationException("网易安全组件页面加载超时，请重试");
            }
            LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms ok");

            if (!string.IsNullOrEmpty(qrUuid))
            {
                stage = "扫码凭据换取 qrcodeSetCookie";
                await EvalRawAsync(web, "window.__chQrCookie(" + JsonSerializer.Serialize(qrUuid) + "); 'ok'").ConfigureAwait(true);
                if (!await WaitForScriptAsync(web, "!!(window.__chQrCookieResult && window.__chQrCookieResult.done)", 12, token).ConfigureAwait(true))
                {
                    LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms TIMEOUT 12s");
                    throw new InvalidOperationException("网易扫码凭据换取超时，请重试");
                }

                var qrError = await EvalStringAsync(web, "(window.__chQrCookieResult.error || '')").ConfigureAwait(true);
                if (qrError.Length > 0)
                {
                    LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms FAIL {qrError}");
                    throw new InvalidOperationException(qrError);
                }
                LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms ok");
            }

            stage = "WASM 签名并请求 /v1/web/base/login";
            await EvalRawAsync(web, "window.__chExchange(); 'ok'").ConfigureAwait(true);
            if (!await WaitForScriptAsync(web, "!!(window.__chExchangeResult && window.__chExchangeResult.done)", 12, token).ConfigureAwait(true))
            {
                LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms TIMEOUT 12s");
                throw new InvalidOperationException("网易安全组件响应超时，请重试");
            }

            var error = await EvalStringAsync(web, "(window.__chExchangeResult.error || '')").ConfigureAwait(true);
            if (error.Length > 0)
            {
                LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms FAIL {error}");
                throw new InvalidOperationException("网易登录接口请求失败：" + error);
            }

            var text = await EvalStringAsync(web, "(window.__chExchangeResult.text || '')").ConfigureAwait(true);
            LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms done bodyLen={text.Length}");
            var jar = CollectCookies();
            foreach (var (name, value) in cookies)
            {
                if (!jar.ContainsKey(name))
                    jar[name] = value;
            }

            var cst = await EvalStringAsync(web, "(window.__chCookie ? window.__chCookie('cst') : '')").ConfigureAwait(true);
            if (cst.Length > 0)
                jar["cst"] = cst;

            return new NeteaseSignedLogin(text, jar);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            LogWebView($"step={stage} elapsed={stopwatch.ElapsedMilliseconds}ms TIMEOUT 25s");
            throw new InvalidOperationException("网易安全组件处理超时，请检查网络后重试");
        }
        finally
        {
            DestroyWebView(web);
        }
    }

    public static WebView CreateWebView(Activity activity, string helperHtml)
    {
        var web = new WebView(activity);
        web.Settings.JavaScriptEnabled = true;
        web.Settings.DomStorageEnabled = true;
        web.Settings.JavaScriptCanOpenWindowsAutomatically = true;
        web.Settings.AllowFileAccess = false;
        web.Settings.SetSupportMultipleWindows(false);
        web.SetWebViewClient(new HelperClient(helperHtml));
        web.SetWebChromeClient(new WebChromeClient());
        web.SetBackgroundColor(Color.White);
        return web;
    }

    private WebView CreateWebView(string helperHtml) => CreateWebView(_activity, helperHtml);

    private void Attach(WebView web)
    {
        try
        {
            _activity.AddContentView(web, new ViewGroup.LayoutParams(1, 1));
        }
        catch
        {
            // 附加失败时仍可尝试加载页面
        }
    }

    private static void DestroyWebView(WebView web)
    {
        try
        {
            web.StopLoading();
            (web.Parent as ViewGroup)?.RemoveView(web);
            web.Destroy();
        }
        catch
        {
            // 清理失败忽略
        }
    }

    /// <summary>清空 Cookie 并写入提供的会话 Cookie，确保每次交换使用独立会话。</summary>
    public static void PrepareFreshCookies(IReadOnlyDictionary<string, string>? cookies)
    {
        var manager = CookieManager.Instance;
        if (manager == null)
            return;
        manager.SetAcceptCookie(true);
        try
        {
            manager.RemoveAllCookies(null);
            manager.Flush();
        }
        catch
        {
            // 清理失败不阻断登录
        }

        if (cookies == null)
            return;
        foreach (var (name, value) in cookies)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            try
            {
                manager.SetCookie("https://ds.163.com/",
                    $"{name}={value}; Domain=.163.com; Path=/; Secure");
            }
            catch
            {
                // 个别 Cookie 不被 WebView 接受时跳过，是否成功以接口响应为准
            }
        }

        manager.Flush();
    }

    public static Dictionary<string, string> CollectCookies()
    {
        var jar = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var manager = CookieManager.Instance;
        if (manager == null)
            return jar;
        foreach (var url in new[]
                 {
                     "https://ds.163.com/", "https://inf.ds.163.com/", "https://q.reg.163.com/",
                     "https://urs.163.com/", "https://reg.163.com/", "https://www.163.com/",
                 })
        {
            try
            {
                var raw = manager.GetCookie(url);
                if (string.IsNullOrEmpty(raw))
                    continue;
                foreach (var part in raw.Split(';'))
                {
                    var pair = part.Trim();
                    var idx = pair.IndexOf('=');
                    if (idx <= 0)
                        continue;
                    var name = pair[..idx].Trim();
                    var value = pair[(idx + 1)..].Trim();
                    if (name.Length > 0)
                        jar[name] = value;
                }
            }
            catch
            {
                // 某个域读取失败时继续
            }
        }

        return jar;
    }

    public static string CookieHeader(Dictionary<string, string> jar)
        => string.Join("; ", jar.Select(kv => $"{kv.Key}={kv.Value}"));

    public static WebResourceResponse BuildHelperResponse(string html)
        => new("text/html", "utf-8", new MemoryStream(Encoding.UTF8.GetBytes(html)));

    public static async Task<string> EvalRawAsync(WebView web, string script, int timeoutMs = 6000)
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            web.EvaluateJavascript(script, new EvalCallback(tcs));
        }
        catch
        {
            return string.Empty;
        }

        var completed = await Task.WhenAny(tcs.Task, Task.Delay(timeoutMs)).ConfigureAwait(false);
        return completed == tcs.Task ? await tcs.Task.ConfigureAwait(false) : string.Empty;
    }

    public static async Task<string> EvalStringAsync(WebView web, string expression, int timeoutMs = 6000)
        => DecodeJsString(await EvalRawAsync(web, expression, timeoutMs).ConfigureAwait(false));

    public static string DecodeJsString(string? raw)
    {
        if (string.IsNullOrEmpty(raw) || raw == "null" || raw == "undefined")
            return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            return doc.RootElement.ValueKind == JsonValueKind.String
                ? doc.RootElement.GetString() ?? string.Empty
                : doc.RootElement.GetRawText();
        }
        catch
        {
            return raw.Trim('"');
        }
    }

    public static async Task<bool> WaitForScriptAsync(WebView web, string condition, int seconds, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var raw = await EvalRawAsync(web, $"({condition}) ? '1' : '0'", 2000).ConfigureAwait(false);
                if (DecodeJsString(raw) == "1")
                    return true;
            }
            catch
            {
                // 页面还在加载时脚本可能暂不可用
            }

            await Task.Delay(250, ct).ConfigureAwait(false);
        }

        return false;
    }

    private sealed class HelperClient : WebViewClient
    {
        private readonly string _html;

        public HelperClient(string html) => _html = html;

        public override WebResourceResponse? ShouldInterceptRequest(WebView? view, IWebResourceRequest? request)
        {
            var url = request?.Url?.ToString() ?? string.Empty;
            if (url.StartsWith(HelperUrl, StringComparison.OrdinalIgnoreCase))
                return BuildHelperResponse(_html);
            return base.ShouldInterceptRequest(view, request);
        }
    }

    private sealed class EvalCallback : Java.Lang.Object, IValueCallback
    {
        private readonly TaskCompletionSource<string> _tcs;

        public EvalCallback(TaskCompletionSource<string> tcs) => _tcs = tcs;

        public void OnReceiveValue(Java.Lang.Object? value)
            => _tcs.TrySetResult(value?.ToString() ?? string.Empty);
    }
}
