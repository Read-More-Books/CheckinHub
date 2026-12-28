## 3.6.01（versionCode 44）— 正式发布：自动检查更新首次开启修复 · 战绩头像光学对齐

**小改／修订 +0.01：v3.6 → v3.6.01，versionCode 43→44。** ① 自动检查更新此前新开启后永远不工作：v3.2 迁移后开关默认关闭，用户首次打开只写 auto_update=true，成功与尝试时间戳都为 0；旧 IsAutoUpdateCheckDue 把「两者均 ≤0」当首次启动返回 false，且返回发生在写任何时间戳之前，于是冷启动/回前台永远跳过，只有手动检查才可能种下时间戳。发布源实测正常（Gitee API HTTP 200 返回 v3.6，Core 解析器对当前 3.5.01 能识别更新 3.6，当前 3.6 为已最新），缺陷在客户端调度。现由 Core UpdateSchedule.IsDue 判定：仅显式开启的路径会询问，从未检查即到期；开启开关保存后立即检查一次；冷启动/回前台照常到期检查；保留 12 小时成功缓存、服务端限流窗口、失败 6/12/24 小时退避；手动检查始终放行；系统时钟回拨产生的未来成功/尝试标记按无效处理。② 战绩头像可见左缘：上一版 64→71dp 只对齐了文字，头像位图本身没有动；GameIconView 默认透明内缩 s×3/64（48dp 时 2.25dp），布局虽从 12dp 起而可见头像从 14.25dp 起，仍比同卡深渊标题/进度条的 12dp 网格靠右。现在仅战绩身份头像传 flushToBounds:true，位图满幅 48dp 绘制、圆角保持 15/64、描边内移半线宽；可见左缘回到 12dp，标题与账号/上次读取/错误/警告仍共用 12+48+11=71dp 文字列，其它游戏图标保持原绘制。正式包 CheckinHub-3.6.01.apk：25314526 bytes，SHA-256 db4d1814f0ad002b9eedb2964c3a5505dfe17ddd227088e682d15520cd2d8c01；离线回归 233 passed/0 failed（新增 R40 三组）；Release 0 errors/139 warnings；无真机/真实账号验收，详见 [3.6.01 发布说明](docs/release-notes-3.6.01.md)。

## 3.6（versionCode 43）— 正式发布：账号请求纪律、风控熔断与可续读抽卡预算

**中改／功能迭代 +0.1：v3.5.01 → v3.6，versionCode 42→43。** ① 启动自动签到删除单独的登录态预校验，直接执行一次签到业务；今日已完成、手动标记完成、冷却/平台限制中的账号在候选与运行器两道守卫零请求跳过；新增进程内账号级互斥闸门，校验、签到、资源、战绩与后台提醒同账号不再并发。② 校验/签到结果带结构化失败类型：风控/限流优先于登录文案，1034/10035/-110/频繁/403/429 等进入「平台限制 · 自动任务已暂停」而不是「登录已过期」；米游社、库街区、森空岛、网易大神遇到风控/限流/凭据失效立即停止后续角色、池或奖励批次，不自动刷新凭据重放；抽卡传输层不再自动重试，风控/限流只发一次并停止剩余卡池。③ 冷启动本地优先显示「上次确认在线 · 时间/凭据已保存 · 尚未联网确认」，风控条主操作改为「今天已手动签到，不再提示」，只标记今天、收起提示、切换状态，不发送请求、不探测登录、不伪造服务端成功；「知道了」只收起且暂停不变。④ 抽卡默认降速：原神/绝区零/星铁页间1秒、池间1.5秒，鸣潮逐池1.2秒；每次手动同步默认最多100次请求，到上限显示未完整并保留非敏感断点（UID/池/页/end_id），同一账号下次手动续读，成功清空；其他失败清断点从头补齐。⑤ 米游社已有本地或历史服务端 deviceFp 作为唯一权威值，Cookie 换取、校验、签到、资源、战绩全部沿用，不再被便签路径覆盖；新账号无指纹时才申请一次或本地兜底，不轮换已有指纹、不借用游戏客户端标识。正式包 CheckinHub-3.6.apk：25,314,526 bytes，SHA-256 2761ed62c2af3f876add74a6bb56e5e071cf843adc750d99f7fd52dfe6b0e6ce；离线回归 230 passed/0 failed；Release 0 errors/139 warnings；无真机/真实账号验收，详见 [3.6 发布说明](docs/release-notes-3.6.md)。

## 3.5.01（versionCode 42）— 正式发布：深渊与战绩文字列对齐 · 默认冷启动不联网校验

**小改／修订 +0.01：v3.5 → v3.5.01，versionCode 41→42。** ① 深渊与战绩卡片：v1.2 把图标盒从 40dp 放大到 48dp 后，标题起点为 12+48+11=71dp，但账号行、「上次读取」、错误/警告行仍沿用旧的 64dp 缩进，少 7dp 导致视觉不齐；现由同一组尺寸常量计算文字列起点（71dp），标题与全部附属行对齐。② 「打开 App 自动刷新」默认由开启改为关闭：默认冷启动只显示上次读取的本地缓存，不校验登录态、不请求任何游戏平台；只有用户显式开启、手动刷新或开启启动自动签到才联网，减少频繁启动鉴权对平台风控的潜在贡献；已显式开启的用户保留设置，可在 设置 → 刷新 中关闭。正式包 `CheckinHub-3.5.01.apk` 25,289,950 bytes，SHA-256 `ad82fe7ff9f90aeefcdb6f5838bfc4e20ab1b0c1b99e679431b52a7f39df2f01`，versionCode 42 / versionName 3.5.01，v2/v3 同 v3.5 正式证书；离线回归 **222 passed / 0 failed**，Release **0 errors / 136 warnings**。无真机截图复核与真实账号请求量测试。详见 [v3.5.01 发布说明](docs/release-notes-3.5.01.md)。

## 3.5（versionCode 41）— 正式发布：米游社账号密码登录 · 风控知道了/今天已手动签到 · 上次读取时间与可调阈值 · 鸣潮登录重开与 403 归类

**中改／功能迭代 +0.1：v3.4 → v3.5，versionCode 40→41。** 新增米游社官方网页通行证的账号/手机号/邮箱 + 密码登录（RSA、登录专用 DS、官方滑块由用户完成，密码不落盘）；风控提示条与引导弹窗增加「知道了」只收起当前提示且保留暂停，多一个「今天已手动签到」只跳过当天；资源和战绩缓存未刷新时直接显示上次读取的数据与读取时间，超过阈值提示更新，阈值在刷新设置中可调（1/3/6/12/24/48 小时，默认 6 小时）；鸣潮云工具针对官方登录组件约 12 秒初始化超时自行关闭、切短信 App 后系统回收不续接、记录接口 403 被旧逻辑重试 3 次并误报成网络异常分别修复：等待官方 iframe、有界重开、非敏感进行中标记跨启动恢复、403/429 不重试并明确提示、13 池间隔 350→1200ms 等；星铁微信入口改为复制用户给出的 `#小程序://星穹铁道/LISjIvWkaQIFzwg` 口令并打开微信（外部无法直接落地，需微信内粘贴一次）。正式签名 APK `CheckinHub-3.5.apk` 25,289,950 bytes，SHA-256 `019e1b084f81f6ec13dd0850e93069ee850c3e27b78202ff55b97087554d5815`，versionCode 41 / versionName 3.5，apksigner v2/v3 同 v3.4 正式证书；离线回归 **passed=220 failed=0**，Release **0 errors / 136 warnings**。已发布到 Gitee（主源）与 GitHub Releases，更新清单 `docs/update/latest.json` 已更新。无真机/真实账号验收。详见 [v3.5 发布说明](docs/release-notes-3.5.md) 与 [鸣潮修复记录](docs/wuwa-cloud-import.md)。

## 3.4（versionCode 40）— 正式发布：图鉴与双分页 · 星铁诚实导入 · 微信查询入口 · 恢复默认设置

**中改／功能迭代 +0.1，v3.3.01→v3.4（versionCode39→40）。** 图鉴按 resourceId/核验名称重建并审计四游戏；抽卡分读取/分析两页；原神/绝区零登录直读为整行主方法；鸣潮保留云工具确认后追加与 CSV。星铁 AuthKey 实测被普通/联动六池全部拒绝后撤下直读与云游戏入口，改为诚实提示、UIGF/SRGF 多文件预览确认导入和微信官方小程序查询入口（不自动导入）；保留旧历史、分析、导出。设置新增「恢复默认设置」：清全部偏好、壁纸、保留网页登录并取消提醒任务，不删账号与历史。启动整组标志居中。正式包 **25,232,606 bytes / SHA-256 9387e01aa3cd6fa1dc50801a7abe8d4270f32eeefe47c75045f89d9c7368ef06**；最终离线212 passed，强制 Release 0 errors/137 warnings；未真机验收。以下保留发布前历史记录，其中星铁云游戏主入口描述已被真机失败后的清理取代。

## 3.4（versionCode 40）（历史候选记录）— 鸣潮云工具自动获取 · 星铁手机云游戏自动读取 · 启动居中 · 图鉴纠错 · 抽卡双分页（本地候选，未发布）

**中改／功能迭代 +0.1：v3.3.01 → v3.4，versionCode39→40。** 本候选最初新增鸣潮应用内官方工具页登录、自动打开唤取记录、只读旁路捕获、官方逐池查询、预览确认后原子追加，以及本机已确认记录 CSV 导出。后续未发布的同一候选直接并入并更新最终形态：① **启动加载页整组标志居中**：按实际底纸/字体墨迹/信号槽量出整组，上下等距，不再只有徽标位于屏幕中点而文字整体下垂；② **原神/绝区零「登录直读」为整行 Primary 同级主方法**；③ **星铁独立严格六池读取**（11/12/1/2 与联动21/22 分开官方接口、游标分页、校验、去重、失败不假成功），并最终改为与鸣潮同级手机流程：整行 Primary「云游戏自动读取」打开内置官方「云·星穹铁道」，用户只在官方页登录、排队并打开一次跃迁历史；C# 原生 WebView 只读旁听严格白名单官方请求，内存临时授权自动交既有六池读取器，不复制链接、不抓包、不用电脑或第三方代抓；手动链接仅次级兜底，云页面不可用会明确失败。默认不保留网页登录，鸣潮/星铁共用布尔保留开关与清除入口；实际授权不写日志/偏好/文件；④ **鸣潮图鉴严重错图**：旧生成器信 BBS name/contentUrl 错配，重建为 resourceId 优先的 55 角色+56 武器族=111 个 256×256 官方图，旧107个错名资产全部移除；同时全量审计并纠正其他三游戏标题/别名；⑤ **抽卡页拆成互斥「读取记录／记录与分析」**，真实成功/确认保存才自动切结果并滚顶，失败/取消留读取且不动旧记录。最终验证：离线 **213 passed / 0 failed**；强制 Release **0 errors / 137 warnings**；本地签名候选 **25,224,414 bytes**，SHA-256 **62e67b246b750a0aeecb28f77452ece773c15aa63b9ae62a8e44101e8bb30c16**（v2/v3、zipalign、versionCode40/3.4、ZIP805项 CRC、523资产一致）。最后同候选追加星铁页「去微信查询跃迁记录」：仅用户主动点击时打开微信并复制公开名称「崩坏星穹铁道官方」，供自行搜索登录查看；不读取微信数据、不自动导入、不保存凭证、不修改短信登录，不恢复实测被拒绝的星铁直读链。交接只在 Android 层使用官方 launcher intent 与剪贴板，新增包可见性仅限 `com.tencent.mm`，无新增权限；真机微信跳转/剪贴板与小程序入口名尚未验收。未真机/真实账号验收，未上传/未发布/未提交；细节与限制见 [v3.4 候选说明](docs/release-notes-3.4.md)、[星铁读取记录](docs/hsr-gacha-import.md)、[鸣潮实现记录](docs/wuwa-cloud-import.md)。

## 3.3.01（versionCode 39）— 深渊与战绩图标观感修正

**小改／修订 +0.01：v3.3 → v3.3.01，versionCode 38→39。** 其他板块图标已合适，唯独深渊与战绩的手柄宽扁轮廓在28dp时视觉偏小。仅该资源放大为38dp绘制尺度+38dp ImageView，仍居中于原44dp盒中且不裁边；其他图标保持28dp。纯局部视觉修补。新增 R25.1，离线184 passed/0 failed；Release 0 errors/137 warnings；APK22,758,109 bytes SHA-256 5fc9afa59a93edda252dbeae77891c16500ef625a8d2c3f89f0929c629c931fe。无真机，最终栅格需设备确认。详见 [3.3.01 发布说明](docs/release-notes-3.3.01.md)。

## 3.3（versionCode 38）— 自己的背景，明确的边界

**中改／功能迭代：v3.2.01 → v3.3（+0.1），versionCode 固定 37→38。** 详见 [3.3 发布说明](docs/release-notes-3.3.md)。

- **图标与品牌更正**：抽屉/侧栏、轨道和手机抽屉从旧 app_icon 换成由已批准 v5「双签落印」母版重生成的256/32/16 PNG；设置页「Aurora Daymark」与侧栏/抽屉「青笺苔墨」可见页脚统一为应用英文名 **CheckinHub**。
- **纯本地背景**：设置→外观与动效→选择本地静态图片（SAF，PNG/JPEG/WebP，≤24MB，长边≤2560，工作线程降采样与重编码去EXIF/透明）。仅私有 data/appearance/wallpaper.jpg；无网络、无外置存储、不写日志/档案；同签名覆盖更新保留，卸载/清数据才删；可一键恢复默认纸面并删除副本。
- **板块自由度**：新增0–100%板块不透明度（侧栏/轨道、抽屉、底部导航、主要玻璃卡、卡池/抽卡行、日签底板；默认100%保持原样）与0–85%背景柔化（仅自定义背景，0%原图、默认28%纸/夜色罩）。文字、输入、按钮、弹窗保持原色。滑块松手提交，同进程重建只此次返回设置页。
- **风控更醒目、更克制**：任一阶段有活跃平台验证/频率限制冷却时，所有页面主内容顶部常驻朱砂红高对比警示条与醒目标题。明确指导用户打开对应官方 App 自行签到/完成滑块，再回来点「已手动验证，重试一次」；只此positive进入租约保护的原有手动签到，仍被拦截就重新冷却。成功人工签到只清平台标记和冷却，不洗缓存。网络/其它错误/登录失效/10102不冒充风控。不自动弹验证、不循环。
- **抽卡指南**：抽卡记录页为崩铁、鸣潮分别增加可见手把手教程：官方入口与复制完整链接、匹配的字段、应用内粘贴/读取步骤、成功后增量合并及失败排查和隐私提醒。明确崩铁通常约24h且暂不支持登录直读；鸣潮recordId有效期由库洛控制、不套用固定24h；两者都不能把一次性链接变永久自动更新。
- **更新器抗限流**：Gitee匿名API→Gitee直连静态发布清单 docs/update/latest.json→GitHub备用；Core解析强制官方Gitee HTTPS、schema/tag/version/APK名/size/SHA256/清单名；下载仍先验Release完整性清单、APK正式签名。GitHub传输中断单独归因并保留底层消息，全失败给Gitee发行页浏览器入口。旧已装版本需手动装一次v3.3才具备新回退。
- **验证**：RESULT passed=183 failed=0（新增Round18八组）；Release完整构建0 errors /137 warnings；APK 22,758,109 bytes，SHA-256 9207b69602e7d4c63ee07666ba5cc63905ad8f395f3156aac28e67e16145e973；清单216 bytes SHA-256 19240a188d4cedc42c2546ae80ec8a0e6d0e43884e48672067fd187695a48e99；v2/v3同正式证书、zipalign与aapt2 code38/3.3通过，ZIP800项无坏、519 WebP保留。无真机/模拟器：实际图标栅格、滑块与重建、系统选图/EXIF/各ROM透明可读性、真实风控解除和手机更新未实机验证。

## 3.2.01（versionCode 37）— 修复战绩空态“重试”没有读取战绩

**版本判定：小改／修订，v3.2 → v3.2.01（+0.01），versionCode 固定 36→37。** 这是 v3.2 引入的局部接线回归，只影响无战绩快照时的空态重试入口，不新增能力、不改协议或界面体系，取两位修订号。详见 [3.2.01 发布说明](docs/release-notes-3.2.01.md)。

- **症状与根因**：v3.2 改为不再启动／切页自动读战绩，升级后首次进入「深渊与战绩」只有空态。空态行虽有“重试”，但共用的 `BuildInfoNoticeRow` 写死了资源回调 `LoadGameInfoAsync`；点击它只会刷新实时资源，不会调用 `LoadBattleRecordsAsync`，因此深渊与其它终局战绩一直读取不到。这是本机 UI 接线错误，不是米游社战绩接口或解析改动。
- **修复**：`BuildInfoNoticeRow` / `BuildInfoRetryButton` 支持可选的对应动作、进行中文案与在途判断，默认仍是资源刷新；资源／活动调用保持原行为。战绩空态显式调用 `LoadBattleRecordsAsync(force: true)`，显示「正在获取深渊与战绩…」，以 `_battleLoading` 防重复；页头刷新与失败快照重试仍是原来的战绩加载器。没有恢复任何自动战绩刷新或绕过冷却、验证保护。
- **测试与产物**：离线 **175 passed / 0 failed**；新增／更新断言确认战绩加载器三处手动入口、空态自定义回调和资源默认回调。Release **0 errors / 128 warnings**；APK `CheckinHub-3.2.01.apk` **22,733,533 bytes**，SHA-256 `07272622443634b8c0696b149baa3b72341cba6d05733c47067aecfcd8379477`；更新清单 **225 bytes**，SHA-256 `95423b1cf84d56a64c26df1ce4de750ec658f25709044897b4dbc26ba0e75f83`，绑定版本3.2.01 / tag v3.2.01 / versionCode37。apksigner v2/v3 true、同正式证书，zipalign与aapt2通过，zip800项CRC无坏、519 WebP保留。**无真机／模拟器：未在设备上实际点按该空态按钮，修复由源码路径和离线接线断言确认，最终需覆盖安装后验收。**

## 3.2（versionCode 36）— 刷新有边界：默认可选、按账号冷却、独立缓存与安全重签


**版本判定：中改／功能迭代，v3.1 → v3.2（次版本 +0.1），versionCode 固定 35→36。** 横跨提醒 Worker、资源／战绩缓存、登录校验、签到重试和 UI 文案的实质行为与兼容改进，不是局部修补，也未达到视觉体系或信息架构大改。详见 [3.2 发布说明](docs/release-notes-3.2.md)。

- **默认关闭，显式开启**：后台刷新、满体提醒、活动到期提醒默认 false；用户主动开启任一提醒时一并打开后台刷新并明确提示。旧安装一次性迁移关闭后台／提醒并取消旧周期任务，需用户自行重开。自动签到仍默认关闭。启动自动签到的候选与运行前双重过滤冷却账号。
- **只查已选账号与角色**：新增 `AccountRefreshScope.Select`，无已勾选角色的账号不参与，传给适配器的 Roles 仅含已选角色；不修改原勾选，凭据／元数据共享保留正常续期效果；网易账号级绑定不纳入自动范围。后台 Worker 用同一范围。
- **分账号健康与冷却**：私有 `refresh-health.json` 记录最近成功／阶段、资源与战绩独立成功时间、最近失败类型/时间/摘要和冷却。网络失败、平台验证或频率限制、登录失效、其他分开；平台挑战本地冷却 6 小时、登录失效 12 小时（保守退避不是官方解封承诺），后台直接跳过冷却账号，无请求。仅存非敏感摘要，原子写、坏档回退空、删除账号清理。
- **独立缓存、手动刷新**：资源完成不启动战绩，签到完成不自动拉资源或战绩，切页不发请求，删除回前台自动刷新开关与调用。启动自动资源只覆盖当前可见页面的已选角色，按各账号 LastInfoSuccessAt 判断缓存，冷却账号跳过。单次只跑一个读取，重复点击不排队补发。
- **安全重签与人工接管**：今日已确认完成的账号点重签先明确风险提示，默认跳过；混合只签其余；仅用户显式选择仍要重签才继续一次并受账号运行租约保护。冷却账号单签须用户确认已到官方 App 处理后才手动试一次，再拦截重新冷却。`UpstreamVerificationBlocked` 区分因上游验证未提交的行；普通重试不含验证/限流/冷却账号，风险-only结果不显示重试按钮。
- **不自动弹验证**：`AllowInteractiveNoteVerification` 默认 false，Android 显式关闭便笺交互验证，首笔 1034/10035 直接返回，在复用缓存挑战／创建验证之前退出；用户主动登录滑块不受影响。旧消息不再引导回应用内弹层，而引导官方 App 人工处理并仅手动重试一次。
- **分类型显示**：资源、活动、战绩与账号卡分别显示网络失败、平台要求验证／频率限制、登录失效；账号卡显示上次成功时间阶段、最近失败与冷却截止。签到结果行区分「网络失败」「平台验证／限流」「未提交·验证保护」「待安全验证」。
- **验证**：`RESULT passed=175 failed=0`（旧167保留并更新版本基线，新 Round17 八组行为/源码接线）；Release 0 errors /128 warnings 成功。APK **22,729,437 bytes**，SHA-256 `5740598b8fd67368c4cd92bfcff073a1710b400239ba3f250214f42d266b769e`；清单216 bytes SHA-256 `461b1a38989f15ae234ef0d2303b903c0584718c896626f84efba31a96cb584c`，绑定3.2/v3.2/36。apksigner v2/v3同证书、zipalign、aapt2 code36/name3.2通过；zip800项无坏、519 WebP仍在。无真机：实际后台调度、对话框触摸、迁移与平台是否解除挑战未实机验收。

## 3.1（versionCode 35）— A 分段打卡轨、四游戏长期抽卡档案

**版本判定：中改／功能迭代，v3.0 → v3.1（次版本 +0.1），versionCode 固定 34→35。** 两项实质用户能力：选定方向 A 的实时进度轨完整实现；共享抽卡记录模块新增长期备份导出与恢复（含鸣潮离线导入）。未达到全量视觉体系／主要信息架构重做的大改边界；主版本仍只在真正大改时 +1。详见 [3.1 发布说明](docs/release-notes-3.1.md)。

- **A 分段打卡轨**：仅实时信息普通活动/日常/周常进度行，替换5dp原生条。Reward/Finished/Cleared/Accumulation 在真实 `1≤max≤6` 逐格画：未完成空槽有完整描边，完成格填 Accent→Info 渐变并带勾；仅显式 Claimable 提亮并显示既有「可领取」，Claimed 保留勾但降对比。4/4 但 Reward Unknown 不冒充可领。max>6 用12dp连续渐变胶囊，不给假刻度；显式满额可领取/已达成才有柔和终点。
- **不误读其它数值**：Counter 始终连续、不勾不终点，不写「还差／已达标」；QuotaRemaining / RewardChancesRemaining 前N个蓝实色格表示仍可用，0格表示没额度，不用成功绿、不盖完成勾；Unknown/Status/缺分母不画轨道。未改适配器、资源主卡、战绩模式及领奖逻辑。Core纯规则 `ProgressRailPresenter`；自绘 `ProgressRailView` 20/12dp、首次200ms一次性揭示，减少动态/低端机终态，无循环、无点击、整轨一句读屏描述。
- **抽卡记录长期保存更明确**：过期的是官方链接授权，不是已读记录；读取后的记录本来已无TTL写入应用私有 `gacha-records`。本版新增「导出本机抽卡档案（长期备份）」，经系统创建文档选位置导出四游戏、全UID的自有 schema1 JSON（不含 authkey/record_id/URL/Cookie），可跨重装/换机由同一文件恢复。仅快照，不是实时同步：之后的新抽只在下一次官方快照/链接读取后增量出现，不需每天导入。
- **鸣潮离线导入与合并**：鸣潮新增可见的 CheckinHub 抽卡档案导入入口；文件是自有的值快照，不冒充 UIGF4.2，也未改标准解析范围。米游社系按 ID、鸣潮按六元组计数取并集；只增不删、重复幂等、不截断旧数据、不冒用 Complete 完整度。导出/导入写入仅用户明确选择的 URI，无新权限或网络。
- **验证与产物**：**RESULT passed=167 failed=0**（原160保留＋Round16七组状态/导出/恢复/合并/校验回归）；Release **0 errors / 113 warnings**。APK **22,672,093 bytes**，SHA-256 `e9c6ecf383de2b6c2977488d8de55e1daff4a14f23e35c1251730307b162c6da`；216-byte清单 SHA-256 `b4efd7319a9e6f46161562fa1f33a7a32a026a273428d2045f5940442444dd83`，绑定3.1/v3.1/35/size/hash。zipalign、apksigner v2/v3同正式证书、aapt2 versionCode35/name3.1通过；800条目CRC无坏项，519官方WebP保留。无真机/模拟器：分段栅格化与200ms手感、SAF写云盘/重装恢复实际交互仍待设备验收。

## 3.0（versionCode 34）— 青笺苔墨：暖纸水彩视觉、五栏手机导航与真实日签环

**版本判定：大改 / 里程碑，主版本 +1、低位归零：v2.0.01 → v3.0；versionCode 仅固定 33→34。** 跨模块共用色板/卡片/按钮/标题/背景换代，手机主导航从旧通用顶栏与操作 dock 改为页内标题＋常驻五栏；不是 +0.1 的新功能或 +0.01 的局部修饰。功能、数据协议、账号安全不变，未新增依赖/权限。详见 [3.0 发布说明](docs/release-notes-3.0.md) 与 [青笺苔墨设计规范](docs/mossletter-ui-design-v3.0.md)。

- **青笺苔墨主题**：暖米纸 `#F4EFE4`、象牙纸卡 `#FFFDF8`、深青墨 Accent `#0E6F65`、低饱和烟蓝/藕紫/赭金/陶红；深色为近黑松绿与明薄荷。静态 Canvas 纸晕、纸纤维与叶枝，无新增位图、网络或动画。标题用系统衬线，卡片圆角18/16，按钮深青圆角实心；关键色对比度逐对实测，浅色四级小字在纸面≥4.5:1。原生窗口色同步。
- **手机信息架构**：页内衬线大标题＋圆菜单钮/短副标题/内联动作；总览「签到总览」配44dp圆形刷新与深青主按钮，签到中刷新让位给停止。底部常驻象牙纸托盘五栏：总览、卡池、抽卡记录、签到记录、设置；至少54dp高，有淡青选中底、粗体字、短横与当前页无障碍描述。平板保留原侧栏；次级社区页仍从抽屉进入。
- **今日日签 hero**：280dp 高，右侧大环显示真实已落定/总数与百分比，左侧大号数字与日期纸签，底部真实自然周七个日期。六状态均有文案和形态：已完成、未完成、签到中、待签到、无记录、未到；未来不假造完成。环、环心数、左侧数与百分比同步，接入原日印/降级。总览先日签后账号。**仅总览汇总环；原神每日委托等任务明细进度条未改。**
- **抽卡页**：四枚纵向水彩书签依次苔绿/烟蓝/藕紫/胭脂粉，主体仍是46dp随包官方游戏图标；导入44dp与概览62dp官方图不变。六指标柔和 tint 纸卡；最近出金每条独立暖纸卡，官方角色/武器图44dp与池内24dp照旧。月度默认竖向圆角渐变柱（真实 Total/Max、零值不画假柱、★为 TopCount、文字替代），超过6个月展开沿用横向明细。
- **设置**：分类锚点选中项深青实心胶囊＋反色字/图标＋当前分类描述；其余暖纸描边。滚动跳转与全部设置逻辑不变。
- **验证与产物**：离线 **RESULT passed=160 failed=0**（新增 Round15 六组设计/状态契约，旧154保留并更新版本与有意布局基线）；Release **0 errors / 113 warnings**。APK **22,647,517 bytes**，SHA-256 `796187b2be18cd08f9b24c5f16542bb52738511bcfa106da53f0b399bed28c63`；清单216 bytes SHA-256 `5d2fcc5f21c5d5181397abac8ff4fdc8cbe9adb97f63a4803dc4613dcb8d8df0`，绑定3.0/v3.0/34/size/hash。apksigner v2/v3同证书、zipalign/aapt2 code34/name3.0通过；519 WebP仍在、旧四游戏手绘标记不存在。[总览合成预览](docs/design/mossletter-v3.0/preview-overview.png)是参数示意非真机截图。无真机/模拟器；实际字体回退、栅格化、覆盖安装待设备确认。

## 2.0.01（versionCode 33）— 官方出金美术、星铁单池标题与抽卡获取调研

**版本判定：小改 / 修订，+0.01：v2.0 → v2.0.01（两位修订号），versionCode 32→33。** 抽卡记录展示与正确性小范围修复，没有新增需 +0.1 的功能模块。完整证据见 [2.0.01 发布说明](docs/release-notes-2.0.01.md)。

- **519 枚官方最高稀有度角色/武器美术随包离线显示**：四游戏「最近出金」44dp 彩色官方图、池内最近出金 24dp 缩略图；来源为米哈游官方 Wiki（412）与库街区官方 Wiki（107），2026-12-26 取证。原图等比归一最长边 160px WebP，合计 4,276,254 bytes；精确/官方别名匹配，三四星、未知、解码失败回退通用类别符号，不猜图。资产与权限见 [第三方说明](docs/THIRD_PARTY_NOTICES.md)。
- **游戏级标识回归官方图**：抽卡切换/导入/概览用随包官方游戏图标；删除 4 枚手绘近似游戏标记，v2.0 通用语义图标余 43 枚。原 v2.0 发布说明/审阅板保持历史不改写。
- **星铁双名池根因修复**：官方日历把同档独立角色跃迁并入 `A/B` 一条；仅在全部名字各自匹配当期官方 Wiki 单池且具官方域图时拆为独立单名卡，各用对应图与起止时间。缺一段/坏域保留原文，幂等、不串光锥，不按名称猜图。
- **进度条只设计、未改代码**：[三方向对比板](docs/design/progress-v2.0.01/proposal.png)（合成示意非手机截图）与 [提案](docs/progress-indicator-proposal-v2.0.01.md)已交付，推荐 A 分段打卡轨，等待用户确认后再实施。
- **抽卡记录获取网络复核**：星铁可由 PC StarRailWarpExport 导出 UIGF v4.1 后走既有导入，或安卓 HoYoGet Next 捕获临时链接后粘入；鸣潮有 convene-import/GoneTone 等社区日志工具线索。均未在本机实跑，不宣称原生长期直读已解决；UIGF 4.2 仍无鸣潮分区。见 [调研](docs/android-gacha-acquisition-research-2.0.01.md)。
- **构建与验证**：`2.0.01/33`，APK **22,590,173 bytes**，SHA-256 `d8936b2e3551b67948d9f0aee8c52cef15c579f5bef6af7bbf6a9f4ea32883d7`；清单225 bytes SHA-256 `b127323d8749a964cc2039d5dfbd7690c7dc3c4304daec0a24520c53c6c3e37b`（schema1/version/tag/code/apk/size/hash绑定）。离线 **RESULT passed=154 failed=0**（原152更新版本基线 + Round14 2组官方图鉴/本地显示回归）；Release **0 errors / 113 warnings**；APK含519个真实WebP、旧四手绘资源移除；apksigner v2/v3 true同证书、zipalign/aapt2通过。**无真机/模拟器，未实装第三方工具；最终观感与社区获取路线待实测。**

## 2.0（versionCode 32）— 圆角双相图标全量换代；按改动大小递增版本号

**版本判定：大改 / 里程碑，按新规 +1：v1.5 → v2.0（不是惯例 +0.1）。** 完整设计取舍、映射与未真机边界见 [2.0 发布说明](docs/release-notes-2.0.md) · [图标系统与光/暗预览](docs/android-icon-system-v2.0.md) · [第三方许可](docs/THIRD_PARTY_NOTICES.md)。

- **47/47 枚自绘语义图标整体换代**：导航、设置、账号凭据、登录、角色、武器、签到、抽卡、扫描、更新、提醒等全部从旧混搭线稿改为统一的**圆角双相 Rounded Duotone**；24dp/256 网格、实心圆角轮廓、主轮廓 100% + 同色 20% 强调底层。46 枚双相 + `ic_star_filled` 一枚有意纯实心；全白填充，无描边/彩色硬编码，继续 `SrcIn` tint。设置改为圆角六齿齿轮、钥匙/锁重画为圆润实体结构，游戏专属抽卡符号保留四芒星/车票/荧屏/潮汐个性。
- **不动已确定的品牌资产**：应用图标 `mipmap-*` / `app_icon*.png`、官方游戏图标 `g_*.jpg`、社区平台图标 `c_*.jpg`、官方活动立绘 `act_*.png/webp` 及远端图全部保留。v1.5 与 v2.0 APK 解压逐项比较：47/47 个语义矢量字节改变，69 个品牌相关条目全部逐字节相同；条目 284→285，唯一新增是打包的 MIT 许可文本，无删除。
- **参考来源透明**：[uxui.skyagentai.xyz](https://uxui.skyagentai.xyz/) 是交互提示词目录而非图标包；实读 480 条后选 **008 复制转对勾、040/041 图标栏/底栏、350 挂锁、420 功能图标、478 二维码分享** 的思路用于形状、识别与状态语义，不照搬网页发光/玻璃/长动画。图形母版为 **Phosphor Icons 2.1.1 Duotone**（`star_filled` 用 Fill），MIT，许可证全文随 APK `res/raw/phosphor_license.txt` 附带；没有引入运行时依赖。
- **版本号新规（自本版起强制）**：新增根级 [AGENTS.md](AGENTS.md) 与 [docs/versioning.md](docs/versioning.md)。大改/里程碑主版本 **+1** 低位归零（1.5→2.0，如本次全量换代）；中改/成模块功能 **+0.1**；小修 **+0.01**（2.0→2.0.01，不把局部小改写成 +0.1）。`ApplicationVersion` 是 Android 单调递增构建序号，每次发布仍 +1（31→32），与表达改动幅度的显示版本分开；混项取最高档只加一次，旧 tag 不改写。
- **构建与验证**：`ApplicationDisplayVersion=2.0` / `ApplicationVersion=32`，`CheckinHub-2.0.apk` **18,170,118 bytes**，SHA-256 `2006062e9e731de0b74f914bac9a4b0a0177f45ccff4653db09d2454184d8f0e`，配套 `CheckinHub-update.json`（schema1/version2.0/tagv2.0/code32/同大小与哈希）。离线 **RESULT passed=152 failed=0**（148 保留 + Round13 4 组：47 旧哈希全不同、24dp/256双相语法/许可、品牌边界、版本规则与2.0/32）；Android Release **0 errors / 113 warnings**；apksigner Verifies v2/v3 true、同正式证书；zipalign 退出0、aapt2 code32/name2.0/minSdk24/target36/arm64-v8a+x86_64。光/暗审阅板由实际新 XML 在 Chromium 渲染（52/24/18/14px），**不是手机截图，未真机安装或实测图标最终栅格化/应用内升级成功路径**。
- **正式发布回验（2026-12-26，桌面匿名读回，非真机）**：功能提交 `cbaff7e0888fa7490d6e4ba9cc0f64fa002f9bfc`，annotated tag `v2.0` 对象 `195db4fc9dcda4aff13d230b9a37f8ed9acea3de`，两端已推。Gitee Release **1519505**，APK附件 **4371931 / 18,170,118 bytes**，清单附件 **4371933 / 216 bytes**；匿名完整回下载 APK SHA‑256 `2006062e…4d8f0e`，TTFB0.981646s/总10.726505s/约1,693,946B/s；清单 SHA‑256 `acd7279a…2aada0`，TTFB0.846937s/总0.847139s。GitHub Release **498321744**，APK asset **945984420**、清单 **945984419**，API digest与大小同上；匿名 APK 回下载 TTFB2.174406s/总8.363526s/约2,172,543B/s；清单 TTFB2.138175s/总2.138594s。两端 APK/清单均与本地归档逐字节一致，三份APK ZIP CRC无坏项且含MIT许可，两份回下载重跑 apksigner Verifies v2/v3 true、同正式证书、zipalign退出0、aapt code32/name2.0/minSdk24/target36/arm64-v8a+x86_64。生产 `UpdateFeedParser` 对匿名真实响应：当前1.5→UPDATE选中v2.0并带官方清单URL，当前2.0→NO_UPDATE；`UpdateIntegrityParser` 对两端回下载清单 parsed=True且错配1.5被拒。**仍未真机验收新图标最终栅格观感或实际应用内升级→系统安装，发布回验仅覆盖产物、发布页、下载与解析链路。**

## 1.5（versionCode 31）— 修复 v1.4 拒装、启动居中与更新重复安装同版本

**替代安装包，请手动覆盖安装 v1.5；v1.4 已撤回。** 完整根因、证据边界和迁移说明见 [1.5 修复说明](docs/release-notes-1.5.md)。

- **v1.4 拒装的打包回归**：与可运行 v1.3 做全量 ZIP 对照，v1.4 从 277 条目增至 606，新增 329 个全为依赖 JAR 误带入的 Kotlin Multiplatform `*.knm`、`kotlin_builtins`、AndroidX/Kotlin version、service/proguard 与 LICENSE/NOTICE（非运行元数据）。v1.5 用 `AndroidPackagingOptionsExclude`（MSBuild Escape 传 glob）精确排除，并移除 SDK 对 `*.kotlin_builtins` 的默认重新 Include。清理后 **284 条目 = v1.3 的 277 项 + 7 个有意新增 drawable**，相对 v1.3 没有丢失任何条目，比 v1.4 约小 261 KB。桌面签名/对齐此前都通过，没有手机错误码，故不宣称唯一原因；需真机确认 v1.5。
- **启动图标和动画居中**：根因是 `_root` 被系统栏/IME inset 设置非对称上下 padding，LaunchView 却用自身 `Height/2`。新增无 padding 的 `_windowRoot` 只承载启动层，业务页仍在带安全区 padding 的 `_root`；`ResolveWindowCenter` 用 DecorView 整窗中心减 `GetLocationInWindow` 偏移，图标、双签、对勾、字标和七格波纹共用真实窗口中轴。v1.3 同样受益。
- **不再重复装同版本**：旧流程固定写入 `CacheDir/updates/checkinhub-update.apk` 并复用同一 content URI，且只验版本名/签名。v1.5 使用带版本的文件名 `CheckinHub-1.5.apk`，下载前清其他旧缓存；每个正式 Release 同时上架 `CheckinHub-update.json`，新流程要求官方 HTTPS 清单，校验 APK 名、版本/版本代码、精确字节数和 SHA-256，全部吻合才原子改名、才打开安装器；随后签名关还要求归档 versionCode 等于清单且严格大于已装版本。Gitee 主源/GitHub备用均须带清单；GitHub 自带 digest 须与清单一致，并修正 GitHub 回退被标成 Gitee。旧 v1.3/v1.4 的代码无法热修，本次须手动装 v1.5；之后更新才受新门禁保护。
- **版本与验证**：versionCode31/versionName1.5，`CheckinHub-1.5.apk` **18,165,948 bytes**，SHA-256 `0fd8f878c2e38640522cde221c3e4da5124b0c192ea72003c5c04a0ccc0249`，同包名同正式证书；配套清单 `dist/android/CheckinHub-update.json`。全套 **RESULT passed=148 failed=0**（原143组更新断言 + 5组 R18：完整性清单、feed绑定、下载/版本门禁接线、整窗居中、打包排除）；Android Release clean rebuild **0 errors / 113 warnings**；apksigner Verifies v2/v3 true，zipalign -P16 退出0，aapt2 code31/1.5/min24/target36/arm64-v8a+x86_64；ZIP CRC全通过、dexdump可解析。**未真机/模拟器实际安装，未实测像素与新应用内更新成功路径；前版真实账号边界不变。**
- **正式发布回验（2026-12-26，桌面匿名回读，非真机）**：功能提交 `2c8d6eb31d26531449f5db98da2aef9676722a73`，annotated tag `v1.5` 对象 `3232a18a49fb6214871adfc042bcf25747f9c3e0`，两端已推。Gitee Release **1519393**（非预发行）APK id **4371552**、清单 id **4371553**；匿名完整回下载 APK 18,165,948 bytes、SHA‑256 `0fd8f878…c0249`，TTFB1.001072s/总10.39615s/约1,747,373B/s；清单216 bytes、SHA‑256 `79d7af57…bcbf7`。GitHub Release **498305389**（非 draft/pre）APK asset **945898997**、清单 asset **945898993**，API digest/大小同上；匿名回下载 APK 同大小同哈希，TTFB1.657111s/总3.520352s/约5,160,264B/s（本机单次）。两端 APK/清单与本地归档逐字节一致；对回下载重跑 apksigner v2/v3 true、同证书、versionCode31/versionName1.5，zipalign -P16成功。新生产 `UpdateFeedParser` 实跑真实 Gitee/GitHub 响应：1.4→UPDATE v1.5且返回官方清单URL，1.5→NO_UPDATE；`UpdateIntegrityParser` 两端真实清单均成功，code31/size/hash与实际一致。**Android 下载门禁、v1.5实际安装和未来版本成功更新未真机执行，只做了离线测试/源码接线/桌面回读。** v1.4 两端已撤回：删除坏APK附件、release标预发行并加撤回通知。

## 1.4（versionCode 30）— 游戏优先抽卡页、图形化详情、角色蓝/武器金、原神双 UP 武器、文案清理与设置导航

**⚠ 已撤回，请勿安装，使用 v1.5。** 用户真机系统安装器报告安装包损坏；原回验仅桌面工具通过，不能当作真机安装成功。以下为历史记录。

**先选游戏，再看记录；把时间留给抽卡分析，不让用户读内部设计说明。** 完整说明见 [1.4 发布说明](docs/release-notes-1.4.md)，为何星铁仍不能登录直读、链接时效与武器解析证据见 [1.4 调研](docs/android-gacha-research-1.4.md)。

- **抽卡页游戏优先**：顶部 2×2 大游戏卡（原神/星铁/绝区零/鸣潮），各有专属矢量抽卡符号、名称、本机抽数预览和选中主题色；点击切换该游戏专属的读取方式、空态、概览与池卡。读取区标题左侧图标随当前游戏变化；未读取时游戏图标真正居中，说明缩为一行，不再教用户必复制链接。
- **详情页重做**：带图标的主题色指标块（总抽数/出金/平均/出金率）；不歪率、五个位置使用圆角渐变进度条；月度由文字小卡改为相对最大值横条；最近出金改为角色剪影蓝徽章/武器剑形金徽章 + 着色名字 + 抽数/UP 签；池卡以大号已垫/硬保底和两层进度条为主，统计改成可换行徽标。数据口径不变：无完整区间平均为「— · 需 2 金」，首条可见五星写「可见」，未见金写「至少已垫 ≥n」，UP/歪脚注只在有判定时一句。
- **角色一种色，武器一种色**：角色冷蓝 `Palette.Info`，武器/光锥/音擎暖金 `Palette.Amber`，剑/人形图标同步；应用在卡池标题与单图、池卡标题/最近出金、最近出金列表、多 UP 武器名下。常驻/集录等混合池标题中性，单条按官方 item_type；Core `GachaItemClassifier` 可测，未知与邦布不硬套颜色；出金摘要补携带 ItemType，无需重新读取记录。
- **原神武器池两把五星一起显示**：官方日历 `weapon[]` 读取每个显式名称/官方图/rarity，只取最高档并保序去重，两把五星全保留，四星陪跑不占主视觉；角色 `avatars[]`、集录混项同步。多图卡为独立 136×132 dp 画框并排、各自加载成功隐藏兜底，武器/角色名字按类别着色；单图卡保持布局。ProgressSignature 纳入多图，换第二把也刷新。**没有真实已登录原神线上响应或真机验证；其他游戏未证实的多项主 UP 不硬写。**
- **不再默认要求分享链接**：原神/绝区零已有加密登录时「一键读取」，换号/重授权才扫码；输入框、24 小时有效期与获取路径只在展开「使用分享链接」后出现。星铁一行说明不支持登录直读，UIGF/SRGF 备份文件提升为主按钮，链接折叠。鸣潮只留链接，不再显示无关的备份解释。**星铁无已验证的无链接直读办法；authkey 不落盘、不延长官方时效，已有历史不受过期影响。**
- **功能页文案清理**：删除「独立卡池页，官方立绘优先，无图不冒充」「不消耗资源，不替你抽卡」「链接只读一次…」「统计不是官方概率承诺」等说教/实现说明；卡池页只剩「卡池 · 当前与即将开放」，无图只写「暂无图片/图片加载失败」，抽卡副标为当前游戏 + 本机分析。同步精简导入进度与结果、扫码/相册提示、登录方法、空态、个人资料提示、设置说明、Wi‑Fi 更新弹窗与更新下载提示；必要隐私与授权边界仍在动作旁简短说明。
- **设置顶部导航**：签到/刷新/提醒/外观/更新/数据六个带图标胶囊，可横向滑动；点击平滑滚到现有分组，减少动态时立即滚动。紧凑模式无页内标题时从索引 0 开始插入；不改变任何设置值或缓存策略。
- **版本/构建**：`ApplicationVersion=30`、`ApplicationDisplayVersion=1.4`；离线 **RESULT passed=143 failed=0**（132 保留 + 11 组 R17）；Android Release **0 errors / 112 warnings**，Core Release 成功；APK **18,427,013 bytes**，SHA‑256 `7bd821ab5517dd53033f5e6f4da2757c43c01727dbcb2b6e1d892a0cde4c2aa2`，apksigner Verifies v2/v3 true，同正式证书 `7f9e5d08…f0d4`。**v1.4 未真机/模拟器截图验收**：新图标/配色/布局与设置滚锚实际观感待真机；原神两图、登录直读成功路径、二维码相册、Wi‑Fi 面板、文件选择器仍待真机/真实数据回验。

- **正式发布回验（2026-12-26）**：功能提交 `cb2f4363…` / annotated tag 对象 `7dc20d57…` 已推两端；Gitee Release **1519181** 附件 **4370911**，GitHub Release **498270980** asset **945722983**。匿名 latest 两端均为 v1.4，完整回下载均 **18,427,013 bytes**、SHA‑256 `7bd821ab…c2aa2`、与归档逐字节一致，重跑 apksigner v2/v3 true、versionCode 30、同证书。生产更新解析真实 Gitee/GitHub 响应当前 1.3 → UPDATE 选中 APK、1.4 → NO_UPDATE（Gitee 匿名附件 size 字段缺省解析 0，实际字节已核验）。详见发布说明第 8 节；未真机边界不变。

## 1.3（versionCode 29）— 去水印/卡池去重、独立卡池与记录页、Wi‑Fi 直达、登录与离线导入

**修 v1.2 真机截图暴露的具体问题，并把抽卡入口与导入门槛再降一层；没有真机验收，不把离线测试当成功路径实测。** 完整说明见 [1.3 发布说明](docs/release-notes-1.3.md)，登录与文件标准边界见 [1.3 调研](docs/android-gacha-research-1.3.md)。

- **透明立绘水印根因修复**：v1.2 为了兜底，始终在官方图下面保留游戏图标；官方透明立绘会让底下的米哈游图标透出。v1.3 `ActivityIconView` 报告真实位图加载状态，成功（含缓存命中）即隐藏兜底图标与占位提示；HTTP/解码失败或无图才显示游戏图标并标明，不再把兜底图当官方立绘。
- **星铁卡池不再重复，官方日历图优先**：wiki 追加前快照官方日历已有角色池；有任意角色池（含合并标题）时不再追加独立 wiki 池，日历图绝不覆盖，只允许补空。无角色池时才用当前合法官方 wiki 兜底，该后备图可能带星；光锥不串角色图、已有池不被同名光锥再造一张。原神/绝区零映射未改。
- **独立页面与真正放大的标题图标**：宽侧栏、窄轨、抽屉新增独立「卡池」页，「抽卡记录」独立且有星芒图标；抽屉可滚动。总览/社区不再内嵌卡池，总览保留两个跳转快捷键。共享 `BuildSectionHeaderRow` 的板块图标底位 26→44 dp、字形 14→28 dp、标题 13→14.5 sp、最小行高 46→58；深渊与战绩、账号、日签、资源、活动、结果、卡池等全部同时生效；设置分组 44/26、弹窗身份头同步。
- **仅 Wi‑Fi 更新不再死路**：移动网络下弹窗提供「去连接 Wi‑Fi」（Android 10+ 系统 Wi‑Fi panel，旧版回退 Wi‑Fi/无线设置 Intent，不改开关不申请权限）、「本次使用移动网络更新」（只本次绕过、不持久关闭仅 Wi‑Fi 设置）、「暂不更新」。系统面板真机跳转未验证。
- **抽卡记录原神/绝区零登录直读**：复用已保存的加密米游社会话，显示「用已登录账号读取」；无会话/可重新授权时走已有官方 QR 协议，确认后仅在内存解析角色并申请抽卡只读 `authkey`（固定官方 `/binding/api/genAuthKey`，当前客户端签名形状）；临时登录不存为新签到账号，授权只内存，沿用官方固定域分页/节流/增量。星铁没有同等签发路径，UI 明说不支持并保留分享链接；鸣潮不新增直读。**坏会话/可达性探测与离线逻辑通过，真实有效账号签发→拉取未实测。**
- **离线文件导入**：系统文档选择器只读用户选择文件，≤32 MiB UTF‑8 JSON，不联网/不上传。读 UIGF v4.x（`hk4e`→原神、`hkrpg`→星铁、`nap`→绝区零，含 ZZZ 池型归一）与 SRGF v1.0（星铁）；坏行跳过计数。按游戏+UID、来源 ID 去重追加，不删已有；新导入不冒充官方完整，已有完整标记不被削弱。只导入不导出、不称通过 UIGF/SRGF 认证；不支持旧扁平 UIGF v2/v3、hk4e_ugc 或鸣潮互换；真实第三方导出文件/真机选择器未验。
- **构建验证**：离线 **RESULT passed=132 failed=0**（v1.2 的 118 组保留、版本断言更新；新增 14 组 R16）。Android Release **0 errors / 112 warnings**，新增 GachaLogin/GachaFile 等新文件自身 0 warning；Core Release 构建成功。归档 `dist/android/CheckinHub-1.3.apk` **18,099,883 bytes**，SHA‑256 `39ec8b6c32881b40feb4ba20a4c7ea137262067d28b4c9ef38e5e3231fae5e78`；aapt2 versionCode 29 / versionName 1.3、minSdk 24 / target&compile 36、arm64-v8a+x86_64；apksigner Verifies，v2/v3 true，同 v1.2 正式证书 `7f9e5d08…f0d4`。
- **正式发布回验（2026-12-26）**：功能提交 `a3a0eec`、annotated tag `v1.3`（对象 `39d5460c`）已推两端。Gitee 主源 Release **1518923**、APK 附件 id **4370021**；匿名 latest HTTP 200 回读 v1.3，生产更新解析器从真实响应/当前 1.2 选中 `CheckinHub-1.3.apk`，当前 1.3 返回无需更新。匿名完整回下载 **18,099,883 bytes**、HTTP 200（两次 302），TTFB 0.841761 s、总 10.097417 s、约 1,792,526 B/s；回下载与归档逐字节一致、SHA-256 `39ec8b6c32881b40feb4ba20a4c7ea137262067d28b4c9ef38e5e3231fae5e78`、apksigner v2/v3 true、versionCode 29、同证书。GitHub 备用 Release **498240280**（非 draft/pre），asset **945550803** state uploaded、同大小、API digest 同哈希；匿名 latest 与完整回下载成功、逐字节一致并通过签名校验。只验证发布产物/下载/更新解析，不消除下面的真机未验边界。
- **未验收边界**：未操作真机/模拟器，无本版截图；透明立绘、44/28 标题图标、抽屉/新页面实际渲染，Wi‑Fi 面板/跳转，QR 保存相册/唤起米游社/清理，登录直读成功路径，系统文件选择器/真实导出文件均待真机；旧 v1.2 的无真机限制不被本版离线测试消除。

## 1.2（versionCode 28）— 真大图标、官方卡池图与本机抽卡记录

**把“说了改”落到真实视图与布局；卡池有图才显示官方图，没图明确 fallback；恢复官方只读抽卡记录并诚实统计可见区间。** 调研、口径、隐私边界与后续清单见 [1.2 抽卡与大图标调研](docs/android-gacha-research-1.2.md)，完整发布说明见 [1.2 发布说明](docs/release-notes-1.2.md)。

- **图标真的放大**：v1.1 活动行仍是 24 dp，本版活动行 56 dp；资源卡 56、失败行 48、身份头 52、签到组头 42、结果行 52、角色详细行 52/44、游戏选择 44、显示范围 44、战绩头 48、卡池分组头 48、卡池封面槽 118；逐个同步 `ActivityIconView` 尺寸与 `LayoutParams`，解码目标 128→384 px。底栏导航、设置语义图标、启动图标不改。
- **卡池图片**：卡池卡取消 22 dp 小图标，改成 118 dp 官方封面位 + 可换行标题/类型/时间；加载失败或无图退回 64 dp 游戏图标并标明。HSR 读官方日历嵌套角色/光锥图，并用官方 wiki 角色活动图补缺；ZZZ 按官方 wiki 的 people/music 显式区分角色/音擎并取官方图；Genshin 接入官方日历显式角色/武器/集录数组与嵌套 `icon`（未线上回验原神账号响应）。仅合法官方 HTTPS 图域，不按名字借图，不抓第三方站。
- **抽卡记录恢复并上线**：Android 侧栏/窄轨/抽屉新增「抽卡记录」，支持 genshin / hsr / zzz / wuwa 四游戏官方只读分享链接；三游戏保留 authkey 当次内存、固定官方域分页/限流间隔/去重/增量，鸣潮恢复旧 record_id/player_id 固定查询。authkey 不落盘/不入日志，抽卡 JSON 仅应用私有目录；保存完整性标记，部分失败下次全量补齐。
- **统计口径修正**：首条可见五星可能被截断 → `IntervalComplete=false`，平均只除完整区间、无完整区间为 `—`；当前金数 0 垫抽只作可见下界；四星以上垫抽与次高计数分开；ZZZ S=4 / A=3 及旧池别名归一；UP/歪仅显式角色活动池按已知常驻目录保守判定并标明局限。新总览、自然月、最近出金、分池卡与进度条仅用本机可见记录，不做预测或官方概率承诺。
- **构建验证**：离线 **RESULT passed=118 failed=0**（v1.1 的 105 项保留/按真实尺寸更新，新增 13 组 R15）。Release **0 errors / 112 warnings**。`dist/android/CheckinHub-1.2.apk` **18,307,629 bytes**，SHA-256 `5a49cc22bac134421569959aba08a59b5c33633e8a4bfac8a912b2df5f343ccb`，versionCode 28 / versionName 1.2，minSdk24 / target&compile36，ABI arm64-v8a+x86_64；apksigner Verifies，v2/v3 true，同正式证书 `7f9e5d08…f0d4`。
- **边界**：未连真机/模拟器、未用真实 authkey 拉取、未回验原神已登录响应/海外服/鸣潮服务器现状；无真机截图，UIGF/SRGF 导入导出、多账号切换 UI、OCR 与抽卡模拟未交付。v1.1 的 Gitee 主源/GitHub 备用更新逻辑不改。
- **正式发布回验（2026-12-26）**：源码 `baa69670f560cfc325dd5c167640de55d44ae03a` 已推至 GitHub main / Gitee master；annotated tag `v1.2` 对象 `3eb39a1d670fd39df1e042f0bc31d7f2471a0c8f` 指向该提交，两端一致。Gitee Release **1518697**（prerelease=false，target 为该提交），附件 **4369470** `CheckinHub-1.2.apk` 18,307,629 bytes；匿名 API `/releases/latest` HTTP 200 返回 APK 与两个源码归档，生产 `UpdateFeedParser.Parse` 实跑当前版本1.1 返回 `UPDATE tag=v1.2 version=1.2 source=Gitee apk=CheckinHub-1.2.apk`。Gitee 匿名回下载完整 18,307,629 bytes（两次302，HTTP200，TTFB 0.844633 s、总10.322599 s、约1.77 MB/s，本机单次），SHA-256 `5a49cc22…43ccb` 与归档相同且 cmp 逐字节一致；对回下载包重跑 aapt2/apksigner：versionCode28 /1.2、min24、target36、ABI双架构、v2/v3 true、同正式证书。GitHub Release **498205812**（draft/pre 均 false），唯一 APK asset **945368333** state uploaded、同大小，API digest `sha256:5a49cc22…43ccb` 与归档一致。完整证据/未实测边界见 [1.2 发布说明](docs/release-notes-1.2.md)。

## 1.1（versionCode 27）— Gitee 国内直连更新主源，GitHub 仅作备用

**Android 应用内更新先查 Gitee、优先从 Gitee 下载；主源失败才回退 GitHub。下载后的包名、版本、签名校验不变。** 迁移矩阵、实测与边界见 [1.1 发布说明](docs/release-notes-1.1.md)。

- **Gitee 主源**：Core 新增 `UpdateFeedParser`，按 Gitee API v5 与 GitHub Releases 的真实响应形状解析发行版；只选上传的 `.apk`，不误选自动归档 zip/tar.gz，草稿/预发行/缺 APK 不推送。比较数字版本（1.1 > 1.0.24，1.1.0 == 1.1）；Gitee 不提供资产 size 时如实为 0，下载进度采用响应的 Content-Length。
- **有序回退与安全边界**：`AutoUpdater.CheckAsync` 先调用 Gitee，主源失败、无正式版或缺 APK 时才调用 GitHub；附件只接受官方域的 HTTPS 地址。Gitee 签名附件跳转由现有自动重定向客户端跟随，安装前仍由 `VerifyApkSignature` 校验包名、版本与当前证书一致。界面的手动检查与下载弹层明确标注「Gitee 主源 · 国内直连」或「GitHub 备用源」，错误和浏览器兜底文案不再写死 GitHub。
- **老用户迁移**：v1.0.15–v1.0.24 的旧安装只认识 GitHub，不能热切源；v1.1 同时发布 GitHub 镜像供旧版发现，打不开 GitHub 的旧用户从 Gitee 发行版手动下载覆盖一次。安装 v1.1 后，后续应用内更新走 Gitee。不改签到适配器、账号数据、风控、成功判定与安装权限流程。
- **验证**：离线 `RESULT passed=105 failed=0`（新增 7 组 Gitee/GitHub 解析、版本、URL 安全与主备顺序接线回归）。Release 构建退出 0，0 errors / 112 warnings。归档 `dist/android/CheckinHub-1.1.apk` **18,184,749 bytes**，SHA-256 `ecb915304d9f1cbdff67679578a20d6dded325d9ebd94e091aa3410f3e56271b`，versionCode 27 / versionName 1.1，minSdk24 / target&compile36，ABI arm64-v8a+x86_64；apksigner v2/v3 true，同正式证书 `7f9e5d08…f0d4`。
- **正式发布回验（2026-12-26）**：发布提交 `d2d587e55eb68344bc3e044a74ccd830e2c9d48c` 推至 GitHub main 与 Gitee master；annotated tag `v1.1` 对象 `ba0e622a838f19efc30b90f71b767ca6436c0b4c` 指向该提交。Gitee Release **1518398**（tag v1.1，prerelease=false，target_commitish 为该提交），上传附件 **4368452** `CheckinHub-1.1.apk`；`/releases/latest` 匿名 HTTP 200 回读到同一 tag、上传 APK 与两个源码归档，生产解析器从真实响应选中 APK。匿名回下载完整 18,184,749 字节，HTTP 200（两次 302 到 `foruda.gitee.com`），TTFB 0.945s、总 10.829s、平均 1,679,240 B/s（约 1.68 MB/s / 13.43 Mbit/s，本机单次实测）；与归档及 Signed 输出哈希同为 `ecb915304d9f1cbdff67679578a20d6dded325d9ebd94e091aa3410f3e56271b`，两次 cmp 一致；对 Gitee 回下载包重跑 aapt2（versionCode27 / 1.1、min24、target&compile36、arm64-v8a+x86_64）与 apksigner（退出0，v2/v3 true、同证书）通过。GitHub 备用 Release **498177679**（node `RE_kwDOWTPAn84dsZaP`，非 draft/pre，published_at `2026-12-26T08:00:37Z`）资产 **945222294**（node `RA_kwDOWTPAn844VvKW`）state uploaded、同大小、digest 与哈希一致，另行回下载 cmp 相同。未在真机/真实移动网络实测更新弹窗、速度或覆盖安装，详见发布说明。
- **边界**：没有连接 OPPO 真机、模拟器或真实账号；未在关闭 VPN 的手机网络上实测下载速度、更新弹窗和覆盖安装。Gitee 公开资产匿名直连的成功/耗时/吞吐以正式发布回验为准，不外推到所有网络。

## 1.0.24（versionCode 26）— 更正：游戏签到奖励确实到账，社区打卡未完成分别显示

**上一版把已完成游戏签到的日历奖励误叫作“仅排期预览”，本版撤销该错误判断。** 用户确认真机奖励已领取；未完成的是返回 1034 的社区每日打卡。完整更正与验证见 [1.0.24 发布说明](docs/release-notes-1.0.24.md)。

- **更正奖励口径**：`is_sign=true` 或明确本次签到成功的米游社游戏签到显示「已完成 · 已签到／本次成功」，奖励用强调色标「今日签到奖励 · 杏仁豆腐 ×3」，旧历史记录同样按真实今日奖励显示；不再出现“仅排期预览／非领取凭证”。社区 1034 仍为「未完成 · 待安全验证」且不显示奖励。
- **保留正确边界**：奖励名称来自当日奖励日历，只作名称来源，不参与成功判定；三态解析仍只接受明确成功值，不能把风控挑战记成功。CSV 仅给已完成项导出奖励并去掉“排期预览”前缀；风控提示写明不影响已完成的游戏奖励。
- **验证与构建**：`RESULT passed=98 failed=0`（替换奖励预期并新增跨渠道回归：同一账号社区待验证 + 游戏奖励到账）。Release构建退出0，0 errors / 114 warnings；改动文件未新增警告。归档 `dist/android/CheckinHub-1.0.24.apk` 18,160,173 bytes，SHA-256 `2cd80c7431ec4cd5e5dc41a161b138bc8e6cdb2c7f16ea3a75d8c989fab33e06`，versionCode 26 / 1.0.24，v2/v3正式签名通过。
- **沿用**：自动签到/自动检查更新默认关闭、1034 同账号熔断与900ms间隔、首次展开派遣明细修复与告警、全页大图标和加载页动效均保留；本版不改网络请求。未在真机/模拟器或真实账号上重新实测，见发布说明。
- **正式发布回验（2026-12-26）**：正式源码 `8744ca073a869ed7d5b9ff25af907a8ef2cffc3f` 推至 main，annotated tag `v1.0.24` 对象 `e45fd7c4fad21a2c2aeac71cb7d19fa4f52cbbda` 指向该提交。公开 GitHub Release id **498164147**（node `RE_kwDOWTPAn84dsWGz`）非 draft/pre、target main；唯一 APK 资产 id **945155963**（node `RA_kwDOWTPAn844Ve97`）、state `uploaded`、18,160,173 字节、API digest 与归档/回下载 SHA-256 `2cd80c7431ec4cd5e5dc41a161b138bc8e6cdb2c7f16ea3a75d8c989fab33e06` 一致。回下载与归档/Signed 两次 `cmp` 逐字节一致；对回下载包重跑 aapt2（versionCode26 / 1.0.24、min24、target/compile36、arm64-v8a+x86_64）与 apksigner（退出0、v2/v3 true、同正式证书）通过。

## 1.0.23（versionCode 25）— 风控误报根因修复、结果口径、自动启动默认关闭与全页图标

**先保证“完成了什么”是真的，再谈怎么展示。** 细节、证据与未实测边界见 [1.0.23 发布说明](docs/release-notes-1.0.23.md)。

- **根因修复（MiHoYo 游戏签到）**：旧 `ReadBool` 只认 bool/字符串 `"true"`，数字 `data.success = 1`（验证码/风控挑战）被误读为 false，于是走成功分支并附上奖励日历的排期道具。新增三态 `ReadOptionalBool`：数字 1/true 识别为挑战；只有明确 0/false 才记成功；缺失或未知记未完成，不默认成功；`is_sign` 仍须显式为真才显示已签到。
- **风控止损**：自动签到与自动检查更新默认关闭，旧版已持久化 true 的安装升级后一次性关闭，之后尊重用户主动选择。同一账号某步返回 1034/10035、gt/challenge 或 success 为真时，剩余写请求不再自动提交；连续写请求间隔 900 ms；被拦截后不再追加积分/奖励日历查询。已完成项保留，未尝试项标「未完成 · 未自动尝试」，不会冒充成功或失败。没有绕过官方验证。
- **奖励来源与结果口径（已由 1.0.24 更正：游戏签到奖励确实到账，以下保留历史原文）**：日历排期改为中性「奖励日历 · …（仅排期预览）」，与本次响应直接给出的「本次奖励」分开；失败/待验证行绝不展示奖励胶囊。标题直接写「已完成 N 项 · 未完成 M 项（其中 K 项待安全验证）」；筛选改为全部/未完成/已完成；账号分组头三行显示账号名、社区与结果数量、该账号全部完成/部分完成/待验证状态；记录页与 CSV 同口径并保留旧记录兼容。**
- **派遣首点空白修复**：v1.0.22 只在组默认展开时创建明细，默认折叠首点只显示空壳。现在始终填充已解析子行，折叠只隐藏不丢数据。另修复日历活动遮住便笺风控错误：Partial 时在活动区保留琥珀告警，说明体力和探索派遣缺失、缺失不等于 0 或已完成；原始数据不补造。
- **全页放大游戏图标**：结果/历史每条 46 dp（原 16 dp），资源卡 46 dp，活动头 42 dp，卡池/战绩/便笺失败卡 40 dp，游戏选择 38 dp，显示范围弹层 36 dp；游戏名、状态、角色、原因、奖励预览与进度各自分层换行。设置图标、启动图标和启动动效不改。
- **验证**：`Round7SafetyTests.cs` 新增 10 组，`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` 退出 0，**RESULT passed=97 failed=0**（原 87 项保留）。Release 增量构建退出 0，**0 errors / 112 warnings**，约 1:16.87。归档 `dist/android/CheckinHub-1.0.23.apk` 与 Signed 输出相同：**18,160,173 bytes**，SHA-256 `46ed38d6134cebcc19d113960d3da72e6da5757806196522d4706722763e1376`；aapt2 versionCode25/name1.0.23/min24/target&compile36/arm64-v8a+x86_64；apksigner 退出0，v2/v3 true，同正式证书 `7f9e5d08…f0d4`。
- **边界**：数字真值由离线反射探针验证；未连接真机/模拟器，未用真实账号发签到请求、未实测本版截图或厂商 ROM，不能保证服务端不再要求验证；不承诺绕过官方风控。详见发布说明。

- **正式发布回验（2026-12-26）**：源码 `7228d5a1534976ea39c6a7a428af85e76eae56ca` 已推 main；annotated tag `v1.0.23` 对象 `f7012fa00db139f59877770fc3f71953b90f6083` 指向该提交。公开 Release id **498155741**（非 draft/pre，published_at `2026-12-26T07:28:44Z`，`/latest` 同 id/tag），唯一 APK asset id **945100615**、state `uploaded`、18,160,173 字节、API digest 与回下载实测及归档 SHA-256 均为 `46ed38d6134cebcc19d113960d3da72e6da5757806196522d4706722763e1376`。回下载包与归档/Signed 两次 `cmp` 相同；回下载包重跑 aapt2（versionCode25 / 1.0.23 / min24 / target&compile36 / arm64-v8a+x86_64）与 apksigner（退出0、v2/v3 true、同正式证书）通过。
## 1.0.22（versionCode 24）— 双签落印加载动效、折叠聚合、用户化到期摘要与信息分层

**把重复的收起来，把重要的放大，把「系统在说什么」变成「用户现在需要知道什么」。** 设计、示例和验证边界见 [1.0.22 发布说明](docs/release-notes-1.0.22.md) 与 [图标 v5](docs/design/app-icon-v5/README.md)。保留 1.0.21 的自然时间/提示降噪/预告后置、1.0.20 的边界修复、1.0.19 的真实解析与 1.0.18 的卡池分区、Motion v3；不改适配器原始状态与诊断日志。

- **原创图标 v5「双签落印」**：朱砂后签（多个游戏/账号的日签）在松墨前签（今天落定的一笔）后探出，暖纸色粗圆头勾是落印。三色平涂、无渐变/光效/阴影、不借游戏商标、未调用 ComfyUI、无第三方素材。25 张 launcher PNG（15 自适应层+10 传统回退）与 6 份 SVG 重生成；前景/单色层缩至 0.74 完整落在 Android 自适应安全区，所有密度最大半径 ≤32.50/33 dp。
- **加载页真正居中且有持续动效**：图标底纸中心严格取 `(Width/2, Height/2)`，116 dp 可见大小；不再用日期/星期格把它顶到高度39%。完整动效 540 ms：后签滑入→前签压上→对勾落笔；本地等待时保持居中，朱砂后签 2.2 s 连续探出/收拢，下方七格日签柔和行波，不是假进度。减少动态仅渐显字标，低端/关闭静态；沿用 MotionOwner/AnimatorUtil 票据生命周期与代次防越界。
- **同类多项目默认折叠**：新增 Core `ProgressDisplayGroups` 纯分组/摘要。派遣按角色/编号、方舟公开招募按栏位折叠，默认只显示总数并附权威父汇总真实状态；展开才显示逐角色/栏位详情。标签刷新是辅助行不计栏位；单项/仅父项/无父项不丢行，标题非结构化不猜分组。图标只在确有来源时创建，无图不留空。
- **到期摘要自然按游戏计数且默认折叠**：删除「N项即将结束（今天x·1天内y·3天内z）」桶计数；改为如「原神 1 项活动即将结束 · 星穹铁道 2 项活动即将结束」，摘要默认收起，点开逐游戏看活动及截止。按游戏聚合、同游戏同内容同截止去重，只统计即将到期，未知/普通/已结束/未开始不混入。系统通知通道未改写成该格式。
- **信息按实际分层**：详细角色行游戏图标 18→46 dp 跨三行，紧凑也保留38 dp；账号摘要取消两行省略；资源卡38 dp图标、身份/主资源数值/额外资源各成层；活动头30 dp图标与15 sp标题，活动图标24 dp，标题/状态/进度/时间/说明各自可换行，不再挤尾省略。
- **设置有图标、分模块更清楚**：每项语义图标（签到/校验、满体提醒、夜间、更新、网络、权限、凭据等）放在带色轻底盒中；模块头色轨+36 dp图标盒+15 sp标题；复杂控件独起一行。新增8枚本地矢量，保留全部功能、控件、持久化键和权限逻辑。
- **验证**：新增 `Round6UXTests.cs` 6组，`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` 退出0，**RESULT passed=87 failed=0**（原81继续通过）。Release增量构建退出0，**0 errors / 112 warnings**，约1:14.29。归档 `dist/android/CheckinHub-1.0.22.apk` **18,151,981 bytes**，SHA-256 `15d9b05987206a1c58c9f9833154b33dc38e8492e57df31686928fce8e4f4bef`，与 Signed 输出一致；aapt2 code24/name1.0.22/min24/target&compile36，ABI arm64-v8a+x86_64；apksigner v2/v3 true，同正式证书 `7f9e5d08…f0d4`。打包后前景与源字节相同，aapt2重压的单色层各密度解码RGBA逐像素相等。
- **正式发布回验（2026-12-25）**：正式源码 `4f2d8a21c635221c19cb38bbb83c2379d96377de` 推至 main，annotated tag `v1.0.22` 对象 `0b35a574d8890efaaa2da6b472b3681a9e7a477b` 指向该提交。公开 GitHub Release id **497371264**，非 draft/pre，published_at `2026-12-25T13:51:07Z`，唯一 APK 资产 id **940870197**、state `uploaded`、18,151,981 字节、API digest 与归档及回下载 SHA-256 `15d9b05987206a1c58c9f9833154b33dc38e8492e57df31686928fce8e4f4bef` 一致；回下载包与归档/Signed 两次 `cmp` 逐字节一致，对回下载包重跑 aapt2（versionCode24 / 1.0.22、min24、target/compile36、arm64-v8a+x86_64）与 apksigner（退出0、v2/v3 true、同正式证书）通过。详见发布说明正式发布与回验节。
- **边界**：无模拟器或连接真机，未做本轮设备截图、帧率/功耗/厂商桌面蒙版/触控手感实测；未真实账号在线；应用内通知/权限未真机验证。原始数据和状态语义未改，详见发布说明。

## 1.0.21（versionCode 23）— 用户视角提示降噪、预告后置与自然时间

**数据仍求真，提示只说用户需要知道的事。** 官方补丁说明见 [1.0.21 发布说明](docs/release-notes-1.0.21.md)，完整前后例子、规则和未验证边界见 [用户文案与显示审计](docs/ux-copy-audit-1.0.21.md)。保留 1.0.18 的卡池分区/Motion v3/图标、1.0.19 的真实解析和 1.0.20 的两处集成边界修复，不改产品数据来源或放宽状态语义。

- **未开始的放最后**：显式未来/未开放的活动与卡池稳定排在各自所属列表的非未开始项之后；卡池面板先全局后置再按游戏分组，某游戏只有预告也不插队。未知/缺失不按标题猜；隐藏开关始终生效；未开始不被当作“即将结束”的提醒候选。
- **去系统播报口吻**：新增呈现层 `UserCopy`，派遣只留角色、状态、剩余/预计完成，不再把 `status=Ongoing`、`remained_time`、“读取到 X 条”“接口未返回字段…”直接给用户；方舟招募/刷新仍保留过期/缺失/未来、次数未知的真实区分。资源、活动、战绩、错误、加载空态同步清理；内部适配器原始 Detail 与日志、CSV、复制日志精度不变。
- **短时间**：新增 `UserTime`。设备本地时区，今日仅 `HH:mm`，明日 `明日 HH:mm`，昨日 `昨日 HH:mm`，同年其他日期 `M月D日 HH:mm`，仅跨年保留年份；不硬给纯日期补00:00。活动到期标签、卡池时刻、战绩截止、最近签到等统一；用户状态去秒但内部日志仍毫秒。
- **验证**：`Round5UXTests.cs` 新增 8 项注入时钟/代表文案/排序/接线回归；旧73项中仅更新2条与新需求冲突的旧期望，其余保留。`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` 退出0，**RESULT passed=81 failed=0**；Release build退出0，**0 errors / 112 warnings**（增量构建，非clean）。归档 `dist/android/CheckinHub-1.0.21.apk` 18,040,820 bytes，SHA-256 `6915f1a05e89f18f33730d031c120e2ae1482ab07aa353dd6dc1afe75c7a475b`，与 Signed 输出同哈希；aapt2 code23/name1.0.21/min24/target36，apksigner v2/v3 true、同正式证书。公开发布与回验补记见 [1.0.21 发布说明](docs/release-notes-1.0.21.md)。
- **边界**：未真机/模拟器实测新文案渲染、未用真实账号；本次集中在 Android 呈现层，旧版本发布保留。详细证据与限制见发布说明，不把离线断言称实机验收。
- **正式发布回验（2026-12-25）**：发布提交 `c2de38f2b7e0137969ee40da916a39950f161799` 已推 `origin/main`；annotated tag `v1.0.21` 对象 `888c474c4145fd52b8cfedb5b1fcf96424415f90` 解引用到该提交。公开 Release id **497334596** 非草稿、非预发行，`/releases/latest` 返回同一 id/tag；唯一资产 id **940681323**，名称 `CheckinHub-1.0.21.apk`，state `uploaded`，18,040,820 bytes，API digest `sha256:6915f1a05e89f18f33730d031c120e2ae1482ab07aa353dd6dc1afe75c7a475b`。回下载 Release 资产的 SHA-256 与 API digest、本地归档及 Signed 输出一致，`cmp` 均退出0；对回下载包重跑 aapt2 得 code23/name1.0.21/min24/target及compile36、arm64-v8a/x86_64，apksigner 退出0：Verifies、v2/v3 true、同正式证书 `7f9e5d08…f0d4`。回验记录为发布后文档补丁，不移动 tag、不换包；未上真机、未用真实账号。

## 1.0.20（versionCode 22）— 正式发布 · 集成边界修复

**修复集成探针实测发现的两处数据诚实性边界，不改 UI 视觉/动效。** 正式补丁说明见 [1.0.20 发布说明](docs/release-notes-1.0.20.md)，前后实测、实现兼容性、未实测边界与公开核验见 [集成验证记录](docs/integration-verification-1.0.20.md)。本版保留历史 1.0.18/1.0.19 的 tag、Release、资产与发布记录，不替换旧版本。

- **ZZZ 悬赏**：仅可用整数 num≥0、total>0 才展示比例；缺失/null/非数字/负数/小数/溢出不再造 `0/8000` 等进度。非对象根按实际形状说明，不再误称 null。新增 `Round4IntegrationRegressionTests` 防回归。
- **方舟 hire 文案**：refreshCount 无效但 completeWorkTime 已返回且过期时，如实说已过待重新同步，不再说“未返回有效时间”；缺失/无效、未来时间分别保留。
- **验证与发布**：修复前独立探针 105 passed / 26 failed → 修复后 153 passed / 0 failed；接管后复跑全量 `RESULT passed=73 failed=0`、独立探针 `PROBE RESULT passed=153 failed=0`（均退出 0），两者均为离线证据。l-4 clean Release 构建 0 errors / 114 warnings；候选归档 `dist/android/CheckinHub-1.0.20.apk` 为 18,028,532 bytes，SHA-256 `e9c66ab0f09fa3459c582c3bdb6124b62c3ca80829ad08f37746e1bf769b02a6`，与当次 Signed 输出逐字节一致。接管未修改产品源码、未重建 APK。
- **正式发布回验（2026-12-25）**：正式源码提交 `980a20f488263c5c46601c556b73d3ac6f261075` 已推 main；annotated tag `v1.0.20` 对象 `d31c590b23f64882b2ef8c0a058bc82fe6a6c31c` 解引用到该提交。公开 Release id **496280009**（node `RE_kwDOWTPAn84dlKHJ`）非 draft、非 prerelease、`/latest` 同 id，asset id **935219448**（node `RA_kwDOWTPAn843vlD4`）`CheckinHub-1.0.20.apk` state `uploaded`、18,028,532 bytes、API digest 同上。无认证公开 Range 回下载拼得同长度同 SHA-256，与归档、Signed `cmp` 均退出 0；对回下载 APK 重跑 `aapt2` 得 versionCode22/versionName1.0.20/min24/target及compile36/arm64-v8a 与 x86_64，`apksigner` 退出 0：Verifies、v2/v3 true、证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`。旧 v1.0.18/id496213032 与 v1.0.19/id496247875 仍非草稿、非预发行且资产 uploaded，本地旧归档哈希匹配。回验文档补丁晚于 tag、不移动已发布 tag，不改变资产；未上真机、未用真实账号，离线证据不等同实机或线上认证。详见 [1.0.20 发布说明](docs/release-notes-1.0.20.md)。

## 1.0.19（versionCode 21）— 真实数据解析与诚实展示

**读不到的边界要讲清，已经返回的明细要读出来。** 基于 v1.0.18（f69511d）增量实现，完整 from→to、证据和未实测边界见 [数据可读性审计与实现记录](docs/android-data-availability-audit.md) 与 [1.0.19 发布说明](docs/release-notes-1.0.19.md)。

- **原神探索派遣逐条解析（B 类解析缺口）**：公开 dailyNote 的 expeditions[] 本来就有每条真实 avatar_side_icon、status（Finished/Ongoing）与 remained_time。现在逐条输出头像、状态、剩余时间与按接口秒数换算的预计完成时间，保留原值并明确标示“推算”；只有 Finished 才计完成。缺失/null expeditions 与显式 [] 分开：不再凭 max_expedition_num>0 造 0/5；未知 status、Ongoing 的 0/负数/缺失计时分别保守展示，不擅自计完成。
- **明日方舟公开招募保留每栏位（B）**：森空岛 data.recruit[] 每项单独成行，state=2 才写招募中，并展示 startTs/finishTs 截止与剩余；非 2 只写当前非招募中，绝不称已完成或可领取。另解析 data.building.hire 的 refreshCount / completeWorkTime，显示刷新次数与下次刷新；过期时间戳只提示待同步，不本地加次数。空 recruit[] 与缺失独立处理；仍需登录/角色绑定，不为未认证用户造数。
- **星铁探索派遣容错（B）**：保留 accepted_epedition_num（接口原拼写）/ total_expedition_num，但不臆断 accepted 方向。expeditions[] 非空时逐条消费 name、avatars、status、remaining_time，名称/首个有效头像可展示；显式 []、仅计数、缺失字段、未知 status 各自保守，不把计数-only 或空列表写为真实完成 0/4。
- **绝区零契约纠错（B/D）**：悬赏优先读取根级 data.bounty_commission（num/total/refresh_time/unlock/hide）；根级 survey_points 为 null 或未验证的非 null 形状只标不可用/未确认，不把猜测的子字段当进度；member_card 更正为“绳网会员”，保留 member_card_state 原值及 exp_time 原始值，不猜到期 Unix 时间。weekly_task 显示“丽都周纪”，card_sign 未知 marker 不当作未完成；SaleStateDone 改为待结算（是否可领未确认），SaleStateNo=等待营业。
- **外推不再冒充实测（诚实性）**：鸣潮结晶波片与明日方舟理智的 Current 只取接口原值，停止用本地时间补算当前值；只有接口给出的未来有效 refreshTimeStamp / completeRecoveryTime 才用于回满剩余，过期/缺失明确“待重新同步”或“无法确认”，保留原始值。内部缓存刷新判断不改用户可见事实。
- **终末地战争回响原值优先（D）**：只展示当前有效赛季/周区间匹配到的原始 stars 与 allPlusTasks；无当前匹配时不再回退历史周次，缺失不默认 9；移除本地 S+/A/B/C/D 派生评级、乘算上限和兜底星级，不用社区启发式冒充官方评级。
- **回归与证据**：保留 v1.0.18 的卡池显式模型/独立面板、Motion v3、原创图标与既有状态语义、诊断及更新修复。新增 `Round4DataAvailabilityTests` 23 组断言与 7 个公开结构/契约的离线 fixtures；证据等级为第三方开源采集/维护模型或结构样例，**不是本账号真实抓包或线上当前枚举的完整实测**，无真实凭据、无认证请求。

### 验证与发布

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release`：退出码 0，**70 passed / 0 failed**（原 47 项全部保留/调整语义期望 + 新增 Round4 23 组）。旧测试中把 SaleStateDone 当可领取、公招聚合或星铁聚合的期望已改为诚实口径。
- Release 构建成功：0 errors / 112 warnings（既有平台警告），同 `build/keystore/release.keystore` 正式签名。归档 `dist/android/CheckinHub-1.0.19.apk` 与 Signed 输出逐字节一致（cmp 退出 0），**18,028,532 bytes（约 17.19 MiB）**，SHA-256 `b95f858b7279cea869170b4a82b417b1e4a8cbeb704cd600f97af16d093533e7`。
- `aapt2 dump badging`：com.checkinhub.app / versionCode 21 / versionName 1.0.19 / minSdk24 / targetSdk36，arm64-v8a 与 x86_64。`apksigner verify --verbose --print-certs` 退出 0：Verifies，v2/v3 true，单签名者 CN=CheckinHub,RSA4096，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，与 v1.0.18/v1.0.17 相同。
- 发布后独立核验结果以 [1.0.19 发布说明](docs/release-notes-1.0.19.md) 的核验段为准；旧版 tag、Release、资产与历史说明不替换、不 force push。未在真实账号、实体手机/模拟器上实测，也未声称测试了每一种线上响应或应用内更新闭环。

## 1.0.18（versionCode 20）— 卡池独立分区 · Motion v3 ·「三叶合签」图标

**用户可见的三项升级**；详细依据、实测数字与未实测范围见 [1.0.18 发布说明](docs/release-notes-1.0.18.md)。

- **卡池独立**：新增 `ProgressSection`（Activity/Banner）与 `BannerPoolType`（Character/Weapon/LightCone）数据分类，不再以 Period/标题判断。星铁仅取明确角色/光锥卡池数组，鸣潮仅认 wiki `events-side` 精确官方栏目（祛除包含子串猜测）；原神/绝区零目前无明确来源不造卡池。概览和社区各有专属“卡池”面板：真实类型、阶段、图标、起止时间与倒计时，按状态排序、精确身份去重、按游戏分组，普通活动/挑战不混入。关闭“显示未开放活动”时隐藏未开放卡池并给真实空态，保留进行中/已结束/未知项；不展示概率或抽取建议。
- **专业动效规范并落地**：新增纯 Core `MotionSpec` 作为唯一时长/曲线/位移/缩放计划来源。重写启动品牌为「三叶合签」有序落定→字标与七格→品牌退让/内容接棒（Full 540ms 总编排、Exit140/Enter240 非对称）；全应用页面进入改 220ms 沿共享纵轴落位；卡池卡片 220ms 仅首次最多四拍 36ms 小错峰；按钮/开关/勾选/加载指示有真实状态反馈。旧极光启动与持续装饰底层撤掉，换静止暖纸底层。完整档才允许位移/缩放/按压/循环，Reduced/LowEnd≤100ms 纯 alpha；新增/迁移路径走 `MotionOwner` generation、强引用登记租约、epoch 防重入、detach/Invalidate 收尾；修复 Reduced 档误关控件反馈。**未放宽任何 Jank 阈值**；不是所有历史运动都已重配速，未实测帧率。
- **launcher 图标 v4**：以原创「三叶合签 Three-leaf Daymark」替换极光线性日印。暖纸 #F3E9D7、两片松墨 #143D35、一片朱砂 #C84B31，同一枢纽真透明纸孔，三种平涂无渐变光晕投影。`tools/icon_v4.py` 同源生成并验证 25 个 Android PNG（5档×3自适应层 + 5档×旧式方/圆），矢量源、1024 master、静态审核板及真实 Edge 渲染截图在 `docs/design/app-icon-v4/`；旧 v3 仅历史保留。未在真实桌面 launcher 实拍。

### 验证与发布

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release`：退出 0，**47 passed / 0 failed**（35 原有 + `Round3Tests.cs` 12 项：分类/时间边界/可见性/去重排序/签名/星铁 JSON/鸣潮合同/动效档位与预算）。测试模型不等同真机。
- `python tools/icon_v4.py --check`：退出 0，25 个 launcher PNG、矢量源与审核图 PASS；Edge headless 实拍 1440×980 审核板 87,724 bytes。`docs/design/motion-v3/README.md` 记录 before→after、参数、可访问性、生命周期与未实测项；`app-icon-v4/README.md` 记录原创根据、许可、几何、各尺寸与反套路取舍。
- `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal`：退出 0，**0 errors / 112 warnings**（既有平台/过时警告），同 `release.keystore` 正式构建。
- 归档 `dist/android/CheckinHub-1.0.18.apk` 与 Signed 输出逐字节一致：**18,016,244 bytes（约 17.18 MiB）**，SHA-256 `466952cd36b0eb1ec3a2eb0b9a1fcacc157a788b2621a5f46992b76b21f0a456`。`aapt2`：com.checkinhub.app / versionCode 20 / versionName 1.0.18 / minSdk24 / target36。`apksigner` 退出 0：Verifies，v2/v3 true，单签名者 CN=CheckinHub,RSA4096，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，与 v1.0.17 相同。旧版本、tag、Release、资产不替换；未实测/环境限制以发布说明及最终报告为准。

## 1.0.17（versionCode 19）— 修复应用内更新“安装包已损坏”

### 根因与修复

- **根因**：1.0.16 的 `AutoUpdater.VerifyApkSignature` 在 API 28+ 只以 `GET_SIGNING_CERTIFICATES` 调 `GetPackageArchiveInfo()`，然后只读 `SigningInfo.GetApkContentsSigners()`。AOSP Android 10、Android 13 的归档读取却只认 `GET_SIGNATURES` 才调用 `collectCertificates()`；结果是 APK 已解析、包名和版本都存在，但 `SigningInfo == null`，旧代码把“归档为空或证书为空”合并报成“更新包已损坏或不是有效的 APK”。Android 14 r1 的归档读取已改为两标志任一即可，因此带系统版本差异，并非 APK 文件本身损坏。上游源码、独立 ROM 证据和触发链见本地取证记录；完整修复说明见 [发布说明](docs/release-notes-1.0.17.md)。
- **证书查询**：新增纯 Core 策略 `AndroidApkSignaturePolicy`。API 28+ 同时请求 `GET_SIGNING_CERTIFICATES | GET_SIGNATURES`（`0x08000040`），pre-28 保持只请求 `GET_SIGNATURES`；归档优先 modern v2/v3 当前签名，空/不可用时回退系统返回的第一张非空旧证书。已安装侧保持历史首证、其次当前证书的优先级，空/不可用时才回退旧证书；SHA-256 `FixedTimeEquals`、包名和版本校验不放宽。
- **错误诚实性**：仅当归档确实无法解析才提示无法解析；归档解析成功但无证书独立报“系统未能读取更新包签名证书”，带 API 与查询标志并明确不表示已损坏。证书不匹配、包名/版本不匹配仍拒绝。没有修改 GitHub 下载、缓存文件、大小/哈希校验、FileProvider 或安装器来绕过问题。
- **版本与文档**：`ApplicationVersion=19`、`ApplicationDisplayVersion=1.0.17`，当前版本回退常量同步 `1.0.17`。新增 `docs/release-notes-1.0.17.md`，更新本文件、`README.md`、`index.html` 与 `docs/android-install-guide.md`；旧 1.0.15/1.0.16 发布说明、tag、Release、资产保持历史原样。

### 验证与产物

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release`：退出码 0，`RESULT passed=35 failed=0`。新增 `UpdateSignatureTests` 四项覆盖双标志、受影响 API 33 解码器模型、modern→legacy 归档回退、已安装历史钉选/回退与错误证书拒绝；原有 31 项全通过。测试模型不等同于在受影响 Android 13 真机运行。
- `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal`：退出码 0，0 errors / 118 warnings，耗时 `00:01:02.63`，Release 配置仍使用 `build/keystore/release.keystore`、AOT 与裁剪。
- 归档 `dist/android/CheckinHub-1.0.17.apk` 与构建输出 Signed APK 逐字节一致：**18,519,980 bytes**，SHA-256 `b17a6019a50e7150c2cdce4f953fc28ece5a3faa1f7723eb1e9f2d39b4d2c0ac`。
- `aapt2 dump badging`：`com.checkinhub.app`、versionCode `19`、versionName `1.0.17`，含 `arm64-v8a` 与 `x86_64`。`apksigner verify --verbose --print-certs` 退出码 0：`Verifies`，v2 `true`、v3 `true`（v1/v3.1/v4 `false`），单签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096，证书 SHA-256 `7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`，与旧正式版相同。
- 旧 v1.0.15、v1.0.16 的 tag、Release 与资产不移动、不覆盖。设备、公开 latest、线上回下载核验与未测范围以发布后的最终交付报告为准；没有实体手机或 Android 13 设备，不声称已在这些设备实测通过。

## 1.0.16（versionCode 18）— 正式补发（包含 1.0.15 最终修复）

**为什么补发**：此前已发布的 v1.0.15 Release/资产是旧构建；本轮最终修复包虽包含全部修复，但仍沿用 1.0.15（versionCode 17），未归档、未发布。自动更新只比较 Release tag 版本与当前安装版本，因此安装修复包仍会报“已是最新”，远端下载也仍是旧资产。本版正式升为 **1.0.16（versionCode 18）** 并发布新的签名 APK；`v1.0.15` 的提交、tag、Release 和旧资产全部保持原样。下方 1.0.15 章节保留为历史记录，其中“不提升版本号 / 未发布 / 76b8a90b… 最终产物”的口径已被本正式补发取代。

### 发布与修复

- `CheckinHub.Android.csproj`：`ApplicationDisplayVersion=1.0.16`、`ApplicationVersion=18`；`MainActivity.Update.cs` 的 `CurrentVersionName` 两处回退常量同步为 `1.0.16`，正常仍读取安装包真实 VersionName。未改写旧 v1.0.15 引用。
- 本版包含 1.0.15 最终修复的全部内容：动画生命周期强引用/注销/owner generation 与旧回调隔离、信息页合并重绘；诚实进度与历战余响剩余可获奖励语义、提醒/界面一致的未开放活动过滤；23 个真实图标且无图不占位；精简分层诊断导出与原始日志保留。实现细节、证据和风险见下方 1.0.15 小节及 [发布说明](release-notes-1.0.16.md)。
- 当前面向用户的 `index.html`、安装指引、README 构建示例同步为 1.0.16 与实际新资产信息；新增 `docs/release-notes-1.0.16.md`。历史 1.0.15 Release 说明不修改，其已发布旧资产不替换。
- **升级**：1.0.14 及更早版本必须先卸载再手动安装 1.0.15 或 1.0.16（旧版调试签名不同，卸载会清本地数据）；同签名的 1.0.15 最终包可直接应用内更新到 1.0.16，无需卸载。

### 1.0.16 离线验证与构建证据

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo`：`RESULT passed=31 failed=0`，退出码 0；版本升级未导致逻辑断言失败，诊断测试中的示例版本字符串是纯格式化输入，不冒充真实包版本。
- `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo -v minimal`：退出码 0，**0 errors / 121 warnings**，耗时 `00:01:11.64`；使用同一 `build/keystore/release.keystore` Release 签名配置。
- 归档：`D:\why\CheckinHub\dist\android\CheckinHub-1.0.16.apk`（与构建输出 Signed APK `cmp` 逐字节一致）；**18,515,884 bytes（约 17.66 MiB）**，SHA-256 `5b62c73d4d7241de5a2c5324bfa929857a9d24b250712ac5156adc324f2e7e9c`。
- 独立 `aapt2 dump badging`：`com.checkinhub.app`，versionName `1.0.16`，versionCode `18`，minSdk `24`，targetSdk `36`，compileSdk `36`，native-code `arm64-v8a` / `x86_64`。
- 独立 `apksigner verify --verbose --print-certs` 退出码 0：`Verifies`，APK Signature Scheme v2 `true`、v3 `true`（v1/v3.1/v4 false）；签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096 / SHA384withRSA，证书 SHA-256 `7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`；`keytool -printcert -jarfile` 退出码 0。旧 1.0.15 归档也由 apksigner 核验为同一证书，旧归档 SHA-256 保持 `ff09ecb11b2c9b651cc41c72aca91597fc2519b32d39cbbf69437f04de08251b`。
- 独立 `aapt2 dump resources` 列出 **23 个** `drawable/act_*` 资源，资源名集合与源码 23 个真实图标逐一 `diff` 一致；包含 `act_ww_weekly`、`act_ww_battlepass`。
- 发布后另行用 `gh release view v1.0.16 --json ...`、GitHub API `releases/latest` 与 `git ls-remote` 复核非草稿、非预发布、资产大小/摘要、annotated tag 目标和三个旧对象未变。无真机/账号，未实测应用内下载安装或游戏接口；第三方图标授权与语义证据限制同 1.0.15 历史记录。

## 1.0.15（versionCode 17）— 本轮修复后的构建

本轮不提升版本号；同一 1.0.15 工程的此前产物信息已被本次最终构建取代。未创建 commit / tag / push。

### 修复

- **动画生命周期 / 闪退**：`AnimatorUtil.Start` 成为一次性 `ValueAnimator` 统一入口，主线程注册表在动画期间保留强引用，结束或取消即注销并安全释放；`AnimationEnd` 只由该入口统一处理。`CancelAll` 在 `MainActivity.OnDestroy` 清场。Aurora、PulseDeck（ratio/stamp/halo/fade）、二维码完成/激光、PullRefresh、Spinner/CheckBox/ToggleSwitch/EmptyArt、ShellWidgets、LaunchView 和 Checkin 进度都增加 owner/引用/attached 或 generation 校验，detach 后旧回调不能改新状态；延迟提交也确认生命周期。`Info.LoadGameInfoAsync.finally` 不再无条件 `RenderPage`，改走已有版本化防抖 `RequestDataPageRender`；不增大任何慢操作/Jank 阈值，保留缓存与节流。
- **诚实进度语义**：新增纯 Core 的 `ProgressStat.Kind`、`Reward` 和 `ProgressStatusPresenter`。数值达标只说「已达标」；奖励待领/已领须显式事实；已通关/已完成与奖励领取分开；未知只报中性进度/状态。**返工勘误：星铁历战余响已纠正为此前误读。** `weekly_cocoon_cnt` 是本周仍可获取的奖励次数（remaining），不是已领取次数；原方向 Current=剩余本是对的，错在把它展示为已领取/领完。现由独立 `RewardChancesRemaining` 模板展示：右侧「剩余 N/上限」，>0 为「本周还可获取奖励 N 次」，0 为「本周已无可领取奖励」，中性色且任何分支都不推断 Claimed/Completed。证据见下方风险与核对矩阵。其余改动：探索派遣计数歧义保守处理；原神委托待领、探索派遣可领取、周本减半次数；绝区零刮刮乐/录像店收益/活跃与调查；崩3往世乐土开放与达标；鸣潮、森空岛招募与双轨奖励、明日方舟/终末地、网易福利礼包的推断。提醒/角标不再把待领奖励判为无需关注。核对矩阵、证据等级与不确定项见 [android-activity-status-audit.md](docs/android-activity-status-audit.md)。
- **设置：显示未开放活动**：设置页新增「显示未开放活动」开关，写入既有 `checkinhub` SharedPreferences（键 `show_unopened_activities`，默认 `true`）。关闭后概览/社区列表及即将结束等注意力筛选统一按 `ProgressVisibility` 排除 `StartTimestamp>now` 或 `NotYetOpen`，保留已过期、进行中、普通日常和未知时间数据；缓存签名纳入开关。 设置开关不仅在 UI/注意力筛选生效：提醒侧 `StaminaReminderNotifier.ProcessActivities` 也按同一持久化键与 `ProgressVisibility.ShouldEvaluateActivityExpiry` 预过滤；只排除尚未开放/带 `NotYetOpen` 标记的活动候选，已到期停止、体力提醒和原有紧急程度/限流策略未放宽或替换。
- **图标可用性与对齐**：`BuildProgressRow` 仅在有真实动态 URL 或本地映射时添加图标 View 和 8dp 间距，彻底删除透明 20dp 占位分支；`ActivityIconView` 初始 Gone，只在本地/缓存/网络 bitmap 成功显示，加载失败/换图时隐藏，不画假图/色块。最终 `Resources/drawable-nodpi` 有 **23 个真实 `act_*` 文件（22 PNG + 1 WebP）**，`LocalActivityIconRes` 只映射实际存在的 23 个资源，其余键返回 null。在既有 21 个基础上，最终接入 `weeklyData`→`ww_weekly`（`act_ww_weekly.png`）与通行证等级/经验→`ww_battlepass`（`act_ww_battlepass.png`）；两文件逐字节保留 [leck995/WutheringWavesTool `d08a16ad…`](https://github.com/leck995/WutheringWavesTool/blob/d08a16ad35b3ee7d0e90118c454ebba964c83a0f/wwt-app/src/main/resources/cn/tealc/wutheringwavestool/image/kujiequ/weeklyInst.png) 的素材，用途由 FXML/ViewModel/语言绑定交叉确认，**属第三方可信度 B、非官方账号实测；作者 README 标称 MIT 但缺独立 LICENSE、打包游戏图片再分发授权未确认**。其余缺项不接入。见 [android-activity-icons.md](docs/android-activity-icons.md)。
- **诊断导出**：新增纯 Core `DiagnosticReportFormatter`，Android `AppDiagnostics.BuildExportReport` 只读原始 crash 文件/完整轮转日志后调用它。导出为机器可读小标题+易读内容：真实版本（Init 尽早取 PackageInfo，不等到首次 Render）、元信息、原始记录/唯一异常计数、同异常跨 handler 合并的次数与首次/最近时间、终止/handler 标志、完整异常消息与最内层因果栈（仅折叠相邻重复 frame）、SlowOp/Jank 汇总及上下文、关键时间线、折叠说明。保留全部唯一异常完整栈与正常/未来/损坏记录容错；预算只折可选时间线。原始 `diagnostic.log` 轮转和每次 crash 原文件内容/写入逻辑不改；复制/导出提示精简字节数及异常组数。

### 离线验证

- 新增 `tests/CheckinHub.Tests`（net10.0 console harness，引用 Core，无网络/无新增第三方测试包）。最终 `RESULT passed=31 failed=0`、退出码 0：涵盖展示模型各类；历战余响剩余 0/2/3/超限/负值边界及所有文案不出现已领取/已领完/已完成；未开放开关默认/过滤/时间边界/输入不变及提醒候选谓词；五个游戏解析分支（含 0/上限/未达标/达标/可领/已领/歧义派遣/未开放乐土）；**最终补充回归**：Kuro 周本/通行证等高值计数只报已达标或中性计数、按响应字段核对 `ww_weekly`/`ww_battlepass`/`ww_active` 图标键；Skland 日常/周常/终末地积分只已达标、公开招募槽位仅报原始计数不推断完成、保全派驻双轨不当整体已完成、活动已通关/进行中/未开放/过期；Netease 福利袋 completed×applied 四态与 hasApply 别名；星铁签到 Finish/SignedToday/Unclaimed/DoubleUnopened、挑战 Finish/UnOpened/未来/进行/过期；概览缓存签名长度前缀无歧义并含 IconKey。诊断同异常双 handler 去重、多异常各自保留、旧/未来/损坏容错、长日志预算、无崩溃正常导出、完整因果栈、原始日志不变与 UTF-8 字节数。
- 命令：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo`；最终结果：`RESULT passed=31 failed=0`，退出码 0。最终运行输出在临时目录；`tests` 源码树只保留离线测试源码/工程，不交付生成日志、`bin`、`obj`。

### Release 构建证据

- 命令：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo -v minimal`；退出码 0，**0 errors / 121 warnings**，已有平台 API/过时/可空性等警告；最终构建耗时 `00:01:05.84`（.NET SDK 10.0.405；签名产物由工程 Release 流程生成）。
- APK（绝对路径）：`D:\why\CheckinHub\src\CheckinHub.Android\bin\Release\net10.0-android\com.checkinhub.app-Signed.apk`
- 大小：**18,515,884 bytes（约 17.66 MiB）**；SHA-256：`76b8a90b75d54c64a0d6b5d8912cab43003c14db4b109fdb4c9a17370ef24f4c`。这是纳入最终语义回归、开关提醒侧、签名缓存与两项可信图标后的最终 Signed APK（2026-12-24 CST，构建产物修改时间 19:01:29 +08:00）；全面取代首轮 18,499,326 bytes / `580c88ee…`、二次返工 18,197,301 bytes / `e03ca879…` 的旧证据。
- 包：`com.checkinhub.app`，versionName 1.0.15，versionCode 17；`aapt2 dump badging` 实际返回该包名/版本/`minSdkVersion=24`/`targetSdkVersion=36`；`jarsigner -verify -verbose -certs <APK>` 退出码 0、报告已签名；`keytool -printcert -jarfile <APK>` 退出码 0，1 个证书 `CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`。最终签名检查用 jarsigner/keytool；本次未重新调用 apksigner，不据旧日志宣称重新实测了 v2/v3 方案。

### 未验证 / 风险

- 无真机/真实账号，未实测游戏接口即时返回、推送提醒、长时前台/后台切换动画或完整 UI 截图；编译、纯逻辑断言、签名/包元信息已实际检查，不等同于真机稳定性证明。
- `weekly_cocoon_cnt` **不再是口径冲突或不确定项**：纠正前一轮错误假定，现按外部证据作为剩余可获奖励次数。证据：[genshin.py StarRail Notes](https://seria.is-a.dev/genshin.py/pdoc/genshin/models/starrail/chronicle/notes.html) 将 `weekly_cocoon_cnt` 别名为 `remaining_weekly_discounts`（Remaining echo of war rewards）；[Starward issue #1874](https://github.com/Scighost/Starward/issues/1874) 指出米游社显示剩余 3/3 容易被误认已打三次；[docs.rs miHoYo-API notes.rs](https://docs.rs/miHoYo-API/0.1.9/src/miHoYo_API/model/starrail/notes.rs.html) 注释为可获奖励的计数。没有真实账号实测，界面按上述语义与离线断言验证。
- `accepted_epedition_num`、森空岛招募 `state` 与部分活动枚举仍未取得权威外部字段文档，按中性/显式状态保守显示。需真实响应校验并可能追加枚举。
- 图标仍缺项：绝区零每日活跃/周常/刮刮乐/录像店/悬赏，崩3每日训练/超弦/战场/虚境，鸣潮冥歌海墟/周常挑战，方舟日周任务/公招，终末地日周/通行证，阴阳师福利。最终缺项未拿到足够可靠且可合法再分发的素材，不接入、不留空位、不自绘。鸣潮周本与通行证等级/经验最终已接入两项第三方 B 素材，但非官方、授权未确认、未账号实测（详见图标文档）。
