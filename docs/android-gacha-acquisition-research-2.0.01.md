# 抽卡记录获取：网络办法复核（2026-12-26，随 v2.0.01）

> 用户要求“在网络上寻找解决抽卡记录的办法”。本轮实际检索并读了官方规范、维护者答复和多个社区工具的 README/部分源码，区分 **核实到的证据** 与 **工具作者自述、尚未在本机复现**。本轮没有账号、真机或模拟器，`adb devices` 为空；没有安装/运行下面任何第三方工具，没有声称端到端成功。App 侧只沿用既有导入能力与 v2.0.01 的离线展示修复。

## 1. 先给结论：四条路各缺什么

| 游戏 | 本 App 现在能直接做什么 | 网络上找到的补充办法 | 不能假装已解决的 |
| --- | --- | --- | --- |
| 原神、绝区零 | 已保存的米游社会话一键/扫码→官方只读链接→官方记录接口；也可以导入备份或临时链接 | 本轮无须新增获取协议 | 不是所有账号风控都能直读，失败仍有备份/链接兜底 |
| 星铁 | 接受官方临时 authkey 链接；也可导入 UIGF v4.x（含 v4.2 文件已知三分区）或 SRGF v1.0 备份 | ① Windows 官方游戏日志→StarRailWarpExport→UIGF v4.1 文件→本 App 导入；② 安卓社区 HoYoGet Next 用 ADB/云游戏捕获临时链接→本 App 粘贴 | 没有找到可核实的新接口让本 App 只凭已存米游社 stoken 为星铁 genAuthKey；不能把链接读法包装成“账号直读已实现” |
| 鸣潮 | 接受官方短期分享链接里的 `record_id/player_id/serverId`，无需登录即可只读；历史已落本机后过期仍可分析 | 社区工具直接从新版 `Client.log` 取唤取 URL：电脑/安卓 Termux+Shizuku 的 convene-import 可输出 URL 给本 App；GoneTone 的跨平台分析器可在安卓靠 root/无线调试读日志并自己分析 | 官方没有给本 App 一个可核实的长期账号令牌换取记录的办法；UIGF 4.2 仍没有鸣潮分区，不能把鸣潮私有 JSON 冒充 UIGF |

**最实际的路径**：星铁长期留存优先用 PC 导出 UIGF 文件导入；没有 PC 的安卓用户可试 HoYoGet Next 的云星铁捕获或 Shizuku/Stellar ADB 日志捕获得到临时链接，再粘到本 App 的星铁输入区。鸣潮可先直接用本 App 的“使用分享链接”；想少手动取链接，可研究 GoneTone（独立分析）或 convene-import（取回链接后仍由本 App 分析）。

## 2. 星铁：为什么只能取临时链接，怎样绕过这个限制

### 2.1 权威规范与维护者答复

- [UIGF 官方规范](https://uigf.org/en/standards/uigf.html)（抓取于 2026-12-26）当前版本是 **v4.2**：v4.0 合并 SRGF 并加入绝区零，v4.1 加入星铁 v3.4 新池类型，v4.2 加入 Miliastra Wonderland（不是鸣潮）。文档的 gacha 分区与游戏覆盖仍围绕 `hk4e / hkrpg / nap`，没有 Wuthering Waves。规范本身定义的是**记录交换文件**，不是游戏记录签发接口。
- [UIGF-org issue #105](https://github.com/UIGF-org/UIGF-org.github.io/issues/105)：用户问能否通过米哈游通行证接口获取星铁 authkey。我经 GitHub API 读到了原答复：维护者 Lightczx 在 2025-07-27 答“没有”；贡献者 ShikiSuen 在 2026-07-02 补答“你只能用雲星穹鐵道藉由瀏覽器開發工具自己抓到抽卡記錄展示網址。”这说明至少到该日期，社区没有可照抄的账号令牌签发方案；它也点出一条不靠 PC 客户端的路线：**云星铁页面产生官方记录请求时捕获其 URL**。
- 这解释了为什么本 App 的 `GachaLoginService` 白名单只有原神/绝区零：旧版实测只证明这两个游戏 `genAuthKey` 可用，不能把端点形状外推到星铁。把星铁加入白名单或伪造云游戏令牌既无证据也不稳。

### 2.2 路线 A（优先推荐给有 PC 的星铁玩家）：PC 工具导出真实官方记录 → UIGF 文件导入

[biuuu/star-rail-warp-export](https://github.com/biuuu/star-rail-warp-export) 的[官方 README](https://github.com/biuuu/star-rail-warp-export/blob/master/README.md)说它是 Windows 64 位开源 Electron 工具：读取游戏日志或代理模式取得访问跃迁 API 的 authKey，再向官方读取记录。操作是打开游戏跃迁详情页，再点工具的“加载数据”。我克隆了该仓库并读了 `src/main/UIGFJson.js`：`exportUIGF` 写 `info.version: "v4.1"`、`hkrpg: []`，每条记录映射成 UIGF 字段，另有 SRGF 输出路径。**这是可核实的格式兼容，不是猜格式。**

落地步骤：Windows PC 上用社区工具读取自己的官方记录 → 导出 UIGF/SRGF JSON → 把文件传到手机 → CheckinHub「抽卡记录 → 星铁 → UIGF / SRGF 备份导入」→ 选择文件。本 App 的 `GachaFileImport` 在本地校验分区/UID/时间/稀有度/卡池，不执行文件内容里的代码，不联网补造记录；将来继续拉新记录需要再导出/合并，除非另一条路能持续提供临时链接。PC 工具本身本轮未运行，格式兼容只依据其源码与本 App 已有 v4.2/SRGF 测试。

### 2.3 路线 B（安卓手机可试）：HoYoGet Next 捕获云星铁或游戏日志里的临时链接

[VanillaNahida/HoYoGet-Next](https://github.com/VanillaNahida/HoYoGet-Next) 的 README（2026-12-26 读取）自述为 Kotlin + Jetpack Compose 的 GPL-3.0 开源安卓应用，一套覆盖三种获取方式。关键不是它“支持星铁登录”，而是：

- **账号登录获取只支持原神 / 绝区零**：米游社 OAuth 取 stoken→查询角色→DS 签名→`genAuthKey`。这再次证明星铁不在普通账号令牌路径里。
- **ADB 获取（全部米游，包含星铁）**：游戏打开抽卡历史页时把含 `authkey` 的地址写入 logcat；应用通过 Shizuku / Stellar 的 AIDL 用户服务或 Root 读 `logcat -d`、正则取出链接。README 明确提醒：没有在游戏内实际打开过抽卡历史页，日志里就不会出现 authkey。Shizuku/Stellar 需另行安装与授权；安卓 11 以下无线调试受限。
- **云游戏获取（原神 / 星铁）**：应用内 WebView 打开云游戏页面，通过 `shouldInterceptRequest` 捕获抽卡历史请求里的 authkey 链接并复制。要求云游戏页面可访问，且真的在网页里打开抽卡历史。README 没承诺固定概率或每个账号可用。

这条路线得到的是**官方临时链接**。如果本 App 的星铁页已能解析官方 mihoyo 记录链接（v1.4 起保留折叠的链接输入），将捕获的整条链接粘入即可交给既有官方读取路径，不需本 App 新增签发代码。但工具源码只部分阅读、未在当前环境安装/登录/抓包，因此这是**待你在手机上核实的社区路线**，不是“本 App 已实现云星铁抓取”。也不要把含 authkey 的完整链接发到群里、Issue 或截图。

### 2.4 路线 C：开发者工具手抓云星铁请求

UIGF 贡献者的答复给出最原始的办法：在浏览器开发者工具的 Network 中，在云星铁里打开跃迁历史，找官方记录 API 请求，复制其完整 URL。适合愿意手动操作、只需偶尔导出的人；链接短期有效，过期后重走一次。社区工具只是把这一步自动化。

## 3. 鸣潮：日志里有唤取 URL，社区已把它做成工具

本 App 的链接流程已是真实的官方接口读取，不因“粘贴”就矮人一等；痛点只是链接过期后要重取。本轮没有发现一个可核实的、只凭库街区/游戏账号长期令牌的原生直读方案，因此不改 Wuwa 登录结构；但找到了几种可减少手工的办法。

### 3.1 convene-import：取出最新唤取 URL，交给现有 App 分析

[convene-lab/convene-import](https://github.com/convene-lab/convene-import) README（2026-12-26 读取）明确提供三条路径：Windows PowerShell、Linux/macOS bash、**Android（Termux + Shizuku）**。Android 脚本读取游戏的 `Client.log`（经 Shizuku 的 `rish`，失败回退 `logcat`），本地解码新版日志并找最新 Convene Record URL，输出并复制到剪贴板；README 称脚本本身不发网络请求。它要求先在游戏打开过一次唤取历史，且在 Termux 配好 `rish`、`rish_shizuku.dex`；项目注明脚本从 WuWa Tracker 的导入脚本复制并修改。使用前应读脚本，因为 Windows 版会提权、可能临时改 `Engine.ini`/权限。**预期衔接**：在手机得到官方链接→粘到 CheckinHub 鸣潮的唤取链接输入→现有只读读取和本机保存。未在本环境运行 Termux/Shizuku 流程，有效期也不做新的固定时长承诺（社区工具提示可能短至约 1 小时，以官方为准）。

### 3.2 GoneTone Convene Gacha Analyzer：成熟的直接替代分析器

[GoneTone/wuthering-waves-convene-gacha-analyzer](https://github.com/GoneTone/wuthering-waves-convene-gacha-analyzer) README（2026-12-26 读取）说明它支持 Windows 与 Android。Android **不拦截网络**：它读鸣潮写入的日志找到唤取历史 URL；因安卓不允许普通应用直接读其他应用文件，需要 **root、Android 10 或更早的直接文件访问、或系统内置的无线调试授权**。Windows 版则按 Update 后在游戏里打开记录页，仅在那次更新捕获官方 API 请求，结束后恢复网络状态。数据保存在本机，之后复用仍有效的参数；过期会要求重开记录页。它自己有完整统计界面，README 未承诺把 URL 交给本 App 或导出 UIGF；因此把它作为**想直接看分析的替代工具**，不要假定导出的私有备份可被本 App 读取。它是本轮找到的较完整、跨平台的社区项目，但未实机验证。

### 3.3 其他线索与不推荐盲装的

- [scan252/aMC](https://github.com/scan252/aMC)：README 明确是 **macOS 原生版游戏**的 Python 命令行 MVP，能解密新版 `Client.log` 取 URL、官方 API 获取并本机保存/导出 JSON。它不是 Android 方案，也没说其 JSON 是 UIGF；macOS 用户可另行研究。
- [juliy819/wuwa-gacha-tool-android](https://github.com/juliy819/wuwa-gacha-tool-android)：README 自称能在内置 WebView 登录云鸣潮自动提取官方链接，也可粘贴；同时有 OneDrive 同步。其截图注明来自模拟器演示数据，属于较小的新项目，本轮未审计其抓取实现；列为可自行研究的实验性线索，不作为首选推荐或本 App 依赖。
- 搜索还出现若干 Windows/安卓抓日志工具（如 WuWa Tracker 的日志脚本、其他 Cloud/Shizuku 提取器）。名字多不等于可靠；本轮优先选择有公开源码/说明、原理可对上官方日志或云页面请求的方案，没有接入任何未知私有协议或第三方服务端来“代抓”。

## 4. UIGF v4.2 与本 App 的兼容边界

本轮重读规范确认 v4.2 是最新公开版本；本 App 原本的 Round10 回归已用 `info.version: "v4.2"` 的实际多游戏结构测试通过，**无需为了版本号改解析器**。它仍只读取已声明的 `hk4e / hkrpg / nap` 三个标准分区；v4.2 新纳入的 Miliastra Wonderland 不在本 App 的四个抽卡游戏范围；除标准三分区外的未知分区不当成可导入记录。v4.2 不是鸣潮标准，也没有解决星铁 authKey 签发。

## 5. 本轮落地与仍未验证

- **已落地**：把这四种游戏的可核实来源、可衔接导入格式与限制写入本调研；v2.0.01 继续保留既有直接读取/UIGF/SRGF 导入；离线修复官方出金图标与星铁同名卡池合并。用户可立即使用路线 A 的文件导入，或按 2.3/3.1 自行取得临时链接后使用现有链接入口。
- **未改动**：没有把任何社区工具打包进 APK，没有新增读取 logcat、截云游戏请求、安装 Shizuku 或上传账号凭据的逻辑，也没有声称星铁/鸣潮已能在本 App 内无需外部辅助地持续直读。
- **待实测**：本机无真机/模拟器；上述第三方工具没有在真实账号上跑通。它们可能因游戏更新、机型/系统限制、地区或云页面策略失效，以作者仓库更新与你的设备实测为准。链接是短期只读凭据，不写入 Issue/截图；过期后已导入本机的历史仍可分析。
