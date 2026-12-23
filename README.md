# CheckinHub

米游社 / 库街区 / 森空岛 / 网易大神 多账号日常签到工具（Windows，.NET 8 WinForms）。

## 功能

- **两步签到**：先做社区签到（米游社、库街区叫“社区签到”，森空岛叫“检票”），再做游戏签到奖励；两步分别显示成功/失败/已签到及获得的奖励。
- **按游戏/角色选择**：可在账号列表直接勾选或取消每个游戏，也可使用“选择游戏”弹窗；只玩原神等单个游戏的用户可只勾选对应角色。
- **多账号管理**：米游社支持 App 扫码登录，库街区支持手机号验证码登录（网页端 H5 接口 + 内置官方滑块验证），森空岛支持扫码或手机号验证码登录，网易大神支持手机号/邮箱登录（官方 URS 组件）或网易大神 App 扫码登录；同社区同身份重复添加会自动合并。
- **本地安全存储**：账号凭据用 Windows DPAPI 加密后保存在程序目录的 `data/accounts.json`，不会上传。

## 支持的社区与游戏

- 米游社：原神、崩坏：星穹铁道、绝区零、崩坏3、未定事件簿、崩坏学园2、星布谷地
- 库街区：战双帕弥什、鸣潮
- 森空岛：明日方舟、明日方舟：终末地
- 网易大神：已接入登录与账号管理；每日签到包含 **阴阳师福利签到**（自动读取绑定的阴阳师角色，一键领取网页端可领的已完成礼包，如每日启动游戏礼包）和大神 VIP 通宝签到。其余游戏暂未接入

## 登录方式

不再需要手动抓包填 Cookie，各社区直接提供手机号或扫码登录：

| 社区 | 登录方式 |
| --- | --- |
| 米游社 | 米游社 App 扫码（推荐）；「导入 Token」仅保留给已有 Cookie 的高级用户 |
| 库街区 | 手机号 + 短信验证码（网页端 H5 接口，内置官方滑块验证；与手机 App 登录互不影响） |
| 森空岛 | 手机号 + 短信验证码，或森空岛 App 扫码 |
| 网易大神 | 网易大神 App 扫码（调用网易网页版扫码登录接口），或手机号登录（内嵌网易官方 URS 登录组件） |

- **手机号验证码登录**：输入手机号获取短信验证码，输入验证码即可完成登录并自动拉取账号下的游戏角色（网易大神网页端没有角色接口，仅保存登录态）。
- **库街区滑块验证**：点击「发送验证码」后会在登录窗口内打开库街区官方的滑块验证页，按提示拖动滑块；验证通过后自动发送短信。登录走库街区网页端 H5 接口（`/user/getSmsCodeForH5` + `/user/sdkLoginForH5`），拿到的是网页端 token，不会把手机 App 挤下线；此前用旧版 App 接口登录的库街区账号，更新后请删除该账号并重新用手机号登录一次（同身份账号会自动合并为新的网页端会话）。
- **森空岛扫码**：在森空岛 App「我的 → 扫一扫」中扫描程序里的二维码并确认；二维码会定时刷新。
- **设备指纹**：库街区与森空岛首次登录时会用系统自带的 WebView2（Edge 内核）生成一次设备指纹并缓存在 `data/` 下，之后直接复用。
- **网易大神扫码**：在网易大神 App 中扫描程序里的二维码并确认，程序自动完成扫码会话；随后由一个隐藏的 WebView2 加载网易官方 WASM 签名组件（`sig`），先以官方同款 JSONP 方式请求 `qrcodeSetCookie` 让浏览器原生保存 `.163.com` 登录 Cookie，再按真实网页端的 `GL-ClientType` / `GL-DeviceId` / `GL-Nonce` / `GL-CheckSum` 规则签名并请求 `inf.ds.163.com` 登录接口，换取 `cst` 与完整会话 Cookie 后保存登录态。二维码过期会自动刷新。
- **网易大神手机号 / 邮箱登录**：选择「手机号登录（官方登录组件）」，在弹出的网易官方登录组件中输入手机号获取短信验证码登录，也可以切换为邮箱账号登录；登录成功后同样经 WebView2 里的官方签名组件交换 `uid` + `cst`，并连同会话 Cookie 一起保存到本机。
- **网易大神每日签到**：
  - **阴阳师福利签到**：网易大神网页端没有游戏角色查询接口，但网页福利页可以读取已绑定的阴阳师角色（`appKey=g37`）。签到会拉取该角色的礼包列表（`/v1/web/welfare/reward-bag/app-reward-bag-list`），对「今日已完成且未领取」的礼包逐个调用 `/v1/web/welfare/reward/applyReward` 领取（如每日启动游戏礼包）；周常、累计启动等返回 `843` 的礼包表示需在阴阳师游戏内查看进度并领取，结果里会如实提示、不算失败。需先在网易大神中绑定阴阳师角色。
  - **大神 VIP 通宝签到**：`commonAppConfig` 取配置 → `vip-currency/info` → `get-user-sign-in-info` → 未签则 `vip-currency/grant`。
  - **会话自动刷新**：网页会话过期（接口 `code 873`「你离开太久了，请重新登录或刷新页面」）时，会自动按网页端流程调用 `/v1/web/base/login` 轮换 `JSESSIONID`、写回新 Cookie，再重试本次请求，无需重新扫码/登录。
  - 所有结果（已签、已领、成功领取的奖励名、需游戏内领取、接口报错原文）都会逐项显示，不伪造成功。
- **统一验证**：四个平台都登录成功后，在主界面点「立即签到」即可一次跑完所有已勾选账号的社区签到与游戏签到，结果逐条显示在日志里。

## 构建

### Windows 桌面版

需要 .NET 8 SDK（运行程序需要 .NET 8 或更高版本的 Windows Desktop Runtime；项目已开启主版本前滚，只装了 .NET 9/10 运行时的机器也能直接运行）：

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

产物输出到 `dist/`：`CheckinHub-1.0.0.exe`、`WebView2Loader.dll`、`runtimes/`。发布脚本会保留 `dist/data/` 下的本地账号数据。

### Android 版

Android 工程在 `src/CheckinHub.Android`，目标框架 `net10.0-android`。新开发机从克隆到产出 APK 的完整步骤如下。

**1. 安装依赖**

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（x64）。仓库根目录的 `global.json` 锁定 SDK `10.0.405`，允许前滚到同主版本更高 feature band；安装 10.0.405 或更高的 10.0.x 均可。
- JDK 17（推荐 Microsoft Build of OpenJDK 17）。`net10.0-android` 需要 JDK 17，脚本会检查并提示；若 `PATH` 中的 java 不是 17，请把 `JAVA_HOME` 指向 JDK 17 目录。
- Android SDK：包含 `platforms/android-36` 与 `build-tools/36.0.0`（可用 Android Studio SDK Manager 或 Command-line Tools 的 `sdkmanager` 安装：`sdkmanager "platforms;android-36" "build-tools;36.0.0" "platform-tools"`）。不需要安装完整的 Android Studio。
- Git。

**2. 克隆仓库并运行初始化脚本**

```powershell
git clone https://github.com/Read-More-Books/CheckinHub.git
cd CheckinHub
powershell -ExecutionPolicy Bypass -File build\setup.ps1
```

如果 SDK 或 JDK 装在非默认位置，可显式指定：

```powershell
powershell -ExecutionPolicy Bypass -File build\setup.ps1 -AndroidSdkDirectory "D:\Android\Sdk" -JdkDirectory "C:\Program Files\Microsoft\jdk-17.0.21.102-hotspot"
```

脚本可重复执行：检查 `.NET SDK` 版本与 `android` workload（缺失时自动执行 `dotnet workload install android`）、校验 JDK 17、校验 Android SDK 路径及所需 `platform android-36` / `build-tools 36.0.0`、确认签名密钥存在，并把本机 SDK 路径写入 `src/CheckinHub.Android/local.properties`（该文件按机器生成，已加入 `.gitignore`，构建时由 csproj 读取为 `AndroidSdkDirectory`）。任何一步失败都会给出明确提示并以非零退出码结束。

**3. 构建 Debug APK**

```powershell
dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug
```

产物为 `src/CheckinHub.Android\bin\Debug\net10.0-android\com.checkinhub.app-Signed.apk`（同目录下的 `com.checkinhub.app.apk` 是未签名中间产物）。需要放进 `dist/android/` 留档时，把 Signed APK 复制为 `dist\android\CheckinHub-<版本>.apk` 即可（`dist/` 不入库）。

**签名参数来源（调试签名）**

当前 Android 版**使用调试签名**，密钥随仓库提供在 [build/keystore/debug.keystore](build/keystore/debug.keystore)，说明见 [build/keystore/README.md](build/keystore/README.md)：

- 标准 Android 调试密钥（`CN=Android Debug, O=Android, C=US`），别名 `androiddebugkey`，keystore / key 密码均为 `android`。
- 签名参数固定写在 `src/CheckinHub.Android/CheckinHub.Android.csproj`：`AndroidKeyStore=true`、`AndroidSigningKeyStore=..\..\build\keystore\debug.keystore`、`AndroidSigningKeyAlias=androiddebugkey`、`AndroidSigningKeyPass=android`、`AndroidSigningStorePass=android`。因此任何机器构建出的 APK 都使用同一张证书，不会因本机自动生成新调试密钥而导致应用内更新无法覆盖安装。
- 该密钥只用于保证应用内更新可覆盖安装，不是发布级安全密钥。若丢失且无备份，将无法再为已安装用户发布可覆盖安装的更新（只能卸载重装或更换包名/证书另起应用）。

构建后可用 JDK 自带的 `keytool` 核对 APK 证书（应为 SHA-256 `C7:E4:9A:33:C4:D3:73:A6:67:D7:DC:CD:FD:F4:B0:C9:58:17:F8:0D:F9:C9:F7:F7:06:19:3B:CE:5D:53:0A:55`）：

```powershell
keytool -printcert -jarfile src\CheckinHub.Android\bin\Debug\net10.0-android\com.checkinhub.app-Signed.apk
```

> 仓库不包含 `dist/`、`data/`、账号凭据、日志和构建产物；这些均已加入 `.gitignore`。

## 说明

- 首次双击 exe 时 Windows 可能显示“打开文件 - 安全警告”（未签名程序），点击“运行”即可。
- 米游社社区签到需要 App 会话（stoken）；若只手动导入网页 Cookie，游戏签到可以正常进行，社区签到会提示重新使用米游社 App 扫码登录。
- 网易大神网页端没有公开的游戏角色查询接口，所以保存账号时不拉取游戏角色；但每日签到会通过福利接口实时读取已绑定的阴阳师角色并领取网页端可领的奖励，同时在游戏内不可由网页代领的礼包会提示前往游戏内领取。VIP 通宝签到与阴阳师福利签到分别显示结果，已签或失败都如实显示，不伪造成功结果。
