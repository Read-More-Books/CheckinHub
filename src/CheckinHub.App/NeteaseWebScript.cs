namespace CheckinHub.App;

/// <summary>
/// 网易大神网页登录共用的页面脚本。
/// ds.163.com 前端在 POST /v1/web/base/login 时会：
///   1. 加载 https://g.166.net/opd/latest/sig/bootstrap.js（WASM 签名组件），用 sig.get_version() 作为 csv 参数；
///   2. 用 sig.gen_sign(JSON.stringify(body)) 生成 { sign, timestamp }，分别放进 GL-CheckSum / GL-Nonce；
///   3. 附带 GL-ClientType: 61、GL-DeviceId、GL-Uid、GL-X-XSRF-TOKEN 请求头。
/// 缺了这些的裸 POST 会被服务端当成未登录（code 836）。这里照真实前端补齐。
/// </summary>
internal static class NeteaseWebScript
{
    public const string SigTag = "<script src=\"https://g.166.net/opd/latest/sig/bootstrap.js\"></script>";

    public const string Exchange = """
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
            try {
                if (!window.sig || typeof window.sig.default !== "function") throw new Error("网易安全组件 sig 未加载完成");
                if (!window.__chSig) window.__chSig = await window.sig.default();
                var signer = window.__chSig;
                var csv = signer.get_version();
                var body = "null";
                var signed = JSON.parse(signer.gen_sign(body));
                var uid = window.__chCookie("GOD_UUID");
                var xsrf = window.__chCookie("GL-XSRF-TOKEN");
                var resp = await fetch("https://inf.ds.163.com/v1/web/base/login?csv=" + encodeURIComponent(csv), {
                    method: "POST",
                    credentials: "include",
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
            }
            result.done = true;
            window.__chBusy = false;
            return true;
        };
        """;

    /// <summary>
    /// 扫码确认后在 ds.163.com 页面里用官方同款 JSONP 请求 qrcodeSetCookie：
    /// 让浏览器按 Set-Cookie 原生写入 .163.com 的登录 Cookie，再由 __chExchange 签名换 cst。
    /// 返回值形如 callback({"retCode":"200","retDesc":"OK"})；非 200 时 error 给出 retCode 与说明。
    /// </summary>
    public const string QrCookie = """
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
}
