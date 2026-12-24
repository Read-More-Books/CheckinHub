# CheckinHub Android 日常 / 活动图标核对表（1.0.15）

> **1.0.15 最终实现口径（覆盖下文历史「空白/占位/待补图」措辞）**：`Resources/drawable-nodpi` 最终有 **23 个** `act_*` 真实文件（**22 PNG + 1 WebP**）：既有 21 个 `act_gi_daily.png`、`act_gi_weekly.png`、`act_gi_expedition.png`、`act_gi_abyss.png`、`act_gi_rolecombat.png`、`act_hsr_simulated.png`、`act_hsr_divergent.png`、`act_hsr_daily.png`、`act_hsr_peak.png`、`act_hsr_moc.png`、`act_hsr_pf.png`、`act_hsr_apc.png`、`act_hsr_cocoon.png`、`act_hsr_assignment.png`、`act_zzz_survey.png`、`act_zzz_fund.webp`、`act_ww_active.png`、`act_ww_tower.png`、`act_ak_annihilate.png`、`act_ak_stronghold.png`、`act_bh3_elysian.png`，以及最终新增的 2 个第三方核实素材 `act_ww_weekly.png`、`act_ww_battlepass.png`（来源与授权限制见下）。`MainActivity.LocalActivityIconRes` 只映射这 23 个真实存在的资源；其余键返回 null。动态 `IconUrl` 仍可用。**没有可靠图标时完全不添加图标 View 或间距**：BuildProgressRow 的 else 透明占位已删除；ActivityIconView 初始 Gone，仅本地/内存/网络 bitmap 成功后显示，加载失败/换键时隐藏且不参与占位，不画色块/假图。下文缺失清单是最终未接入项，不是文件。

> 对应代码：`src/CheckinHub.Core/Adapters/{MiHoYoAdapter,KuroAdapter,SklandAdapter,NeteaseAdapter}.cs`、`src/CheckinHub.Android/MainActivity.Info.cs`、`src/CheckinHub.Android/Resources/drawable-nodpi/act_*.png|webp`。
> 本轮目标：逐个核对现有图标是否与玩法匹配、修正误用素材；优先官方素材，最终亦接入 2 个来源/授权有明确限制的可信第三方仓库素材，其余找不到可靠来源的不接入、不占位、不自绘。

## 1. 结论摘要

- **确认配错并移除的素材（3 个）**
  1. `act_ww_echo.png`（360×200 角色插画）此前被用于鸣潮「冥歌海墟」（`weeklyRougeData` / `slashTowerData`）——是角色/活动插画，不是玩法图标，已删除并清空映射。
  2. `act_bh3_abyss.png`（带文字横幅「超弦空间 深渊终极区开启」）此前被用于崩坏3「超弦空间」——是活动横幅，不是玩法图标，已删除并清空映射。
  3. `act_bh3_battlefield.png`（带角色与文字「记忆战场」的横幅）此前被用于崩坏3「记忆战场」——是活动横幅，不是玩法图标，已删除并清空映射。
- **新增官方素材（3 个）**
  1. 星铁「历战余响」→ `act_hsr_cocoon.png`，来源 `Mar-7th/StarRailRes` 的 `icon/sign/CocoonIcon.png`（官方 UI 图标）。
  2. 星铁「探索派遣」→ `act_hsr_assignment.png`，来源 `Mar-7th/StarRailRes` 的 `icon/sign/AssignmentIcon.png`（官方 UI 图标）。
  3. 绝区零「丽都城募」→ `act_zzz_fund.webp`，来源 Nanoka/Hakushin 绝区零物品数据「城募」图标 `IconFund.png`。
- **核对后确认原本正确的重点项**
  - 绝区零「调查点数」`act_zzz_survey.png` 与 Nanoka 官方 `InvestigationPoints.webp` 图像一致，并非误用「丽都城募」。
  - 原神「每日委托」「周本减半剩余」「深境螺旋」分别与 TeyvatGuide 的 `public/UI/daily/task.webp`、`public/UI/daily/domain.webp`、`public/UI/nav/userAbyss.webp` 图像一致。
  - 其余既有 `act_hsr_*`、`act_ww_active`、`act_ww_tower`、`act_bh3_elysian`、`act_ak_*` 与对应玩法一致，保留。
- **仍缺失的条目**：见下方对照表「缺失」行；每项都记录了已查证的开源项目 / 文件 / 字段，未找到可靠官方素材的不接入，也不预留透明占位。
- **最终复核新增接入（2 项；第三方可信度 B，非官方发布或游戏账号实测）**：来源 [leck995/WutheringWavesTool](https://github.com/leck995/WutheringWavesTool/tree/d08a16ad35b3ee7d0e90118c454ebba964c83a0f) 的 `new-ui` 分支，固定 commit `d08a16ad35b3ee7d0e90118c454ebba964c83a0f`（非库洛官方客户端）。
  - 鸣潮周本：原路径 [`wwt-app/src/main/resources/cn/tealc/wutheringwavestool/image/kujiequ/weeklyInst.png`](https://github.com/leck995/WutheringWavesTool/blob/d08a16ad35b3ee7d0e90118c454ebba964c83a0f/wwt-app/src/main/resources/cn/tealc/wutheringwavestool/image/kujiequ/weeklyInst.png)，[固定 commit 原始字节](https://raw.githubusercontent.com/leck995/WutheringWavesTool/d08a16ad35b3ee7d0e90118c454ebba964c83a0f/wwt-app/src/main/resources/cn/tealc/wutheringwavestool/image/kujiequ/weeklyInst.png) 原样复制为 `act_ww_weekly.png`（114×114 RGBA PNG，15,181 bytes，SHA-256 `39c703f400bf8a5421077e9bda61517067250b20c54bd88d04d892f656c6fa84`）。`KuroAdapter` 按响应字段 `weeklyData` 映射 `IconKey="ww_weekly"`（不按可本地化的名称）；同仓库 `RoleBoardByKujiequView.fxml:109-118` 将 weeklyInst 与周本次数/Tip 同组，`RoleBoardByKujiequViewModel.java:218` 用 `data.getWeeklyData().getCur()`，`RoleDailyData.java:32` 注释 weeklyData 为战歌重奏，`language/local.properties:68-69` 的 weekly=周本剩余可交叉确认用途。
  - 鸣潮通行证：同目录 `battle-pass.png` 原样复制为 `act_ww_battlepass.png`（60×60 RGBA PNG，3,641 bytes，SHA-256 `989415afc6c2b074e086d87dc287874bfce2dcf7be5c167367d479485b2865b7`）。同仓库 `RoleBoardByKujiequView.fxml:159-177` 的 battlePassIV 同区显示等级/`num`，`RoleBoardByKujiequViewModel.java:209-213` 取 `getBattlePassData()` 的等级及经验 cur/total，`language/local.properties:66` station=电台；`KuroAdapter` 的通行证等级、通行证经验两条均映射 `ww_battlepass`。
  - 以上两项仅按上述固定 commit 的字节与代码绑定证据接入，未重绘、未调色、未加壳；最终核对的只读 manifest 为 `D:\why\checkinhub-icon-research\manifest.json`，没有复制其他未验证缓存。**授权说明**：作者 README 标称 MIT 徽章，但该 commit 无独立 LICENSE 文件、GitHub API license 元数据为 null；仓库内打包的游戏图片再分发授权未确认。因此为可信第三方来源 B 而非官方授权素材，发布/再分发前仍需确认相应权利；未在真实账号/客户端验证游戏内显示。
- 历史小结中的「3 个新增官方素材」与旧 21 个口径是早期版本记录；最终新增接入以上方两项第三方来源为准。

## 2. 参考的开源项目与官方静态资源域名

### 2.1 TeyvatGuide（原神）

- 项目：<https://github.com/BTMuli/TeyvatGuide>
- 本地官方 UI 素材目录：`public/UI/daily/`、`public/UI/nav/`
- 已核对并用到的原始文件（raw）：
  - `https://raw.githubusercontent.com/BTMuli/TeyvatGuide/master/public/UI/daily/task.webp`（每日委托）
  - `https://raw.githubusercontent.com/BTMuli/TeyvatGuide/master/public/UI/daily/domain.webp`（周本 BOSS）
  - `https://raw.githubusercontent.com/BTMuli/TeyvatGuide/master/public/UI/nav/userAbyss.webp`（深境螺旋）
- 其 Yatta 插件使用 `https://gi.yatta.moe/api/v2/`（如 `chs/avatar`），官方 UI 静态资源域名 `https://gi.yatta.moe/assets/UI/{icon}.png`（本次实测 `UI_ItemIcon_201.png` 可访问）。
- 活动日历类型定义 `src/types/Game/ActCalendar.d.ts` 显示：`act_list` / `fixed_act_list` 本身不返回活动图标；仅 `hard_challenge_detail.icon`（幽境危战）是活动图标字段。因此原神固定玩法需要本地官方图标，`FindActivityImage` 已兼容 `hard_challenge_detail.icon`。

### 2.2 Nanoka / Hakushin（原神 / 星铁 / 绝区零 / 鸣潮数据与素材镜像）

- 后端站点：`https://static.nanoka.cc`（`hakush.in` 域名当前 DNS 仅剩 SOA，已不可用）。
- 数据清单：`https://static.nanoka.cc/manifest.json`（包含 `gi` / `hsr` / `zzz` / `ww` / `nte` 版本）。
- API 规律（参考开源包装 `seriaati/hakushin-py` 的 `hakushin/clients/base.py`）：
  - `https://static.nanoka.cc/{game}/{version}/{lang}/{endpoint}.json`（如 `https://static.nanoka.cc/zzz/3.4/zh/item.json`）
  - `https://static.nanoka.cc/{game}/{version}/{endpoint}.json`（无语言路径）
- 素材域名：`https://static.nanoka.cc/assets/{game}/{file}.webp`
  - 绝区零物品 `IconFund.png` → `https://static.nanoka.cc/assets/zzz/IconFund.webp`
  - 绝区零物品 `InvestigationPoints.png` → `https://static.nanoka.cc/assets/zzz/InvestigationPoints.webp`
  - 星铁素材规律参考 `yoimiya-kokomi/miao-plugin` 的 `tools/import-nanoka-hsr-47.mjs`（`https://static.nanoka.cc/assets/hsr/{folder}/{file}.webp`）与 `Anyrainel/GGStarRail` 的 `scripts/nanoka-assets.mjs`。
  - 鸣潮素材规律参考 `d4rkOfficial/wuwa-afyg-tool` 的 `scripts/download-static-icons.mjs`（`https://static.nanoka.cc/assets/ww{Unreal 路径去 /Game/Aki/UI}.webp`）。
- 已核对数据：
  - 绝区零 `https://static.nanoka.cc/zzz/3.4/zh/item.json`（6353 条物品）：`调查点数` → `InvestigationPoints.png`；`城募经验` → `BPExp.png`；`IconFund.png` 对应丽都城募；`活跃记录积分` → `ReturnPoint.png`；`报刊亭的刮刮乐` 只对应 `ItemCoopClue.png`（道具图标，非玩法图标）。
  - 鸣潮 `https://static.nanoka.cc/ww/4.0/zh/item.json`：仅有 `深塔的霸者`（`T_IconA_Title_01_UI`，称号类）、`电台/先约物资箱`（`T_IconGiftPack_*`，礼盒道具）、`挑战赛进度点数`（`T_IconA_Progress_01_UI`，道具）等，未找到「冥歌海墟 / 周本 / 周常 / 通行证」对应的玩法图标。（当时 Nanoka 道具静态数据的查证范围；最终新增来源是另行核对的第三方工具仓库，见 §1。）

### 2.3 StarRailRes（星铁官方 UI 图标）

- 项目：<https://github.com/Mar-7th/StarRailRes>
- 已用文件（raw）：
  - `https://raw.githubusercontent.com/Mar-7th/StarRailRes/master/icon/sign/CocoonIcon.png`（历战余响 / Cocoon）
  - `https://raw.githubusercontent.com/Mar-7th/StarRailRes/master/icon/sign/AssignmentIcon.png`（探索派遣 / Assignment）
- 这两个文件是 128×128 白色透明官方 UI 图标。为避免在浅色主题卡片上不可见，新增资源时把官方白色图形原样合成到 `#2B303B` 圆角方形底上（128×128，未重绘图形）；如不需要底色可删除对应 PNG 并清空 `IconKey`。

### 2.4 其他已查证但未找到可用素材的项目

- `seriaati/ZZZAssets`、`m4urlclo0/ZZZ-Assets`：只包含角色/邦布/Boss/模型与少量圆形头像，不含日常/活动 UI 图标。
- `malu-no996/ZenlessData`：检查 `FileCfg/DailyQuestTemplateTb.json`、`WeeklyQuestTemplateTb.json`、`VitalityRewardTemplateTb.json`、`InterknotConfigTemplateTb.json`、`HollowConfigTemplateTb.json`、`WeeklyBingoGridConfigTemplateTb.json`、`WeeklyBingoGroupConfigTemplateTb.json` 等，均无图标字段（UI 图标写死在客户端 prefab，数据表里没有文件名）。
- `yuanyan3060/ArknightsGameResource`：仅 `avatar/`、`item/`、`skill/`、`portrait/`、`gamedata/`，没有 UI 玩法图标。
- `ArknightsAssets/ArknightsAssets`（`cn` 分支）：`assets/torappu/dynamicassets/ui/` 下有 `campaign/`、`mission/`、`recruit/` 等目录，但都是更深的 prefab/资源目录，未定位到可直接复用的方形玩法图标；本次未接入。
- `TomyJan/Yunzai-Kuro-Plugin`：只处理角色/武器/抽卡等素材，没有日常/活动玩法图标映射。
- 网易大神阴阳师福利：`rewardBags[]` 返回字段只有 `title / completed / hasApplay / rewardBagPeriodLimitType / taskResults[]{desc,actual,target,state}`，没有图标字段；未找到公开的官方福利任务图标源。

## 3. 逐项对照表

> 「状态」分为：**正确**（核对后保留）、**新增**（本轮新增官方素材）、**修正**（移除误用素材并清空映射）、**缺失**（未找到官方素材，不接入且不占位）。
> 动态活动/卡池行使用接口返回的官方封面/横幅（`IconUrl`），不属于固定玩法图标；没有字段时不添加图标，也不保留空位。

### 3.1 米游社 · 原神

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日委托 | `gi_daily` / `act_gi_daily.png` | TeyvatGuide `public/UI/daily/task.webp` | 正确（图像与来源一致） |
| 周本减半剩余 | `gi_weekly` / `act_gi_weekly.png` | TeyvatGuide `public/UI/daily/domain.webp` | 正确（图像与来源一致） |
| 探索派遣 | `gi_expedition` / `act_gi_expedition.png` | 仓库既有官方风格地图定位图标；本次未在开源镜像中找到同名文件 | 正确（保留，来源未完全确认） |
| 深境螺旋 / 渊月螺旋 | `gi_abyss` / `act_gi_abyss.png` | TeyvatGuide `public/UI/nav/userAbyss.webp` | 正确（图像与来源一致） |
| 幻想真境剧诗 | `gi_rolecombat` / `act_gi_rolecombat.png` | 仓库既有官方风格书页图标；未在本次镜像中找到同名文件 | 正确（保留，来源未完全确认） |
| 活动与卡池 | 接口 `IconUrl` | 原神 `act_calendar`（如 `hard_challenge_detail.icon`；无字段则不添加图标或空位） | 动态 |

### 3.2 米游社 · 崩坏：星穹铁道

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日实训 | `hsr_daily` / `act_hsr_daily.png` | 仓库既有 | 正确（保留） |
| 模拟宇宙积分 | `hsr_simulated` / `act_hsr_simulated.png` | 仓库既有 | 正确（保留） |
| 差分宇宙积分 | `hsr_divergent` / `act_hsr_divergent.png` | 仓库既有 | 正确（保留） |
| 历战余响（剩余可获取奖励次数） | `hsr_cocoon` / `act_hsr_cocoon.png` | StarRailRes `icon/sign/CocoonIcon.png`（raw 链接见 §2.3） | **新增** |
| 探索派遣 | `hsr_assignment` / `act_hsr_assignment.png` | StarRailRes `icon/sign/AssignmentIcon.png` | **新增** |
| 混沌回忆 | `hsr_moc` / `act_hsr_moc.png` | 仓库既有 | 正确（保留） |
| 虚构叙事 | `hsr_pf` / `act_hsr_pf.png` | 仓库既有 | 正确（保留） |
| 末日幻影 | `hsr_apc` / `act_hsr_apc.png` | 仓库既有 | 正确（保留） |
| 异相仲裁 | `hsr_peak` / `act_hsr_peak.png` | 仓库既有 | 正确（保留） |
| 活动 / 挑战 / 卡池 | 接口 `IconUrl` | `get_act_calender` 的 `act_list` / `challenge_list` / 卡池字段（接口本身不返回图标时不添加图标或空位） | 动态 |

### 3.3 米游社 · 绝区零

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日活跃度 | 无 | 查证：Nanoka `zzz/3.4/zh/item.json`、ZenlessData FileCfg、ZZZAssets/ZZZ-Assets 均无对应官方 UI 图标 | **缺失**（不接入、不占位） |
| 周常任务 | 无 | 同上 | **缺失**（不接入、不占位） |
| 刮刮乐 | 无 | 同上；仅查到道具 `ItemCoopClue.png`（报刊亭的刮刮乐道具图标，不能冒充玩法图标） | **缺失**（不接入、不占位） |
| 录像店经营 | 无 | 同上 | **缺失**（不接入、不占位） |
| 零号空洞悬赏 | 无 | 同上 | **缺失**（不接入、不占位） |
| 调查点数 | `zzz_survey` / `act_zzz_survey.png` | Nanoka 物品「调查点数」→ `InvestigationPoints.png` / `https://static.nanoka.cc/assets/zzz/InvestigationPoints.webp` | 正确（图像一致） |
| 丽都城募 | `zzz_fund` / `act_zzz_fund.webp` | Nanoka 物品「城募」→ `IconFund.png` / `https://static.nanoka.cc/assets/zzz/IconFund.webp` | **新增** |
| 活动 | 接口 `IconUrl` | `activity_calendar`（无图标字段时不添加图标或空位） | 动态 |

### 3.4 米游社 · 崩坏3

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日训练 | 无 | 便笺字段无 icon；未找到公开官方素材仓库 | **缺失**（不接入、不占位） |
| 往世乐土 | `bh3_elysian` / `act_bh3_elysian.png` | 仓库既有 | 正确（保留） |
| 超弦空间 | 无（原 `bh3_abyss`） | 原 `act_bh3_abyss.png` 为带文字横幅「超弦空间 深渊终极区开启」 | **修正**（删除横幅，不接入、不占位） |
| 记忆战场 | 无（原 `bh3_battlefield`） | 原 `act_bh3_battlefield.png` 为带角色与文字的横幅 | **修正**（删除横幅，不接入、不占位） |
| 万象虚境 | 无 | 便笺字段无 icon；未找到公开官方素材仓库 | **缺失**（不接入、不占位） |

### 3.5 库街区 · 鸣潮

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 日活跃度 | `ww_active` / `act_ww_active.png` | 仓库既有（罗盘图标） | 正确（保留） |
| 周本（按响应字段 `weeklyData`） | `ww_weekly` / `act_ww_weekly.png` | WutheringWavesTool commit `d08a16ad…` `kujiequ/weeklyInst.png`（原字节；FXML/VM/语言绑定交叉核对）；此前 Nanoka 物品数据未命中 | **新增接入（第三方 B，非官方素材，授权限制见 §1）** |
| 冥歌海墟（`weeklyRougeData` / `slashTowerData`） | 无（原 `ww_echo`） | 原 `act_ww_echo.png` 为 360×200 角色插画，不是玩法图标 | **修正**（删除插画，不接入、不占位） |
| 周常挑战（`weeklyFrameData`） | 无 | 同周本查证 | **缺失**（不接入、不占位） |
| 逆境深塔（`towerData`） | `ww_tower` / `act_ww_tower.png` | 仓库既有（三角徽记图标） | 正确（保留） |
| 通行证等级 / 经验（`battlePassData`） | `ww_battlepass` / `act_ww_battlepass.png` | 同仓库同 commit `kujiequ/battle-pass.png`（两开关联同一真实图标，FXML/VM/语言绑定交叉核对） | **新增接入（第三方 B，非官方素材，授权限制见 §1）** |
| 活动与卡池 | 接口 `IconUrl` | `wiki/core/homepage/getPage` 的 `events-side.tabs[].imgs[].img`、`hot-content-side[].contentUrl`（官方活动/卡池封面） | 动态 |

> 库街区 · 战双帕弥什只接入血清资源，没有日常/活动条目，不涉及玩法图标。

### 3.6 森空岛 · 明日方舟

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日任务 | 无 | 查证：ArknightsGameResource 无 UI 图标；ArknightsAssets `dynamicassets/ui` 为 prefab 目录，未定位到可直接复用的方形图标 | **缺失**（不接入、不占位） |
| 每周任务 | 无 | 同上 | **缺失**（不接入、不占位） |
| 剿灭作战 | `ak_annihilate` / `act_ak_annihilate.png` | 仓库既有官方玩法标题字标（160×209，非方形图标） | 正确（保留，与玩法一致） |
| 公开招募 | 无 | 同上；`ArknightsGameResource/item/TKT_RECRUIT.png` 为招募道具，不作为玩法图标 | **缺失**（不接入、不占位） |
| 保全派驻奖励 | `ak_stronghold` / `act_ak_stronghold.png` | 仓库既有官方玩法标题字标（160×209，非方形图标） | 正确（保留，与玩法一致） |
| 活动关卡进度 | 接口 `IconUrl` | `activityBannerList.list[].imgUrl/imageUrl/picUrl/coverUrl` 优先，回退 `activityInfoMap[].picUrl/pic_url/image/img/cover`（官方活动封面） | 动态 |

### 3.7 森空岛 · 明日方舟：终末地

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日任务 | 无 | 未找到公开官方素材源 | **缺失**（不接入、不占位） |
| 每周任务 | 无 | 未找到公开官方素材源 | **缺失**（不接入、不占位） |
| 通行证等级 | 无 | 未找到公开官方素材源 | **缺失**（不接入、不占位） |
| 蚀像寻遗 | 接口 `IconUrl`（`seekSuspicion.icon/imgUrl/picUrl/cover`） | `endfield/card/detail` | 动态（无字段时不接入、不占位） |
| 战争回响 | 接口 `IconUrl`（`warEchoes.seasons[].kvImage/headerImage`） | `endfield/card/detail` | 动态活动封面 |
| 凶行揭明 | 接口 `IconUrl`（`indieHard.indieHardGroups[].icon/imgUrl/picUrl/cover`） | `endfield/card/detail` | 动态（无字段时不接入、不占位） |

### 3.8 网易大神 · 阴阳师福利任务

| 条目 | 图标键 / 资源 | 来源（项目 / URL） | 状态 |
| --- | --- | --- | --- |
| 每日/每周/每月/长期福利任务 | 无 | `rewardBags[]` 无 icon 字段；未找到公开官方福利任务图标源 | **缺失**（不接入、不占位） |

## 4. 后续补图建议

| — 保留历史查证记录；**最终实现以本文顶部与 §1 的 1.0.15 最终口径为准**：以下为最终仍未接入的项（已接入的鸣潮周本/通行证不再列出；上方旧表“缺失/21 个”是补图前历史状态）。
  - 绝区零：每日活跃度、周常任务、刮刮乐、录像店经营、零号空洞悬赏；
  - 崩坏3：每日训练、超弦空间、记忆战场、万象虚境；
  - 鸣潮：冥歌海墟、周常挑战（周本、通行证等级/经验已按 §1 固定第三方来源接入；若日后找到官方授权素材可替换并同步记录）。
  - 明日方舟：每日任务、每周任务、公开招募；
  - 终末地：每日任务、每周任务、通行证等级；
  - 网易大神：阴阳师福利任务。
- 新增素材请记录「来源项目 + 原始 URL + 文件 SHA-256」，并保持「官方素材 / 不自绘」原则。
