# CheckinHub Android 1.0.15（versionCode 17）Release 说明

> 本轮只构建与归档，**尚未发布 GitHub Release / tag**；以下内容供用户确认后发布时直接使用。

## 更新内容

- **构建改为 Release**：关闭调试包标记（manifest 无 `android:debuggable`），启用 Mono AOT / Profiled AOT 与程序集裁剪，安装包体积明显减小，冷启动更快。
- **改用正式自用签名**：Release 使用 `build/keystore/release.keystore`（`CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096，有效期 10000 天）；Debug 继续使用原有调试证书。
- **应用内自动更新**：签名校验改为运行时比较当前安装证书与下载 APK 证书（未硬编码旧证书指纹），1.0.15 之后的版本可正常自动更新。
- **活动 / 玩法图标核对与修正**：
  - 移除误用活动缩略图/角色插画充当固定玩法图标的素材：鸣潮「冥歌海墟」不再使用角色插画，崩坏3「超弦空间」「记忆战场」不再使用带文字的横幅图；这些条目改为空白图标位。
  - 新增官方图标：星铁「历战余响」「探索派遣」（来源 StarRailRes 官方 UI 图标）、绝区零「丽都城募」（来源 Nanoka / Hakushin 官方物品图标）；绝区零「调查点数」核对为官方 `InvestigationPoints` 图标。
  - 完整逐项对照、来源 URL 与仍缺失项见 [android-activity-icons.md](android-activity-icons.md)。
- **文档与下载页**：新增静态下载页 `site/index.html`、安装指引 `docs/android-install-guide.md`；README 更新构建与签名说明。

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

- 文件名：`CheckinHub-1.0.15.apk`
- 版本：`1.0.15`（versionCode `17`）
- 大小：`18,115,381` bytes（约 17.28 MiB）
- SHA-256：`ff09ecb11b2c9b651cc41c72aca91597fc2519b32d39cbbf69437f04de08251b`
- 签名证书：`CN=CheckinHub, O=Read-More-Books, C=CN`
- 证书 SHA-256：`7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`
