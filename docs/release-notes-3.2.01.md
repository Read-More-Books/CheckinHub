# CheckinHub Android v3.2.01 发布说明

## 1. 版本判定与产物

**版本判定：小改／修订，按[版本递增规则](versioning.md)记 v3.2 → v3.2.01（修订号 +0.01），Android versionCode 固定 36→37。** 这是 v3.2 引入的局部交互接线回归：只修复深渊与战绩空态按钮的回调并补测试，不新增获取能力、不改数据协议或界面体系，因此不取 +0.1。

| 项目 | v3.2.01 |
| --- | --- |
| APK | `CheckinHub-3.2.01.apk` · **22,733,533 bytes**（约 21.68 MiB） |
| APK SHA-256 | `07272622443634b8c0696b149baa3b72341cba6d05733c47067aecfcd8379477` |
| 更新清单 | `CheckinHub-update.json` · **225 bytes** |
| 清单 SHA-256 | `95423b1cf84d56a64c26df1ce4de750ec658f25709044897b4dbc26ba0e75f83` |
| 签名 | 与 v3.2 同一正式证书，CN=CheckinHub,O=Read-More-Books,C=CN；SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4` |
| 清单绑定 | schema 1 / version 3.2.01 / tag v3.2.01 / versionCode 37 / 上面 APK 名、大小、SHA-256 |

## 2. 现象与根因

v3.2 把资源与战绩拆成独立缓存后，普通启动、切页和回前台都不再预先读战绩。升级后的新进程没有内存战绩快照，战绩页会显示空态「暂时无法获取战绩，可能尚未参与或网络较慢，可点击重试」。这个空态行虽然传了 `showRetry: true`，但 `BuildInfoNoticeRow` 当时没有接收具体动作，**内部的“重试”按钮被写死为资源／活动的 `LoadGameInfoAsync`**。于是点它只是重新读实时资源，从未调用 `LoadBattleRecordsAsync`，深渊和其他终局战绩自然一直为空；这并非米游社战绩接口或解析失败，也无需到官方 App 处理。

v3.2 的战绩接口、请求参数和解析代码没有被本修复改动；面板标题右侧的刷新与已有战绩快照上的失败「重试」原本就调用战绩加载器，问题在**无快照空态**的局部按钮接错回调。v2.0 会在进入页面时自动取战绩，所以旧版看起来直接有数据；v3.2 改为手动后，这个空态错误被暴露出来。

## 3. 修复内容

- `MainActivity.Info.cs`：`BuildInfoNoticeRow` 新增可选 `retryAction`、`retryStatus`、`retryAlreadyRunning`。未指定时仍默认读取资源，所有资源／活动既有调用保持原行为。`BuildInfoRetryButton` 允许为空态指定自己的在途判断，战绩重用 `_battleLoading`，不误用 `_infoLoading`。
- `MainActivity.GameRecords.cs`：没有战绩快照时，空态的“重试”现在显式调用 `LoadBattleRecordsAsync(force: true)`，状态文案为「正在获取深渊与战绩…」，并显示真实的「尚未读取」初始提示；读取后的空状态仍提供同一战绩回调。
- 保留 v3.2 边界：仅手动入口触发战绩读取；不恢复启动、切页、回前台、签到完成或资源完成后的自动战绩请求，不绕过账号冷却或验证保护。
- 测试：更新版本基线，回合17的接线断言改为核实三个战绩入口都调用战绩加载器，空态自定义动作和在途判断存在，资源调用仍保留默认资源回调。离线 **175 passed / 0 failed**。

## 4. 安装与验证边界

- 已安装 v3.2（versionCode 36）的用户可直接覆盖安装 `CheckinHub-3.2.01.apk`（versionCode 37 > 36，显示版本 3.2.01 > 3.2）；从 v2.0 或更早的正式签名版本也可直接安装此次新包，不需要卸载。升级应用不会替你清账号；仍不需要为本次修复重新开启后台刷新或提醒，它们继续保持你当前的选择。
- 安装后到「战绩」页，即使当前无缓存也应有战绩重试入口；点击底部空态“重试”或右上角“刷新”都应出现「正在获取深渊与战绩…」，成功时状态为「战绩已更新：N 个角色」。若页面显示网络失败、平台验证／限流或登录过期，那属于该次上游结果，按对应提示处理。
- 桌面证据：最终源码离线测试通过；Release **0 errors / 128 warnings**；apksigner v2/v3 true 且同一正式证书；zipalign 4字节校验成功；aapt2 versionCode **37** / versionName **3.2.01**；更新清单225 bytes 哈希上表；zip 800项 CRC无坏，519枚官方 WebP仍在。
- **验收边界**：没有 Android 真机或模拟器。离线用例是源码接线与版本/产物合同，不能代替在手机上实际点击并观察上游响应；本次未验证任何具体账号的米游社战绩服务端状态，也不能保证上游风控已解除。

## 5. 发布回执

- **提交与标签**：功能提交 `ea14c16d4ad9fb0b3d57b4e87af5335ff9fa93e2`（`fix(android): v3.2.01 route battle empty-state retry to battle loader`）；annotated tag `v3.2.01` 的对象为 `d6196822134cfd4fecc242ce1dd028fd79cc5287`，解引用到同一功能提交。该功能提交含最终源码、测试和预发布文档；其后只追加本回执并更新发布说明，没有改代码或 APK。GitHub `main` 与 Gitee `master` 的 `git ls-remote` 均指向 `ea14c16d…`，tag 指向上述 tag 对象。
- **Gitee 主源**：Release **1520279**，名称「CheckinHub v3.2.01 · 深渊与战绩空态重试修复」，tag `v3.2.01`，非预发行，目标 `ea14c16d…`，创建时间 `2026-12-26T21:39:12+08:00`。认证上传响应与最终读取绑定：APK 附件 **4374683**，`CheckinHub-3.2.01.apk`，22,733,533 bytes；清单附件 **4374685**，`CheckinHub-update.json`，225 bytes。认证 GET 返回两项自建附件的正式下载地址，说明与版本文本已替换为 Gitee `master` 绝对链接。
- **GitHub 备用镜像**：Release **498455612**，node `RE_kwDOWTPAn84dtdQ8`，名称同上，tag `v3.2.01`，非 draft／非 prerelease，目标 `main`，published `2026-12-26T13:41:20Z`。匿名 API 读回 APK 附件 **946666108**，22,733,533 bytes，`state=uploaded`，digest `sha256:07272622443634b8c0696b149baa3b72341cba6d05733c47067aecfcd8379477`；清单附件 **946666110**，225 bytes，`state=uploaded`，digest `sha256:95423b1cf84d56a64c26df1ce4de750ec658f25709044897b4dbc26ba0e75f83`。
- **匿名可读与字节回验**：Gitee `/releases/latest` 的匿名 API 本次仍返回 HTTP 403（限流侧），不记作成功；用无登录手机浏览器 UA 打开公开 `https://gitee.com/whyatt/checkin-hub/releases/latest` 得 HTTP 200，跟随重定向到 `…/releases/tag/v3.2.01`，页面包含新版本、新 APK 名、大小与哈希及最终回执。两端正式资产直链均无令牌匿名下载 HTTP 200：Gitee APK 22,733,533 bytes、SHA-256 `072726…9477`，清单225 bytes、SHA-256 `95423b…5f83`；GitHub APK 同样22,733,533 bytes、SHA-256 `072726…9477`，清单225 bytes、SHA-256 `95423b…5f83`。两份远端 APK 与 `dist/android/CheckinHub-3.2.01.apk`／最终 Signed APK逐字节相同，两份清单与本地更新清单逐字节相同；清单解析为 schema 1 / version `3.2.01` / tag `v3.2.01` / versionCode **37** / apk `CheckinHub-3.2.01.apk` / size **22733533** / 上列最终 APK SHA-256，绑定为真。
- **单次桌面观测，不是设备测速**：Gitee APK TTFB 约1.12秒、总11.77秒（本次单向观测约1.93 MB/s）；Gitee清单 TTFB 约0.76秒、总0.76秒。GitHub APK TTFB 约2.59秒、总13.56秒（约1.68 MB/s）；GitHub清单 TTFB 约5.64秒、总5.64秒。这些数字只说明本次桌面匿名回验完成，不代表手机网络速度、可用性SLA或未来持续可用。
- **最终测试与构建证据**：最终源码离线测试 **175 passed / 0 failed**，日志 `build/r32p1-tests-final.log`；Android Release **0 errors / 128 warnings**，日志 `build/r32p1-android-release.log`；归档与构建 Signed APK SHA-256 一致。最终 APK apksigner `Verifies`，v2/v3 true，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，DN仍为 CN=CheckinHub,O=Read-More-Books,C=CN；zipalign 4字节校验成功，aapt2 嵌入 versionCode **37** / versionName **3.2.01**；zip 800项 CRC无坏，519个官方 WebP保留。
- **未验证边界不因发布改变**：没有真机或模拟器，未在设备上实际点按战绩空态“重试”或页头“刷新”，也未用真实账号复现上游响应或验证特定 ROM 的升级安装。根因与修复由 v3.2／v3.2.01 源码控制流、离线接线断言、最终 Release 编译与产物协议确认；桌面匿名回验只证明两端分发、字节完整性、版本和清单一致、公开页面可读。安装验收与仍可能出现的上游错误分类见[安装指引](android-install-guide.md)。
