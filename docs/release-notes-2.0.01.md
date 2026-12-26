# CheckinHub Android v2.0.01 发布说明 · 官方出金美术、星铁单池标题与获取调研

**版本判定：小改 / 修订，按 [+0.01 规则](versioning.md) 从 v2.0 升到 v2.0.01（修订号两位），Android versionCode 32→33。** 这是抽卡记录正确性与展示的小范围修订：改用随包官方物品美术、纠正星铁同时开放卡池的标题归属、整理网络取证；没有新增需 +0.1 的获取功能模块。**进度条未改代码，只发表待确认方案。**

| 项目 | v2.0.01 |
| --- | --- |
| 适用平台 | Android 7.0+（minSdk 24）/ target、compile 36 |
| 版本名 / versionCode | **2.0.01 / 33** |
| 归档 | `CheckinHub-2.0.01.apk`，**22,590,173 bytes**（约 21.54 MiB；比 v2.0 的 18,170,118 多 4,420,055 bytes） |
| APK SHA-256 | `d8936b2e3551b67948d9f0aee8c52cef15c579f5bef6af7bbf6a9f4ea32883d7` |
| 完整性清单 | `CheckinHub-update.json`，225 bytes，SHA-256 `b127323d8749a964cc2039d5dfbd7690c7dc3c4304daec0a24520c53c6c3e37b` |
| 清单绑定 | schema 1 / version 2.0.01 / tag v2.0.01 / versionCode 33 / apk CheckinHub-2.0.01.apk / size 22590173 / 上列 SHA-256 |
| 签名 | 同包名 `com.checkinhub.app`、同一把 `release.keystore` 正式证书，v2/v3；证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4` |

v2.0 用户可由应用内更新发现 versionCode 33 > 32；旧到没有完整性门禁的版本请从下载页手动装当前版。与 v2.0 同签名同包名可覆盖并保留数据；真机安装和最终视觉观感尚未在本环境验证。

## 1. 出金记录以游戏官方角色 / 武器美术为主

- **最近出金**：每条最高稀有度物品左侧从 42dp 单色通用徽章改为 44dp 彩色官方图；**各卡池最近出金**从 14dp 单色类别符号改为 24dp 官方缩略图。名称、池/时间、垫抽、UP/歪仍保持原布局与语义色。
- **519 枚最高稀有度物品，离线随包**：原神角色 79 + 武器 78；星铁角色 76 + 光锥 75；绝区零代理人 52 + 音擎 52；鸣潮共鸣者 55 + 武器 52。角色类共 262、武器类共 257。只收官方 Wiki 最高稀有度栏目；不把三四星、未知或模糊匹配的名字硬配图。
- **来源真实且分游戏**：原神/星铁/绝区零来自米哈游官方 Wiki 公共栏目（`ys_obc` / `sr_wiki` / `zzz_wiki` 的公开只读内容列表，官方域 PNG）；鸣潮来自库街区官方 Wiki 公开目录 `api.kurobbs.com/wiki/core/catalogue/item/getPage` 的 1105/1106，官方 CDN PNG。2026-12-26 实取原始 JSON/图片保存取证；构建时等比归一到最长边 160px WebP（平均约 8.0 KB/枚），合计 **4,276,254 bytes**，APK 内 `assets/gacha-items/` 实有 519 个且全部 RIFF/WebP 有效。详细端点、数量、权利归属见 [第三方与官方资产说明](THIRD_PARTY_NOTICES.md)。
- **离线与诚实兜底**：`OfficialItemIconView` 只从 APK Assets 解码，内存 LRU 最多 64 张，无网络/热链/运行时库；解码失败或图鉴无此名时调用方回到原通用角色、武器、星形符号，不显示破图或别的人物。名称匹配统一首尾空格、空白与间隔号并接受官方别名，不做子串猜图；各游戏隔离，四星/跨作品同名测试不命中。
- **游戏级标识用官方游戏图**：游戏切换、读取导入标题、分析概览头改用原有随包官方游戏图标；删除 `ic_gacha_genshin/hsr/zzz/wuwa` 四个手绘近似标记。v2.0 的其余 43 枚通用语义图标未动；`ic_character/ic_weapon/ic_gacha` 仅作通用类别或兜底，不冒充游戏官方图。官方图版权归各自权利人，不是开源素材。

## 2. 星铁「一个池两个名字」：两份独立跃迁，不是一个池的别名

用户看到 `深海勿扰/芳华绝耀`，实际是星铁同期开放、各自有独立名称与官方图的**两张角色活动跃迁**。官方 `act_calendar` 把同档期角色池合在一条 `avatar_card_pool_list[].name` 的 `A/B` Label；v2.0 的 `OfficialBannerArtwork.Apply` 为避免重复，保留合并标题且不追加，所以界面把两个独立池误读成一条双名池。

v2.0.01 在 `gameKey == "hsr"` 的补图前先核对官方 Wiki 当期单池事实：

1. 只处理 `Section == Banner && BannerType == Character` 且标题含 `/`、`／` 等分隔的日历条目。
2. 每个分隔出的非空名字必须**全部**在官方 Wiki 找到、且 `pool[0].icon` 是通过 HTTPS 官方域校验的图；任一缺失/坏域就不拆，保留日历原文及大图。
3. 全部核实才原位替换为各自的单名 `ProgressStat`，分别采用该单池的官方首图与官方起止时间，保留类型、周期、计数与状态；不是把同一图复制两份。已拆出的单名项不会重复追加，重复刷新幂等。
4. 光锥池、常驻/复映、原神多 UP、绝区零分离等既有分支保持；不按名字相似度猜。

回归以真实 live HSR Wiki 的两条同档期单池与合成日历覆盖：拆后 `深海勿扰`、`芳华绝耀` 各一条并有各自官方图；全角斜杠同理；第二次 `Apply` 计数稳定；只核到其中一个时不拆、不覆盖原图；同名光锥图不串角色。**真机观感未验证。**

## 3. 进度条：只提案，等用户确认，没有改代码

已读现有 `BuildProgressRow` / `ProgressStatusPresenter`：每日委托是 `finished_task_num / total_task_num` 的 `Reward`，当前确实是 5dp 原生色条。问题根因是连续长度把离散次数、剩余额度和领奖状态混在一起；接口没有逐条委托名或中间奖励，不能假造节点。

- [进度条设计方案](progress-indicator-proposal-v2.0.01.md) · [方向对比板（合成示意，不是手机截图）](design/progress-v2.0.01/proposal.png)。
- A **分段打卡轨（推荐）**：每日委托 4 次→4 个等权圆角格，完成带勾；0/4、部分、可领取、已领取各完整状态，大总量退回连续轨道；剩余额度不套成功完成。
- B 渐变计量条（改动最保守）；C 环形计数器（最紧凑）；也可 A+B/A+C。请向交付者回复选择，确认前不改 `MainActivity.Info.cs`、进度控件、领奖逻辑。

## 4. 网络上怎样解决抽卡记录：有可走的路，也写清没验证的部分

调研与日期、来源见 [抽卡记录获取网络复核](android-gacha-acquisition-research-2.0.01.md)。要点：

- **星铁**：UIGF 维护者仍答复没有可照抄的账号令牌直读办法。可落地的是社区 PC 工具 `biuuu/star-rail-warp-export` 读官方日志/缓存得到 authKey→导出 **UIGF v4.1 文件**→本 App 既有文件导入。已读该工具源码确认输出 `version:"v4.1"` / `hkrpg`；本 App 的导入测试已覆盖 v4.2 多游戏结构。纯安卓可研究 **HoYoGet Next**：星铁走云星铁 WebView 请求捕获或 Shizuku/Stellar/Root 的 logcat，取得官方临时链接后粘入本 App 已保留的链接输入；它的账号登录路径仍仅原神/绝区零。
- **鸣潮**：官方短期链接已是本 App 的真实读取路径。新找到 `convene-lab/convene-import`：Windows/Linux/macOS/Android（Termux+Shizuku）读新版 `Client.log` 输出官方唤取 URL，安卓取出的链接预期可交给本 App 现有输入；`GoneTone` 的跨平台 Convene Analyzer 可直接在安卓靠 root/Android≤10 文件访问/无线调试读日志并自行分析（README 未承诺导出给本 App）。两者均为社区工具作者说明，本轮未安装运行，不是本 App 已内置。
- **UIGF** 最新规范 v4.2 仍只标准覆盖米家三游戏；v4.2 新增的 Miliastra Wonderland 不在本 App 四游戏范围，规范没有鸣潮分区。没有新增任何第三方工具、抓包、云令牌或未知格式解析进 APK。

## 5. 验证与发布回验

- **离线测试**：`dotnet run --project tests/CheckinHub.Tests -c Release --no-restore` → **RESULT passed=154 failed=0**。保留更新后的原 152 项（含 Round8/12/13 的当前版本基线 2.0.01/33）并加 Round14 两份测试：四游戏正例/别名/不命中与 519 个真实 WebP 容器检查；窗口与图鉴调用、回退、无网络依赖静态检查。
- **Android Release**：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -f net10.0-android --no-restore -v:minimal` → **0 errors / 113 warnings**。新自绘 View 初次编译的 `Path` 歧义已修正后重跑成功。
- **APK**：大小 22,590,173 bytes、SHA-256 如上；zip 完整性通过、519/519 `assets/gacha-items/*.webp` 与源一致、旧四枚手绘资源不再存在。`apksigner verify --verbose --print-certs` → Verifies，v2/v3 true，证书 SHA 同 v2.0；`zipalign -c -v 4` → Verification successful；`aapt2 dump badging` → package `com.checkinhub.app`、versionCode 33、versionName 2.0.01、targetSdk 36、native arm64-v8a/x86_64。
- **完整性清单**：225 bytes，schema 1，字段逐项与实包 size/SHA 绑定。文档更新后的最终提交/tag、双端 Release 回执与匿名回下载见下面的发布记录。
- **无真机 / 模拟器**：`adb devices` 无设备。没有在手机上实装，不声称图片在每一密度/ROM 的最终效果；合成进度板不是截图，获取工具未实跑，最终以设备与官方/工具仓库更新为准。

## 6. 发布记录（桌面匿名回验，不是真机验收）

- **发布源码**：功能提交 `22a94ca1b39062141088152446d1e19a7a026746` 已推 GitHub main / Gitee master；annotated tag `v2.0.01` 对象 `58478f125a0b71e0059618ad26c4c1b0da61a091` 指向该提交并推两端。
- **Gitee 主源**：Release **1519728**（非预发行，tag v2.0.01，target `22a94ca…`），上传回执 APK 附件 id **4372650**、大小 **22,590,173 bytes**；清单附件 id **4372651**、大小 **225 bytes**。匿名 `/releases/latest` 读回 v2.0.01 并列出 API 附件、APK、完整性清单与自动源码归档；公开直链 <https://gitee.com/whyatt/checkin-hub/releases/download/v2.0.01/CheckinHub-2.0.01.apk>。
- **GitHub 镜像**：Release **498358609**（非草稿、非预发行、latest，tag v2.0.01），APK asset id **946183328**（state uploaded，size 22,590,173，API digest `sha256:d8936b2e3551b67948d9f0aee8c52cef15c579f5bef6af7bbf6a9f4ea32883d7`）；清单 asset id **946183331**（size 225，state uploaded）。公开直链 <https://github.com/Read-More-Books/CheckinHub/releases/download/v2.0.01/CheckinHub-2.0.01.apk>。
- **桌面匿名回下载实测**：Gitee APK HTTP 200，TTFB **1.074776 s**，总 **11.905389 s**，约 **1,897,475 B/s（约 1.81 MiB/s）**；GitHub APK HTTP 200，TTFB **2.907664 s**，总 **10.168891 s**，约 **2,221,498 B/s（约 2.12 MiB/s）**。两端回下载均 **22,590,173 bytes**、SHA-256 `d8936b2e3551b67948d9f0aee8c52cef15c579f5bef6af7bbf6a9f4ea32883d7`，与本机归档逐字节一致（单次桌面观测，不代表所有网络/真机下载速度）。
- **清单匿名回验**：Gitee 与 GitHub 回下载均 HTTP 200、**225 bytes**、SHA-256 `b127323d8749a964cc2039d5dfbd7690c7dc3c4304daec0a24520c53c6c3e37b`，与本地清单逐字节一致；解析绑定 `version==2.0.01 / tag==v2.0.01 / versionCode==33 / apk==CheckinHub-2.0.01.apk / size==22590173 / sha256==d893…83d7` 全部为真。发布文档随后以独立文档提交入库并同步两端 Release 说明；APK 本身不再改动。以上是桌面网络与文件校验，不是真机验收。
