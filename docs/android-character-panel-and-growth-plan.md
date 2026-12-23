# Android 端角色面板与养成材料计算方案（含数据源与接口调研）

> 状态：方案定稿。**本轮只出方案与数据源调研，不改应用代码**。
> 范围：① 游戏内角色面板；② 养成材料计算。**练度评分按最新决定暂缓**，仅在 §5 保留调研结论与暂缓说明，不进入本轮实施计划。
> 关联：[android-game-info-research.md](android-game-info-research.md)、[android-game-info-design.md](android-game-info-design.md)、[android-ui-design.md](android-ui-design.md)。
> 证据口径：**A** = 现有代码/此前在线实测已确认；**B** = 开源实现或官方前端代码字段明确，但本轮未在线实测；**C** = 仅有文档/社区线索，未验证；**D** = 明确不可得或没有可靠证据。
> 本文不包含任何 Cookie、Token、UID 等隐私值。

---

## 0. 结论先行

| 能力 | 结论 |
| --- | --- |
| 角色面板 | **7 个游戏可做**：原神、崩坏：星穹铁道、绝区零（米游社）；明日方舟、明日方舟：终末地（森空岛）；鸣潮（库街区）；崩坏3 仅能做基础面板（等级/品阶/武器/圣痕，无技能天赋与词条）。**战双、阴阳师、未定、崩坏学园2、星布谷地不做**。 |
| 养成材料计算 | **首批可直接做 3 个**：原神（genshin-db，MIT）、明日方舟（ArknightsGameData，含经验表）、鸣潮（库街区官方养成计算接口）；**星铁为条件项**（StarRailRes 需先解决 AGPL-3.0 许可并补角色等级经验表）；**绝区零/终末地待数据许可与字段校验后再定**；崩坏3/战双/阴阳师等不做。 |
| 练度评分 | **暂缓**。数据上多数游戏具备等级、天赋、武器、圣遗物/遗器词条等字段，但官方没有统一标准，通用权重会误伤辅助/坦克等定位；本轮不出评分 UI、不落评分引擎，详见 §5。 |
| 最大风险 | 米游社 `1034/10035` 风控；库街区 Token 过期与 `b-at`；森空岛角色数据可能受公开设置影响；数据包许可不清晰（StarRailRes AGPL、Hakushin 缓存无 LICENSE、部分游戏数据仓库无 LICENSE）。 |

**本轮只读调研，不做任何签到/领奖/角色写入操作；不新增凭据类型，全部复用现有适配器登录态。**

---

## 1. 范围、术语与不做的事

### 1.1 术语区分

- **账号角色（现有概念）**：`RoleInfo`，指某社区账号下的一个游戏 UID/区服，用于签到与便笺；界面里已有「角色」文案（如签到结果中的 `游戏·角色`）。
- **游戏角色（本次新增）**：游戏内已拥有的可培养角色，如原神的「神里绫华」、星铁的「三月七」、方舟的「阿米娅」。本文统一称「游戏角色」，导航与页面建议命名「角色面板」以免与账号角色混淆。

### 1.2 本轮不做

- 不修改游戏内数据，不调用任何养成/突破/升级写接口；不自动领奖。
- 不做角色强度榜、伤害计算、配队推荐，不做跨游戏强度对比。
- 不做圣遗物/遗器强化模拟、抽卡规划、材料库存抵扣（没有库存接口）。
- 不做后台定时拉取角色数据；角色详情按需加载，前台缓存。
- 不接入没有可靠接口/字段证据的游戏（见 §7）。

---

## 2. 逐平台接口与凭据核实

### 2.1 总表

| 平台 | 游戏 | 角色列表 | 角色详情 | 关键接口 | 凭据 | 证据级别 |
| --- | --- | --- | --- | --- | --- | --- |
| 米游社 | 原神 | 已拥有角色、等级、好感、命座、武器概要 | 天赋等级、武器详细、圣遗物主副词条与强化次数、命座、面板属性 | `POST character/list`、`POST character/detail` | Cookie（`ltoken_v2` 等）+ DS | B |
| 米游社 | 崩坏：星穹铁道 | 已拥有角色、等级、星魂、光锥、遗器/饰品概要 | 行迹技能等级、光锥、遗器/饰品主副词条与强化次数、星魂、面板属性、忆灵 | `GET avatar/info?need_wiki=true` | 同上 | B |
| 米游社 | 绝区零 | 代理人、等级、影画、音擎、驱动盘概要 | 5 类技能 + 核心技等级、音擎、驱动盘主副词条、影画、觉醒潜能 | `GET avatar/basic`、`GET avatar/info?id_list[]=` | 同上；注意 `10035` 安全验证 | B |
| 米游社 | 崩坏3 | 女武神、星级、等级、武器、圣痕 | 无技能天赋、无圣痕词条/星级细节 | `GET characters` | 同上 | B |
| 米游社 | 未定事件簿 / 崩坏学园2 / 星布谷地 | 无角色列表 | 无 | — | — | D |
| 库街区 | 鸣潮 | 已拥有共鸣者、等级、突破、属性、武器类型 | 共鸣链、武器等级/谐振/突破、声骸（等级/品质/主副词条/合鸣）、技能等级 | `POST aki/roleBox/akiBox/roleData`、`POST aki/roleBox/akiBox/getRoleDetail` | `token` + `devCode` + `did` + `b-at`（`requestToken`） | B |
| 库街区 | 战双帕弥什 | 未找到可靠角色列表/详情接口 | — | 仅有 `gamer/widget/game2/getData`（血清） | — | D |
| 森空岛 | 明日方舟 | 干员、等级、精英化、潜能、技能等级/专精、模组 | 同 `player/info` 同一响应（`chars[]`） | `GET /api/v1/game/player/info?uid=` | `cred` + `token` + `dId` + 签名 | B（同接口 A，角色字段未逐项实测） |
| 森空岛 | 明日方舟：终末地 | 干员、等级、精英化、潜能、技能等级、4 件装备、武器 | 同 `card/detail` 同一响应（`chars[]`） | `GET /web/v1/game/endfield/card/detail?roleId=&serverId=` | 同上 | B（同接口 A，角色字段来自开源 schema） |
| 网易大神 | 阴阳师 | 无式神/御魂列表接口 | 无 | — | — | D |

### 2.2 米游社（原神 / 星铁 / 绝区零 / 崩坏3）

**通用鉴权（现有适配器已具备，A/B）**

- 域名：国服游戏记录根 `https://api-takumi-record.mihoyo.com`。
- 凭据：登录 Cookie，核心为 `ltoken_v2`、`ltuid_v2`（或 `account_id_v2`）、`account_mid_v2`/`ltmid_v2`、`cookie_token_v2`；`stoken` 可在缺失时换票补齐。现有 [`MiHoYoAdapter.EnsureCookieAsync`](../src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs) 已实现。
- 签名：`DS = md5("salt=xV8v4Qu54lUKrEYFZkJhB8cuOh9Asafs&t=...&r=...&b=...&q=...")`，现有 `Ds2(RecordSalt, body, query)` 与 `RecordHeaders` 已实现（`MiHoYoAdapter.cs` 约 1414–1441 行、2525 行）。请求头包含 `x-rpc-app_version`、`x-rpc-client_type: 5`、`x-rpc-device_id`、`x-rpc-device_fp`、`Cookie`、`Referer: https://act.mihoyo.com/`。
- **POST 注意**：`b` 必须是实际发送的 JSON 原文，顺序与空白不能改；`RecordPostAsync` 已按 `body` 原文签名。
- 风控：便笺/战绩实测出现过 `1034`、`10035`、`10102`；角色接口预计同样受验证系统影响（**未逐接口实测，标记 B，接入时先用单账号验证 retcode**）。遇到 `1034/10035` 立即停自动重试，给出「在米游社 App 完成验证」文案；`10102` 按未开启展示/权限处理。
- 隐私设置：米游社「战绩/角色详情公开」设置可能影响他人或部分接口返回；若实测返回权限错误，需要引导用户在游戏或米游社开启「角色详情展示」。此项列为 Phase 1 验证项。

#### 2.2.1 原神

- **角色列表**：`POST https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/character/list`，body 含 `role_id`、`server`（由现有 `RoleInfo.Uid/Region` 得到）。
  - 返回 `data.list[]`：`id`、`name`、`element`、`fetter`（好感）、`level`、`actived_constellation_num`、`rarity`、`image/avatar_icon`、`weapon{id,name,level,rarity,affix_level,icon}`、`weapon_type` 等。
- **角色详情**：`POST .../game_record/app/genshin/api/character/detail`，body 含 `role_id`、`server`、`character_ids: [id...]`。
  - 返回 `data.list[]`：`base{id,name,element,rarity,level,fetter,actived_constellation_num,image}`、`weapon{id,name,level,rarity,affix_level,promote_level,main_property,sub_property}`、`relics[]{id,name,pos,pos_name,rarity,level,main_property{value,times,info},sub_property_list[{value,times,info}]}`、`constellations[]{id,name,pos,effect,is_actived}`、`skills[]{skill_id,skill_type,name,level,desc,is_unlock,skill_affix_list}`、`costumes`、`base_properties/selected_properties/extra_properties/element_properties`。
  - `data.property_map` / `relic_property_options` 用于把属性 `property_type` 映射为名称与图标（genshin.py 模型有映射逻辑）。
- **证据**：`thesadru/genshin.py` `genshin/client/components/chronicle/genshin.py`（`get_genshin_characters` → `character/list`；`get_genshin_detailed_characters` → `character/detail`）与 `genshin/models/genshin/chronicle/characters.py`（`Character`、`GenshinDetailCharacter`、`DetailArtifact`、`CharacterSkill`、`Constellation` 等字段）；UIGF-org `mihoyo-api-collect` `hoyolab/user/game_account_info.md` 记录旧版 `genshin/api/character` 与通用字段。
- **缺口**：角色详情未直接给出角色突破阶段（只有等级；武器有 `promote_level`）；不能从 80 级区分「未突破/已突破」，面板与计算都需在 UI/模型上注明或仅按等级推断。

#### 2.2.2 崩坏：星穹铁道

- **角色详情（含列表）**：`GET https://api-takumi-record.mihoyo.com/game_record/app/hkrpg/api/avatar/info?role_id={uid}&server={region}&need_wiki=true&lang=zh-cn`。
  - 返回 `data.avatar_list[]`：`id`、`name`、`level`、`rank`（星魂数量）、`rarity`、`element`、`base_type`（命途）、`image/icon`、`equip`（光锥 `id,level,rank,name,rarity,icon`）、`relics[]`、`ornaments[]`（每件 `id,pos,rarity,level,name,icon,main_property{property_type,value,times,name,icon},properties[]`）、`ranks[]{id,pos,name,desc,is_unlocked}`、`skills[]{point_type,point_id,level,is_activated,is_rank_work,skill_stages[],anchor,pre_point,...}`、`properties[]`（角色面板属性）、`servant_detail`（忆灵，可能为 `servant_id=0` 的空对象）。
  - 顶层还返回 `property_info`、`equip_wiki`、`relic_wiki`、`recommend_property`（推荐词条，可仅作展示参考）。
- **证据**：`thesadru/genshin.py` `genshin/client/components/chronicle/starrail.py`（`get_starrail_characters` → `avatar/info`，payload `need_wiki=true`）及 `genshin/models/starrail/character.py`（`StarRailSimpleCharacter` / `StarRailDetailCharacter` / `DetailRelic` / `DetailSkill` / `Rank`）。
- **说明**：`simple=True` 对应他人视角时遗器无主副词条；自己账号返回完整字段（以实测为准）。次元扑满/活动角色等特殊条目需按 `id` 结合数据包过滤或标注。

#### 2.2.3 绝区零

- **角色列表**：`GET https://api-takumi-record.mihoyo.com/event/game_record_zzz/api/zzz/avatar/basic?role_id={uid}&server={region}`（注意路径是 `/event/game_record_zzz/api/zzz/`，与便笺一致）。
  - 返回 `data.avatar_list[]`：`id`、`name_mi18n`、`full_name_mi18n`、`level`、`rank`（影画数量）、`rarity`（`S`/`A`）、`element_type`、`avatar_profession`、`group_icon_path`、`hollow_icon_path`、`role_square_url`、`camp_name_mi18n`。
- **角色详情**：`GET .../zzz/avatar/info?role_id={uid}&server={region}&id_list[]={agentId}`（每个角色一次请求；genshin.py 对多角色是循环发请求）。
  - 返回 `data.avatar_list[0]`：`properties[]`、`equip[]`（驱动盘：`id,level,name,icon,rarity,main_properties[],properties[],equip_suit{suit_id,name,own,desc1,desc2},equipment_type`）、`weapon`（音擎：`id,level,name,icon,star` 即叠影 1–5、`rarity`、`properties`、`main_properties`、`talent_title/talent_content`、`avatar_profession`）、`skills[]{level,skill_type,items[{title,text}]}`（`skill_type` 0 普攻、1 特殊技、2 闪避、3 连携/终结、5 核心技、6 支援）、`ranks[]{id,name,desc,pos,is_unlocked}`、`skill_awaken`（觉醒潜能）。
- **证据**：`thesadru/genshin.py` `genshin/client/components/chronicle/zzz.py`（`get_zzz_agents` → `avatar/basic`；`get_zzz_agent_info` → `avatar/info`）及 `genshin/models/zzz/character.py`（`ZZZPartialAgent`、`ZZZFullAgent`、`ZZZDisc`、`WEngine`、`AgentSkill`、`ZZZAgentRank`）。
- **风控**：绝区零便笺实测曾返回 `10035`（极验安全验证），角色接口需同样按验证失败处理并缓存。

#### 2.2.4 崩坏3

- **女武神列表**：`GET https://api-takumi-record.mihoyo.com/game_record/app/honkai3rd/api/characters?role_id={uid}&server={region}`。
  - 返回 `data.characters[].character`：`id`、`name`、`star`（品阶）、`level`（在 `avatar` 合并字段中）、`weapon{id,name,rarity,max_rarity,icon}`、`stigmatas[]`（已装备圣痕，`id=0` 需过滤）、`fetter` 等基础字段。
- **证据**：`thesadru/genshin.py` `genshin/client/components/chronicle/honkai.py`（`get_honkai_battlesuits` → `characters`）、`genshin/models/honkai/chronicle/battlesuits.py`（`FullBattlesuit`）与 `genshin/models/honkai/battlesuit.py`（`Battlesuit`）。
- **限制**：无技能等级/天赋、无圣痕词条与星级细节；只能做基础信息面板，不进入计算与评分。

### 2.3 库街区

#### 2.3.1 鸣潮（gameId=3）

- **通用凭据**：`token`（现有 H5 登录或旧 App 登录）、`devCode`、`did`；部分接口需 `b-at`。现有 [`KuroAdapter.FillWuwaInfoAsync`](../src/CheckinHub.Core/Adapters/KuroAdapter.cs) 已实现 `POST /aki/roleBox/requestToken` 获取 `data.accessToken` 作为 `b-at`，并带 H5/App 双头兜底，可直接复用。
- **角色列表**：
  - `POST https://api.kurobbs.com/aki/roleBox/akiBox/roleData`，表单 `gameId=3&serverId={serverId}&roleId={roleId}`，Headers 带 `token`、`devCode`、`did`（必要时 `b-at`）。
  - 返回 `data.roleList[]`：`roleId`、`roleName`、`level`、`breach`（突破）、`roleIconUrl`、`rolePicUrl`、`attributeId/attributeName`、`weaponTypeId/weaponTypeName`、`acronym`、星级等；另有 `showRoleIdList` / `showToGuest` 表示展示设置。
- **角色详情**：
  - `POST https://api.kurobbs.com/aki/roleBox/akiBox/getRoleDetail`，表单 `gameId=3&serverId={serverId}&roleId={roleId}&channelId=19&countryCode=1&id={charId}`，Headers 必须带 `b-at`。
  - 返回 `data`：`role`、`level`、`chainList[]{name,order,description,iconUrl,unlocked}`（共鸣链）、`weaponData{weapon{weaponId,weaponName,weaponType,weaponStarLevel,weaponIcon,...},level,breach,resonLevel}`、`phantomData{equipPhantomList[{phantomProp{phantomPropId,name,phantomId,quality,cost,iconUrl,...},cost,quality,level,fetterDetail{groupId,name,iconUrl,num,firstDescription,secondDescription},mainProps[],subProps[]}]}`、`skillList[]{skill{id,type,name,description,iconUrl},level}`。
  - 注意：若用户关闭了角色展示或数据未刷新，`roleData` 可能为空或 `showToGuest=false`；需要给出「请在库街区个人主页开启角色展示/刷新数据」引导。
- **录取信息**：`POST /aki/roleBox/akiBox/baseData` 可拿账号基础统计（角色数 `roleNum`、活跃天数、等级等），可作为面板头部摘要。
- **证据**：[`CM-Edelweiss/WutheringWavesUID`](https://github.com/CM-Edelweiss/WutheringWavesUID) `WutheringWavesUID/utils/api/api.py`（`ROLE_DATA_URL`、`ROLE_DETAIL_URL`、`REQUEST_TOKEN`、`BASE_DATA_URL`）、`utils/api/requests.py`（`get_role_info`、`get_role_detail_info`、`get_request_token`）、`utils/api/model.py`（`Role`、`RoleDetailData`、`EquipPhantom`、`SkillData`）。
- **官方养成计算接口（额外发现，A/B）**：库街区网页版养成计算器 `https://web-static.kurobbs.com/growth-calculator/` 的打包 JS 直接调用 `https://api.kurobbs.com/aki/calculator/*`：`listRole`、`listWeapon`、`listPhantom`、`listFetter`、`ownedRole`、`roleCultivateStatus`、`batchRoleCost`、`batchWeaponCost`、`batchPhantomCost`、`refreshData`。WutheringWavesUID 的 `utils/api/api.py` 已封装同名接口（其中已拥有角色路径为 `queryOwnedRole`，官方前端为 `ownedRole`，实现前需二选一验证）。可用于 §4 的鸣潮养成计算，不必依赖第三方静态材料包。

#### 2.3.2 战双帕弥什（gameId=2）

- 现有证据仅到 `POST /gamer/widget/game2/getData`（血清等小组件数据，见 `TomyJan/Yunzai-Kuro-Plugin` `model/gameEnergy.js`、`xhw` 调研）。未找到角色列表/角色详情/养成计算的开源实现或官方页面调用证据。
- **结论**：角色面板、计算、评分都不做；保留现有血清卡片。

### 2.4 森空岛

**通用签名与凭据（现有适配器已具备，A）**

- 域名：`https://zonai.skland.com`。
- 凭据：`cred` + `token` + `dId`（+ `hgToken` 续期）。现有 [`SklandAdapter`](../src/CheckinHub.Core/Adapters/SklandAdapter.cs) 已有签名、`cred` 刷新与绑定查询；请求头 `cred`、`sign`、`platform: 3`、`timestamp`、`dId`、`vName: 1.0.0`。
- 签名：`hmac_sha256(token, path+query/body + timestamp + headerJson)` 后取 `md5` 小写（与现有适配器、`rrrrrruaaa/SKLand-Core`、`FrostN0v0/nonebot-plugin-skland` 一致）。

#### 2.4.1 明日方舟

- **接口**：`GET /api/v1/game/player/info?uid={uid}`（现有总览已用同一接口拿理智/日常/活动，A）。
- **角色字段（同一响应内）**：
  - `data.chars[]`：`charId`、`skinId`、`level`、`evolvePhase`（精英化 0–2）、`potentialRank`（潜能 0–5，显示为 +1 即 1–6）、`mainSkillLvl`（技能等级 1–7）、`skills[]{id, specializeLevel}`（专精 0–3）、`equip[]{id, level, locked}`（模组，`level` 为模组阶段）、`favorPercent`、`defaultSkillId`、`gainTime`、`defaultEquipId`。
  - `data.charInfoMap[charId]{id,name}`、`data.skins[]`、`data.equipmentInfoMap`（模组信息）、`data.assistChars[]`。
- **证据**：`FrostN0v0/nonebot-plugin-skland` `nonebot_plugin_skland/schemas/arknights/card.py`、`schemas/arknights/models/chars.py`（`Character`）、`schemas/arknights/models/base.py`（`Equip`）；`gxy12345/arknights-plugin` `model/sklandUser.js`（`game_player_info`）。
- **限制**：`chars` 是否返回取决于账号的公开/角色展示设置；若为空，需要引导在森空岛开启展示，不伪造数据。无武器/圣遗物概念，模组替代装备维度。

#### 2.4.2 明日方舟：终末地

- **接口**：`GET /web/v1/game/endfield/card/detail?roleId={roleId}&serverId={serverId}`；现有总览已实测（A）。**不要带错误 `userId`**：此前实测错误 `userId` 返回 `403 code 10001`，省略或空值可成功；实现沿用现有策略。
- **角色字段（`data.detail.chars[]`）**：
  - `id`、`charData{id,name,rarity,profession,property,weaponType,skills[],avatarSqUrl/avatarRtUrl,...}`、`level`、`evolvePhase`（精英化 0–4）、`potentialLevel`（潜能 0–5）、`userSkills{skillId:{level,unlockTs}}`（Skport 文档补充含 `maxLevel`）、`bodyEquip` / `armEquip` / `firstAccessory` / `secondAccessory`（装备：`equipData{id,name,iconUrl,rarity,type,level,mainEntry,mainEntryValue,subEntries[],suit,...}`）、`weapon{weaponData{id,name,iconUrl,rarity,type,...},level,refineLevel,breakthroughLevel}`、`ownTs`。
  - 顶层还有 `config{charSwitch,charIds}`，用于角色展示配置；若 `charSwitch` 关闭或 `charIds` 有限制，可能看不到角色，需按数据实际返回处理。
- **证据**：`FrostN0v0/nonebot-plugin-skland` `nonebot_plugin_skland/schemas/endfield/card.py`（`Character`、`BodyEquip`、`Weapon`、`EquipData`、`EndfieldCard`）；`AixLnyt/skport-api-docs` `README.md`（§取得完整游戏资料卡、§Wiki 数据库，字段说明与上限：精英化 E4、潜能 0–5、武器潜能/突破 0–5/0–4）；现有 `GameInfoService` 对同一接口的已实测解析。

### 2.5 网易大神与其他米游社游戏

- **网易大神·阴阳师**：`/v1/web/role-web/list/getRoleBindingList` 只返回绑定角色的 `roleId/server/serverName/nick/level`；福利任务接口只给奖励包。无式神列表、御魂、技能数据；App 内「背包查询」无公开可复现接口。**角色面板不可做**。
- **米游社·未定事件簿**：仅有 `common/nxx_self_query/api/*`（`authkey` 换抽卡记录），无角色培养接口。**不可做**。
- **米游社·崩坏学园2**：仅 `bh2/api/index` 展示柜/登录天数，无完整角色培养字段。**不做角色面板**（展示柜不在本轮范围）。
- **米游社·星布谷地**：`role/basicInfo`、`index` 仅星球/居民/图鉴/月账单等基础资料，无抽卡角色培养数据。**不可做**。

---

## 3. 角色面板设计

### 3.1 统一数据模型（建议放在 `CheckinHub.Core/Models/CharacterInfo.cs`）

```csharp
public enum CharacterDataState
{
    Ok,
    Partial,               // 列表成功但详情失败
    AuthExpired,
    VerificationRequired,  // 1034 / 10035
    NotPublic,             // 未开启角色展示 / 10102
    Unsupported,
    Error,
}

public sealed class CharacterSnapshot
{
    public string AccountId { get; set; } = "";
    public Community Community { get; set; }
    public string Game { get; set; } = "";
    public string GameKey { get; set; } = "";      // hk4e_cn / hkrpg_cn / nap_cn / bh3_cn / 3 / arknights / endfield
    public string RoleName { get; set; } = "";     // 账号角色名（UID 对应）
    public string Uid { get; set; } = "";
    public string Server { get; set; } = "";
    public DateTimeOffset FetchedAt { get; set; }
    public CharacterDataState State { get; set; }
    public string Error { get; set; } = "";
    public List<CharacterEntry> Characters { get; set; } = new();
}

public sealed class CharacterEntry
{
    public string Id { get; set; } = "";           // 游戏内角色 ID（字符串，兼容终末地/方舟）
    public string Name { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public int Rarity { get; set; }               // 1–5 / 1–6，按游戏映射后的大致星级；原始值另存
    public int Level { get; set; }
    public int MaxLevel { get; set; }             // 来自数据包，缺省时按游戏上限
    public string Element { get; set; } = "";     // 元素/属性/职业等
    public string PathOrClass { get; set; } = ""; // 命途/职业/武器类型
    public int Constellation { get; set; }        // 命座/星魂/影画/潜能/共鸣链数量（含义由游戏决定）
    public string ConstellationLabel { get; set; } = ""; // 命座/星魂/影画/潜能/共鸣链
    public string WeaponSummary { get; set; } = ""; // 武器/光锥/音擎/模组摘要
    public List<CharacterSkill> Skills { get; set; } = new();
    public List<CharacterEquipment> Equipment { get; set; } = new();
    public CharacterDetail? Detail { get; set; }  // 懒加载
}

public sealed class CharacterSkill
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Type { get; set; } = "";        // 普攻/战技/爆发/天赋/专精/模组等
    public int Level { get; set; }
    public int MaxLevel { get; set; }
    public string Extra { get; set; } = "";       // 专精等级、是否解锁等
}

public sealed class CharacterEquipment
{
    public string Slot { get; set; } = "";        // weapon / relic-1..5 / echo-1..5 / equip-body / module
    public string Name { get; set; } = "";
    public string IconUrl { get; set; } = "";
    public int Rarity { get; set; }
    public int Level { get; set; }
    public string MainStat { get; set; } = "";
    public List<CharacterStat> SubStats { get; set; } = new();
    public string SetName { get; set; } = "";
}
```

要求：

- 所有游戏统一成同一套模型，但**不强行同质化**：`ConstellationLabel` 区分「命座/星魂/影画/潜能/共鸣链」，`Element`、`PathOrClass` 直接显示游戏原文；没有的维度留空，UI 不显示空字段。
- 字段来源必须可追溯：`CharacterSnapshot.FetchedAt`、每个 provider 的 `Source`（接口/数据包版本）。
- 缓存文件只存上述非敏感数据；**绝不写入 Cookie/Token/b-at**。现有 `ProfileStore` 或独立 `files/data/character-cache.json` 均可，推荐独立缓存文件并按 `accountId + role.uid + gameKey` 建索引，TTL：列表 30 分钟，详情 6 小时（可按实测风控调整）。

### 3.2 服务与 Provider 职责

- 新增 `ICharacterProvider`（或扩展现有 `IGameInfoProvider` 的平行动作，避免改坏现有便笺路径）：

```csharp
public interface ICharacterProvider
{
    IReadOnlyList<string> SupportedGames { get; }
    Task<IReadOnlyList<CharacterSnapshot>> QueryCharactersAsync(
        AccountRecord account, CancellationToken ct);
    Task<CharacterDetailResult> QueryCharacterDetailAsync(
        AccountRecord account, string uid, string server, string gameKey,
        string characterId, CancellationToken ct);
}
```

- 各适配器只新增**追加式**方法（`MiHoYoAdapter` 增加 `QueryCharactersAsync/QueryCharacterDetailAsync`，`KuroAdapter` 复用现有 `FillWuwaInfoAsync` 的 `requestToken` 逻辑，`SklandAdapter` 复用签名与 `QueryBindingsAsync` 的请求封装），不改现有便笺/签到逻辑。
- 新增 `CharacterService` 负责：并发调度（同账号串行、跨账号最多 2 并发）、缓存读写、TTL、错误归一化、资源释放；`MainActivity` 只消费快照。
- 异步加载策略：
  - 进入角色页只拉**列表**（原神 `character/list`、星铁 `avatar/info`、绝区零 `avatar/basic`、崩坏3 `characters`、鸣潮 `roleData`、方舟 `player/info`、终末地 `card/detail`）。
  - 打开某个角色详情时才拉详情：原神 `character/detail`（按批次可一次带多个 id，但本轮按单角色或当前页可见角色，避免一次拉全部触发风控）、绝区零 `avatar/info`（单角色一次，必须懒加载）、鸣潮 `getRoleDetail`（必须带 `b-at`）；星铁/方舟/终末地列表响应已含完整字段，无需二次请求。
  - 同账号请求间隔：米游社 ≥ 350ms、库街区 ≥ 300ms、森空岛 ≥ 250ms；遇到风控立刻停止本账号本轮队列。
  - 图片：优先加载接口返回的官方 CDN URL，本地磁盘/内存二级缓存；加载失败显示游戏色底 + 角色首字，不阻塞布局。

### 3.3 页面形态

延续「极光日签」主题与 `UiKit` 组件，深浅双色 token 不写死色值。

#### 3.3.1 导航与入口

- 新增一级页 `AppPage.Characters`，导航文案 **「角色」**，页面标题 **「角色面板」**，副标题显示「已读取 N 个账号 · M 个角色 · 更新于 HH:mm」。
- 建议顺序：`总览 → 角色 → 米游社/库街区/森空岛/网易大神 → 签到记录 → 设置`（放在总览后，保证角色面板是第二高频入口；不新增底部 Tab，沿用现有 compact 抽屉 / rail / sidebar 三形态）。
- 不在总览/社区页塞角色列表，避免与现有两条改动线冲突；仅在角色页内闭环。角色页顶部放「养成计算」文字按钮作为计算器入口（也支持从角色详情进入）。

#### 3.3.2 角色列表页

```
角色面板
已读取 4 个账号 · 37 个角色 · 更新于 14:20            [刷新]
[全部] [原神] [星穹铁道] [绝区零] [崩坏3] [明日方舟] [终末地] [鸣潮]
──────────────────────────────────────────────────────────────
▾ 原神 · 官服 · 123456789 · 角色名              12 个角色
  ┌─────────┐ ┌─────────┐ ┌─────────┐ ...
  │ 头像     │ │ 头像     │ │ 头像     │
  │ 神里绫华 │ │ 胡桃     │ │ 雷电将军 │
  │ Lv.90 ★5 │ │ Lv.80 ★5 │ │ Lv.70 ★5 │
  │ 冰·单手剑 │ │ 火·长柄  │ │ 雷·长柄  │
  │ 命座 2   │ │ 命座 0   │ │ 命座 1   │
  └─────────┘ └─────────┘ └─────────┘
```

- 按「平台 → 游戏 → 账号角色(UID/区服)」分组折叠；顶部芯片只显示当前账号下存在的游戏，不显示不支持的游戏空壳。
- 角色卡片字段：头像、名称、等级、稀有度、元素/命途或职业、命座/星魂/影画/潜能/共鸣链徽标、武器/光锥/音擎/模组摘要（一行省略）、数据状态点。**本轮不显示评分徽标**（评分暂缓）。
- 排序：默认「稀有度→等级→名称」；提供「按等级高到低 / 名称」切换；不提供「按战力」等不存在的东西。
- 每张卡片异步加载头像；点击进入角色详情。
- 加载状态：首次进入显示 3–4 张骨架卡 + 「正在读取角色列表…」；刷新时保留旧数据，标题行转圈。
- 空态：
  - 无账号：引导去添加账号（复用现有账号弹窗）。
  - 有账号但没有支持的游戏角色：说明「当前账号下没有可读取角色的游戏（支持原神、星铁、绝区零、崩坏3、明日方舟、终末地、鸣潮）」。
- 失败态（按账号角色分组显示紧凑失败行，不占满屏）：
  - 米游社 `1034/10035`：「被米游社验证系统阻挡（retcode X），请在米游社 App 完成验证后重试」+ 重试。
  - `10102`/未公开：「该账号未开启角色详情展示，请在游戏/米游社开启」。
  - 库街区 `220`：「库街区登录已过期，请在库街区社区页重新登录」；`b-at` 获取失败但列表可用：仅隐藏详情入口并提示「角色详情暂时不可用」。
  - 森空岛：`chars` 为空时提示「未返回角色数据，请在森空岛检查角色展示/公开设置」；签名/凭据过期按现有逻辑自动刷新一次，失败提示重新登录。
  - 战双/网易大神/未定等：由于入口选择器不显示，不会出现空卡片；如用户从旧缓存访问到，显示「该游戏暂不支持角色面板」。

#### 3.3.3 角色详情页

- 全屏页（`_page` 内二级视图或 `CharacterDetail` 页面，返回键回到列表并保留滚动位置），结构：

```
[头像] 神里绫华         Lv.90 · 冰 · 单手剑 · ★5
       数据更新于 14:20 · 命座 2                    [刷新]
──────────────────────────────────────────────────────────────
[概览] [天赋] [装备] [养成]     ← 分段控件/滚动锚点（二选一，360dp 下建议分段）
──────────────────────────────────────────────────────────────
概览：面板属性（若有）、好感/命座、武器摘要、数据来源
天赋：普通攻击 Lv.10 / 神里流·倾 Lv.10 / 神里流·霜灭 Lv.10（进度条/胶囊）
装备：武器（等级/精炼/主副属性）
      圣遗物 5 件（稀有度、等级、主属性、副属性及强化次数）
      或 光锥+遗器+饰品 / 音擎+驱动盘 / 声骸 / 模组+装备
养成：当前等级/天赋快照 + [计算到目标等级/天赋] 主按钮
```

- 重展示、轻表格：360dp 下每个装备一行卡片，副词条用 2 列小字；长描述不展示（面板不需要技能全文，避免臃肿），需要时折叠「查看技能说明」。
- 顶部徽标：命座/星魂/影画/潜能/共鸣链使用游戏术语（如原神「命座 2」、星铁「星魂 2」、绝区零「影画 2」、方舟「潜能 3」、鸣潮「共鸣链 2」），不统一改叫「命座」。
- 详情失败/部分失败：已加载列表字段先展示；详情区域显示失败原因 + 重试；绝区零/鸣潮等必须二次请求的游戏尤其容易部分失败，不能把整张角色卡清空。
- 崩坏3 详情：只展示等级/品阶/武器/圣痕，明确一行小字「该游戏接口未提供技能等级与圣遗物词条，仅展示基础信息」。
- 提供「复制角色摘要」可选（Phase 2）：纯文本复制名称/等级/天赋/装备简述，不带任何账号隐私。

---

## 4. 养成材料计算

### 4.1 数据源选型（截至 2026-12-23 核实）

| 游戏 | 推荐数据源 | 覆盖内容 | 许可/风险 | 结论 |
| --- | --- | --- | --- | --- |
| 原神 | [`theBowja/genshin-db`](https://github.com/theBowja/genshin-db)（`src/data/ChineseSimplified/`）+ 等级经验表 | `characters/*.json`：`costs.ascend1..6`；`talents/*.json`：`costs.lvl2..lvl10`；`weapons/*.json`：`costs.ascend1..6`；`materials/` 名称；角色等级经验来自 `AvatarLevelExcelConfigData`（全局 90 级表） | **MIT**，README 标注数据来自 Fandom wiki 与 GenshinData 解析；更新到 7.3（2026-12-20 仍有更新） | **首批做** |
| 崩坏：星穹铁道 | [`Mar-7th/StarRailRes`](https://github.com/Mar-7th/StarRailRes)（`index_new/cn/`） | `character_promotions.json`：晋阶 `materials[][]`（6 次）+ 属性；`character_skill_trees.json`：`levels[].materials`（行迹升级/晋阶门槛）；`characters.json` 中 `skill_trees[]`/`skills[]` 关联；`light_cone_promotions.json`；`items.json` | **AGPL-3.0**，直接打包/分发衍生数据有许可传染风险；另缺角色等级经验表（需核对官方/社区经验表后固化） | **先解决许可 + 经验表再实施** |
| 明日方舟 | [`Kengxxiao/ArknightsGameData`](https://github.com/Kengxxiao/ArknightsGameData)（`zh_CN/gamedata/excel/`） | `character_table.json`：`phases[].evolveCost`、`allSkillLvlup[]`、`skills[].levelUpCostCond[]`（专精 3 级）；`gamedata_const.json`：`characterExpMap`（3 组稀有度 × 90 级）；`item_table.json`：物品名与作战记录 `exp`；`uniequip_table.json`/`uniequip_data.json`：模组 | 仓库无显式 LICENSE（游戏数据版权归鹰角）；PRTS wiki 可作人工核对 | **首批做（衍生紧凑数值包 + 来源标注）** |
| 鸣潮 | 库街区**官方养成计算接口**（`/aki/calculator/*`）+ `WutheringWavesUID` 调用封装 | `ownedRole`/`listRole`/`listWeapon`/`listPhantom`/`listFetter`、`roleCultivateStatus`、`batchRoleCost`/`batchWeaponCost`/`batchPhantomCost`、`refreshData`；请求模板见 `wutheringwaves_develop/develop.py`（5 个技能等级区间 + `advanceSkillList` + 武器区间） | 依赖账号 Token；官方未承诺 SLA；需限频缓存；官方前端与社区封装的已拥有角色路径名略有差异 | **首批做（在线计算，失败时降级）** |
| 绝区零 | Hakush.in ZZZ 数据（`api.hakush.in/zzz/data/...`）及缓存镜像 `Genshin-Optimizer/zzz-hakushin-data` | 角色 `Level`（各阶突破 `Materials`/`LevelMax`）、`LevelEXP[]`（1–60 级经验）、`Skill.*.Material`（技能等级材料）、`weapon` 数据、`equipment`（驱动盘） | 缓存仓库**无 LICENSE**；Hakush.in 为社区站点，条款不明确；需准实时拉取/缓存，且字段语义需用 1 个角色与游戏内/官方工具对账 | **条件项**：许可/校验通过再做 |
| 明日方舟：终末地 | `rmxlinux/EndfieldData`、`3aKHP/EndFieldGameData`、Skport 官方 Wiki API（`/web/v1/wiki/item/catalog|info`、`char-pool`） | 角色/装备/物品基础表存在；**未找到成熟、结构化、可再分发的等级/突破/技能材料成本表**（社区多为表格/网页工具） | 仓库无统一 LICENSE / 游戏数据版权归鹰角；成本表需自行提取校验 | **暂不做计算**，先做面板；后续有稳定表再补 |
| 崩坏3 | 无成熟开源数值包（`genshin-db`/`StarRailRes` 无对应物；`alt3ri/PGR_Data` 是战双） | 只有游戏记录接口的基础装备字段，无技能/材料成本表 | 无可靠来源 | **不做** |
| 战双帕弥什 | `alt3ri/PGR_Data` 为全量客户端表 JSON，结构庞杂、无 LICENSE，且无官方计算接口证据 | 理论可解析但维护成本高、字段未核实 | 高 | **不做** |

> 许可原则：对无 LICENSE 或 AGPL 的数据源，不直接原样打包其 JSON/图片进 APK；构建期只生成「数值事实型」紧凑数据包（ID、名称、数量、经验值），并保留来源、版本、生成脚本与校验和；上线前对 AGPL/无许可来源做一次明确取舍（优先找许可清晰的替代或取得许可）。若无法解决，星铁/绝区零降级为「只做面板，不做计算」，不能用未授权数据硬上。

### 4.2 数据包结构与更新策略

每个游戏一个紧凑 JSON 包，放 Android `assets/datapacks/`，**离线可用**，计算不依赖网络：

```json
{
  "schemaVersion": 1,
  "game": "genshin",
  "gameDataVersion": "7.3",
  "source": "theBowja/genshin-db@<tag/commit>",
  "generatedAt": "2026-12-23",
  "checksum": "sha256:...",
  "maxLevel": 90,
  "expPerLevel": [0, 1000, ...],
  "expItems": [{"id":"104003","name":"大英雄的经验","exp":20000}],
  "characters": {
    "10000002": {
      "name": "神里绫华",
      "rarity": 5,
      "ascensions": [
        {"level": 20, "materials": [{"id":"202","name":"摩拉","count":20000}, ...]}
      ],
      "talents": {
        "普通攻击": {"levels": [{"to": 2, "materials": [...]}]}
      }
    }
  },
  "items": {"202": {"name": "摩拉"}}
}
```

- **生成脚本（后续实施，不放在 App 运行时）**：按锁定版本/commit 拉取源仓库 → 解析 → 生成每游戏包 → 输出 `manifest.json`（`schemaVersion`、`gameDataVersion`、`generatedAt`、`checksum`、`source`、`license`）→ 校验（样例角色与第二来源对账、数量单调性、材料 ID 存在）→ 提交到仓库，APK 打包时带入。
- **更新节奏**：随游戏版本/数据源更新，每周或每次发版前跑一次生成脚本；App 更新随 APK 发布新数据包（与现有自动更新机制一致，不新增后端）。如未来要热更新数据包，使用签名校验的独立 pack 下载，首期不做。
- **运行时**：读取 assets 里的包与 manifest；计算器底部显示「数据包 v7.3 · 生成于 2026-12-23」。遇到未收录角色 ID：不猜测，显示「数据包尚未收录该角色，请更新应用/数据包」。
- 体积控制：只保留中文名 + 材料 ID/数量 + 经验表，不带图标与长文本；图标继续用接口返回的官方 CDN URL（或按需缓存），避免 APK 体积暴涨和版权资产分发。

### 4.3 统一计算模型

#### 4.3.1 输入

- **来源**：角色详情页带入当前快照（等级、突破阶段、已拥有角色/武器、技能等级）；也允许用户手动修改当前值（当接口缺失/详情失败时），修改后显示「手动输入」标记。
- **目标**：目标等级（受突破阶段上限约束）、各技能/天赋目标等级、可选武器目标等级（Phase 3 扩展）。
- **范围声明**：只算「从当前到目标」的**总需求**，不扣背包库存；不含圣遗物/遗器强化、随机词条、命座/潜能、活动限定材料之外的获取途径与体力换算。

#### 4.3.2 公式

1. **等级经验**：
   - `expTotal = Σ_{l=cur}^{target-1} expTable[l]`（其中 `expTable[l]` 是 `l → l+1` 所需经验；从当前等级累计到目标等级；`cur >= target` 时为 0）。
   - `N = ceil(expTotal / expPerItem)`；默认取该游戏最高级经验道具（如原神「大英雄的经验」）；同时展示原始经验值与「按最高级经验道具向上取整」，不向下取整。
2. **突破材料**：
   - 由目标等级反推需要经过的突破阶段集合（例：原神 90 级需要 `ascend1..6`；星铁 80 级需要晋阶 1–6；方舟 90 级需要精英化 1、2；终末地 90 级需要精英化 1–4）；合并 `当前已有阶段 < k <= 目标所需阶段` 的 `materials`。
   - 若接口能给出当前突破阶段（方舟 `evolvePhase`、鸣潮 `breach`、终末地 `evolvePhase`），从当前阶段递进；接口没有的阶段（原神/星铁/绝区零）按「当前等级对应最低可能阶段」保守处理，并在 UI 提示「当前突破阶段未提供，按等级推算」。
3. **天赋/技能材料**：
   - 对每个技能从当前等级+1 到目标等级，累加对应 `levels[to].materials`；方舟先算技能等级 1→7（`allSkillLvlup`），再按专精 0→目标（`skills[].levelUpCostCond`）；鸣潮直接交给官方 `batchRoleCost` 计算。
   - 技能目标等级不得超过该游戏/该技能上限；超过上限的选项禁用。
4. **合并与输出**：
   - 按 `itemId` 合并所有来源的数量；`materials[]` 按「经验材料 / 突破材料 / 天赋材料 / 通用货币」分组展示，同时提供总清单与复制文本。
   - 结果为 0 时显示「已达标，无需材料」，不显示空表。
   - 数量字段全部用 `long`，展示用千分位；不参与四舍五入到整十。
5. **未知/特殊处理**：
   - 数据包无此角色或技能：禁用计算并说明原因。
   - 角色等级/技能等级来自接口但数据包上限更小（版本不同步）：提示数据包版本落后，不静默截断。
   - 原神天赋等级 >10（命座加成）按 10 级封顶计算并显示说明；星铁同理；不做 11–13 级命座加成的计算。

### 4.4 各游戏落地方式

- **原神（Phase 2）**：用 `genshin-db` 角色 `costs.ascend1..6`、天赋 `costs.lvl2..lvl10`、武器 `costs.ascend1..6`；等级经验用全局 90 级 `AvatarLevelExcelConfigData` 表（构建期固化，校验：1→90 总经验应与社区/官方数据一致，单测断言若干等级节点）。默认经验道具「大英雄的经验」（20000）。
- **星铁（Phase 2，许可过关后）**：`character_promotions.json` 取晋阶 `materials`（6 组），`character_skill_trees.json` 按 `characters.json` 的 `skill_trees[]` 汇总 `levels[].materials`（区分行迹等级与晋阶门槛），`light_cone_promotions.json` 做武器（Phase 3）。**需补等级经验表**：StarRailRes 未含经验表，实施前从官方表/社区表核对并固化，单测校验 1→80 总量；未完成前只算突破+行迹，不算经验书，并在 UI 标注。
- **明日方舟（Phase 2）**：`character_table.json` 的 `phases[].evolveCost`、`allSkillLvlup[]`、`skills[].levelUpCostCond[]`；`gamedata_const.json` 的 `characterExpMap`（按稀有度 3 组）算等级经验；`item_table.json` 取经验道具 `exp` 与名称；模组升级成本在 Phase 3 从 `uniequip_table/uniequip_data` 校验后加入（字段存在但需抽查）。
- **鸣潮（Phase 2）**：直接调用官方计算接口：先 `ownedRole`/`listRole` 校验角色 ID 与拥有状态，`roleCultivateStatus` 或 `getRoleDetail` 取当前等级/技能/武器，按 `develop.py` 模板组织 `content`：`roleId`、`roleStartLevel`、`roleEndLevel`、`skillLevelUpList[5]{startLevel,endLevel}`、`advanceSkillList`（突破节点，如 `2-1..2-5,3-1..3-5`）、`weaponId`、`weaponStartLevel/EndLevel`；POST `/aki/calculator/batchRoleCost`。结果按材料分组展示；接口失败/Token 过期时降级为「暂不可计算」，不伪造。注意官方计算包含角色+武器，UI 可分组展示并允许开关武器；需缓存（≥10 分钟）且同账号串行。
- **绝区零（条件项）**：若 Hakushin 数据许可明确：用 `Level`（各阶 `Materials`、`LevelMax`）、`LevelEXP[]`、`Skill.*.Material` 计算；先用 1 个满级角色与游戏内/官方工具对账字段含义（`Material` 键是「升到下一级」还是「当前级」）。
- **终末地（暂不做计算）**：当前无成熟结构化成长成本表；先做面板。若后续采用某个表，需补 `evolvePhase` 0–4 与 `userSkills` 上限校验。

### 4.5 计算器页面形态

入口两条：角色详情页「养成」区的 **「计算到目标」** 主按钮（自动带入角色与当前等级/技能）；角色面板页头的 **「养成计算」** 文字按钮（选择账号角色 → 选择已拥有角色，或 Phase 3 支持按游戏选任意角色做规划）。

```
角色面板 / 神里绫华 / 养成计算
当前：Lv.80 · 普攻 8 · 战技 8 · 爆发 8      [使用接口数据]
目标等级：[-] Lv.90 [+]   （突破材料将自动包含）
目标天赋：
  普通攻击  [-] 10 [+]     神里流·倾 [-] 10 [+]     神里流·霜灭 [-] 10 [+]
  [全部设为最高]
──────────────────────────────────────────────────────────────
[计算材料]   （数据包 v7.3）
──────────────────────────────────────────────────────────────
预计消耗                          [复制清单]
经验材料   大英雄的经验 ×78       （约 1,550,000 经验）
突破材料   摩拉 ×... / ...
           ...
天赋材料   摩拉 ×... / 「自由」的哲学 ×... / ...
──────────────────────────────────────────────────────────────
仅计算从当前到目标的总需求，不含背包已有材料；版本与来源见右上角 ⓘ
```

- 目标控件用步进器/滑杆，并标出等级上限/突破节点；超出当前突破允许的等级自动提示需要先突破（并包含突破材料）。
- 结果按材料类别分组，带数量、材料名、图标（可选）；提供「复制清单」为纯文本（不含账号信息）。
- 加载态：计算按钮显示 Spinner，旧结果保留；离线计算（原神/星铁/方舟）应 <100ms，不显示假加载。
- 失败/不支持态：
  - 数据包未收录：“当前数据包未收录该角色，请更新应用后再试”。
  - 鸣潮 Token 过期/计算接口失败：说明原因 +「重新登录」入口，不展示推测结果。
  - 未达到计算条件（崩坏3/终末地/战双等）：入口不显示或置灰并说明「该游戏暂不支持材料计算」。
- 免责/说明（固定小字）：`仅计算等级、突破与技能所需材料的理论总量，不含背包库存、圣遗物/遗器强化与随机词条；数据来自社区维护的游戏数据包，版本可能滞后于游戏。`

---

## 5. 练度评分（暂缓，不在本轮实施范围）

> 用户最新决定：**练度评分先不做**。本节保留已完成的调研与风险结论，供后续恢复时参考；本轮不设计/不实现评分引擎、不在页面显示评分、不排入实施计划。

- **为什么暂缓**：
  1. 各游戏官方没有统一「练度分」标准，任何分数都是自定规则，容易被误解为官方强度数据；需要在文案、入口、说明页做大量解释工作。
  2. 现有接口能拿到等级、天赋/技能、武器、圣遗物/遗器/声骸主副词条与强化次数、命座/星魂/影画等，**数据基础是够的**（见 §2），但「有效词条」强依赖角色定位、配队和版本环境：例如辅助/坦克重视充能、生命、防御，通用双暴+攻击权重会系统性低估这些角色。
  3. 命座/星魂/潜能/共鸣链属于抽取投入而非养成，是否计分没有公认可接受答案。
- **已核实的可用维度（仅备查）**：等级/突破（原神缺突破阶段字段）、技能/天赋等级（原神/星铁/绝区零/鸣潮/方舟/终末地均可）、武器（光锥/音擎/声骸/模组可映射）、装备词条（原神 `times` 强化次数、星铁 `times`、绝区零/鸣潮主副属性值、终末地 `mainEntry/subEntries`）。
- **恢复实施前必须先解决**：自定规则的公开说明与「非官方」标识、定位化权重或只做「养成投入度」不做强弱判断、版本化规则与回归样例；未解决前保持不实现。
- **本轮影响**：角色数据模型可预留 `Detail` 扩展字段，但 UI 不出现评分徽标、排序不含评分、文档其余部分不依赖评分。

---

## 6. 分期实施计划

> 仅按「角色面板 + 养成材料计算」两项排期；练度评分暂缓。考虑到工程当前有两条线在改，实施时新增独立文件/与现有适配器增量方法为主，最后再统一接入 `AppPage`/导航，减少冲突。

| 阶段 | 范围 | 主要交付 | 验收/出口条件 |
| --- | --- | --- | --- |
| **Phase 0（本轮）** | 方案与数据源调研 | 本文档；接口/凭据/字段/许可/缺口结论 | 文档评审通过；不改应用代码 |
| **Phase 1：角色面板 MVP** | 数据层 + 页面入口；先接入 **原神、星铁、明日方舟、终末地**（接口字段最清晰/已有同接口基础），再补 **绝区零、鸣潮**；崩坏3 基础面板可选 | `CharacterInfo` 模型、`ICharacterProvider`、`CharacterService`、各适配器增量方法、本地缓存、`MainActivity.Characters.cs` 角色列表与详情页、错误/空/加载态、图标缓存 | 6 个游戏（+崩坏3 可选）在真机可读取真实角色列表；绝区零/鸣潮详情懒加载与失败降级；无敏感数据落盘；单账号限频与风控文案生效；用录制/脱敏 fixture 做解析单测；每个端点至少一次真实账号只读验证 |
| **Phase 2：养成计算 MVP** | 先做 **原神、明日方舟、鸣潮**，星铁在许可/经验表确认后并入 | 原神 genshin-db 数据包生成脚本与包；方舟 ArknightsGameData 包（含 `characterExpMap`）；鸣潮调用官方计算接口（复用 `b-at`/限频）；`GrowthPlanRequest/Result` 模型与计算引擎；角色详情「计算到目标」与独立计算器页；单测（经验总量/材料合并/边界） | 离线计算 3 个游戏各至少 1 个角色全流程；与原神/方舟官方或社区工具核对 1→90 样例行；鸣潮在有效 Token 下算出结果、失败时不伪造；数据包 manifest/版本在 UI 可见；许可清单确认 |
| **Phase 3：扩展与工程化** | 绝区零/终末地计算（取决于许可与字段对账）；武器/模组计算；数据包更新流程；可选崩坏3 面板 | 绝区零数据包（许可通过后）；终末地如获得稳定成本表再接入；武器/模组目标计算；定期生成/校验脚本；性能与图片缓存优化 | 无新增未授权数据源；数据包可重复生成并校验；计算器覆盖范围与文档一致；不支持项在 UI 有明确说明 |
| **暂缓** | 练度评分 | 无 | 另行立项、先定规则与免责说明 |

### 6.1 工程落点建议（降低与现有两条线的冲突）

- `CheckinHub.Core` 新增：`Models/CharacterInfo.cs`、`Models/GrowthPlan.cs`、`Services/CharacterService.cs`、`Services/GrowthCalculator.cs`、`Data/DataPackLoader.cs`。
- `CheckinHub.Core/Adapters`：在 `MiHoYoAdapter`、`KuroAdapter`、`SklandAdapter` 中**只追加**角色查询方法，不改现有 `QueryGameInfoAsync`/签到方法；复用 `EnsureCookieAsync`、`RecordPostAsync`、`Ds2`、`TryRefreshCredAsync`、`requestToken` 逻辑。
- Android 端新增：`MainActivity.Characters.cs`、`Ui/CharacterViews.cs`；最后再改 `MainActivity.cs` 的 `AppPage` 枚举、`MainActivity.Shell.cs` 导航项、`MainActivity.Pages.cs` 的 `RenderPage` 分支（这是与另一条线最可能冲突的三处，放到合并前最后改）。
- 数据包放 `src/CheckinHub.Android/Assets/datapacks/`（后续实施），生成脚本放 `tools/`，不进入 APK 运行时。

---

## 7. 数据缺失与不可实现清单（明确边界）

| 项目 | 缺失/限制 | 影响 |
| --- | --- | --- |
| 战双帕弥什 | 未找到角色列表/详情接口和养成计算数据源 | 角色面板/计算/评分均不做 |
| 网易大神·阴阳师 | 无式神/御魂接口；仅有绑定角色与福利任务 | 角色面板/计算均不做 |
| 未定事件簿、崩坏学园2、星布谷地 | 无角色培养接口（星布谷地仅星球/居民基础资料） | 不做 |
| 崩坏3 | 有女武神列表（等级/品阶/武器/圣痕），但无技能天赋等级、无圣痕词条细节、无成熟材料包 | 仅基础面板；不做计算/评分 |
| 原神/星铁/绝区零 当前突破阶段 | 接口只给角色等级，未给角色突破阶段（原神武器有 `promote_level`） | 面板无法区分 80 级未突破/已突破；计算按等级保守推算并提示 |
| 星铁等级经验表 | StarRailRes 不含角色等级经验表 | 经验书部分需补表校验，否则先不计算经验书 |
| 星铁数据许可 | StarRailRes 为 AGPL-3.0 | 未解决前不直接打包其原始 JSON；可能降级只做面板 |
| 绝区零数据许可 | Hakush.in/缓存镜像无明确 LICENSE，字段语义需对账 | 计算列为条件项；未通过不实施 |
| 终末地养成材料成本 | 无成熟结构化成本表；仅有物品/角色基础表与社区表格 | 面板可做，计算暂不做 |
| 鸣潮角色接口稳定性 | Token 易过期、需 `b-at`、依赖角色展示设置；官方计算接口非公开文档化 | 需限频、缓存、失败降级与重新登录引导 |
| 森空岛角色展示 | `chars` 可能因公开/展示设置或版本返回为空 | 需引导检查设置，空结果不伪造 |
| 材料库存 | 所有平台接口不提供完整背包/库存 | 计算器只能给总需求，不能给「还差多少」；不扣减已有材料 |
| 圣遗物/遗器强化、词条、命座细节 | 计算不覆盖；装备强化消耗无统一数据源 | 计算器明确声明不含；面板只展示已有词条 |
| 全游戏官方评分标准 | 不存在统一官方标准；通用权重有定位偏差 | 评分暂缓，不在本轮页面出现任何评分 |

---

## 8. 参考与证据清单

- **米游社游戏记录**
  - `thesadru/genshin.py`：`genshin/client/routes.py`（`RECORD_URL` 各国服根路径）、`genshin/client/components/chronicle/genshin.py`（`character/list` / `character/detail`）、`starrail.py`（`avatar/info`）、`zzz.py`（`avatar/basic`、`avatar/info`）、`honkai.py`（`characters`）、`genshin/models/{genshin,starrail,zzz,honkai}/...`、`genshin/utility/ds.py`。
  - `UIGF-org/mihoyo-api-collect`：`hoyolab/user/game_account_info.md`（`genshin/api/character` 旧版字段、DS 约定）。
  - 现有代码：`src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs`（`RecordBase`、`RecordHeaders`、`Ds2`、`RecordPostAsync`、`EnsureCookieAsync`、`QueryBattleRecordsAsync`、`1034/10035/10102` 处理）。
- **库街区**
  - `CM-Edelweiss/WutheringWavesUID`：`WutheringWavesUID/utils/api/api.py`、`requests.py`、`model.py`、`wutheringwaves_develop/develop.py`。
  - 库街区官方养成计算器前端：`https://web-static.kurobbs.com/growth-calculator/assets/index-8fb9f691.js`（`/aki/calculator/*` 路径）。
  - `TomyJan/Yunzai-Kuro-Plugin`：`model/kuroApiHandler.js`、`model/gameEnergy.js`（战双仅小组件接口）。
  - 现有代码：`src/CheckinHub.Core/Adapters/KuroAdapter.cs`（`FillWuwaInfoAsync` 中 `requestToken`/`b-at`、H5/App 头）。
- **森空岛**
  - `FrostN0v0/nonebot-plugin-skland`：`nonebot_plugin_skland/api/request.py`（`/game/player/info`、`/game/endfield/card/detail`）、`schemas/arknights/models/chars.py`、`schemas/arknights/card.py`、`schemas/endfield/card.py`。
  - `gxy12345/arknights-plugin`：`model/sklandUser.js`、`model/playerView.js`。
  - `AixLnyt/skport-api-docs`：`README.md`（终末地字段与 Wiki 端点）。
  - 现有代码：`src/CheckinHub.Core/Adapters/SklandAdapter.cs`（签名、`TryRefreshCredAsync`、`QueryBindingsAsync`）。
- **数据包**
  - `theBowja/genshin-db`（MIT；`src/data/ChineseSimplified/characters/*.json`、`talents/*.json`、`weapons/*.json`、`materials/`）；`theBowja/GenshinData-scripts`（`extract/extractCharacter.js`）；`Sycamore0/GenshinData`（`ExcelBinOutput/AvatarLevelExcelConfigData.json`，90 级经验表参考）。
  - `Mar-7th/StarRailRes`（AGPL-3.0；`index_new/cn/character_promotions.json`、`character_skill_trees.json`、`characters.json`、`light_cone_promotions.json`、`items.json`）。
  - `Kengxxiao/ArknightsGameData`（`zh_CN/gamedata/excel/character_table.json`、`gamedata_const.json`、`item_table.json`、`uniequip_table.json`）；PRTS wiki 可作人工核对。
  - `Genshin-Optimizer/zzz-hakushin-data`（`character/*.json`，含 `Level`/`LevelEXP`/`Skill.*.Material`，无 LICENSE）；`seriaati/hakushin-py`（Hakushin API 端点说明）。
  - `rmxlinux/EndfieldData`、`Variante/endfield_research_kit`（MIT 工具代码）、`3aKHP/EndFieldGameData`（终末地基础表，数据版权归鹰角）；`AixLnyt/skport-api-docs`（官方 Wiki API 说明）。
  - `alt3ri/PGR_Data`（战双原始数据，未采用）。
- **现有页面/主题参考**：`docs/android-ui-design.md`、`docs/android-game-info-design.md`、`src/CheckinHub.Android/MainActivity.Shell.cs`、`MainActivity.Pages.cs`、`MainActivity.Info.cs`。

---

## 9. 待确认事项（进入实施前）

1. 星铁 `StarRailRes` AGPL-3.0 与绝区零 Hakush.in 数据的许可处理：是否允许「构建期生成紧凑数值包 + 来源标注」的方式随包分发；若不允许，对应游戏只做面板。
2. 星铁角色等级经验表来源与校验样例（补表后才能计算经验书）。
3. 原神/星铁/绝区零角色接口在当前账号上的实际 retcode 与公开设置影响（Phase 1 首个验证任务；只读、单账号、限频）。
4. 鸣潮 `ownedRole` 与 `queryOwnedRole` 路径二选一，以及 `batchRoleCost` 返回结构以实测为准。
5. 森空岛 `chars` 在未开启角色展示时的实际返回（空数组还是报错）与引导文案。
6. 是否将「角色面板」放在总览后的第二导航位（本文建议方案），需与当前另一条 UI 改动线对齐。
