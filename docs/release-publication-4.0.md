# CheckinHub v4.0 发布记录

记录时间：2027-01-02（UTC）。本文件记录正式版 v4.0 的提交、签名包、离线验收、双端发布、匿名回读及为满足 Gitee 仓库配额而做的一处历史附件归档。

## 1. 版本与提交

- `ApplicationDisplayVersion=4.0`，`ApplicationVersion=67`；线上上一正式版 v3.15 为 versionCode 66，v3.16 等中间候选均未发布。按用户指定的正式里程碑取主版本 +1：本版聚合 v3.15 后的抽卡统计/立绘/折叠改版、弱网可续传下载与实时速度 ETA、米游社默认低风险签到模式，详见 [v4.0 发布说明](release-notes-4.0.md)。
- 发布提交：`bfdf2bc55980c882b1a902a2ea3d69af3e314651`，`release: v4.0 gacha redesign, resumable updates and low-risk check-in defaults`。范围 61 个跟踪文件（53 修改、8 新增），包括源码、测试、图片替换、发布说明、README、CHANGELOG 与三份更新清单；`dist/` 与 `build/` 不计入提交。
- 轻量标签 `v4.0` 指向发布提交；GitHub `main`、Gitee `main` 与 `master` 均快进到该提交。发布后补记本文件的文档提交不移动标签、不改写已发布包。

## 2. 离线验证与签名包

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --no-restore`：**passed=353 failed=0**，日志 `build/r86-tests.log`。覆盖持久折叠、确认跳转、立绘门槛、等宽统计、去标签资产、弱网续传/遥测、风控预防画像/节拍/写不重放等。
- `dotnet publish src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --no-restore`：退出码 0，日志 `build/r86-publish.log`。
- 成品：`dist/android/CheckinHub-4.0.apk`，**96,940,323 bytes（92.45 MiB）**，SHA-256 `df708c6010525e2ca76412bffec030e95f10d1380500ec22bac76b9f7e4a150a`，与 `build/CheckinHub-4.0.apk`、Release `publish/` 的签名包相同。
- `aapt2 dump badging`：包名 `com.checkinhub.app`，`versionCode='67'`、`versionName='4.0'`，minSdk 24、targetSdk 36。
- `apksigner verify --verbose --print-certs`：退出码 0，v2=true、v3=true；签名证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`。`zipalign -c -v 4` 退出码 0；Python `zipfile.testzip()` 返回 None，2882 条目，其中 `assets/gacha-portraits/*.webp` 为 1042 个。
- 更新清单 `docs/update/latest.json`、`docs/update/CheckinHub-update.json`、`dist/android/CheckinHub-update.json` 三份内容一致，本地磁盘 1,722 bytes（CRLF），SHA-256 `2ef67643a3145b37352ccf23af8565a103e437836342f0aafe840b1f927362af`；字段 version=4.0、tag=v4.0、versionCode=67、size=96,940,323、APK SHA 与成品一致。

## 3. Android 15 离线模拟器验收

- 独立 AVD 以 `-no-window -no-audio -no-boot-anim -gpu swiftshader_indirect -no-snapshot -wipe-data` 冷启动，启动日志 `build/r86-emulator.log`；最终签名包 `adb install -r` 返回 `Success`，系统包信息确认 versionCode 67 / versionName 4.0。
- 实拍：空白初始化页随后进入首页（`build/r86-final-home3.png`）；抽卡页六个游戏卡片与读取确认入口可见（`build/r86-final-gacha-games.png`）；设置页“稳健签到模式”说明完整且默认开启（`build/r86-final-settings.png`）。XML 与截图原件均在 `build/r86-final-*`。
- 清洁安装不含真实账号、抽卡记录或登录凭据，因此最终签名 APK 的实拍是启动/导航/默认开关冒烟；带数据的等宽统计、折叠展开、立绘点击和真实网络风控触发率未在最终包上实拍，由离线契约测试和用户真机验证补充。验收结束后模拟器进程已退出，无遗留模拟器。

## 4. 双端正式发行版

| 项目 | GitHub | Gitee |
| --- | --- | --- |
| 发行版 | https://github.com/Read-More-Books/CheckinHub/releases/tag/v4.0 | https://gitee.com/whyatt/checkin-hub/releases/tag/v4.0 |
| 标识 | release id `507423244` | release id `1561967` |
| 状态与标题 | 正式、非草稿、非预发布；`CheckinHub v4.0 · 抽卡体验、更新韧性与签到防触发正式版` | 同左 |
| APK | `CheckinHub-4.0.apk`，asset id `988665980`，96,940,323 bytes；服务端 digest `sha256:df708c60…a150a` | attachment id `4517459`，96,940,323 bytes |
| 更新清单 | `CheckinHub-update.json`，asset id `988665983`，1,722 bytes；服务端 digest `sha256:2ef67643…362af` | attachment id `4517461`，1,722 bytes |

- 两端正文均为本仓 `docs/release-notes-4.0.md`；GitHub API 正文为 CRLF、本地为 LF，按换行归一化后逐字符一致。GitHub `--latest --verify-tag` 指向 v4.0。
- GitHub 服务端计算的 APK 与清单摘要分别与本地 SHA-256 完全一致；Gitee 上传回执大小与匿名下载清单摘要交叉核对。

## 5. 匿名回读

- **Gitee APK**：不带令牌跟随公开附件重定向，HTTP 200，96,940,323 bytes，46.8 秒，SHA-256 `df708c60…a150a` 与本地逐字节一致；落盘 `build/r86-anon-gitee.apk`。
- **两端更新清单附件**：匿名 HTTP 200，1,722 bytes，SHA-256 `2ef67643…362af`；Gitee 走浏览器附件 URL，GitHub 浏览器下载在本环境断连，改走公开 Release Asset API（不带令牌）重定向到公开资产 CDN 后成功，落盘 `build/r86-anon-gh-api-manifest.json`。
- **两端 raw 更新源**：GitHub raw、Gitee raw 均匿名 HTTP 200，1,708 bytes（LF），SHA-256 `04310da93846c5294b587f156cd9cb02beb3476dcf6b0e37c64b6d2394ce5248`；JSON 解析 version=4.0、tag=v4.0、versionCode=67、size=96,940,323、APK SHA 与成品一致。磁盘 CRLF 与 raw LF 仅换行表示差异。
- **GitHub APK 匿名回读**：浏览器附件地址在本环境断连；不带令牌访问公开 Release Asset API 得 302 到 `release-assets.githubusercontent.com`，以其公开短期重定向地址发 20 路并发 Range GET（逐段核对 HTTP 206 与 Content-Range），49.6 秒收齐 96,940,323 bytes，SHA-256 `df708c60…a150a` 与本地一致；落盘 `build/r86-anon-github-parallel.apk`。GitHub API 本身另报告的服务端附件 digest 亦相同。

## 6. Gitee 存储配额处理（历史附件归档）

- 首次上传 v4.0 APK 时 Gitee 返回 HTTP 400：`验证失败：文件大小已超出仓库附件配额：1 GB`。审计现存上传附件合计 1,046,990,143 bytes（约 998.49 MiB），加上新包会超过 1 GiB。
- 为保证任何已登录或匿名用户仍能从国内主源下载正式版，撤下 **v3.14 的一个已过时二进制附件** `CheckinHub-3.14.apk`（release id `1558317`，attachment id `4506952`，97,141,027 bytes）。删除前确认本地 `build/CheckinHub-3.14.apk` 与 `dist/android/CheckinHub-3.14.apk` 均为 SHA-256 `82df0f10…0ac` 并保留，且 GitHub v3.14 附件作为公开镜像；Gitee v3.14 的发布说明、标签、更新清单和源码归档保留，仅该旧 APK 的 Gitee 附件不再提供。记录见 `build/r86-gitee-quota-maintenance.json`。
- 释放空间后重新上传 v4.0 APK 与更新清单成功（HTTP 201），未删除其他版本附件。本说明同时作为对外存储变更记录；若后续版本继续增长，需要进一步归档旧附件或扩展发布存储。

## 7. 真实环境边界

- 本次没有使用真实米游社、森空岛或游戏账号发送签到、抽卡或资源请求；预防模式的实际触发率、真实登录续期、实体手机和深色/大字号渲染由用户真机继续验证。
- 风控预防改动是减少请求、修正身份画像与节奏、防止重放和清除错误冷却；不声称保证绝不触发。
