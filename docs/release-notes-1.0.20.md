# CheckinHub Android 1.0.20（versionCode 22）Release 说明

> 真实字段能读就逐条读，读不到就不编造。发布页：https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.20 · 下载资产：CheckinHub-1.0.20.apk

## 这一版是什么

1.0.20 是 1.0.19 之后的小型**数据诚实性边界补丁**：保留 1.0.19 的真实数据解析与诚实展示，保留 1.0.18 的显式卡池分类、独立「卡池」面板、Motion v3 与原创图标资源，只修复集成复验发现的两处边界。没有新增功能、没有改 UI 视觉或动效、没有新增依赖，也没有放宽登录、绑定或签名校验。

## 两处边界修复

- **绝区零悬赏：不可读数值不再被造成进度。** 仅当根级 `bounty_commission.num`、`total` 都是可用整数且 `num>=0`、`total>0`（Int32 范围）时展示比例。缺字段、null、非数字字符串、负数、负数小数、溢出等不再经宽松整数读取变成 0 或被截断，也不再生成 `0/8000` 等进度条；合法 `4321/8000` 与真实 `0/8000` 仍如实展示。根值不是对象时按实际 JSON 形状说明，不再误写成“null”；显式 null 仍明确保留。证据为 l-4 独立探针修复前实际复现与修复后回归，见 [集成验证记录](integration-verification-1.0.20.md)。
- **明日方舟 building.hire：已返回但已过期的截止时间不再被说成缺失。** 当 `refreshCount` 缺失/无效、但 `completeWorkTime` 已返回且已到或已过时，显示接口记录的截止时间，并明确说明已到/已过、待重新同步、无法确认当前刷新次数与下次刷新，不生成假倒计时。截止时间在未来时仍显示该时间与剩余并注明刷新次数未知；字段确实缺失或不可解析时仍保留“未返回有效时间”的独立说明。`refreshCount` 有效时的既有展示未改。

## 证据与回归

- l-4 在已发布的 1.0.18 / 1.0.19 之上完成集成，针对上述两处缺陷新增 [Round4IntegrationRegressionTests.cs](../tests/CheckinHub.Tests/Round4IntegrationRegressionTests.cs) 三组回归：合法悬赏比例、14 种不可读数值及根形态、hire 缺失/无效/过期/未来边界。既有 70 项回归保留，共 **73** 项离线断言。
- l-4 修复前独立探针 **105 passed / 26 failed**；修复后 **153 passed / 0 failed**。全量测试 **73 passed / 0 failed**（47 原有 + 23 项 1.0.19 数据可读性 + 3 项集成边界）。探针是未提交的本地离线取证辅助，不是产品依赖，不访问真实凭据、账号或认证接口。
- 发布经理在正式提交前独立复跑：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --no-restore` 退出 0，输出 **RESULT passed=73 failed=0**；使用现有探针二进制 `dotnet run --project build/l4-evidence/probe/L4Probe.csproj -c Release --no-build -- tests/CheckinHub.Tests/Fixtures` 退出 0，输出 **PROBE RESULT passed=153 failed=0**。发布闭环未修改 l-4 的产品源码、测试、资源或包内文件，未触发无谓重建。
- 1.0.19 的逐项字段矩阵、可信开源依据与仍未解析项仍见 [数据可读性审计与实现记录](android-data-availability-audit.md) 与 [1.0.19 发布说明](release-notes-1.0.19.md)。

## 构建、归档与签名

- **clean Release 构建（l-4 实际执行）**：`dotnet clean src/CheckinHub.Android/CheckinHub.Android.csproj -c Release`，随后 `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal --nologo`，均退出 0，**0 errors / 114 warnings**，耗时约 00:01:17.53。沿用工程 Release 配置与 `build/keystore/release.keystore`；版本为 **1.0.20 / versionCode 22**，应用内版本回退常量同步。重建后全量回归已通过。
- **正式归档 APK**：`dist/android/CheckinHub-1.0.20.apk`，与当次 Release `com.checkinhub.app-Signed.apk` 逐字节一致（`cmp` 退出 0），**18,028,532 bytes（约 17.19 MiB）**，SHA-256 **`e9c66ab0f09fa3459c582c3bdb6124b62c3ca80829ad08f37746e1bf769b02a6`**。发布经理独立复核两者大小、完整哈希与 `cmp`；上传至 GitHub Release 的官方资产即此归档。
- **包元数据（aapt2 dump badging）**：`com.checkinhub.app`，versionCode **22**，versionName **1.0.20**，minSdk 24，targetSdk/compileSdk 36，application-label CheckinHub，native-code arm64-v8a、x86_64；发布经理对归档独立复核相同。
- **签名（apksigner verify --verbose --print-certs，退出 0）**：Verifies；APK Signature Scheme **v2 true、v3 true**（v1/v3.1/v4 false）；单一签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，证书 SHA-256 **`7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`**，与 1.0.18 / 1.0.19 正式包相同。未使用调试签名。
- 1.0.20 是当前源码的新 Release 构建，不声称与旧包仅差一个小文件或逐字节可复现构建。l-4 的差异检查记录：1.0.19 与 1.0.20 各 590 个 ZIP 项，only-old/only-new 均为 0、114 项内容不同（含 Manifest、签名与 ABI 构建产物）；原日志留存本地未跟踪证据目录，不随源码提交。

## 升级与历史保留

- **1.0.15–1.0.19 → 1.0.20**：同包名、同正式签名，可按原方式手动覆盖安装或走既有应用内更新校验；正常兼容设备保留本地数据，无需卸载。1.0.14 及更早的调试签名版本仍需卸载后安装（会清空应用本地账号与签到历史；无云同步）。未改更新包的签名、包名或版本校验规则。
- 保留 1.0.18 的卡池显式分类/独立面板/Motion v3/图标与 1.0.19 的逐条真实解析、原值优先和保守未知态。旧 1.0.18 / 1.0.19 的 tag、Release、资产、归档与说明不被替换或移动，不用强推；1.0.20 历史构建证据与 l4-evidence/update117-evidence 等本地取证缓存不提交仓库。

## 未实测边界

- **没有真机/模拟器端到端运行**：未实机安装本 APK、未目检新文案在各机型/字体下的换行或截断、未测动效帧率/触感/生命周期、未实测应用内下载安装。编译与离线界面语义测试不代表真机渲染验收。
- **没有使用真实账号或实时游戏接口**：回归和探针只使用第三方公开结构/合成边界 fixture；未验证特定账号实际返回组合、当前风控频率、令牌有效期或游戏更新后的新枚举。不绕过人机验证。
- **鸣潮异步摄入未实际运行**：该私有异步入口的 fake HttpMessageHandler 注入尝试因 `FieldAccessException` 失败（readonly static `HttpUtil.Client` 已初始化）；失败日志本地保留。153/0 探针不含该路径；公开分类纯函数、源码合同与星铁真实公开入口的离线合成 JSON 已测，不等同完整应用运行。
- **APK 二进制取证有限**：已验证构建产物与归档同哈希、包身份、v2/v3 签名和包内版本文本；未反汇编 AOT 存储逐指令证明两处新分支。源码修复→clean Release 构建→归档/公共同 SHA 是发布依据。
- 首轮审计保留的 B/D 待办（战双其他字段、网易多 taskResults、ZZZ temple_running 等）不在本次小补丁扩张；不填随机值、估算数或假倒计时。

## 正式发布与公开回验

发布经理已提交并推送本版源码与用户文档、创建 annotated tag、发布非草稿/非预发行的当前 Release；实际提交、标签对象、Release/资产 ID、匿名下载与旧版 API 回读的核验值由发布后文档回验提交记录如下（同一正式归档，无产品改动）。
