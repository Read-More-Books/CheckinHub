# Android 端战绩/深渊、抽卡分析与活动到期预警方案

> 关联调研：[android-battle-gacha-research.md](android-battle-gacha-research.md)。
> 实现范围：仅改 Core 适配器/数据层与信息面板新代码，不修改 Shell、主题、弹层相关文件。

## 1. 界面落位

- 放在 **总览页** 既有「实时资源 / 日常与活动」之后，新增两个玻璃面板（由新 partial 文件 `MainActivity.GameRecords.cs` 提供）：
  1. **深渊与战绩**：按账号/角色展示各游戏终局玩法（原神深境螺旋、星铁混沌回忆/虚构叙事/末日幻影、绝区零式舆防卫战/危局强袭战、鸣潮逆境深塔/冥歌海墟）；每个模式一行：模式名 + 本期名称/期数 + 星级或积分 + 最高层/评级 + 剩余时间；右上角「刷新战绩」。
  2. **抽卡分析**：顶部游戏切换胶囊（原神 / 星穹铁道 / 绝区零 / 鸣潮）+ 分享链接输入框 + 「拉取并分析」；下方显示各卡池统计卡与出金记录。已有本地记录时不需输入，直接显示上次统计与落盘时间；输入框仅用于更新。
- 不新增导航项、不改 `MainActivity.Shell.cs` / 弹层文件；新代码只新增 partial + 在 `BuildOverviewPage` 末尾追加一行调用。

## 2. 战绩/深渊

- Core：
  - `BattleRecordSnapshot`（账号、社区、游戏、角色、UID、服务器、State/Error、`EndgameMode[]`）。
  - `IBattleRecordProvider` + `BattleRecordService`（账号间并行、单账号 35s 超时、错误分类复用 `InfoState`）。
  - `MiHoYoAdapter` 实现：原神 `spiralAbyss`、星铁 `challenge`/`challenge_story`/`challenge_boss`、绝区零 `hadal_info_v2`（`role_id/server`）与 `hadal_mem_detail_v2`（`uid/region`）；与便笺共用 Cookie + DS，参数必须按 key 排序。
  - `KuroAdapter` 实现：复用鸣潮便笺 `towerData` / `slashTowerData` 解析为战绩模式；不新增接口。
  - 森空岛不新增独立战绩接口：活动关卡进度/保全派驻/战争回响/凶行揭明已在「日常与活动」展示（文档说明）。
- 错误文案：
  - 米游社 1034：「深境螺旋/战绩被米游社验证系统阻挡（retcode 1034），请在米游社 App 完成「实时便笺」验证后重试」；10035 等同理。
  - 绝区零式舆 `brief=null / zone_id=0`：显示「本期暂无记录」，不报错。
  - 库街区 220：「库街区登录已过期，请在库街区社区页重新登录」。
  - 无数据时各模式显示「本期暂无记录」。
- 期数规则：以接口 `schedule_id/zone_id` 与 `begin_time/end_time` 为准；显示「期数/主题 + 结束剩余」。

## 3. 抽卡记录

- Core：
  - `GachaRecord { Id, PoolType, ItemName, ItemType, RankType, Time, ResourceId?, QualityLevel? }`。
  - `GachaShareLink.TryParse(gameKey, input)`：支持米游社三游戏 `authkey` 链接与鸣潮 `record_id/player_id/svr_id` 链接；校验游戏类型；不落盘 authkey。
  - `GachaClient.FetchAsync(gameKey, link, ct, progress)`：
    - 米游社：原神 `public-operation-hk4e.mihoyo.com/gacha_info/api/getGachaLog`；星铁 `public-operation-hkrpg.mihoyo.com/common/hkrpg_gacha_record/api/getGachaLog`；绝区零 `public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog`；保留链接 query 并追加 `gacha_type/page/size=20/end_id`；每页 300ms、每 10 页 1s；`-110` 等待重试 2 次；`-101/-100` 映射过期。
    - 鸣潮：`POST gmserver-api.aki-game2.com/gacha/record/query`（`.net` 对应国际服），JSON `{playerId, cardPoolType, serverId, languageCode:'zh-Hans', recordId}`，按卡池 1-13 拉取，pool 1 失败即过期。
  - `GachaRecordStore`：`FilesDir/gacha/{gameKey}-{uid}.json`，原子替换写文件；按 `id`（鸣潮按时间+复合键计数）去重合并。
  - `GachaAnalyzer.Analyze(gameKey, records)`：按卡池统计总抽数、出金数、四星数、当前垫抽、硬保底、出金率、平均抽数、出金明细（含消耗抽数）；硬保底表来自调研（原神 90/80/90/90/90、星铁 90/80/90/50、绝区零 90/80/90/80/90/80、鸣潮 80/80/80/80/50/…）。
- 输入引导与错误文案：
  - 空态：输入框 placeholder「粘贴抽卡记录分享链接（含 authkey）」+ 提示「米游社 App：抽卡记录 → 右上角分享复制链接；链接约 24 小时过期，已拉取的记录保存在本机」；鸣潮：「游戏内 唤取 → 唤取记录 → 分享链接（含 record_id/player_id）」。
  - 缺 authkey/格式不对：`未识别到 authkey / record_id，请粘贴完整分享链接`。
  - 过期：`抽卡链接已过期，请在游戏内重新生成并复制分享链接（已保存的历史记录不受影响）`。
  - 限流：`请求过于频繁，已保存已拉取记录，请稍后再试`。
  - 网络失败：`拉取失败：网络异常，已保留本地历史记录`（重试 2 次后）。
- 统计卡展示：每池标题 + 总抽/出金/出金率/平均抽数 + 「已垫 N 抽 / 保底 H」进度条；出金记录展示最近若干条（名称、抽数、时间），其余折叠说明。

## 4. 活动到期预警

- Core `ActivityExpiry`：基于 `ProgressStat.EndTimestamp` 与当前时间计算 `Urgency`：
  - `Expired`（已结束）、`Today`（按本地日期当天结束）、`WithinOneDay`（≤24h）、`Soon`（≤3d）、`Normal`、`Unknown`（无结束时间）。
  - 提供排序键、文案（「今天结束」「剩余 12 小时」「剩余 2 天」）与「即将结束」判定。
- 总览「日常与活动」面板：
  - 头部显示提醒条：存在即将结束活动时显示「活动到期提醒：N 项即将结束（今天 X · 1 天内 Y · 3 天内 Z）」，使用 warning 色。
  - 头部增加筛选胶囊：`全部` / `即将结束 N`；开启后仅保留 `Today/WithinOneDay/Soon` 项。
  - 活动与卡池按紧迫度升序（今天 → ≤1 天 → ≤3 天 → 普通 → 无结束时间）；「无结束时间」单独标注灰字「未提供结束时间」，不推算。
  - 已结束项显示「已结束」并排在最后（筛选「即将结束」时隐藏）。
- 提醒方式：仅应用内提示（总览提醒条 + 行内紧急标签）。文档明确系统通知的代价：Android 13+ `POST_NOTIFICATIONS` 运行时权限；后台定时需 WorkManager（约 15 分钟最小周期、省电模式延迟）/AlarmManager（精确闹钟权限）；需要开机恢复与电池优化考虑。第二阶段可选，不默认开启。

## 5. 分步与进度笔记

> 每完成一步在此追加一条，断线后按未完成项继续。

- [x] 步骤 1（2026-12-23）：调研并写入 `docs/android-battle-gacha-research.md`；确认米游社三游戏深渊/终局接口与实测结果（HSR 三模式可用、原神 1034 风控、ZZZ hadal 需 role_id/server 且本期无数据）；确认库街区/森空岛战绩边界；确认抽卡接口、authkey 限制、卡池保底、鸣潮链接与统计口径；写入活动到期预警设计。下一步：实现 Core 战绩数据层。
- [x] 步骤 2（2026-12-23）：Core 战绩模型/服务/适配器完成并实测：`BattleRecordService` + `MiHoYoAdapter.QueryBattleRecordsAsync`（HSR 三模式真实数据、原神 1034 风控提示、绝区零式舆/危局本期无记录正常返回）+ `KuroAdapter`（复用鸣潮便笺塔进度；Token 过期提示）。下一步：Core 抽卡模型/客户端/存储/分析。
- [x] 步骤 3（2026-12-23）：Core 抽卡层完成：`GachaShareLink`（米游社 authkey / 鸣潮 record_id 解析与游戏校验）、`GachaClient`（三游戏分页 + 300ms 间隔 + 每 10 页 1s + -110 重试 + 唤醒 -101/-100 过期识别；鸣潮 1-13 池 JSON POST）、`GachaRecordStore`（原子写，按 uid 分文件，不保存 authkey）、`GachaAnalyzer`（垫抽/保底/出金率/平均抽数/出金记录，绝区零 topRank=4）、`GachaService`（按 id / 鸣潮计数键去重合并）；用合成记录验证统计输出正确。下一步：Core 活动到期工具 + 活动区排序/筛选基础。
- [x] 步骤 4（2026-12-23）：`ActivityExpiry` 完成（Today / WithinOneDay / Soon / Normal / Unknown / Expired，按服务端 EndTimestamp 计算，无结束时间不猜测）；终末地「战争回响」改归 Events 以便排序。下一步：Android 总览界面接入（活动筛选/提醒 + 战绩/抽卡面板），不碰 Shell/主题/弹层。
- [x] 步骤 5（2026-12-23）：`MainActivity.Info.cs` 活动区加入「即将结束」筛选、紧迫度排序、应用内提醒条与「未提供结束时间」标记；新增 `MainActivity.GameRecords.cs`（深渊与战绩面板、抽卡分析面板、输入引导/错误文案）并在 `BuildOverviewPage` 最小挂载；Android Debug 构建通过（0 error）。下一步：核对版本并更新 dist APK、最终验证。
- [x] 步骤 6（2026-12-23）：Core/Android Debug 构建通过（0 error）；已用最新构建覆盖 `dist/android/CheckinHub-1.0.4.apk` 并校验 SHA-256 一致；实测战绩服务输出（星铁三模式/原神 1034 指引/绝区零无记录/库街区 Token 过期提示）与抽卡解析/统计逻辑正确。下一条：无（本轮完成）。
