# CheckinHub v3.3.01 — 深渊与战绩图标观感修正

**版本判定：小改／修订，v3.3 → v3.3.01（+0.01，versionCode 固定 38→39）。** 只修正 v3.3 之后用户指出的既有视觉问题：其他板块标题图标已合适，深渊与战绩的手柄图标仍显小；没有新增能力、数据或交互变化，不抬高功能迭代档。v3.3 的全部功能、默认值和数据保持。

## 根因与修复

v3.3 已将共享标题盒统一为44dp、普通标题图标28dp，但 ic_gamepad 是宽扁手柄轮廓，墨迹高度只占方形视口约六成；同样28dp绘制时视觉上明显小于圆/方图标。仅对该资源使用 **38dp 绘制尺度 + 38dp ImageView**，仍居中放在原44dp圆角盒中，约36dp宽的轮廓不裁边；其他所有板块仍28dp，标题、盒背景、字号、布局不动。不是全局再放大造成别的板块过重。

改动文件：src/CheckinHub.Android/Ui/Hierarchy.cs（sectionGlyphDp 只对 ic_gamepad 取38）；Round18 新增 R25.1 断言，Round10 原28dp字面量契约更新为按资源解析并校验其他图标仍28dp。

## 交付与验证（v3.3.01）

- APK：**CheckinHub-3.3.01.apk**，versionCode **39** / versionName **3.3.01**，**22,758,109 bytes**。
- APK SHA-256：`5fc9afa59a93edda252dbeae77891c16500ef625a8d2c3f89f0929c629c931fe`。清单 CheckinHub-update.json：225 bytes，SHA-256 `020242e7572194034dc381575f9a693166a909d7f83a35bf8c894fc5f81f7cb4`；docs/update/latest.json：981 bytes，指向 v3.3.01 的 Gitee 资产。
- 同签名同包名沿用正式证书；apksigner v2/v3 true，zipalign成功，aapt2 versionCode39/versionName3.3.01。
- 离线 **passed=184 failed=0**（v3.3 的183 + 新 R25.1）；Android Release 完整重建 **0 errors / 137 warnings**。
- 保留 v3.3：v5图标与统一 CheckinHub 名称、纯本地背景与板块不透明度/背景柔化、全页面醒目平台风控人工验证一次、崩铁/鸣潮详细链接导入指导、Gitee API→Gitee raw直连清单→GitHub的更新回退。
- 未验证：无真机/模拟器，未实测各密度栅格最终视觉；38dp为按手柄轮廓占比修正的几何值，需设备确认。其他板块未改。

## 关于崩铁小程序链接与云鸣潮（仅分析，不在本补丁实现）

- `#小程序://星穹铁道/LISjIvWkaQIFzwg` 是微信小程序的分享路径/短码，不是含用户授权的抽卡 API URL，也没有 authkey。外部 Android 应用不能直接打开并取得微信登录态、调用其内部记录接口或读取页面数据；它不是可交给现有 GachaService 的链接。用无障碍/截屏/自动点击操控官方小程序属于跨应用自动化，依赖微信登录与私有接口、极易失效且涉及隐私，不应当作正式抓取方案。若官方小程序自身能分享出含临时授权的 https 记录链接，用户可以像官方记录页一样粘贴，但仅该 #小程序 字符串不够。
- 云鸣潮的登录态属于库洛/云游戏会话，受应用沙箱保护，CheckinHub没有官方OAuth/开放接口借用它；抽卡接口仍要用户会话生成的 record_id/player_id。读取其他应用登录凭据或自动化其会话既不可靠也不符合最小权限，所以不能实现“点一下自动沿用云鸣潮登录自动同步”。可保留用户主动打开官方记录页→系统分享/剪贴板→回本应用手动读取的路径，未来若官方提供可撤销的授权接口再接。

## 发布回执

- **代码与文档提交**：`be42b483ad9e0420989a0f2beb02da4cd58daea3`（v3.3.01 图标修复、元数据与验证文档）；本地 `main` 已推送到 GitHub `main` 与 Gitee `master`。annotated tag **v3.3.01** 对象 `0824681b85ba40d7ca05c2a0bba31e8a4c838e99`，解引用为上述提交；双端 tag 已推送。回执此节的 docs 提交在 tag 之后，不移动既有 tag。v3.3 的既有提交/tag不改写；其带仍为28dp旧图标的 APK 已被本补丁取代，Gitee v3.3 Release 已撤回，GitHub 仅有的未发布草稿已删除。
- **Gitee 正式 Release**：[v3.3.01 · 深渊与战绩图标观感修正](https://gitee.com/whyatt/checkin-hub/releases/tag/v3.3.01)，release id **1520490**，tag `v3.3.01`，prerelease=false，target `be42b483ad9e0420989a0f2beb02da4cd58daea3`，created_at `2026-12-26T22:13:54+08:00`。附件：APK id **4375424**、22,758,109 bytes、[直链](https://gitee.com/whyatt/checkin-hub/releases/download/v3.3.01/CheckinHub-3.3.01.apk)；manifest id **4375426**、225 bytes、[直链](https://gitee.com/whyatt/checkin-hub/releases/download/v3.3.01/CheckinHub-update.json)。正文经 Gitee API 读回已编辑，为本回执前的最终说明。
- **GitHub 正式 Release**：[v3.3.01](https://github.com/Read-More-Books/CheckinHub/releases/tag/v3.3.01)，id `RE_kwDOWTPAn84dtl5Z`，tag `v3.3.01`，isDraft=false、isPrerelease=false，publishedAt `2026-12-26T14:20:45Z`。读回 APK 附件名为 CheckinHub-3.3.01.apk、state=uploaded、22,758,109 bytes、digest `sha256:5fc9afa59a93edda252dbeae77891c16500ef625a8d2c3f89f0929c629c931fe`；manifest state=uploaded、225 bytes、digest `sha256:020242e7572194034dc381575f9a693166a909d7f83a35bf8c894fc5f81f7cb4`。两人可读的正式 release 地址已生效。
- **匿名字节验证（桌面网络，不是手机）**：Gitee 普通移动 Chrome UA 直接下载 APK HTTP200、22,758,109 bytes，SHA-256 `5fc9afa59a93edda252dbeae77891c16500ef625a8d2c3f89f0929c629c931fe`；manifest HTTP200、225 bytes，SHA-256 `020242e7572194034dc381575f9a693166a909d7f83a35bf8c894fc5f81f7cb4`，JSON逐字段绑定 version3.3.01/tagv3.3.01/versionCode39/size/sha/apkUrl。桌面观察到 Gitee APK TTFB约0.88s、总11.04s。GitHub 匿名下载 APK HTTP200、22,758,109 bytes、同SHA；manifest HTTP200、225 bytes、同SHA；TTFB约2.46s、总16.65s（本机需关闭schannel吊销在线检查，仅下载工具设置，不是手机测速）。
- **更新直连**：发布后以应用UA匿名 GET [Gitee raw latest.json](https://gitee.com/whyatt/checkin-hub/raw/master/docs/update/latest.json) 得 HTTP200、967 bytes、SHA-256 `b1e09961f279304ef848fedc2311ea978e2b308ff8ac588bbce9a21edcd98588`；JSON确认 tag=v3.3.01、version=3.3.01、versionCode=39、size=22758109、sha=复建APK哈希，apkUrl指向上述 Gitee v3.3.01 附件。Gitee对raw的换行规范化后字节数与本地工作文件不同：本地981 bytes含CRLF，SHA-256 `555f42f04962a216bf98a487c26764efacd37fb9125e1dce323ca7dd42297528`；线上967 bytes为LF，SHA-256 `b1e09961f279304ef848fedc2311ea978e2b308ff8ac588bbce9a21edcd98588`（就是上面的响应字节，已复取两次一致）。JSON语义绑定一致，不把本地文件哈希当线上哈希。未在手机内走完真实自动更新。
- **构建证据**：同签名正式证书（SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`），apksigner v2/v3 true；zipalign -c 4成功；aapt2 package com.checkinhub.app、versionCode39、versionName3.3.01。离线测试 **184 passed / 0 failed**；Android Release 完整重建 **0 errors / 137 warnings**；最终APK归档 dist/android/CheckinHub-3.3.01.apk。没有设备实测最终栅格观感，结论范围为编译、离线断言、产物与下载校验。

