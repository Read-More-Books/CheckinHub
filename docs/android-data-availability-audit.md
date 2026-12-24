# 数据可读性审计与 1.0.19 实现记录

> 需求：R8、R5、R2（spec-v5）。本记录区分“本次源码修改”“离线自动测试”“第三方公开证据”与“未实测”。它不声称任何真实账号、真机或当前线上接口返回已验证。

## 1. 审计结论与口径

- **先取证，再决定是否补零。** 首轮对四社区游戏信息适配器、Core 进度模型和 Android 信息面板做了只读审计；本轮只把证据充分的解析/诚实展示缺口落地，不登录、不抓取私人数据、不调用认证端点。
- **结论 A/B/C/D**：A＝所检查的接口确实不返回该项；B＝已返回但应用未解析、解析不全或丢失层级；C＝需登录、角色绑定、额外签名或受风控/人机挑战影响；D＝字段存在但语义、枚举或单位缺少可信定义。**“请求失败”不等于 A，“有 JSON”不等于 B 的所有字段都能猜。**
- **主要结论不是“原神探索派遣、明日方舟公开招募读不到”。** 两者均为 B：公开结构证明 expeditions、recruit/hire 已提供，旧实现只保留了聚合信息或直接丢弃。绝区零多个字段也是读到了错误的层级/名称，而非接口没有提供。
- **未发现应以随机值或假数据补齐的依据。** 本版移除了界面层冒充实时值的本地外推和自定义评级；未知、缺失、过期、未绑定分别保持为不同状态。

## 2. 本轮 from → to（均已实现）

| 数据项 | 修改前 | 修改后 | 可复核证据与边界 |
| --- | --- | --- | --- |
| 原神探索派遣 expeditions[] | 只从 status/remained_time 统计完成数并取最近倒计时；角色头像、逐条状态丢失； expeditions 缺失但 max_expedition_num>0 时会显示合成的 0/上限；非 Finished 且 timer<=0 也计完成。 | 每条独立显示为“探索派遣 #N”，读取真实 status 与原 remained_time，头像来自 avatar_side_icon；仅 status=Finished 计完成。Ongoing 显示原状态、剩余时长、按接口剩余秒数推算的预计完成；0/负/缺失计时或未知状态保守展示。缺数组/null、显式 []、未知 status 不再产生整体完成比例；汇总与子项并存，旧“探索派遣”聚合语义保留。 | UIGF 固定提交的 Genshin dailyNote 字段表与样例、HoYoAPI IGenshinDailyNote 的 Expeditions 类型。样例的 avatar URL 在 fixture 中改为 example.invalid，仅去标识，不代表本账号实测。接口通常不提供每项角色名，未从头像 URL 猜名字。 |
| 星穹铁道探索派遣 | 只从 expeditions[] 计 Finished/最近时间；不读 name、avatars；空 [] 会落到“仅返回计数、完成状态未确认”。 | 容错读取 name、avatars（首个真实 URL 作图标，同时保留头像数量提示）、status、remaining_time（数字字段名与方舟不同）；逐条显示。Finished 才算完成；未知状态汇总为 Status 不推断比例。计数-only、显式 []、缺字段、只有计数均分开说明；accepted_epedition_num 仅按原字段显示，不分配“已完成/可领取”方向。 | HoYoAPI IHSRExpedition / IHSRNote；StarRailUID PR #61 的真实错误片段证明 expeditions: [] 可为合法空数组且保留拼写 accepted_epedition_num。空数组常表示无逐条派遣可展示，不把它写成真实 0 条完成或 0/4。 |
| 明日方舟公开招募栏位 | 仅统计 recruit[] 中 state==2 与其他的数量，完全忽略 finishTs/startTs/各槽位，用“是否完成未确认”的含糊聚合。 | 保留每个 slot，显示“公开招募 · 栏位 N”；state==2 标招募中（state=2），解析 startTs、finishTs、剩余时间；finish 已过但 state 仍为 2 时只提示待重新同步，不本地结束。其他已知 state 仅称非招募中，不写成已完成/可领取；缺 state/finish 不补造。空数组与缺失不混同。 | nemowang2003/skland-api 的 recruit schema/模块：IS_RECRUITING=2，is_idle=state!=2，进行中 finish_at 取 finishTs；同源模块仅属第三方逆向维护，非官方稳定性承诺。 |
| 明日方舟标签刷新 building.hire | 完全未读取。 | 即使 recruit 缺失或为空，只要 building.hire 是对象就独立显示“公开招募 · 标签刷新”。原始 refreshCount 显示为 N/3；completeWorkTime 未来则显示本机时间及剩余，已过则待重新同步，不改写 refreshCount、不本地 +1；缺字段分别说明。 | 上述项目 buildings/hire schema 与 refresh_complete_time 逻辑，refreshCount 达到 MAX_REFRESH_COUNT=3 显示可刷新，否则用 completeWorkTime。3 是第三方维护的常量，文案注明；不是从官方文档确认的永久不变契约。 |
| 绝区零悬赏与调查点层级 | 只从 data.hollow_zero.bounty_commission / survey_points 读；UIGF 样例实际在 data 根。 | bounty_commission 优先读根级，根缺失时保留旧 hollow_zero 兼容分支。根 bounty 为 null 或 num/total 不可用显示 Status，不造 0%；真实 0/8000 是可展示接口事实，并显示 refresh_time、unlock/hide 标记。根 survey_points 为 null 或任何未验证非空对象/其他值，仅显示原始形状/不可用，不读 num/total/is_max_level 作进度。 | UIGF 固定提交 game_account_info.md 的绝区零实时便笺：bounty_commission 与 survey_points 位于根，survey 公开样例为 null/可为 null，未给非空子字段契约 → D 保守。仅根缺失才用旧兼容，避免历史 hollow 值覆盖当前根事实。 |
| 绝区零绳网会员（member_card） | 错标“丽都城募”，只读 is_open；state、exp_time 全丢。 | 改名“绳网会员”。已开通/未开通仅据可识别 is_open；同时原样展示 member_card_state 并注明含义未确认；exp_time 只显示接口原始值/解析失败/未返回，不将数字字符串当 Unix 到期时间，也不编到期日。非对象形状保守。 | UIGF 同表：member_card 对应绳网会员；样例 is_open:true、member_card_state:"MemberCardStateACK"、exp_time:"16355930"；社区资料对 exp_time 的描述为剩余可领取时间，未由本应用实时验证其单位/全部枚举，因此不下断言。 |
| 绝区零其他便笺语义 | weekly_task 泛称“周常任务”；SaleStateDone 被写成奖励可领取；card_sign 未识别 marker 被当未完成。 | weekly_task 改为“丽都周纪”，可显示 refresh_time；SaleStateDone 仅“待结算，是否可领取未确认”，Doing/No 用营业中/等待营业原文；card_sign 仅识别 bool/CardSignDone/CardSignNo（或可解析布尔），未知保留原文 Status，不推断完成或未完成。 | UIGF 同表状态枚举（SaleStateNo/Doing/Done 与 CardSignNo/Done）＋ OneDragon 固定提交的绝区零官方 API 参考记录风控与字段边界。Done 的“可领取”非公开字段能证明的结论，故改为 D 保守；不再把待结算标为 RewardClaimable。 |
| 鸣潮结晶波片 | 由 refreshTimeStamp 减恢复周期倒推出快照点，再用本机时间外推 live 值并作为 Current 显示，可能高于接口原值并冒充实测。 | Current 直接取接口 cur；Remaining/RecoverSeconds 仅在 raw<total 且接口 refreshTimeStamp 尚未到期时由该时间戳计算。Detail 默认“接口原值，未本地外推”，refresh 已过或缺失给出独立说明。内部刷新节奏判断不等于显示值；不再用本地时钟补出“当前晶片”。 | TomyJan/Kuro-API-Collection（MPL-2.0，文档为社区采集）getData 样例 energyData cur=146,total=240,refreshTimeStamp=1719508373,serverTime=1719475326；旧公式在该示例即会外推成更高值，新实现只保留146。文档提醒 serverTime/refresh 的准确性与 API 变更。 |
| 明日方舟理智 | 用 lastApAddTime 每 360 秒补 1 点并作为 Current；completeRecoveryTime 缺失或已过时用 now+(max-current)*360 造回满倒计时。 | Current/Max 只取 ap.current/ap.max 原值。仅当接口 completeRecoveryTime 在未来且未满时给 RecoverSeconds；已过只提示待重新同步，缺失只提示无法确认回满时间；不再本地推算当前理智或倒计时。 | nemowang2003/skland-api 的明日方舟阿米娅状态解析约定、skland player/info 采集；只是第三方样例/字段模型，未本账号实测。缺失/过期状态已由离线用例覆盖。 |
| 终末地战争回响 | 无当前赛季/周时回退到历史；把 stars 与硬编码9或群组数×3、自定义阈值映射成 S+/S/A/B/C/D；未看 allPlusTasks。 | 先以 detail.currentTs 为时间基准（缺失才用本机时间并在文案标明依据），只展示包含基准时刻的赛季与周；无当前赛季/周不回退历史。展示接口原始 stars、周/赛季名和 allPlusTasks（兼容 all_plus_tasks）；Max 固定 0，不生成比例或官方评级。stars/allPlusTasks 缺失或类型不符仅 Status 说明。 | nonebot-plugin-skland 的 Endfield WarEchoes schema 明确 _rating/S+ 等是插件派生；akef 模型只确认 stars/allPlusTasks/weeks 等原始字段；TNXG/skland-api README 亦为逆向研究参考。移除 S+/A 私定评级，不等于否认原始星数字段。 |

### 2.1 没有变或不应误读的部分

- 既有资源/活动进度、可领取/仅达标/已领取区别、风控错误分类、历战余响“还可获取奖励次数”、提醒/未开放过滤、诊断、图标与 1.0.18 的显式卡池分类/独立面板/Motion v3 均保留；本轮不是 UI 视觉改版。
- 森空岛、库街区及米游社受限项依旧需要既有登录/绑定。离线 fixture 直接喂给解析器，不经过认证，不代表未登录用户可读自己账号数据。
- 原神/星铁派遣的“预计完成”“最近多久后完成”是接口剩余秒数的换算，不写回游戏；未创建虚假的 Activity 截止提醒。逐条头像由现有 ActivityIconView 加载真实 URL，失效时有图标回退。

## 3. 开源依据、替代思路与落地优先级

| 项目/维护证据 | 可借鉴机制 | 真实性、登录依赖、稳定性、条款与维护成本 | 本项目采用/推荐 |
| --- | --- | --- | --- |
| [UIGF-org/mihoyo-api-collect 固定提交](https://raw.githubusercontent.com/UIGF-org/mihoyo-api-collect/be9e975a797110fffa80bdfa989d812f08274f5a/hoyolab/user/game_account_info.md)；[HoYoAPI 类型](https://vermaysha.github.io/hoyoapi/docs/api/interfaces/IGenshinDailyNote) | 只把公开模型确认的字段入解析；派遣逐条状态、剩余秒数、头像；便笺是字段契约非绕过工具。 | 第三方采集/类型（HoYoAPI 页面版权标注 2023，不是官方稳定承诺）；真实读者仍用本人已授权登录；维护成本低到中，只需 schema/fixture 回归。 | **已采用**作字段依据与离线测试；原神/星铁 B 项已落地。 |
| [StarRailUID PR #61](https://github.com/baiqwerdvd/StarRailUID/pull/61)；[HoYoAPI IHSRExpedition](https://vermaysha.github.io/hoyoapi/docs/api/interfaces/IHSRExpedition) | 真实空 expeditions 数组是合法状态；用 name/avatars/remaining_time/status 逐条解释。 | 社区合并记录与类型资料；不能由空数组合计方向推断已领奖。 | **已采用**：保留计数-only、空数组、缺失、未知不同状态。 |
| [OneDragon ZZZ 官方 API 参考（固定提交）](https://github.com/OneDragon-Anything/ZenlessZoneZero-OneDragon/blob/2bbf1338967bd88f535a72e588c9a84cae82e642/skills/zzz-od-official-api/references/%E7%B1%B3%E6%B8%B8%E7%A4%BE/game-record.md) | 记录便笺字段、人机验证响应头与错误码；建议遇挑战停止自动直发、冷却并回退官方米游社战绩页。 | 真实性来自官方网页对应字段；需账号会话，风控时不可稳定自动获取。OneDragon 是大型自动化项目，借鉴其停止/回退策略，不把它照搬进只读聚合器。第三方自动化可能受服务条款/风控约束。 | **已采用字段边界**；风控时界面如实报 C，产品替代=官方米游社/游戏内打开，不绕过验证。 |
| [TomyJan/Kuro-API-Collection](https://github.com/TomyJan/Kuro-API-Collection)（文档 MPL-2.0） | game3/game2 的 widget 刷新、令牌、energy/进度样例；社区明确游戏更新后字段可变。 | 需库街区令牌、绑定角色；非官方接口，可能过期/档限变更；适合参考 schema，不适合作为稳定 SLA 依赖。 | **已采用**原始字段/不外推；其余已返回字段（战双宿舍/活跃/囚笼等）列为后续 B，不伪称 A。 |
| [nemowang2003/skland-api recruit 模块](https://raw.githubusercontent.com/nemowang2003/skland-api/main/src/skland_api/modules/recruit.py) 与 [hire schema](https://raw.githubusercontent.com/nemowang2003/skland-api/main/src/skland_api/schemas/arknights/buildings/hire.py) | state==2 招募中，finishTs 截止，building.hire 刷新次数/下次刷新；没有完成/领奖枚举则不写。 | Python>=3.14 的小型社区项目，第三方逆向协议、需森空岛登录绑定；协议变更风险和维护依赖由采用方承担，官方 App 最稳。 | **已采用**离线字段语义；游戏内手动查看/官方森空岛作为不可得或失效时替代，不自行提交招募操作。 |
| [nonebot-plugin-skland WarEchoes](https://raw.githubusercontent.com/FrostN0v0/nonebot-plugin-skland/master/nonebot_plugin_skland/schemas/endfield/war_echoes.py)（MIT）及 [akef card 模型](https://raw.githubusercontent.com/ShresthVaibhav/akef/main/akef/models/card.py) | 插件自行把星数/plus 任务映射成 S+ 等展示；底层 API 仅给原始星数、赛季/周、plus 标志。 | 派生评级不是官方段位，不能拿社区阈值冒充实测；aKef 登录取 card，另有仅公开资料/数字养成等能力，不能当实时便笺。维护成本中，枚举/接口易变。 | **不采用派生评级**，采用原始星数/allPlusTasks；若以后重加评价必须明确“社区估算，非官方”并版本化规则。 |
| [Asora1/YYS-Dashen-daily](https://raw.githubusercontent.com/Asora1/YYS-Dashen-daily/main/README.md)（MIT，小规模且较新）；[MaaYYs](https://raw.githubusercontent.com/TanyaShue/MaaYYs/main/README.md)（MIT） | 前者整理官方网易大神福利网页的 cookie/token/绑定及 reward bag 机制，支持只查不领；后者用模拟器/图像识别自动操作客户端，可处理网页不提供的游戏内任务。 | 网易福利 API 非公开稳定契约，GL-XSRF/Cookie 有效、角色绑定、服务端周期和风控（如 873）都可能影响；图像识别依赖分辨率/皮肤/版本，维护成本高、自动化游戏内操作有条款/封号风险，结构化实时进度不可靠。 | **仅把官方福利网页直链/手动记录作为当前产品替代**；不把 MaaYYs 集成进只读聚合器，不宣称覆盖其他网易游戏体力/日常。福利任务多 taskResults 等仍是需实测的 B/未验证。 |
| [TNXG/skland-api README](https://raw.githubusercontent.com/TNXG/skland-api/main/README.md) | 终末地逆向模块清单；只是研究项目，内部字段不能照字面翻译成产品含义。 | 非官方；只作交叉验证，不承担 SLA。 | **采用保守口径**：未证实含义如私有评级/非空 survey 子字段不硬编码。 |

### 3.1 不可读取/不稳定时的产品替代与优先级

1. **P0（本版已完成，可立即减少虚假数据）**：所有 P0 项见第 2 节：原神/星铁逐条派遣、方舟逐栏位与刷新、ZZZ 根字段与绳网会员、波片/理智原值、终末地原始星与所有不推断的文案。它们价值最高，因为旧代码把真实返回压成聚合或把本地计算显示成事实；修复只依赖解析与展示，不需新增权限或认证请求。
2. **P1（下一候选，需新取证后再做）**：战双 widget 已返回的 dormData/activeData/bossData 等保守展示（status 未解锁/未选区不能画 0%）；网易福利多 taskResults；ZZZ temple_running 等明确数值/托管字段。前两项是本轮有意未扩大的解析缺口，不应误标“接口没有”。
3. **C 类风控/绑定失效时**：推荐官方游戏内便笺、库街区/森空岛官方小工具或米游社官方战绩页查看。自动轮询失败就冷却并显示原错误；不绕过人机挑战，不用缓存/估算冒充最新。若产品以后接官方战绩页，应单列为需登录的只读数据源并诚实标延迟。
4. **A 类（当前接口没有，且未找到可信公开实时替代）**：网易大神福利接口不提供游戏内体力/日常/活动，其他网易游戏在本项目没有已评估的可信实时接口；这不是断言游戏官方 App 没有。推荐只展示真实福利并明确范围，提供打开官方 App/手动记录的入口；离线经验/推算只能标“估算”且不写入游戏事实。米游社未定/崩坏学园2/星布谷地等未接入角色信息查询属“待评估/未接入”，同样不伪造，不称接口永不存在。
5. **D 类语义未定**：查证前只展示原始字段和“未确认”。如 survey_points 非空子字段、member_card_state 全枚举/exp_time 精确单位、ZZZ temple 多状态枚举；禁止按名称相似套用其他游戏逻辑。

## 4. 离线测试与证据位置

- 命令：dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release。新增 [Round4DataAvailabilityTests.cs](../tests/CheckinHub.Tests/Round4DataAvailabilityTests.cs) 已接入 [Program.cs](../tests/CheckinHub.Tests/Program.cs)，最后一次实测为退出码 0、RESULT passed=70 failed=0（原 47 + 新增 23 组；发布构建前再跑同命令复核）。
- [Fixtures/README.md](../tests/CheckinHub.Tests/Fixtures/README.md) 逐文件注明来源和改写；JSON 仅保留测试所需字段、移除 UID/token，头像 URL 用 example.invalid，无真实凭据。
- Fixtures：genshin-note-expeditions.json（UIGF 公开结构多条 Ongoing）、hsr-note-expeditions.json（公开 schema-shaped 多条）、hsr-note-counts-only.json（PR 的真实计数-only/空数组形状）、zzz-note-uigf.json（固定提交字段表样例裁剪）、wuwa-energy-sample.json（Kuro 文档样例裁剪）、skland-arknights-state.json、skland-endfield-war-echoes.json。它们证明约定的解析行为，不是本项目真实账号响应存证，也不保证线上当前版本/每账号均返回相同字段。
- 新测试覆盖：逐条与聚合、头像/项目名、状态大小写与未知、0/负/缺失/字符串数/超大上限；空、null、缺字段与仅计数；ZZZ 根优先级、旧兼容、root survey 不清算未知对象、会员缺字段/坏类型；鸣潮历史样本原值、未来/过期/缺失 refresh；理智原值与未来/过期/缺失 completeRecoveryTime；方舟每栏位/刷新边界；终末地当前周、全 plus、缺 stars/plus、蛇形字段、旧周/未来周/无活动周/无活动赛季不回退。
- 构建、归档哈希、包元数据、同签名与发布后公开回读的实测结果记录在 [1.0.19 发布说明](release-notes-1.0.19.md) 与根 CHANGELOG；本实现文档不预填尚未生成的产物数字。

## 5. 仍未验证/没有做

- 没有使用真实账号、Cookie、token、UID，也没有对游戏服务器发认证或实时请求；所有“真实字段”均指第三方公开采集/维护者模型与公开响应结构。未取得新鲜真机日志逐账号核实字段有无、枚举新成员或风控策略变化。
- 没有真机/模拟器视觉验收、没有构造可播放 UI 的全新截图；UI 沿用既有行/头像加载，新增数据通过模型/解析器离线断言验证。
- 未解析或未纳入的项按第 3.1 节保留为待验证 B/D 或 C 风险，不将未解析字段悄悄填 0、随机数或编造倒计时。
- 本版是补丁式数据诚实性修复，不改卡池/动效/图标实现，不删除旧行为测试，只更新旧断言中已被证据推翻的虚假 Claimable/“周常任务”等期望。
