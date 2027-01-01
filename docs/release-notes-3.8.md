# CheckinHub v3.8 发布说明

**版本判定：中改／功能迭代 +0.1，v3.7.10 → v3.8，versionCode 59→60。** 同时改变明日方舟／终末地用户可见的 UP／歪判定口径与卡池说明，并新增可在设置关闭、随诊断日志导出的结构化脱敏读取诊断模块；涉及目录数据、判定引擎、设置与网络诊断多个模块，按中改档 +0.1，不重做主信息架构或视觉体系。

## 本版内容

### 1. 明日方舟：UP／歪改由官方卡池 ID 绑定的该池官方名单判定

- 新增随包目录 [GachaArknightsPoolCatalog.generated.cs](../src/CheckinHub.Core/Services/GachaArknightsPoolCatalog.generated.cs)：来自方舟客户端 gamedata `gacha_table.json`（官方客户端数据镜像 yuanyan3060/ArknightsGameResource）的 470 个官方卡池 ID、卡池名、`gachaRuleType`、开放／结束时间；UP 六星名单取 PRTS `gacha_table.json` 各池 `detailInfo.upCharInfo` 的六星条目，名称由官方 `character_table.json` 解析。405 个池带显式静态六星 UP 名单，共 129 个唯一干员 ID。
- 六星判定改为「官方记录 `poolId` + 干员 `charId`」是否命中该池 UP 名单：命中为 UP，未命中为歪；记录只有名称时才用该池官方 UP 名称作唯一回退。**不再使用日期窗、同名干员或同日其他开放卡池推断。** 旧的时间窗实现（`JudgeArknights` / `ArknightsUpNames` / `ArkWindows`）已从生成目录与界面全部移除。
- 卡池卡片直接显示「当期官方 UP 六星（按该池官方名单）：…」；卡池 ID 未收录，或该池在官方数据中没有固定 UP 六星名单（定向甄选、跨年欢庆、部分中坚／联合／前路回响等 65 个池）时，显示「该档期 UP 未收录（官方池 ID：…）」，判定保持未知，不强行标歪或 UP。
- 森空岛两游戏的未判定六星现在会计入卡池与总览的「未判定」数量；总览在只有未判定记录时显示「暂无」不歪率与原因说明，不再隐藏未知或把未知当歪。

### 2. 明日方舟：终末地 UP 说明补齐武器池并明确未收录池型

- 新增 [GachaEndfieldPoolCatalog.generated.cs](../src/CheckinHub.Core/Services/GachaEndfieldPoolCatalog.generated.cs)：来自官方卡池详情快照 `pool_config.json`，覆盖 21 个角色池（含基础、启程、联合、限定、重构及新增重构池）与 23 个武器池（含重构武器与历史 `weponbox` 拼写）。
- 限定／重构角色池继续只用官方单一 `up6CharId` 判 UP／非 UP（18 个）；武器池卡片新增显示「当期 UP 六星武器：…」；联合（辉光庆典）、标准、启程等没有单一 UP 项的池明确显示「该档期 UP 未收录（官方池型：… · 池 ID：…）」，不套用相邻活动。武器六星不计入角色 UP／歪口径与未判定数量。
- 新活动未进入快照时仍显示未收录并记录官方池 ID／池型供后续补齐，不猜测。

### 3. 捕获明光口径

- 原神「捕获明光」仍无逐抽机制：官方抽卡记录只返回抽中角色，没有触发标记。界面在存在 UP／歪判定的原神记录下明确标注「捕获明光触发状态官方记录未提供，不逐抽标注」，不以非 UP 或连歪反推触发。

### 4. 结构化脱敏读取诊断（默认关闭，可导出）

- 设置 → 数据与安全 → 新增「结构化读取诊断」开关，默认关闭；开启后只写入应用私有目录 `data/diagnostics/gacha-diagnostics.json`，环形保留最近 6 次读取（每次上限 1200 条）。
- 在统一 HTTP 入口记录脱敏摘要：接口方法／主机／路径（剔除查询串与长令牌段）、HTTP 状态、业务码（`retcode`/`code`/`status`）、脱敏后的业务短消息、主列表条目数、字段名（顶层、`data.*`、首条 `item.*`）、白名单查询参数（`gacha_type`/`pool_type`/`category`/`page`/`size`/`lang`/`region`），以及风控／限流相关响应头的**名称**（`X-Rpc-*`、`X-RateLimit-*`、`Set-Cookie` 等）。不记录查询串值、请求／响应头值、Cookie、令牌、响应正文或 UID；脱敏规则覆盖 `uid`/`phone`/`token`/`authkey`/`cookie` 等键值对、邮箱、长令牌与 6 位以上数字串。
- 方舟读取额外记录：官方分类数量与 `id=名称` 列表；每个分类每一页的条目数、`hasMore`、原始分页游标（`gachaTs`/`pos`）、本页出现过的官方卡池 ID 列表；协议异常／网络异常的稳定分支。
- 终末地读取额外记录：每个角色／武器来源每一页的条目数、`hasMore`、`seqId` 游标、官方卡池 ID 列表与来源序号。
- 每次同步结束写入逐条最高稀有度命中的判定清单：官方卡池 ID、物品资源 ID、命中时间、判定分支（如 `ark_up6_in_official_pool_list` / `ark_six_not_in_official_pool_up_list` / `ark_pool_has_no_static_up_list` / `ark_pool_not_in_official_table` / `ef_up6_match` / `ef_not_up6` / `ef_pool_has_no_single_up6` / `ef_pool_not_in_catalog` / `mihy_official_window_up` / `mihy_off_not_in_official_up` / `mihy_no_audited_window` / `wuwa_*` 等）与 UP／歪／未判定标记，并附一份计数汇总；UI 的 `[GachaVerdict]` 未判定日志同步带上分支。
- 「复制日志」「导出文件」在原有崩溃／卡顿／慢操作报告末尾自动附上结构化诊断段（已脱敏）；原有诊断设施与文件保持不变。

## 验证

- 离线回归：`dotnet run --project tests/CheckinHub.Tests -c Release` → **282 passed / 0 failed**（含 9 项新增 R56 用例：方舟 470 池目录与真实池 ID 判定、终末地角色／武器目录与判定边界、HTTP 摘要脱敏、诊断开关／环形保留／持久化／损坏恢复、方舟两分类同步的诊断与零凭据落盘、设置与源码接线）。
- Core Release 构建成功；Android Debug 与 Release 构建成功，Release **0 errors / 140 条既有警告**，无新增错误。
- 正式签名包：[dist/android/CheckinHub-3.8.apk](../dist/android/CheckinHub-3.8.apk)，**31,612,338 bytes**，SHA-256 `9e70b7d15cee605ff782ea5d17138d12e233f882aa4347305cfce7321ab40d74`；`apksigner verify` 通过（APK Signature Scheme v2、v3，签名证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`）；`aapt2 dump badging`：`versionCode=60 versionName=3.8`。
- 更新清单 [CheckinHub-update.json](update/CheckinHub-update.json) 与 [latest.json](update/latest.json) 已同步新版本号、文件名、大小与哈希。
- **Android 15（API 35）x86_64 模拟器冒烟验收（仅安装最终签名包）**：`adb install -r` 成功；冷启动进入总览无崩溃，进程存活；设置页底部显示 `v3.8` 与默认关闭的「结构化读取诊断」开关；点开后变绿，`am force-stop` 后冷重启重新进入设置仍保持开启（设置持久）。抽卡页读取模拟器内既有的合成档案（非真实账号）：方舟分类卡显示「该档期 UP 未收录（官方池 ID：normal_1 / limited_1）」与「暂无可判定的 UP／歪记录 · 未判定 2 条六星」，总览显示「暂无」不歪率与未判定 4；终末地卡池卡显示「当期 UP 六星：祀」「当期 UP 六星武器：唤月」「不歪率 0.0% · UP 0 · 歪（非 UP）3」及新口径说明。截图见 `build/r56-emulator-toggle-on.png`、`build/r56-emulator-toggle-persist.png`、`build/r56-emulator-gacha-ark-pools.png`、`build/r56-emulator-gacha-ef-pools.png`。

## 未完成与边界（不作为已修复交付）

- **方舟真实已登录账号响应的 `poolId` 与官方客户端卡池表 ID 的逐字对应尚未在真实账号上确认。** 本版目录与判定基于公开官方客户端数据镜像与 PRTS 卡池详情快照（参考实现 skland-bot 也直接用记录 `poolId` 匹配该表）。如果真实 `/history` 的 `poolId` 与该表不一致，相关池只会显示「该档期 UP 未收录」并保持未判定，不会乱标；请开启结构化读取诊断同步一次，对照 `gacha.ark.categories`、`gacha.ark.history` 的 `poolId`/`gachaTs`/`pos`/`hasMore` 与 `gacha.verdict` 分支确认后再宣称方舟全量精确。**仍需真实已登录账号的分类与分页响应。**
- **方舟始终只显示一个分类** 的客户端/官方原因未在本轮验证；诊断已能在下次真实读取时记录官方返回的分类数量、名称、每类条目数与分页游标。
- **终末地联合、标准、启程、武器等池型的 UP／歪判定与保底** 未实现：仅补齐了快照中的身份与 UP 名称展示，联合/标准/启程无单一 UP 项；未来新池型未收录时显示未收录。**[仍缺终末地官方游戏内保底规则页与真实新活动响应。]**
- **两游戏逐池垫抽／共享保底／刷新规则** 未实现，界面仍不推算「还差几抽」或跨池继承；目录中的 `RuleType` 与开放时间已随包，但未据此猜测保底共享组。
- **捕获明光逐抽触发** 未实现，官方抽卡记录无该字段。
- **米游社风控／自动领取被拦截** 未修复；本轮只为开启诊断后的通用 HTTP 请求补充脱敏业务码、接口路径与风控响应头名称，真实风控响应的 `retcode`、响应头与触发接口仍需开启诊断后复现取得。
- **新活动漏显示、图标链真机验证、完整真机验收与真实账号下的端到端抽卡读取** 未在本轮执行。本版 APK 已完成离线回归、Release 签名构建与签名／清单核对，并在 Android 15 模拟器用**合成档案**完成冷启动、设置持久与两游戏新标签的冒烟验收；**未在实体真机上验证，也未用真实已登录账号在模拟器中重跑在线读取**。
- 本版只落盘本地代码、文档、签名 APK 与更新清单；**未创建 git commit、未推送 GitHub/Gitee、未创建正式 Release、未执行匿名回读**。
