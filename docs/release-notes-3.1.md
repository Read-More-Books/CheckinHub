# CheckinHub Android v3.1 发布说明 · 分段打卡轨与抽卡长期档案

**版本判定：中改／功能迭代，v3.0 → v3.1（次版本 +0.1，修订位归零语义），Android versionCode 仅固定 34→35。** 用户选定进度条方向 A，并在四款游戏共享的抽卡记录模块加入长期档案导出、跨安装恢复、鸣潮离线导入与更清楚的保存口径：两项都是用户可感知的完整模块能力，超过局部修补；但不涉及全量视觉体系或主要信息架构重做，因此不取大改档。若日后改动达到[版本递增规则](versioning.md)的大改边界，主版本仍照规 +1；本次没有因为「已有小版本」而把实质功能压成 +0.01。

| 项目 | v3.1 |
| --- | --- |
| 版本名 / versionCode | **3.1 / 35**，Android 7.0+（minSdk24）/ target、compile36 |
| 归档 | `CheckinHub-3.1.apk`，**22,672,093 bytes**（约 21.62 MiB；比 v3.0 的 22,647,517 多 24,576 bytes） |
| APK SHA-256 | `e9c6ecf383de2b6c2977488d8de55e1daff4a14f23e35c1251730307b162c6da` |
| 更新清单 | `CheckinHub-update.json`，216 bytes，SHA-256 `b4efd7319a9e6f46161562fa1f33a7a32a026a273428d2045f5940442444dd83` |
| 清单绑定 | schema1 / version3.1 / tagv3.1 / versionCode35 / apkCheckinHub-3.1.apk / size22672093 / 上列 SHA-256 |
| 签名 | `com.checkinhub.app`，同 v2.0.x/v3.0 正式 release 证书，v2/v3 true，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4` |

v3.0 可应用内发现 versionCode35>34；同签名可覆盖并保留账号、签到、设置、抽卡历史。下文的「永久」只指记录在本机应用私有存储中无 TTL，直到用户卸载／清除应用数据或删除导出的备份文件；不是云同步或账号服务器永久托管。

## 1. 进度条方向 A：分段打卡轨已落地

你选了 **A（推荐）**。此前 [三方向提案](progress-indicator-proposal-v2.0.01.md)中「确认前不写进度实现」的状态到此结束；旧提案与旧对比图仍保留为历史，不改写为已实现。

**范围仍是实时信息的普通活动／日常／周常进度行（原 `BuildProgressRow`）**，把 5dp Android 原生条换成新的自绘 `ProgressRailView`；资源主卡、游戏战绩模式等其它仍使用原 `BuildInfoProgress` 的指标明确未改。抽卡统计条、签到／更新进度、领奖逻辑、适配器解析、接口请求也完全没改。

| 语义 | 小分母 1–6 | 大分母或特殊类别 | 文案／事实保持不变 |
| --- | --- | --- | --- |
| `Reward` 真正数完成数 | 每单位一枚圆角胶囊，先填前 N 格；每格填满后有勾 | max>6：12dp 连续渐变胶囊，不加碎格不给假节点 | 未达显示原当前/总数；只有适配器明确 Claimable 才「可领取」，Claimed「已领取」 |
| `Finished` / `Cleared` | 同样逐格；显式 Completed 可填满，勾表示该单位已计入 | max>6 可连续满条，明示达成时右侧有柔和终点 | 不改「已完成／已通关」判定 |
| `Accumulation` 达标/积分 | 逐格只表示单位已计入，不自动宣称奖励到账 | max>6 连续条；达标沿用「已达标」 | 显式 Claimable/Claimed 仍由原 Presenter 表述，不把目标条变成领奖按钮 |
| `Counter` | **永不逐格**，即使 max=2 也只用连续渐变，无勾无终点 | 夹到0..100%只为绘制；超过上限不叫目标达成 | 数字仍是计数，不加「还差」「已达标」 |
| `QuotaRemaining` / `RewardChancesRemaining` | 反向剩余语义：前 N 格柔和蓝实色＝**仍可用**，其余是可见暗槽，不盖完成勾、不用成功绿 | max>6 连续剩余比例；不画奖励终点 | 保留现有剩余数字、还可获取奖励/减半次数/已无可领取等文案 |
| `Unknown` / `Status` / max≤0 | **不创建轨道**，不把缺失补成0或100 | 同左 | 保留已有图标和事实文字 |

- **颜色与形态**：空槽是完整圆角形状 `InkAlpha(18)`＋细描边，非消失小点。正常进行／达标采用既有 `Palette.Accent → Palette.Info`；显式达成／可领取才提亮到 `Palette.Success → Palette.Accent2`；已领取保留勾但填色与勾降为可读的弱对比；剩余额度专用 `Palette.Info`，不调用 Success。深浅主题全部使用既有语义 token，不新增位图或字体。每日委托 4 项是真实 `finished_task_num / total_task_num` 的四个单位，不伪造四个任务名、逐项奖励或中间宝箱。
- **尺寸与动效**：分段高20dp、间隔4dp、圆角最多6dp；连续高12dp、胶囊半径6dp。每行最多6个槽；新视图首次出现以既有动效门控做一次 **200ms** 的揭示（ValueAnimator 用 Decel 标准曲线），已填格渐显、勾在对应格填满后淡入；系统关闭动效／减少动态、低端机或验证／加载中直接终态。没有循环呼吸、跑马灯、滚动数字或常驻动画；不会在后续刷新凭旧值闪回0。视图离屏取消并释放动画器；Paint/Rect 复用，渐变只在宽度/状态变化时重建，API24 使用安全的两色六参 `LinearGradient`。
- **无障碍**：轨道整体为一个可读信息节点，`ContentDescription` 由纯 Core Presenter 生成，例如「每日委托，进度 2/4，已填 2 格，共 4 格」；显式可领带「可领取」，剩余额度读「剩余额度…仍可用 N 格」。不逐格朗读，不说每格是奖励到账。轨道不是按钮、没有新增点击／触摸处理，领奖仍在游戏内。
- **架构**：规则在 [ProgressRail.cs](../src/CheckinHub.Core/Models/ProgressRail.cs) 的 `ProgressRailPresenter`，只读 `Kind/Current/Max/Reward/Completed`，不猜标题；Android [ProgressRailView.cs](../src/CheckinHub.Android/Ui/ProgressRailView.cs) 只负责画计划。[MainActivity.Info.cs](../src/CheckinHub.Android/MainActivity.Info.cs) 仅替换普通行的指示器，仍由既有 Presenter 决定右侧与详情文案。

## 2. 抽卡记录：过期的是链接授权，不是已经读到的记录

**先澄清已有行为**：v3.0 及之前，读取成功后的抽卡记录已经写入应用私有目录的 `gacha-records/{gameKey}-{uid}.json`，没有 TTL、不会因为24小时链接过期而消失；离线导入 UIGF/SRGF 同样写在这里。链接／登录态只用于本次抓取，从不写入记录存储。因此并不是「每天必须重新导入才能看」。但此前界面提示和缺口不够清楚，且**鸣潮没有离线文件导入**、用户也无法把本机记录作为独立备份长期留存。本版补齐这些实际缺口。

### 2.1 本版新增

- **长期档案导出**：抽卡页只要本机存在任一有效记录就显示「导出本机抽卡档案（长期备份）」。用系统 `ACTION_CREATE_DOCUMENT` 让你选择保存位置，写出 `CheckinHub-gacha-archive-日期.json`。包含**所有游戏、所有 UID** 的真实记录值快照，不联网、不请求存储权限、不自动上传。文件属你自己，可复制到云盘／电脑／硬盘长期留存；是否保留一年还是更久由你决定，软件不设到期日。
- **四游戏统一恢复**：同一套系统文件选择器导入新增识别本应用自有 `checkinhub-gacha-archive` schema1；原神、星铁、绝区零、鸣潮都能从档案恢复到空的新机／重装后目录。鸣潮新增可见的「导入 CheckinHub 抽卡档案」按钮；这不是把鸣潮私有 JSON 当 UIGF4.2，也不是新增 UIGF 支持。标准 UIGF v4/SRGF 原有支持保持原范围。
- **会合并、不覆盖**：再次导入按游戏归属到对应 UID；米游社系按真实数值 ID 去重，鸣潮按既有六元组计数取并集最大值。新快照可以新增，旧记录不会被截断、覆盖或删除；重复导入同一份不增重复条目。审计证明（`Complete`）与服务器完整度不被文件快照冒用：归档不写 Complete/UpdatedAt，恢复只把记录放回本机，不冒充刚完成一次官方全量同步。
- **文案明确**：读取区写「链接约24小时后过期。过期的是链接授权；读取后的记录长期保存在本机，不受链接过期影响。」并说明一次读取／导入后长期保留、不保存链接。读取失败或链接过期时，下方既有本机记录仍可查看分析；修复后再读取只新增缺的，不清空旧数据。

### 2.2 你该怎么选：一次获取可长期看，但新抽卡不会自动出现

- **星铁有 PC**：用你读到的 StarRailWarpExport 路线导出官方日志的 UIGF v4.1 → 本 App「选择 UIGF/SRGF 备份文件」。导入一次后这些记录永久留在本机；可以隔一两周或攒一段时间再导出一次新快照增量合并，**没有每天导入的硬要求**。不重新导出只是看不到导出之后的新抽，已有数据和统计不会过期。
- **星铁纯安卓**：通过 HoYoGet Next 云星铁／Shizuku等社区方式取得官方临时链接 → 本 App 现有星铁输入区读取一次，随后授权过期也只是不能再拉新记录，已读记录照常保存；之后想更新再从新链接读取，导入仍只增不删。第三方工具没有随 APK 打包或实跑。
- **鸣潮**：在游戏内打开唤取记录取得分享链接，直接在本 App 读取一次即可长期保存；或由 convene-import 等社区工具取出新官方链接再粘入。想在新抽卡后更新，需要那时的新链接／新快照；这是记录获取介质的有效期，不是本机档案过期。也可随时导出本应用档案留存，用本应用恢复，不需要再次找链接才能看旧记录。
- **原神／绝区零**：有可用登录态仍是一键读取；没有时仍可分享链接。已保存的登录态本身可能要求重验，记录仍不受影响。
- **边界**：已读取的本机档案没有服务器订阅，无法在你不提供新文件／新官方链接的情况下得知后来抽到了什么。一次导入不会把旧文件变成实时同步器；不需要「一天一次」，更新频率由你是否想纳入新记录决定。若卸载／清空应用数据会删应用私有目录，之前导出的外部档案文件可用于恢复；它包含你真实的抽卡名称、时间、UID 等，请像保存游戏记录一样自己保管，不要公开上传。文件不含 authkey、record_id、URL、Cookie/stoken，也不执行输入文件里的命令或路径。

归档格式、版本、自校验与合并证明见 [GachaArchive.cs](../src/CheckinHub.Core/Services/GachaArchive.cs)、[GachaFileImport.cs](../src/CheckinHub.Core/Services/GachaFileImport.cs)、[GachaService.cs](../src/CheckinHub.Core/Services/GachaService.cs)；Android 读写位于 [MainActivity.GachaFile.cs](../src/CheckinHub.Android/MainActivity.GachaFile.cs)。这是本应用私有备份格式，不是社区标准，不保证其他分析器能读；标准导出仍交给 UIGF/SRGF。格式版本不符、缺 sets、非法 UID、畸形记录有明确错误或跳过计数，不写半份坏数据。

## 3. 验证与边界

- **离线测试**：`dotnet run --project tests/CheckinHub.Tests -c Release --no-restore` → **RESULT passed=167 failed=0**。原160项全部保留（仅更新当前版本基线／文档保留旧见证），新增 Round16 七组：
  - Rail：Reward 的0/1/2/3/4格、未知领取不冒充可领、显式可领取与已领、超额夹取；Finished/Cleared/Accumulation/Counter及缺失字段；剩余额度0与满额不套成功语义；max>6连续、无假终点、读屏描述、绘制／动画／无点击源码契约。
  - Archive：四游戏多UID导出→全新目录无网络凭据恢复、无密钥/链接字段、跨四游戏的实际7条测试记录全部保留；旧数据十年后仍可读；重复导入幂等、增量只加新、部分快照不截断，鸣潮同样；坏schema/坏UID/坏记录/伪UIGF拒绝或跳过；Android持久化、SAF导出和界面入口契约。
- **Release**：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -f net10.0-android --no-restore -v:minimal` → **0 errors / 113 warnings**（与v3.0持平；新动画器可空警告已在最终构建前消除）。
- **产物**：signed APK逐字节归档，22,672,093 bytes、SHA-256及216-byte清单如上。zip 800条目 CRC检查无损坏、519个官方WebP仍在、旧四枚手绘游戏标记仍不存在。zipalign -c -v4 → Verification successful；apksigner verify --verbose --print-certs → Verifies，v2/v3 true，同正式证书；aapt2 dump badging → package com.checkinhub.app / versionCode35 / versionName3.1 / target36 / arm64-v8a+x86_64。
- **没有真机／模拟器验收**：当前环境无设备跑 Android instrumentation 或实际渲染。轨道勾画、分段在不同像素密度／深浅主题／字体放大下的最终观感、200ms动画手感、扬声器读屏顺序，以及系统文档选择器实际保存到云盘、覆盖安装后恢复等交互只经编译、纯逻辑及源码契约验证，需真机确认。归档恢复已验证真实 Core 临时目录；未调用真实 Android SAF／外部分享文件工具。没有新增权限、依赖、遥测或网络请求。原有米游社1034研究结论及未改的风控路径见 [研究报告](mihoyo-1034-risk-control-research.md)。

## 4. 发布记录

**发布与回验时间：2026-12-26（CST）。** 功能提交 `c078d69d0d3708e4067cbee6d3683c84f08205b5` 已推 GitHub main 与 Gitee master；annotated tag `v3.1` 对象 `1f6cc788406c296a1951b7e3dc82c92d704046d0` 指向它并推两端。Gitee Release **1519939**（非预发行，target master，created 2026-12-26T20:37:14+08:00），APK 附件 id **4373360** / 22,672,093 bytes、清单 id **4373361** / 216 bytes。GitHub Release **498397379**（node RE_kwDOWTPAn84dtPDD，非草稿/非预发行，published 2026-12-26T12:38:07Z），APK asset **946383043**、清单 **946383045**，API digest与大小均同上。

**两端匿名回验（桌面本机单次，不是手机速度或真机验收）**：仓库匿名 `/releases/latest` 均 HTTP200、tag v3.1、目标提交正确。Gitee APK 完整回下载 HTTP200、**22,672,093 bytes**、SHA-256 `e9c6ecf…b162c6da`，TTFB **0.926937 s** / 总 **10.956232 s** / 约 **2,069,333 B/s**；GitHub APK HTTP200、同大小同哈希，TTFB **3.302070 s** / 总 **12.401877 s** / 约 **1,828,118 B/s**。两份回下载 APK 与本机归档**逐字节一致**。Gitee 清单 HTTP200、**216 bytes**、SHA-256 `b4efd731…442444dd83`、TTFB **0.956393 s** / 总 **0.956665 s**；GitHub 清单同大小同哈希、TTFB **1.336606 s** / 总 **1.336906 s**；两份回下载清单与本地逐字节一致，schema1 / version3.1 / tagv3.1 / versionCode35 / apk名 / size22672093 / SHA-256 绑定为真（`MANIFEST_BINDS True`）。回读完最终发布记录后应仅余文档提交更新，资产与二进制不变；功能与产物验证边界仍以上文为准。