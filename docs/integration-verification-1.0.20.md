# CheckinHub 1.0.20（versionCode 22）集成验证与发布记录

> 状态（2026-12-25 回验补记）：l-4 已完成离线集成修复与取证；前发布执行者已推送正式文档/源码提交并创建 annotated tag、GitHub Release 与公开资产，但其末轮因 `ACCOUNT_QUOTA / HTTP 402` 异常中止，不能按完成验收。原员工 cd-l-3-a98d73 复用接管后独立完成匿名回下载、APK 验包、旧版 API 回读与本回验文档补丁；**最终验收仍由主会话记录**。本文只陈述实际跑过的命令、输出和核查边界。没有真机/模拟器、真实账号会话或线上认证请求；离线回归不等同实机或线上实测。

## 1. 基线、职责与结论摘要

- 集成切片：spec-v5 的 l-4「总控集成与最终验收」；该员工只执行离线集成取证，不读取或改写全局简报，不自称主会话验收。发布闭环先由 l-2 承接，其配额异常后的第 2 轮由原员工 l-3 复用接管并补齐核验，不新增功能。
- 起点：`main` / `d942225b5884a8dc2fce18f003d139ce91b62faf`。历史提交链保留：f69511d（l-3，v1.0.18）→ 0f72ab6（l-2，v1.0.19）→ d942225。未改写历史 tag、Release、资产或旧发布说明。
- l-4 在以上两批产物之上修复独立探针查出的两处数据诚实性缺陷，新增 3 组集成回归，将版本升为 **1.0.20 / versionCode 22**，clean Release 构建并归档至 `dist/android/CheckinHub-1.0.20.apk`。其交接时改动尚未提交；正式提交、推送、tag、Release 与下载页由本阶段完成。发布经理没有修改 l-4 的产品源码、测试、资源或 APK，仅正式化文档与发布引用。
- **结论边界**：离线可验证范围内，两批产物兼容；两处缺陷已修复且回归通过；归档 APK 与当次正式签名输出逐字节一致，包身份和 v2/v3 同证书可验证。**本记录不证明真机 UI/动效、真实账号线上字段、应用内更新或所有账号端到端已验收。**

## 2. 实际整合与修复

### 2.1 兼容性核查

- l-2 的产品改动在 `MiHoYoAdapter`、`SklandAdapter`、`KuroAdapter` 的数据解析；l-3 的卡池升级在 `BannerCatalog` / `MotionSpec` / Android 面板与动效。l-4 没有回退显式 Banner 分区、独立「卡池」面板、Motion v3 或图标资源；只改以下 ZZZ 悬赏数值/形态说明、方舟 hire 文案分支及版本值。
- 真实公开入口 `MiHoYoAdapter.ApplyStarRailEvents` 的离线集成输入得到 5 行，分区为 1 条活动 + 4 条卡池；显式 `avatar_card_pool_list` → Character/角色卡池，`equip_card_pool_list` → LightCone/光锥卡池；已开始但缺结束时间仍 Open，未来项 Upcoming，过期/无名/未支持字段排除。进入 `BannerCatalog`、`ProgressStatusPresenter`、默认未开放过滤后，卡池不显示成数值目标/奖励；默认关闭未开放时隐藏未来项而保留开放及时间未知项。
- l-2 真实解析数据行经同一 `BannerCatalog.Partition` / Presenter / 可见性路径仍保持原语义：ZZZ 未知经营/会员/待结算状态仅中性原文；终末地只有原始星级与原始布尔、没有派生评级；数据缺失不被当成完成或可领取。

### 2.2 缺陷 A：绝区零悬赏把不可读数值造成进度

- **根因与复现**：`MiHoYoAdapter.ParseZzzNote` 原先用 `ReadInt` 读根级 `bounty_commission.num/total`；缺失、null、非数字或负值会变成 0 或被截断，只要 total>0 即生成 Accumulation。l-4 的独立探针修复前实际复现：缺 num、`total=8000` 等边界显示成 `0/8000`，违反数据可读性审计中“num/total 不可用显示 Status，不造 0%”的约定。非对象根又被笼统描述为 `bounty_commission=null`，没有如实说明返回形状。
- **修复**：`src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs` 新增 `ReadIntegralNumberOrNull`，严格接受有限整数数值或整数字符串并校验 Int32 范围；仅 num 与 total 都可用且 `num>=0`、`total>0`（Int32 内）才展示比例。否则保留 Status 与“未推断悬赏进度”，无比例、无 0% 造数。非对象根按实际 JSON 形状（array/string/number/boolean）说明；真的 null 仍明确写 null。合法 `4321/8000` 与真实 `0/8000` 保留。

### 2.3 缺陷 B：方舟标签刷新把已返回的过期截止误称为缺失

- **根因**：`SklandAdapter` 的 `building.hire` 在 refreshCount 无效且 `completeWorkTime` 已过期时落入 else，文案写成“接口未返回有效 completeWorkTime”。时间字段已经返回，只是过期；这会把待同步误称为接口没给。
- **修复**：`src/CheckinHub.Core/Adapters/SklandAdapter.cs` 对该分支独立判断：仅缺失/无效才写未返回；已返回但 `completeWorkTime<=now` 明示该时间已到/已过、待重新同步、无法确认当前刷新次数与下次刷新，不造倒计时；未来截止仍显示时间与剩余并注明刷新次数未知。refreshCount 有效时的既有展示路径未改。

### 2.4 回归与版本

- 新增 `tests/CheckinHub.Tests/Round4IntegrationRegressionTests.cs`，并在 `tests/CheckinHub.Tests/Program.cs` Round4 后调用：合法悬赏比例、14 种不可读数值（缺失/null/非数字/负数/小数/溢出等）不造比例、非对象根形状不误报 null；hire 缺失/无效/过期/未来边界分别断言。未删改已有 70 项断言。
- 版本：`src/CheckinHub.Android/CheckinHub.Android.csproj` ApplicationVersion 21→22、ApplicationDisplayVersion 1.0.19→1.0.20；`src/CheckinHub.Android/MainActivity.Update.cs` 两处回退常量同步 1.0.20。历史版本文档与 tag 不改写。

## 3. 实测证据

### 3.1 l-4 集成阶段的命令与输出

以下相对路径均在 `D:\why\CheckinHub`；原始日志在本地未跟踪 `build/l4-evidence/`，是取证辅助，不提交仓库。

| 检查 | 命令/输入 | 实测结果与日志（l4-evidence 下） |
| --- | --- | --- |
| 修复前全量 | `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release` | 退出 0，70 passed / 0 failed；`l4-tests.log`。是两批来件既有回归，不等同独立探针。 |
| 修复前独立探针 | `dotnet run --project build/l4-evidence/probe/L4Probe.csproj -c Release -- tests/CheckinHub.Tests/Fixtures` | **105 passed / 26 failed**；`l4-integrated-probe-before.log`。直接调用真实解析、Presenter/Catalog，失败定位缺陷 A/B。 |
| 修复后全量 | 同上 dotnet run | 退出 0，**73 passed / 0 failed**；`l4-tests-after.log`。 |
| 修复后独立探针 | 同上 probe | 退出 0，**153 passed / 0 failed**；`l4-integrated-probe-after.log`。含 7 个公开依据 fixtures 的实际输出、修复边界、l-3 分区/呈现/可见性、星铁真实入口。 |
| clean Release 构建 | `dotnet clean src/CheckinHub.Android/CheckinHub.Android.csproj -c Release` 后 `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal --nologo` | 均退出 0，**0 errors / 114 warnings**，耗时约 00:01:17.53；`l4-final-clean.log`、`l4-final-release-build.log`。 |
| 最终全量回归 | 升版后 `dotnet run ... -c Release` | 退出 0，**73 passed / 0 failed**（47 原有 + 23 l-2 + 3 集成边界）；`l4-final-tests.log`。 |
| 归档一致性 | `cmp` Signed APK 与归档 | 退出 0；`prebuild-signed.apk` 留存重建前 Signed 以供核对。 |
| 元数据 | `aapt2 dump badging dist/android/CheckinHub-1.0.20.apk` | `com.checkinhub.app` versionCode **22**、versionName **1.0.20**，compile/targetSdk36、minSdk24，arm64-v8a + x86_64；`l4-final-aapt-badging.txt`。 |
| 签名 | `apksigner verify --verbose --print-certs dist/android/CheckinHub-1.0.20.apk` | 退出 0，Verifies；v2/v3 true；单一签名者 CN=CheckinHub,O=Read-More-Books,C=CN；证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`；`l4-final-signature.txt`。 |
| APK 差异 | `build/l4-evidence/inspect-apk-delta.py` | 1.0.19 与本版各 590 ZIP 项、only-old/only-new 均 0；114 项内容不同，含 Manifest、签名、两 ABI 构建/AOT 产物；`l4-final-apk-delta.txt`。是当前源码的新构建，不声称逐字节可复现重建。 |

**归档**：`dist/android/CheckinHub-1.0.20.apk`，**18,028,532 bytes**，SHA-256 `e9c66ab0f09fa3459c582c3bdb6124b62c3ca80829ad08f37746e1bf769b02a6`，与当次 Signed 输出逐字节一致。旧 1.0.19 `b95f858b7279cea869170b4a82b417b1e4a8cbeb704cd600f97af16d093533e7`、1.0.18 `466952cd36b0eb1ec3a2eb0b9a1fcacc157a788b2621a5f46992b76b21f0a456`归档保持原哈希；见 `l4-final-sha256.txt`。

### 3.2 独立探针实际看到的产品输出（离线）

- 原神：fixture 真实解析两条逐条派遣及各自原始头像/状态/剩余；Ongoing 预计注明按接口剩余秒数 + FetchedAt 推算；汇总只计显式 Finished。
- 星铁：逐条含原始头像/status/剩余；Finished 才完成，Ongoing 保持状态；总览为实际 finished 数。真实公开入口的卡池兼容见 `2.1，原始行在 `l4-integrated-probe-after.log` F 段。
- ZZZ：合法悬赏数字保留；修复后不可读数字退回 Status 且 Presenter.RightText 为空；经营 `SaleStateDoing`、绳网会员等仅原状说明；刮刮乐只有显式 Finished 才完成，丽都周纪不冒充已完成。
- 鸣潮 fixture：历史 cur=146/max240 原样保留；过期 refreshTimeStamp 只提示待重新同步、RecoverSeconds=0，Presenter 无虚构回满倒计时。
- 方舟 fixture：理智 5/135 为接口原值；三个公开招募栏各自状态/时间，未把非招募中当完成；hire 修复分支单独回归。
- 终末地 fixture：当前活动周原始 stars=6、allPlusTasks=false 原样表达；Counter Max=0，不生成百分比/评级/可领取；无匹配当前周不回退历史。

### 3.3 发布经理独立复核（正式提交前）

- 重新运行 `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --no-restore`：退出 0，**RESULT passed=73 failed=0**。
- 重新运行现有独立探针 `dotnet run --project build/l4-evidence/probe/L4Probe.csproj -c Release --no-build -- tests/CheckinHub.Tests/Fixtures`：退出 0，**PROBE RESULT passed=153 failed=0**。这是离线工具，不将其称作线上或实机验证。
- 独立计算归档与 Signed 输出 SHA-256 并 `cmp`：同为上述 18,028,532 bytes、同行完整哈希，`cmp` 退出 0。对归档运行 `aapt2` 与 `apksigner`：versionCode22 / versionName1.0.20、v2/v3 true、上述同证书。确认旧归档仍在且哈希未变。未重跑 Android clean/Release，仅引用并复核 l-4 构建日志与产物；发布经理仅复验测试和探针，没有改产品代码触发重建。

## 4. 未验证与风险（不可外推为实机/线上认证）

1. **无真机/模拟器端到端**：l-4 交接时 `adb devices` 无设备、SDK 无已安装系统镜像；本阶段未实机安装、未查看字体换行/详情截断、未测动效帧率/触感/生命周期、未走应用内下载更新。Motion v3/卡池面板仅源码、既有 Round3 合同与编译通过，不替代真机。
2. **无真实账号/实时游戏接口验证**：无凭据、Cookie、token、UID 或认证请求；fixtures 来自固定第三方公开结构或合成边界。未证明每账号当前字段、风控、令牌有效期或游戏更新后的新枚举；诚实展示不等于服务器实际提供所有字段。
3. **鸣潮异步摄入未实际运行**：公开分类纯函数与 Round3 源码合同通过；l-4 尝试用 fake HttpMessageHandler 注入已初始化的 readonly static `HttpUtil.Client` 因 `FieldAccessException` 未执行，失败日志 `l4-probe-wuwa-injection-attempt-failed.log` 保留，最终 153/0 不含该路径。星铁真实公开入口使用离线合成 JSON；反射私有解析不等同完整应用运行。
4. **APK 二进制取证有限**：归档与当次 clean 构建 Signed 一致、签名/元数据通过、包内版本文本匹配；未反汇编 AOT 逐指令证明两处新分支，文本搜索未命中新中文文案。证据链为修改源码→l-4 clean Release 构建→归档与公共同 SHA，不夸称线上已生效。
5. **范围**：正式发布只做已审计的两处边界修复与文档发布，不新扩数据接口、不修仍未实测的真实账号问题；离线测试未覆盖各厂商系统安装器兼容性。

## 5. 交付与验收状态

l-4 交接的离线集成缺陷、3 组回归、归档与构建证据已由本文 `2–3` 留痕。发布后独立核验（2026-12-25，cd-l-3-a98d73）如下：

- **源码、标签与文档**：正式发布提交 `980a20f488263c5c46601c556b73d3ac6f261075` 已在 `origin/main` 与远端一致；annotated tag `v1.0.20` 对象 `d31c590b23f64882b2ef8c0a058bc82fe6a6c31c`，`git cat-file -t v1.0.20` 为 `tag`，解引用到该发布提交。本次回验只追加文档补丁，不改产品源码、APK 或已发布 tag；文档补丁成为其后 `main` 的提交，保留真实先后关系。
- **公开 Release 与资产**：认证 REST API 回读 Release numeric id **496280009**（node `RE_kwDOWTPAn84dlKHJ`），`tag_name=v1.0.20`，`draft=false`、`prerelease=false`、`target_commitish=main`、`published_at=2026-12-24T15:21:12Z`；`/releases/latest` 返回同一 id/tag；[公开 Release 页面](https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.20)无认证访问 HTTP 200。唯一资产 id **935219448**（node `RA_kwDOWTPAn843vlD4`），`CheckinHub-1.0.20.apk`、`state=uploaded`、`application/vnd.android.package-archive`、**18,028,532 bytes**，API digest `sha256:e9c66ab0f09fa3459c582c3bdb6124b62c3ca80829ad08f37746e1bf769b02a6`。
- **匿名回下载与独立复验**：无认证读取 `https://github.com/Read-More-Books/CheckinHub/releases/download/v1.0.20/CheckinHub-1.0.20.apk`；慢速公网链路上先探明 HTTP 206 与 `Content-Range: bytes 0-1023/18028532`，再以九个公开 Range 分段下载按序拼接。回下载最终 18,028,532 bytes、SHA-256 `e9c66ab0f09fa3459c582c3bdb6124b62c3ca80829ad08f37746e1bf769b02a6`；与本地归档、Signed 构建输出的 `cmp` 均退出 0。对回下载文件重跑 `aapt2 dump badging` 退出 0：versionCode 22 / versionName 1.0.20 / minSdk24 / target及compile36 / arm64-v8a 与 x86_64；`apksigner verify --verbose --print-certs` 退出 0：Verifies、v2/v3 true、单签名者 CN=CheckinHub,RSA4096，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`。
- **旧版保留**：认证 API 回读 v1.0.19 Release id **496247875**、asset id **935087507**（18,028,532 bytes、digest `sha256:b95f858b…d093533e7`、uploaded）；v1.0.18 Release id **496213032**、asset id **934940421**（18,016,244 bytes、digest `sha256:466952cd…1f0a456`、uploaded）；均 `draft=false`、`prerelease=false`，本地旧归档哈希与各自 digest 一致。
- **复跑与边界**：接管后复跑 `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release` 与 `dotnet run --project build/l4-evidence/probe/L4Probe.csproj -c Release --no-build -- tests/CheckinHub.Tests/Fixtures`，退出 0，分别 `RESULT passed=73 failed=0`、`PROBE RESULT passed=153 failed=0`。未重跑 Android clean/Release，沿用 l-4 同归档 clean 构建日志（0 errors/114 warnings）与产物哈希/cmp；接管未修改产品源码或重建 APK。测试与探针是离线证据，不是实机或真实账号测试。

主会话按本次 [release-docs]、[public-release]、[apk-integrity]、[evidence-boundaries] 逐项核对；员工不自行把任务标为验收通过。完整公开证据见 [1.0.20 发布说明](release-notes-1.0.20.md)。
