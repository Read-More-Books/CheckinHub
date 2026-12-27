# 星铁抽卡记录读取：手机官方云游戏自动读取（v3.4 本地候选）

日期：2026-12-27（最后一次发布前返工更新）。范围：星铁国服官方云游戏的手机内自动读取、六类跃迁读取、原神/绝区零登录直读同级布局。状态：并入尚未发布、未提交的 v3.4 / versionCode 40 本地候选；未上传、未发布，线上正式版仍为 v3.3.01。

## 1. 结论先说

- **原神的「登录直读」不再是按钮上方的一行小标题**：它本身就是整行主按钮，名称就是「登录直读」，与下方备份导入等同级。绝区零共用同一实现，尺寸、色系、文案结构完全一致。
- **星铁现在有独立、严格、实际可读取官方接口的六池跃迁读取器**：角色活动(11)、光锥活动(12)、常驻(1)、新手(2)、角色联动(21)、光锥联动(22)。前四类走 `getGachaLog`，后两类走独立的 `getLdGachaLog`；不是把原神读取循环换个游戏名。
- **星铁仍然没有加假的米游社「登录直读」**。现有米游社登录态签发的短 authkey 不能用于星铁跃迁；应用不再把这个技术限制变成长输入框或让用户复制网址。星铁主方法改为在手机内打开官方「云·星穹铁道」，用户在官方页登录并打开一次跃迁历史，应用只读旁听官方请求后自动读取六池。
- **星铁主按钮是整行 Primary「云游戏自动读取」**，与鸣潮「云工具页自动获取」同级的手机内获取方式；需要粘贴官方链接时才点次按钮「改用粘贴链接」，备份导入仍是独立次级入口。

## 2. 调研证据：哪些已核实，哪些没有

### 2.1 六类卡池与两个官方入口

| 类型 | 官方 `gacha_type` | 接口路径 | 本应用保底标签 |
| --- | --- | --- | --- |
| 角色活动跃迁 | `11` | `/common/hkrpg_gacha_record/api/getGachaLog` | 90 |
| 光锥活动跃迁 | `12` | 同上 | 80 |
| 常驻跃迁 | `1` | 同上 | 90 |
| 新手跃迁 | `2` | 同上 | 50 |
| 角色联动跃迁 | `21` | `/common/hkrpg_gacha_record/api/getLdGachaLog` | 90 |
| 光锥联动跃迁 | `22` | 同上 | 80 |

- [UIGF 官方站点 issue #103「更新UIGF以支持联动跃迁」](https://github.com/UIGF-org/UIGF-org.github.io/issues/103)记录了 2025-07-11 后新增角色联动 `gacha_type=21` 和光锥联动 `gacha_type=22`，并附社区返回样例；该 issue 后由维护者关闭。
- [biuuu/star-rail-warp-export](https://github.com/biuuu/star-rail-warp-export) 当前 `src/main/getData.js` 的公开实现按 `['21','22'].includes(key) ? 'getLdGachaLog' : 'getGachaLog'` 选路径，再拼到 `/common/hkrpg_gacha_record/api/` 下；页面轮询按 `gacha_type`、`page`、`size=20`、最后一条记录的 `id` 作下一页 `end_id`。本应用只参考接口事实，不引入其代码或打包其产物。
- [MXJinjing/yet-another-anime-game-launcher PR #101（已合并）](https://github.com/MXJinjing/yet-another-anime-game-launcher/pull/101)给出实际故障与修复：`getGachaLog?gacha_type=21` 返回 retcode 0 但空列表；改走 `getLdGachaLog?gacha_type=21` 才返回真实记录；补丁只把 21/22 转到独立入口，11/12/1/2 保持原入口。
- [同仓库 PR #98（已合并）](https://github.com/MXJinjing/yet-another-anime-game-launcher/pull/98)说明联动角色未 UP 五星来自「星缘相邀」自选，仅看记录无法可靠套普通角色活动池的 50/50，所以本应用 `21` 的 `IsCharacterEvent=false`，不会把联动角色误算成普通限定命中或常驻歪池。光锥联动同理不套角色 UP 率。
- 90/80/50 是应用对官方硬保底上限的保守分析标签；本轮没有用真实账号验证实际软保底概率曲线，也没有把未出现过的保底规则编造到联动池上。社区实现公开把 21/22 按角色 90、光锥 80 处理；若官方以后调整，读取不受影响，但保底条规则需更新。

### 2.2 为什么星铁不能用 stoken「登录直读」

- [UIGF issue #105（询问能否通过米哈游通行证接口取得星铁 authkey）](https://github.com/UIGF-org/UIGF-org.github.io/issues/105)：维护者 Lightczx 答「没有」；2026-07-02 的补充答复仍是只能从官方云星铁记录页自行取得展示网址。
- [UIGF-org/mihoyo-api-collect issue #40](https://github.com/UIGF-org/mihoyo-api-collect/issues/40)：社区实测 `genAuthKey(auth_appid=webview_gacha)` 给原神正常，给星铁的短 authkey 被官方跃迁接口判 authkey error。讨论中给出的长度约 344（编码后约 370）与星铁官方记录链接约 684 不同；多方没有找到本地生成星铁所需长授权的算法，结论是抓包/缓存等官方页面取链路线。这属于公开社区证据，不是官方文档承诺。
- [TsukinaKasumi/StarRail-plugin issue #198（2026-05-31）](https://github.com/TsukinaKasumi/StarRail-plugin/issues/198)：用户报告同插件原神/绝区零扫码可读，只有星铁不行；答复是星铁没有那个 key，只能手动取网址复制粘贴。
- [VanillaNahida/HoYoGet-Next](https://github.com/VanillaNahida/HoYoGet-Next) 的公开 README 自述账号登录获取只支持原神/绝区零；其当前云游戏获取（原神/崩铁）用 Android WebView 打开官方云页面、以 shouldInterceptRequest 旁听抽卡历史请求并自动取到临时链接。本项目只参考公开行为与官方页面入口，独立用 C#/.NET Android 实现更严格的 URL 白名单、原生云窗、直接接入本应用六池读取器；不打包其 Kotlin 代码、APK、美术或服务，不使用 ADB/Shizuku/Root/抓包代理/第三方代取。
- 因此 GachaLoginService.SupportsDirectLogin 仍只包含 genshin / zzz；GameBizFor("hsr") 仍为 null，没有把账号 stoken 发给任何第三方。星铁改用官方云页面临时授权后，同一 GachaService.FetchWithLinkAsync 真实读取；不是从 stoken 推导、伪造或复用原神 key。

## 3. 实现

### 3.1 Core：独立星铁协议

新增 [HsrGachaProtocol.cs](../src/CheckinHub.Core/Services/HsrGachaProtocol.cs)：

- `HsrGachaEndpointConfig`：生产默认固定 CN `https://public-operation-hkrpg.mihoyo.com`、OS `https://public-operation-hkrpg-sg.hoyoverse.com`；页面间隔 350ms、池间隔 250ms。配置只用于让离线测试指向本机回环服务器，不从用户链接取主机。
- `HsrGachaProtocol.ApiSuffix/BuildPageUrl`：普通池/联动池选不同官方路径；保留解析后的官方查询参数（`authkey`、`auth_appid`、`game_biz`、`region`、`game_version`、`gacha_id`、`timestamp` 等），剔除原链接带来的 `page/size/gacha_type/end_id` 后由客户端显式写 `gacha_type、page、size=20、end_id`，不能通过粘贴内容注入池号或分页。
- `HsrGachaProtocol.ParsePage`：只接受 retcode 0 且 `data.list` 为数组；逐条验证官方 snowflake ID 为正数字且严格递减、`gacha_type` 等于请求池、`uid` 是有效数字且同页/跨池同一账号、`rank_type` 为 3/4/5、名称/物品类型/时间(`yyyy-MM-dd HH:mm:ss`)/`item_id` 有效。任何一条坏行都拒绝整页，连前面看似正常的行也不保存；合法空数组才是 Empty。输出标准 `GachaRecord`：Id、PoolType、Name、ItemType、Rank、Time、ResourceId(item_id)、Uid。
- [GachaClient.cs](../src/CheckinHub.Core/Services/GachaClient.cs) 的 `FetchHsrAsync`：按目录顺序逐池真实 HTTP GET；每页成功后用最后一条 ID 作下一页游标，`list.Count<20` 结束；若完整检查点包含某条记录，遇到本机已有 ID 即停页/停止更旧页，重复拉取不重复入库。单页超过20条、游标不前进、返回错池等异常均不会算完整。每池最多500页，到上限仍未结束则明确报未完整。
- 失败/空/过期/限频/网络错误的语义：认证失败(-100/-101 或 authkey 文案) → `AuthKeyExpired`；-110/频繁 → 等待重试后仍失败为 `RateLimited`；单池 retcode 错/格式坏 → 继续尝试其余池、汇总 `Error` 且明说哪个池未读完整；网络失败保留已取、状态非 Ok；六池全合法空才 `Empty`；六池全清才 `Ok`。只有 Ok 才令 GachaService 写 `Complete=true`；部分失败只把真实拿到的新记录原子并入，保留旧记录但 `Complete=false`，下次忽略增量边界全量补齐。

### 3.2 链接解析修正

[GachaShareLink.cs](../src/CheckinHub.Core/Services/GachaShareLink.cs)：

- 过去把 query 中 literal `+` 当表单空格替换，再重新编码成 `%20`。星铁官方 authkey 是长 Base64，literal `+`、`/`、`=` 都是凭据一部分；现保留 literal `+`，百分号形式 `%2B` 也只解码一次，发送时统一 `EscapeDataString` 成 `%2B`。
- 解析前只把复制网页常见的 HTML 转义分隔符 `&amp;` 还原为 `&`，不修改凭据本身；仍要求含 authkey、游戏归属校验、剔除原分页字段。海外星铁链接仍按 hoyoverse 主机选择 OS 固定入口。

### 3.3 Android 界面

- [MainActivity.GachaLogin.cs](../src/CheckinHub.Android/MainActivity.GachaLogin.cs)：`SupportsDirectLogin` 分支统一渲染整行主按钮，文案固定为「登录直读」，主图标/渐变 Primary 与下方 Secondary 备份按钮同级。保存过登录态时按钮下显示「已登录 · 账号 · UID · 点按直接读取」，切换账号/重新授权仍是次动作；没有登录态时点同一主按钮打开原米游社二维码授权流程。无障碍描述随 0/1/N 个已登录账号说明真正动作。只读网关/内存 authkey/不新增签到账号的边界原样保留。
- [MainActivity.Gacha.cs](../src/CheckinHub.Android/MainActivity.Gacha.cs)：星铁标题下首先渲染整行 Primary「云游戏自动读取」，说明全程在手机内置官方云游戏完成、可能排队、成功后直接显示分析。主按钮下面是次级「改用粘贴链接」；只有用户展开后或云窗回退时，才渲染 AppendGachaRecordLinkInput 与「读取到本机」。UIGF/SRGF 备份、长期导出仍保留。原神/绝区零以整行「登录直读」为主；鸣潮以官方云工具页为主，手动输入始终作为兜底。
- [MainActivity.GachaGuide.cs](../src/CheckinHub.Android/MainActivity.GachaGuide.cs)：星铁教程改为「星铁云游戏 · 手机自动读取步骤」，四步为点主按钮→在内置官方云游戏登录→打开一次任意卡池「查看详情/历史记录」→等待自动读取六池并显示分析。明确不需要电脑或复制网址；官方可能排队；默认不保留网页登录，保留开关两游戏共用；读不到时可重新加载、改用粘贴链接或导入备份。
- 保存/读取成功自动切结果滚顶、失败/取消留读取并保留本机的双分页规则不变。

## 4. 验证与限制

- 离线回归：dotnet run --project tests/CheckinHub.Tests -c Release --no-restore → **213 passed / 0 failed**（后续同候选加入 Round23 三组「去微信查询」交接回归）。新增 [Round22LaunchCenterHsrCloudTests.cs](../tests/CheckinHub.Tests/Round22LaunchCenterHsrCloudTests.cs) 六组，覆盖启动整组标志居中、官方云入口判定、真实请求形态与凭据字符保留、错误主机/路径/游戏/分页/格式拒绝、Android 自动接线、隐私清理。原 [Round21HsrGachaTests.cs](../tests/CheckinHub.Tests/Round21HsrGachaTests.cs) 七组继续覆盖：
  1. 六池目录/标签/保底、普通与联动官方路径、URL 由固定基址和客户端参数构成；
  2. literal `+`、`%2B`、`&amp;`、Base64 填充、旧分页剔除、CN/OS 选择、跨游戏拒绝；
  3. 严格解析正常/合法空/非零/缺 data/list/逐项坏字段/跨账号混入/重复ID/后一条坏行整页丢弃/陈旧游标；
  4. 真实 `HttpClient` 对本机 loopback 模拟官方服务：按11→12→1→2→21→22逐池 GET，真实路径分别为 getGachaLog/getLdGachaLog，20条分页 end_id 链、原始 authkey 线上编码、26条记录映射；
  5. GachaService 真实落盘：首次六池保存，重复按ID去重零新增，新联动光锥只追加1条且旧记录/其它池完整；
  6. 单池失败、畸形应答、全空、过期授权：部分保留但不标完整、重试补齐、畸形后撤销完整证明不清旧数据、Empty/过期不创建假记录或完整标记；另测登录按钮/HSR 主入口/教程接线。
- 旧 Round9/10/11/12/18/19/21 的相关 UI、教程、启动绘制与入口断言已随新行为更新，其余既有回归保留。**213 passed** 是后续 Round23 追加后的当前全套结果；210 为加交接按钮前的阶段值。
- 强制完整 Release：dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -f net10.0-android --no-restore --no-incremental -v:minimal → **0 errors / 137 warnings**，与上一候选相同；新 HsrCloudCapture.cs、MainActivity.HsrCloud.cs、LaunchView.cs 改动无新增编译或平台分析器警告。Release 链接后的 arm64/x64 Android/Core 程序集确认保留 StartHsrCloudImport、HsrCloudCapturePolicy、云游戏自动读取、FetchHsrAsync、HsrGachaProtocol 等。
- 最终本地候选 [CheckinHub-3.4.apk](../build/wuwa-v34/CheckinHub-3.4.apk)：**25,224,414 bytes**，SHA-256 62e67b246b750a0aeecb28f77452ece773c15aa63b9ae62a8e44101e8bb30c16。apksigner Verifies：v2/v3 true，证书 DN CN=CheckinHub, O=Read-More-Books, C=CN，证书 SHA-256 7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4；zipalign -c4 EXIT0；aapt2 com.checkinhub.app versionCode40 / versionName3.4；ZIP805项 CRC 无坏，523个 WebP 与资产逐一一致。此前 25,208,030 bytes / 160cd23a… 和 25,199,838 bytes / 07fe6fb3… 都是未发布的中间构建。

### 没有验证/没有伪装成已完成的部分

- **没有真实米哈游账号、真机或模拟器**。没有向官方接口带真实 authkey 发过请求，也没有实际看到云星铁登录、排队、跃迁历史请求、联动池真实响应；成功/失败由离线 fixture、源码接线和 loopback mock 证明。公开 HoYoGet 当前实现称该云游戏路线可在 Android WebView 使用，这不等于本应用最终云窗已在你的设备验收。
- **星铁仍然不能只靠应用已保存的米游社 stoken 自动读取**。界面没有这个假按钮；现在提供的是手机内官方云游戏获取，须由用户在官方页面登录并打开历史，不能省掉官方登录/排队。没有实现 ADB/Shizuku/Root、抓包代理或第三方代取服务；云页面不可用、地区限制或官方改版时仍会明确失败，可回退官方链接或备份。
- 联动角色池 21 不计算普通 UP/歪池率，只统计真实抽数、星级、金数、垫抽等不依赖 UP 判定的指标；不要把它与普通角色活动池的 50/50 混为一谈。
- 六池之外的新活动（如4.6社区 issue 提到的「星际潮玩」抽取活动走另一条盲盒/抽取记录接口，返回字段与普通/联动跃迁不同）不属于本次六类跃迁；本应用不会把它伪装为标准光锥/角色跃迁，也没有声称支持该活动。后续若需要，应单独研究协议与数据结构。
- 真机上的新按钮尺寸、官方云游戏在 Android WebView 的登录/排队/横屏渲染、游戏内历史操作是否触发可被旁听的请求、授权后六池真实返回/弱网/限频、TalkBack、不同字体缩放和覆盖升级均未实测；发布前必须在设备上补验。

## 5. 发布前返工：像鸣潮一样在手机内自动读取星铁（最终实现）

### 5.1 用户路径

1. 抽卡记录 → 顶部选「星铁」→ 读取页点整行 Primary「云游戏自动读取」。
2. 应用打开原生全屏云窗：载入固定官方入口 https://sr.mihoyo.com/cloud/#/ ，临时切到横屏并沉浸式显示，保留紧凑标题、登录保留开关、关闭、重新加载、改用粘贴链接与状态栏；WebView 占主体。
3. 用户只在米哈游官方页面完成扫码/短信/密码、排队、进入云游戏，然后在任意跃迁卡池打开「查看详情」→「历史记录」标签。若数秒后云窗还没开始，按公开文档的常见经验在历史里向下翻到第2～3页，或切换一次卡池标签，新的官方请求会再次触发旁听；状态栏与内置提示都会告诉用户这一步。应用不读取/不保存账号密码、验证码、登录二维码、stoken 或官方页面内容。
4. MainActivity.HsrCloud.CloudWebClient.ShouldInterceptRequest 只读旁听请求 URL。命中严格白名单后保存一份仅内存的 HsrCloudCapture；回调始终返回 null，让 WebView 正常加载，不改请求头/体、不伪造响应、不注入 JS 自动点游戏、不复制到剪贴板、不打印 URL。
5. 主线程停止加载并隐藏 WebView，显示「已取得官方跃迁授权，正在读取六类卡池…」，把临时 GachaLinkInfo 交给既有 RunGachaFetchAsync("hsr", … FetchWithLinkAsync)。真实六池进度同步显示在云窗。
6. 读取/合并结束后自动关闭并销毁 WebView。只有共享 runner 收到 GachaFetchState.Ok 才切「记录与分析」；部分失败、过期、空、断网留在读取页说明原因，本机旧记录不动。取消读取不显示成功。

### 5.2 新文件与安全边界

- 新 [HsrCloudCapture.cs](../src/CheckinHub.Core/Services/HsrCloudCapture.cs)：纯 Core、无 Android/网络依赖。EntryUrl 固定官方云游戏入口；IsOfficialCloudUrl 精确检查 HTTPS/默认端口/无 userinfo/sr.mihoyo.com/cloud。TryCapture 只接受 HTTPS、默认端口、无 userinfo、主机精确 public-operation-hkrpg.mihoyo.com，路径精确普通 .../api/getGachaLog 或联动 .../api/getLdGachaLog；必须 game_biz=hkrpg_cn、region=prod_gf_cn、数字型 authkey_ver/sign_type、完整长度 authkey；拒绝控制字符/空白、未知主机/端口/路径、海外服/其他游戏、重复冲突字段、畸形编码、片段等。字面 + 保留为 Base64 字符；解码后交给既有解析器再次核对 authkey/游戏/区服/CN。ToString() redacted；不返回可复制的原始 URL 给 UI。
- 新 [MainActivity.HsrCloud.cs](../src/CheckinHub.Android/MainActivity.HsrCloud.cs)：HsrCloudImportSession 独立原生 Dialog；WebView 仅 JS/DOM/数据库与官方登录必需的 Cookie（含第三方）；普通移动 Chrome UA 提升官方云页面兼容。网络回调只在内存 CAS 一次；自动接入真实读取，不将捕获状态或任何错误伪造成 Ok/结果页。
- [MainActivity.cs](../src/CheckinHub.Android/MainActivity.cs)：云窗打开期间临时强制 SensorLandscape 与沉浸式，OnConfigurationChanged 在会话存在时跳过业务壳 Recreate，避免登录/排队中的 WebView 被销毁；OnDestroy 释放会话并取消抓取，关闭时恢复系统栏/方向。
- **登录保留共用**：WebView Cookie/WebStorage 属于整个应用，所以鸣潮与星铁共用布尔偏好 wuwa_cloud_keep_login（保留旧键名以兼容同候选前序测试/行为），两处复选框都说明「两游戏共用·默认关闭」。默认打开/关闭时清理系统 WebView 存储；仅用户主动勾选时在关闭时 Flush。清除按钮会清除共用网页登录但绝不动本机抽卡记录。除该布尔外不持久化授权/URL/cookie/密码。
- [MainActivity.Gacha.cs](../src/CheckinHub.Android/MainActivity.Gacha.cs)：星铁主按钮只调用 StartHsrCloudImport()；手动链接框从原先常驻改为显式次级兜底，保留官方链接协议作为云服务不可用时的人工路线。备份与既有长期档案在云读取成功后照常可用。

### 5.3 验证与未验证的界线

- Round22 六组：启动几何断言（共享纸底比例常量、实际字体墨迹测量、整组上下等距、旧硬编码偏移移除）；普通/联动官方请求接受、literal+/%2B/%2F 保留、临时 capture redacted；30余种错误输入拒绝；云入口精确匹配；Android 主入口/只读回调/自动真实读取/无剪贴板/无日志/无响应伪造/无自行标成功；默认不保留、共用开关、取消清理、销毁释放。
- 最终 RESULT passed=210 failed=0；Release 0 errors / 137 warnings，新文件无警告。APK 签名/对齐/ZIP/版本见上；最终产物是 [CheckinHub-3.4.apk](../build/wuwa-v34/CheckinHub-3.4.apk)，不是任何中间哈希。
- **未实测**：官方云页面在目标手机 WebView 的实际可登录性、排队时长与横屏/软键盘体验；真实请求是否一定能在 ShouldInterceptRequest 看到（公开实现采用同一机制）、真实授权六池返回、弱网/限频/官方页面改版。静态接线、公开路线与离线协议测试不能代替真机，不声称已用真实账号验通。云窗失败会明确告知，不造假记录。
