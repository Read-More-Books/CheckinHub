# Android 端游戏内基本信息接口调研

> 目标：回答「不用进游戏，各平台各游戏到底能拿到什么」。
> 结论均来自 2026-12-23 的真实账号实测（桌面端 `dist/data` 的加密凭据解密后只读探测）与可查开源实现；没有证据的接口明确标注「不可得 / 未验证」，不做猜测。
> 实测只读取数据，不提交签到/领奖等写操作；文中不包含任何 Cookie、Token、UID 以外的隐私值。

## 0. 结论先行

| 平台 | 游戏 | 能真实拿到的数据 | 结论 |
| --- | --- | --- | --- |
| 米游社 | 原神 | 原粹树脂、洞天宝钱、每日委托、周本减半剩余、探索派遣（便笺）；活动日历、深境螺旋/幻想真境剧诗状态 | 支持；便笺可能返回 `retcode 1034`（验证系统阻挡），需在米游社 App 完成验证 |
| 米游社 | 崩坏：星穹铁道 | 开拓力、后备开拓力、每日实训、模拟宇宙积分、差分宇宙积分、历战余响剩余、探索派遣（便笺）；活动/挑战进度（活动日历） | 支持，实测可用 |
| 米游社 | 绝区零 | 电量、每日活跃度、周常任务、刮刮乐、录像店经营、零号空洞悬赏、调查点数、丽都城募（便笺）；活动进度（活动日历） | 支持；便笺实测返回 `retcode 10035`（安全验证），活动日历可用 |
| 米游社 | 崩坏3 | 体力、每日训练、往世乐土、超弦空间、记忆战场、万象虚境（便笺） | 支持，实测可用；未找到活动日历接口 |
| 米游社 | 未定事件簿 | 仅游戏内抽卡记录查询（`common/nxx_self_query/api/*`，需 authkey）；无体力/日常/活动接口证据 | 游戏内资源/日常不可得（二次核实，见 §7.1） |
| 米游社 | 崩坏学园2 | 仅 `/game_record/app/bh2/api/index` 的角色/登录天数/展示柜数据；`/note`、`/dailyNote` 均 404 | 游戏内资源/日常不可得（二次核实，见 §7.2） |
| 米游社 | 星布谷地 | `role/basicInfo`、`index`、`event/hyg_ledger/month_info`（等级、累计登录天数、星球树等级、图鉴/居民/月账单等基础资料） | 仅基础资料；`/note` 在旧/新域名均 404，开源插件明确标注「预留 Mock / 官方未开放」，无体力/日常/活动接口 |
| 库街区 | 鸣潮 | 结晶波片/存储、日活跃度、周本、深塔/海墟、通行证等（`/gamer/widget/game3/refresh` 完整布局 `type=1&sizeType=2`，`getData` 兜底）；活动与卡池日历（wiki，无需登录） | 支持；个人数据依赖有效 Token；实测旧 Token 已 `code 220` 过期，wiki 日历实测可用 |
| 库街区 | 战双帕弥什 | 血清（`/gamer/widget/game2/getData`，表单 `gameId=2&type=2&serverId&roleId`）；返回 `data.actionData.cur/total/refreshTimeStamp/value` 与 `data.serverTime` | 支持血清（`Yunzai-Kuro-Plugin` 证据明确，已接入总览；实测账号 Token 过期返回 220）；未找到战双日常/活动接口 |
| 森空岛 | 明日方舟 | 理智、每日任务、每周任务、剿灭作战、公开招募、保全派驻奖励（`player/info`）；**活动关卡进度**（同接口 `data.activity[]` + `data.activityInfoMap`） | 支持，实测可用；已接入活动/插曲进度（见 §7.3） |
| 森空岛 | 明日方舟：终末地 | 理智、每日任务激活度、每周任务、通行证等级；**活动进度**：蚀像寻遗（`seekSuspicion`）、战争回响（`warEchoes`）、凶行揭明（`indieHard`）（`endfield/card/detail`） | 支持，实测可用；已接入活动进度；无通用活动日历/开拓日志接口（见 §7.4） |
| 网易大神 | 阴阳师 | 已绑定阴阳师角色、大神福利任务进度（每日启动、每周启动 3/5/7 天、累计启动 100/200 天等）与领取状态 | 仅「大神福利任务」；无游戏内体力/日常/活动/周本接口证据（二次核实，见 §7.5） |

---

## 1. 米游社

### 1.1 通用鉴权（便笺 / 游戏记录 / 活动日历）

- 域名：`https://api-takumi-record.mihoyo.com`（国服）。
- 凭据：登录后保存的 Cookie。实测需要 `ltoken_v2`、`ltuid_v2`（或 `account_id_v2`）、`account_mid_v2`/`ltmid_v2`；`stoken` 用于在缺失 `ltoken_v2/cookie_token_v2` 时换票补齐。现有 `MiHoYoAdapter.EnsureCookieAsync` 已自动补齐。
- 签名请求头（`genshin.py` `utility/ds.py` `get_ds_headers` / `constants.py` `DS_SALT`）：
  - `x-rpc-app_version: 2.11.1`
  - `x-rpc-client_type: 5`
  - `DS = md5("salt=xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs&t={unix秒}&r={100001..200000}&b={body}&q={按 key 排序的 query}")` 的 `t,r,hash` 形式（`b` 和 `q` 不能二次 URL 编码；GET 时 `b` 为空）。
  - 另带 `x-rpc-device_id` / `x-rpc-device_fp` / `Cookie` / `UA` / `Referer: https://act.mihoyo.com/`。
- 参考实现：`thesadru/genshin.py` 的 `genshin/client/components/chronicle/{genshin,starrail,zzz,honkai}.py`、`genshin/utility/ds.py`、`genshin/constants.py`；`Womsxd/MihoyoBBSTools/setting.py` 同样使用 `xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs`。

### 1.2 原神

- 便笺：`GET /game_record/app/genshin/api/dailyNote?lang=zh-cn&role_id={uid}&server={region}`。
- 返回字段（`genshin/models/genshin/chronicle/notes.py` 与实测/开源一致）：
  - `current_resin` / `max_resin` / `resin_recovery_time`（秒）
  - `current_home_coin` / `max_home_coin` / `home_coin_recovery_time`
  - `finished_task_num` / `total_task_num` / `is_extra_task_reward_received`
  - `remain_resin_discount_num` / `resin_discount_num_limit`
  - `max_expedition_num`、`expeditions[]`（`status: Ongoing/Finished`、`remained_time`）
- 活动：`POST /game_record/app/genshin/api/act_calendar`，body `{"role_id":253654859,"server":"cn_gf01"}`（DS 的 `b` 必须是实际发送的 body）。
  - 返回 `data.act_list[]`：`name / desc / status / is_finished / start_timestamp / end_timestamp / countdown_seconds`，部分包含 `double_detail{total,left}`、`explore_detail{explore_percent,is_finished}`。
  - 返回 `data.fixed_act_list[]`：`name / is_finished / end_timestamp / countdown_seconds`（深境螺旋、幻想真境剧诗等）。
- 实测（2026-12-23）：
  - `dailyNote` 返回 `retcode 1034`，`data:null`（换随机 device_id/fp、换 UA、换 2.11.1/2.70.1/2.106.2 版本均相同）；Snap Hutao 文档说明 1034 为「实时便笺功能被米游社验证系统阻挡」，需用户在米游社 App 打开实时便笺完成验证。
  - `act_calendar` 返回 `retcode 0`，实测拿到进行中活动与深渊/剧诗状态。
- 刷新/风控：无官方频率说明；该接口是验证码风控高发区，客户端应缓存 ≥10 分钟、同一账号串行、遇到 1034 立即停止自动重试并提示手动验证。

### 1.3 崩坏：星穹铁道

- 便笺：`GET /game_record/app/hkrpg/api/note?lang=zh-cn&role_id={uid}&server={region}`。
- 返回字段（实测 + `genshin/models/starrail/chronicle/notes.py`）：
  - `current_stamina` / `max_stamina` / `stamina_recover_time` / `stamina_full_ts`
  - `current_reserve_stamina` / `is_reserve_stamina_full`
  - `current_train_score` / `max_train_score`
  - `current_rogue_score` / `max_rogue_score`
  - `rogue_tourn_weekly_cur` / `rogue_tourn_weekly_max` / `rogue_tourn_weekly_unlocked`
  - `weekly_cocoon_cnt` / `weekly_cocoon_limit`
  - `accepted_epedition_num` / `total_expedition_num` / `expeditions[]`
- 活动日历：`GET /game_record/app/hkrpg/api/get_act_calender?lang=zh-cn&role_id={uid}&server={region}`（接口拼写就是 `get_act_calender`）。
  - `data.act_list[]`：`name / act_type / act_status / current_progress / total_progress / all_finished / time_info{start_ts,end_ts}`；`ActivityTypeSign` 表示签到活动，`ActivityTypeDouble` 表示双倍活动。
  - `data.challenge_list[]`：`name_mi18n / challenge_type / current_progress / total_progress / status / time_info`。
  - `data.avatar_card_pool_list[]` / `equip_card_pool_list[]` 为卡池信息（本阶段未放到总览）。
- 实测：便笺与活动日历均 `retcode 0`；便笺返回 75/300 开拓力、每日实训 500/500、模拟宇宙 0/18000、历战余响剩余 0/3 等真实数据。

### 1.4 绝区零

- 便笺：`GET /event/game_record_zzz/api/zzz/note?lang=zh-cn&role_id={uid}&server={region}`（注意路径是 `/event/game_record_zzz/api/zzz/`，不是 `/game_record/app/`）。
- 返回字段（`genshin/models/zzz/chronicle/notes.py`）：
  - `energy{current,max,restore}`（电量；模型里字段可能包在 `progress` 下，解析时两者都兼容）
  - `vitality{current,max}`（每日活跃度）
  - `weekly_task{cur_point,max_point,refresh_time}`
  - `card_sign`（`CardSignDone` / `CardSignNotDone`）
  - `vhs_sale.sale_state`（`SaleStateDone/Doing/No`）
  - `hollow_zero.bounty_commission{num,total,refresh_time}`、`hollow_zero.survey_points{num,total,is_max_level}`
  - `member_card{is_open,exp_time,member_card_state}`
  - `temple_running`（本阶段未展示）
- 活动日历：`GET /event/game_record_zzz/api/zzz/activity_calendar?region={region}&uid={uid}`（参数用 `uid/region`）。
  - `data.activity_list[]`：`activity_id / state(STATE_IN_PROGRESS|STATE_COMPLETED|STATE_NOT_START) / name / monochrome_cnt / monochrome_got_cnt / start_ts / end_ts / left_end_ts`。
- 实测：
  - 便笺返回 `retcode 10035`（`genshin.py` `GEETEST_RETCODES` 包含 10035，即触发极验/安全验证），换设备指纹/版本/UA 一致；需在米游社 App 完成验证后重试。
  - 活动日历 `retcode 0`，返回 3 个进行中活动及可得菲林数。
- 说明：本阶段绝区零便笺字段解析依据开源模型实现，因当前测试账号被 10035 拦截未能逐字段实测；活动日历已实测。

### 1.5 崩坏3

- 便笺：`GET /game_record/app/honkai3rd/api/note?lang=zh-cn&role_id={uid}&server={region}`（`genshin.py` `honkai.py` `get_honkai_notes`，`models/honkai/chronicle/notes.py`）。
- 返回字段（实测）：
  - `current_stamina` / `max_stamina` / `stamina_recover_time`
  - `current_train_score` / `max_train_score`
  - `greedy_endless{cur_reward,max_reward,is_open,schedule_end}`
  - `ultra_endless{group_level,challenge_score,is_open,schedule_end}`
  - `battle_field{cur_reward,max_reward,cur_sss_reward,max_sss_reward,...}`
  - `god_war{cur_reward,max_reward,is_open,schedule_end}`
- 实测：`retcode 0`，拿到 240/240 体力、每日训练 0/600、往世乐土 0/5、超弦空间组别/得分、记忆战场 0/11、万象虚境 0/20000。
- 活动日历：`genshin.py` 没有 HI3 活动日历方法，本次也未找到可靠公开接口，故不展示活动。

### 1.6 未定事件簿 / 崩坏学园2

- `genshin.py` 的 `RECORD_URL` 只有 `genshin / hkrpg / honkai3rd / nap / hyg`，没有 `nxx`、`bh2` 的游戏记录路由；也没有对应便笺模型或方法。
- 现有米游社签到 `MiHoYoAdapter.Games` 中两者只用于 `event/luna` 签到（`nxx_cn`、`bh2_cn`），没有可用的实时便笺接口。
- 二次核实补充：未定仅有 `nxx_self_query`（authkey 换抽卡记录）；崩坏学园2仅有 `bh2/api/index`（角色/登录天数/展示柜）。两者的 `/note`、`/dailyNote` 均实测 404，详细仓库证据见 §7.1、§7.2。
- 结论：**拿不到体力/日常/活动**，总览不展示，不放空壳。

### 1.7 星布谷地

- `genshin.py` 路由：`https://api-takumi.mihoyo.com/event/game_record_hyg/api/hyg`；参数采用 `uid` + `region`（不是 `role_id` + `server`）。
- 实测：
  - `GET /role/basicInfo?uid=101712322&region=prod_gf_cn` → `retcode 0`，返回 `nickname / level / cumulative_login_days / planet_tree_level / galaxy_name / last_login_time` 等。
  - `GET /index?uid=...&region=...` → `retcode 0`，返回居民好感、图鉴进度等。
  - `GET /note?...` → 在旧域名 `api-takumi.mihoyo.com` 与新域名 `api-takumi-record.mihoyo.com` 均 **HTTP 404**；开源实现 `planet.py` 只有 `role/basicInfo` 与 `index`。
- 二次核实：`Petitopia/Planet-Plugin` 虽预留了 `HYG_NOTE_API`，但代码标记 `reserved: true` 且 `fetchAccountNote` 返回 Mock 并注明官方暂未开放；详见 §7.3。
- 结论：只能拿到基础资料，**拿不到体力/日常任务/活动进度**；总览不展示星布谷地资源卡。

---

## 2. 库街区

### 2.1 鸣潮（gameId=3）

- 个人便笺/数据：参考 `xcw520/dsh-dania-theme/lib/wuwa.js`（作者声明接口格式参考公开的 XutheringWavesUID / RoverSign 调用方式）：
  1. `POST https://api.kurobbs.com/aki/roleBox/requestToken`，表单 `serverId={serverId}&roleId={roleId}`，拿到 `data.accessToken` 作为 `b-at`。
  2. `POST https://api.kurobbs.com/gamer/widget/game3/getData`，表单 `type=2&sizeType=1&gameId=3&serverId={serverId}&roleId={roleId}`。
  3. 如果快照较旧（参考实现阈值：`snapAt > 5 分钟`），再 `POST /gamer/widget/game3/refresh` 让服务端刷新，然后用返回的新数据。
- 请求头（参考实现 `authHeaders`）：`source: ios`、`version: 3.5.0`、`devCode`、`did`、`b-at`、`token`、`User-Agent: ...KuroGameBox/3.5.0`、`Content-Type: application/x-www-form-urlencoded`。现有 H5 登录账号（`source=h5`、`version=3.0.1`）优先用 H5 头尝试，再回退到参考实现头。
- 返回字段（参考 `normalizeDaily` / `pickProgress`）：
  - `roleName`、`hasSignIn`
  - `energyData{name,cur,total,refreshTimeStamp,expireTimeStamp}`（结晶波片；6 分钟 +1，`refreshTimeStamp` 为回满时间戳）
  - `storeEnergyData`（结晶波片存储）
  - `livenessData`（日活跃度）、`weeklyData`（周本）、`weeklyRougeData`（海墟周常）、`weeklyFrameData`
  - `towerData`（逆境深塔）、`slashTowerData`（冥歌海墟）
  - `battlePassData` 数组（`[0].cur` 为等级，`[1]` 为经验进度）
- 活动与卡池日历（无需登录）：`POST https://api.kurobbs.com/wiki/core/homepage/getPage`，空表单，请求头 `source: h5`、`version: 3.5.0`、`wiki_type: 9`。
  - `data.contentJson.sideModules[]`：
    - `type=events-side` 且标题含「角色/武器活动唤取」：`content.tabs[].name` + `countDown.dateRange[0..1]`（`yyyy-MM-dd HH:mm`）。
    - `type=hot-content-side`：`content[].title` + `countDown.dateRange`（版本活动）。
- 实测（2026-12-23）：
  - 现有账号的 H5 Token 在 `mineV2` 与各请求头变体下均返回 `code 220 登录已过期，请重新登录`（Token 为 12-20 登录，已失效）；因此个人体力/日常字段本次**未能在该账号上逐字段实测**，解析依据上述开源实现。
  - wiki `getPage` 在当前网络实测 `code 200`，解析出 3 个角色卡池、3 个武器卡池、多个版本活动及起止时间。
- 刷新/风控：`getData` 是快照，`refresh` 会触发服务端刷新，参考实现限制为快照超过 5 分钟才 refresh；客户端缓存 5–10 分钟；`code 220` 按登录过期处理。

### 2.2 战双帕弥什（gameId=2）

- 二次核实找到明确开源实现：`TomyJan/Yunzai-Kuro-Plugin` 的 `getPnsWidgetData`（`model/kuroApi.js`）与 `doPnsEnergy`（`model/gameEnergy.js`）使用 `POST /gamer/widget/game2/getData`，表单 `gameId=2&type=2&serverId&roleId`，凭据为库街区 `token + devCode`，返回 `data.actionData{cur,total,refreshTimeStamp,value}` 与 `data.serverTime`；详见 §7.4。
- 实测该接口存在（真实角色返回 `code 220 登录已过期`，说明路由有效而 Token 已过期），血清已接入总览「实时资源」。
- 未找到战双每日任务/活动进度接口；`Lance0174/Better-MAS-Tools` 的 `community_activity_roles.py` 也只登记鸣潮并注明战双未确认同构字段。
- 结论：**血清可拿到并已接入；日常/活动不可得**。

---

## 3. 森空岛

### 3.1 通用签名

- 域名：`https://zonai.skland.com`；凭据为 `cred` + `token` + `dId`。
- 签名（现有 `SklandAdapter` 与 `rrrrrruaaa/SKLand-Core` 一致）：`hmac_sha256(token, path + query/body + timestamp + headerJson)` → `md5` 小写；请求头带 `cred / sign / platform=3 / timestamp / dId / vName=1.0.0`。`cred` 过期时用 `hgToken` 自动换取。
- 实测：当前账号 `cred/token` 有效（`ValidateAsync` 通过），直接签名请求成功。

### 3.2 明日方舟

- 接口：`GET /api/v1/game/player/info?uid={uid}`（`SKLand-Core` `_get_arknights_status`；`nonebot-plugin-skland` `ark_card`）。
- 返回字段（实测）：
  - `data.status.ap{current,max,lastApAddTime,completeRecoveryTime}` → 理智与回满时间（理智每 6 分钟 +1，`completeRecoveryTime` 为回满时间戳）
  - `data.status.level`、`nickname`、`mainStageProgress` 等基础信息
  - `data.routine.daily{current,total}`、`data.routine.weekly{current,total}`
  - `data.campaign.reward{current,total}`（剿灭作战）
  - `data.campaign.records[]`（历史剿灭记录）
  - `data.recruit[]`（`state=1` 已完成，`finishTs` 结束时间）
  - `data.building`（贸易站库存、制造站、无人机、训练、会客室线索；`SKLand-Core` 也解析了这些字段）
- 实测：`code 0`，返回 0/207 理智、回满时间戳、每日任务 10/10、每周任务 13/13、剿灭 1800/1800、公开招募 4/4。
- 活动进度（二次核实）：`player/info` 同响应内已有 `data.activity[]`（每个 `actId` 的 `zones[{clearedStage,totalStage}]`）与 `data.activityInfoMap[actId]{name,type,isReplicate,...}`，`gxy12345/arknights-plugin` 的 `model/activityView.js` 正是解析这两个字段；另有 `data.tower.reward`（保全派驻奖励）。已接入总览「日常与活动」，详见 §7.3。没有独立的活动起止时间/日历接口。

### 3.3 明日方舟：终末地

- 接口：`GET /web/v1/game/endfield/card/detail?roleId={roleId}&serverId={serverId}`（`SKLand-Core` `_get_endfield_status`；`nonebot-plugin-skland` `endfield_card`）。
  - 注意：该方法在 `SKLand-Core` 里还会带 `userId={credential.userId}`；但本项目账号未单独保存森空岛 userId（`account.Identity` 被明日方舟 UID 覆盖）。实测：带错误的 `userId=172493569` 返回 `403 code 10001`；省略 `userId` 或传空值返回 `code 0`。实现中省略该参数。
- 返回字段（实测 + `schemas/endfield/card.py`）：
  - `data.detail.dungeon{curStamina,maxStamina,maxTs}`（理智，字符串数字；`maxTs` 回满时间戳）
  - `data.detail.dailyMission{dailyActivation,maxDailyActivation}`
  - `data.detail.weeklyMission{score,total}`
  - `data.detail.bpSystem{curLevel,maxLevel}`
  - `data.detail.base{level,worldLevel,name,...}`（以及 `chars/weapon/domain` 等，本阶段不使用）
- 实测：`code 0`，返回 86/360 理智、每日任务 100/100、每周任务 10/10、通行证 60/60。
- 活动进度（二次核实）：同一响应内 `data.detail.seekSuspicion{count,total}`（蚀像寻遗）、`warEchoes.seasons[].weeks[]{stars,startTs,endTs,dungeonGroups[]}`（战争回响）、`indieHard.indieHardGroups[].dungeonGroups[].dungeons[]{isPass}`（凶行揭明）；已接入总览「日常与活动」。通用活动日历 / 官方「开拓日志」未找到公开接口，详见 §7.4。

---

## 4. 网易大神（阴阳师）

- 可用网页接口（现有 `NeteaseAdapter` 与 `Asora1/YYS-Dashen-daily` 一致）：
  - `POST https://inf.ds.163.com/v1/web/role-web/list/getRoleBindingList`，body `{}` → 绑定角色列表（`appKey=g37` 即阴阳师：`roleId / server / serverName / nick / level`）。
  - `POST https://inf.ds.163.com/v1/web/welfare/reward-bag/app-reward-bag-list`，body `{"appKey":"g37","roleId":"...","server":"..."}` → `result.rewardBags[]`。
    - 每个礼包：`title / completed / hasApplay / rewardBagPeriodLimitType(DAY|WEEK|MONTH|ONCE) / taskResults[]{desc,actual,target,state}`。
  - `POST https://inf-act.ds.163.com/v1/act-web/module/common/actInfo` 与 `taskInfo`：可拿到阴阳师福利活动模块与任务（会员日/周/月礼包），本次未纳入总览（属于会员礼包，不是游戏内玩法）。
- 会话：Cookie 含 `GL-XSRF-TOKEN`、`GOD_UUID`；请求头 `GL-ClientType: 60`、`GL-Uid`、`GL-X-XSRF-TOKEN`、`GL-CheckSum = SHA1(原始 body + XSRF) 小写 hex`。会话过期 `code 873` 时调用 `/v1/web/base/login`（body `{}`）轮换后重试，实测成功恢复。
- 实测（2026-12-23）：
  - 会话刷新成功；绑定角色 1 个（阴阳师，服务器「今时月」）。
  - 福利列表 6 项：
    - 每日通过大神启动游戏 1/1（已领取）
    - 每周使用大神启动游戏 3 天 3/3（已完成 · 待领取）
    - 每周使用大神启动游戏 5 天 3/5、7 天 3/7（进行中）
    - 累计通过大神启动游戏 100 天 100/100、200 天 200/200（已完成 · 待领取）
- 不可得（二次核实）：
  - 已额外排查 `Free-swallow1/dsh-onmyoji-guide`（仅攻略 feed/扫码）、`nguaduot/yys-cbg-bench` / `Nukepayload2/LinqToOnmyoji`（藏宝阁挂牌数据）、`gty19950420/OnmyojiDataManager`（寮成员离线统计）及多个 Auto.js/OCR 代肝项目（模拟器截图点击，无 HTTP 接口）；均未提供当前角色的实时体力/日常/活动接口。
  - 网易大神 App 内「背包查询 / 背包快照 Hub」工具可查金币/体力/勾玉/符咒，但属于 App 私有能力，GitHub 未找到公开可复用接口或签名实现，无法在第三方客户端复现，故不实现。详见 §7.5。
  - 因此总览中网易大神只展示「阴阳师 · 大神福利」任务进度，并在卡片内明确标注「仅网易大神福利任务，不含游戏内体力 / 日常 / 活动」。

---

## 5. 刷新限制与风控要求汇总

| 平台 | 凭据 | 实测风控/过期 | 客户端策略 |
| --- | --- | --- | --- |
| 米游社 | Cookie（`ltoken_v2`、`ltuid_v2`、`account_mid_v2`、`cookie_token_v2`；`stoken` 换票） | 原神便笺 `1034`、绝区零便笺 `10035`（极验/验证系统）；星铁/崩坏3 正常 | 缓存 ≥10 分钟；同账号串行 + 200ms 间隔；遇 1034/10035/10102 停止自动重试并给出验证文案 |
| 库街区 | `token`（H5 或 App）、`devCode`、`did`、可选 `b-at` | 鸣潮/战双旧 Token 均 `code 220`；wiki 无需登录 | Token 过期提示重新登录；鸣潮优先 `game3/refresh`（`type=1&sizeType=2` 完整布局），失败退回 `getData`；战双 `game2/getData`（`gameId=2&type=2`）；缓存 10 分钟 |
| 森空岛 | `cred`、`token`、`dId`（`hgToken` 自动续期） | 本次无风控；`userId` 错误会导致终末地 `403 code 10001` | 同账号串行 + 250ms 间隔；签名失败按认证过期/重试处理；缓存 10 分钟 |
| 网易大神 | Cookie（`GL-XSRF-TOKEN`、`GOD_UUID`）+ `cst` | 会话 `code 873`，可 `/v1/web/base/login` 恢复 | 仅只读福利查询；缓存 10–15 分钟；不自动重试写操作 |

> 官方均未公开这些非开放接口的 SLA/频率上限；以上策略为保守的客户端侧限频，目的是降低触发验证码与账号风控的概率，不代表官方承诺。

---

## 6. 开源参考清单

- `thesadru/genshin.py`：`genshin/client/routes.py`、`genshin/client/components/chronicle/{genshin,starrail,zzz,honkai,planet}.py`、`genshin/models/{genshin,starrail,zzz,honkai}/chronicle/notes.py`、`genshin/models/genshin/chronicle/act_calendar.py`、`genshin/models/starrail/chronicle/events.py`、`genshin/utility/ds.py`、`genshin/constants.py`。
- `Womsxd/MihoyoBBSTools`：`setting.py`（盐值）、`gamecheckin.py`（luna 签到）、`login.py`（stoken 换票）。
- `SnapHutao/Snap.Hutao` 文档：`snaphutaorp.org/zh/advanced/exceptions`（1034 = 实时便笺被验证系统阻挡；无感验证/手动验证说明）。
- `rrrrrruaaa/SKLand-Core`：`src/skland_core/client.py`（`/api/v1/game/player/info`、`/web/v1/game/endfield/card/detail`、签名与字段解析）。
- `FrostN0v0/nonebot-plugin-skland`：`nonebot_plugin_skland/api/request.py`（`ark_card`、`endfield_card`）、`schemas/endfield/card.py`（终末地角色卡字段）。
- `xcw520/dsh-dania-theme`：`lib/wuwa.js`（`/aki/roleBox/requestToken`、`/gamer/widget/game3/getData|refresh`、`/wiki/core/homepage/getPage`、`normalizeDaily`）。
- `Night-stars-1/Kuro-Sign`、`mxyooR/Kuro-autosignin`：库街区签到仅支持 `gameId=2/3` 签到，无体力接口。
- `Asora1/YYS-Dashen-daily`：`yys_daily.py`（大神福利接口路径、`inf-act.ds.163.com` 任务接口、会话恢复、`GL-CheckSum` 规则）。

### 6.1 二次核实新增参考项目

- `TomyJan/Yunzai-Kuro-Plugin`：`model/kuroApi.js`（`getPnsWidgetData` / `getMcWidgetData`）、`model/gameEnergy.js`（`doPnsEnergy` 战双血清查询、`actionData.refreshTimeStamp/value`、`serverTime` 校正）、`README.md`（#战双体力 / #血清）。
- `Lance0174/Better-MAS-Tools`：`app/tools/kuro.py`（`/gamer/widget/game3/refresh` `type=1&sizeType=2` 完整便笺布局、`PGR widget actionData` 注释）、`app/tools/community_activity_parser.py`（终末地 `seekSuspicion`「蚀像寻遗」、方舟 `tower.reward`）、`app/tools/community_activity_roles.py`（库街区仅登记鸣潮）、`tests/test_kuro_waves.py`。
- `CM-Edelweiss/WutheringWavesUID`：`WutheringWavesUID/utils/api/api.py`（`MR_REFRESH_URL = https://api.kurobbs.com/gamer/widget/game3/refresh`，`MR_REFRESH_TYPE = 1`、`MR_REFRESH_SIZE_TYPE = 2`）。
- `gxy12345/arknights-plugin`：`model/sklandUser.js`（`getGamePlayerInfo` → `/api/v1/game/player/info`）、`model/activityView.js`（`normalizeActivityProgress`：`data.activity[].zones` + `data.activityInfoMap[actId]`）、`apps/activity.js`。
- `AUTO-MAS-Project/AUTO-MAS`：`app/tools/community_activity_parser.py`（`_parse_skland_arknights` 含 `recruit.state != 2`、`tower.reward`；`_parse_skland_endfield` 含 `seekSuspicion` 蚀像寻遗）、`app/tools/community_activity_provider.py`（只登记 Genshin/HSR/ZZZ/明日方舟/终末地）。
- `ProbiusOfficial/Skland_API`：`(原始文件)数据解读.md`（`player/info` 的 `activity`/`activityInfoMap`/`tower` 字段说明）。
- `Petitopia/Planet-Plugin`：`dist/lib/mysapi/api.js`（`HYG_NOTE_API = https://api-takumi-record.mihoyo.com/event/game_record_hyg/api/hyg/note`）、`dist/lib/mysapi/tool.js`（`noteApi` `reserved: true`）、`dist/lib/sources/adapters/miyoushe.js`（`fetchAccountNote` 返回 Mock 并注明官方暂未开放）。
- `PetitPlanet/PlanetUID`：`README.md`、`draw_card.py`（仅使用 `role/basicInfo` 与 `index` 的等级、图鉴、居民、名片等字段）。
- `l52312516-cell/bh2-plugin`：`apps/lib/api.js`（`recordBase = https://api-takumi-record.mihoyo.com/game_record/app/bh2/api`，`loginDays/showcase` 均走 `/index`）。
- `link-fgfgui/totTool`：`totDaochu.py`（`common/nxx_self_query/api/{playerinfo,submenulist,gachalist}`，凭据为 URL 中的 `authkey`，仅抽卡记录）。
- `ALeafWolf/NXX-Toolbox-V2`（未定计算器，无账号数据接口）、`Free-swallow1/dsh-onmyoji-guide`（`yys_ds.py`/`tools/fetch_ds.py`：只调用 `inf.ds.163.com` 的公开攻略 feed 与扫码登录，不涉及游戏内数据）；`nguaduot/yys-cbg-bench`、`Nukepayload2/LinqToOnmyoji`（藏宝阁/账号快照分析，非实时游戏数据）。

---

## 7. 二次核实：逐项开源证据与接入结论

> 以下为针对「之前判定拿不到」的 8 个项逐项复核。每项都列出仓库、文件/关键代码、接口与凭据要求、以及能否直接接入现有适配器。

### 7.1 米游社 · 未定事件簿（Tears of Themis）

- **排查过的项目**：
  - [link-fgfgui/totTool](https://github.com/link-fgfgui/totTool)（未定抽卡记录导出）：`totDaochu.py` 第 35 行从分享链接取 `authkey`；第 38/42/52 行请求
    `https://api-takumi.mihoyo.com/common/nxx_self_query/api/{playerinfo,submenulist,gachalist}`，参数 `game_biz=nxx_cn&region=cn_prod_gf01&authkey=...`。
    - 凭据：不是 Cookie，而是米游社/游戏内生成的临时 `authkey`；`playerinfo` 只提供抽卡页面所需的基础信息，`gachalist` 才是抽卡记录。
    - 返回：抽卡记录（`gacha_type/item_id/name/rank_type/time` 等），无体力、日常、活动字段。
  - [ALeafWolf/NXX-Toolbox-V2](https://github.com/ALeafWolf/NXX-Toolbox-V2)：纯卡牌/养成计算器，无账号登录/游戏内状态查询代码。
  - [thesadru/genshin.py](https://github.com/thesadru/genshin.py)：`genshin/client/routes.py` 的游戏记录路由只有 `genshin/hkrpg/honkai3rd/nap/hyg`，无 `nxx`；`components/chronicle/` 也没有未定便笺方法。
  - 现有 `MiHoYoAdapter` 中未定仅用于 `event/luna` 签到（`game_biz=nxx_cn`），属于签到奖励，不是游戏内信息。
- **实测补充**：`GET https://api-takumi-record.mihoyo.com/game_record/app/nxx/api/note` 与 `/dailyNote` 均返回 **HTTP 404**（路由不存在）；`/game_record/app/nxx/api/index` 返回 `retcode -1`（非便笺数据）。
- **结论**：**拿不到**体力/日常/活动；只有「authkey 换抽卡记录」这一条独立链路，不适合也无需接入总览资源/活动面板。

### 7.2 米游社 · 崩坏学园2

- **排查过的项目**：[l52312516-cell/bh2-plugin](https://github.com/l52312516-cell/bh2-plugin)（崩坏学园2查询插件）。
  - `apps/lib/api.js` 第 18-30 行：
    - `recordBase = https://api-takumi-record.mihoyo.com/game_record/app/bh2/api`
    - `endpoints.loginDays = "/index"`、`endpoints.showcase = "/index"`
    - 角色区服默认 `prod_gf_cn`，`gameBiz = bh2_cn`。
  - 该插件使用 Cookie（`getCookie()`，含 `ltoken_v2/ltuid_v2` 等）走游戏记录接口，只解析 `loginDays`（累计登录天数）与 `showcase`（装备/看板/使魔/成就展示）。
  - 全仓库没有任何体力、便笺、日常任务、活动进度的请求/字段。
- **实测补充**：`GET /game_record/app/bh2/api/note`、`/dailyNote` 均 **HTTP 404**；`/game_record/app/bh2/api/index` 路由存在（未绑定该游戏角色时返回业务错误而非 404）。
- **结论**：**拿不到**体力/日常/活动；只有基础展示柜数据，不属于本次「资源/活动卡片」范围，不接入总览。

### 7.3 米游社 · 星布谷地

- **排查过的项目**：
  - [Petitopia/Planet-Plugin](https://github.com/Petitopia/Planet-Plugin)（星布谷地 Bot 插件）：
    - `dist/lib/mysapi/api.js` 第 35 行预留 `HYG_NOTE_API = https://api-takumi-record.mihoyo.com/event/game_record_hyg/api/hyg/note`。
    - `dist/lib/mysapi/tool.js` 第 100-120 行把 `note` 相关端点标记为 `reserved: true`。
    - `dist/lib/sources/adapters/miyoushe.js` 的 `fetchAccountNote` 直接返回 Mock，并写明：*「米游社星布谷地战绩/便签官方 API 暂未开放，当前为 F20 预留接口 Mock 演示」*。
  - [PetitPlanet/PlanetUID](https://github.com/PetitPlanet/PlanetUID)：`README.md` 依赖米游社插件；`draw_card.py` 只使用 `role/basicInfo`（`level/cumulative_login_days/planet_tree_level/galaxy_name` 等）和 `index`（`npc_list/codex/achievement/background`），没有体力/日常。
  - 另有 `mysapi/api.js` 的 `HYG_MONTHLY_API = https://api-takumi.mihoyo.com/event/hyg_ledger/month_info`（月账单，非当日体力/日常）。
- **实测补充**：
  - `GET https://api-takumi-record.mihoyo.com/event/game_record_hyg/api/hyg/note`（新域名，带 `role_id/server` 与 DS 签名）→ **HTTP 404**；
  - `GET https://api-takumi.mihoyo.com/event/game_record_hyg/api/hyg/note`（旧域名）→ **HTTP 404**；
  - `GET https://api-takumi.mihoyo.com/event/game_record_hyg/api/hyg/role/basicInfo?uid=&region=prod_gf_cn` 与 `/index` 均 `retcode 0`，返回等级 0、累计登录 1 天、星球树等级 2、图鉴 86/2349 等。
- **结论**：**拿不到**体力/日常/活动；只有基础资料。`HYG_NOTE_API` 是插件作者预留的未上线接口，不能接入总览资源/活动卡片。

### 7.4 库街区 · 战双帕弥什

- **关键证据**：[TomyJan/Yunzai-Kuro-Plugin](https://github.com/TomyJan/Yunzai-Kuro-Plugin)（库街区插件，README 明确列出 `#战双体力`/`#血清`）。
  - `model/kuroApi.js`：`getPnsWidgetData(kuroUid, data)` 设置 `data.gameId = 2`、`data.type = 2`，经 `getData()` 发起库街区请求；`getMcWidgetData` 对应鸣潮 `gameId=3, type=2, sizeType=1`。
  - `model/gameEnergy.js` `doPnsEnergy`：
    1. `findRoleList` 找到战双角色（返回 `serverName/roleName/roleId/serverId`）；
    2. `kuroapi.getPnsWidgetData(kuro_uid, { serverId, roleId })`；
    3. 读取 `data.actionData.value` 展示「X/Y」、用 `data.actionData.refreshTimeStamp` 展示回满时间；
    4. 用 `data.serverTime` 与本地时间差校正 `refreshTimeStamp`（差值 ≥10 分钟才校正）。
  - 请求：`POST https://api.kurobbs.com/gamer/widget/game2/getData`，`Content-Type: application/x-www-form-urlencoded`，表单 `gameId=2&type=2&serverId={serverId}&roleId={roleId}`。
  - 凭据：库街区 `token` + `devCode`（`source=android/version=2.2.1` 或现有 H5/ios 头；插件用 `devCode + token`）。返回：`code`、`data.serverTime`、`data.actionData{cur,total,refreshTimeStamp,value}`。
- **其他项目交叉验证**：
  - [Lance0174/Better-MAS-Tools](https://github.com/Lance0174/Better-MAS-Tools)：`app/tools/kuro.py` 解析函数同时兼容鸣潮 `energyData` 与战双 `actionData`（注释：*战双小组件使用同义的 data.actionData*）；但 `community_activity_roles.py` 说明「库街区目前只登记鸣潮结晶波片便笺；战双帕弥什尚未确认同构字段」，因此未在其社区活动页登记。
  - [CM-Edelweiss/WutheringWavesUID](https://github.com/CM-Edelweiss/WutheringWavesUID) 只覆盖鸣潮；同时其 `utils/api/api.py` 给出鸣潮完整便笺正确参数：`MR_REFRESH_URL=/gamer/widget/game3/refresh`、`MR_REFRESH_TYPE=1`、`MR_REFRESH_SIZE_TYPE=2`（本次同步修正了鸣潮刷新请求）。
- **实测**：`POST /gamer/widget/game2/getData`（真实战双角色，serverId=1000）返回 `HTTP 200 {"code":220,"msg":"登录已过期，请重新登录"}`——证明路由存在，但测试账号的库街区 Token 已过期（与鸣潮同一 Token），未能拿到真实血清数值。
- **接入**：**已实现**。`KuroAdapter` 新增 `FillPgrInfoAsync`：按 `game2/getData` 请求，解析 `actionData.cur/total`（缺失时解析 `value` 的 `X/Y`）、`refreshTimeStamp - serverTime` 换算回满倒计时，角色出现在总览「实时资源」卡（血清 `cur/total`）。战双的每日/活动接口未找到证据，不展示空壳。

### 7.5 森空岛 · 明日方舟活动进度

- **关键证据**：[gxy12345/arknights-plugin](https://github.com/gxy12345/arknights-plugin)。
  - `model/sklandUser.js`：`getGamePlayerInfo()` 调森空岛 `GET /api/v1/game/player/info?uid={uid}`（与现有 `SklandAdapter` 相同的 cred/token/dId 签名，无需新凭据）。
  - `model/activityView.js`：`normalizeActivityProgress(response.data)` 从 `data.activity` 取每个 `actId` 的 `zones[{clearedStage,totalStage}]`，并用 `data.activityInfoMap[actId]` 的 `id/name/type(SIDESTORY|BRANCHLINE|...)/picUrl/isReplicate` 拼活动卡；注释说明「森空岛活动关卡进度，与 APP 的游戏数据活动列表使用同一数据源」。
  - `apps/activity.js`：命令入口。
- **其他佐证**：
  - [AUTO-MAS-Project/AUTO-MAS](https://github.com/AUTO-MAS-Project/AUTO-MAS) `app/tools/community_activity_parser.py` `_parse_skland_arknights`：`recruit.state != 2` 视为已完成；并解析 `data.tower.reward.{higherItem,lowerItem}` 作为「保全派驻奖励」（原有代码 `state == 1` 已修正为 `state != 2`）。
  - [ProbiusOfficial/Skland_API](https://github.com/ProbiusOfficial/Skland_API) `(原始文件)数据解读.md` 同样记录了 `activity/activityInfoMap/tower` 字段。
- **实测（真实账号）**：`data.activity` 78 条、`activityInfoMap` 78 项；倒序最新活动包括 `星星不愿入睡 20/20`、`时间啊，向前！27/27`、`昨日海 20/20`、`月行水上 19/19`、`直到大地变成一颗酸橙 28/28` 等；`tower.reward.higherItem=10/24`、`lowerItem=20/60`。
- **接入**：**已实现**。`SklandAdapter.ParseArknightsInfo` 新增：
  - `data.activity[]` 倒序取最近 8 个非 MINISTORY（故事集）活动，聚合 `clearedStage/totalStage`，按 `type` 映射「活动/插曲」、`isReplicate` 映射「复刻活动」，放入 `snapshot.Events`；
  - `tower.reward` 放入 `Activities`（保全派驻奖励 10/24，基础 20/60）。
  - 说明：接口没有活动起止时间字段，因此只展示进度，不显示剩余时间；顺序按接口返回的最近条目倒序。

### 7.6 森空岛 · 终末地活动进度

- **排查**：
  - [FrostN0v0/nonebot-plugin-skland](https://github.com/FrostN0v0/nonebot-plugin-skland) 的 `AGENTS.md` 明确记录「不接入开拓日志活动接口」；`nonebot_plugin_skland/api/request.py` 只有 `card/detail`、`war-echoes`、`attendance` 等，没有通用活动列表端点。
  - [rrrrrruaaa/SKLand-Core](https://github.com/rrrrrruaaa/SKLand-Core) `src/skland_core/client.py` 只解析 `dungeon/dailyMission/weeklyMission/bpSystem`，未包含活动字段。
  - 微博官方「开拓日志」是独立 H5 分享页（`t.cn/AXTYtpUB`），不是 `zonai.skland.com` 的公开 JSON 接口；未找到可复用的开源实现。
- **可行数据（同 `card/detail` 响应内，无需新接口/凭据）**：
  - [AUTO-MAS-Project/AUTO-MAS](https://github.com/AUTO-MAS-Project/AUTO-MAS) `app/tools/community_activity_parser.py` `_parse_skland_endfield`：`detail.seekSuspicion.{count,total}`（200000/200000）→「蚀像寻遗」定期活动进度。
  - 实测 `detail` 还包含：
    - `warEchoes.seasons[]`：带 `name/startTs/endTs/stars` 与 `weeks[]{name,startTs,endTs,stars,dungeonGroups[]}`；实测当前赛季「警觉赛季」、当前轮换「警觉轮换Ⅱ」、6 星（按 3 个 `dungeonGroups` × 3 星 = 9 星上限，评级 B）。
    - `indieHard.indieHardGroups[].dungeonGroups[].dungeons[]`：每个关卡有 `isPass`；实测「暴君武装」下 12/16 关已通关。
    - `crisisContract=[]`（当前无危机合约数据，不展示）。
  - [FrostN0v0/nonebot-plugin-skland](https://github.com/FrostN0v0/nonebot-plugin-skland) `nonebot_plugin_skland/schemas/endfield/war_echoes.py` 给出了 `seasons/weeks/dungeonGroups` 的字段模型与评级规则，支撑解析。
- **接入**：**已实现**。`SklandAdapter.ParseEndfieldDetail` 新增：
  - 蚀像寻遗 `count/total` → Activities「蚀像寻遗」；
  - 战争回响按当前时间找进行中的赛季/轮换，`stars/(dungeonGroups*3)` → Activities「战争回响」并带轮换结束时间与评级；
  - 凶行揭明按小组汇总 `isPass` → Activities「凶行揭明」；
  - 通用活动日历/开拓日志接口无公开证据，不展示活动时间轴。

### 7.7 网易大神 · 阴阳师游戏内数据（体力/日常/活动）

- **排查过的项目**：
  - [Asora1/YYS-Dashen-daily](https://github.com/Asora1/YYS-Dashen-daily)：`yys_daily.py` 只调用
    - `inf.ds.163.com/v1/web/role-web/list/getRoleBindingList`
    - `inf.ds.163.com/v1/web/welfare/reward-bag/app-reward-bag-list`
    - `inf-act.ds.163.com/v1/act-web/module/common/actInfo` / `task/taskInfo`
    以及领奖接口；全部是「大神福利任务」，没有游戏内体力/日常/活动接口。
  - [Free-swallow1/dsh-onmyoji-guide](https://github.com/Free-swallow1/dsh-onmyoji-guide)：`tools/fetch_ds.py`、`yys_ds.py` 只调用 `inf.ds.163.com` 的公开动态/攻略 feed 与扫码登录（`base/mine/userInfo`），无游戏数据接口。
  - [nguaduot/yys-cbg-bench](https://github.com/nguaduot/yys-cbg-bench)、[Nukepayload2/LinqToOnmyoji](https://github.com/Nukepayload2/LinqToOnmyoji)：基于藏宝阁（`yys.cbg.163.com`）挂牌账号快照/导出数据分析，不是当前登录角色的实时游戏数据；且无法查询未上架账号的当前体力/日常。
  - [gty19950420/OnmyojiDataManager](https://github.com/gty19950420/OnmyojiDataManager)：阴阳师寮成员数据统计（离线/导入数据），无网易大神实时接口。
  - 其余阴阳师脚本项目（如 Auto.js / OCR 类代肝、SmartOnmyoji、OnmyojiAutoScript）都是模拟器截图/点击自动化，不提供 HTTP 数据接口。
- **为什么 App 能看而第三方拿不到**：网易大神 App 的「背包查询 / 背包快照 Hub」是 App 内专属工具，需要 App 私有签名/设备态；抓包与实现未在 GitHub 出现公开可复用代码。网页端公开能力只有福利任务与社区动态；没有找到 `inf.ds.163.com/v1/web` 下与体力/式神/日常相关的端点或参数文档。也尝试检索 `ds.163.com 阴阳师 API`、`背包查询 抓包`、`体力 日常 接口` 等关键词，无有效仓库/文件。
- **实测确认可用范围**：`getRoleBindingList` 返回绑定角色；`reward-bag-list` 返回大神福利任务 6 项（每日启动 1/1 已领取、每周 3/3 待领取、5 天 3/5、7 天 3/7、累计 100/200 天已完成待领取）。
- **结论**：**游戏内体力/日常/活动/周本确实找不到可复用接口**；总览继续只展示「阴阳师 · 大神福利」并保留来源边界说明，不伪造游戏内数据。

---

## 8. 二次核实后的实现清单

- `KuroAdapter`：
  - 新增战双帕弥什 `game2/getData` 血清查询（`FillPgrInfoAsync`）；
  - 鸣潮按 `WutheringWavesUID`/`Better-MAS-Tools` 证据改为优先用 `game3/refresh` 完整布局（`type=1&sizeType=2`），`getData` 兜底。
- `SklandAdapter`：
  - 明日方舟新增活动关卡进度（`activity/activityInfoMap`）与保全派驻奖励（`tower.reward`），并修正招募完成判定为 `state != 2`；
  - 终末地新增蚀像寻遗、战争回响、凶行揭明活动进度。
- 未接入（保持不展示/仅福利说明）：未定事件簿、崩坏学园2、星布谷地体力/日常、战双日常/活动、森空岛通用活动日历/开拓日志、阴阳师游戏内数据。
- 总览页复用既有「实时资源 / 日常与活动」面板组件，无需改导航/主题，新增快照会自动渲染。

---

## 9. 复核进度 Checkpoint（可断点续查）

> 记录每项核实/接入状态，若后续运行中断可从此处继续；详细证据见 §7。

- [x] 1. 米游社 · 未定事件簿：已核实（仅 `nxx_self_query` 抽卡记录，`/note` 404）→ 不接入，证据 §7.1
- [x] 2. 米游社 · 崩坏学园2：已核实（仅 `bh2/api/index` 展示柜，`/note` 404）→ 不接入，证据 §7.2
- [x] 3. 米游社 · 星布谷地：已核实（仅 `basicInfo/index`，`note` 为预留 Mock 且实测 404）→ 不接入，证据 §7.3
- [x] 4. 库街区 · 战双帕弥什：已核实并接入血清（`game2/getData`），日常/活动无证据；证据 §7.4
- [x] 5. 森空岛 · 明日方舟活动进度：已核实并接入（`activity/activityInfoMap` + `tower.reward`）；证据 §7.5
- [x] 6. 森空岛 · 终末地活动进度：已核实并接入（`seekSuspicion` / `warEchoes` / `indieHard`）；通用日历与开拓日志无公开接口，证据 §7.6
- [x] 7. 网易大神 · 阴阳师游戏内数据：已核实（仅福利任务，背包查询为 App 私有能力，无开源实现）→ 不接入，证据 §7.7
- [x] 8. 适配器实现：`KuroAdapter.cs`、`SklandAdapter.cs` 已更新
- [x] 9. 构建与 APK 校验：Core 与 Android Debug 均 0 警告 0 错误；`dist/android/CheckinHub-1.0.3.apk` 与最新 `bin/Debug/.../com.checkinhub.app-Signed.apk` SHA-256 一致

下一步：无（本轮 7 项核实与接入均已完成）。

---

## 10. 1.0.6 进度记录（2026-12-23）

### 10.1 四条反馈的根因与改法

1. **「校验超时，当前显示上次缓存的状态」**
   - 根因：`MainActivity.Checkin.cs` 的 `ValidateAccountsAsync` 使用全局 `CancellationTokenSource(6s)` 并 `foreach` 串行 `ValidateAccountAsync`，任一平台/账号超过 6 秒就整体取消，随后把所有账号 session 还原为旧值并统一提示。
   - 改法：新增 `ValidationOutcome`、`ValidateAccountForDisplayAsync`、`PerAccountValidationTimeout = 15s`；所有账号并行校验，用 `{ Account, Task }` 配对 `Task.WhenAny` 完成项；每账号完成即保存/渲染；仅超时账号还原旧 session；`_validationDetail` 写清平台、账号、环节与超时秒数，`MainActivity.Shell.cs` 的 `UpdateSlowStrip()` 优先显示明细。
   - 资源/活动与战绩取数同步改进：`GameInfoService` / `BattleRecordService` 单账号预算提高到 120 秒（覆盖用户完成极验的时间），`QueryAllAsync` 增加 `onPartial` 回调，Android 收到已返回账号立即合并并 `RenderPage()`；超时/异常文案写明平台、账号与「读取游戏内资源与活动 / 读取战绩」环节。
2. **总览显示全部游戏信息**
   - 根因：`BuildResourcePanel` / `BuildActivityPanel` / `BuildBattlePanel` / `BuildGachaPanel` 直接遍历全部 `_infoSnapshots` / `_battleSnapshots`。
   - 改法：新增 `MainActivity.DisplayScope.cs`，`IsSnapshotSelected` 按 `AccountId` 与 `Uid + RoleName` 匹配 `RoleInfo.Selected`；资源/活动/战绩/抽卡面板统一改用 `SelectedInfoSnapshots()` / `SelectedBattleSnapshots()` / `SelectedGachaGameKeys()` 过滤；无选中角色时返回空态/不显示面板；`BuildGachaPanel` 在无选中游戏时返回 null，Pages.cs 做空判断。
3. **总览顶部「选择显示游戏」入口**
   - 改法：`BuildDisplaySelectionEntry()` 插入总览 `_pulseView` 下方；点击打开 `OpenDisplayGameSelectionDialog()`，按账号/游戏分组展示 CheckBox，支持全选/全不选/取消/保存；保存即写同一份 `RoleInfo.Selected` 并 `_store.Save(_profile)`，随后 `RenderPage()`，与社区页角色勾选共用状态、双向一致。
4. **活动条目官方图标**
   - 实测结论：米游社原神 `act_calendar`、星铁 `get_act_calender`、绝区零 `activity_calendar` 均无活动图标字段（`reward_list[].icon` 是奖励物品图标，不能冒充活动图标），统一走占位；原神额外尝试 `icon`/`hard_challenge_detail.icon`。
   - 可用官方图来源：森空岛明日方舟 `activityInfoMap[actId].picUrl`；终末地 `warEchoes.seasons[].kvImage/headerImage`；库街区鸣潮 `events-side` 的 `tabs[].imgs[].img` 与 `hot-content-side` 的 `contentUrl`。
   - 改法：Core `ProgressStat` 新增 `IconUrl` 与 `InfoText.NormalizeImageUrl`（// 补 https，仅接受 http/https）；三个适配器填充可用字段；Android 新建 `Ui/ActivityIconView.cs`（20dp、3/64 安全边 + 15/64 圆角、CenterCrop、内存 + `CacheDir/activity-icons` 磁盘缓存、失败/空地址显示统一占位 `ic_calendar_check`），并接入 `BuildProgressRow` 的活动行。

### 10.2 便笺 1034 / 10035 应用内联动验证

- 完整开源证据与限制见 `docs/android-note-verification-research.md`。
- `MiHoYoAdapter` 改动：
  - 便笺/战绩请求前调用 `EnsureServerDeviceFpAsync`，通过 `/device-fp/api/getFp` 获取并持久化服务端指纹（`Meta["deviceFpServer"]=1`），失败时回退账号已有指纹；
  - 便笺请求返回 `1034/10035` 时：先复用 10 分钟内的缓存 `challenge` 重试；否则在冷却允许时走 `createVerification`（首选 `/game_record/app/card/wapi/createVerification?is_high=true`，原神带 `x-rpc-challenge_game=2` 与 `x-rpc-challenge_path`；绝区零按 loveMys 通用方式；失败兜底 `bbs-api.miyoushe.com/misc/api/createVerification?is_high=true`）→ 复用 Android 现有官方极验层 `SolveMiHoYoCaptchaAsync` → `verifyVerification` 取 `data.challenge` → 原便笺请求带 `x-rpc-challenge` 重试一次；
  - 冷却与限流：取消/失败后 3 分钟内不重复弹；同一账号 3 分钟内最多弹一次；验证成功后 5 分钟内再次风控不立即弹；单次请求最多重试一次；重试前延迟 250ms；验证调用用信号量串行，避免重叠；
  - 降级文案明确写出「为什么需要（风控确认非异常流量）」「在应用内怎么做（刷新便笺，完成弹出的官方极验）」「哪些情况无法绕过（服务端强制官方 App 客户端环境、验证初始化/回执失败、主播多角色限制）」。

### 10.3 自动更新失败增加「用浏览器打开」

- `Platform/AutoUpdater.cs`：`UpdateInfo` / `UpdateCheckResult` 增加 `ReleaseUrl`（取 Release `html_url`，缺省拼 `releases/tag/<tag>`）；无 APK 资产时返回带 `ReleaseUrl` 的错误。
- `MainActivity.Update.cs`：下载网络错误/超时/校验失败/无 APK 资产的弹窗增加「用浏览器打开」按钮（`Intent.ActionView` 打开 APK 下载地址或 Release 页面），附一句「浏览器下载的安装包不受应用内签名校验约束，请确认来源为 CheckinHub 官方 GitHub Release」；无浏览器时 catch 并给出文字路径（手机浏览器 → GitHub Releases → 最新 APK + URL）。
- 保持 GitHub 单源，未引入多源清单。

### 10.4 构建与产物

- 版本：`1.0.6`（versionCode `8`）
- 构建：`dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug -f net10.0-android` → 0 个错误
- 产物：`dist/android/CheckinHub-1.0.6.apk`，大小 56,853,391 bytes，SHA-256 `e4bde30e34e23ceba4cb49d78870c49278d892c70b0c82856bf8bd2872be488c`（与 `bin/Debug/net10.0-android/com.checkinhub.app-Signed.apk` 一致）

---

## 11. 1.0.7 进度记录（2026-12-23）：检查更新限流与错误文案

### 11.1 1.0.5 上「检查更新过于频繁」的根因

- 排查 `Platform/AutoUpdater.cs` 与 `MainActivity.Update.cs` 后确认：**原实现没有任何本地冷却/节流代码**，也没有持久化检查间隔。
- 文案来自 `CheckAsync` 对 GitHub API HTTP 403/429 的统一映射（原第 125-126 行）。
- 实际来源：检查更新走 `https://api.github.com/repos/Read-More-Books/CheckinHub/releases/latest`（404 时回退 `.../releases?per_page=10`）。GitHub 未认证 API 按出口 IP 限制每小时约 60 次；学校/公司/运营商共享出口或其他应用共用 IP 时，用户第一次点也可能已耗尽配额；次要限流也会返回 403/429。
- 启动自动检查：`OnStartupAsync` 每次进程启动且 `auto_update` 开启就会发起一次请求，计入同一 IP 配额（仅用内存 `_startupUpdateChecked` 防止同进程重复，不持久化）；回前台此前未触发更新检查。
- 失败计入：每次真正发出请求都会计入 GitHub 配额/次要限流；此前失败后没有本地退避，下次启动/手动仍会继续请求。手动检查也没有与自动检查区分。
- 域名确认：检查版本元数据只走 `api.github.com`；下载 APK 使用 Release 资产返回的 `browser_download_url`（通常 `github.com/.../releases/download/...`，CDN 为 `objects.githubusercontent.com`）；「用浏览器打开」打开该资产地址或 `github.com/.../releases` 页面。

### 11.2 改法（1.0.7）

1. **手动检查永远放行**：`CheckForUpdatesAsync(manual: true)` 不读取本地成功间隔、失败退避、GitHub 限流截止时间；并发时仅提示「正在检查更新，请稍候…」。
2. **冷却/退避只约束自动检查（启动、回前台）**：
   - 新增 SharedPreferences 持久化键：`update_last_success_ts`、`update_last_attempt_ts`、`update_fail_count`、`update_rate_limit_until_ts`（在 `checkinhub` 偏好中）；
   - 自动成功不足 **30 分钟** → 直接静默跳过，不弹任何提示；
   - 自动检查连续失败退避：第 1 次 5 分钟、第 2 次 15 分钟、第 3 次 60 分钟、之后 3 小时；
   - GitHub 返回限流时记录 `Retry-After` / `X-RateLimit-Reset` 截止时间，自动检查在截止前静默跳过；
   - `OnResume` 新增自动检查调用（受同一套持久化门控，避免回前台暴击 GitHub）。
3. **限流等待时间明确**：`BuildHttpFailureAsync` 解析 `Retry-After`、`X-RateLimit-Reset`（缺省 60 秒），文案改为「GitHub 接口限流（HTTP 403/429），还需等待 X 分 Y 秒才能再次检查…」，并说明未登录每小时 60 次与共享出口原因，同时提供「用浏览器打开」Releases 页面。
4. **区分「连不上 GitHub」与「节流拦截」**：
   - 超时：`连不上 GitHub（api.github.com）：请求超时（15 秒）…`
   - 连接失败：`连不上 GitHub（api.github.com），请检查网络或代理后重试`
   - 限流：`GitHub 接口限流（HTTP 403/429），还需等待 …`
   - 非限流的 403：`GitHub 拒绝检查更新请求（HTTP 403）…，这不属于网络断开或限流…`
   - 5xx：`GitHub 服务暂时不可用（HTTP 5xx）…`

### 11.3 构建与产物

- 版本：`1.0.7`（versionCode `9`）
- 构建：`dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug -f net10.0-android` → 0 个错误
- 产物：`dist/android/CheckinHub-1.0.7.apk`，大小 57,163,608 bytes，SHA-256 `e8492247fdc94019631598dfd1f4176b19d539e763b4478419c00207e996a4cf`（与 `bin/Debug/net10.0-android/com.checkinhub.app-Signed.apk` 一致）

---

## 12. 1.0.8 进度记录（2026-12-23）：总览折叠/筛选/快捷入口、社区页完整视图、性能、网易超时、明日方舟理智与视觉层级

### 12.1 总览折叠 + 快捷入口 + 账号置顶 + 筛选 + 图标
- 新增 `MainActivity.Sections.cs` 与 `Ui/Hierarchy.cs`：
  - 区块统一外壳 `RegisterSection`：折叠只切换 body 可见性与箭头，**不重建整页、不触发数据刷新**；状态写入 `overview_section_collapsed_<key>`，下次进入自动恢复；社区页 key 单独按社区区分。
  - 总览顺序：页头 → 模块快捷入口 → 账号 → 今日日签 → 选择显示游戏 → 实时资源 → 日常与活动 → 提醒提示 → 深渊与战绩 → 抽卡分析 → 签到结果。
  - 快捷入口横向滚动 chips 指向实际存在的区块；点击自动展开已折叠区块并平滑滚动定位。
  - 账号面板移至内容最上方。
  - 「日常与活动」筛选：全部 / 即将结束 N / 每个有活动的游戏各一项；筛选状态按总览/社区页分别保存（`_activitySoonFilters` / `_activityGameFilters`），点击筛选只重建该面板 body，不重建整页。
  - 图标再挖：明日方舟 `player/info.data.activityBannerList.list[].imgUrl` 按 `activityId` 映射活动封面（优先于 `picUrl`）；米游社新增 `FindActivityImage` 递归检查 `icon/poster/cover/banner/image/img/picUrl/...`、`detail/hard_challenge_detail/strategy_detail/...` 与 `strategy/panel_desc/desc` 中的图片 URL，排除奖励物品树；仍无字段的显示统一占位。
- 活动图标 View：`ActivityIconView` 磁盘缓存读取与 Bitmap 解码移出主线程（`Task.Run` 读盘，`await` 后解码），保留内存缓存、圆角 CenterCrop 与占位。

### 12.2 社区页完整内容（复用总览组件）
- `BuildResourcePanel(community, key)` / `BuildActivityPanel(community, key)` / `BuildBattlePanel(community, key)` 接收社区范围；`SelectedInfoSnapshots(community)` / `SelectedBattleSnapshots(community)` 过滤；社区页依次展示账号、实时资源、日常与活动、深渊与战绩（有数据才出现）、本社区签到结果，区块统一可折叠。
- 网易大神：资源面板跳过（无体力数据），战力面板无数据不出现；福利任务仍在日常与活动显示并保留「仅网易大神福利任务」边界说明。
- 切换社区页按缓存有效期调用 `MaybeAutoRefreshInfo` / `MaybeAutoRefreshGameRecords`，不无脑重拉。

### 12.3 总览卡顿定位与优化（优先项）
- 改前根因：
  1. `RenderPage` 每次切页/折叠/筛选都 `_pageHost.RemoveAllViews()` 重造整棵视图树（总览包含账号列表、各面板、活动图标、抽卡输入框等）并启动入场动画；折叠也走 `RenderPage()`。
  2. `ActivityIconView.LoadAsync` 的磁盘缓存读取在首次 `await` 之前同步执行，存在主线程文件 IO 风险。
  3. `AuroraBackgroundView.OnDraw` 每帧 new `Paint/LinearGradient/RadialGradient/Random`（全屏 60/120fps 持续重绘、频繁分配）。
- 改法：
  1. 折叠改为 `RegisterSection` 原地切换 `body.Visibility` + 箭头旋转，**0 次 RenderPage、0 次数据刷新**；活动筛选只重建活动面板 body。
  2. `RenderPage` 增加总览整页缓存：`ComputeOverviewSignature()` 汇总主题/账号/会话状态/快照/结果/折叠状态/筛选/分钟级时间，签名一致且非加载/签到中时直接复用缓存 `PullRefreshLayout + PageScrollView + PulseDeckView`，滚动位置与折叠状态原样保留，不再创建视图与图片请求。
  3. `ActivityIconView` 磁盘读取移入后台线程、解码不在主线程；内存缓存按 URL 命中。
  4. `AuroraBackgroundView` 缓存渐变/画笔/星屑并复用一个 Matrix，限制约 30fps；应用后台/不可见时停止动画，滚动时暂停并在停止滚动 160ms 后恢复；滚动期间不重复 Invalidate 视差。
- 可测依据（代码内已埋 logcat 打点，tag `CheckinHubPerf`）：
  - `RenderPage page=<page> reuse=0/1 elapsed=<ms>ms`
  - `SectionToggle key=<key> collapsed=<bool> elapsed=<ms>ms`
  - 改前：折叠/切回总览均走 `reuse=0` 全量重建；改后：折叠仅 WaitForLayout 级别（无重建），切回总览在签名未变时走 `reuse=1`，仅重新挂载缓存视图并更新 Pulse 状态。
  - 说明：当前执行环境没有 adb/模拟器连接，无法采集真机帧耗时；以上打点可在真机 `adb logcat -s CheckinHubPerf` 直接对比数值。

### 12.4 网易大神超时真实原因与改法
- 真实耗时探测（本机对 7 个接口实测 TTFB，2026-12-23）：
  - 配置 0.34s；登录态/通宝信息 0.16s；通宝签到状态 0.36s；角色绑定 0.16s；福利列表 1.17s；领奖 0.17s；领通宝 0.14s。
  - 结论：单个接口基线并不慢（亚秒级）；问题是**链路过长且串行**：配置 → 登录态 → 通宝状态 → 领通宝 → 角色绑定 → 福利列表 → 逐个领奖（7+N 次串行）；每请求固定 10s 超时，873 刷新还会额外叠加 login + retry；适配器内部固定 60s 总预算会吞掉尾部步骤，只报笼统「超时」。`VipInfo` 与 `VipSignInfo` 互相独立却串行，福利领奖逐个串行；配置请求每次重查（可保留但不再是瓶颈）。
- 改法：
  - 每步超时 10s → 18s，异常携带步骤名（`NeteaseStepTimeoutException`），失败文案写明「步骤『xxx』超过 18 秒未返回」。
  - 去掉适配器固定 60s 总预算，改为按步骤计时 + 外层账号预算兜底（`CheckinService.AccountTimeout` 75s → 180s，全平台统一放宽；超时文案带平台/账号）；网易福利领奖按每批 3 个并行（保留 StopRewardCodes 与结果汇总语义）。
  - 通宝信息与签到状态请求并行；873 刷新加 `SemaphoreSlim` 门控与 3 秒去重，避免并发重复刷新；Cookie 字典读写加锁。
  - 福利数据查询（`QueryGameInfoAsync`）移除固定 20s 超时，改用同一套步骤超时 + 外层 120s 预算，失败同样写清步骤。

### 12.5 明日方舟理智 0/205 与资源空值治理
- 真实原因：森空岛 `player/info.data.status.ap.current` 是**上次恢复时刻（lastApAddTime）的理智基数**，不是当前实时值；开源 `rhodes-headquarters/src/composables/status/ap.ts` 明确按 `current + floor((now-lastApAddTime)/360)`（每 6 分钟 +1）并截断到 max 计算当前值。原实现直接显示 `ap.current`，因此出现 `0/205`。另外 `data.activityBannerList.list[]` 提供活动封面 `imgUrl`。
- 修复：`ParseArknightsInfo` 按 `current + (now-lastApAddTime)/360` 计算并封顶 max；`completeRecoveryTime` 缺失/过期时按剩余点数推算；细节写清数据来源；活动封面用 `activityBannerList` → `picUrl` 回退。
- 全平台资源可空化：`ResourceStat.Current/Max` 改为 `int?`；米游社原神/星铁/绝区零、库街区战双/鸣潮、森空岛明日方舟/终末地在字段缺失时不再默认 0，而是 `null` + `Detail` 原因；界面显示 `—` / 「未读取到当前数值」并展示原因；后台体力提醒跳过空值，不把未读取当 0；进度条与数值仅在读写完整时展示。
- 资源区分度：新增 `ResourceAccent(snapshot)`，按游戏主题/官方便签色区分（原神/明日方舟琥珀、星铁/绝区零紫绿、鸣潮/终末地蓝青、战双珊瑚红），满值时统一用 Warning 色；浅/深主题均使用现有高对比语义色。

### 12.6 视觉层级与排版统一
- 新增 `Ui/Hierarchy.cs` 统一规范：页面标题 21/弹窗 17/区块 13/分组 13.5/条目 14/正文 12/说明 11.5/元信息 10.5；说明文字用 `Text2`、元信息 `Text3`，避免低对比灰字堆叠。
- 设置分组统一 `Hierarchy.BuildGroupHeader`：图标色块 + 分组色 + 标题 + 一句话说明；`BuildSettingsGroup` 自动按分组名取图标/色/副标题（签到/刷新/提醒与权限/外观与动效/更新/数据与安全），所有设置页与刷新/提醒分组共用。
- 设置项：行高 62dp、内边距/分隔线分隔；开关/按钮/选择器等可交互项与纯展示 Badge 形态分明，可交互行加 Ripple。
- 区块标题统一 `BuildSectionHeader`（图标色块 + 标题 + 计数徽标 + 动作 + 折叠箭头），总览各面板、社区页、签到结果、抽卡、战绩全部复用。
- 列表分行与截断：账号行三行（账号名 / 等宽 UID / 社区与已选游戏状态）；角色行统一三行（游戏 / 角色 / 区服+UID）；战绩标题与角色信息分行；活动头部游戏与角色分行；签到结果状态+时间、步骤/游戏、角色、说明分行；统一 `Hierarchy.Truncate` 按可用宽度单行/两行 End 省略，不缩字号。
- UID 复制：账号级 UID、角色行 UID、战绩角色 UID 支持点击/长按复制，只复制 UID 本身，Toast 显示「已复制 UID：xxx」，消费点击事件不触发行勾选/账号选择。

### 12.7 构建与产物
- 版本：`1.0.8`（versionCode `10`）
- 构建：0 个错误
- 产物：`dist/android/CheckinHub-1.0.8.apk`，大小 57,204,568 bytes，SHA-256 `67e8e2d75cdaf23ac842df13eea476f71e941bae1ce90d1f6bd9d04b9e100e80`（与 Signed APK 一致）

---

## 13. 1.0.9 修复记录（2026-12-23）

### 13.1 「选择显示游戏」保存闪退与勾选层级
- 根因排查：保存回调里直接在弹层按钮事件内同步 `CloseModal()` + 全量 `RenderPage()`，同时总览存在整页缓存与弹层退场动画（`_overlay.PostDelayed` 清理卡片），会销毁/重建仍在事件分发与动画中的视图树；且 `pending` 直接遍历写入、未对共享缓存做失效处理。账户选择弹层使用同一保存模式，存在同类风险。
- 修复：
  - 保存前先 `pending.ToList()` 快照；写入 `RoleInfo.Selected` 后 `InvalidateOverviewCache()` 清理总览缓存引用；
  - `CloseModal()` 后把 `RenderPage()` 延迟到 `_pageHost.Post` 下一帧执行，避免在弹层事件/退场动画期间重建视图；
  - 总览与账户页「选择签到游戏」两个弹层统一同一套安全保存流程；其余 `CloseModal + RenderPage` 弹层核对后不受该顺序影响。
- 勾选层级：两个选择弹层都改为「每个游戏条目一个勾选框」，移除角色/UID 行的独立勾选框，角色行只展示名称与 UID/复制入口；勾选游戏行即全选/取消该游戏全部角色，保存按角色 `Selected` 生效。
- UID 复制入口全量改为可发现形态：账号级 UID、角色级 UID、战绩角色 UID 均使用统一的 `BuildUidCopyLine` = 等宽 UID 文本（点击/长按复制）+ 明确复制图标按钮（`ic_copy`，点击复制并 Toast「已复制 UID：xxx」），复制事件被消费，不影响行勾选/展开。

### 13.2 网易大神同步失败定位与日志
- 新增逐步日志：`NeteaseAdapter.LogSink` 在 Android 端输出到 logcat（tag `CheckinHubNetease`），每个请求记录 `step=步骤 elapsed=毫秒 code=业务码/HTTP msg=错误信息`，成功/失败/超时都会记录。
- 修复一个并发会话问题：并行执行通宝信息与签到状态时，873 过期响应里的 Set-Cookie 可能覆盖刚刷新好的会话；现在过期响应不合并 Cookie，且并发 873 只刷新一次。
- 失败文案全部写明步骤 + 返回码 + 错误信息（`StepFailure`），例如「步骤『校验大神登录态』返回 code=xxx：…」「步骤『拉取阴阳师福利列表』返回 code=xxx：…」「步骤『领取阴阳师福利「xxx」』返回 code=xxx：…」；会话过期明确写 code=873 并提示重新登录。
- 网易数据查询失败在「日常与活动」区块直接展示失败行（含失败步骤/返回码与重试按钮），不再因没有活动数据被隐藏；重试按钮会给出进行中/忙碌提示并真正触发新请求。

### 13.3 网易超时提示被遮挡 / 重试无反应
- 慢网/超时提示条改为明确位于 Compact 顶栏（56dp）下方 8dp，`TranslationZ=24dp` 并 `BringToFront()`，避免被页头/顶栏压住；整条提示可点击触发重试（不再只有小字区域可点）。
- 重试逻辑：立即显示「正在重新校验登录状态，请稍候…」；校验中则取消并按 `_validationRetry` 重新发起；签到/同步进行中则提示并加入 `_retryValidationAfterRun` 队列，结束后自动发起新校验；信息失败行的重试同样给出进行中/忙碌反馈。

### 13.4 检查更新失败显示网址并支持复制
- `ShowMessageDialog` 支持网址块：失败弹窗直接显示完整 URL（等宽高对比色块），并新增「复制网址」按钮；网址文本本身点击/长按也复制并 Toast；「用浏览器打开」保留；检查失败与下载失败均生效。

### 13.5 删除抽卡分析功能
- 移除总览抽卡区块/快捷入口/布局调用、`BuildGachaPanel` 与 `FetchGachaAsync` 等 Android 代码、`SelectedGachaGameKeys`；删除 Core 抽卡模型与服务（`GachaRecord.cs`、`GachaAnalyzer.cs`、`GachaClient.cs`、`GachaRecordStore.cs`、`GachaService.cs`、`GachaShareLink.cs`）；无任何签到记录/历史数据依赖抽卡模块（已全仓检索无残留引用），启动时额外清理旧 `FilesDir/gacha` 目录。

### 13.6 构建与产物
- 版本：`1.0.9`（versionCode `11`）
- 构建：0 个错误
- 产物：`dist/android/CheckinHub-1.0.9.apk`，大小 57,151,320 bytes，SHA-256 `4a97627bc199c8c85c66223cbaee4cb52fe6950a3f4fea4f1da5a914c672bfa9`

---

## 14. 1.0.10 回归修复记录（2026-12-24）

### 14.1 区块折叠后无法展开
- 根因：1.0.8 引入的 `RegisterSection` 在原地切换 body 可见性，但 `BuildAccountsPanel`、`BuildResourcePanel`、`BuildActivityPanel`、`BuildBattlePanel`、`BuildResultsPanel` 在调用 `RegisterSection` 之后仍有 `if (IsSectionCollapsed(key)) return panel;`。当该区块上次被折叠（偏好 `overview_section_collapsed_<key>` 为 true）时，body 从未填入内容；展开后可见的 body 是空的，看起来就是「点箭头没反应/只剩标题行」。
- 改法：删除上述全部提前返回，统一改为「先注册区块（只决定初始可见性），再无条件填充 body」；`RegisterSection` 的偏好读写与箭头旋转逻辑本身未反转（`IsSectionCollapsed` 读、`SetSectionCollapsed` 写均为 `collapsed` 原值）。同时给 `BuildBattlePanel` 补齐空/加载/失败行，避免读取中直接 `return null` 留下悬空快捷入口。
- 涉及文件：`MainActivity.Accounts.cs`、`MainActivity.Info.cs`、`MainActivity.GameRecords.cs`、`MainActivity.Checkin.cs`。

### 14.2 总览整块缺失「实时资源」「日常与活动」
- 根因（三处叠加）：
  1. `BuildResourcePanel` 在无快照 / 没有勾选角色 / 无内容时 `return null`；`BuildActivityPanel` 在 `hasAny == false` 时 `return null`。取数失败、校验超时或首次尚未加载时整块直接不创建。
  2. `IsSnapshotSelected` / `SelectedBattleSnapshots` 按角色 UID/Name 匹配勾选状态，但 `GameInfoService` / `BattleRecordService` 在账号级超时或异常时生成的兜底快照 `Uid = account.Identity`、`RoleName = 账号名`，匹配不到任何角色，于是「失败快照」也被过滤掉，连带原因一起消失。
  3. 冷启动校验超时（`_validationNotice == "timeout"`）时 `OnStartupAsync` 直接 `return`，没有触发 `LoadGameInfoAsync`，资源/活动从未请求。
- 改法：
  - 只要该范围有账号，`BuildResourcePanel` / `BuildActivityPanel` 就一定创建并保留区块；过滤只影响条目。无内容时按状态显示：读取中/校验中 → 加载行；仅网易账号 → 「网易大神不提供游戏内体力 / 实时资源数据」；未勾选任何游戏 → 提示调整「选择显示游戏」；有错误 → 失败行/失败提示 + 原因 + 重试；其他 → 空状态 + 重试。
  - 失败兜底快照不再被勾选过滤掉（`IsSnapshotSelected` 对「无数据且有 Error」的快照放行；战绩同理）；任何平台的错误快照都渲染 `BuildInfoFailureRow`（游戏、角色、步骤/返回码/错误信息、重试），不再仅限网易。
  - 冷启动校验超时仍尝试后台刷新资源/活动（`LoadGameInfoAsync(force:false, silent:true)`），失败则以失败行呈现。
  - 社区页与总览共用组件后，`LoadGameInfoAsync` / `LoadBattleRecordsAsync` 的刷新完成回调由「仅总览重绘」改为「总览或社区页均重绘」（`ShouldRenderDataPanels()`），社区页下拉刷新后数据能即时更新。
- 涉及文件：`MainActivity.Info.cs`、`MainActivity.DisplayScope.cs`、`MainActivity.GameRecords.cs`、`MainActivity.cs`。

### 14.3 15 秒单账号校验预算与进行中反馈
- 根因：
  1. 单账号校验预算 15 秒，弱网下 TLS 建连 + 多接口校验（尤其森空岛设备指纹/扫码态、库街区用户+角色两步）容易超过。
  2. 网易大神 `ValidateAsync` 走 `ExchangeTicketAsync(attempts:2)` → 隐藏 WebView 加载 `g.166.net` 的 sig WASM 再请求 `/v1/web/base/login`：单次最长 25 秒、最多 2 次 + 700ms 间隔，必然超过 15 秒；且该路径不经过 `WebPostAsync`，logcat `CheckinHubNetease` 没有任何步骤日志，只表现为「校验超时」。
  3. 1.0.9 的慢网提示只弹一次静态文案；点击「重试」时 `RetryValidation` 先写提示再启动校验，但 `ValidateAccountsAsync` 初始化会立刻清空提示，看起来像没反应。
- 改法：
  - `PerAccountValidationTimeout` 15s → 35s（`ValidateAccountAsync` 同步 25s → 35s），仍按账号并行；新增递归 `ScheduleValidationProgress`：2 秒后首次、之后每 3 秒按未完成任务动态更新 `正在等待登录态校验：平台（账号）…（已等待 X 秒，单账号最长 35 秒）`，只更新状态栏/提示条，不重建整页。
  - 新增 `_keepValidationNoticeOnRetry`：点「重试」（提示条/提示条内重试/签到结束后的队列重试/校验中重试）后提示条保持显示进行中状态，不再被新一轮校验初始化清掉。
  - 网易校验改为先走轻量 Web 接口（`RoleBindingListUrl`，单步 18 秒，日志写入 `CheckinHubNetease`）；返回 200 即有效；仅明确 873 时才做一次带 12 秒上限的隐藏 WebView 签名交换刷新，并在 `NeteaseAndroidExchange` 每一步写 logcat（页面加载/安全组件/签名请求/结果）；非 873 的失败抛出 `步骤「校验大神登录态」返回 code/...`，由界面标为「校验失败」并在网易账号行显示原因，不再误判为过期或只报超时。
- 涉及文件：`MainActivity.Checkin.cs`、`MainActivity.Shell.cs`、`NeteaseAdapter.cs`、`NeteaseAndroidExchange.cs`、`MainActivity.Accounts.cs`。

### 14.4 黄色超时提示条遮挡快捷入口与抽屉
- 根因：1.0.9 把 `_slowStrip` 作为 `FrameLayout` 悬浮层加到 `_root`，固定 `TopMargin=60dp` + `TranslationZ=24` + `BringToFront()`，在 Compact 布局下正好压在页面顶部「模块快捷入口」chips 上；抽屉也是 `_root` 子视图，层级/定位互相抢占。
- 改法：`_slowStrip` 改为主列 `_mainColumn` 的 LinearLayout 布局流子视图，位于 `_appbar` 与 `_pageHost` 之间（左右 12dp、上下 6/4dp 边距）；出现时页面顺延，不覆盖任何可点击区域；`OpenDrawer()` 隐藏提示条，`CloseDrawer()` 与 `UpdateSlowStrip()` 在抽屉打开期间保持隐藏，关闭后按当前状态恢复。
- 涉及文件：`MainActivity.Shell.cs`。

### 14.5 更新下载进度、限流等待与自动检查冷却
- 根因：
  1. `AutoUpdater.DownloadAsync` 只在整数百分比变化时上报进度；当响应没有 `Content-Length` 且资产 size 为 0 时百分比恒为 0，进度条与文案停在初始状态不动。
  2. 1.0.9 下载弹层本身存在，但「关闭更新弹窗 → 立刻打开下载弹层 / 关闭失败弹窗 → 立刻重试」时，`CloseModal` 启动的遮罩淡出 `ViewPropertyAnimator` 未取消，与 `OpenModal` 的淡入动画互相覆盖，加上若下载快速失败会立即被失败弹窗替换，观感上就是弹层「一闪而过」。
  3. 取消下载只改状态栏文字；完成/校验状态不明确；「立即更新」可重复点击；限流等待超过 1 小时时格式为「N 分钟」不直观。
- 改法：
  - `DownloadAsync`：百分比变化或距上次上报 ≥250ms 即上报（总大小未知时每 250ms 刷新已下载字节），保证进度条与文案持续更新；
  - 下载弹层常驻显示 ProgressBar + 百分比 + `已下载 X / Y MB · Z%`（总大小未知时进度条转 indeterminate、百分比显示 `—` 并显示 `已下载 X MB（服务器未提供总大小）`）；100% 显示「下载完成（X / Y MB），正在校验安装包…」，校验通过后状态更新为「下载并校验完成，正在打开系统安装界面…」；取消时 Toast「已取消下载更新（已下载 X MB）」；失败保留重试弹窗（含 URL、复制、用浏览器打开）；「立即更新」点击后禁用按钮防重入；
  - `OpenModal` 打开前先 `_modalOverlay.Animate()?.Cancel()`，消除连续开关弹层的动画冲突；
  - `FormatWait` 增加小时格式；手动检查被限流时弹窗文案已包含「还需等待 X」+ 完整 Releases URL/复制/浏览器打开，自动检查仍使用持久化键 `update_last_success_ts`（成功 30 分钟内跳过）、`update_rate_limit_until_ts`（限流冷却）、`update_fail_count` + `update_last_attempt_ts`（5/15/60/180 分钟退避），手动检查永远放行且不读取冷却拦截。
- 涉及文件：`AutoUpdater.cs`、`MainActivity.Update.cs`、`MainActivity.cs`。

### 14.6 网易大神超时定位与日志说明
- 本机环境没有连接 Android 设备/模拟器，也没有 `adb`，无法读取用户真机 `logcat -s CheckinHubNetease` 的分步日志；因此不能声称已根据真机日志定位到某一步的具体 code/msg。
- 代码路径结论：1.0.9 的 `CheckinHubNetease` 日志只覆盖 `WebPostAsync`（通宝/福利），校验阶段走隐藏 WebView 的 WASM 签名交换没有日志且耗时上限 25s×2，与「校验超时 + logcat 无网易步骤」的现象一致；1.0.10 已把校验改走带日志的轻量接口并补齐 WebView 各阶段日志。用户实测若仍出现问题，执行 `adb logcat -s CheckinHubNetease` 可看到 `step=校验大神登录态 ... code=... msg=...`（以及 `刷新大神会话(签名交换)`、`[Netease] webview step=...`），据此可定位具体返回码与消息。

### 14.7 自检路径与验证方式（如实说明）
- 验证条件：本环境无 Android 设备/模拟器/adb，只能做「编译验证 + 代码路径推演」，以下均**未做真机/模拟器实测**：
  1. 冷启动：推演 `BootAsync → RenderPage → OnStartupAsync → ValidateAccountsAsync`；校验中资源/活动区块显示校验中加载行，不再整块缺失；校验超时仍触发后台资源刷新。
  2. 每个区块收起再展开：Accounts/Resource/Activity/Battle/Results 均已删除折叠提前返回、body 始终填充；`RegisterSection` 偏好读写与箭头旋转核对无反转；折叠切换写 `overview_section_collapsed_*` 并同步签名，重建后从偏好恢复。
  3. 打开左侧抽屉：提示条在主列布局流中且 `_drawerOpen` 时隐藏，`CloseDrawer` 后由 `UpdateSlowStrip` 恢复；抽屉为 `_root` 上层子视图，不受提示条影响。
  4. 下拉刷新：`RefreshFromPullAsync → ValidateAllAsync → LoadGameInfoAsync(force:true)`；社区页/总览均在数据加载与回调后重绘；失败快照显示失败行 + 重试。
  5. 切换社区页再切回总览：总览缓存仅在签名一致时复用；返回后跨分钟/数据变化会重建并从字段恢复折叠、筛选、数据；社区页读取结果保留在 `_infoSnapshots`/`_battleSnapshots` 中。
  6. 手动检查更新：`CheckForUpdatesAsync(manual:true)` 跳过自动冷却；限流弹窗显示等待时间 + URL/复制/浏览器按钮；下载进度弹层常驻百分比与已下载/总大小、取消/完成/失败状态明确。
  7. 弱网下校验超时：单账号 35 秒预算 + 每 3 秒动态进度；超时后恢复上次会话状态并显示超时提示条（写明平台、账号、预算）；点重试保留进行中提示并取消旧校验重新发起。
- 仍需真机确认的风险点：低端机首次 WebView/网络栈耗时、真实弱网下的各平台耗时分布、通知栏/系统安装界面交互、抽屉与提示条的实际像素观感、覆盖安装 1.0.9 → 1.0.10 的升级路径。

### 14.8 构建与产物
- 版本：`1.0.10`（versionCode `12`，`aapt2 dump badging` 已核对 `versionName='1.0.10'`）
- 构建：`dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug -f net10.0-android` 0 个错误（117 个既有警告）
- 产物：`dist/android/CheckinHub-1.0.10.apk`，大小 57,159,512 bytes，SHA-256 `6e217828e7cbf903afe5bbbcadc7b52f7435a2495ab758fc2f51338c9029b70d`

---

## 15. 1.0.11 卡死/闪退取证与低端机保护（2026-12-24）

> 取证限制：本轮环境仍没有连接 Android 设备 / 模拟器 / adb，没有拿到用户 1.0.10 的 logcat、tombstone 或堆栈；以下根因来自 1.0.10 代码路径审查（静态证据），不是真机复现结论。1.0.11 已加入全局异常落盘与主线程卡顿日志，下一次反馈可直接用日志确认。

### 15.1 校验完成后卡死/闪退：代码审查结论
- 直接可核对的代码事实（高风险点，按影响排序）：
  1. **校验完成后的连续整页重建**：1.0.10 的 `ValidateAccountsAsync` 每完成一个账号就调用一次 `RenderPage()`；校验完成返回 `OnStartupAsync` 后立即 `LoadGameInfoAsync`（启动时 `RenderPage()`、每个账号 partial 回调 `RenderPage()`、finally 又 `RenderPage()`），而 `LoadGameInfoAsync` 的 finally 紧接着启动 `LoadBattleRecordsAsync`（启动 `RenderPage()`、partial 回调 `RenderPage()`、finally `RenderPage()`）。同时 `ComputeOverviewSignature()` 在 `_validating / _infoLoading / _battleLoading` 时返回空串，强制禁用总览缓存复用。4 个账号在低端机上校验完成后可在几秒内触发约 8–12 次整页 `RenderPage()`（每次重建账号/角色、资源卡、活动全部条目与图标、战绩、结果面板）。
  2. **活动图标内存与解码**：`ActivityIconView` 的静态 `Dictionary<string, Bitmap?> Memory` 无上限、无内存压力清理；`BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length)` 没有 `inSampleSize`，4MB 以内的原图都按原始分辨率解码（图标实际只显示 20dp）；多个图标并发下载/解码；`OnDraw` 每次绘制都 `new Paint` / `new Path`。低端机在活动列表重建时可能出现内存峰值、GC 抖动甚至 OOM 闪退。
  3. **重建期间的动画开销**：`BuildInfoProgress` 每次重建对每根资源/活动进度条都创建 420ms `ValueAnimator`；`AuroraBackgroundView` 在低端机上也以约 30fps 持续重绘整屏（每帧 sin/cos + 星屑循环），与校验/加载争用主线程。
  4. **校验自身进度刷新**：核对 1.0.10 的每 3 秒 ticker，只调用 `UpdateStatusBar()`，没有调用 `RenderPage()`，不是整页重建来源；但 `UpdateStatusBar()` 每次都会 `UpdateAppbar()` 重建标题行，属于可优化的小开销。
  5. 校验完成回调仍在 UI 线程（`await Task.WhenAny` 回到主线程 SynchronizationContext）；1.0.10 添加的 `IsDestroyed` 保护不完整，Activity 销毁时存在继续操作旧视图的风险。
- 改法：
  - **校验期间不再重排列表**：删除「每完成一个账号 `RenderPage()`」；校验过程只更新状态文字与进度条文本（`UpdateStatusBar` / `UpdateValidationProgress`），仅在全部结束（成功/超时/离线）时重绘一次页面；重试路径也不再在取消瞬间重绘。
  - **合并数据加载重绘**：新增 `RequestDataPageRender()`（延迟合并 + 最小渲染间隔，低端机 450ms / 普通 220ms，并用版本号丢弃过期回调），用于资源/战绩的开始、partial 回调与战绩结束；资源 finally 中先同步启动战绩刷新（`skipInitialRender: true`）再统一重绘一次，避免「资源完成 + 战绩开始」连续重建；`RenderPage` 增加销毁/空引用保护。
  - **图标低端机保护**：`ActivityIconView` 改为按条数（48）与字节（12MB）双重上限的 LRU 淘汰；`TrimMemory` 低压力淘汰一半、高压力清空内存缓存；`OnLowMemory` / `OnTrimMemory` 由 Activity 回调触发；解码按目标 128px 计算 `inSampleSize`，低端机用 `RGB565`；同 URL 合并 in-flight 任务，下载/解码并发限制 3 路；磁盘读写在后台线程；`OnDraw` 复用 Paint/Path/Rect 对象。
  - **动画降级**：`ActivityManager.IsLowRamDevice` 时 `UiKit.LowEndDevice = true`：极光背景不再启动持续动画（静态帧），入场 Stagger 与进度条过渡动画关闭；校验/加载/签到繁忙或内存压力时 `AuroraBackgroundView.WorkPaused = true` 暂停极光重绘，`OnTrimMemory` 触发内存压力标记。
- 验证：编译 0 错误 + 代码路径推演；**没有真机低端机复现与日志，无法确认用户那次闪退就是上述哪一条**；需回传 1.0.11 生成的 `crash-*.txt` / `diagnostic.log` 确认。

### 15.2 取证设施（全局异常、主线程卡顿、导出入口）
- 新增 `Platform/AppDiagnostics.cs`：
  - `Init(Context)` 在 `OnCreate` 注册 `AndroidEnvironment.UnhandledExceptionRaiser`、`AppDomain.CurrentDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`；异常写入 `FilesDir/logs/crash-<yyyyMMdd-HHmmss-fff>.txt`（含堆栈、版本号、当前页面、账号数量、设备/内存信息、线程、最近日志/卡顿记录），并追加摘要到 `diagnostic.log`。不吞掉主线程崩溃（`Handled=false`），保留系统默认行为。
  - 主线程心跳：`Handler` 每 500ms 一次，心跳间隔超过 500+180ms（且前台）记录 `[Jank] 主线程阻塞约 Nms … 当前/最近操作=… 页面=… 账号=…`；`Measure(operation)` 包裹 `RenderPage` 等主线程同步操作，耗时 ≥150ms 记录 `[SlowOp]`；心跳单次日志 1 秒节流，超过 60 秒的间隔视为休眠不记录；`SetForeground` 由 `OnResume/OnPause` 维护，后台不误报。
  - 导出：`BuildExportText()` 汇总头部信息（版本/页面/账号/设备/内存/日志目录）+ 最近 3 个 `crash-*.txt` + `diagnostic.log` 尾部；`WriteExportFile()` 写到 `CacheDir/diagnostics/checkinhub-diagnostics-<时间>.txt`。
- 设置页「数据与安全」新增「诊断日志」行：
  - 「复制日志」：后台整理文本复制到剪贴板并 Toast 字符数；
  - 「导出文件」：生成文件后通过自定义 `ApkFileProvider`（新增 `/diagnostics/` 只读路径，type=text/plain）调系统分享面板发送；无分享应用时弹窗显示文件路径；导出失败提示改用复制。
- 需要用户回传的证据：**设置 → 数据与安全 → 诊断日志 → 导出文件 / 复制日志**（崩溃后重新打开应用再导出，会自动附带最近 3 份 `crash-*.txt`）。原始文件位于应用私有目录 `files/logs/`（`crash-*.txt` 与 `diagnostic.log`，含 `[Jank]` / `[SlowOp]` / `[CRASH]` 记录）。

### 15.3 校验中 / 检查更新 进行中提示增强
- 校验中：
  - 新增主列顶部的常驻校验状态条 `_validationStrip`（顶栏下方、页面之上，布局流内不遮挡）：SpinnerView + 不确定态横向 ProgressBar + 文案 `正在校验登录态 已完成/总数 · 等待：平台（账号）… · 已等待 N 秒` + 「重试」按钮；
  - 校验开始立即显示，1 秒 ticker 只更新这一行文字（不重建页面），直到成功/超时/离线才隐藏；重试期间保留并显示 `正在重新校验登录状态，请稍候… · 已等待 N 秒`；黄色超时提示条在校验进行中不重复出现，抽屉打开时让位逻辑保持不变。
- 检查更新：
  - 设置页「检查更新」按钮改为 `AuroraButton.SetLoading(true, "正在检查更新…")`：点击后按钮进入 loading（spinner + 文案）、禁用，结果返回后 `finally` 恢复；不再只闪一个 Toast；
  - 设置页重建时若 `_checkingUpdate` 仍为 true，会按进行中状态初始化按钮；并且 `CurrentVersionName()` 增加缓存，避免每次重绘都调 PackageManager。

### 15.4 构建与产物
- 版本：`1.0.11`（versionCode `13`，`aapt2 dump badging` 已核对 `versionName='1.0.11'`）
- 构建：`dotnet build src\CheckinHub.Android\CheckinHub.Android.csproj -c Debug -f net10.0-android` → 0 个错误（116 个既有警告）
- 产物：`dist/android/CheckinHub-1.0.11.apk`，大小 56,890,255 bytes，SHA-256 `ee727dc410800c6d2af7fe79c3f0c56e3bf69adc3822901d42a5c98a9b911a91`
