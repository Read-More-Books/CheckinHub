# Third-party notices / 第三方图标许可

## Phosphor Icons · Duotone（并采用其 Fill 星形）

- 项目：Phosphor Icons，<https://phosphoricons.com>，源码包 `@phosphor-icons/core@2.1.1`。
- 许可：**MIT License**，Copyright (c) 2023 Phosphor Icons。完整许可同时打包在 Android 的 `Resources/raw/phosphor_license.txt`，随公开发行 APK 附带。
- 使用范围：Android 客户端的 **47 个自绘语义图标** `res/drawable/ic_*.xml`。从 256×256 的圆角双相路径归一化为 Android VectorDrawable（24dp，白色可着色，强调层与原稿同为 20% alpha）。`ic_star_filled` 采用实心 Fill 星形，以保证五星/评分的实心语义；其余为 Duotone。新文件保留上游完整轮廓，没有把旧路径与新路径拼接混用。
- 不改动：自适应桌面图标 `mipmap-*`、应用图标 PNG、官方游戏图标 `g_*.jpg`、社区平台图标 `c_*.jpg`、游戏官方活动立绘 `act_*.png` 及远端立绘。以上属于已经确定的品牌资产。
- 说明：原自绘 Android `ic_*` 图标被整体替换，项目不再分发旧路径。参考的 [Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 是交互提示词目录，并非这些矢量图形的来源；选取的设计思路见 [Android 图标系统 v2.0](android-icon-system-v2.0.md)。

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
| `ic_gacha_genshin.xml` | 原神 · 四芒晶 | `star-four-duotone` |
| `ic_gacha_hsr.xml` | 星铁 · 车票 | `ticket-duotone` |
| `ic_gacha_wuwa.xml` | 鸣潮 · 潮汐 | `waves-duotone` |
| `ic_gacha_zzz.xml` | 绝区零 · 荧屏 | `television-simple-duotone` |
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

## 参考的 UX/UI Prompt（不是图标素材来源）

[Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 是 480 个交互组件与中文提示词目录，不提供可直接下载的图标包。本版只参考其中适合触屏工具的设计思路，见 [Android 图标系统](android-icon-system-v2.0.md)；图形母版来自上表 MIT 许可的 Phosphor，不把站点上的演示代码或第三方品牌标识搬进安装包。
