# 抽卡「UP／歪」官方口径情报与开源项目调研

调研日期：2026-12-30。目的：停止按常驻名单排除法误判；为六款游戏建立可追溯的档期 UP 名单。本文件是数据源与可行性审计，不代表已完成回填。

## 1. 官方抽卡记录能证明什么

- 原神／星铁／绝区零记录只有物品与 gacha_type（类型编号），没有具体卡池实例 ID，也没有 UP／歪布尔字段。
- 鸣潮记录只有物品、池号、时间等；池号 1 是角色活动唤取的大类，多期及同期多角色共用一个类型号。
- 方舟官方记录：poolId、poolName、charId、charName、rarity、isNew、gachaTs、pos；无 UP 标记。
- 终末地官方记录：物品字段、rarity、gachaTs、seqId、isFree、poolVersion 等；通过 poolId 可关联独立卡池详情，但记录行本身不携带 verdict。

结论：必须用「游戏＋官方池类型＋抽中时间或池实例 ID＋命中物品身份」关联另一份名单。仅凭名字或常驻名单必然误判。

## 2. 已取得的数据源（全部保留于 build/r53-research 与 build/r53-work，不直接随仓库发布他人代码）

### A. PastWind-Zhou/MiHoYo-Gacha-Export（MIT）

- commit: 95fa58e4b00daa6d6048dbe5c56199003f175794
- 路径 src/gachaBanner/genshin.json、hkrpg.json、nap.json，另有 genshin-jilu.json。
- 覆盖：原神 300 条活动角色/武器祈愿（声明1.0–7.2含前瞻）、星铁236条（1.0–4.7）、绝区零146条（1.0–3.3，含重映？需逐条核验）。字段 version/phase/channel/title/start/end/up[]，下半武器多个五星均列入 up。
- 可落地算法：仅对角色活动池顶层五星，以记录时间落在 [start,end] UTC+8 的档期；命中名在该档期所有同时开放角色活动池 UP 并集→UP，否则若确认该时刻有官方活动池在开且名单完整→歪。其它池（常驻/新手/集录/音擎/邦布/未知时段）保持未知。这样动态常驻、后期加入常驻、同名多形态不再靠静态名单。
- 重要限制：来源是 biligame wiki 整理的社区数据，不是米哈游官方数据库。note 自述部分上半开始时间按期推定，ZZZ3.3下半一度取官方公告。正式用于产品前须对每个档期的起止和 up[] 做独立核验；边界日共用时区、换期空档、未来预览版本不得直接当已发生官方事实。genshin-jilu（集录）规则不同，不能套普通角色池并集逻辑。

### B. h-void/wuwa-gacha-export（MIT）

- commit: a9599b9944a5107ae14fc5e7e5f91daef58bf0bd
- metadata/convene-metadata.json：dataVersion 2026.12.27，latestGameVersion 4.0。
- 结构 schemaVersion1：resonators（key→中英文名/resourceId）、phases、standardFiveStarCharIds、extraPools。
- 51 个阶段：47 个常规 phase（poolIds 1角色/2武器）+2 个 collab（poolIds10/11，featuredKeys lucy/rebecca）+2 个 reverb（poolIds12/13）。常规 phase 有 startDate/endDate（日期粒度）与 featuredKeys；可作为按 resourceId 绑定角色活动唤取 UP 的主要候选。
- 必须注意：该开源工具的 stats.rs 仍用 standard_set 做漂移常驻判断，不能照抄它的结论；应使用 phase.featuredKeys 对应的稳定 resourceId。日期只有日粒度，需用官方维护公告补准确起止时间。metadata 同时列未来 4.0 phase 与 collab，不能把「前瞻名单」当已发生记录。武器池没有独立 featured 武器键；不能由角色 keys 直接编造武器歪率。额外/自选/新旅/忆旅池规则不同，保持未知。

### C. RoLingG/endfield-gacha-app（MIT）

- commit: 89317c583f949ac1dc5e0cf2f5bf1bc4bec77bb6
- config/poolConfig/pool_config.json、pool_types.json；App 会从官方卡池详情接口同步 up6Name/up6CharId/up6WeaponId。
- 审计快照 lastUpdate 2026-12-16：21 个角色池，其中18个有 up6，standard/beginner/joint_1_2_2 无单一 up6；23 个武器池均有 up6WeaponId（19个唯一）。
- 可落地：角色 special/rerun 用官方 poolId→up6CharId（优先稳定ID）判六星 UP／非UP；武器 only if 产品确认将申领六星非当期UP称为歪，可用 up6WeaponId 对照，标准/常驻/联合/启程/未知不判。免费六星仍不应用作付费保底锚点，但若显示命中标签需单独明确口径。
- 注意：它同时有 config/poolConfig/pool_config.json 推断和运行时官方接口刷新；需要以官方接口快照并记录获取时间、版本、响应哈希，不能把社区预测字段混入。联合寻访可能多个 UP 或无单 up6，不能判成歪。

### D. Yjun233/akGachaResource 与 FrostN0v0/nonebot-plugin-skland

- akGachaResource main commit tree 获取日2026-12-30，MIT/需核 LICENSE；data/banners_sc.json 354 条，type 分布 double200/single87/joint24/limcel14/limspr8/stdfes8/limsum6/mainfes4/five3，352条有六星 upOperators（scCharName,charId,rarity,isLimited,isShop），metadata generatedAt2026-12-25。
- nonebot-plugin-skland 的成熟做法：官方抽卡记录按 pool_id 分组；优先从 PRTS 镜像 weedy.prts.wiki/gacha_table.json 的 gachaPoolClient[].gachaPoolDetail.detailInfo.upCharInfo/availCharInfo.perCharList 取 charIdList（rarityRank 5=六星），没有 UP 信息才回退可用名单。
- 实际审计：本机访问 prts.wiki/weedy.prts.wiki TLS握手失败；GitHub Kengxxiao/ArknightsGameData 的官方 gacha_table.json 可下载（481435 bytes，470池），但最新记录的 gachaPoolDetail 存在 null，不能假设每个池都有结构化 UP。
- 可落地：建立官方 gachaPoolId→规则类型/开放时间/UP六星 charId 集（PRTS enrich 优先，akGachaResource 交叉核验），用 resourceId 判定。但方舟规则远复杂于简单 50/50：双 UP 标准池、限定池多个六星、联合寻访多 UP、自选池、联动、跨池共享水位。必须分类：多 UP 池只能定义「出了非 UP 六星」而不能声称某固定 50/50 歪；自选池名单因用户选择而变，静态池名单不足，应未知或要求实例选择证据。不能用单一不歪率概括全部规则。

## 3. 风险排名与上线门槛

1. 最高：用社区时间表直接回填却未核验起止、并发池并集与规则。必须先导出离线 verdict 证据：命中身份、时间、匹配官方池实例、官方 UP 名单、来源版本、理由。
2. 高：跨池继承（原神角色活动池共享、星铁限定角色多池共享、终末地部分池跨池共享）不改变单抽 UP 属性，但影响「平均 UP 抽数」归因，不能用某单池独立 pity 算歪率以外的结论。
3. 高：米游未来版本/鸣潮未来 phase 是前瞻不是官方历史事实；产品绑定时间戳只能用已发生记录，仍需标注数据版本。
4. 中：方舟/鸣潮日期粒度、服务器时区、维护换期边界。

## 4. 建议的分阶段实现

- P0（已做）：关闭旧静态名单启发式，未知不输出 verdict，消除确定误判。
- P1：导入并生成带 SHA/来源/revision 的只读 roster catalogs；实现纯函数 verdict resolver 与逐条证据；对米游三游戏和鸣潮角色活动池先启用，附来源限制说明与测试（边界、并发池、动态常驻、未来日期、未知池）。
- P2：终末地官方 poolId→up6 ID 接入；处理 special/rerun/weapon 规则与免费标记。
- P3：方舟按 poolId 绑定 PRTS enrich，规则分类与自选池未知，UI 区分「非 UP 六星」与真正 50/50 歪率；绝不统一显示不歪率。

## 5. 当前状态

本轮完成的是情报搜集与可行性/正确性审计。数据文件在 build/r53-research（三个git仓库）与 build/r53-work（PRTS官方gacha_table、akGachaResource导出、Endfield官方武器wiki目录等）。尚未把这些第三方数据集打包进 APK，也未重新启用任何 verdict。上一轮工作区的全记录显示、手动读取、539官方图片及关闭误判仍在，未发布。
