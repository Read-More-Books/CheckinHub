# CheckinHub Android v3.2 发布说明 · 刷新有边界，重试有分寸

**版本判定：中改／功能迭代，按[版本递增规则](versioning.md)记 v3.1 → v3.2（次版本 +0.1，修订位清零），Android versionCode 固定 35→36。** 本次横跨提醒与后台 Worker、资源与战绩两套缓存、账号登录校验、签到重试和界面失败文案，属于有明确用户可感行为与兼容变化的实质改进；没有换代视觉语言或重做主要信息架构，不到 +1 的大改档。自动签到仍默认关闭。详见 [米游社 1034 风控研究与验收方案](mihoyo-1034-risk-control-research.md)。

| 项目 | v3.2 |
| --- | --- |
| 适用平台 | Android 7.0+（minSdk 24）/ target、compile 36 |
| 显示版本 / versionCode | **3.2 / 36** |
| 归档 | `CheckinHub-3.2.apk`，**22,729,437 bytes**（约 21.68 MiB；比 v3.1 多 57,344 bytes） |
| APK SHA-256 | `5740598b8fd67368c4cd92bfcff073a1710b400239ba3f250214f42d266b769e` |
| 完整性清单 | `CheckinHub-update.json`，216 bytes，SHA-256 `461b1a38989f15ae234ef0d2303b903c0584718c896626f84efba31a96cb584c` |
| 清单绑定 | schema 1 / version 3.2 / tag v3.2 / versionCode 36 / apk CheckinHub-3.2.apk / size 22729437 / 上列 SHA-256 |
| 签名 | 同包名 `com.checkinhub.app`、同一把 `release.keystore` 正式证书，v2/v3；证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4` |

## 1. 默认更安静：后台刷新和提醒显式开启

- **后台刷新默认关闭；满体提醒、活动到期提醒也默认关闭。** 用户主动打开任一提醒时，应用才一并把「后台刷新」置为开启并重排任务；状态栏明确告知。若只手动打开后台刷新但未开启任何提醒，界面会提示还需开启提醒才会周期运行。
- **已有安装一次性迁移。** 旧版 true 可能是内置默认值而非用户选择，不能把它当授权。升级后首次启动／系统重排会把后台刷新、满体提醒、活动到期提醒和已删除的回前台开关一次置回关闭，清掉旧调度间隔标记并取消旧版可能留下的唯一周期 WorkManager 任务。**需要用提醒的用户要自己重新打开一次**；之后主动选择的值不会被覆盖。
- **后台只查已勾选账号与已勾选角色。** 范围选择器跳过没有任何勾选角色的账号，传给适配器的账号副本仅含已勾选角色；网易大神是账号级绑定接口，不能按角色过滤且不提供这里的体力便笺，自动范围不含它。凭据／元数据仍与已加载账号共享，使正常的会话续期和设备标识回写有效；原角色勾选列表不改。启动的资源刷新同样只针对已选角色，且必须当前页真的展示资源／活动。
- **自动签到默认关闭不变。** 仅用户显式开启才在启动时处理已勾选的未完成账号。开启自动签到也先排除处于冷却的账号，校验失败写入冷却后再次过滤，绝不因重试逻辑绕过。

## 2. 分账号记住上次成功和失败；冷却账号直接跳过

非敏感记录保存在应用私有目录 `data/refresh-health.json`，按账号保存：最近尝试、最近成功及其阶段、资源与战绩各自独立成功时间、最近失败时间／类型／阶段／简短原因、验证/登录冷却截止时间。只存分类和错误摘要，不存 Cookie、Token、请求头、签名或指纹原值；文件损坏回退空记录，不破坏账号数据；删除账号同时清理其记录。

| 失败类型 | 典型证据 | 后台策略 |
| --- | --- | --- |
| **网络失败** `Network` | socket、DNS、连接、超时等瞬时故障 | 记失败但**不进入平台冷却**；后台仍受周期、系统退避与用户开关约束 |
| **平台要求验证／频率限制** `PlatformVerificationOrRateLimit` | retcode 1034/10035/5003/10041、要求人机／安全验证、明确的访问/操作频繁或限流 | 保守本地冷却 **6 小时**；后台 Worker 与启动自动签到直接跳过 |
| **登录失效** `LoginExpired` | AuthExpired、登录过期、缺少 Token | 本地冷却 **12 小时**；后台跳过，需重新登录 |
| **其他读取失败** | 平台未开启便笺、无法识别但非网络/验证的错误 | 记录，不冒充网络或安全验证 |

冷却时长是**本软件的保守退避，不是平台承诺的解封时间或官方阈值**。手动登录校验／资源／战绩成功只清除对应阶段的失败记录，资源成功不会“洗新”战绩或签到状态；以官方 App 实际结果为准。部分实时数据成功但便笺仍要求验证时，既收获真实可用数据，也保留平台挑战与冷却，不用“有活动日历”掩盖失败。

底部 Worker 只对数个通过范围选择且未被健康记录冷却的账号调用查询，拿回后先写健康记录再决定通知；验证/登录冷却时它领到的查询清单为空，**零信息接口请求**，不是先查完再过滤显示。后台与启动使用同一规则。

## 3. 资源与战绩独立缓存、独立手动刷新

- **删除资源成功后的自动连锁。** 原流程在资源刷新完成块无条件启动战绩查询；现在资源只写资源的成功时间、刷新自己的面板，绝不再启动战绩。签到收尾也不自动重拉资源或战绩。
- **删除回前台自动刷新。** 生命周期里不再保留「回前台自动刷新」开关和策略：`OnResume` 只做提醒调度、通知跳转、权限状态同步及用户另行开启的自动检查更新，不请求资源、战绩或全量校验登录状态。`AutoRefreshOnResume` 只为旧偏好迁移恒返回 false。
- **切页不再暗中联网。** 切换页面只展示已有缓存，不再由 `MaybeAutoRefreshInfo/GameRecords` 补发请求。资源与战绩各有独立「刷新」／重试按钮，各自最后一次成功时间与缓存窗口互不替代。
- **启动只做可见且已选范围。** 「打开 App 自动刷新」默认仍可按用户设置工作，但总览／卡池页只取所有已勾选角色，社区页只取该社区已勾选角色，设置／记录／抽卡页没有可见资源面板就不发资源请求。检查每个账号自己的资源成功时间：有效期内且未过期的账号不重取；冷却中的跳过；一次只允许一个读取在飞，忙碌时重复点击直接忽略，不再排队补发第二次。启动不再无条件并行校验全部账号：只有用户显式开启自动签到时才校验将被签到的已勾选、未完成、未冷却账号；普通启动的可见资源读取成功会如实恢复该账号已登录状态，不夸大未读取账号的状态。
- **抓取实现仍可用与数据真实。** 选择范围克隆只限制传给提供方的 Roles，不制造假角色、0 或成功。网络失败仍可按用户手动或后续周期再试；平台验证/限流不会自动循环。

## 4. 不会自动弹人机验证；到官方 App 完成，回来只手动重试一次

- **便笺验证默认不交互。** MiHoYoAdapter 新增 `AllowInteractiveNoteVerification = false`，Android 明确保持 false；首笔 1034/10035 在复用缓存挑战、创建验证或弹 WebView 之前直接返回未完成证据。登录时用户主动点的官方滑块仍保留，不受本条影响。旧的便笺交互分支保留给历史适配器测试，生产不启用。
- **直接或上游熔断都进持久冷却。** 签到结果新增 `UpstreamVerificationBlocked`：第一项实际挨拦截是 RequiresVerification；后续“未自动尝试”只是被同一验证事件保护性跳过，不改写成成功也不冒充它自己失败。记录器同时识别成功、验证/限流、登录失效、网络和其他。手动成功可清同阶段冷却，否则持续到保守到期且后台仍遵守最新状态。
- **人工接管而非重试机器。** 对冷却中的单账号点「签到这个账号」，不再直接发请求，而是解释“自动任务已暂停”；用户选择「已到官方 App 处理，重试一次」后才允许一次该账号的人工尝试，再次拦截则重新进冷却。批量入口跳过冷却账号并报告跳过数量。「重试普通失败项」只包含普通失败账号，验证/限流及因上游熔断未提交的账号不进重试 ID；结果里只有风险待办时不显示重试按钮。资源/战绩的手动刷新是用户单次主动操作，不会自动排程，也不存在无限循环。

## 5. 已确认今天完成，不再被连点重复写

- 手动签到入口统一经过启动前检查：`TodayCheckinStore.IsAccountCompletedToday` 确认为今日完成的账号先弹明确提示，说明服务端已确认、重复不会增加今日奖励并可能增加频率限制/安全验证。**负向默认动作是「跳过，不重新签到」**；混合账号默认只签其余未完成账号。只有用户看清提示后主选「仍要重新签到已完成项」才发起一次显式操作，仍受账号运行租约保护。取消也保留跳过状态。自动启动在更早的 due 过滤与运行入口双重排除完成账号，程序内部不会弹该提示或替代用户选择。
- 全局按钮仍可在全部完成时显示「重新签到」，但它现在只是进入确认的入口，不等于直接写入。已有确认成功结果保留，不为了刷新视觉再写一次。签到结果只用服务端确认记成功；完成项奖励不因其他项验证失败被撤销。

## 6. 界面：网络失败与平台要求验证/频率限制分开

- **资源、活动、战绩和账号卡**都使用集中分类文案：网络失败显示「网络失败：请求超时，请稍后刷新／可稍后手动重试」，平台挑战显示「平台要求安全验证或触发频率限制。请主动到官方 App 完成后，回来只手动重试一次；自动刷新已暂停」，登录失效另列并引导重新登录。「便笺未开启」保留具体配置指引，不冒充验证码。旧的通用 `UserCopy.Error` 仍作为兼容的普通文案转换层和测试接口，不删除旧调用契约。
- **账号卡新增健康摘要**：上次成功时间与阶段（资源与活动／战绩／登录状态／签到）、最近失败类型和时间；处于冷却时显示截止时刻与官方 App/重新登录动作，使用 Warning 色。不是只靠颜色，有完整文字。
- **签到结果行**继续保留已验证的标签文字，同时区分「未完成 · 网络失败」「未完成 · 平台验证 / 限流」「未提交 · 验证保护」「未完成 · 待安全验证」；直接验证和未提交用 Warning，普通网络/其他失败 Danger。米游社 1034/10035 的旧“应用内刷新会弹层，请回应用验证”引导已替换为官方 App 人工处理与新冷却策略。

## 7. 文件地图

| 范围 | 主要文件 |
| --- | --- |
| 健康分类/账本/原子存储 | [RefreshHealth.cs](../src/CheckinHub.Core/Services/RefreshHealth.cs) |
| 已选账号角色范围 | [AccountRefreshScope.cs](../src/CheckinHub.Core/Services/AccountRefreshScope.cs) |
| 上游未提交/通知证据 | [Models.cs](../src/CheckinHub.Core/Models/Models.cs)、[MiHoYoAdapter.cs](../src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs) |
| 默认值、迁移、显式开启 | [ReminderPrefs.cs](../src/CheckinHub.Android/Platform/ReminderPrefs.cs)、[StaminaReminderScheduler.cs](../src/CheckinHub.Android/Platform/StaminaReminderScheduler.cs)、[StaminaReminderWorker.cs](../src/CheckinHub.Android/Platform/StaminaReminderWorker.cs)、[MainActivity.Stamina.cs](../src/CheckinHub.Android/MainActivity.Stamina.cs) |
| 启动/生命周期/资源/战绩/签到 | [MainActivity.cs](../src/CheckinHub.Android/MainActivity.cs)、[MainActivity.Info.cs](../src/CheckinHub.Android/MainActivity.Info.cs)、[MainActivity.GameRecords.cs](../src/CheckinHub.Android/MainActivity.GameRecords.cs)、[MainActivity.Checkin.cs](../src/CheckinHub.Android/MainActivity.Checkin.cs) |
| 分类型界面、账号健康行 | [MainActivity.RefreshUi.cs](../src/CheckinHub.Android/MainActivity.RefreshUi.cs)、[MainActivity.Accounts.cs](../src/CheckinHub.Android/MainActivity.Accounts.cs) |
| 新回归 | [Round17RefreshSafetyTests.cs](../tests/CheckinHub.Tests/Round17RefreshSafetyTests.cs) |

## 8. 验证、边界与发布回执

- **离线测试**：`dotnet run --project tests/CheckinHub.Tests -c Release --no-restore` → **RESULT passed=175 failed=0**。保留 v3.1 的 167 项并更新当前版本基线；新增 Round17 八组：失败分类、账号健康/冷却与部分成功、独立缓存/阶段清除、账本重启与坏文件/脱敏、已选范围、Android 默认与 Worker 接线、无自动链式/弹验证、重签与冷却人工重试。测试是 Core 行为与 Android 源码接线契约，不是仪器化点击测试。
- **Android Release**：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -f net10.0-android --no-restore -v:minimal` → **0 errors / 128 warnings**，成功产出签名 APK。初稿编译出现过限定的 `Android.App/Content` 命名空间歧义，改为 `global::` 后重跑通过。
- **APK**：`dist/android/CheckinHub-3.2.apk` 是构建的 Signed APK 逐字节归档；大小与 SHA-256 如上。zip 800 条目 CRC 检查无坏项；519 个官方 `assets/gacha-items/*.webp` 仍在、旧四枚手绘游戏资源不存在。`apksigner verify --verbose --print-certs` → Verifies；v2/v3 true、同正式证书。`zipalign -c -v 4` → Verification successful；`aapt2 dump badging` → `com.checkinhub.app` versionCode 36 / versionName 3.2 / minSdk 24 / target 36 / arm64-v8a、x86_64。
- **清单**：216 bytes，schema 1，逐项绑定 version 3.2 / tag v3.2 / versionCode 36 / apk / size / sha256。最终源码提交、tag、双端 Release 与公开回下载的实据记录在下节。
- **未真机／模拟器验收**：本环境 `adb devices` 无设备。没有实际运行 Android 点击路径、系统工作管理器在具体厂商 ROM 的调度、通知显示、跨升级迁移后的 SharedPreferences 实机状态、真实服务端对 1034 冷却是否在官方 App 操作后解除，或应用内从任何旧版升级安装成功的证据。验证只到离线状态模型、源码接线、Release 编译、签名/对齐/哈希/匿名下载；真机上的触摸、对话框、字体/布局、后台耗电与文件持久性需用户确认。冷却不保证解除平台风控，也不把源码头信息当作对风控原因的最终定论。

## 9. 发布回执（2026-12-26 实读）

- **源码与标签**：功能提交 `23ff671611e377afa15fe7334f890e41496e9d07`（`feat(android): v3.2 bounded refresh, per-account health and safer retries`）已推送 GitHub `main` 与 Gitee `master`。annotated tag `v3.2` 的对象为 **`fcce1d08c2d4aead46df5ff50f87e8b83f40e486`**，解引用指向上述功能提交，并已推两端。回执本身另以 docs 提交追加、不移动 tag；归档 APK 来自该功能提交的最终源码，随后只追加发布证据，没有再改代码或 APK。
- **Gitee 主源**：Release **1520128**，名称「CheckinHub v3.2 · 刷新有边界，重试有分寸」，tag `v3.2`，非预发行；经认证的 `/repos/whyatt/checkin-hub/releases/latest` HTTP 200 返回同一 id/tag，创建时间 `2026-12-26T21:14:04+08:00`，目标为功能提交 `23ff6716…`。上传回执：APK 附件 **4374060** / `CheckinHub-3.2.apk` / **22,729,437 bytes**，清单附件 **4374062** / `CheckinHub-update.json` / **216 bytes**。公开地址：[发行版 v3.2](https://gitee.com/whyatt/checkin-hub/releases/tag/v3.2) · [APK 直链](https://gitee.com/whyatt/checkin-hub/releases/download/v3.2/CheckinHub-3.2.apk) · [清单直链](https://gitee.com/whyatt/checkin-hub/releases/download/v3.2/CheckinHub-update.json)。
- **Gitee 公开回验**：本次最终检查中，Gitee **免认证 API** `/releases/latest` 多次返回 HTTP 403（限流侧），所以不把匿名 API 记作成功。改用无登录公开页 `https://gitee.com/whyatt/checkin-hub/releases/latest`：HTTP **302** 到 `/releases/tag/v3.2`，跟随后的公开页 HTTP **200**、最终 URL 为 tag v3.2，页面含 3.2/36、附件名与说明。两个附件不经登录直接下载均为 HTTP 200：APK 最终由 `foruda.gitee.com` 提供，大小/哈希与本地归档逐字节一致；清单同为 HTTP 200，内容见下。
- **GitHub 镜像**：Release **498433103**，node **`RE_kwDOWTPAn84dtXxP`**，tag `v3.2`，非草稿、非预发行并设为 latest，published `2026-12-26T13:16:54Z`；公开地址：[发行版 v3.2](https://github.com/Read-More-Books/CheckinHub/releases/tag/v3.2)。APK asset **946556368** / **22,729,437 bytes** / state `uploaded` / API digest `sha256:5740598b8fd67368c4cd92bfcff073a1710b400239ba3f250214f42d266b769e`；清单 asset **946556366** / **216 bytes** / state `uploaded` / digest `sha256:461b1a38989f15ae234ef0d2303b903c0584718c896626f84efba31a96cb584c`。免认证 GitHub API `/releases/latest` 返回同一 release/id/tag，两个 asset 大小与 digest 如上。
- **回下载实测（非认证、本机桌面单次）**：Gitee APK HTTP 200、**22,729,437 bytes**、SHA-256 **`5740598b8fd67368c4cd92bfcff073a1710b400239ba3f250214f42d266b769e`**，TTFB **1.064502 s**、总 **11.741364 s**、约 **1,935,843 B/s**；GitHub APK HTTP 200、同大小同 SHA-256，TTFB **3.156652 s**、总 **12.270042 s**、约 **1,852,434 B/s**（GitHub 首次 DNS 失败后重试；耗时只记成功请求，非手机网络承诺）。两端回下载与原 `dist/android/CheckinHub-3.2.apk` **逐字节一致**。两端清单均 HTTP 200、**216 bytes**、SHA-256 **`461b1a38989f15ae234ef0d2303b903c0584718c896626f84efba31a96cb584c`**，与本地 `dist/android/CheckinHub-update.json` 逐字节一致；Gitee TTFB 1.003489 s / 总1.003693 s，GitHub TTFB 2.848471 s / 总3.581139 s。
- **清单与产物绑定**：读回的两端清单均为 schema 1 / version `3.2` / tag `v3.2` / versionCode **36** / apk `CheckinHub-3.2.apk` / size **22729437** / 上列最终 APK SHA-256，绑定为真。归档与构建 Signed APK 哈希一致；最终 APK 重新通过 apksigner（Verifies；v2/v3 true；同一证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`）、zipalign 4 字节校验（Verification successful）、aapt2（包名 `com.checkinhub.app`、versionCode 36、versionName 3.2、minSdk 24、target/compile 36、arm64-v8a＋x86_64）；800 个 zip 条目 CRC 无坏项、519 个官方 WebP 在包。
- **测试与构建最终证据**：最终源码（含冷启动时持久成功时间不能压掉内存快照缺失抓取的保护及回归断言）重跑离线测试 **175 passed / 0 failed**，日志 `build/r32-tests-final2.log`；最终 Release 重跑 **0 errors / 128 warnings**，日志 `build/r32-android-release-final.log`，产物大小仍为22,729,437 bytes，但最终哈希以上列为准（预热修复前中间包的摘要全部作废，不再用于清单、页面或下载）。最终签名/对齐/版本日志为 `build/r32-apksigner-final.log`、`build/r32-zipalign-final.log`、`build/r32-badging-final.txt`；公开下载回验摘要见 `build/r32-anonymous-verify.log`。
- **未验证边界不因发布改变**：没有真机或模拟器，未实际点按重签/冷却对话框、观察各厂商 ROM 后台调度/通知、跨版本迁移后的落盘状态、应用内升级安装或真实米游社风控在官方 App 操作后是否解除；6/12 小时是软件保守本地退避，不保证解封。发布回验仅证明双端分发、字节完整性、版本/清单一致与桌面可读公开结果。真机验收清单见[安装指引](android-install-guide.md)。
