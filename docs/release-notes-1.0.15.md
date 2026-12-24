# CheckinHub Android 1.0.15（versionCode 17）Release 说明

> 本轮只构建与归档，**尚未发布 GitHub Release / tag**；以下内容供用户确认后发布时直接使用。`1.0.15` 的最终产物以下方「产物信息」为准，包含本轮四项修复（动画生命周期、诚实进度状态、真实图标与无占位对齐、精简分层诊断导出）、设置“显示未开放活动”在界面与提醒两侧一致生效，以及历战余响语义返工；此前记录的大小/哈希均已被最终构建取代。

## 更新内容

- **构建改为 Release**：关闭调试包标记（manifest 无 `android:debuggable`），启用 Mono AOT / Profiled AOT 与程序集裁剪，安装包体积明显减小，冷启动更快。
- **改用正式自用签名**：Release 使用 `build/keystore/release.keystore`（`CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096，有效期 10000 天）；Debug 继续使用原有调试证书。
- **应用内自动更新**：签名校验改为运行时比较当前安装证书与下载 APK 证书（未硬编码旧证书指纹），1.0.15 之后的版本可正常自动更新。
- **活动 / 玩法图标核对与修正**：
  - 移除误用活动缩略图/角色插画充当固定玩法图标的素材：鸣潮「冥歌海墟」不再使用角色插画，崩坏3「超弦空间」「记忆战场」不再使用带文字的横幅图；这些条目不接入图标，也不预留透明占位。
  - 既有 21 个真实素材继续按核对结果保留（星铁历战余响、探索派遣来自 StarRailRes 官方 UI 图标；绝区零丽都城募及调查点数来自 Nanoka / Hakushin 对应物品图标）。最终接入 2 个鸣潮素材：周本 `weeklyData` → `ww_weekly` / `act_ww_weekly.png`，通行证等级及经验 → `ww_battlepass` / `act_ww_battlepass.png`；来源为 [leck995/WutheringWavesTool 固定 commit `d08a16ad…`](https://github.com/leck995/WutheringWavesTool/blob/d08a16ad35b3ee7d0e90118c454ebba964c83a0f/wwt-app/src/main/resources/cn/tealc/wutheringwavestool/image/kujiequ/weeklyInst.png)，原字节复制、FXML/ViewModel/语言绑定交叉确认用途。**可信度 B：第三方仓库而非官方发布、未真实账号实测；README 标称 MIT 但无独立 LICENSE、游戏图片再分发授权未确认。**
  - 最终本地共 23 个真实 `act_*`（22 PNG + 1 WebP），`LocalActivityIconRes` 只映射实际存在的资源。`BuildProgressRow` 无图标时不添加任何 View/间距；`ActivityIconView` 初始 Gone，只显示加载成功的 bitmap，失败不留色块。完整来源 URL、原路径、SHA-256、授权限制、已接入/仍缺失逐项清单见 [android-activity-icons.md](android-activity-icons.md)。
- **进度提示语义返工（最终构建已包含）**：星铁「历战余响」的便笺计数字段是本周**剩余可获取奖励次数**，不是已领取次数。此前误把它显示为已领取并称领完，现纠正为独立的「剩余可领取机会」中性模板，永不根据该计数推断已领取/已完成；详见 [CHANGELOG.md](../CHANGELOG.md) 与 [进度语义核对矩阵](android-activity-status-audit.md)。
- **动画生命周期与闪退防护**：`AnimatorUtil.Start` 统一强引用注册并处理一次性 `ValueAnimator` 的结束/取消/释放，`CancelAll` 随 Activity 销毁清场；PulseDeck 及背景、二维码、下拉刷新、输入控件、启动页、桌面组件、Checkin 进度等加入引用 → generation/attached 校验，detach 后旧回调失效。`LoadGameInfoAsync.finally` 改走版本化防抖 `RequestDataPageRender`，移除无条件整页重绘，不靠调高慢操作阈值掩盖卡顿。
- **诚实进度与开关一致性**：达标只说“已达标”，可领取/已领取需要显式奖励事实，已完成/已通关/已结束分开；未知保持中性计数。设置新增“显示未开放活动”（`show_unopened_activities`，默认 `true`），统一的可见性规则用于概览/社区/注意力筛选、提醒候选和缓存签名；不改变体力提醒、已到期停止与限流规则。
- **诊断导出精简但仍保留证据**：纯 Core `DiagnosticReportFormatter` 合并同异常的不同 handler/终止记录并给发生次数与首次/最近时间，保留每个唯一异常的完整因果栈，对 SlowOp/Jank/关键时间线做摘要并说明折叠；预算只裁可选明细。Android 保留每次原始 crash 文件和轮转 `diagnostic.log` 不改写，Init 尽早使用真实版本；复制/导出提示精简字节数与崩溃组数。
- **本轮修复与验证详情见 [CHANGELOG.md](../CHANGELOG.md)、[进度语义核对矩阵](android-activity-status-audit.md)。**
- **文档与下载页**：新增静态下载页 `index.html`、安装指引 `docs/android-install-guide.md`；README 更新构建与签名说明。

## 一次性升级代价（重要）

1.0.15 起更换了签名证书，Android 不允许不同证书的 APK 覆盖安装：

- **1.0.14 及更早版本的用户必须先卸载旧版，再安装 1.0.15**。
- 卸载会清空应用私有目录中的**本地账号与签到历史**（应用内没有云同步）；卸载前请自行确认是否有需要保留的数据。
- 安装 1.0.15 后，后续版本只要继续使用同一把 `release.keystore` 签名，即可正常覆盖安装与应用内自动更新。

## 安装提示

请只从官方固定页面下载，并参考 [android-install-guide.md](android-install-guide.md)：

1. 只从固定页面下载 APK；
2. 给浏览器授权一次「安装未知应用」；
3. 关闭 Play 保护扫描与厂商纯净模式（小米 / 华为等可能拦截侧载）；
4. 不要用微信或网盘转发安装包。

## 产物信息（待发布时填写 / 核对）

- 构建输出（仓库既有 Release 目录）：`D:\why\CheckinHub\src\CheckinHub.Android\bin\Release\net10.0-android\com.checkinhub.app-Signed.apk`（归档到 dist 时可命名 `CheckinHub-1.0.15.apk`）
- 版本：`1.0.15`（versionCode `17`）
- 大小：**18,515,884 bytes（约 17.66 MiB）**
- SHA-256：`76b8a90b75d54c64a0d6b5d8912cab43003c14db4b109fdb4c9a17370ef24f4c`（最终源码 Release 构建；旧大小/哈希已失效）
- 签名证书：`CN=CheckinHub, O=Read-More-Books, C=CN`
- 证书 SHA-256：`7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`
- 最终校验：`aapt2 dump badging <APK>` 返回 `com.checkinhub.app`、`versionCode=17`、`versionName=1.0.15`、`minSdkVersion=24`、`targetSdkVersion=36`；`jarsigner -verify -verbose -certs <APK>` 退出码 0（已签名，证书 `CN=CheckinHub, O=Read-More-Books, C=CN`）；`keytool -printcert -jarfile <APK>` 退出码 0 且 SHA-256 指纹与上一致。本次未重新运行 apksigner，因此不把 v2/v3 校验结果作为本次实测。
- 限制：无真机/真实账号，未实测游戏接口返回值、修复后的长时间动画/前后台切换、系统通知或完整 UI 截图；已实际运行 31 条离线断言、Release 构建/签名与包元信息校验，不等同真机验证。外部接口语义证据为第三方文档/开源实现与本地字段复核，历战余响/其他不确定字段未获米哈游官方契约或账号实测。两项新增鸣潮图标为第三方 B 且再分发授权未确认；未实测安装后显示。
