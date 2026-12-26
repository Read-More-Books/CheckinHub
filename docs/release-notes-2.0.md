# CheckinHub Android v2.0 发布说明 · 圆角双相图标体系

**版本判定：大改 / 里程碑，按 [+1 规则](versioning.md) 从 v1.5 升到 v2.0（主版本 1→2，低位归零）；versionCode 为 31→32。** 改的是 Android 全部 **47 枚自绘语义图标**，覆盖导航、设置、账号、签到、抽卡、更新等所有页面；不是统一机械地写成 v1.6。应用图标、游戏/社区官方标识与活动立绘保持原样。

| 项目 | v2.0 |
| --- | --- |
| 适用平台 | Android 7.0+（minSdk 24）/ target、compile 36 |
| 版本名 / versionCode | **2.0 / 32** |
| 归档 | `CheckinHub-2.0.apk`，**18,170,118 bytes**（约 17.33 MiB） |
| SHA-256 | `2006062e9e731de0b74f914bac9a4b0a0177f45ccff4653db09d2454184d8f0e` |
| 签名 | 同包名 `com.checkinhub.app`、同一把 `release.keystore` 正式证书，v2/v3；SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4` |
| 配套完整性清单 | `CheckinHub-update.json`：schema 1、version 2.0、tag v2.0、versionCode 32、同名 APK、同 size/SHA-256 |

从 v1.5 应用内更新应能由新清单发现 v2.0（versionCode 32 严格大于 31）；仍停留在 v1.3/v1.4 的旧更新代码没有完整性门禁，请从 [下载页](https://read-more-books.github.io/CheckinHub/) 手动安装。v2.0 与已发布的 v1.5 同签名同包名，可覆盖安装并保留数据；是否在你的手机实际安装/升级成功仍以真机为准（见第 7 节）。

## 1. 这次改了什么

- **47/47 自绘语义矢量整体换代**：旧版是粗细、填充比例、几何风格各不相同的自绘线稿/混合填充；v2.0 全部换为统一的**圆角双相 Rounded Duotone**。每枚是实心圆角轮廓，不是把旧 XML 改一个数字或保留旧路径混搭。
- **46 枚双相 + 1 枚有意实心**：主轮廓 100% 着色、强调底相同色 **20% alpha**，单一白色来源继续由 `SetColorFilter(SrcIn)` 着色；`ic_star_filled` 保持纯实心星，确保五星评分不被底相冲淡。新矢量无描边色、无硬编码彩色，浅色「晨光纸」、深色「极光墨」与各类青绿/冷蓝/紫/琥珀/危险红 tint 均可继承。
- **统一比例**：24dp 画布、256 单位母网格、完整圆角轮廓，笔画/填面从 14dp 到 52dp 保持辨识；图标 ID、尺寸、调用处与交互热区全部不变，不引入运行时图片库、字体或网络依赖。
- **导航与账号外观重画**：例如 `ic_settings` 由三根细滑杆换成圆角六齿齿轮；`ic_key` 改为圆头圆角钥匙，`ic_lock` 为带清楚锁孔的锁体；`ic_log_in`、`ic_character`、`ic_phone`、`ic_qr_code`、`ic_copy`、`ic_moon` 都有新的轮廓与底相。
- **功能与状态图标统一**：签到/成功/全部签到使用同一套圆头勾线；`ic_refresh`、`ic_history`、`ic_alarm`、`ic_spinner`、`ic_trash`、`ic_wifi`、`ic_vibrate`、`ic_download` 等全部采用新语言。`ic_gacha` 用带星屑的 sparkle，动效 `ic_motion` 用魔杖星屑，避免两个语义撞形。
- **四款游戏专属抽卡符号保留个性并统一家族**：原神用四芒星、星铁用车票缺口、绝区零用圆角小电视、鸣潮用三道潮汐；`ic_gamepad`、`ic_weapon` 同步换新。它们是自绘语义图标所以本轮也更新；**真正的游戏图标 JPG/PNG、社区平台图标和游戏官方活动立绘没有替换**。

![v2.0 深色界面图标审阅板：实际矢量资源着色渲染，不是手机截图](design/android-icons-v2/preview-dark.png)

浅色审阅板见 [预览图](design/android-icons-v2/preview-light.png)。完整设计与映射见 [Android 图标系统 v2.0](android-icon-system-v2.0.md)。

## 2. 参考了哪些 UX 设计

本版实际读取 [Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 的 480 条目录。它是交互提示词与网页演示目录，不是可直接整套下载的图标包，因此选取了 5 个适合触屏工具的原则，再以明确许可的圆角双相轮廓承载；没有搬入网页端的发光、玻璃或长时动画。

| 站点条目 | 取用的设计判断 | v2.0 落点 |
| --- | --- | --- |
| **008 复制转对勾按钮** | 图标要在同一线条体系里表达「动作→完成」 | copy/check/checkin/checkin_all/check_circle 使用同样的圆角墨量；底相标记未完成面、实线强调动作 |
| **040 展开式侧边栏 / 041 带凹槽的底部标签栏** | 只有图标时轮廓必须独立自明，少细枝末节 | overview/history/banner/gacha/settings 等导航图标采用更饱满轮廓与留白，14dp 仍可辨；不额外改现有导航布局 |
| **350 锁梁抬起的挂锁开关** | 安全图标应有可读的实体结构，钥匙/锁互为一对 | lock 为圆角锁体+锁梁+锁孔，key 为大圆头+清楚齿口；仍固定表示保护，不引入易误解的开锁状态 |
| **420 产品功能卡片** | 一套系统里的每个入口可以有自己的记忆点 | 原神四芒、星铁车票、绝区零荧屏、鸣潮潮汐、magic-wand/动效、扫描定位块各有特点但不越出同一网格与墨量 |
| **478 二维码分享卡片** | 小尺寸识别依靠紧凑留白和定位块，完成反馈要清楚 | qr_code 用圆角扫描定位块；copy 的双层纸片、check 的粗圆头对勾强化动作结果 |

网页参考不决定美术版权：矢量几何来自 **Phosphor Icons 2.1.1 · Duotone**（另 `star_filled` 用其 Fill），MIT 许可与逐一映射见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。完整 MIT 文本也作为 `res/raw/phosphor_license.txt` 打进 APK（新增的唯一条目）。

## 3. 明确没有改的品牌资产

- **App 图标**：`mipmap-*`、`drawable-*/ic_launcher_*`、`app_icon*.png` 与历史图标设计稿全部保留。
- **游戏图标与社区平台图标**：`g_*.jpg`、`c_*.jpg` 及它们经 `GameIconView`/`CommunityIconView` 的显示不变。
- **官方活动图/立绘**：`act_*.png`/`act_*.webp`、远端下载图片、`ActivityIconView` 不变。
- **不是语义图标的代码绘制部分**：开关/复选框/加载环/进度条/二维码矩阵/启动画面/极光背景保持行为与外形；没有借改图标顺手改功能逻辑。

机器对照：v1.5 与 v2.0 的签名 APK 逐条目比较，**47/47** 个 `res/drawable/ic_*` 新图标字节均变化；游戏、社区、活动、应用图标相关 **69 个品牌条目全部逐字节相同**（含 `g_genshin.jpg`、`c_mihoyo.jpg`、`app_icon.png`、`mipmap-*`）。APK 条目从 284 到 285，唯一新增是许可文本，无删除；这不是重新打包整个 APK 的哈希偶然相等，而是解压内容逐项比较。

## 4. 新增的版本递增规则

仓库新增根级 [AGENTS.md](../AGENTS.md)（后续开发必须遵守）与完整规范 [docs/versioning.md](versioning.md)：

| 改动大小 | 显示版本变化 | 示例 |
| --- | --- | --- |
| 大改 / 里程碑：全量视觉语言或图标体系换代、信息架构/基础能力大改 | **主版本 +1，低位归零** | `1.5 → 2.0`，`2.0 → 3.0` |
| 中改 / 功能迭代：新增用户可见能力或成模块改版 | **次版本 +0.1**，不是默认档 | `2.0 → 2.1` |
| 小改 / 修订：少量文案、间距、单个图标或局部修补 | **修订号 +0.01**（`.01/.02…`） | `2.0 → 2.0.01` |

- **本次判定为 +1**：47 枚自绘图标覆盖所有主要功能的视觉标识一起换代，属于全量视觉里程碑，所以是 v2.0 而不是又一个 +0.1 的 v1.6。
- **versionCode 是另一条线**：Android 的 `ApplicationVersion` 是单调递增构建序号，每次发布固定 +1（31→32），不会因显示版本 +1 而复位或跳级；应用内更新用 `versionCode` 判断新旧，显示名表达改动幅度。
- 旧 tag、旧发布说明不改写；一版里有多项改动取最高档只递增一次。以后普通小修补必须用 `.01` 档，避免再出现不论大小都 +`0.1`。

## 5. 测试与构建实测

- 离线全套：**RESULT passed=152 failed=0**（v1.5 的 148 项全部保留 + Round13 的 4 组 v2.0 契约测试）。
- 新测试：①47 个资源的 SHA-256 逐个不同于已发布 v1.5 的旧 XML（不是只改注释/加空格）；②24dp、256 单位、46 个两层 alpha=0.20 + 1 个实心星、全白填充无描边；MIT 文本存在且 47 行来源映射齐全；③品牌资产在范围外；④AGENTS/versioning 写明 +1、+0.1、+0.01、归零与 versionCode 单调规则，csproj 为 2.0/32。
- Android Release：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo` **0 errors / 113 warnings**（与 v1.5 相同的历史 nullable 类警告，没有新增编译错误）。
- 归档与 Signed 输出 `cmp` 逐字节一致；apksigner **Verifies**、v2/v3 true、正式证书指纹同上；`zipalign` 退出 0；aapt2 `versionCode 32 / versionName 2.0 / minSdk 24 / target 36 / arm64-v8a + x86_64`，应用标签仍为 `CheckinHub`。
- APK **285** 个条目，新增随包附带的 MIT 许可文本 `res/raw/phosphor_license.txt`；没有把构建脚本、npm 压缩包或原稿目录塞进 APK/仓库运行时。
- 浅色/深色审阅板均由**改写后的实际 Android VectorDrawable XML**渲染，每枚展示 52/24/18/14px 及多种主题 tint，用来检查轮廓、重音层可见性与小尺寸识别；它们是 Chromium 渲染的审阅图，**不是 Android 真机截图，也不等于像素级真机验收**。

## 6. 兼容性、安装与更新

- 仍为 `com.checkinhub.app`，同一正式证书，直接从 v1.5 覆盖安装应保留账号、记录、设置；从更旧版本也可同一证书覆盖，正式证书变更仅影响 1.0.14 及更早调试签名。
- 每个正式 Release 仍需同时带 `CheckinHub-2.0.apk` 与 `CheckinHub-update.json`；清单绑定 version=2.0、tag=v2.0、code=32、apk 名、size=18170118、SHA-256 如上。生产解析器对远端实际响应/清单的回验见第 8 节。
- 不改任何账号/抽卡/签到接口、数据结构、权限、缓存或更新逻辑；drawable 名称与可着色接口未变，因此从 v1.5 升级不需要迁移用户数据。

## 7. 还没验证的边界

- **没有可操作真机或模拟器**。未在真实 Android 手机查看这 47 枚图标最终栅格化的观感、系统字体缩放/深色覆盖、低端机或减少动效模式下的实际对比度，也没有 v2.0 真机截图。审阅图只证明资源形状与 tint 设计意图，不替代真机验收。
- 未实测「已安装 v1.5 → 应用内检查发现 v2.0 → 下载校验 → 系统安装成功」的整条成功路径；生产解析器和远端字节校验只能证明更新数据与下载产物，不冒充设备安装结果。
- v1.4 撤回状态与 v1.5 的既有验证边界原样保留；本次没有用真实账号来改任何游戏标识，也没有更改已确定的应用/游戏/社区官方图。

## 8. 正式发布回验

2026-12-26 发布后回验（仅桌面/匿名网络，验证产物、发布页与更新解析；**不是真机安装或图标观感验收**）：

- **源码与标签**：功能提交 `cbaff7e0888fa7490d6e4ba9cc0f64fa002f9bfc` 已推 GitHub main 与 Gitee master；annotated tag `v2.0` 对象 `195db4fc9dcda4aff13d230b9a37f8ed9acea3de` 指向该提交并已推两端。最终文档提交随后推两端；历史 tag v1.5 不改写。
- **Gitee 主源**：Release id **1519505**、`prerelease=false`、`target_commitish=cbaff7e…`、`created_at=2026-12-26T19:06:15+08:00`，标题正确。鉴权上传回执：APK 附件 id **4371931**、size **18,170,118**；完整性清单 `CheckinHub-update.json` id **4371933**、size **216**。匿名 `/releases/latest` HTTP 200 返回 v2.0 且同时列出两份附件；Gitee 匿名 API 不返回附件 id/size 字段（值缺省），实际下载的 `Content-Length`、字节数与落盘哈希已核验。匿名完整回下载 APK：HTTP 200、**18,170,118 bytes**、SHA-256 `2006062e9e731de0b74f914bac9a4b0a0177f45ccff4653db09d2454184d8f0e`、TTFB **0.981646 s**、总 **10.726505 s**、约 **1,693,946 B/s（约 1.62 MiB/s）**，最终由 foruda.gitee.com 提供（本机单次测速，不代表手机网络）。匿名回下载清单：HTTP 200、**216 bytes**、SHA-256 `acd7279af4a5dcfff85d447b9a0f72f2dd7aa585e1bd39094acbee51fa2aada0`、TTFB **0.846937 s**、总 **0.847139 s**；与本地清单及 GitHub 副本逐字节一致。
- **GitHub 备用**：Release **498321744**（node `RE_kwDOWTPAn84ds8lQ`），draft=false、pre=false、target_commitish=main、published `2026-12-26T11:06:33Z`、title 正确。Asset APK id **945984420**：`CheckinHub-2.0.apk`、size **18,170,118**、state `uploaded`、API digest `sha256:2006062e…4d8f0e`；清单 id **945984419**：`CheckinHub-update.json`、size **216**、state `uploaded`、digest `sha256:acd7279a…aada0`。匿名 `/releases/latest` HTTP 200 返回 v2.0 并列出两附件；匿名完整回下载 APK：HTTP 200、**18,170,118 bytes**、同 SHA-256、TTFB **2.174406 s**、总 **8.363526 s**、约 **2,172,543 B/s（约 2.07 MiB/s）**，由 release-assets.githubusercontent.com 提供（本机单次）；回下载清单 HTTP 200、**216 bytes**、同哈希、TTFB **2.138175 s**、总 **2.138594 s**。APK 与清单均与本地归档/副本逐字节一致。
- **两端下载物再检验**：本地、Gitee 回下载、GitHub 回下载三份 APK 都是 285 个 ZIP 条目、CRC `testzip` 无坏项；均含 `res/raw/phosphor_license.txt` 的 MIT/Phosphor 正文。对两份回下载重跑 apksigner：**Verifies、v2 true、v3 true**、同证书指纹 `7f9e5d08…f0d4`；`zipalign -c 4` 退出 0；aapt2 `package=com.checkinhub.app / versionCode=32 / versionName=2.0 / minSdk24 / target36 / arm64-v8a+x86_64`。
- **更新清单与生产解析**：本地 `CheckinHub-update.json`（SHA-256 `acd7279a…aada0`）实际字段为 schema=1、version=2.0、tag=v2.0、versionCode=32、apk=CheckinHub-2.0.apk、size=18170118、sha256 与 APK 相同。对**匿名真实响应**运行生产 `UpdateFeedParser`：Gitee 当前 1.5 → `UPDATE tag=v2.0 version=2.0 source=Gitee apk=CheckinHub-2.0.apk` 且 `integrity=https://gitee.com/whyatt/checkin-hub/releases/download/v2.0/CheckinHub-update.json`，当前 2.0 → `NO_UPDATE UpToDate=True error=`；GitHub 当前 1.5 → UPDATE v2.0、apiSize=18170118、sha256=2006062e…、正确 integrity URL，当前 2.0 → `NO_UPDATE UpToDate=True error=`。对**两端匿名回下载的清单**运行生产 `UpdateIntegrityParser.Parse(json,"2.0","CheckinHub-2.0.apk")`：均 parsed=True、error 空，得到 version=2.0/code=32/name正确/size18170118/哈希一致；以错误发布 1.5/旧文件名解析则被拒（清单版本 2.0 与发布版本 1.5 不一致）。Gitee API 的 apiSize=0/无 digest 是匿名字段缺省，由清单补足，不把 0 当合法安装大小。
- **发布正文与下载页**：两端 Release 正文已更新为本说明并指向各自可显示的图标审阅图；下载页、README、CHANGELOG、AGENTS、docs/versioning、安装指引与图标映射同步到 v2.0/32。远程文档与线上页面最终状态在收尾复核；完整 152 项测试、Release 0 errors/113 warnings 来自构建日志。**应用内从 v1.5 真正点更新到 v2.0、系统安装器接受 v2.0、Android 手机上实际图标光栅观感仍未执行，继续以待真机确认记录。**
