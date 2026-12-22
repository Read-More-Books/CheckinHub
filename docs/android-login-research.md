# Android 端四平台登录方式可行性与优先级调研

> 结论先行：手机 App 上最合理的主路径是**同机完成的手机号 / 官方 H5 网页登录**，其次是**剪贴板粘贴凭据**，扫码只作为最后备用。  
> 本调研基于 2026-12 Android 系统 WebView + 本机 MuMu Android 15 模拟器实测、Core 适配器源码核对与官方文档/隐私清单检索。

## 1. 方式总览与结论矩阵

| 方式 | 米游社 | 库街区 | 森空岛 | 网易大神 | 依赖 | 结论 |
| --- | --- | --- | --- | --- | --- | --- |
| 唤起官方 App 授权并回跳（deep link / App Links） | 不可行 | 不可行 | 不可行 | 不可行 | 需官方提供第三方 OAuth/授权回调与 appId，且需安装官方 App | 不采用 |
| 手机号 + 短信验证码 | **可行（原生 API，已实现，无内置网页）** | 可行（原生 API + 官方极验滑块，已实现） | 可行（原生 API + 本地生成 dId，已实现，无 WebView） | 原生输入框直连官方接口（已实现，官方仅对白名单开放，失败时给出明确原因与重试） | 真实手机号；库街区需滑块；米游社按风控弹官方滑块 | **主路径** |
| 本机号码一键登录 | 不可行 | 不可行 | 不可行 | 不可行 | 运营商 SDK appId/appKey/AppSecret、企业签名、包名+签名绑定、服务器白名单、SIM 卡与蜂窝数据 | 不采用 |
| 应用内 WebView 的 H5 登录 | 不再使用（已替换为原生手机号登录） | 可行（极验 H5 已在 WebView 实测，仅作滑块验证） | 可行（仅作滑块验证；设备指纹已改为本地生成） | 不再使用内置网页登录 | 系统 WebView；真实账号 | 仅作官方滑块验证 |
| 从剪贴板粘贴 Token / Cookie 导入 | 可行（已实现） | 可行（已实现） | 可行（已实现） | 可行（已实现） | 用户能从浏览器/其他设备复制凭据 | **次选 / 兜底** |
| 扫码登录 | 可行但需另一台设备 | 不支持 | 可行但需另一台设备 | 可行但需另一台设备 | 另一台手机 | **末位备用** |

## 2. 实测证据（本机 Android 15 模拟器）

### 2.1 米游社：原生手机号 + 短信验证码（已实现，替换 H5 网页登录）

- GitHub 开源实现核查：
  - [BTMuli/TeyvatGuide](https://github.com/BTMuli/TeyvatGuide)：`src/request/passportReq.ts` 的 `createLoginCaptcha`（L105-129）与 `loginByMobileCaptcha`（L268-296）、`exchangeWebToken`（L179-222）；`src/hooks/useLoginFlow.ts` 的 `tryGetCaptcha` / `tryLoginByCaptcha`（L253-335）与 `tryCaptchaLogin`（L341-391）；`src/components/func/geetest.vue`（L61-125）处理 X-Rpc-Aigis 的 v3/v4 极验。流程为：RSA(PKCS#1 v1.5) 加密 `area_code` 与 `mobile` → POST `/account/ma-cn-verifier/verifier/createLoginCaptcha` → 若响应头含 `x-rpc-aigis` 则完成极验并带 `x-rpc-aigis: ${session_id};${base64(JSON.stringify(gtRes))}` 重试 → 拿到 `action_type` → POST `/account/ma-cn-passport/app/loginByMobileCaptcha` 得到 `data.token.token`（stoken）与 `user_info.aid/mid` → POST `/account/ma-cn-session/app/exchange`（DS + `dst_token_type=4`）换取 `cookie_token_v2`。
  - [DSVVA/MHY_Scanner](https://github.com/DSVVA/MHY_Scanner)：`src/Core/ApiDefs.hpp`（L49-62：`GeetestData` 与 `createLoginCaptcha` / `loginByMobileCaptcha` 端点）、`src/Core/MhyApi.hpp`（L44-70 RSA 公钥与登录请求头；L156-197 `CreateLoginCaptcha`；L199-238 `LoginByMobileCaptcha`）、`src/UI/WindowLogin.cpp`（L310-395 完整手机号验证码登录流程）。
- 本项目实现：`MiHoYoAdapter` 已实现 `IPhoneLoginAdapter`，按上述链路原生调用；收到 `X-Rpc-Aigis` 时通过 `CaptchaSolver` 回调由 Android 界面弹出官方极验 WebView（仅滑块验证，不是登录网页），验证结果作为 aigis 重试；拿到 stoken 后复用 Core 的 V2 换票与角色拉取逻辑保存账号。已移除原 `ShowMiHoYoWebLoginDialog` 内置账号中心网页。
- 实测：模拟器触发发码接口返回 `retcode=-3101` 且响应头带 `X-Rpc-Aigis`（`{"success":1,"gt":"...","use_v4":true,"risk_type":"icon"}`），应用弹出极验 v4 图标验证并正常渲染；设备信息、RSA 加密、DS 与请求头已与开源实现对齐。

### 2.2 库街区：手机号 + 短信验证码（原生接口 + 官方极验滑块，已实现）

- GitHub 开源实现核查：
  - [lango578/astrbot_plugin_kuro_checkin](https://github.com/lango578/astrbot_plugin_kuro_checkin)：`main.py` L109-127 构造 H5 登录头；L599-704 解决 GeeTest v4 滑块后 POST `https://api.kurobbs.com/user/getSmsCodeForH5`（`mobile` + `geeTestData`）和 `/user/sdkLoginForH5`（`mobile` + `code`），请求头 `source: h5`、`devCode`、`distinct_id`。
  - [DSVVA/KuRo_Scanner](https://github.com/DSVVA/KuRo_Scanner)：`src/Core/KuRoApi.cpp` L12-55 使用原生 `/user/getSmsCode` + `/user/sdkLogin` 与 `geeTestData`，说明库街区短信登录必须携带极验结果。
- 本项目实现：Core `KuroAdapter` 实现 `IPhoneLoginAdapter`，走 `/user/getSmsCodeForH5` + `/user/sdkLoginForH5`；Android 端 `ShowPhoneLoginDialog` 内嵌官方极验 v4 WebView（仅滑块，不是登录网页），通过 `JavascriptInterface` 接收验证结果 JSON；实测 WebView 正常渲染「库街区安全验证」，按钮状态由「正在加载验证组件…」更新为「点击完成滑块验证」，`ready` 回调正常触发。

### 2.3 森空岛：原生验证码登录 + 本地生成 dId（已实现，无 WebView）

- GitHub 开源实现核查：[Yum0Rin/arknights-mcp](https://github.com/Yum0Rin/arknights-mcp) 的 `scripts/skland/skland_client.py`：
  - `get_did()`（L96-112）：`uuid.uuid4().hex` 本地生成一次并持久化，注释明确「服务端不校验其真伪，只要前后一致」。
  - `send_phone_code()`（L159-161）POST `/general/v1/send_phone_code {"phone": phone, "type": 2}`；`token_by_phone_code()`（L164-167）POST `/user/auth/v2/token_by_phone_code {"phone": phone, "code": code}`；也提供 `token_by_phone_password()`（L153-156）。
  - 另有 [ProbiusOfficial/Skland_API](https://github.com/ProbiusOfficial/Skland_API) 与 [nemowang2003/skland-api](https://github.com/nemowang2003/skland-api) 的接口文档/实现。
- 本项目实现：`SklandAdapter.SendPhoneCodeAsync` / `LoginByPhoneAsync` 已按上述原生接口实现；`AndroidSklandDeviceIdProvider` 已改为本地生成 32 位随机 hex 并持久化（6 天轮换），彻底移除隐藏 WebView。实测服务端接受本地生成的 dId 并返回 `status=0`；发码与登录接口各加 15s 超时，失败/超时给出明确提示并恢复按钮可重试。

### 2.4 网易大神：原生输入框直连官方接口 + 开源项目核查证据

- GitHub 开源实现核查（未找到可用手机号/验证码直连接口）：
  - [Asora1/YYS-Dashen-daily](https://github.com/Asora1/YYS-Dashen-daily)：`yys_daily.py`（`SESSION_LOGIN='/v1/web/base/login'` L35、`read_cookie` L81-91、`Config` L96-139、SHA1 校验 L244-260）只接受用户从已登录浏览器复制的 `cookie / uid / xsrf_token / device_id`；`README.md` L3-5 明确「需要自己在本机填写有效登录凭证」「交互式账号登录不包含在此版本中」。
  - [Free-swallow1/dsh-onmyoji-guide](https://github.com/Free-swallow1/dsh-onmyoji-guide)：`yys_ds.py` L485-595 提供扫码登录（`q.reg.163.com/qrcode/getqrcodeid / getGeneralUrlQrcode / qrcodeauthstatus`，product=`godlike_web`）与 Cookie 输入，无短信登录。
  - [UmocxZzZ/astrbot_plugin_owstats777](https://github.com/UmocxZzZ/astrbot_plugin_owstats777)：`main.py` L30-35 使用同一套 `q.reg.163.com/qrcode` 扫码登录后调 `inf.ds.163.com`，未实现短信接口。
  - [zhangyao3188/wy-flj](https://github.com/zhangyao3188/wy-flj)：`login/src/loginService.js` L25-57 尝试直连 `getSmsCode.do`（product=`godlike_app`）与 `dl.reg.163.com/dl/zj/sms/mt`，注释写明「直连可能被 IP 限制」「若 sendCode 失败，可改用 cookie 导入」；实测 `product=godlike_app` 返回 `{"result":"410","msg":"ip not allowed"}`。
  - [MaGc9311/-](https://github.com/MaGc9311/-)：`大神签到20220711.js` 是基于 Auto.js 的官方 App 界面点击自动化，不提供登录接口。
- 本项目实测官方接口：`product=godlike_web` → `401 product not allowed`；`product=urs` / `godlike_app` → `410 ip not allowed`；邮箱参数 → `401 params invalid`。抓包 URS 组件的 `/ini`、短信请求使用加密 `encParams` 并依赖 `webzjac.reg.163.com/v3/b` 风控令牌。
- 因此网易大神保留**原生输入框 + 直连官方接口**的实现（失败 1 秒内明确提示并恢复可重试），同时保留开源项目普遍采用的扫码登录与 Cookie 手动导入路径；不恢复内置 URS 网页登录。签名交换（`inf.ds.163.com/v1/web/base/login`）仍使用系统 WebView 中的官方 sig 组件，已加 8 秒初始化超时、10 秒 fetch 超时、`__chBusy` finally 释放与 25 秒总超时。

### 2.5 Deep link / App Links 唤起官方 App 授权回跳

- 实测/源码核对：四个平台在 Core 中的登录链路分别为 —— 米游社：App 扫码接口 + stoken 换票；库街区：H5 极验 + 短信用手机号登录；森空岛：手机号接口 + 设备指纹 / 扫码接口；网易大神：URS H5（或旧桌面 WebView2）。
- 四平台均未公开面向第三方 App 的 OAuth 授权端点、`redirect_uri` 白名单或 App Links 回调协议；官方隐私/SDK 清单中仅列出其自有登录、分享、推送、统计 SDK，没有给第三方接入的登录 SDK。
- 即使通过自定义 scheme 唤起官方 App 的某个页面，也无法让官方 App 把有效 `code/token` 回传给本应用；需要官方商务/开放平台合作并分配 appId。**因此不作为可实现方案**。

### 2.6 本机号码一键登录

- 中国移动一键登录接入要求：开发者账号、`appid/appkey/APPSecret`、勾选能力、配置服务器出口 IP、配置 RSA 公钥；中国电信天翼账号要求：APPID、包名、签名证书 MD5，一号一应用；第三方聚合 SDK（极验/创蓝等）同样需要商业 appId 且依赖 SIM 卡与蜂窝数据网络。
- 本应用是个人 debug 签名 APK，无运营商/聚合 SDK 凭证与企业签名；模拟器无 SIM 卡与蜂窝网络。**无法实现可验证的一键登录**，故不放入界面。

## 3. 各方式实现代价与推荐优先级

| 优先级 | 方式 | 实现代价 | 说明 |
| --- | --- | --- | --- |
| P0 | 手机号 + 短信验证码 | 低–中 | 同机完成；米游社（原生 + 极验）、库街区（原生 + 极验）、森空岛（原生 + 本地 dId）、网易大神（原生输入框直连官方接口，接口受限时明确提示并可用扫码/导入） |
| P1 | 剪贴板粘贴 Token / Cookie | 低 | 全平台可用；手动导入弹窗新增「从剪贴板粘贴」按钮 |
| P2 | 扫码登录 | 低（已有） | 只在没有同机方案或 H5 被风控时使用；界面放最末位并标注「备用」「需另一台设备拍屏」 |
| — | Deep link / App Links 授权回跳 | 不可控 | 需官方开放平台 OAuth 与 appId；当前无公开接入 |
| — | 本机号码一键登录 | 不可控 | 需运营商/聚合 SDK 凭证、企业签名、SIM 与蜂窝网络 |
| — | 桌面 WebView2 + WASM 原方案 | 已替换 | Android 无需 WebView2；改用系统 WebView 提供同源页面 |

## 4. 最终登录入口顺序（Android）

1. **米游社**：手机号登录（原生接口 + 风控时官方极验滑块）→ 导入 Token（支持剪贴板粘贴）→ 扫码登录（备用）
2. **库街区**：手机号登录（极验滑块 + 短信）→ 手动导入凭据（支持剪贴板粘贴）
3. **森空岛**：手机号登录（短信）→ 手动导入凭据（支持剪贴板粘贴）→ 扫码登录（备用）
4. **网易大神**：手机号 / 邮箱登录（原生输入框直连官方接口）→ 手动导入凭据（支持剪贴板粘贴）→ 扫码登录（备用）

所有弹窗与社区空状态按钮均按此顺序渲染；扫码文案统一为「备用 · 需用另一台设备扫描本机屏幕」。

## 5. 参考

- BTMuli/TeyvatGuide（米游社原生验证码登录 + 极验 + V2 换票）：https://github.com/BTMuli/TeyvatGuide
- DSVVA/MHY_Scanner（米游社原生验证码登录）：https://github.com/DSVVA/MHY_Scanner
- Asora1/YYS-Dashen-daily（网易大神 Cookie 导入 / 会话恢复）：https://github.com/Asora1/YYS-Dashen-daily
- Free-swallow1/dsh-onmyoji-guide（网易大神扫码登录）：https://github.com/Free-swallow1/dsh-onmyoji-guide
- UmocxZzZ/astrbot_plugin_owstats777（网易大神扫码登录）：https://github.com/UmocxZzZ/astrbot_plugin_owstats777
- zhangyao3188/wy-flj（网易大神 URS 直连尝试与受限说明）：https://github.com/zhangyao3188/wy-flj
- MaGc9311/-（网易大神 App 自动化签到）：https://github.com/MaGc9311/-
- lango578/astrbot_plugin_kuro_checkin（库街区原生 + 极验）：https://github.com/lango578/astrbot_plugin_kuro_checkin
- DSVVA/KuRo_Scanner（库街区原生接口）：https://github.com/DSVVA/KuRo_Scanner
- Yum0Rin/arknights-mcp（森空岛原生验证码 / dId）：https://github.com/Yum0Rin/arknights-mcp
- ProbiusOfficial/Skland_API（森空岛接口文档）：https://github.com/ProbiusOfficial/Skland_API
- 中国电信天翼账号认证接口合规说明（APPID + 包名 + 签名证书 MD5）：https://id.189.cn/html/agreement_710.html
- 中国移动一键登录 Android 接入文档（appid/appkey/APPSecret、公网 IP、RSA）：https://dev.10086.cn/resource/quick_login_android_5.6.5_%E6%8E%A5%E5%85%A5%E6%96%87%E6%A1%A3.pdf
- 极验 OneLogin Android 文档：http://docs.geetest.com/onelogin/deploy/android
- 米哈游账号中心：https://user.mihoyo.com/
- 库街区第三方 SDK 清单（无对外开放登录 SDK）：https://www.kurobbs.com/p/privacy_SDK.html
