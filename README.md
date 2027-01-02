# CheckinHub

> **当前正式版 v4.0.1（versionCode 68）**：[Gitee 发行版与 APK（国内直连主源）](https://gitee.com/whyatt/checkin-hub/releases/tag/v4.0.1) · [GitHub Releases](https://github.com/Read-More-Books/CheckinHub/releases/tag/v4.0.1)。
>
> **v4.0.1 是小改／修订（+0.01，versionCode 67→68）。** 针对 v4.0 的真机反馈：所有板块折叠入口去重，抽卡每池最近预览与逐抽共用底部按钮；常驻池只显示真实星级，不再出现 UP／歪／未判定；星铁卡池向原神对齐并改用官方游戏名；全游戏卡池先标题，再紧凑左右角色与同一行最近 UP，指标统一等宽两行；方舟同期多 UP 等权同尺寸；补充常驻池与折叠回归。详见 [v4.0.1 发布说明](docs/release-notes-4.0.1.md)。
>
> **历史版本 v3.7.04（小改／修订（+0.01，versionCode 52→53）。** 非 UP 结果统一写为「歪（非 UP）」而不推断为常驻；终末地免费抽计入总抽与六星、不推进或重置付费垫抽；方舟读取结果报告官方分类、页数与本机卡池数以便诊断；自动检查已是最新只显示当前版本。详见 [v3.7.04 发布说明](docs/release-notes-3.7.04.md)。
>
> **v3.7.01 是小改／修订（+0.01，versionCode 49→50）。** 森空岛两款游戏的读取结果按官方寻访分类分区显示：明日方舟使用官网分类目录返回的名称与顺序；终末地使用官方 `pool_type` 对应的「特许寻访」「重构寻访」「辉光庆典」「基础寻访」「启程寻访」，武器区分「武库申领」「重构申领」。每个分类下保留原始官方 `poolName` 的具体卡池卡，分类头展示合计；官方分类名、顺序随记录进入长期档案，旧 v3.7 记录再次同步只回填缺失元数据，不改抽卡事实或四个旧游戏。免费抽/总抽口径不变。**271 passed / 0 failed**；正式包 `CheckinHub-3.7.01.apk`，25,494,750 bytes，SHA-256 `f0cacd816582c0d0f3f8efe29af71718c1338b1222fc8860082d6daa65764d9a`；Android 15 模拟器以合成记录截图核验，未用真实森空岛账号线上回读，未重验实体手机、深色与字体缩放。详见 [v3.7.01 发布说明](docs/release-notes-3.7.01.md)。
>
> **上一版 v3.7（versionCode 49）**：[Gitee 发行版与 APK（国内直连主源）](https://gitee.com/whyatt/checkin-hub/releases/tag/v3.7) · [GitHub Releases](https://github.com/Read-More-Books/CheckinHub/releases/tag/v3.7)。
>
> **v3.7 是中改／功能迭代（+0.1，versionCode 48→49）。** 明日方舟与明日方舟：终末地正式加入抽卡记录：复用已登录的森空岛，进入游戏自动读取（单个候选角色无需再扫码、填 UID、粘链接或授权；多角色点选后分别保存在本机），未登录只引导到森空岛登录。方舟保留全部官网分类、官方池名与同秒十连位置；终末地覆盖五类角色池与武器渠道，保留池期次与免费标记，过滤赠礼等非抽卡事件，游标异常整次失败且不改旧档案。只把六星与五星作为稀有结果，低星只计入总抽数；不编造共享保底、平均出金或 UP；终末地免费抽与免费六星单列，计入总抽和六星但不推进、不重置付费垫抽。六游戏两行三列选择、结果概览/最近六星/卡池统计与长期档案导入导出同步适配。266 项离线测试通过，Android 15 模拟器以合成本地档案截图核验；**未用真实森空岛账号线上授权回读，未做真机、深色和字体缩放验收**，详见 [v3.7 发布说明](docs/release-notes-3.7.md)。
>
> **上一版 v3.6.05（versionCode 48）**：[Gitee 发行版](https://gitee.com/whyatt/checkin-hub/releases/tag/v3.6.05) · [GitHub Releases](https://github.com/Read-More-Books/CheckinHub/releases/tag/v3.6.05)。
>
> **上一版 v3.6.05 是小改／修订（+0.01，versionCode 47→48）。** 卡池名单不再把五星与四星全写一行，改为按各游戏官方稀有度字段分别显示「五星角色：艾莲」「四星角色：娜塔莎 · 佩拉 · 寒鸦」，光锥/武器/音擎也各自标明星级与类别；缺星级、星级矛盾或类型不明时不猜测、不显示未分级旧名单，升级后刷新一次卡池即写入新分组。进行中卡池的「至 2027年1月17日 21:21」与「剩余 19 天 23 小时」拆成独立两行，单图与多图卡统一处理。正式包 CheckinHub-3.6.05.apk：25,404,638 bytes，SHA-256 cb435b5f641670a361dd1ae45bd5c94e8b5f296e17e328a0fe456337f42843e9。离线测试 249 passed / 0 failed；Android 15 模拟器安装正式 APK，以合成缓存与官方公开图源截图核对；未用真实游戏账号刷新验收。详见 [v3.6.05 发布说明](docs/release-notes-3.6.05.md)。
>
> **更早的 v3.6.04 是小改／修订（+0.01，versionCode 46→47）。** 修复账号卡片被长在线状态挤成竖条；各游戏卡池新增经官方来源核对的 UP 角色/武器/光锥/音擎全名，崩铁角色与鸣潮角色/武器改用官方干净图源，不再把带星级的宣传缩略图当主视觉；手动或自动检查更新成功时明确显示「目前已是最新版」、核对时间与来源；崩坏：星穹铁道派遣在官方便笺空列表时如实说明上游暂未返回逐条委托，不再给出“请稍后刷新”的空头承诺。正式包 CheckinHub-3.6.04.apk：25,392,350 bytes，SHA-256 d09732bc8ec2e78d7811789e5a494f4be5095a287530d5ed8a919f0b034522b8。已在 Android 15 模拟器安装正式 APK，以合成缓存与官方公开图源截图核对界面；未用真实游戏账号验收。详见 [v3.6.04 发布说明](docs/release-notes-3.6.04.md)。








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
# 国内主源（Gitee）
git clone https://gitee.com/whyatt/checkin-hub.git
# 或 GitHub 备用镜像：git clone https://github.com/Read-More-Books/CheckinHub.git
cd checkin-hub
powershell -ExecutionPolicy Bypass -File build\setup.ps1
```

如果 SDK 或 JDK 装在非默认位置，可显式指定：

```powershell
powershell -ExecutionPolicy Bypass -File build\setup.ps1 -AndroidSdkDirectory "D:\Android\Sdk" -JdkDirectory "C:\Program Files\Microsoft\jdk-17.0.21.102-hotspot"
```

脚本可重复执行：检查 `.NET SDK` 版本与 `android` workload（缺失时自动执行 `dotnet workload install android`）、校验 JDK 17、校验 Android SDK 路径及所需 `platform android-36` / `build-tools 36.0.0`、确认签名密钥存在，并把本机 SDK 路径写入 `src/CheckinHub.Android/local.properties`（该文件按机器生成，已加入 `.gitignore`，构建时由 csproj 读取为 `AndroidSdkDirectory`）。任何一步失败都会给出明确提示并以非零退出码结束。

**3. 构建 Release APK（推荐，1.0.15 起）**

```powershell
dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Release
```

产物为 `src/CheckinHub.Android\bin\Release\net10.0-android\com.checkinhub.app-Signed.apk`（同目录下的 `com.checkinhub.app.apk` 是未签名中间产物）。需要放进 `dist/android/` 留档时，把 Signed APK 复制为 `dist\android\CheckinHub-<版本>.apk` 即可（`dist/` 不入库）。当前版本 3.3.01 的本地归档为 `dist\android\CheckinHub-3.3.01.apk`，配套校验依据为 `dist\android\CheckinHub-update.json`（v1.4 作为撤回的问题样本保留、不再推荐；v1.3、v1.2 归档保留）；Gitee 发行版 APK 为主源，GitHub Release 上传同字节镜像供海外备用。

Release 配置在 `src/CheckinHub.Android/CheckinHub.Android.csproj` 中明确开启：

- 关闭调试包标记（`AndroidIncludeDebugSymbols=false`、`DebugSymbols=false`、`Optimize=true`，产物 manifest 无 `android:debuggable`）；
- Mono AOT 编译与 Profiled AOT（`RunAOTCompilation=true`、`AndroidEnableProfiledAot=true`）；
- 程序集裁剪（`PublishTrimmed=true`、`AndroidLinkMode=SdkOnly`、`TrimMode=partial`），并保留应用与 Core 程序集、显式开启 `JsonSerializerIsReflectionEnabledByDefault=true`，避免 System.Text.Json 反射访问的类型被裁掉。

本地开发仍可构建 Debug APK（继续使用调试签名）：

```powershell
dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug
```

产物为 `src/CheckinHub.Android\bin\Debug\net10.0-android\com.checkinhub.app-Signed.apk`。

**签名参数来源（Debug / Release 分流）**

密钥随仓库提供在 `build/keystore/`，说明见 [build/keystore/README.md](build/keystore/README.md)：

| 配置 | 密钥文件 | 证书主体 | 别名 | 密码 |
| --- | --- | --- | --- | --- |
| Debug | `build/keystore/debug.keystore` | `CN=Android Debug, O=Android, C=US` | `androiddebugkey` | `android` |
| Release | `build/keystore/release.keystore` | `CN=CheckinHub, O=Read-More-Books, C=CN` | `checkinhub` | `checkinhub` |

- Release 证书为自用 RSA 4096 / SHA384withRSA，有效期 10000 天，SHA-256 指纹：`7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`。
- **这是自用签名，公开仓库不介意公开密钥与口令**；它不是发布级保密凭据，请勿用于其他项目。把密钥放进仓库是为了任何机器 clone 后都能构建出证书一致的 APK，保证后续覆盖安装与应用内更新。
- 应用内自动更新（`Platform/AutoUpdater.cs`）在运行时比较「当前安装证书」与「下载 APK 证书」的 SHA-256，**没有硬编码旧证书指纹**，因此换用 `release.keystore` 后，1.0.15 及后续版本之间的自动更新校验会正常工作。
- **1.0.15 换签名的一次性代价**：1.0.14 及更早版本使用调试签名，无法直接覆盖安装 1.0.15 或后续版本；这些旧版用户必须先卸载旧版，再手动安装当前正式版 3.3。卸载会清空本地账号与签到历史（应用内无云同步）。这一点也会写进 Release 说明与下载页提示。
- **从 1.0.15–3.2.01 升级到当前 3.3**：沿用同一把 `release.keystore` 与同包名，可直接覆盖安装 `CheckinHub-3.3.apk`，无需卸载，应用数据保留。**更新通道**：v1.1–v1.4 先查 Gitee 并优先下载，失败才回退 GitHub；自 v1.5 起还要求官方 `CheckinHub-update.json` 的字节数、SHA-256、版本代码与签名校验（旧版内置代码没有新门禁，需手动装带门禁的版本；本次 v3.3 同证书可手动覆盖）；v1.0.15–1.0.24 仍只认 GitHub，若网络打不开 GitHub，请在手机浏览器打开 Gitee 发行版手动下载 v1.1（或当前版）覆盖一次，之后即可从 Gitee 更新。1.0.17 修复了应用内读取归档 APK 证书的兼容性问题；仍在使用 1.0.15 / 1.0.16 时，旧版自身可能在某 Android 13 等系统上误报“更新包已损坏”，需从官方下载页手动安装当前正式版覆盖。**1.0.24 更正奖励口径**：同一账号的社区每日打卡（1034 未完成、待安全验证）与游戏签到福利（`is_sign=true`、已完成且奖励确实到账）分别显示；已完成游戏签到显示「今日签到奖励」，撤销 v1.0.23 的“仅排期预览”错误文案。自动签到与自动检查更新默认关闭，被要求验证后停止继续自动提交；派遣首次展开、告警与图标修复继续保留。详见 [1.0.24 发布说明](docs/release-notes-1.0.24.md)。1.0.22 的加载动效、签到分组、到期摘要与设置图标继续保留，历史证据见 [1.0.22 发布说明](docs/release-notes-1.0.22.md)、[图标 v5](docs/design/app-icon-v5/README.md)、[1.0.21 发布说明](docs/release-notes-1.0.21.md)、[1.0.19 发布说明](docs/release-notes-1.0.19.md) 与 [数据可读性审计及实现记录](docs/android-data-availability-audit.md)。旧版本资产保留作历史记录。

构建后可用 JDK 自带的 `keytool` 核对 APK 证书（Release 应为 `CN=CheckinHub` 与上面的 SHA-256）：

```powershell
keytool -printcert -jarfile dist\android\CheckinHub-3.3.01.apk
```

也可用 Android SDK build-tools 自带的 `apksigner` 验证签名：

```powershell
& "$env:ANDROID_HOME\build-tools\36.0.0\apksigner.bat" verify --print-certs dist\android\CheckinHub-3.3.01.apk
```

**4. 下载页与安装指引**

- 静态下载页：[index.html](index.html)（Gitee 发行版为国内直连主入口；GitHub Pages 作为备用镜像页）
- Gitee 主源地址：<https://gitee.com/whyatt/checkin-hub>；GitHub 备用镜像：<https://github.com/Read-More-Books/CheckinHub>
- 通用安装步骤与小米 / 华为 / OPPO / vivo 大致菜单路径：[docs/android-install-guide.md](docs/android-install-guide.md)
- 当前 3.3.01：[发布说明](docs/release-notes-3.3.01.md) · [版本递增规则](docs/versioning.md) · [米游社1034研究与软件建议](docs/mihoyo-1034-risk-control-research.md)。上一版 3.2.01：[发布说明](docs/release-notes-3.2.01.md) · 战绩空态修复；3.2：[发布说明](docs/release-notes-3.2.md) · 刷新边界、分账号健康与安全重签。3.1：[发布说明](docs/release-notes-3.1.md) · A 分段轨与长期抽卡档案。3.0：[发布说明](docs/release-notes-3.0.md) · [青笺苔墨设计规范](docs/mossletter-ui-design-v3.0.md) · [总览合成预览（非真机截图）](docs/design/mossletter-v3.0/preview-overview.png)。官方资产见[第三方说明](docs/THIRD_PARTY_NOTICES.md)。
- 1.5 修复说明：[docs/release-notes-1.5.md](docs/release-notes-1.5.md)；v1.4 真机拒装的打包回归（329 个非运行依赖元数据）、启动图标/动画偏离整屏中心、更新固定缓存名与缺 SHA-256/versionCode 门禁的根因、修复与未真机边界见该说明。v1.4 已撤回但保留历史界面说明：[1.4 发布说明](docs/release-notes-1.4.md)（游戏优先抽卡页、图形化详情、角色蓝/武器金、原神双 UP、设置导航）；为什么星铁仍不能登录直读、链接时效取舍、武器解析证据见 [1.4 调研](docs/android-gacha-research-1.4.md)；[1.3 发布说明](docs/release-notes-1.3.md) 与 [1.3 调研](docs/android-gacha-research-1.3.md) 保留水印/去重/登录签发/文件标准，v1.2 的图源/统计背景见 [1.2 发布说明](docs/release-notes-1.2.md) 与 [1.2 调研](docs/android-gacha-research-1.2.md)。
- 1.1 历史 Release 说明：[docs/release-notes-1.1.md](docs/release-notes-1.1.md)；Gitee 更新主源、GitHub 回退、老用户迁移、实测下载与未验证边界见该说明。
- 历史 1.0.24 Release 说明：[docs/release-notes-1.0.24.md](docs/release-notes-1.0.24.md)；更正“游戏签到奖励确实到账、社区打卡未完成”的口径、跨渠道完成计数、导出与验证边界见该说明。1.0.23 的数字三态解析、默认关闭、派遣与图标修复见 [1.0.23 发布说明](docs/release-notes-1.0.23.md)（其中奖励“仅排期预览”段已注明更正）。1.0.22 的加载页、分组、排版与设置依据见 [1.0.22 发布说明](docs/release-notes-1.0.22.md) 与 [图标 v5](docs/design/app-icon-v5/README.md)；1.0.21 提示降噪见 [用户文案审计](docs/ux-copy-audit-1.0.21.md)；1.0.18 的 [动效 v3](docs/design/motion-v3/README.md) 与历史 [图标 v4](docs/design/app-icon-v4/README.md) 保留；1.0.19/1.0.20 的逐项解析与集成修复见 [1.0.20 发布说明](docs/release-notes-1.0.20.md)、[1.0.19 发布说明](docs/release-notes-1.0.19.md) 与 [审计及实现记录](docs/android-data-availability-audit.md)。旧版说明保留作历史记录，不替换旧资产。
- **v3.2 已正式发布（2026-12-26；中改／功能迭代 +0.1，versionCode 36）**：功能提交 `23ff671611e377afa15fe7334f890e41496e9d07` 已推 GitHub main/Gitee master，annotated tag `v3.2` 对象 `fcce1d08c2d4aead46df5ff50f87e8b83f40e486` 指向它并推两端；回执另作 docs 提交，不移动 tag。Gitee Release **1520128**（非预发行）APK 附件 **4374060** / 22,729,437 bytes、清单 **4374062** / 216 bytes；GitHub Release **498433103**（node `RE_kwDOWTPAn84dtXxP`，非草稿/非预发行/latest）APK asset **946556368**、清单 **946556366**，API digest 见下。两端公开回下载 APK 均 HTTP 200、**22,729,437 bytes**、SHA-256 `5740598b8fd67368c4cd92bfcff073a1710b400239ba3f250214f42d266b769e`，与本地最终归档逐字节一致；Gitee TTFB 1.064502 s/总11.741364 s（约1,935,843 B/s），GitHub 成功请求 TTFB 3.156652 s/总12.270042 s（约1,852,434 B/s；此前 DNS 重试），均为桌面单次、非手机速率。两端清单 HTTP 200、**216 bytes**、SHA-256 `461b1a38989f15ae234ef0d2303b903c0584718c896626f84efba31a96cb584c`，逐字节一致，schema1/version3.2/tagv3.2/code36/apk/size/最终hash 绑定为真。GitHub 免认证 `/releases/latest` 返回同一 release；**Gitee 免认证 API 本次多次 HTTP 403，未记作匿名 API 成功**，改核公开 `releases/latest` 页面 HTTP302→tag v3.2 页面HTTP200，并通过无登录直链实下两附件。最终离线测试 **175 passed / 0 failed**；最终 Release **0 errors / 128 warnings**；800 zip条目 CRC无坏项、519官方WebP保留、apksigner v2/v3同证书、zipalign/aapt2 code36/name3.2通过。**无真机/模拟器：未实际点按重签与冷却提示、验收各ROM后台调度/通知、升级迁移落盘、应用内安装成功或官方App操作后平台是否解除挑战；冷却只是本地保守退避。** 完整行为、最终哈希更正与发布回执见 [3.2 发布说明](docs/release-notes-3.2.md)。
- **v3.1 已正式发布（2026-12-26；中改／功能迭代 +0.1，versionCode 35）**：功能提交 `c078d69d0d3708e4067cbee6d3683c84f08205b5` 已推 GitHub main/Gitee master，annotated tag `v3.1` 对象 `1f6cc788406c296a1951b7e3dc82c92d704046d0` 指向它并推两端。Gitee Release **1519939**（非预发行）APK 附件 **4373360** / 22,672,093 bytes、清单 **4373361** / 216 bytes；GitHub Release **498397379**（非草稿/非预发行）APK asset **946383043**、清单 **946383045**，API digest 同上。两端匿名回下载 APK 均 HTTP200、**22,672,093 bytes**、SHA-256 `e9c6ecf383de2b6c2977488d8de55e1daff4a14f23e35c1251730307b162c6da`，与本地归档逐字节一致；Gitee TTFB 0.926937s/总10.956232s，GitHub TTFB 3.302070s/总12.401877s（桌面单次，非手机速率）。清单两端 HTTP200、**216 bytes**、SHA-256 `b4efd7319a9e6f46161562fa1f33a7a32a026a273428d2045f5940442444dd83`，逐字节一致，version3.1/tagv3.1/code35/apk/size/hash 绑定为真。离线 **167 passed / 0 failed**；Release **0 errors / 113 warnings**；800 zip条目 CRC无坏项、519官方WebP保留、apksigner v2/v3同证书、zipalign/aapt2 code35/name3.1通过。**无真机/未实际验证分段栅格化、动画、TalkBack、SAF云盘或重装恢复交互**；核心归档恢复以真实临时目录验证。完整说明、产物边界与发布回执见 [3.1 发布说明](docs/release-notes-3.1.md)。
- **3.0 已正式发布（2026-12-26；大改/里程碑 +1，versionCode 34，青笺苔墨）**：功能提交 `81915e5e9ea779dfe183a6e085f901ca81fdf097` 已推 GitHub main / Gitee master，annotated tag `v3.0` 对象 `53c17a770dfbe416c365ab654808ee2fff2db10e` 指向它并推两端。Gitee Release **1519830**（非预发行，创建 `2026-12-26T20:15:15+08:00`）APK 附件 id **4372899** / 22,647,517 bytes、清单附件 id **4372901** / 216 bytes；GitHub Release **498377990**（非草稿/非预发行/latest，published `2026-12-26T12:16:00Z`）APK asset **946283629**、清单 asset **946283630**，API digest 与归档一致。两端匿名回下载的 APK 与清单均 HTTP 200 且分别与本地逐字节相同：APK **22,647,517 bytes**、SHA-256 `796187b2be18cd08f9b24c5f16542bb52738511bcfa106da53f0b399bed28c63`；Gitee TTFB 1.020886 s / 总 11.132440 s / 约 2,034,371 B/s，GitHub TTFB 2.592683 s / 总 9.680904 s / 约 2,339,401 B/s（桌面单次非手机速率）。清单 **216 bytes**、SHA-256 `5d2fcc5f21c5d5181397abac8ff4fdc8cbe9adb97f63a4803dc4613dcb8d8df0`，绑定 version 3.0 / tag v3.0 / versionCode 34 / apk / size / sha256 为真。离线测试 **160 passed / 0 failed**，Android Release **0 errors / 113 warnings**，apksigner v2/v3 同一正式证书、zipalign、aapt2 code34/name3.0、800 zip 条目 CRC、519 枚官方 WebP 在包均核验。预览为按实现参数合成的示意不是手机截图；没有真机/模拟器，实际渲染、触摸/返回/键盘与从 v2.0.01 应用内安装成功路径未实测。完整说明、范围边界与回验见 [3.0 发布说明](docs/release-notes-3.0.md)。
- **2.0.01 已正式发布（2026-12-26；小改/修订 +0.01，versionCode 33）**：功能提交 `22a94ca1b39062141088152446d1e19a7a026746` 已推 GitHub main/Gitee master，annotated tag `v2.0.01` 对象 `58478f125a0b71e0059618ad26c4c1b0da61a091` 指向它并推两端。Gitee Release **1519728**（非预发行）APK 附件 id **4372650** / 22,590,173 bytes、清单 id **4372651** / 225 bytes；GitHub Release **498358609**（非草稿/非预发行/latest），APK asset **946183328**、清单 **946183331**。两端匿名回下载 APK 均 HTTP 200、**22,590,173 bytes**、SHA-256 `d8936b2e3551b67948d9f0aee8c52cef15c579f5bef6af7bbf6a9f4ea32883d7`，与本机逐字节一致；Gitee TTFB 1.074776 s / 总11.905389 s，GitHub TTFB 2.907664 s / 总10.168891 s（单次观测）。清单两端回下载均 HTTP 200、**225 bytes**、SHA-256 `b127323d8749a964cc2039d5dfbd7690c7dc3c4304daec0a24520c53c6c3e37b`，逐字节一致，`version 2.0.01 / tag v2.0.01 / versionCode 33 / apk / size / sha256` 绑定为真。测试154通过、Release 0 errors/113 warnings、519个WebP已入包、apksigner v2/v3同证书、zipalign/aapt2通过；无真机/未实跑社区获取工具。完整说明与未验证边界见 [2.0.01 发布说明](docs/release-notes-2.0.01.md)。
- **2.0 已正式发布（2026-12-26；全量图标换代，按新规 +1）**：功能提交 `cbaff7e0888fa7490d6e4ba9cc0f64fa002f9bfc` 已推 GitHub main/Gitee master，annotated tag `v2.0` 对象 `195db4fc9dcda4aff13d230b9a37f8ed9acea3de` 指向它并推两端。Gitee Release **1519505**（非预发行）APK id **4371931/size 18170118**、清单 id **4371933/size 216**；匿名 `/releases/latest` 为 v2.0 并列出两附件。匿名完整回下载 APK HTTP 200、**18,170,118 bytes**、SHA‑256 `2006062e9e731de0b74f914bac9a4b0a0177f45ccff4653db09d2454184d8f0e`，TTFB **0.981646 s**、总 **10.726505 s**、约 **1,693,946 B/s（约1.62 MiB/s）**；清单 **216 bytes**、SHA‑256 `acd7279af4a5dcfff85d447b9a0f72f2dd7aa585e1bd39094acbee51fa2aada0`、TTFB **0.846937 s**、总 **0.847139 s**（本机单次，非手机速率）。Gitee 匿名列表不返回 id/size，实际下载字节已核验。GitHub Release **498321744**（非 draft/pre，published 2026-12-26T11:06:33Z），APK asset **945984420**、清单 **945984419**，API digest 与大小同上；匿名 APK 回下载同大小同哈希，TTFB **2.174406 s**、总 **8.363526 s**、约 **2,172,543 B/s（约2.07 MiB/s）**；清单同大小同哈希，TTFB **2.138175 s**、总 **2.138594 s**。两端 APK/清单与本地归档逐字节一致，三份 APK 285 条目 CRC 无坏项且含 MIT 许可；两份回下载重跑 apksigner **Verifies v2/v3 true、同正式证书**，zipalign 退出0，aapt2 code32/name2.0/minSdk24/target36/arm64-v8a+x86_64。生产 `UpdateFeedParser` 对真实匿名响应：两端当前1.5 → UPDATE 选中 `CheckinHub-2.0.apk` 并带正确清单URL，当前2.0 → `NO_UPDATE UpToDate=True error=`；生产 `UpdateIntegrityParser` 对两端回下载清单解析成功且拒绝用1.5错配。离线 **152 passed / 0 failed**、Release **0 errors / 113 warnings**。**仅回验发布产物、下载与解析链路；v2.0 图标真机观感、实际应用内从 v1.5 更新→系统安装成功未验证。** 详情见 [2.0 发布说明](docs/release-notes-2.0.md) 第 8 节。
- **1.5 已正式发布（2026-12-26；替代被撤回的 v1.4）**：功能提交 `2c8d6eb31d26531449f5db98da2aef9676722a73` 已推 GitHub main/Gitee master；annotated tag `v1.5` 对象 `3232a18a49fb6214871adfc042bcf25747f9c3e0` 指向它并推两端。Gitee Release **1519393**（非预发行）APK附件id **4371552**、完整性清单附件id **4371553**；公开直链 <https://gitee.com/whyatt/checkin-hub/releases/download/v1.5/CheckinHub-1.5.apk>。匿名下载 APK **18,165,948 bytes**、SHA-256 `0fd8f878c2e38640522cde221c3e4da5124b0c192ea72003c5c04a0a0ccc0249`，TTFB **1.001072 s**、总 **10.39615 s**、约 **1,747,373 B/s**（本机单次）；清单216 bytes、SHA-256 `79d7af57ee72283a5e8573316823dc43e466a6b92a3da19221c2e1e158cbcbf7`。GitHub Release **498305389**（非 draft/pre）asset APK **945898997**/清单 **945898993**，digest与大小同上；匿名APK回下载同大小同哈希、TTFB **1.657111 s**、总 **3.520352 s**、约 **5,160,264 B/s**。两端APK/清单均与本地归档逐字节一致，清单code31/size18165948/SHA与实际一致。对回下载重跑 apksigner Verifies v2/v3 true、同证书，zipalign -P16退出0，aapt2 versionCode31/name1.5/min24/target36/arm64-v8a+x86_64。新 `UpdateFeedParser` + `UpdateIntegrityParser` 对真实响应：当前1.4选中v1.5且给出官方清单URL，1.5→NO_UPDATE；下载端哈希/版本代码门禁与真机安装未实际执行，仅离线测试/源码接线验证。**v1.4已从两端撤回（APK附件删除、标预发行、标题正文加撤回通知）**。完整见 [1.5 修复说明](docs/release-notes-1.5.md)。
- **⚠ v1.4 已撤回，请勿安装（2026-12-26）**：用户真机安装时系统安装器报告「安装包已损坏」。桌面 apksigner/zipalign/aapt2 虽通过，但与可运行 v1.3 对照发现 v1.4 多带入 329 个非运行 Kotlin/AndroidX 元数据条目（277→606）；已从 v1.5 起精确排除。Gitee Release 1519181 的附件 4370911 与 GitHub Release 498270980 的 asset 945722983 不再作为推荐下载；原回验仅是桌面字节/哈希/签名证据，不能推翻真机拒装反馈。以下为撤回前的历史记录：
- **1.4 已正式发布（2026-12-26）**：功能提交 `cb2f4363f73db794aca74faa736f56679b21a1e4` 已推 GitHub main 与 Gitee master，annotated tag `v1.4` 对象 `7dc20d576d3a74df5ace300b298cc391ba418100` 指向它并推两端。Gitee 主源 Release **1519181**（`prerelease=false`），上传回执附件 id **4370911**，`CheckinHub-1.4.apk` **18,427,013 bytes**，公开直链 <https://gitee.com/whyatt/checkin-hub/releases/download/v1.4/CheckinHub-1.4.apk>。匿名 `/releases/latest` HTTP 200 回读 v1.4 / 目标提交；匿名完整回下载 HTTP 200，TTFB **1.186325 s**、总 **10.783119 s**、平均约 **1,708,876 B/s（约 1.63 MiB/s）**（本机单次），回下载/归档/Signed 逐字节一致、SHA-256 `7bd821ab5517dd53033f5e6f4da2757c43c01727dbcb2b6e1d892a0cde4c2aa2`，重跑 apksigner v2/v3 true、versionCode 30、同正式证书。生产 `UpdateFeedParser` 对真实 Gitee 响应：当前 1.3 → UPDATE v1.4 选中 APK，当前 1.4 → NO_UPDATE；Gitee 匿名响应不含附件 size，解析为 0，实际下载字节已核验。GitHub 备用 Release **498270980**（非 draft/pre），asset **945722983** state `uploaded`、同大小、API digest 同哈希；匿名 latest 为 v1.4，匿名回下载同大小/同哈希/逐字节一致并通过签名校验；GitHub 生产解析当前 1.3 → UPDATE（size=18427013），当前 1.4 → NO_UPDATE。**以上仅验证发布与下载/更新链路；v1.4 未真机验收，新视觉/交互与原有真实凭据路径见 [1.4 发布说明](docs/release-notes-1.4.md) 第 7–8 节。**
- **1.3 已正式发布（2026-12-26）**：发布源码 `a3a0eecae20303232d020c294965fdb2dc3b4f10` 已推 GitHub main 与 Gitee master，annotated tag `v1.3` 对象 `39d5460cf34806864f0201a8bc782a3057538593` 指向它并推两端。Gitee 主源 Release **1518923**（`prerelease=false`），附件 id **4370021**，`CheckinHub-1.3.apk` **18,099,883 bytes**，公开直链 <https://gitee.com/whyatt/checkin-hub/releases/download/v1.3/CheckinHub-1.3.apk>。匿名 `/releases/latest` HTTP 200 回读 v1.3；生产 `UpdateFeedParser` 对真实响应、当前版本 1.2 选中 `CheckinHub-1.3.apk` 返回可更新，当前 1.3 返回无需更新。Gitee 匿名完整回下载 HTTP 200（两次 302），TTFB **0.841761 s**、总 **10.097417 s**、平均约 **1,792,526 B/s（1.71 MiB/s）**；SHA-256 `39ec8b6c32881b40feb4ba20a4c7ea137262067d28b4c9ef38e5e3231fae5e78`，回下载/归档/Signed 逐字节一致，重跑 apksigner v2/v3 true、versionCode 29、同正式证书。GitHub 备用 Release **498240280**（非 draft/pre），asset **945550803** state `uploaded`、同大小、API digest 同哈希；匿名 latest 为 v1.3，匿名完整回下载同大小/同哈希/逐字节一致并通过签名校验。**以上仅验证发布与下载/更新链路；本版没有真机验收，真实凭据/系统跳转等未验项见 [1.3 发布说明](docs/release-notes-1.3.md) 第 7–8 节。**
- **1.2 已正式发布（2026-12-26）**：发布源码 `baa69670f560cfc325dd5c167640de55d44ae03a` 已推至 GitHub main 与 Gitee master，annotated tag `v1.2` 对象 `3eb39a1d670fd39df1e042f0bc31d7f2471a0c8f` 指向它。Gitee 主源 Release **1518697**（`prerelease=false`），附件 `CheckinHub-1.2.apk` id **4369470**，公开直链 <https://gitee.com/whyatt/checkin-hub/releases/download/v1.2/CheckinHub-1.2.apk>。匿名 API `/releases/latest` HTTP 200 回读 v1.2、APK 与两个自动源码归档；生产 `UpdateFeedParser.Parse` 对匿名真实响应、当前版本 1.1 实跑选中 APK 并返回 `UPDATE v1.2`。Gitee 匿名回下载完整 **18,307,629 字节**，HTTP 200（两次 302），TTFB **0.844633 s**、总 **10.322599 s**、平均 **1,773,548 B/s ≈ 1.77 MB/s**（本机单次）；回下载包、归档、Signed 输出 SHA-256 均为 `5a49cc22bac134421569959aba08a59b5c33633e8a4bfac8a912b2df5f343ccb` 并逐字节一致。对回下载包重跑 aapt2/apksigner：versionCode 28 / 1.2、v2/v3 true、同正式证书。GitHub Release **498205812**（非 draft/pre），唯一 APK asset **945368333** state `uploaded`、同大小，API digest 与哈希一致。构建/测试/真机未验证边界见 [1.2 发布说明](docs/release-notes-1.2.md)。
- 1.1 历史发布回验（2026-12-26）：Gitee 主源 Release **1518398**，tag `v1.1`，上传附件 `CheckinHub-1.1.apk` id **4368452**；公开直链 <https://gitee.com/whyatt/checkin-hub/releases/download/v1.1/CheckinHub-1.1.apk>。仓库 API `/releases/latest` 匿名回读到 v1.1、APK 附件与两个自动源码归档，生产解析器正确选中 APK。匿名回下载完整 **18,184,749 字节**，HTTP 200（两次 302 至 Gitee 签名附件域名），TTFB **0.945 s**、总 **10.829 s**、平均 **1.68 MB/s（约 13.43 Mbit/s）**；为本机单次实测，非手机网络保证。Gitee 回下载包与本地归档、Signed 输出 SHA-256 均为 `ecb915304d9f1cbdff67679578a20d6dded325d9ebd94e091aa3410f3e56271b`，逐字节一致；对 Gitee 回下载包重跑 apksigner/aapt2：v2/v3 true、同正式证书、versionCode 27 / versionName 1.1。GitHub 备用镜像 Release **498177679**（非 draft/pre），asset **945222294** state `uploaded`、同大小、digest 与哈希一致，回下载逐字节相同。发布提交 `d2d587e` 已推至 Gitee master 与 GitHub main，annotated tag `v1.1` 对象 `ba0e622a` 指向该提交。Gitee 下载通道实测、旧版迁移与未在真机/真实移动网络实测的边界见 [1.1 发布说明](docs/release-notes-1.1.md)。
- 1.0.24 历史发布回验：公开 Release id **498164147**（node `RE_kwDOWTPAn84dsWGz`），非草稿、非预发行，`/releases/latest` 返回同一 id/tag；唯一资产 `CheckinHub-1.0.24.apk` 的 asset id **945155963**、state `uploaded`、18,160,173 字节（约 17.32 MiB），API digest 与回下载实测 SHA-256 均为 `2cd80c7431ec4cd5e5dc41a161b138bc8e6cdb2c7f16ea3a75d8c989fab33e06`。回下载包与本地归档、同一把 `release.keystore` 的 Signed 输出逐字节一致，重跑 aapt2 / apksigner 通过（versionCode 26、v2/v3 true、同正式证书）。正式源码提交 `8744ca07`、annotated tag 对象 `e45fd7c4`，完整元数据与未实测边界见 [1.0.24 发布说明](docs/release-notes-1.0.24.md)；此前的 1.0.23、1.0.22、1.0.21、1.0.20、1.0.19 与 1.0.18 发布记录保留在各自说明中。

> 仓库不包含 `dist/`、`data/`、账号凭据、日志和构建产物；这些均已加入 `.gitignore`。

## 说明

- 首次双击 exe 时 Windows 可能显示“打开文件 - 安全警告”（未签名程序），点击“运行”即可。
- 米游社社区签到需要 App 会话（stoken）；若只手动导入网页 Cookie，游戏签到可以正常进行，社区签到会提示重新使用米游社 App 扫码登录。
- 网易大神网页端没有公开的游戏角色查询接口，所以保存账号时不拉取游戏角色；但每日签到会通过福利接口实时读取已绑定的阴阳师角色并领取网页端可领的奖励，同时在游戏内不可由网页代领的礼包会提示前往游戏内领取。VIP 通宝签到与阴阳师福利签到分别显示结果，已签或失败都如实显示，不伪造成功结果。