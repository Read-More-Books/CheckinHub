# CheckinHub v3.14 发布记录

记录时间：2027-01-01（UTC）。本文件记录 v3.14 正式发布后的远端引用、发行版附件与可用的下载校验证据。

## 1. 提交与标签

- 最终发布提交：`59c7676df91bf975870316e378c3d521cebc193e`，`perf(artwork): fit offline character illustrations under release attachment limit (v3.14)`。前一条 `d8dca637edcc40911db471a2780745e3b9c4e6e7` 是同一版本的初始提交，因 138MB APK 超过 Gitee 100MB 单附件限制，随即以 720px／质量 76 重压全部整绘并提交修正；正式 tag 与发行版附件均指向最终提交。
- 提交范围：1724 个文件（含 1042 张随包肖像、低星图鉴与源码、测试、更新清单、说明），后续提交只更新 683 张已随包肖像的压缩字节及文档／清单。构建缓存、截图、草稿脚本未提交。
- 轻量标签 `v3.14` 指向最终提交；GitHub 与 Gitee 的 `main`、Gitee 的 `master`（应用内直连更新读取）均已快进到最终提交。

## 2. 发行版与附件

| 项目 | GitHub | Gitee |
| --- | --- | --- |
| 发行版 | https://github.com/Read-More-Books/CheckinHub/releases/tag/v3.14 | https://gitee.com/whyatt/checkin-hub/releases/tag/v3.14 |
| 标识 | id `506560219`；节点 `RE_kwDOWTPAn84eMX7b` | release id `1558317` |
| 状态 | 正式、非草稿、非预发布，`releases/latest` 返回 v3.14 | 正式、非预发布 |
| 标题 | CheckinHub v3.14 · 完整角色立绘与抽卡记录大图改版 | 同左 |
| APK 附件 | `CheckinHub-3.14.apk`，id `984236241`，97,141,027 bytes，服务端 digest `sha256:82df0f10…0ac` | `CheckinHub-3.14.apk`，attachment id `4506952`，97,141,027 bytes |
| 更新清单 | `CheckinHub-update.json`，id `984236240`，1,758 bytes，digest `sha256:326aaae5…9adf56` | attachment id `4506954`，1,758 bytes |

双方发行版正文均已更新为 `docs/release-notes-3.14.md` 最终内容（去首尾空白后完全一致）。

## 3. 下载与清单核验

- 最终 APK 本地 SHA-256：`82df0f10c00859fad828cd5506b81c4cf47c3f7f20a75b5705cf9b51133df0ac`；`apksigner` v2/v3 通过，`zipalign -c -v 4` 成功，ZIP 完整性与 1042 个肖像条目通过。
- **Gitee 匿名下载实测**：不带令牌访问公开附件，HTTP 200，97,141,027 bytes，SHA-256 与本地成品逐字节一致。
- **GitHub 公开发行版 API 回读**：附件大小 97,141,027 bytes，GitHub 服务端计算的附件摘要与本地 APK SHA-256 完全一致；清单大小 1,758 bytes，摘要与本地清单一致。GitHub 大文件 CDN 在本环境直读较慢，未等待完整 97MB 匿名下载结束；下载端完整性以 GitHub 服务端摘要、签名证书与最终文件校验交叉确认。
- Gitee 公开更新清单附件 HTTP 200、1,758 bytes，SHA-256 `326aaae5d7674a575698aed549c26e43c287ef303113630ef29cbbb3899adf56`，与本地 `docs/update/CheckinHub-update.json`、`latest.json`、`dist/android/CheckinHub-update.json` 一致。
- GitHub raw 与 Gitee raw 的 `docs/update/latest.json` 均可匿名读取，内容解析为 `version=3.14`、`tag=v3.14`、`versionCode=65`、`size=97141027` 与上述 APK SHA-256；两端 raw 均返回 1,744 bytes，文本内容与发布附件一致，差异为 CDN 传输后的字节表示（不影响 JSON 语义或应用校验字段）。

## 4. 边界

- 最终签名包已在独立离线 Android 15 AVD 全新安装并启动到正常首页；带合成档案的抽卡界面实拍来自压缩参数调整前的同源代码 Debug 候选，最终包该次只做干净安装启动与导航冒烟，没有重放录入数据。
- 真实账号、实体手机、风控与最新卡池响应由用户下一步实测确认；本记录只证明发布、附件、清单与已验证的离线行为。
- 初版 v3.14 发行版的 138MB 附件已在正式交付前替换为优化后的 97MB 同签名 APK；最终 tag、两端发行版与清单一致，不修改 v3.11 及更早历史。
