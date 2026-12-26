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
- **来源与取证日期：2026-12-26**。原神、星穹铁道、绝区零来自米哈游官方 Wiki 的公开只读栏目（`act-api-takumi-static.mihoyo.com/common/blackboard/{ys_obc|sr_wiki|zzz_wiki}/v1/home/content/list`，按官方栏目和最高稀有度标签筛选），图片托管在 `act-upload.mihoyo.com` 或 `uploadstatic.mihoyo.com`。鸣潮来自库街区官方 Wiki 公开只读目录（`api.kurobbs.com/wiki/core/catalogue/item/getPage`，catalogueId 1105/1106，按官方「五星/5星」标签筛选），图托管在 `prod-alicdn-community.kurobbs.com`。
- **数量与精简**：官方栏目的最高稀有度条目共 519 条唯一物品（原神角色 79、武器 78；星铁角色 76、光锥 75；绝区零代理人 52、音擎 52；鸣潮共鸣者 55、武器 52）。米哈游站同名多形态按名称去重；图鉴只收录最高稀有度，不含三四星。原始下载、逐项来源 URL 与编码信息保存在构建取证目录，不随 APK 发布。
- **处理与边界**：每张官方图等比归一为最长边 160px 的 WebP，保留原图色彩/透明/自带装饰，不裁掉角色脸部、不重绘、不加应用水印；放在 APK `assets/gacha-items/*.webp`（519 项，解码后只读本地资产，不联网拉图、不依赖外部 CDN）。名字匹配统一大小写、空白及间隔号写法，并接受官方 Wiki 自己列出的别名，不做包含式模糊匹配。
- **权利归属**：这些是发行方/官方 Wiki 的美术与标识，权利归各自权利人，不是 MIT/开源素材，也不表示官方认可或合作。本应用仅随离线抽卡分析展示记录中已出现的物品身份，未声称为自制图标；官方若调整美术或条款，应以来源页为准。第三方许可表只覆盖 Phosphor 通用图标。

| 游戏 | 角色（官方图） | 武器 / 光锥 / 音擎（官方图） | 官方入口 |
| --- | ---: | ---: | --- |
| 原神 | 79 | 78 | 米哈游 Wiki 角色/武器栏目（`ys_obc`，channel 25/5） |
| 崩坏：星穹铁道 | 76 | 75 | 米哈游 Wiki 角色/光锥栏目（`sr_wiki`，channel 18/19） |
| 绝区零 | 52 | 52 | 米哈游 Wiki 代理人/音擎栏目（`zzz_wiki`，channel 43/45） |
| 鸣潮 | 55 | 52 | 库街区官方 Wiki 共鸣者/武器（catalogue 1105/1106） |
| **合计** | **262** | **257** | **519 件最高稀有度物品，共 4,276,254 bytes 解码前资产** |

## 参考的 UX/UI Prompt（不是图标素材来源）

[Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 是 480 个交互组件与中文提示词目录，不提供可直接下载的图标包。本版只参考其中适合触屏工具的设计思路，见 [Android 图标系统](android-icon-system-v2.0.md)；图形母版来自上表 MIT 许可的 Phosphor，不把站点上的演示代码或第三方品牌标识搬进安装包。
