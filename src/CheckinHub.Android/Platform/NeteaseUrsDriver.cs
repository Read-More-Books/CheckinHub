using Stopwatch = System.Diagnostics.Stopwatch;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Android.App;
using Android.Graphics;
using Android.Views;
using Android.Webkit;
using CheckinHub.Core.Adapters;
using CheckinHub.Core.Net;

namespace CheckinHub.Android.Platform;

/// <summary>后台驱动官方 URS 组件失败，需要回退到显示的官方登录页。Step 为具体失败步骤。</summary>
public sealed class NeteaseUrsFallbackException : Exception
{
    public string Step { get; }

    public string Reason { get; }

    public NeteaseUrsFallbackException(string step, string reason) : base($"步骤「{step}」失败：{reason}")
    {
        Step = step;
        Reason = reason;
    }
}

/// <summary>
/// 网易大神登录：隐藏 WebView 后台运行官方 URS 组件（ds.163.com/urs_helper.html），
/// 通过 postMessage 向 dl.reg.163.com 的官方 iframe 注入驱动脚本完成代填手机号、点击获取验证码、
/// 填写验证码和提交登录；每一步都有就绪检测与独立超时，失败抛出 <see cref="NeteaseUrsFallbackException"/>
/// 供界面回退到可见的官方登录页。
/// </summary>
public sealed class NeteaseUrsDriver
{
    private const string Tag = "CHNeteaseUrs";
    public const string HelperUrl = "https://ds.163.com/urs_helper.html";

    private static readonly string DriverHtml = """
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
        window.__chUrs = {
            loaded: true,
            ursReady: false,
            initError: "",
            smsSentOk: false,
            loginUser: "",
            iframeReady: false,
            iframeSrc: "",
            iframeState: {},
            lastAction: null,
            log: []
        };
        window.__chUrsLog = function (text) {
            try {
                window.__chUrs.log.push(String(text));
                if (window.__chUrs.log.length > 30) window.__chUrs.log.shift();
            } catch (e) { }
        };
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
                initReady: function () {
                    window.ursReady = true;
                    window.__chUrs.ursReady = true;
                    window.__chUrsLog("initReady");
                },
                sendSmsOk: function () {
                    window.smsSentOk = true;
                    window.__chUrs.smsSentOk = true;
                    window.__chUrsLog("sendSmsOk");
                },
                logincb: function (u) {
                    var value = u || "ok";
                    window.loginOkUser = value;
                    window.__chUrs.loginUser = value;
                    window.__chUrsLog("logincb");
                }
            });
            window._urs = urs;
        } catch (e) {
            window.ursInitError = String((e && e.message) || e);
            window.__chUrs.initError = window.ursInitError;
        }
        // 预初始化签名组件，避免登录成功后再等待 WASM 下载与初始化
        setTimeout(function () {
            try {
                if (!window.__chSig && window.sig && typeof window.sig.default === "function") {
                    var warm = window.sig.default();
                    window.__chSig = warm;
                    if (warm && typeof warm.catch === "function") {
                        warm.catch(function () { if (window.__chSig === warm) window.__chSig = null; });
                    }
                }
            } catch (e) { }
        }, 60);
        window.addEventListener("message", function (ev) {
            var d = ev.data || {};
            if (!d || d.source !== "ch-urs") return;
            if (d.type === "hello") {
                window.__chUrs.iframeReady = true;
            } else if (d.type === "state") {
                window.__chUrs.iframeReady = true;
                window.__chUrs.iframeState = d.state || {};
            } else if (d.type === "action") {
                window.__chUrs.lastAction = {
                    action: d.action || "",
                    ok: !!d.ok,
                    error: d.error || "",
                    step: d.step || d.action || ""
                };
                window.__chUrsLog("action " + (d.action || "") + " ok=" + !!d.ok + " err=" + (d.error || ""));
            }
        });
        window.__chUrsSend = function (cmd) {
            var f = document.querySelector("iframe");
            if (!f || !f.contentWindow) return false;
            if (cmd && cmd.cmd) window.__chUrs.lastAction = null;
            try {
                f.contentWindow.postMessage({ source: "ch-parent", cmd: cmd }, "*");
                if (f.src) window.__chUrs.iframeSrc = f.src;
                return true;
            } catch (e) {
                window.__chUrsLog("send fail " + e);
                return false;
            }
        };
        window.__chUrsResetSms = function () {
            window.smsSentOk = false;
            window.__chUrs.smsSentOk = false;
            window.__chUrs.lastAction = null;
        };
        setInterval(function () {
            try {
                var f = document.querySelector("iframe");
                if (f && f.src) window.__chUrs.iframeSrc = f.src;
            } catch (e) { }
        }, 500);
        </script>
        <script>
        __CH_EXCHANGE_SCRIPT__
        </script>
        </body>
        </html>
        """.Replace("__CH_SIG_TAG__", NeteaseAndroidExchange.SigTag)
        .Replace("__CH_EXCHANGE_SCRIPT__", NeteaseAndroidExchange.ExchangeScript);

    private const string IframeDriverScript = """
        <script>
        (function () {
            if (window.__chUrsDriverInstalled) return;
            window.__chUrsDriverInstalled = true;
            var last = {
                ready: false,
                mode: "unknown",
                accountFilled: false,
                codeFilled: false,
                smsSent: false,
                captcha: false,
                errorText: "",
                sendText: "",
                submitText: "",
                hasAccountInput: false,
                hasCodeInput: false,
                hasSubmitBtn: false,
                href: location.href
            };
            var pending = null;
            function send(type, payload) {
                try {
                    var m = { source: "ch-urs", type: type, state: last, ts: Date.now() };
                    if (payload) for (var k in payload) m[k] = payload[k];
                    window.parent.postMessage(m, "*");
                } catch (e) { }
            }
            function visible(e) {
                if (!e) return false;
                try {
                    var s = window.getComputedStyle ? getComputedStyle(e) : null;
                    var r = e.getBoundingClientRect ? e.getBoundingClientRect() : null;
                    return (!s || (s.display !== "none" && s.visibility !== "hidden" && s.opacity !== "0"))
                        && (!r || (r.width > 0 && r.height > 0));
                } catch (e) { return false; }
            }
            function txt(e) {
                return e ? String(e.innerText || e.textContent || "").replace(/\s+/g, " ").trim() : "";
            }
            function all(sel) {
                try { return Array.prototype.slice.call(document.querySelectorAll(sel)); } catch (e) { return []; }
            }
            function firstVisible(sel) {
                var list = all(sel);
                for (var i = 0; i < list.length; i++) if (visible(list[i])) return list[i];
                return null;
            }
            function findAccountInput() {
                var p = firstVisible("#phoneipt");
                if (p) return p;
                var list = all('input[name="email"], input[name="phone"]');
                for (var i = 0; i < list.length; i++) {
                    var e = list[i];
                    if (visible(e) && String(e.type || "").toLowerCase() !== "password") return e;
                }
                return null;
            }
            function findCodeInput() {
                return firstVisible('input[name="phonecode"], input[name="smscode"], input[data-name="smscode"]');
            }
            function findSendBtn() {
                var e = firstVisible("a.getsmscode, .getsmscode");
                if (e) return e;
                var list = all("a,button,div,span");
                for (var i = 0; i < list.length; i++) {
                    var x = list[i];
                    if (!visible(x)) continue;
                    var t = txt(x);
                    if (t.length > 0 && t.length < 20 && (t.indexOf("获取验证码") >= 0 || t.indexOf("重新获取") >= 0 || t.indexOf("重新发送") >= 0 || /秒后重发/.test(t))) {
                        if (x.children && x.children.length > 0) continue;
                        return x;
                    }
                }
                return null;
            }
            function findSubmitBtn() {
                var m = firstVisible("#submitBtn, #dologin");
                if (m) return m;
                var list = all(".loginbox .u-loginbtn, .btnbox .u-loginbtn, a.u-loginbtn, .u-loginbtn");
                for (var i = list.length - 1; i >= 0; i--) {
                    var e = list[i];
                    if (!visible(e)) continue;
                    var t = txt(e);
                    if (!t || t.indexOf("获取验证码") >= 0) continue;
                    if (String(e.className || "").indexOf("getsmscode") >= 0) continue;
                    return e;
                }
                return null;
            }
            function detectCaptcha() {
                var sels = [".cap-box", ".ScapTcha", ".geetest_panel", ".geetest_holder", ".geetest_popup_box",
                    "#nc_1_wrapper", ".yidun", ".yidun_popup", "iframe[src*='captcha']", "iframe[id*='captcha']"];
                for (var i = 0; i < sels.length; i++) {
                    var list = all(sels[i]);
                    for (var j = 0; j < list.length; j++) if (visible(list[j])) return true;
                }
                var t = txt(document.body);
                return /请先拖动滑块|拖动滑块进行安全验证|请完成.*验证|请先进行验证|人机验证|滑动验证|点击按钮进行验证/.test(t);
            }
            function readError() {
                var sels = ["#nerror", ".m-nerror", ".m-ferror", ".smserror", ".smserror2", ".fail0", ".fail1", ".m-nerror .ferrorhead"];
                for (var i = 0; i < sels.length; i++) {
                    var list = all(sels[i]);
                    for (var j = 0; j < list.length; j++) {
                        var e = list[j];
                        if (!visible(e)) continue;
                        var t = txt(e);
                        if (t.length >= 2 && t.length <= 160) return t;
                    }
                }
                return "";
            }
            function isSmsSent(text) {
                if (!text) return false;
                if (text.indexOf("获取验证码") >= 0) return false;
                return /秒|重新获取|重新发送|重发/.test(text);
            }
            function setVal(el, value) {
                if (!el) return false;
                try { el.focus(); } catch (e) { }
                try {
                    var desc = window.HTMLInputElement ? Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, "value") : null;
                    if (desc && desc.set) desc.set.call(el, value); else el.value = value;
                } catch (e) { try { el.value = value; } catch (_) { } }
                var events = ["input", "change", "propertychange", "keyup", "keydown"];
                for (var i = 0; i < events.length; i++) {
                    try { el.dispatchEvent(new Event(events[i], { bubbles: true })); } catch (e) { }
                }
                try {
                    if (typeof InputEvent !== "undefined") el.dispatchEvent(new InputEvent("input", { bubbles: true, inputType: "insertText", data: value }));
                } catch (e) { }
                try { el.blur(); } catch (e) { }
                return String(el.value || "") === String(value);
            }
            function clickEl(el) {
                if (!el) return false;
                try { el.click(); return true; } catch (e) {
                    try { el.dispatchEvent(new MouseEvent("click", { bubbles: true, cancelable: true })); return true; } catch (_) { return false; }
                }
            }
            function ensureClause() {
                var list = all(".fur-agree-4 input.zc-un-login, .u-zc-agree input.zc-un-login, input.zc-un-login, input.dl-clause-login");
                for (var i = 0; i < list.length; i++) {
                    var cb = list[i];
                    if (visible(cb) && !cb.checked) clickEl(cb);
                }
            }
            function sendAction(action, ok, error) {
                if (pending) pending = null;
                last.accountFilled = action === "fill_account" ? !!ok : last.accountFilled;
                last.codeFilled = action === "fill_code" ? !!ok : last.codeFilled;
                send("action", { action: action, ok: !!ok, error: error || "", step: action });
                refresh();
            }
            function checkPending() {
                if (!pending) return;
                var p = pending;
                if (Date.now() - p.start > 16000) {
                    pending = null;
                    send("action", { action: p.name, ok: false, error: p.timeoutError, step: p.name });
                    return;
                }
                if (p.name === "request_sms") {
                    if (last.captcha) {
                        pending = null;
                        send("action", { action: "request_sms", ok: false, error: "触发网易人机验证", step: "request_sms" });
                        return;
                    }
                    if (isSmsSent(last.sendText) || last.smsSent) {
                        pending = null;
                        send("action", { action: "request_sms", ok: true, error: "", step: "request_sms" });
                        return;
                    }
                    if (last.errorText && last.errorText !== p.baselineError) {
                        pending = null;
                        send("action", { action: "request_sms", ok: false, error: last.errorText, step: "request_sms" });
                        return;
                    }
                } else if (p.name === "submit_login") {
                    if (last.captcha) {
                        pending = null;
                        send("action", { action: "submit_login", ok: false, error: "触发网易人机验证", step: "submit_login" });
                        return;
                    }
                    if (last.errorText && last.errorText !== p.baselineError) {
                        pending = null;
                        send("action", { action: "submit_login", ok: false, error: last.errorText, step: "submit_login" });
                        return;
                    }
                }
            }
            function refresh() {
                try {
                    last.href = location.href;
                    last.hasAccountInput = !!findAccountInput();
                    last.hasCodeInput = !!findCodeInput();
                    last.hasSubmitBtn = !!findSubmitBtn();
                    last.captcha = detectCaptcha();
                    last.errorText = readError();
                    var sb = findSendBtn();
                    last.sendText = sb ? txt(sb) : "";
                    var lb = findSubmitBtn();
                    last.submitText = lb ? txt(lb) : "";
                    if (isSmsSent(last.sendText)) last.smsSent = true;
                    else if (last.sendText.indexOf("获取验证码") >= 0) last.smsSent = false;
                    var em = document.querySelector("#mailModule");
                    var mm = document.querySelector("#mobileModule");
                    if (em && String(em.className || "").indexOf("active") >= 0) last.mode = "email";
                    else if (mm && String(mm.className || "").indexOf("active") >= 0) last.mode = "mobile";
                    else if (em || mm) last.mode = "mobile";
                    last.ready = !!(last.hasAccountInput && (last.hasCodeInput || last.hasSubmitBtn || last.mode === "email"));
                    if (pending) checkPending();
                } catch (e) { }
                send("state");
            }
            function doFillAccount(cmd) {
                var account = String(cmd.account || "");
                var isEmail = !!cmd.isEmail;
                if (isEmail) {
                    var mailTab = document.querySelector("#mailModule");
                    if (mailTab && String(mailTab.className || "").indexOf("active") < 0) clickEl(mailTab);
                    setTimeout(function () {
                        var input = firstVisible('input[name="email"]');
                        if (!input) { sendAction("fill_account", false, "未找到邮箱输入框（页面结构可能已变化）"); return; }
                        ensureClause();
                        setVal(input, account);
                        setTimeout(function () {
                            var ok = !!input && String(input.value || "") === account;
                            last.accountFilled = ok;
                            sendAction("fill_account", ok, ok ? "" : "填写邮箱后页面未接受输入");
                        }, 220);
                    }, 650);
                    return;
                }
                var mobileTab = document.querySelector("#mobileModule");
                var switched = false;
                if (mobileTab && String(mobileTab.className || "").indexOf("active") < 0) {
                    switched = clickEl(mobileTab);
                }
                setTimeout(function () {
                    var input = findAccountInput();
                    if (!input) { sendAction("fill_account", false, "未找到手机号输入框（页面结构可能已变化）"); return; }
                    ensureClause();
                    setVal(input, account);
                    setTimeout(function () {
                        var ok = !!input && String(input.value || "") === account;
                        last.accountFilled = ok;
                        sendAction("fill_account", ok, ok ? "" : "填写手机号后页面未接受输入");
                    }, 220);
                }, switched ? 480 : 60);
            }
            function doFillCode(cmd) {
                var code = String(cmd.code || "");
                var input = findCodeInput();
                if (!input) { sendAction("fill_code", false, "未找到验证码输入框（页面结构可能已变化）"); return; }
                ensureClause();
                setVal(input, code);
                setTimeout(function () {
                    var ok = !!input && String(input.value || "") === code;
                    last.codeFilled = ok;
                    sendAction("fill_code", ok, ok ? "" : "填写验证码后页面未接受输入");
                }, 200);
            }
            function doFillEmailAccount(cmd) {
                var email = String(cmd.email || "");
                var mailTab = document.querySelector("#mailModule");
                var switched = false;
                if (mailTab && String(mailTab.className || "").indexOf("active") < 0) {
                    switched = clickEl(mailTab);
                }
                setTimeout(function () {
                    var input = firstVisible('input[name="email"]');
                    if (!input) { sendAction("fill_email_account", false, "未找到邮箱输入框（页面结构可能已变化）"); return; }
                    ensureClause();
                    setVal(input, email);
                    setTimeout(function () {
                        var ok = !!input && String(input.value || "") === email;
                        last.accountFilled = ok;
                        sendAction("fill_email_account", ok, ok ? "" : "填写邮箱后页面未接受输入");
                    }, 220);
                }, switched ? 500 : 60);
            }
            function doFillEmailPassword(cmd) {
                var password = String(cmd.password || "");
                var input = firstVisible('input[name="password"]');
                if (!input) { sendAction("fill_email_password", false, "未找到密码输入框（页面结构可能已变化）"); return; }
                setVal(input, password);
                setTimeout(function () {
                    var ok = !!input && String(input.value || "") === password;
                    sendAction("fill_email_password", ok, ok ? "" : "填写密码后页面未接受输入");
                }, 220);
            }
            function doRequestSms() {
                var sb = findSendBtn();
                if (!sb) { sendAction("request_sms", false, "未找到「获取验证码」按钮（页面结构可能已变化）"); return; }
                var acc = findAccountInput();
                if (!acc || !String(acc.value || "").trim()) { sendAction("request_sms", false, "手机号为空，请先填写手机号"); return; }
                ensureClause();
                pending = { name: "request_sms", start: Date.now(), baselineError: last.errorText, timeoutError: "点击获取验证码后 15 秒内无响应" };
                clickEl(sb);
                setTimeout(refresh, 350);
                setTimeout(refresh, 900);
            }
            function doSubmitLogin() {
                var sb = findSubmitBtn();
                if (!sb) { sendAction("submit_login", false, "未找到登录按钮（页面结构可能已变化）"); return; }
                var isEmailMode = last.mode === "email";
                if (isEmailMode) {
                    var ei = firstVisible('input[name="email"]');
                    var pw = firstVisible('input[name="password"]');
                    if (!ei || !String(ei.value || "").trim()) { sendAction("submit_login", false, "邮箱为空，请先填写邮箱"); return; }
                    if (!pw || !String(pw.value || "")) { sendAction("submit_login", false, "密码为空，请先填写密码"); return; }
                } else {
                    var ci = findCodeInput();
                    if (!ci || !String(ci.value || "").trim()) { sendAction("submit_login", false, "验证码为空，请先填写验证码"); return; }
                }
                ensureClause();
                pending = { name: "submit_login", start: Date.now(), baselineError: last.errorText, timeoutError: "提交登录后 15 秒内无响应" };
                clickEl(sb);
                setTimeout(refresh, 350);
                setTimeout(refresh, 900);
            }
            window.addEventListener("message", function (ev) {
                var d = ev.data || {};
                if (!d || d.source !== "ch-parent") return;
                var c = d.cmd || {};
                var name = c.cmd || c.type || "";
                pending = null;
                if (name === "fill_account") doFillAccount(c);
                else if (name === "fill_code") doFillCode(c);
                else if (name === "fill_email_account") doFillEmailAccount(c);
                else if (name === "fill_email_password") doFillEmailPassword(c);
                else if (name === "request_sms") doRequestSms();
                else if (name === "submit_login") doSubmitLogin();
            });
            try { send("hello"); } catch (e) { }
            setInterval(refresh, 250);
            setTimeout(refresh, 80);
            setTimeout(refresh, 500);
            setTimeout(refresh, 1200);
        })();
        </script>
        """;

    private readonly Activity _activity;
    private readonly Dictionary<string, string> _frameHtmlCache = new(StringComparer.OrdinalIgnoreCase);
    private WebView? _web;
    private bool _ready;
    private bool _disposed;
    private Task? _loadTask;
    private string _lastStage = string.Empty;

    public NeteaseUrsDriver(Activity activity)
    {
        _activity = activity;
    }

    public bool IsReady => _ready;

    /// <summary>当前阶段提示（加载登录页 / 填写手机号 / 发送验证码 / 登录 / 换取会话），用于界面实时展示。</summary>
    public Action<string>? StageChanged { get; set; }

    private void ReportStage(string text)
    {
        if (string.IsNullOrEmpty(text) || text == _lastStage)
            return;
        _lastStage = text;
        try
        {
            StageChanged?.Invoke(text);
        }
        catch
        {
            // 界面更新失败不影响后台登录流程
        }
    }

    /// <summary>加载后台官方登录页，等待 URS 初始化回调与 iframe 驱动就绪。超时 12 秒。</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        if (_ready)
            return;
        var task = _loadTask;
        if (task == null)
        {
            task = LoadCoreAsync(ct);
            _loadTask = task;
        }

        try
        {
            await task.ConfigureAwait(true);
        }
        catch
        {
            if (ReferenceEquals(_loadTask, task))
                _loadTask = null;
            throw;
        }
    }

    private async Task LoadCoreAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (_disposed)
            throw new NeteaseUrsFallbackException("加载官方登录页", "后台登录组件已关闭");

        var sw = Stopwatch.StartNew();
        global::Android.Util.Log.Info(Tag, "step=load start");
        ReportStage("正在加载官方登录页…");
        CreateWebView();
        var deadline = DateTime.UtcNow.AddSeconds(12);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var state = await ReadStateAsync().ConfigureAwait(true);
            if (state != null)
            {
                var initError = Str(state["initError"]);
                if (initError.Length > 0)
                {
                    global::Android.Util.Log.Info(Tag, $"step=load initError={initError} elapsed={sw.ElapsedMilliseconds}ms");
                    throw new NeteaseUrsFallbackException("加载官方登录页", "URS 组件初始化失败：" + initError);
                }

                var iframe = state["iframeState"] as JsonObject;
                var iframeReady = Bolt(state["iframeReady"]);
                var ursReady = Bolt(state["ursReady"]);
                var formReady = iframe != null && Bolt(iframe["ready"]);
                if (ursReady && !iframeReady)
                    ReportStage("官方组件已初始化，正在加载登录表单…");
                else if (iframeReady && !formReady)
                    ReportStage("正在等待登录表单就绪…");
                // iframe 驱动已上报就绪即可开始代填，不再额外等待 URS initReady 回调。
                if (iframeReady && formReady)
                {
                    _ready = true;
                    ReportStage("官方登录组件已就绪");
                    global::Android.Util.Log.Info(Tag, $"step=load ok elapsed={sw.ElapsedMilliseconds}ms");
                    return;
                }
            }

            await Task.Delay(200, ct).ConfigureAwait(true);
        }

        var diag = await DescribeStateAsync(await ReadStateAsync().ConfigureAwait(true)).ConfigureAwait(true);
        global::Android.Util.Log.Info(Tag, $"step=load timeout elapsed={sw.ElapsedMilliseconds}ms detail={diag}");
        throw new NeteaseUrsFallbackException("加载官方登录页", $"后台登录组件 12 秒内未就绪（{diag}）");
    }

    /// <summary>后台发送短信验证码：填手机号（超时 6 秒）→ 点击获取验证码（超时 18 秒）。</summary>
    public async Task SendCodeAsync(string account, CancellationToken ct)
    {
        await LoadAsync(ct).ConfigureAwait(true);
        await FillAccountAsync(account, ct).ConfigureAwait(true);
        await RequestSmsAsync(ct).ConfigureAwait(true);
    }

    public async Task FillAccountAsync(string account, CancellationToken ct)
    {
        await LoadAsync(ct).ConfigureAwait(true);
        var sw = Stopwatch.StartNew();
        ReportStage("正在填写手机号…");
        global::Android.Util.Log.Info(Tag, "step=fill_account start");
        var sent = await SendCommandAsync(new JsonObject
        {
            ["cmd"] = "fill_account",
            ["account"] = account,
            ["isEmail"] = false,
        }).ConfigureAwait(true);
        if (!sent)
            throw new NeteaseUrsFallbackException("填写手机号", "无法向官方登录组件发送填写指令（页面可能已变化）");

        var state = await WaitForActionAsync("fill_account", TimeSpan.FromSeconds(6), ct).ConfigureAwait(true);
        if (state == null)
        {
            var diag = await DescribeStateAsync(await ReadStateAsync().ConfigureAwait(true)).ConfigureAwait(true);
            global::Android.Util.Log.Info(Tag, $"step=fill_account timeout elapsed={sw.ElapsedMilliseconds}ms detail={diag}");
            throw new NeteaseUrsFallbackException("填写手机号", $"6 秒内未完成填写（{diag}）");
        }

        var action = state["lastAction"] as JsonObject;
        if (action == null || !Bolt(action["ok"]))
        {
            var error = Str(action?["error"]);
            global::Android.Util.Log.Info(Tag, $"step=fill_account fail elapsed={sw.ElapsedMilliseconds}ms error={error}");
            throw new NeteaseUrsFallbackException("填写手机号", error.Length > 0 ? error : "官方登录页未接受手机号输入");
        }

        global::Android.Util.Log.Info(Tag, $"step=fill_account ok elapsed={sw.ElapsedMilliseconds}ms");
    }

    /// <summary>邮箱在官方组件中仅支持密码登录：切到邮箱标签并填入邮箱，供可见页回退使用。</summary>
    public async Task PrepareEmailFallbackAsync(string account, CancellationToken ct)
    {
        await LoadAsync(ct).ConfigureAwait(true);
        try
        {
            var sent = await SendCommandAsync(new JsonObject
            {
                ["cmd"] = "fill_account",
                ["account"] = account,
                ["isEmail"] = true,
            }).ConfigureAwait(true);
            if (sent)
                await WaitForActionAsync("fill_account", TimeSpan.FromSeconds(6), ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Info(Tag, "email prefill fallback: " + ex.Message);
        }
    }

    private async Task RequestSmsAsync(CancellationToken ct)
    {
        await NeteaseAndroidExchange.EvalStringAsync(_web!, "window.__chUrsResetSms ? (window.__chUrsResetSms(), 'ok') : 'ok'", 1500).ConfigureAwait(true);
        var sw = Stopwatch.StartNew();
        ReportStage("正在发送验证码…");
        global::Android.Util.Log.Info(Tag, "step=request_sms start");
        var sent = await SendCommandAsync(new JsonObject { ["cmd"] = "request_sms" }).ConfigureAwait(true);
        if (!sent)
            throw new NeteaseUrsFallbackException("触发发送验证码", "无法向官方登录组件发送发码指令（页面可能已变化）");

        var deadline = DateTime.UtcNow.AddSeconds(18);
        JsonObject? lastState = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var state = await ReadStateAsync().ConfigureAwait(true);
            if (state != null)
            {
                lastState = state;
                if (Bolt(state["smsSentOk"]))
                {
                    global::Android.Util.Log.Info(Tag, $"step=request_sms ok(smsSentOk) elapsed={sw.ElapsedMilliseconds}ms");
                    return;
                }

                var iframe = state["iframeState"] as JsonObject;
                if (iframe != null && Bolt(iframe["captcha"]))
                {
                    global::Android.Util.Log.Info(Tag, $"step=request_sms captcha elapsed={sw.ElapsedMilliseconds}ms");
                    throw new NeteaseUrsFallbackException("触发发送验证码", "触发网易人机验证");
                }

                var action = state["lastAction"] as JsonObject;
                if (action != null && Str(action["action"]) == "request_sms")
                {
                    if (Bolt(action["ok"]))
                    {
                        global::Android.Util.Log.Info(Tag, $"step=request_sms ok elapsed={sw.ElapsedMilliseconds}ms");
                        return;
                    }

                    var error = Str(action["error"]);
                    global::Android.Util.Log.Info(Tag, $"step=request_sms fail elapsed={sw.ElapsedMilliseconds}ms error={error}");
                    throw new NeteaseUrsFallbackException("触发发送验证码", error.Length > 0 ? error : "官方登录组件未接受发送验证码请求");
                }
            }

            await Task.Delay(200, ct).ConfigureAwait(true);
        }

        var diag = await DescribeStateAsync(lastState).ConfigureAwait(true);
        global::Android.Util.Log.Info(Tag, $"step=request_sms timeout elapsed={sw.ElapsedMilliseconds}ms detail={diag}");
        throw new NeteaseUrsFallbackException("触发发送验证码", $"18 秒内未返回发送结果（{diag}）");
    }

    /// <summary>后台提交验证码：填验证码（6 秒）→ 点击登录并等待 URS logincb（18 秒）。</summary>
    public async Task<string> SubmitCodeAsync(string code, CancellationToken ct)
    {
        await LoadAsync(ct).ConfigureAwait(true);
        await FillCodeAsync(code, ct).ConfigureAwait(true);
        return await SubmitAndWaitAsync("提交验证码", ct).ConfigureAwait(true);
    }

    /// <summary>后台邮箱登录：切到邮箱标签填邮箱（6 秒）→ 填密码（6 秒）→ 点击登录等待 logincb（18 秒）。</summary>
    public async Task<string> LoginWithEmailAsync(string email, string password, CancellationToken ct)
    {
        await LoadAsync(ct).ConfigureAwait(true);
        await FillEmailFieldAsync("fill_email_account", email, "填写邮箱账号", "邮箱", ct).ConfigureAwait(true);
        await FillEmailFieldAsync("fill_email_password", password, "填写邮箱密码", "密码", ct).ConfigureAwait(true);
        return await SubmitAndWaitAsync("提交邮箱登录", ct).ConfigureAwait(true);
    }

    private async Task FillEmailFieldAsync(string command, string value, string step, string fieldName, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        ReportStage(command == "fill_email_account" ? "正在填写邮箱账号…" : "正在填写邮箱密码…");
        global::Android.Util.Log.Info(Tag, $"step={command} start");
        var payload = new JsonObject { ["cmd"] = command };
        if (command == "fill_email_account")
            payload["email"] = value;
        else
            payload["password"] = value;

        var sent = await SendCommandAsync(payload).ConfigureAwait(true);
        if (!sent)
            throw new NeteaseUrsFallbackException(step, $"无法向官方登录组件发送{fieldName}（页面可能已变化）");

        var state = await WaitForActionAsync(command, TimeSpan.FromSeconds(6), ct).ConfigureAwait(true);
        if (state == null)
        {
            var diag = await DescribeStateAsync(await ReadStateAsync().ConfigureAwait(true)).ConfigureAwait(true);
            global::Android.Util.Log.Info(Tag, $"step={command} timeout elapsed={sw.ElapsedMilliseconds}ms detail={diag}");
            throw new NeteaseUrsFallbackException(step, $"6 秒内未完成填写（{diag}）");
        }

        var action = state["lastAction"] as JsonObject;
        if (action == null || !Bolt(action["ok"]))
        {
            var error = Str(action?["error"]);
            global::Android.Util.Log.Info(Tag, $"step={command} fail elapsed={sw.ElapsedMilliseconds}ms error={error}");
            throw new NeteaseUrsFallbackException(step, error.Length > 0 ? error : $"官方登录页未接受{fieldName}输入");
        }

        global::Android.Util.Log.Info(Tag, $"step={command} ok elapsed={sw.ElapsedMilliseconds}ms");
    }

    private async Task<string> SubmitAndWaitAsync(string submitStep, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        ReportStage(submitStep.Contains("邮箱", StringComparison.Ordinal) ? "正在登录（邮箱密码）…" : "正在登录（短信验证码）…");
        global::Android.Util.Log.Info(Tag, "step=submit_login start");
        var sent = await SendCommandAsync(new JsonObject { ["cmd"] = "submit_login" }).ConfigureAwait(true);
        if (!sent)
            throw new NeteaseUrsFallbackException(submitStep, "无法向官方登录组件发送提交指令（页面可能已变化）");

        var deadline = DateTime.UtcNow.AddSeconds(18);
        JsonObject? lastState = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var state = await ReadStateAsync().ConfigureAwait(true);
            if (state != null)
            {
                lastState = state;
                var user = Str(state["loginUser"]);
                if (user.Length > 0)
                {
                    global::Android.Util.Log.Info(Tag, $"step=submit_login ok elapsed={sw.ElapsedMilliseconds}ms");
                    return user;
                }

                var iframe = state["iframeState"] as JsonObject;
                if (iframe != null && Bolt(iframe["captcha"]))
                {
                    global::Android.Util.Log.Info(Tag, $"step=submit_login captcha elapsed={sw.ElapsedMilliseconds}ms");
                    throw new NeteaseUrsFallbackException(submitStep, $"{submitStep}时触发网易人机验证");
                }

                var action = state["lastAction"] as JsonObject;
                if (action != null && Str(action["action"]) == "submit_login" && !Bolt(action["ok"]))
                {
                    var error = Str(action["error"]);
                    global::Android.Util.Log.Info(Tag, $"step=submit_login fail elapsed={sw.ElapsedMilliseconds}ms error={error}");
                    throw new NeteaseUrsFallbackException(submitStep, error.Length > 0 ? error : "官方登录组件未接受登录信息");
                }
            }

            await Task.Delay(200, ct).ConfigureAwait(true);
        }

        var diag = await DescribeStateAsync(lastState).ConfigureAwait(true);
        global::Android.Util.Log.Info(Tag, $"step=submit_login timeout elapsed={sw.ElapsedMilliseconds}ms detail={diag}");
        throw new NeteaseUrsFallbackException(submitStep, $"18 秒内未完成登录（{diag}）");
    }

    private async Task FillCodeAsync(string code, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        ReportStage("正在填写验证码…");
        global::Android.Util.Log.Info(Tag, "step=fill_code start");
        var sent = await SendCommandAsync(new JsonObject
        {
            ["cmd"] = "fill_code",
            ["code"] = code,
        }).ConfigureAwait(true);
        if (!sent)
            throw new NeteaseUrsFallbackException("填写验证码", "无法向官方登录组件发送验证码（页面可能已变化）");

        var state = await WaitForActionAsync("fill_code", TimeSpan.FromSeconds(6), ct).ConfigureAwait(true);
        if (state == null)
        {
            var diag = await DescribeStateAsync(await ReadStateAsync().ConfigureAwait(true)).ConfigureAwait(true);
            global::Android.Util.Log.Info(Tag, $"step=fill_code timeout elapsed={sw.ElapsedMilliseconds}ms detail={diag}");
            throw new NeteaseUrsFallbackException("填写验证码", $"6 秒内未完成填写（{diag}）");
        }

        var action = state["lastAction"] as JsonObject;
        if (action == null || !Bolt(action["ok"]))
        {
            var error = Str(action?["error"]);
            global::Android.Util.Log.Info(Tag, $"step=fill_code fail elapsed={sw.ElapsedMilliseconds}ms error={error}");
            throw new NeteaseUrsFallbackException("填写验证码", error.Length > 0 ? error : "官方登录页未接受验证码输入");
        }

        global::Android.Util.Log.Info(Tag, $"step=fill_code ok elapsed={sw.ElapsedMilliseconds}ms");
    }

    /// <summary>在已登录的 URS 页面执行既有签名交换脚本，取回 /v1/web/base/login 响应和 Cookie。</summary>
    public async Task<NeteaseSignedLogin?> ExchangeAsync(CancellationToken ct)
    {
        if (_web == null || _disposed)
            throw new InvalidOperationException("登录组件已关闭");
        var sw = Stopwatch.StartNew();
        ReportStage("正在换取网易大神登录会话…");
        global::Android.Util.Log.Info(Tag, "step=exchange start");
        var started = await NeteaseAndroidExchange.EvalStringAsync(
            _web, "(window.__chExchange ? (window.__chExchange(), 'ok') : 'missing')", 3000).ConfigureAwait(true);
        if (started != "ok")
            throw new InvalidOperationException("网易安全组件脚本尚未就绪");

        var deadline = DateTime.UtcNow.AddSeconds(22);
        JsonObject? result = null;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var raw = await NeteaseAndroidExchange.EvalStringAsync(
                _web, "JSON.stringify(window.__chExchangeResult || {})", 1500).ConfigureAwait(true);
            try
            {
                result = string.IsNullOrWhiteSpace(raw) ? null : JsonNode.Parse(raw) as JsonObject;
            }
            catch
            {
                result = null;
            }

            if (result != null && Bolt(result["done"]))
                break;
            await Task.Delay(250, ct).ConfigureAwait(true);
        }

        if (result == null || !Bolt(result["done"]))
        {
            global::Android.Util.Log.Info(Tag, $"step=exchange timeout elapsed={sw.ElapsedMilliseconds}ms");
            throw new InvalidOperationException("换取网易大神会话超时（22 秒）");
        }

        var error = Str(result["error"]);
        if (error.Length > 0)
        {
            global::Android.Util.Log.Info(Tag, $"step=exchange fail elapsed={sw.ElapsedMilliseconds}ms error={error}");
            throw new InvalidOperationException("换取网易大神会话失败：" + error);
        }

        var text = Str(result["text"]);
        var jar = CollectCookies();
        var cst = NeteaseAndroidExchange.DecodeJsString(await NeteaseAndroidExchange.EvalStringAsync(
            _web, "(window.__chCookie ? (window.__chCookie('cst') || '') : '')", 1500).ConfigureAwait(true));
        if (cst.Length > 0)
            jar["cst"] = cst;
        global::Android.Util.Log.Info(Tag, $"step=exchange ok elapsed={sw.ElapsedMilliseconds}ms cookies={jar.Count}");
        return new NeteaseSignedLogin(text, jar);
    }

    public async Task<string> ReadLoginUserAsync(CancellationToken ct)
    {
        if (_web == null || _disposed)
            return string.Empty;
        ct.ThrowIfCancellationRequested();
        var raw = await NeteaseAndroidExchange.EvalStringAsync(
            _web,
            "(window.__chUrs && window.__chUrs.loginUser) ? String(window.__chUrs.loginUser) : ''",
            1500).ConfigureAwait(true);
        return raw.Trim();
    }

    public Dictionary<string, string> CollectCookies()
    {
        var jar = NeteaseAndroidExchange.CollectCookies();
        try
        {
            var manager = CookieManager.Instance;
            if (manager != null)
            {
                var raw = manager.GetCookie("https://dl.reg.163.com/");
                if (!string.IsNullOrEmpty(raw))
                {
                    foreach (var part in raw.Split(';'))
                    {
                        var pair = part.Trim();
                        var idx = pair.IndexOf('=');
                        if (idx > 0)
                            jar[pair[..idx].Trim()] = pair[(idx + 1)..].Trim();
                    }
                }
            }
        }
        catch
        {
            // 读取单个域失败时忽略
        }

        return jar;
    }

    /// <summary>把后台 WebView 移动到界面容器中，切为可见官方登录页（保留当前页面状态）。</summary>
    public void ShowIn(ViewGroup host, int heightPx)
    {
        if (_web == null || _disposed)
            return;
        try
        {
            if (_web.Parent is ViewGroup parent)
                parent.RemoveView(_web);
            _web.TranslationX = 0f;
            _web.Alpha = 1f;
            _web.Clickable = true;
            _web.Focusable = true;
            _web.Visibility = ViewStates.Visible;
            host.RemoveAllViews();
            host.AddView(_web, new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, heightPx));
            _web.RequestLayout();
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Info(Tag, "show fallback webview fail: " + ex.Message);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _ready = false;
        _loadTask = null;
        var web = _web;
        _web = null;
        if (web == null)
            return;
        try
        {
            web.StopLoading();
            if (web.Parent is ViewGroup parent)
                parent.RemoveView(web);
            web.Destroy();
        }
        catch
        {
            // 清理失败忽略
        }
    }

    private void CreateWebView()
    {
        if (_web != null)
            return;
        try
        {
            NeteaseAndroidExchange.PrepareFreshCookies(null);
        }
        catch
        {
            // 清空旧会话失败不阻断新登录
        }

        var web = new WebView(_activity);
        var settings = web.Settings;
        settings.JavaScriptEnabled = true;
        settings.DomStorageEnabled = true;
        settings.JavaScriptCanOpenWindowsAutomatically = true;
        settings.AllowFileAccess = false;
        settings.SetSupportMultipleWindows(false);
        settings.UseWideViewPort = true;
        settings.LoadWithOverviewMode = true;
        web.SetWebViewClient(new DriverWebClient(this));
        web.SetWebChromeClient(new WebChromeClient());
        web.SetBackgroundColor(Color.White);
        web.Alpha = 0f;
        web.Clickable = false;
        web.Focusable = false;
        web.FocusableInTouchMode = false;
        web.TranslationX = -20000f;
        try
        {
            var manager = CookieManager.Instance;
            if (manager != null)
            {
                manager.SetAcceptCookie(true);
                manager.SetAcceptThirdPartyCookies(web, true);
            }
        }
        catch
        {
            // 个别 ROM 不支持第三方 Cookie 开关时忽略
        }

        _web = web;
        try
        {
            var metrics = _activity.Resources?.DisplayMetrics;
            var width = metrics?.WidthPixels ?? 360;
            var height = metrics != null ? Math.Max(480, (int)(metrics.HeightPixels * 0.56f)) : 640;
            _activity.AddContentView(web, new ViewGroup.LayoutParams(width, height));
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Info(Tag, "attach hidden webview fail: " + ex.Message);
        }

        web.LoadUrl(HelperUrl);
    }

    private async Task<bool> SendCommandAsync(JsonObject command)
    {
        if (_web == null)
            return false;
        var js = "JSON.stringify(!!(window.__chUrsSend && window.__chUrsSend(" + command.ToJsonString() + ")))";
        var raw = await NeteaseAndroidExchange.EvalStringAsync(_web, js, 1500).ConfigureAwait(true);
        return raw == "true";
    }

    private async Task<JsonObject?> WaitForActionAsync(string actionName, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow.Add(timeout);
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            var state = await ReadStateAsync().ConfigureAwait(true);
            var action = state?["lastAction"] as JsonObject;
            if (action != null && Str(action["action"]) == actionName)
                return state;
            await Task.Delay(150, ct).ConfigureAwait(true);
        }

        return null;
    }

    private async Task<JsonObject?> ReadStateAsync()
    {
        if (_web == null)
            return null;
        var raw = await NeteaseAndroidExchange.EvalStringAsync(_web, "JSON.stringify(window.__chUrs || {})", 1500).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        try
        {
            return JsonNode.Parse(raw) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    private async Task<string> DescribeStateAsync(JsonObject? state)
    {
        if (state == null)
            return "未读取到登录组件状态";

        var parts = new List<string>();
        var iframe = state["iframeState"] as JsonObject;
        if (iframe != null)
        {
            var err = Str(iframe["errorText"]);
            if (err.Length > 0)
                parts.Add("页面提示：" + err);
            if (Bolt(iframe["captcha"]))
                parts.Add("检测到人机验证");
            if (iframe != null)
            {
                if (!Bolt(iframe["hasAccountInput"]))
                    parts.Add("未找到账号输入框");
                else if (!Bolt(iframe["hasCodeInput"]))
                    parts.Add("未找到验证码输入框");
                if (!Bolt(iframe["hasSubmitBtn"]) && Bolt(iframe["ready"]))
                    parts.Add("未找到登录按钮");
            }
        }
        else if (Bolt(state["ursReady"]) && !Bolt(state["iframeReady"]))
        {
            parts.Add("官方登录 iframe 未加载完成");
        }

        var action = state["lastAction"] as JsonObject;
        if (action != null && Str(action["error"]).Length > 0)
            parts.Add("动作错误：" + Str(action["error"]));

        var iframeSrc = Str(state["iframeSrc"]);
        if (parts.Count == 0 && !string.IsNullOrEmpty(iframeSrc))
            parts.Add("iframe=" + (iframeSrc.Length > 70 ? iframeSrc[..70] + "…" : iframeSrc));
        if (parts.Count == 0)
            parts.Add("登录组件或页面无响应");

        var text = string.Join("；", parts);
        return text.Length > 140 ? text[..140] + "…" : text;
    }

    private string? FetchIframeHtml(string url)
    {
        lock (_frameHtmlCache)
        {
            if (_frameHtmlCache.TryGetValue(url, out var cached))
                return cached;
        }

        try
        {
            var headers = new Dictionary<string, string>
            {
                ["Accept"] = "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
                ["Accept-Language"] = "zh-CN,zh;q=0.9",
                ["User-Agent"] = "Mozilla/5.0 (Linux; Android 12; Pixel 6) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Mobile Safari/537.36",
                ["Referer"] = "https://ds.163.com/",
            };
            using var fetchCts = new CancellationTokenSource(TimeSpan.FromSeconds(7));
            var sw = Stopwatch.StartNew();
            var response = HttpUtil.GetAsync(url, headers, fetchCts.Token).GetAwaiter().GetResult();
            global::Android.Util.Log.Info(Tag, $"iframe html fetched elapsed={sw.ElapsedMilliseconds}ms status={response.StatusCode}");
            if (!response.HttpOk || string.IsNullOrWhiteSpace(response.Body))
                return null;
            var html = response.Body;
            var idx = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            html = idx >= 0 ? html.Insert(idx, IframeDriverScript) : html + IframeDriverScript;
            lock (_frameHtmlCache)
                _frameHtmlCache[url] = html;
            global::Android.Util.Log.Info(Tag, $"iframe html injected len={html.Length}");
            return html;
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Info(Tag, "iframe html fetch fail: " + ex.Message);
            return null;
        }
    }

    private static bool IsUrsFrameUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            var host = uri.Host;
            var path = uri.AbsolutePath;
            var hostOk = host.EndsWith("163.com", StringComparison.OrdinalIgnoreCase)
                         || host.EndsWith("netstatic.net", StringComparison.OrdinalIgnoreCase)
                         || host.EndsWith("127.net", StringComparison.OrdinalIgnoreCase);
            return hostOk && path.Contains("/webzj/", StringComparison.OrdinalIgnoreCase)
                            && path.EndsWith(".html", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static WebResourceResponse BuildHtmlResponse(string html)
        => new("text/html", "utf-8", new MemoryStream(Encoding.UTF8.GetBytes(html)));

    private sealed class DriverWebClient : WebViewClient
    {
        private readonly NeteaseUrsDriver _owner;

        public DriverWebClient(NeteaseUrsDriver owner) => _owner = owner;

        public override WebResourceResponse? ShouldInterceptRequest(WebView? view, IWebResourceRequest? request)
        {
            var url = request?.Url?.ToString() ?? string.Empty;
            if (url.StartsWith(HelperUrl, StringComparison.OrdinalIgnoreCase))
                return BuildHtmlResponse(DriverHtml);
            if (IsUrsFrameUrl(url))
            {
                var html = _owner.FetchIframeHtml(url);
                if (!string.IsNullOrEmpty(html))
                    return BuildHtmlResponse(html);
            }

            return base.ShouldInterceptRequest(view, request);
        }
    }

    private static string Str(JsonNode? node)
    {
        if (node == null)
            return string.Empty;
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text ?? string.Empty;
        return node.ToString();
    }

    private static bool Bolt(JsonNode? node)
        => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
}
