# CheckinHub v3.11 发布记录与匿名回读证据

记录时间：2027-01-01T11:41:35Z。本文件记录 v3.11 正式发布后的远端引用、发行版正文和匿名下载结果；测试与设备验收见 [v3.11 发布说明](release-notes-3.11.md)。

## 1. 发布提交与引用

- 发布提交：`1d85a3864e652a4508e2bf41a7399af950d33a38`（`feat(gacha): official HSR stats, unified login and per-game display settings (v3.11)`）。
- 提交范围：47 个文件，新增 3293 行、删除 531 行；包含 v3.10、v3.10.01、v3.11 的源码、测试、更新清单和说明文档。构建产物、截图、临时脚本与本机凭据未进入提交。
- 本地标签：轻量标签 `v3.11` 指向上述提交。
- GitHub `refs/heads/main`、`refs/tags/v3.11`：`1d85a3864e652a4508e2bf41a7399af950d33a38`。
- Gitee `refs/heads/main`、`refs/heads/master`、`refs/tags/v3.11`：`1d85a3864e652a4508e2bf41a7399af950d33a38`。
- Gitee `master` 从 `05dcff20ff7c48c27a5ae38901444343baed01c1` 快进到发布提交，仅用于应用内直连更新清单；`main` 同步指向同一提交。

## 2. 发行版与附件

| 项目 | GitHub | Gitee |
| --- | --- | --- |
| 发行版 | [v3.11](https://github.com/Read-More-Books/CheckinHub/releases/tag/v3.11) | [v3.11](https://gitee.com/whyatt/checkin-hub/releases/tag/v3.11) |
| 标识 | databaseId `506412226`；节点 `RE_kwDOWTPAn84eLzzC` | release id `1557329` |
| 状态 | 非草稿、非预发布；匿名 `releases/latest` 返回 `v3.11` | 非预发布；匿名 `releases/latest` 返回 `v3.11` |
| 标题 | CheckinHub v3.11 · 抽卡记录显示设置、星级筛选与清爽文案 | 同左 |
| APK 附件 | `CheckinHub-3.11.apk`，31,747,506 bytes | `CheckinHub-3.11.apk`，attachment id `4503673`，31,747,506 bytes |
| 更新清单附件 | `CheckinHub-update.json`，1,632 bytes，GitHub 摘要 `2b369b6b…93b8b9` | `CheckinHub-update.json`，attachment id `4503674`，1,632 bytes |
| 发布正文 | 去除首尾空白与换行归一后与 `docs/release-notes-3.11.md` 完全一致 | 同左 |

GitHub 发布时间：`2027-01-01T11:38:16Z`；创建时间：`2027-01-01T11:36:57Z`。

## 3. 匿名下载校验

不带任何账号令牌或 Cookie，分别从两个公开发行版的下载地址取回附件并逐字节计算 SHA-256：

| 来源 | 附件 | HTTP | 实测字节 | 实测 SHA-256 | 与本地成品 |
| --- | --- | --- | --- | --- | --- |
| GitHub | APK | 200 | 31,747,506 | `07e0b7586329e1cbb51a2378822a38da9e30c1ad59d90bbfee250aa78bbd9a53` | 一致 |
| GitHub | 更新清单 | 200 | 1,632 | `2b369b6b1f0a283b68c234fc71f403bf1854da029981123652ae18751093b8b9` | 一致 |
| Gitee | APK | 200 | 31,747,506 | `07e0b7586329e1cbb51a2378822a38da9e30c1ad59d90bbfee250aa78bbd9a53` | 一致 |
| Gitee | 更新清单 | 200 | 1,632 | `2b369b6b1f0a283b68c234fc71f403bf1854da029981123652ae18751093b8b9` | 一致 |

匿名下载实际跳转到 `release-assets.githubusercontent.com` 与 `foruda.gitee.com`，均返回 HTTP 200；清单与本地 `docs/update/CheckinHub-update.json`、`docs/update/latest.json`、`dist/android/CheckinHub-update.json` 的 SHA-256 相同。清单内容为 `version=3.11`、`tag=v3.11`、`versionCode=64`、`size=31747506`、上述 APK 摘要。

## 4. 匿名更新清单回读

- GitHub：`https://raw.githubusercontent.com/Read-More-Books/CheckinHub/main/docs/update/latest.json` → HTTP 200，1,632 bytes，SHA-256 `2b369b6b1f0a283b68c234fc71f403bf1854da029981123652ae18751093b8b9`。
- Gitee：`https://gitee.com/whyatt/checkin-hub/raw/master/docs/update/latest.json` → 跟随跳转到 `raw.giteeusercontent.com` 后 HTTP 200，1,632 bytes，SHA-256 同上。
- Gitee 直连：`https://raw.giteeusercontent.com/whyatt/checkin-hub/raw/master/docs/update/latest.json` → HTTP 200，1,632 bytes，SHA-256 同上。

两份匿名回读清单均解析为 `version 3.11`、`tag v3.11`、`versionCode 64`，APK 大小与摘要匹配。

## 5. 边界

- 本轮完成代码提交、双远端推送、双端正式发行版与附件上传、双端匿名回读；没有修改旧版 tag、旧发行版或重写历史。
- 发布不代表真实账号线上验收通过：v3.11 的设备界面证据来自独立离线模拟器与合成档案，真实账号协议、风控与未登录游戏的新活动响应仍以实际账号测试为准。
- 本记录本身随后续文档提交推送；`v3.11` 标签和两个发行版附件保持指向并来自发布提交 `1d85a38`，不因文档提交移动。
