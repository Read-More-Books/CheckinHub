# Third-party notices / 第三方图标许可

## Phosphor Icons · Duotone（并采用其 Fill 星形）

- 项目：Phosphor Icons，<https://phosphoricons.com>，源码包 `@phosphor-icons/core@2.1.1`。
- 许可：**MIT License**，Copyright (c) 2023 Phosphor Icons。完整许可同时打包在 Android 的 `Resources/raw/phosphor_license.txt`，随公开发行 APK 附带。
- 使用范围：**当前 v2.0.01 保留 43 个通用语义图标** `res/drawable/ic_*.xml`（v2.0 曾发布 47 个；v2.0.01 退役 4 个手绘游戏标记）。它们从 256×256 的圆角双相路径归一化为 Android VectorDrawable（24dp，白色可着色，强调层与原稿同为 20% alpha）。`ic_star_filled` 采用实心 Fill 星形；其余为 Duotone。`ic_character`、`ic_weapon`、`ic_gacha` 只作通用类别/兜底符号，不再指代某款游戏的官方标识。
- 不改动：自适应桌面图标 `mipmap-*`、应用图标 PNG、已打包的官方游戏图标 `g_*.jpg`、社区平台图标 `c_*.jpg`、游戏官方活动立绘 `act_*.png` 及远端立绘仍保留原来源。v2.0.01 新增的抽卡物品官方美术是单独目录的官方资产（见下节），不是 Phosphor 图形。
- 说明：Phosphor 是通用语义图形的上游；项目不把这些矢量称为游戏官方图标。参考的 [Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 是交互提示词目录，并非这些矢量图形的来源；[Android 图标系统 v2.0](android-icon-system-v2.0.md) 记录当时 47 枚的历史交付，其中 4 枚手绘游戏标记已在 [v2.0.01](release-notes-2.0.01.md) 撤下。

| Android 资源 | 语义 | 图形来源 |
| --- | --- | --- |
| `ic_alarm.xml` | 提醒 / 闹钟 | `alarm-duotone` |
| `ic_alert_triangle.xml` | 警告 / 风险 | `warning-duotone` |
| `ic_arrow_right.xml` | 下一步 / 前往 | `arrow-right-duotone` |
| `ic_banner.xml` | 卡池 / 活动 | `flag-banner-duotone` |
| `ic_bolt.xml` | 体力 / 能量 | `lightning-duotone` |
| `ic_calendar_check.xml` | 日历 / 已签 | `calendar-check-duotone` |
| `ic_character.xml` | 角色 | `user-duotone` |
| `ic_check.xml` | 确认 / 完成 | `check-fat-duotone` |
| `ic_check_circle.xml` | 成功 / 已选 | `check-circle-duotone` |
| `ic_checkin.xml` | 签到 | `check-square-duotone` |
| `ic_checkin_all.xml` | 一键全部签到 | `checks-duotone` |
| `ic_chevron_down.xml` | 展开更多 | `caret-down-duotone` |
| `ic_circle_dashed.xml` | 资源占位 / 空 | `circle-dashed-duotone` |
| `ic_close.xml` | 关闭 | `x-duotone` |
| `ic_copy.xml` | 复制 / 导出 | `copy-duotone` |
| `ic_download.xml` | 下载 / 保存 | `download-simple-duotone` |
| `ic_eye.xml` | 显示 / 预览 | `eye-duotone` |
| `ic_folder_open.xml` | 打开 / 导入文件 | `folder-open-duotone` |
| `ic_gacha.xml` | 抽卡 / 祈愿 | `sparkle-duotone` |
| `ic_gamepad.xml` | 战绩 / 游戏 | `game-controller-duotone` |
| `ic_history.xml` | 历史 / 最近 | `clock-counter-clockwise-duotone` |
| `ic_info_circle.xml` | 说明 | `info-duotone` |
| `ic_key.xml` | 账号 / 凭据 | `key-duotone` |
| `ic_lock.xml` | 安全 / 锁定 | `lock-key-duotone` |
| `ic_log_in.xml` | 登录 | `sign-in-duotone` |
| `ic_menu.xml` | 菜单 | `list-duotone` |
| `ic_moon.xml` | 夜间 / 免打扰 | `moon-duotone` |
| `ic_more.xml` | 更多 | `dots-three-duotone` |
| `ic_motion.xml` | 界面动效 | `magic-wand-duotone` |
| `ic_overview.xml` | 概览 | `squares-four-duotone` |
| `ic_phone.xml` | 手机 / 设备 | `device-mobile-duotone` |
| `ic_plus.xml` | 添加 | `plus-duotone` |
| `ic_qr_code.xml` | 扫码 | `qr-code-duotone` |
| `ic_refresh.xml` | 刷新 | `arrow-clockwise-duotone` |
| `ic_settings.xml` | 设置 | `gear-six-duotone` |
| `ic_spinner.xml` | 加载中 | `circle-notch-duotone` |
| `ic_star_filled.xml` | 五星 / 评分（实心） | `star-fill` |
| `ic_stop.xml` | 停止 | `stop-duotone` |
| `ic_trash.xml` | 删除 | `trash-duotone` |
| `ic_vibrate.xml` | 触感反馈 | `vibrate-duotone` |
| `ic_weapon.xml` | 武器 | `sword-duotone` |
| `ic_wifi.xml` | Wi‑Fi / 网络 | `wifi-high-duotone` |
| `ic_x_circle.xml` | 清除 / 错误 | `x-circle-duotone` |

## 抽卡出金物品的官方美术（v2.0.01 新增，不是 Phosphor）

- **范围**：只在「最近出金」和池内最近出金行，为五星/S 级（各游戏最高稀有度）角色与武器显示官方图。图鉴未收录、四星、名称不明或图片解码失败时仍显示原通用类别符号，绝不猜图。游戏切换、导入面板与概览头改用应用原本已打包的官方游戏图标（`g_*.jpg`）；四枚手绘游戏标记文件已删除，不是换色或改名保留。
- **来源与取证日期**。原神、星穹铁道、绝区零（v2.0.01 首次取证 2026-12-26，v3.4 复核）：米哈游官方 Wiki 的公开只读栏目（`act-api-takumi-static.mihoyo.com/common/blackboard/{ys_obc|sr_wiki|zzz_wiki}/v1/home/content/list`，按官方栏目和最高稀有度标签筛选），图片托管在 `act-upload.mihoyo.com` 或 `uploadstatic.mihoyo.com`；标题/图标仍为原官方上传资源，v3.4 只更正一个标题错字并补别名，412 个素材文件未改。
- **鸣潮来源（v3.4 重建）**：旧库街区 BBS 名称/URL 配对存在错图，v3.4 不再用它生成目录。新取自带版本与 SHA-256 的公开游戏资源快照 [juliy819/wuwa-gacha-tool-resources](https://github.com/juliy819/wuwa-gacha-tool-resources) `resources-2026.12.23-939499b1`（该仓库说明其目录/图标来自 nanoka 游戏数据）；归档 SHA-256 `096382ed3524675b95a88e22129a4f0a40e90c1c83ac419b1b31c7c23c707415`，目录 SHA-256 `939499b15aec8a95e02c32fd036f5b62266671337b61322153ae09170b581f2b`。只提取 55 个五星角色 + 56 个五星武器族条目（含 3 个有独立 ID 的投影）的 111 个游戏图标原始字节，按官方 gacha `resourceId` 命名 `wuwa_<resourceId>.webp`。快照归档 19,308,919 bytes；来源包未随 APK 复制。GachaGe 页面仅作只读独立核对基准，其美术、脚本、Logo 均未打包、未参与生成。
- **数量与当前资产**：共 523 件最高稀有度/最高档图鉴条目（原神角色 79、武器 78；星铁角色 76、光锥 75；绝区零代理人 52、音擎 52；鸣潮角色 55、武器族 56，其中鸣潮 3 个投影不是普通武器配置条目）。米哈游站同名多形态按名称去重；图鉴只收录最高稀有度，不含三四星。历史原始下载记录在构建取证目录；完整鸣潮 111 条来源、哈希与逐项回归见 [v3.4 图鉴纠错审计](gacha-art-audit-3.4.md) 与 [来源清单](gacha-art-manifest-3.4.json)。
- **处理与边界**：原神、星铁、绝区零每张官方图等比归一为最长边 160px 的 WebP，保留原图色彩/透明/自带装饰，不裁掉角色脸部、不重绘、不加应用水印。鸣潮 111 个新图保持快照内官方 256×256 RGBA WebP 原字节，未二次压缩。全部放在 APK `assets/gacha-items/*.webp`（523 项，只读本地资产，不联网拉图、不依赖外部 CDN）。鸣潮查询以稳定 resourceId 为主，未知 ID 不猜图；缺 ID 时只用唯一已核验名称兜底。米哈游名字匹配统一大小写、空白、间隔号及已核验的括注/连字符变体，并接受官方 Wiki 列出的别名，不做包含式模糊匹配。
- **权利归属**：这些是发行方/官方 Wiki/游戏数据快照中的美术与标识，权利归各自权利人，不是 MIT/开源素材，也不表示官方认可或合作。本应用仅随离线抽卡分析展示记录中已出现的物品身份，未声称为自制图标；官方若调整美术或条款，应以来源页为准。第三方许可表只覆盖 Phosphor 通用图标与各自明确标注的组件。

| 游戏 | 角色图鉴条目 | 武器 / 光锥 / 音擎条目 | 素材来源 |
| --- | ---: | ---: | --- |
| 原神 | 79 | 78 | 米哈游 Wiki 角色/武器栏目（`ys_obc`，channel 25/5） |
| 崩坏：星穹铁道 | 76 | 75 | 米哈游 Wiki 角色/光锥栏目（`sr_wiki`，channel 18/19） |
| 绝区零 | 52 | 52 | 米哈游 Wiki 代理人/音擎栏目（`zzz_wiki`，channel 43/45） |
| 鸣潮 | 55 | 56 | 公开 v4.0 游戏资源快照 `wuwa-gacha-tool-resources`，按 resourceId |
| **合计** | **262** | **261** | **523 件最高档图鉴条目，共 6,624,250 bytes 离线资产** |

## 参考的 UX/UI Prompt（不是图标素材来源）

[Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 是 480 个交互组件与中文提示词目录，不提供可直接下载的图标包。本版只参考其中适合触屏工具的设计思路，见 [Android 图标系统](android-icon-system-v2.0.md)；图形母版来自上表 MIT 许可的 Phosphor，不把站点上的演示代码或第三方品牌标识搬进安装包。

## 星铁云游戏路线的公开行为参考（不打包其代码或素材）

- [VanillaNahida/HoYoGet-Next](https://github.com/VanillaNahida/HoYoGet-Next)（README 自述 GPL-3.0）当前公开说明：云游戏获取（原神/崩铁）在内置 WebView 打开官方云游戏页，以只读旁听官方抽卡历史请求取得临时链接。本应用只据此确认「Android WebView 可打开哪个官方入口、需要横屏/移动 UA、应观察哪类官方请求」这一公开事实，独立用 C#/.NET Android 写严格主机/路径/字段白名单、原生全屏云窗、状态与错误处理，并直接接现有六池读取器。
- 没有复制、链接、打包 HoYoGet-Next 的 Kotlin/Java/资源/APK/Logo，也没有调用其服务端、公告、统计或更新；不把其代码许可误写成对本应用自有实现的授权。云游戏运行页面由米哈游官方提供，本应用不内嵌或分发云游戏本体。
- 参考的 UIGF 社区讨论、biuuu/star-rail-warp-export 等同样只用于核对官方接口路径、分页/字段和已知限制，不把其代码或素材打进产品。
