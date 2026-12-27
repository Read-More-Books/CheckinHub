# 鸣潮 · 云工具页自动获取抽卡记录（v3.4 实现与验证记录）

状态：本文第 1–10 节是 v3.4 云工具功能的实现与历史验证记录。**v3.5（versionCode 41）是在其上的未发布修复候选**：登录窗超时关闭 / 中断续接 / 403 说明见第 11 节；仍未在真机或真实库洛账号上验收。第 10 节的星铁云游戏主入口属已被 v3.4 正式发布清理的历史候选，当前产品不包含它。

## 1. 先定方案：沿用现有原生工程

CheckinHub Android 已经是 **C# / .NET 10 for Android** 原生应用，不是空白的 Kotlin + Compose 工程。本次用同样的原生能力实现，不重写整个应用：

| 提示词中的建议 | 本仓库落地 | 原因 |
| --- | --- | --- |
| Kotlin + Compose | 现有 C# Android + 原生 View/控件 | 新流程直接接入已发布的抽卡页、主题、无障碍描述与返回键 |
| Android WebView | 原生 Android.Webkit.WebView + WebViewClient | 真正在应用内打开官方页面，不是外部浏览器 |
| Room | 现有 GachaRecordStore（按 game+uid 的私有 JSON、临时文件后覆盖、原子替换） | 已有 4 游戏、多 UID 长期档案；另建 Room 会分裂数据源 |
| OkHttp/Retrofit + Coroutines | 现有 GachaClient/HttpUtil + async/await/CancellationToken | 复用官方接口访问、取消和单测；协议已更新为当前公开前端所见 |
| iOS 降级 | 本仓库只有 Android 工程，本次不改 iOS | 不虚构 WKWebView 实现；如将来做 iOS，应另做官方登录与子框架请求可拦截性验证 |

**有意的数据结构差异**：沿用 GachaRecord 与 GachaStoredData，不增加第二套数据库；去重用「游戏+UID 分区 + 卡池+时间+ResourceId+名称+类型+稀有度」的**多重计数**（同一物品同一秒可能真的抽到两次，须保留两份，重复批次只补计数差）。未新增提示词里可选的 rawJson/source/createdAt 三个冗余列；预览与结果需要的新增/重复/各池最新时间在 Core 与界面均已实现。

## 2. 本次实际验证到的官方契约（不是猜测）

验证方式是匿名下载官方公开静态资源并只读分析，没有使用任何玩家账号、Cookie、签名密钥或抓包；原件只留在被忽略的 build/wuwa-cloud。

1. 入口 https://mc.kurogames.com/cloud/index.html#/tools 返回 200，公开云前端主包为 index-d9a70bd6.js；/tools 懒加载 tools-940c4e54.js。
2. tools 包里竖屏卡片是 **div.tool-item，内含 span.item-name「唤取记录」**；点击处理先判断官方登录状态，未登录调用官方登录组件，已登录才打开记录工具。登录组件是 **iframe.kr-sdk-iframe**，由官方 usercenter 页面负责。故自动点击只能点公开卡片，绝不能碰登录输入框。
3. 点击唤取记录后，云工具先调用自己的 /Message/GameRecordInfo 拿到当前会话的 playerId/recordId，再以公开配置的 GachaUrl 为底拼参数打开 iframe。当前公开配置给出的 GachaUrl 是 https://aki-gm-resources.aki-game.com/aki/gacha/index.html#/record；最终 iframe 地址的 query 含 svr_id、player_id、record_id、resources_id，及 lang/svr_area/gacha_type 等。WebView 在加载这个官方 iframe 时能读到请求 URL 副本。
4. 官方记录页公开主包 index-c53f6961.js 的版本为 1.0.0；懒加载的 index-8da20c69.js 才是实际客户端：CN 用 https://gmserver-api.aki-game2.com/gacha/record/query ，国际服 .net；请求是 POST JSON /gacha/record/query。
5. **真实请求体只有六项**：playerId、cardPoolId、cardPoolType（数字）、serverId、languageCode、recordId。其中捕获 URL 的 resources_id 在官方前端里正是 cardPoolId；player_id→playerId，svr_id→serverId。官方接受 code 0、200 或「成功」。当前公开前端没有向接口发送 page/size/end_id；一次返回该池全部可见记录，再在浏览器本地切片显示。
6. 当前官方枚举覆盖卡池 1–13；显示名已对齐（例如 1 角色活动唤取、12 角色忆旅唤取、13 武器忆旅唤取）。字段映射取自官方表格：resourceType、resourceId、name、time；qualityLevel 用于稀有度着色。现有 GachaRecord 的 Rank/Time/ItemType 等映射保持统一分析。

**因此没有编造“分页直到空页”。** 实际接口以卡池为单位取全量，本次实现为客户端按枚举 1–13 逐池请求；v3.4 候选初版池间隔为 350ms，v3.5 为降低短时连发被网关拒绝的概率放宽到默认 1200ms（测试可注入更短间隔），每个池一次只用刚取得的临时授权；中途非成功响应立即停为失败预览，不写盘，不把部分结果标成完整同步。如果官方以后确实改成真分页，应重新验证参数/游标/终止条件，再通过 WuwaCloudEndpointConfig 与协议层适配，而不是现在发送未经证实的 page/size。

## 3. 用户流程与状态

1. 抽卡记录 → 鸣潮 → 「云工具页自动获取」。
2. 应用打开自己的全屏对话框，内含官方工具页；显示「等待登录」。登录/短信/扫码全部由用户在官方 iframe 完成。应用不读取登录输入、不注入官方登录 iframe、不保存账号密码或验证码。
3. 官方 iframe 可见时持续等待，自动点击计时暂停；关闭后，顶层只执行配置/脚本允许的卡片点击（只对官方 mc.kurogames.com cloud/tools 页面）。当前卡片选择器是 div.tool-item + 精确文案「唤取记录」，并有精确可见文案兜底；都在 Assets/wuwa-cloud-page-config.json。
4. 未登录时第一次点卡片是唤起官方登录；登录后官方 iframe 关闭，再自动点一次。若约 30 秒（可配置）仍未成功，明确显示：「没有检测到唤取记录页面，请手动点击页面中的「唤取记录」卡片一次，其余由 App 完成。」手动点后仍由同一个只读监听捕获。
5. WebViewClient.ShouldInterceptRequest 只读查看 request.Url 副本，严格校验：HTTPS、精确允许的官方资源主机、/aki/gacha 路径及四项 query。返回 null，始终让真实页面请求照常发出；无伪造响应、无请求改写、无证书绕过、无无障碍/ADB/Root。
6. 捕获对象只在内存。原生 HttpClient 调官方记录接口，界面显示各池进度。原始捕获 URL 不进入日志、WebView 历史之外的自有存储、异常文案或导出；捕获类 ToString 也脱敏。
7. 成功拉完先显示原生「同步预览 · 鸣潮」：新增 N 条、跳过重复 M 条、各池最新时间，并明确本机尚未改动。用户点「确认保存到本机」才调用 CommitWuwaPreview；取消不改文件。没有新增时不提供写盘确认。
8. 确认保存且写入成功后自动切到「记录与分析」并滚到顶部，显示「同步完成」和本机分析；提交前取消不切页。断网、官方非成功码、授权过期、空数据、取消均在写入前停止；已有本机文件不动。重复保存同一预览为零写盘幂等。失败文案给出下一步：重新登录/重新打开记录、稍后重试、重新加载或改用粘贴链接。
9. 页面加载错误/接口不可用/用户随时可点「改用粘贴链接」到原手动入口；手动解析也补上 resources_id 与官方标签，服务层修正了 WuWa 被旧 authkey 空值守卫误拒的问题（旧测试只测解析单测，未覆盖端到端，本次补上）。

## 4. 隐私与导出

- 默认「保留登录状态供下次使用」不勾选，值存为本地布尔偏好。开始新会话前若为关闭状态，清 WebView cookies/localStorage；会话结束再次清除。勾选时才 Flush 系统 WebView 的 Cookie，不把 Cookie/令牌抄进应用偏好、日志或数据库。抽卡页有「清除保留的网页登录状态」撤销。
- 不把 CookieManager 中的值读出来；没有 getCookie/序列化会话代码。登录态仅由系统 WebView 持有，因此官方过期/验证仍以官方为准。
- 已保存的鸣潮记录可另导出 CSV（本机所有鸣潮 UID，UTF-8 BOM，表头 uid,pool_type,pool_name,item_name,item_type,rarity,time,resource_id）。CSV 只读已确认的 GachaRecordStore 数据；未确认预览不会出现在导出。对以 = + - @ 等开头的文本做公式注入防护，逗号引号换行按 CSV 规范转义。
- 原有「导出本机抽卡档案（长期备份）」继续保留；鸣潮没有随意外冒称 UIGF，本版提供的是通用 CSV。
- Android 截图、真机剪贴板、输入法、无障碍服务均未接入；临时授权不会上传到 CheckinHub 的任何服务器。

## 5. 文件结构与职责

- src/CheckinHub.Core/Services/WuwaCloud.cs：WuwaCloudEndpointConfig/Defaults；WuwaCloudCapture/CapturePolicy（严格解析、脱敏 ToString/日志形状）；WuwaGachaProtocol（当前官方六字段请求体、成功判定、响应行映射）；WuwaSyncPreview/WuwaPoolPreview；WuwaGachaMerger.Preview 多重计数增量预览。
- src/CheckinHub.Core/Services/GachaClient.cs：可注入端点配置；WuWa 改为官方逐池 POST、严格完整状态、350ms 间隔，不再凭旧猜测。
- src/CheckinHub.Core/Services/GachaService.cs：修正 WuWa 只读授权守卫；PreviewWuwaCloudAsync 只读且不写；CommitWuwaPreview 用户确认后的原子追加/零写盘幂等；ExportWuwaCsv。
- src/CheckinHub.Core/Services/GachaShareLink.cs：手动兜底也读 resources_id 与当前格式。
- src/CheckinHub.Core/Services/WuwaGachaCsv.cs：纯本机 CSV 构建/BOM/转义。
- src/CheckinHub.Core/Models/GachaRecord.cs：鸣潮卡池 1–13 显示名对齐当前官方枚举。
- src/CheckinHub.Android/Assets/wuwa-cloud-page-config.json：入口、选择器、文案、轮询/超时全部集中。
- src/CheckinHub.Android/Platform/WuwaCloudPageConfig.cs：资产读取校验；小体量只读探测/点击脚本（限制顶层官方主机，不读取 iframe/cookie）。
- src/CheckinHub.Android/MainActivity.WuwaCloud.cs：对话框、WebView 安全设置、ShouldInterceptRequest 旁路、自动点击状态机、内存捕获、预览确认、清理和偏好；原生失败/降级 UI。
- src/CheckinHub.Android/MainActivity.Gacha.cs：仅 WuWa 的主按钮、清除登录按钮、确认后刷新、CSV 入口。
- src/CheckinHub.Android/MainActivity.GachaGuide.cs：WuWa 改为自动获取步骤；HSR 原有分享链接教程保持独立。
- src/CheckinHub.Android/MainActivity.GachaFile.cs：CSV 的 SAF 保存位置选择与写出。
- src/CheckinHub.Android/MainActivity.cs：OnDestroy 释放会话。
- tests/CheckinHub.Tests/Round19WuwaCloudTests.cs：Round19/R26 六组测试，Round18 旧 WuWa 教程断言更新为新主流程、版本基线更新为 v3.4/40。

## 6. 关键风险和需要用户/真机确认的假设

1. **未真机实测官方登录是否能在应用内 WebView 顺利完成**（包括短信验证、扫码是否被官方配置允许在该环境使用）。公开前端是标准网页 iframe；但官方可能按 UA、设备、验证码或风控改变行为。应用只显示官方页面，需要人工完成其要求的验证，不做绕过。
2. **未用真实账号验证 ShouldInterceptRequest 能收到该跨源 iframe 的首个文档请求及之后的内容安全策略行为**。这是 Android WebView 的既定回调路径，且官方公开代码直出可预期的 URL，但没有设备就只是代码级/静态验证。若实际没有回调，手动点击也无法被宿主看到时仍可手动粘贴官方链接；不宣称已真机跑通。
3. **登录完成是启发式**：观察官方 iframe.kr-sdk-iframe 从可见到不可见后继续尝试点卡片，未读取登录凭据或直接判断账号状态。用户取消登录、网页长时间显示其他浮层时可能误判并走手动点击提示。选择器与 30 秒窗口可调；若官方改 DOM，修改 JSON 后用新配置重新验证。
4. **临时授权有效期/一次性规则由官方控制，未测实际寿命**。拿到后立即用；失败提示重新走官方入口。应用不缓存 record_id/resources_id 到磁盘；多次导出/日志/Tips 不含授权。
5. **官方查询接口没有带账号的正向实测**：六字段/成功码/字段来自当前官方公开前端；只对本地 loopback 模拟服务发过真实 HttpClient 请求，没有向官方提交伪造或撞库请求。真实账号是否有返回码差异、频率限制或额外校验需真机确认。
6. **默认不保留登录会清理系统 WebView 的全部 Cookie/站点数据**：本应用其他 WebView 登录（如网易大神交换）本就自行准备独立 Cookie，不依赖长期会话；若未来加入其他持久 WebView 登录，需要改成多 Profile/隔离实例。当前没有证据表明会破坏其他功能，但未真机回归。
7. 版本仅本地候选，未改线上更新清单或下载页。无真机不能用离线测试声称验收全部通过。

## 7. 已做验证（可复跑）

- dotnet run --project tests/CheckinHub.Tests -c Release --no-restore：**EXIT 0，passed=204 failed=0**（云获取首轮六组仍保留；后续加七组抽卡图鉴/分页回归，见第8节；再加 Round21 七组星铁六池读取与登录方法布局回归，见第9节）。新增六组覆盖：捕获允许/拒绝矩阵与脱敏；官方六字段协议/无伪造分页；真实 HttpClient 对 loopback 模拟官方服务的 13 池全流程（只本地、非官方账号）；预览不写文件/确认只追加/重复零写盘/失败不提交；Android 接线/只读旁路/默认不保留/文案与按钮；CSV 已确认数据/转义/公式注入/BOM/不含授权。
- JS 静态与模拟：从实际 C# 脚本提取 Probe/Click 到 build/wuwa-cloud，node --check 两个 EXIT 0；mock DOM 下就绪(flags=3,click=true)、登录 iframe 可见(flags=7,不点击)、目标缺失(flags=1)、非官方 host(flags=0)通过。它只验证脚本逻辑，不等于网页真机测试。
- dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -f net10.0-android --no-restore --no-incremental -v:minimal：**EXIT 0，0 errors / 137 warnings**（与 v3.3.01 原警告数持平，新增 WuWa/HSR/界面文件无编译警告）。
- 本地候选 build/wuwa-v34/CheckinHub-3.4.apk：本阶段中间构建 25,208,030 bytes / SHA-256 160cd23a… 已被后续同候选返工取代；最终为 **25,224,414 bytes** / **62e67b246b750a0aeecb28f77452ece773c15aa63b9ae62a8e44101e8bb30c16**（见第10节）。同正式证书、v2/v3、zipalign、aapt2 versionCode40/3.4 均通过。
- 未做：真实库洛账号登录/短信/扫码、真实唤取 iframe 拦截、官方接口带授权正向请求、真机安装升级、不同厂商 ROM WebView、各卡池实际返回全量、官方风控验证、CSV 在 Excel/WPS 实际打开、真机夜间/字号/软键盘布局。发布前必须补这些。

## 8. 并入同一未发布 v3.4 候选：图鉴全面纠错与读取/记录双分页

- **严重错图修复**：旧鸣潮图鉴按 BBS name/contentUrl 顺序编号，源记录错配导致绯雪显示陆·赫斯等连锁错误；改为官方 v4.0 ID 索引资源快照（归档 SHA-256 096382ed3524675b95a88e22129a4f0a40e90c1c83ac419b1b31c7c23c707415，catalog SHA-256 939499b15aec8a95e02c32fd036f5b62266671337b61322153ae09170b581f2b）。111 个新 256×256 RGBA WebP（55 五星角色 + 56 五星武器族，其中 3 个投影独立标注）全部命名为 wuwa_<resourceId>.webp；旧 107 个错名资产全部删除。GachaGe 仅作独立只读核对，不进入产品或生成输入。
- **ID 优先查找**：GachaOfficialIconCatalog.Find/AssetPath 新增可选 resourceId；鸣潮有 ID 只认 ID，未知 ID 不按名称猜；仅缺 ID 的旧/手工记录用 103 个唯一核验名称兜底，四组同名多形态漂泊者名称兜底返回 null，必须由 ID 选择。GachaFiveStarRecord.ResourceId 由分析器从 GachaRecord 透传，主界面最近出金与卡池最近出金两处都传 ID。
- **全量审计其他三游戏**：原神157、星铁151、绝区零104 条目对官方 Wiki 元数据 + GachaGe 各游戏内嵌独立字典核对（810 张参考图只存 build）；原神七元素旅行者括号写法、HSR 开拓者连字符写法补兼容别名；修正官方 Wiki 把 zzz_w_003 标作「星韵流转」的错字，产品与官方3.4公告/oracle 一致为「星韵流彩」，旧拼写只留别名。HSR 7 个、ZZZ 1 个较新官方条目未被 oracle 收录但已按官方资料逐项确认。412 个其他游戏素材字节未改。最终523 WebP逐文件解码/哈希，无不明重复。
- **两页信息架构**：见 MainActivity.Gacha.cs 的 GachaInfoTab{Read,Results}/BuildGachaInfoTabs/JumpToGachaTop，MainActivity.Pages.cs 的归零标志，MainActivity.cs 的进入页默认。四个游戏选择下只在读取页构建导入控件/进度/授权文案/导出，在结果页构建总览/月度/最近出金/卡池进度，互斥不重复。进入页无记录读取/有记录结果；切游戏重设；手选页签不被普通重绘覆盖。手动读取 Ok、CheckinHub 档案合并成功、云工具「确认保存到本机」提交 Ok 后切结果并滚顶；取消预览、失败、空数据、零新增不提交时留读取，本机既有结果不动。手点空结果只显示说明和「去读取记录」。
- **该阶段验证**：图鉴/分页阶段197 passed；并入第9节星铁六池后204 passed，当时中间 APK 25,208,030 bytes / 160cd23a…；后续第10节并入启动居中、星铁云游戏与共用登录保留后，最终210 passed，最终 APK 25,224,414 bytes / 2e35dc35…。本段数字仅保留各阶段顺序，不再代表最终候选。
- **设备边界**：页签点按/自动切页/滚动/读屏选中态与更新后的更清晰256px官方美术实际栅格未在真机看过；仍为未发布、未提交的本地候选。线上 v3.3.01、README/index/update feed 未改。

## 9. 同一候选继续并入：登录直读同级布局与星铁六池读取（2026-12-27）

- **原神/绝区零登录直读**：`MainActivity.GachaLogin.cs` 删除按钮上方的小号紫色标题，主按钮本身固定叫「登录直读」，Primary、整行 MatchParent 42dp，与下方 Secondary 备份入口同级；已登录/首次扫码/多账号状态改在按钮下说明，切换账号仍是次动作。两游戏共用 `SupportsDirectLogin` 分支，原扫码只读授权和内存 token 边界未改。
- **星铁六池读取（协议阶段）**：新增 HsrGachaProtocol.cs 与 GachaClient.FetchHsrAsync，支持11角色活动、12光锥活动、1常驻、2新手、21角色联动、22光锥联动。普通池/联动池分别走 getGachaLog / getLdGachaLog，按官方降序 ID 游标分页、size20、严格校验；全清才 Ok，部分失败保留真实记录但标未完整，空/过期/畸形不伪造。修正链接 literal + 与 &amp; 解析。当时采用手动官方链接主入口；第10节已改为与鸣潮同级的手机官方云游戏自动读取，六池协议完整保留。
- **第9阶段验证（已是历史中间数字）**：当时204 passed，Release 0 errors/137 warnings，中间 APK 25,208,030 bytes / 160cd23a…。最终验证以第10节为准。

## 10. 最终发布前返工：启动整组标志居中、星铁云游戏自动读取、共用登录保留（2026-12-27）

- **启动加载页**：旧版只让暖纸徽标位于整窗中心，字标、说明和七格信号堆在下面使整组视觉重心偏低。现由 LaunchView 共享 DaymarkArt.TileHalfRatio 取得底纸半径，用 Paint.GetTextBounds 量实际字标/说明墨迹高度，并预留信号槽，以 centerY += (tileHalf - lockupBottom) / 2f 平移整组；顶部与底部相对整窗中点严格等距。品牌帧和加载骨架同位置；横轴仍以 DecorView 中心换算、不更改业务页 inset。只通过源码断言与数值验算，无真机截图栅格。
- **星铁主方法最终改为手机内官方云游戏**：抽卡页星铁标题下整行 Primary「云游戏自动读取」→ StartHsrCloudImport → 原生全屏横屏云窗载入固定 https://sr.mihoyo.com/cloud/#/ 。用户在官方页面完成登录、排队并打开一次任意跃迁历史的「查看详情」；CloudWebClient.ShouldInterceptRequest 只读看 URL 副本，始终返回 null。命中严格白名单后内存 HsrCloudCapture 交既有 RunGachaFetchAsync("hsr") 真实读取六池并原子保存；成功由真实结果 Ok 才切结果页，失败/空/过期/取消不假成功、不删旧记录。无需电脑、无需复制网址；「改用粘贴链接」是显式次级兜底。
- **新 [HsrCloudCapture.cs](../src/CheckinHub.Core/Services/HsrCloudCapture.cs) 安全校验**：只接受 HTTPS 默认端口、无 userinfo、精确主机 public-operation-hkrpg.mihoyo.com 与精确普通/联动官方路径；要求 game_biz=hkrpg_cn、region=prod_gf_cn、数字 authkey_ver/sign_type、完整长度 authkey，拒绝控制符/空白/冲突重复/异服/他游戏/畸形/片段等。literal + 与百分号编码字符保留。捕获 ToString redacted；不给 UI 可复制原始网址。
- **新 MainActivity.HsrCloud.cs**：原生全屏云窗、移动 Chrome UA、JS/DOM/数据库/第三方 Cookie；临时横屏与沉浸式并保护会话不因配置变化重建，退出恢复方向/系统栏；关闭取消抓取并销毁 WebView。不注入 JS、不自动点击游戏、不改写请求或响应、不读取 cookie/密码/验证码、不写日志、不复制剪贴板、不上传授权。
- **登录保留共用**：WebView 存储整个应用共用，故鸣潮与星铁改为共用 wuwa_cloud_keep_login 布尔和同一清除按钮；两个复选框都标「保留官方网页登录（两游戏共用·默认关闭）」。默认清、主动保留才 Flush；清除只影响系统网页登录，不动本机抽卡记录。除布尔外不保存任何凭据。
- **最终验证（取代此前一切中间候选数字）**：离线 **213 passed / 0 failed**，新增 Round22LaunchCenterHsrCloudTests 六组并更新旧 HSR/启动断言，后续同候选追加 Round23 三组微信查询交接（210 为追加前阶段值）；强制 Release **0 errors / 137 warnings**，改动文件无新增警告；最终 APK **25,224,414 bytes**，SHA-256 **62e67b246b750a0aeecb28f77452ece773c15aa63b9ae62a8e44101e8bb30c16**；apksigner v2/v3 true（同正式证书）、zipalign、versionCode40/3.4、ZIP805项 CRC 与523 WebP一致。Release arm64/x64 linked Android/Core 保留 StartHsrCloudImport、HsrCloudCapturePolicy、云游戏自动读取、HsrGachaProtocol、FetchHsrAsync 等符号。未发布、未提交、未改线上清单。
- **未验证**：无真机/真实账号。官方云星铁在目标手机本应用 WebView 的登录、排队、横屏/键盘表现、打开历史时是否实际触发可旁听请求、带真实授权六池返回与联动/风控均未实测。公开 HoYoGet-Next 的同一路线不构成对本应用云窗的设备验收；离线协议、静态接线与签名/哈希仅证明实现边界。若官方页面不可用或改版会明确失败并可手动兜底。

## 11. v3.5 修复：登录窗超时自行关闭、切应用后不能续接、403 报错（未发布候选）

**用户现象**：点击登录接收短信验证码时云工具窗“意外关闭”，验证码仍能收到；重新登录后再打开唤取记录失败并显示 403。用户提供的 v3.4 精简诊断只有 SlowOp/Jank 与 `OnTrimMemory level=UiHidden(20)`，0 份 crash、0 条异常记录。

- **从官方当前公开前端读到的机制**：云主包 `index-d9a70bd6.js`、`tools-940c4e54.js`、`modal-0a071ac8.js` 与官方 H5 SDK `usercenter.kurogames.com/pro/h5_sdk/index.html` 的 `assets/index.a5d8ef39.js` 中，iframe 初始化超时常量为 12 秒；超时会走 `Modal.hideLoading`、提示「操作超时，请稍后再试。」并隐藏 `.kr-sdk-iframe`、清理监听并 reject。计时到登录界面 `onShowView` 为止，不是整段等短信的时间；所以“初始化慢”确实会让官方登录组件自行关闭，但本例是否正是这次超时，没有真机日志不能下定论。另：官方 `login()` 有 `loginPedding`，重复调用在挂起期间直接返回；旧版 App 首次点击后若 iframe 未及时出现，或登录窗关闭后很快再次点击，最多 2 次就可能把重开机会错过。诊断的 `OnTrimMemory UiHidden` 与 0 crash 也不能排除切到短信/通知栏时系统回收后台 Activity 或 WebView 渲染进程（这类回收不会留下 crash 文件）。
- **登录窗 / 中断恢复**：自动点击改为有界状态机：点击后给官方 SDK 15 秒创建登录 iframe，期间不重复点击；若检测到登录 iframe 曾显示，关闭后至少再给一次重开机会；最多 6 次自动点击，仍不行就明确请用户手动点一次「唤取记录」卡片。状态文字直接说明官方登录窗若超时关闭会自动重新打开、验证码可下拉通知栏查看。开始云工具时只写一个非敏感布尔 `wuwa_cloud_pending_import`：若用户主动关闭 / 改用粘贴 / 取消，则清掉；若只是切到短信 App 导致 Activity/进程被系统回收，下次启动自动回到抽卡→鸣潮→读取并重新打开云工具，用户不必重新找入口。
- **403 的诚实归因与止血**：无法在本机匿名复现用户看到的 403。公开官方 gacha 页的 Axios 只带 `Content-Type: application/json`，请求 `gmserver-api.aki-game2.com/gacha/record/query`，且页面只按用户选择的单个卡池请求；本地匿名访问记录接口返回的是 HTTP 200 JSON（如 code -4），官方资源页也返回 200，未拿真实授权请求。旧版 `GachaClient.PostWithRetryAsync` 会把任何非 2xx（包括 403/429）连续重试 3 次，再返回 null，上层只映射成 `NetworkError`，界面不会显示 403；这既误导又可能放大风控。因此 403 可能来自官方记录接口 / Kong 网关限流或 WAF，也可能来自 WebView 主页面被拒，具体层级未实测确认。v3.5 改为：记录接口 HTTP 403/429 不再重试并明确显示「403（拒绝访问）/请求较多」及等待几分钟、重新从官方页打开唤取记录的建议；HTTP 200 里的 code 403/429 或「频繁 / 限流」也优先归类 RateLimited，不再被首池过期启发式误报成授权过期；请求头对齐官方记录页来源（`Origin` / `Referer` 指向 `aki-gm-resources.aki-game.com`）并使用浏览器型 WebView UA；13 池顺序请求间隔从 350ms 放宽到 1200ms；WebView 主框架收到 403/429 时在状态区解释可能为临时风控或网页会话失效，建议先重新加载、仍失败改用粘贴链接且不要连续重试。
- **仍需真实设备/账号确认**：以上是源码/公开前端契约/本地 loopback 测试可证明的修复，不声称已在 OPPO PGBM10 或真实库洛账号上验收 403 已消失。若 403 来自账号或出口 IP 的短时风控，等待与解除官方验证仍由平台控制；App 不再重试轰炸、不再把 403 说成网络异常，并保留手动粘贴链接兜底。
