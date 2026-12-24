# 日常 / 活动进度语义核对矩阵（1.0.15，versionCode 17）

> 范围：`src/CheckinHub.Core/Adapters` 中所有会生成 `ProgressStat` 的日常、周常、固定玩法、活动/事件/礼包分支。目标是把「进度达标」「可挑战/可通关」「奖励可领取」「奖励已领取」「活动已结束」分开。

## 证据等级（不要误读为真机实测）

- **A｜外部字段证据**：星铁历战余响方向已由 [genshin.py Notes](https://seria.is-a.dev/genshin.py/pdoc/genshin/models/starrail/chronicle/notes.html)、[Starward issue #1874](https://github.com/Scighost/Starward/issues/1874) 与 [miHoYo-API StarRail notes.rs](https://docs.rs/miHoYo-API/0.1.9/src/miHoYo_API/model/starrail/notes.rs.html) 交叉核对为 remaining；其余星铁便笺字段见 notes.rs；派遣语义旁证 [StarRailUID PR #61](https://github.com/baiqwerdvd/StarRailUID/pull/61)、[android_genshin_resin_widget issue #80](https://github.com/danggai/android_genshin_resin_widget/issues/80)、[hoyoapi IHSRNote](https://vermaysha.github.io/hoyoapi/docs/api/interfaces/IHSRNote)。这些是第三方文档/实现，不是米哈游官方契约；本轮未联网复测真实账号。
- **B｜本地语义审阅**：字段名、官方接口 JSON 嵌套形状、分支里的官方状态字符串 + 适配器原有文案对照；已把所有无条件由数值推导成功/领取的路径改为显式模型。未取得逐字段外部文档的标为「未外部核实」，不拿猜测当证据。
- **不确定字段保守显示**：没有显式奖励标志就只报进度或「已达标」；没有显式完成状态就报中性计数/原文摘要；不声称领完、无需再玩或活动已完成。

## 统一展示模型

`ProgressStat.Kind` + `Reward`，由 `ProgressStatusPresenter.Describe` 唯一决定右侧文案、提示后缀、文字/进度条色调；Android 只渲染结果。`IsFinished` 只把显式 Finished/Cleared 或 Reward=Claimed 当结束/已完成；旧 `Completed` 字段保留作解析兼容，不再直接驱动 UI。

| Kind / 标志 | 业务含义 | 展示 |
| --- | --- | --- |
| Accumulation + Reward=Claimable/Claimed | 数值只是累计目标；奖励状态另有官方依据 | 数值比；「已有可领取奖励」Accent 或「奖励已领取」Muted |
| Accumulation（无奖励标志） | 积分/进度达标 ≠ 奖励已领取/玩法结束 | 达标只写「已达标」Success；未达标仅数值 |
| Reward + Reward=Claimable/Claimed/Unknown | 官方任务/礼包状态明确待领/已领，或未知 | 「可领取/奖励待领取」Accent；「已领取/奖励已领取」Success；未知仅进度 |
| RewardChancesRemaining | 周本奖励的剩余可获取次数（Current=remaining，Max=总次数）；是剩余机会，不是已领取记录，也不等同于树脂减半额度 | 右侧「剩余 N/Max」中性色；>0「本周还可获取奖励 N 次」；0「本周已无可领取奖励」；永不标 Claimed/Completed/已领取/已领完 |
| QuotaRemaining | 剩余可用优惠/次数，不是任务完成度 | `remain/limit` +剩余次数；零只写「本周减半次数已用完」，中性色且不算已结束 |
| Counter | 计数/货币/进度展示，方向或奖励规则未确认 | 只展示 `当前/上限`，从不追加「已完成/已领取/已达标」 |
| Finished / Cleared | 官方显式已完成 / 已通关（如签到、关卡全通） | 「已完成」/「已通关」Success；不等于奖励已领 |
| Status | 纯状态摘要，不估计完成度 | 只显示 Adapter 提供的说明，不改变进度条成功语义 |
| Unknown | 旧数据/未分类 | 兼容旧规则，不新增推断 |

## 米游社 · 原神（MiHoYoAdapter.ParseGenshinNote / Events）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `finished_task_num` / `total_task_num` | 已完成每日委托个数/总数 | 达标即 Completed，UI 可显示「已完成」绿条，没表达奖励待领 | `Kind=Reward`；`is_extra_task_reward_received=false` 且达标 → Claimable「可领取/奖励待领取」；true → Claimed。B（仅本地语义审阅与离线 fixture，未取得已读外部字段文档） |
| `is_extra_task_reward_received` | 每日委托额外奖励领取标志，不是任务完成标志 | 与完成数混在一起时无法区分未达标/待领/已领 | 单独映射 Reward.Claimed；未达标且标志 false → Unknown 只报进度。A 类语义，离线 fixture 覆盖三态。 |
| `remain_resin_discount_num` / `resin_discount_num_limit` | 本周仍可享受周本树脂减半的次数/上限 | `Completed=remain<=0`，次数用完被当任务完成 | `QuotaRemaining`，Completed=false；「本周还可享受减半 N 次」，用完只写次数用完。B |
| `expeditions[]`（`status`、`remained_time`） | 每条探索派遣的官方状态/剩余时间；Finished 或倒计时结束代表可收奖励 | 原实现已统计完成数，但 `Completed=all` 被通用 UI 当「已完成」，未突出可领取 | `Kind=Accumulation`；有任一已完成 → Reward=Claimable「已有可领取奖励」；全部完成也只说可领取，不推断已领；未完成报最短倒计时。B |
| 活动 `act_list[]`（`end_time`、双倍字段 `left`/`total`、探索进度） | 未结束活动；双倍剩余次数是权益额度，探索类字段是进度 | 所有事件无差别用旧通用数值，达上限可能被当完成 | 先过滤已过期；双倍有上限 → `Counter` 保留「双倍剩余」；其他活动 `Status` 保留官方说明/进度原文，不推奖励。B |
| 固定活动 `fixed_act_list[]`（`finished`） | 官方显式本期完成标志 | 未区分官方完成和奖励领取 | `Kind=Finished`，Completed=finished；「本期已完成/进行中」仅表示官方状态。B |

## 米游社 · 崩坏：星穹铁道（MiHoYoAdapter.ParseStarRailNote / Events）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `current_train_score` / `max_train_score` | 每日实训当前积分/目标 | 达标写 Completed，UI 显示已完成绿条，暗示不用再玩 | `Accumulation`；只写「已达标」，不推断奖励已领。A 字段注释 + [notes.rs](https://docs.rs/miHoYo-API/0.1.9/src/miHoYo_API/model/starrail/notes.rs.html) |
| `current_rogue_score` / `max_rogue_score`、`rogue_tourn_weekly_cur` / `rogue_tourn_weekly_max` | 模拟宇宙 / 差分宇宙周积分与奖励目标值 | 同上，把积分达标当任务/奖励结束 | 两者均 `Accumulation`、Completed=false，只显示进度和「已达标」；是否领奖以游戏内为准。A（docs.rs 注释：Point Rewards on Simulated Universe） |
| `weekly_cocoon_cnt` / `weekly_cocoon_limit` | **本周剩余可获取的历战余响奖励次数 / 每周总次数**（remaining，不是已领取次数，也不是“已打完次数”）。米游社便笺显示剩余 3/3 表示三次都还可获取 | 原 Label「历战余响剩余」含义含糊；上一轮更错误地按 used 解读为已领取次数并把机会耗尽标绿/已领完，方向反转且文案让用户以为本周已领取 | **最终修正**：Label「历战余响」，Current=clamp(cnt,0,limit)=remaining，Max=limit，Completed=false、Claimed=false、Reward=NotApplicable；独立 `Kind=RewardChancesRemaining`（不复用树脂减半 QuotaRemaining，也不保留 QuotaUsed）。右侧「剩余 N/limit」；Detail/Presenter >0「本周还可获取奖励 N 次」；=0「本周已无可领取奖励」；全程 Neutral/Accent，不出现已领取/已领完/已完成/已达标，永不 IsFinished。**外部证据**：[genshin.py Notes](https://seria.is-a.dev/genshin.py/pdoc/genshin/models/starrail/chronicle/notes.html) 明确 `remaining_weekly_discounts = Aliased("weekly_cocoon_cnt")`，注释 Remaining echo of war rewards；[Starward #1874](https://github.com/Scighost/Starward/issues/1874) 实测讨论米游社便笺剩余 3/3 易被误认已经打了三次；[docs.rs miHoYo-API notes.rs](https://docs.rs/miHoYo-API/0.1.9/src/miHoYo_API/model/starrail/notes.rs.html) 注释可获奖励计数。仓库更早的便笺记录也写剩余 0/3。未做真实账号复测；离线覆盖 cnt=-1/0/2/3/5、上限3。 |
| `accepted_epedition_num` / `total_expedition_num` | 社区资料对其方向说法冲突（一个称可接取上限，一个称当前计数）；不能从两数相等推出奖励已领完 | `Completed=accepted>=total`，接口缺失个人数据或计数饱和都会误报全部完成 | **保守**：有 `expeditions[]` 时只统计显式 `status=Finished` 的条目作可领取证据（Ongoing 不算），再无完成也仅报进度；只有接口计数时 `Kind=Status`、Completed=false、不显示比例/奖励状态，说明「完成与领取状态未确认」。证据 [docs.rs notes.rs](https://docs.rs/miHoYo-API/0.1.9/src/miHoYo_API/model/starrail/notes.rs.html)、[StarRailUID PR #61](https://github.com/baiqwerdvd/StarRailUID/pull/61)、[hoyoapi IHSRNote](https://vermaysha.github.io/hoyoapi/docs/api/interfaces/IHSRNote)。不确定项。 |
| 活动/签到 `SignStatusSignedToday`、`UnSignedToday`、`Unclaimed`、`Finish`、`DoubleRewardActStatusProgress/Unopened` 等 | 适配器识别到的官方枚举字符串：今日已签/未签/有待领奖励/完成，双倍活动进行/未开放 | 旧代码主要靠进度数值与时间，Unclaimed/完成及签到强调不统一 | `Unclaimed → Reward/Claimable`；显式 SignedToday、Finish → Finished；UnSignedToday 与其他签到状态 → Status；双倍进行仅 Status；未知枚举不擅自标已完成。B（状态字符串来自现有解析分支，本轮未取得枚举官方文档，不排除接口新增枚举）。 |
| `all_finished`、`end_time` | 活动是否官方标记全完成 / 是否过期 | 可能把已结束活动继续列为待办 | `end_time<=now` 或 `all_finished=true` 保持不纳入未结束列表；不把过滤当领奖。B |
| `challenge_list[]` 的 `challengeStatusFinish`/Unopened/`challengeStart`、`current/max_progress` | 挑战明确完成、未开放；其余进度不宜推断奖励 | 通用 Completed 可能把达标写成完成 | 显式 Finish → Finished；Unopened/未来开始 → Status 且 NotYetOpen；其他 → Counter 保留数值。B（枚举语义未外部核实）。 |
| 卡池列表 | 卡池开放状态，不是任务或奖励 | 若当进度会产生无意义完成 | `Kind=Status`。B |

## 米游社 · 绝区零（MiHoYoAdapter.ParseZzzNote / Events）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `energy.vitality.current/max`、`weekly_task.cur_point/max_point` | 每日活跃度、周常任务活跃点进度 | 达标即 Completed 绿条「已完成」 | `Accumulation`，Completed=false；只「已达标」。B |
| `card_sign`（bool 或 `CardSignDone`） | 刮刮乐今日是否已完成（显式状态，不代表奖励领取） | 无专项状态，和普通奖励目标混在一起 | `Finished`，Completed=done，文案「今日已完成/今日未完成」，不写已领取。B（布尔/CardSignDone 是适配器现有响应形状）。 |
| `vhs_sale.sale_state` / `video_store_state`（Done/Doing/No） | 录像店经营官方状态；Done 的收益可领取 | 旧实现为 Status/非完成，未突出可领取 | Done → `Reward/Claimable`「可领取/奖励待领取」Completed=false；Doing → Status「营业中」；其余「未开店」中性。B |
| `hollow_zero.bounty_commission.num/total` | 零号空洞悬赏进度 | 达标即 Completed | `Accumulation`；只「已达标」，奖励状态未知。B |
| `hollow_zero.survey_points.num/total/is_max_level` | 调查点数累计奖励进度；is_max_level 只是等级到顶 | 无脑 Completed=is_max_level | `Accumulation`；已达上限写「已达最高等级」，只作奖励目标达成「已达标」，不声称奖励已领。B |
| `member_card.is_open` | 丽都城募是否开通，不是完成了任务 | Completed=open 造成「已完成」误读 | `Kind=Status`，仅「已开通/未开通」，Completed=false。B |
| `activity_calendar` 活动菲林 `monochrome_got_cnt` / `monochrome_cnt` | 已获得的菲林数/可得总数，只是货币进度 | 若按 max 达标会误报已完成/已领 | `Counter`、Completed=false，保留「已获得/可获得」原文数值；不推奖励。B |

## 米游社 · 崩坏3（MiHoYoAdapter.ParseHonkai3Note）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `current_train_score/max_train_score` | 每日训练积分/目标 | max 即 Completed 绿条 | `Accumulation`，只「已达标」。B |
| `greedy_endless.cur_reward/max_reward/is_open` | 往世乐土周期奖励进度；open 为是否开放 | 未开放也可能由数值达标变完成；达标称「本周已完成」暗含无需处理 | 开放时 `Accumulation`，Completed=false；满额「奖励进度已达标（领取状态以游戏内为准）」；未开放 `Status` 只显示「未开放」，不写已达标。B |
| `ultra_endless.group_level/challenge_score` | 超弦空间组别、挑战得分/段位，不是奖励领取状态 | 普通进度可能被误读 | `Status`、Completed=false，明确只报组别与分数。B |
| `battlefield.cur_reward/max_reward/cur_sss_reward/max_sss_reward` | 记忆战场奖励进度及 SSS 奖励进度 | max 即 Completed，无奖励标志却可能被当已领 | `Accumulation`，Completed=false，保留 SSS 次数进度；不推断已领。B |
| `god_war.cur_reward/max_reward` | 万象虚境奖励进度 | 同上 | `Accumulation`，Completed=false，达标仅「已达标」。B |

## 库街区 · 鸣潮（KuroAdapter）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `livenessData`、`towerData` | 日活跃度、逆境深塔进度（cur/total） | `cur>=total` → Completed 绿条；总分并不能替代通关/领奖状态 | `Accumulation`，Completed=false，只报进度/已达标；无奖励推断。B |
| `weeklyData`（周本）、`weeklyRougeData`（冥歌海墟）、`weeklyFrameData`（周常挑战）、`slashTowerData`（冥歌海墟周期） | 周常/周期玩法的活动进度；没有经验证的奖励领取字段，次数/货币方向不统一 | 一律 Completed；可能把消耗型周本或计数上限说成完成 | 全部 `Counter`、Completed=false，只显示当前/上限；不调用「已领完/已完成」。B，未取得公开字段文档，保守显示。 |
| `battlePass` 的 `level`、经验 `cur/total` | 通行证当前等级与经验进度 | 经验达上限显示 Completed；等级被混为完成 | 等级 `Status`「等级 N」；经验 `Accumulation`、Completed=false，只进度/已达标。B |
| 官方主页 banners/events `events-side.tabs[].imgs[].img`、`hot-content-side[].contentUrl` | 公告/活动/卡池宣传封面及官方时间，不是可领任务 | 若套数值默认完成会误报 | 两分支 `Status`，只展示已有状态/时间；过期过滤沿用，不推断奖励。B（封面来源见图标核对文档）。 |

## 森空岛 · 森空岛通用 / 明日方舟 / 终末地（SklandAdapter）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `AddSklandProgress`：daily / weekly / campaign 的 current,total | 森空岛接入游戏的日常/周常/活动进度，具体条目由绑定游戏与卡片类型决定 | `current>=total` 直接 Completed；活动上限不代表奖励已领 | `Accumulation`、Completed=false，只进度/已达标，不声称奖励可领/已领。B |
| 方舟公开招募 `slots[]`：`state`、`finishTs` | 原实现把 `state!=2` 都计 completed，`state==2 && finish>now` 计进行中；state 的完整枚举不可靠（空闲/未知都可能非2） | 空闲或未识别状态被算完成，容易报已完成 | 不再输出完成数/完成绿条：`Status`、Completed=false、Current/Max=0；显示 state=2 槽位数与其他状态数，明确「是否完成/可领取未确认」。B，**不确定字段**，待官方枚举。 |
| 森空岛卡片 `tower.reward` 的 higher/lower `current,total`（高级/基础奖励两轨） | 两轨奖励各自进度；原实现只在任一未完成时添加并只看 higher 完成 | 高轨完成忽略低轨，双轨信息丢失；完成含奖励推断 | 两轨均有效即添加；`Counter`、Completed=false；Detail 同时给高级 hc/ht 与基础 lc/lt。B |
| 明日方舟活动 zones `clearedStage` 合计/totalStage | 已通关关卡数/总关卡，用于活动关卡进度 | 原 Completed=全通，但通用 UI 与奖励混淆 | `Cleared`，Completed=已全通；显示「已通关/进行中」，只陈述关卡清零不代称领奖。B |
| 终末地 daily `dailyActivation/max`、weekly `score/total` | 每日/每周活跃积分进度 | 达标即 Completed | `Accumulation`、Completed=false，只「已达标」。B |
| 终末地 `bp` 的 `curLevel/maxLevel` | 通行证等级/等级上限 | 满级 Completed 可能被说完成全部 | `Accumulation`，Completed=false；只等级进度/已达标，不推断付费奖励领取。B |
| 终末地 `seekSuspicion` 的 `count/total` | 蚀像寻遗计数进度 | Completed 与「已完成」重复且像领奖 | `Accumulation`、Completed=false；Detail 未满「进行中」，达标不追加完成/领取。B |
| 终末地 `warEchoes`（`seasons[]` 的赛季/周、`stars` 或 `groups` 的星级上限、rating） | 战争回响星级/评级进度，奖励规则依赛季与难度 | `stars>=max` 就 Completed/已完成，可能误称领奖 | `Counter`、Completed=false，Detail 保留 active/fallback 赛季周、stars/max、S+/A 等评级；只事实摘要。B |
| 终末地 `indieHard.indieHardGroups[]`（`isPass`、dungeons、`icon` 等） | 凶行揭明分组挑战，isPass 统计已通过组/组数 | 旧可能把进度直通 Completed，混淆已通关与领奖 | `Cleared`，Completed=passed>=totalDungeons（全部通关）；不推断奖励已领。B |

## 网易大神 · 阴阳师福利任务（NeteaseAdapter）

| 字段 / 条目 | 已知真实含义 | 原 Bug | 修正与证据 |
| --- | --- | --- | --- |
| `rewardBags[]`：`title`、`taskResults[]{desc,actual,target,state}`、`completed`、`hasApplay`（接口拼写）、`rewardBagPeriodLimitType` | 每袋福利任务进度、是否今日已完成、是否已领取（hasApplay）；周期 DAY/WEEK/MONTH/ONCE | `Completed=completed||applied`、`Claimed=applied` 但 UI 对非 Reward 处理时可用性依赖字段组合；旧 stateText 完成显示「已完成·待领取」与统一规则不一致，且 Completed 混入 applied 后 attention 过期筛选可能漏待领 | `Kind=Reward`；applied→Reward.Claimed、已领；completed&&!applied→Claimable；其余 Unknown；Completed 只保留接口 completed 事实，Claimed=applied；状态文案「奖励已领取/奖励待领取/进行中」；Current 用 actual>0 否则回退 1，Max 用 target>0 否则 1 仅展示任务进度不用于奖励推断。B（字段名来自现有官方福利响应解析；本轮没有账号实测）。 |

## 关键遗留 / 未验证

- 无真机、无真实游戏账号/会话，本轮只能证明解析与展示纯逻辑、APK 编译签名；不能保证所有实时接口字段形状长期稳定。
- StarRail `weekly_cocoon_cnt` 已返工纠正：genshin.py、Starward #1874、docs.rs 与仓库既有便笺记录共同指向 remaining（剩余可获奖励次数）；Previous used/已领取结论作废。现以独立 RewardChancesRemaining 中性展示，不再列为口径不确定项；仍保留“无真实账号实测”的总体限制。
- StarRail `accepted_epedition_num`、Skland 招募 state、未取得外部文档的活动枚举/游戏专用状态，已用中性展示或显式状态最小映射兜底；不得把它们解读为已权威核实。
- 游戏厂商新增枚举可能落入未知分支：当前策略为不升级为「已完成/已领取」，后续按真实响应追加明确映射。

## 最终离线回归与实现落点（2026-12-24）

- 纯逻辑：`ProgressStatusPresenter.Describe` 是右侧文字/后缀/色调的唯一决策点；`ProgressStat.Kind` 与 `Reward` 区分数值达标、显式奖励待领/已领、已通关/已完成和中性计数。保留旧字段兼容，但不以 `Completed`/`Claimed` 布尔值单独决定奖励语气。
- 提醒与缓存同源：`ProgressVisibility.ShouldEvaluateActivityExpiry(stat, showUnopened, nowUnix)` 由 Android `StaminaReminderNotifier.ProcessActivities` 调用，与 UI 可见性共用 `show_unopened_activities` 键及默认值；`ProgressSignature.AppendStats` 用长度前缀编码统计项（含 `IconKey`），避免分隔符碰撞并让图标键切换使概览缓存失效。
- 可离线重跑的解析入口：Netease `DescribeRewardBag(JsonObject)`、MiHoYo `ApplyStarRailEvents(JsonNode?, List<ProgressStat>, long now)` 以及测试通过反射调用的既有纯解析/分类函数；它们不访问账号、网络或 Android UI。
- 实际执行 `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo`：**31 passed / 0 failed**，退出码 0。新增回归覆盖 Kuro 周本/通行证/深塔进度不虚报完成及按响应字段的图标键、Skland 日常周常/终末地积分只达标、保全派驻双轨中性计数、公开招募不推断完成、活动已通关/进行中/未开放/过期、Netease completed×applied 四态与 hasApplay 别名、HSR SignStatusFinish/Unclaimed/Unopened 与挑战显式状态；同时覆盖开关提醒谓词与缓存签名。
- 范围为纯逻辑/构建验证；没有真实账号响应、真机动画长稳或通知实测。下方“关键遗留 / 未验证”仍然有效，新增外部证据均为第三方文档/开源实现而非厂商契约。
