# Android 体力刷新周期、满体提醒与活动到期预警设计

> 关联文档：[android-battle-gacha-design.md](android-battle-gacha-design.md)。
> 目标：设置项尽量可调、默认保守；权限先说清再申请、被拒后不骚扰；说明各机型省电差异与降级行为。

## 1. 设置项与默认值

### 刷新分组

| 设置项 | 默认 | 持久化键 | 说明 |
| --- | --- | --- | --- |
| 打开 App 自动刷新 | 开 | `auto_refresh_open` | 启动时自动刷新一次资源与活动 |
| 回前台自动刷新 | 开 | `auto_refresh_resume` | 回到 App 时刷新；距上次成功刷新不足缓存有效期则跳过（默认 5 分钟） |
| 后台刷新 | 开 | `bg_refresh_enabled` | 由 WorkManager 周期任务执行；关掉会取消周期任务与精确闹钟 |
| 后台周期 | 6 小时 | `stamina_refresh_minutes` | 预设 15 分钟 / 30 分钟 / 1 小时 / 3 小时 / 6 小时 / 12 小时；可自定义小时+分钟，范围 15 分钟–24 小时 |
| 缓存有效期 | 5 分钟 | `info_cache_minutes` | 预设 1 / 5 / 10 / 30 / 60 分钟；有效期内不重复刷新 |

### 提醒分组

| 设置项 | 默认 | 持久化键 | 说明 |
| --- | --- | --- | --- |
| 满体提醒 | 开 | `stamina_reminder_enabled` | 满体或临近满体时提醒 |
| 提前提醒 | 30 分钟 | `stamina_advance_minutes` | 5–240 分钟可调；用于精确闹钟「回满前 X 分钟」 |
| 夜间免打扰 | 开 | `quiet_hours_enabled` | 默认 23:00–8:00，时段可改（HH:mm）；夜间静默入栏不弹横幅 |
| 活动到期提醒 | 开 | `activity_reminder_enabled` | 活动临近结束时提醒 |
| 提前天数 | 3 天 / 1 天 / 当天全选 | `activity_lead_mask` | 可多选（bit0 当天，bit1 1 天，bit2 3 天） |
| 体力已满通知渠道 | 开 | `notify_stamina_full` | App 端单独开关；系统渠道关闭时会提示并可直达对应渠道 |
| 活动即将结束通知渠道 | 开 | `notify_activity_ending` | App 端单独开关；系统渠道关闭时会提示并可直达对应渠道 |

### 外观 / 更新

- 外观分组保留：主题（浅色默认 / 深色 / 跟随系统）、氛围动效开关、触感反馈、角色信息排版（三行 / 两行）。
- 更新分组：自动检查更新（默认开）、仅 Wi-Fi 下载（默认开，`update_wifi_only`）；移动网络下点击更新会提示连接 Wi-Fi。
- 固定行为（不做开关）：登录过期码识别与过滤、APK 签名校验、WorkManager 失败指数退避。

## 2. 后台任务与满体提醒

- **WorkManager 周期任务**：唯一任务 `checkinhub_stamina_refresh`，间隔取后台周期设置（最小 15 分钟），网络约束 `CONNECTED`，失败退避 `EXPONENTIAL`、初始 30 分钟（`Result.InvokeRetry`）。每次拉取后用 `GameInfoService` 获取已勾选角色（`RoleInfo.Selected`）的体力；只要有一个角色可用即继续处理，全部瞬时失败才返回 Retry。
- **预计满体时间**：取接口返回的主资源 `Current / Max / RecoverSeconds`：
  - `Current >= Max`：立即视为已满；
  - `Current < Max && RecoverSeconds > 0`：`FullAt = now + RecoverSeconds`；
  - 无恢复时间则不预测，等下次周期检查。
- **精确闹钟**：预测完成后用 `AlarmManager.setExactAndAllowWhileIdle` 在 `FullAt - 提前分钟` 与 `FullAt` 各排一次，存放角色状态于偏好中；无精确闹钟权限时自动跳过精确闹钟，只保留周期任务兜底。
- **轮询兜底**：周期任务每次检查到已满且未提醒过则补发通知；已满状态持久化 `FullNotified`，不会重复提醒；当角色体力低于上限（消耗）时清除标记，重新允许提醒；不会因为跨天而重复提醒仍满体的角色。
- **合并与限额**：
  - 同一批/相近时间多个游戏满体时合并为一条汇总通知（标题如「2 个体力提醒」，正文列出各游戏与角色）；
  - 同一游戏每天最多 2 条通知（按本地日期计数，体力/活动共用同一游戏限额）；
  - 只提醒角色列表中勾选的游戏；
  - 23:00–8:00（可改）静默：关闭声音/震动/默认提醒并降为低优先级，不弹横幅。
- **通知点击**：通知携带 `notify_page`（MiHoYo / Kuro / Skland / Netease），点击打开对应社区/游戏页；`MainActivity` 为 `SingleTop`，冷启动与热启动均可跳转。
- **后台失败退避**：网络异常时 WorkManager 按 30 分钟指数退避；不额外立即重试；鉴权失效等非瞬时错误只等下一个周期，不连续打接口。

## 3. 权限说明流程与降级行为

统一规则：**先说清 → 再申请 → 被拒不骚扰**。每个权限记录状态 `0 未询问 / 1 已同意 / 2 已拒绝`；首次点击开启或授权时用应用内 `AlertDialog` 说明用途与影响，只有点「允许」才触发系统弹窗/系统页；「以后再说」记为已拒绝；已拒绝后不再自动弹窗，设置项旁显示「去开启」，点击直达系统具体页面；若权限在应用外被关闭，下次回到设置页检测到状态变化会更新显示并提示，不静默失败。

| 权限 | 用途文案 | 首次开启流程 | 未授权 / 被拒后的降级行为 |
| --- | --- | --- | --- |
| 通知（Android 13+ `POST_NOTIFICATIONS`） | 「用于体力回满和活动到期时提醒你，不用于其他内容。」 | 应用内说明 → 允许 → 系统运行时权限弹窗 | 不反复弹窗；设置项显示「去开启」（跳应用通知设置）；满体/活动提醒降级为总览顶部应用内提示条 |
| 精确闹钟（Android 12+ `SCHEDULE_EXACT_ALARM`） | 「用于在体力回满前 30 分钟和回满时准时提醒；未开启时改为按周期检查。」 | 应用内说明 → 允许 → 系统「闹钟和提醒」页 | 不再排 `setExactAndAllowWhileIdle`，只靠 WorkManager 周期任务（可能延迟，最多漏掉提前 30 分钟档） |
| 后台运行 / 忽略电池优化 | 「用于让后台周期检查更稳定；未开启时系统省电可能延后刷新。」 | 应用内说明 → 允许 → 系统电池优化请求页 | 周期任务与闹钟仍会运行，但可能被 Doze/厂商省电延迟或延后合并 |
| 系统通知渠道被关闭 | — | 设置页实时检测渠道 `importance == None`，显示「系统已关闭此渠道」+「去开启」 | 该渠道通知降级为应用内提示条；另一渠道不受影响 |
| 后台刷新关闭 | — | 设置开关 | 取消 WorkManager 周期任务与已有精确闹钟；仅保留手动/前台刷新 |

### 「去开启」精确跳转

| 目标 | Intent | 失败回退 |
| --- | --- | --- |
| 通知总开关 | `Settings.ACTION_APP_NOTIFICATION_SETTINGS` + `EXTRA_APP_PACKAGE`（API 26+；低版本跳应用详情） | `ACTION_APPLICATION_DETAILS_SETTINGS` → 路径提示「设置 → 应用 → CheckinHub → 通知」 |
| 单个通知渠道 | `Settings.ACTION_CHANNEL_NOTIFICATION_SETTINGS` + `EXTRA_APP_PACKAGE` + `EXTRA_CHANNEL_ID`（`stamina_full` / `activity_ending`） | 通知总开关 → 应用详情 → 路径提示「设置 → 应用 → CheckinHub → 通知 → 体力已满 / 活动即将结束」 |
| 精确闹钟 | `Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM` + `package:` URI（API 31+） | 应用详情 → 路径提示「设置 → 应用 → CheckinHub → 闹钟和提醒（或 特殊应用权限 → 闹钟和提醒）」 |
| 电池优化 | `android.settings.REQUEST_IGNORE_BATTERY_OPTIMIZATIONS`（已声明 `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` 权限） | `ACTION_APPLICATION_DETAILS_SETTINGS` → 路径提示「设置 → 应用 → CheckinHub → 电池 → 允许后台运行」 |

所有跳转均在 `try/catch` 中处理 `ActivityNotFoundException` 与厂商 `SecurityException`；失败时用应用内弹窗展示文字路径并注明「不同品牌机型的设置入口名称可能略有不同」。

### 常见机型可用性说明

- **原生 Android / Pixel（Android 12–15）**：四个跳转均可用；Doze 下 WorkManager 周期任务可能延后数十分钟到数小时；`SCHEDULE_EXACT_ALARM` 在 Android 14 起默认关闭，需要用户手动开启。
- **小米 HyperOS / MIUI**：电池优化页入口可能被「省电策略/自启动」替代；精确闹钟可能受「闹钟和提醒」权限控制；后台任务还受「自启动」与「省电策略：无限制」影响，建议在应用详情内把省电策略设为无限制。
- **华为 HarmonyOS / EMUI**：可能存在「应用启动管理 → 手动管理（允许自启动/关联启动/后台活动）」；标准电池优化 Intent 可能被拦截，回退到应用详情页，需在「应用启动管理」中允许后台活动。
- **OPPO ColorOS / 一加**：电池优化页可能显示「允许后台运行/耗电管理」，另需关闭「智能省电」对后台的限制；精确闹钟入口可能在「特殊应用权限」。
- **vivo OriginOS / Funtouch**：「后台高耗电」与「自启动」开关影响周期任务；部分机型会忽略 `REQUEST_IGNORE_BATTERY_OPTIMIZATIONS` 直接跳应用详情。
- **三星 One UI**：电池优化页可用，但「深度休眠/休眠应用」可能把应用放入休眠列表；需在「电池 → 后台限制」中移出休眠。
- **通用偏差**：即使权限全开，系统 Doze、省电模式、应用待机分组（App Standby Buckets）都会让 WorkManager 实际执行时间偏离设定周期（通常延后，不会提前）；精确闹钟在无权限时也会回退到周期任务，因此提醒时间允许存在数分钟到数小时的机型差异。

## 4. 进度笔记

- [x] 步骤 1：同步最新工作区；确认设置页结构、`RoleInfo.Selected`、偏好键、Manifest/权限方式。
- [x] 步骤 2：新增 `ReminderPrefs`、`ReminderPermissions`（权限检测与精确跳转+降级）。
- [x] 步骤 3：新增 `StaminaReminderNotifier`、`StaminaReminderScheduler`、`StaminaReminderWorker`、`StaminaAlarmReceiver`、`StaminaBootReceiver`；接入 WorkManager 2.10.5。
- [x] 步骤 4：新增 `MainActivity.Stamina.cs`：刷新/提醒设置分组、权限说明弹层与状态、应用内提示条、通知点击跳转；接入自动刷新与仅 Wi-Fi 更新。
- [x] 步骤 5：Android Debug 构建通过；核查合并 Manifest 含通知/精确闹钟/开机权限、WorkManager InitializationProvider、Receiver 与 Worker JCW。
- [x] 步骤 6（2026-12-23）：版本 1.0.5（versionCode 7），Android Debug 构建通过；已用最新构建覆盖 `dist/android/CheckinHub-1.0.5.apk` 并校验 SHA-256 一致；合并 Manifest 已确认包含 POST_NOTIFICATIONS / SCHEDULE_EXACT_ALARM / RECEIVE_BOOT_COMPLETED / REQUEST_IGNORE_BATTERY_OPTIMIZATIONS、WorkManager InitializationProvider、StaminaReminderWorker JCW 与两个 Receiver。下一条：无。
