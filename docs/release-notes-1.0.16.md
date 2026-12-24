# CheckinHub Android 1.0.16（versionCode 18）Release 说明

> **这是修复后的正式补发版。** v1.0.15 的已发布旧资产保留、不替换；请下载本页对应的 `CheckinHub-1.0.16.apk`。发布页：https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.16

## 为什么正式补发 1.0.16

- GitHub 上已发布的 v1.0.15 仍是旧构建（`CheckinHub-1.0.15.apk`，18,115,381 bytes，SHA-256 `ff09ecb11b2c9b651cc41c72aca91597fc2519b32d39cbbf69437f04de08251b`），不包含本轮修复。
- 本轮最终修复包原先仍使用 `1.0.15 / versionCode 17`。`AutoUpdater.ParseRelease` 比较远端 Release tag 版本与当前安装版本，所以装了修复包也会认为已经是最新，而且远端下载仍是旧包，导致用户反馈“我无法检测更新”。
- 现在把修复版本正式升级为 **1.0.16（versionCode 18）**，以新提交、新 annotated tag、新 GitHub Release 和新资产发布。已安装 `1.0.15 / 17` 的用户应更新到本版；旧 `v1.0.15` 的提交、tag、Release 和资产均不改写、不删除、不移动。

## 更新内容

- **闪退与动画生命周期**：统一强引用注册动画、结束时注销释放和异常隔离，页面销毁时清场；动画 owner 增加引用、attached、generation 校验，旧回调不能改新状态。信息页加载结束改为走版本化合并重绘，删除无条件整页重绘，未调高慢操作或卡顿阈值。
- **诚实进度状态**：达标、奖励可领取、已领取、已完成、已通关、已结束等分开呈现。星铁历战余响的 `weekly_cocoon_cnt` 按“本周剩余可获取奖励次数”显示，不误报为已领取；歧义字段保持保守中性。
- **活动图标与对齐**：移除无图时的透明占位 View 和多余间距；图标加载失败不占位。应用打包 **23 个真实 `act_*` 图标**，新增鸣潮周本 `act_ww_weekly.png` 与通行证 `act_ww_battlepass.png`。两项来自第三方开源项目（可信度 B；非厂商发布、未真实账号实测，游戏图片再分发授权未确认），来源、固定 commit、原路径与 SHA-256 见 [android-activity-icons.md](android-activity-icons.md)。
- **“显示未开放活动”**：设置新增该开关（默认开启，持久化键 `show_unopened_activities`）；未开放活动在界面与到期提醒候选中一致过滤，不改变体力提醒、已到期停止或限流。
- **精简分层诊断导出**：同一异常跨 handler/终止记录去重并统计发生次数、首次和最近时间，保留每个唯一异常的完整因果栈；SlowOp/Jank 与关键时间线摘要并标明折叠。原始 crash 文件与轮转日志保留不改写，应用版本尽早记录真实值；复制/导出提示精简字节数和异常组数。
- **自动更新恢复可检测**：本版 `ApplicationDisplayVersion=1.0.16`、`ApplicationVersion=18`，当前版本回退常量同步为 `1.0.16`；GitHub `releases/latest` 指向非草稿、非预发布的新版本及新资产。

## 升级与安装

- **1.0.14 及更早版本的一次性换签名代价仍适用**：旧版为调试签名，必须先卸载旧版，再手动安装 `1.0.15` 或 `1.0.16`，不能直接覆盖。卸载会清空应用私有目录内的本地账号与签到历史（无云同步），请自行确认。
- **同签名的 1.0.15 最终包可直接应用内更新到 1.0.16，无需卸载**。1.0.15 的已发布旧资产保留但仍是旧代码；更新到 1.0.16 才能获得上述修复。
- 请只从官方下载页或 GitHub Releases 获取 APK，并参照 [android-install-guide.md](android-install-guide.md) 完成安装。

## 产物信息（实际核验）

- 归档：`D:\why\CheckinHub\dist\android\CheckinHub-1.0.16.apk`，与 Release 构建输出 `D:\why\CheckinHub\src\CheckinHub.Android\bin\Release\net10.0-android\com.checkinhub.app-Signed.apk` 逐字节一致。
- 大小：**18,515,884 bytes（约 17.66 MiB）**。
- SHA-256：`5b62c73d4d7241de5a2c5324bfa929857a9d24b250712ac5156adc324f2e7e9c`。
- `aapt2 dump badging`：包名 `com.checkinhub.app`，versionCode `18`，versionName `1.0.16`，minSdk `24`，targetSdk `36`，compileSdk `36`，native-code `arm64-v8a` / `x86_64`。
- `apksigner verify --verbose --print-certs` 退出码 0：`Verifies`；APK Signature Scheme **v2: true、v3: true**（v1/v3.1/v4: false）。签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096 / SHA384withRSA，证书 SHA-256 `7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`，与旧 1.0.15 同一签名证书；`keytool -printcert` 也实际通过。
- `aapt2 dump resources` 实际列出 **23 个** `drawable/act_*`，名称集合与构建源码中的 23 个真实图标文件逐一一致（包含 `act_ww_weekly`、`act_ww_battlepass`）。
- 离线回归：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` → `RESULT passed=31 failed=0`，退出码 0。
- Release 构建：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo -v minimal` → 退出码 0，**0 errors / 121 warnings**，耗时 `00:01:11.64`；使用仓库既有 `build/keystore/release.keystore` 的 Release 签名配置（不是调试签名）。

## 未验证项与限制

- 没有真机或真实游戏账号：未实测从已安装旧版点击更新、下载 APK、Android 系统安装器覆盖、长时间动画/前后台切换、通知或真实游戏接口返回值。实际完成的是离线逻辑断言、Release 签名构建、包元信息/签名/资源数量核验以及发布后 GitHub API/远程引用检查。
- 部分游戏字段语义依据第三方开源实现与文档，没有厂商官方字段契约或真实响应复测；不明确字段保持保守展示。两项鸣潮图标为可信度 B 的第三方素材，再分发授权未确认且未做真机视觉实测。
