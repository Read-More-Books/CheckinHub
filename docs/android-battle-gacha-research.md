# Android 端战绩/深渊与抽卡记录调研

> 结论来自 2026-12-23 开源实现核对 + 真实账号只读实测；不包含 Cookie、authkey、UID 以外的隐私值。
> 关联上篇：[android-game-info-research.md](android-game-info-research.md)。

## 1. 战绩 / 深渊查询

### 1.1 通用鉴权（米游社战绩）

- 路由域名：`https://api-takumi-record.mihoyo.com`，请求头与便笺相同：Cookie（`ltoken_v2/ltuid_v2/account_mid_v2` 等）+ `x-rpc-app_version: 2.11.1` + `x-rpc-client_type: 5` + `x-rpc-device_id/device_fp` + `DS` 签名。
- **DS 对 GET 参数顺序敏感**：必须按参数名 ASCII 排序后计算 `md5("salt=xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs&t={秒}&r={100001..200000}&b=&q={排序后的query}")`。本次实测未排序时会返回 HSR `-10001 invalid request`。
- 证据：`thesadru/genshin.py`：
  - `genshin/client/routes.py`（`RECORD_URL` 国服映射）
  - `genshin/client/components/chronicle/base.py`（`request_game_record`、`_request_genshin_record`、`_request_starrail_record`、`_request_zzz_record`）
  - 各游戏 `genshin/client/components/chronicle/{genshin,starrail,zzz}.py`

### 1.2 原神 · 深境螺旋

- 接口：`GET /game_record/app/genshin/api/spiralAbyss?role_id={uid}&server={region}&schedule_type=1&lang=zh-cn`（`schedule_type=1` 本期，`2` 上期）。
- 证据：`genshin/client/components/chronicle/genshin.py` `get_genshin_spiral_abyss`（`payload = dict(schedule_type=2 if previous else 1)`、`_request_genshin_record("spiralAbyss", ...)`）。
- 返回字段（`genshin/models/genshin/chronicle/abyss.py`）：
  - `is_unlock`、`schedule_id`（期数）、`start_time` / `end_time`、`total_battle_times`、`total_win_times`、`max_floor`（如 `12-3`）、`total_star`（星数，满星 36）
  - `ranks.*`（使用率/击杀/伤害等排行）
  - `floors[].{index,star,max_star,levels[].{index,star,max_star,battles[],top_half_floor_monster,bottom_half_floor_monster}}`
- 赛季/期数规则：每期持续约 16 天（每月 1 日 / 16 日 04:00 切换，以 `start_time/end_time` 为准；按接口 `schedule_id` 区分）。满星按 12 层 × 3 星 = 36 星计。
- 实测（真实账号）：`retcode 1034`（验证系统阻挡，和原神便笺相同风控）；需在米游社 App 完成验证，适配器应给出明确验证指引而非空数据。

### 1.3 崩坏：星穹铁道 · 混沌回忆 / 虚构叙事 / 末日幻影

- 三个接口（`genshin/client/components/chronicle/starrail.py` `get_starrail_challenge` / `get_starrail_pure_fiction` / `get_starrail_apc_shadow`）：
  - 混沌回忆：`GET /game_record/app/hkrpg/api/challenge?role_id={uid}&server={region}&schedule_type=1&need_all=true&lang=zh-cn`
  - 虚构叙事：`GET /game_record/app/hkrpg/api/challenge_story?role_id={uid}&server={region}&schedule_type=1&need_all=true&lang=zh-cn`
  - 末日幻影：`GET /game_record/app/hkrpg/api/challenge_boss?role_id={uid}&server={region}&schedule_type=1&need_all=true&lang=zh-cn`
  - `schedule_type=1` 本期、`2` 上期；`need_all=true` 返回 `all_floor_detail`。
- 返回字段（`genshin/models/starrail/chronicle/challenge.py`）：
  - 混沌回忆：`schedule_id`、`begin_time/end_time`（`{year,month,day,hour,minute}`）、`star_num`、`max_floor`（如「漆黑残响其十二」）、`battle_num`、`has_data`、`all_floor_detail[].{name,star_num,round_num,node_1..3.{challenge_time,avatars[]}}`
  - 虚构叙事：`groups[]`（`schedule_id/name_mi18n/status/begin_time/end_time`）、`star_num`、`max_floor`、`battle_num`、`has_data`、`all_floor_detail[].{star_num,node_1..3.{score,avatars[],buff}}`
  - 末日幻影：结构同虚构叙事，`groups[]` 带 `upper_boss/lower_boss/tierce_boss`；`all_floor_detail[].node_*.{score,boss_defeated}`
- 赛季/期数规则（以接口 `groups` 或顶层 `schedule_id/begin_time/end_time` 为准）：
  - 混沌回忆约 6 周一轮（含每周轮换 buff），满星 36（12 层 × 3）；`max_floor` 为当前最高层名。
  - 虚构叙事约 6 周一轮，满星 12（4 关 × 3）。
  - 末日幻影约 6 周一轮，满星 12（4 关 × 3）。
- **实测（真实账号，2026-12-23）**：
  - 混沌回忆 `retcode 0`：`schedule_id 1037`、`2026-12-14 04:00 ~ 2027-01-25 04:00`、36 星、最高层「漆黑残响其十二」。
  - 虚构叙事 `retcode 0`：当前 `schedule_id 2028`「虚事成理」、`2026-11-30 ~ 2027-01-11`、12 星。
  - 末日幻影 `retcode 0`：当前 `schedule_id 3022`「领航冥茫」、`2026-11-16 ~ 2026-12-28`、12 星、上下半 Boss 名称可见。

### 1.4 绝区零 · 式舆防卫战 / 危局强袭战

- 证据：`genshin/client/components/chronicle/zzz.py` `get_shiyu_defense`（`hadal_info_v2`）、`get_deadly_assault`（`hadal_mem_detail_v2`）与 `genshin/models/zzz/chronicle/challenge/{shiyu,assault}.py`。
- 式舆防卫战：`GET /event/game_record_zzz/api/zzz/hadal_info_v2?role_id={uid}&server={region}&schedule_type=1&lang=zh-cn`
  - **注意**：实测用 `role_id/server` 才返回 `retcode 0`；用 `uid/region` 会返回 `-400005 网页异常`。返回顶层 `hadal_ver`（`v1/v2`）、`hadal_info_v2` / `hadal_info_v1`、`nick_name`、`icon`。
  - v2 字段：`zone_id`（期数）、`hadal_begin_time` / `hadal_end_time`、`pass_fifth_floor`、`brief{score,max_score,rank_percent,battle_time,rating(S+/S/A/B)}`、`fourth_layer_detail`、`fitfh_layer_detail`（接口字段名拼写如此）。
  - v1 字段：`schedule_id`、`hadal_begin_time/end_time`、`rating_list`、`all_floor_detail[].{layer_index,zone_name,rating,floor_challenge_time}`、`fast_layer_time`、`max_layer`。
  - 实测（真实账号）：`retcode 0`，`hadal_ver=v2`，当前 `zone_id=0`、`brief=null`，表示本期无防卫战记录；应展示「本期暂无记录」而不是报错。
- 危局强袭战：`GET /event/game_record_zzz/api/zzz/hadal_mem_detail_v2?uid={uid}&region={region}&schedule_type=1&lang=zh-cn`
  - 字段：`zone_id`、`start_time/end_time`、`has_data`、`total_score`、`total_star`、`rank_percent`、`list[].{score,star,total_star,challenge_time,boss,buffer,avatar_list}`、`hard_list[]`。
  - 实测：`retcode 0`，`has_data=false`、当前 `zone_id=690521`、`2026-12-18 04:00 ~ 2027-01-01 03:59`。
- 赛季规则：式舆防卫战与危局强袭战按版本/双周轮换（以 `start_time/end_time/zone_id` 为准，通常 14 天左右）。

### 1.5 库街区与森空岛战绩接口

- **库街区（鸣潮）**：
  - 没有独立「深渊」详情接口，但现有便笺 `/gamer/widget/game3/refresh`（`type=1&sizeType=2`）返回 `towerData`（逆境深塔）、`slashTowerData`（冥歌海墟）、`weeklyRougeData` 等，字段为 `{cur,total,name}`（`xcw520/dsh-dania-theme/lib/wuwa.js` 第 447-448 行 `pickProgress(d.towerData)` / `pickProgress(d.slashTowerData)`；`Lance0174/Better-MAS-Tools/app/tools/kuro.py` 同样解析 `towerData/slashTowerData`）。
  - 现有 `KuroAdapter` 已把这些字段映射到「日常与活动」进度；本次战绩面板复用同一份便笺数据，把「逆境深塔 / 冥歌海墟」作为战绩模式展示，无需新凭据/新接口。
  - 战双帕弥什：未找到深塔/战区战绩接口（只有 `game2/getData` 血清与签到）。
- **森空岛**：
  - 没有通用的「深渊战绩」API；对应战绩数据已包含在现有接口内：
    - 明日方舟 `player/info`：`tower.records[].{towerId,best}`（保全派驻各关卡最佳）、`tower.reward`（奖励进度）、`campaign.records[]`（剿灭记录）；活动关卡进度 `activity/activityInfoMap`。
    - 终末地 `card/detail`：`warEchoes`（战争回响赛季/轮换/星级/通关记录）、`indieHard`（凶行揭明通关）、`seekSuspicion`（蚀像寻遗）。
  - 这些已在《游戏内基本信息》的「日常与活动」面板展示；本次不重复造独立接口，仅在战绩方案中说明边界。
  - 证据：`gxy12345/arknights-plugin/model/activityView.js`、`AUTO-MAS-Project/AUTO-MAS/app/tools/community_activity_parser.py`、`FrostN0v0/nonebot-plugin-skland/nonebot_plugin_skland/schemas/endfield/war_echoes.py`。

## 2. 抽卡记录

### 2.1 原神（UIGF）

- 证据：`biuuu/genshin-wish-export`：
  - `src/main/getData.js` 第 13 行 `apiDomain = 'https://public-operation-hk4e.mihoyo.com'`；第 222 行 `/gacha_info/api/getGachaLog?${queryString}`；`getGachaLogs` 按 `end_id` 翻页、每页 20 条、每页 `sleep(0.3)`、每 10 页 `sleep(1)`，最多重试 5 次；`checkResStatus` 识别 `retcode` 与 `authkey timeout`。
  - 默认卡池（`defaultTypeMap`）：`301` 角色活动祈愿、`302` 武器活动祈愿、`500` 集录祈愿、`200` 常驻祈愿、`100` 新手祈愿；`src/gachaType.json` 亦列出 `400`（角色活动祈愿-2）。
  - 凭据：分享链接 query 中的 `authkey`（临时票据，通常约 24 小时过期）+ `authkey_ver/sign_type/auth_appid/game_biz/region/lang` 等参数；请求时把 `page/size/gacha_type/end_id` 替换后逐页追加。
  - 返回：`data.list[]`：`uid`、`gacha_type`、`item_id`、`count`、`time`（`YYYY-MM-DD HH:mm:ss` 本地时间）、`name`、`lang`、`item_type`、`rank_type`（5/4/3）、`id`（雪花 ID，去重主键）。
- 保底：角色活动/常驻/集录 90 抽硬保底，武器活动 80 抽；新手池最多 20 抽。

### 2.2 崩坏：星穹铁道（SRGF）

- 证据：`biuuu/star-rail-warp-export`：
  - `src/main/getData.js` 第 15 行 `order = ['11','12','1','2']`；`getQuerystring` 将 base 设为 `https://public-operation-hkrpg.mihoyo.com`；`getGachaLogs` 第 231 行 `${apiDomain}/common/hkrpg_gacha_record/api/getGachaLog?${queryString}`；每页 `sleep(0.3)`；同样用 `end_id` 翻页、本地按 uid 合并（`src/main/utils/mergeData.test.js` 有去重合并测试）。
  - 卡池：`11` 角色活动跃迁、`12` 光锥活动跃迁、`1` 常驻跃迁、`2` 新手跃迁；`src/gachaType.json` 另有 `21/22` 联动池（走 `getLdGachaLog`，本阶段不纳入）。
  - 返回字段同原神：`id/item_id/gacha_type/time/name/item_type/rank_type/uid`。
- 保底：角色/常驻 90，光锥 80，新手 50。

### 2.3 绝区零

- 证据：
  - `wuyscc/zzz_signal`：`tests/test_signal.sh` 中 API 为 `https://public-operation-nap-sg.hoyoverse.com/common/gacha_record/api/getGachaLog`（国服对应 `https://public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog`）；`signal.sh` 校验必要参数 `authkey/authkey_ver/sign_type/game_biz/lang`；`retcode -101 authkey timeout`、`-100 authkey error` 错误码在测试中断言。
  - `an2nin/trackmypulls-gacha-data`：`static/data/config/games.json` 中 ZZZ 卡池 `pool_id` 与保底：`2001` 独家频段（90）、`3001` 音擎频段（80）、`1001` 常驻频段（90）、`5001` 邦布频段（80）、`12001` 独家重映（90）、`13001` 音擎重映（80）；`static/import/zzz.ps1` 说明记录链接来自游戏内 `/common/gacha_record/api/getGachaLog...` 的 web cache。
- 本阶段接口：
  - `GET https://public-operation-nap.mihoyo.com/common/gacha_record/api/getGachaLog`，沿用分享链接 query（`authkey_ver/sign_type/auth_appid/game_biz/region/lang/authkey`）并追加 `gacha_type/page/size=20/end_id`。
  - 卡池按 `2001/3001/1001/5001/12001/13001` 拉取；`retcode -101/-100` 映射 authkey 失效。
- 返回字段同米游社规范：`id/item_id/gacha_type/time/name/item_type/rank_type/uid`（`rank_type` 对 ZZZ 为 4/3/2 表示 S/A/B，分析时按各自游戏 5★/4★ 等价等级映射：ZZZ 以 `rank_type=4` 作为 S 级出金）。
  - 说明：ZZZ 稀有度在游戏中是 S/A/B，接口仍以 `rank_type` 4/3/2 表示，因此统一用「最高稀有度」统计，不硬编码成 5。

### 2.4 鸣潮（WWGF / 库街区分享链接）

- 证据：`xcw520/dsh-dania-theme/lib/wuwa.js`：
  - 第 14 行 `GACHA_URL = 'https://gmserver-api.aki-game2.com/gacha/record/query'`（国际服替换 `.com` 为 `.net`）。
  - 第 732-754 行：从游戏日志/分享链接解析 `record_id`（32 位字母数字）、`player_id`（6-12 位数字）、`svr_id`（32 位 hex，缺省用官方默认 `76402e5b20be2c39f095a152090afddc`）；链接形如 `https://aki-gm-resources.aki-game.com/aki/gacha/index.html#/record?...`。
  - 第 808-843 行：对每个 `cardPoolType`（`1`-`7`）POST JSON `{playerId, cardPoolType, serverId, languageCode:'zh-Hans', recordId}`，响应 `data[]` 为 `{name, qualityLevel, resourceType, resourceId, time}`；`qualityLevel` 5/4 为金/紫；`pool 1` 失败即判定链接过期。
  - 第 200-263 行 `gachaStats` / `mergeGacha`：按时间顺序累计垫抽，5★ 重置计数；合并时处理同一时间多条记录（十连同名）。
  - `an2nin/trackmypulls-gacha-data` 补充了 `pool 8-13`（新旅/联动/回响）与保底 80（新手 50）。
- 凭据：分享链接中的 `recordId + playerId + serverId`，不依赖库街区 Token；链接过期同样会返回非 0 code。
- 卡池名称：`1` 角色活动、`2` 武器活动、`3` 常驻角色、`4` 常驻武器、`5` 新手、`6` 新手自选、`7` 感恩自选（8-13 可按需扩展）。

### 2.5 取数、分页、去重与本地存储方案

- 授权输入：米游社三游戏粘贴「抽卡记录分享链接」（含 `authkey`）；鸣潮粘贴游戏内唤取记录链接（含 `record_id/player_id/svr_id`）。
- 解析：同时支持 Query 与 Hash 中的参数（鸣潮链接参数在 `#/record?...`）；米游社按 `game_biz` 校验用户选择的游戏是否一致；`authkey` 若包含未编码的 `=` 先做 URL 编码。
- 翻页：每池 `page=1, size=20, end_id=0`；响应列表为空或不满 20 停止；用 `id`（或鸣潮按时间/复合键）去重后合并；单页间隔 300ms，每 10 页额外 1s；`retcode -110`（访问频繁）等待 2s 重试最多 2 次，仍失败则保留已拉取数据并提示稍后重试。
- 鉴权失败：`retcode -101/-100` 或 `authkey timeout` → **AuthKeyExpired**，明确提示「authkey 已过期，请在游戏内重新打开抽卡记录并复制新的分享链接」；未输入链接 → 显示输入引导而不是空面板。
- 本地存储：`gacha/{gameKey}-{uid}.json`（Android 为 `FilesDir/gacha`），内容 `{game, uid, updatedAt, records[]}`；不保存 authkey，不写日志。记录按时间/ID 排序；文件写入使用临时文件替换，避免损坏。
- 去重：米游社/星铁/绝区零按 `id` 唯一；鸣潮无 id，按 `(time, resourceId, name, qualityLevel, resourceType)` 组合键 + 出现次数做计数合并。
- 统计口径：
  - 各卡池：总抽数、最高稀有度数量（原神/星铁 5★、绝区零 S、鸣潮 5★）、4★数量、当前垫抽（距最近一次最高稀有度的抽数，无记录为 0）、硬保底数、综合出金率（最高稀有度数 / 总抽数）、平均出金抽数（总抽数 / 最高稀有度数，向下保留 1 位小数）。
  - 出金记录：每次最高稀有度的名称、时间、所在卡池、`该次出金消耗抽数`（从上一金之后到本次的抽数），最新在前。
  - 不猜测 UP/歪：没有可靠的各期 UP 名单，避免误判；只展示客观抽数与出金。

## 3. 活动到期预警（设计依据）

- 只使用接口返回的 `EndTimestamp`（Unix 秒，统一按服务端给出的起止时间），不使用本地日历推算。
- 档位：已结束（≤0）、当天结束、剩余 ≤1 天、剩余 ≤3 天、普通（>3 天）、无结束时间（`EndTimestamp<=0`，明确标注「未提供结束时间」，不猜）。
- 可筛选「即将结束」（当天 / ≤1 天 / ≤3 天），总览活动区按紧迫度升序排列并显示应用内提醒条；不申请通知权限、不跑后台任务。若未来要系统通知：Android 13+ 需 `POST_NOTIFICATIONS` 运行时权限，后台定时需 WorkManager（最小周期约 15 分钟，省电模式可能延迟）或 AlarmManager（需精确闹钟权限），并需处理开机恢复与电池优化白名单，属于第二阶段可选项。
