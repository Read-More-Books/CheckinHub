# CheckinHub Android 1.0.19（versionCode 21）Release 说明

> 真实字段能读就逐条读，读不到就不编造。发布页：https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.19　·　下载资产：CheckinHub-1.0.19.apk

## 这一版是什么

承接同签名正式版 1.0.18（显式卡池、独立面板、Motion v3、新图标全部保留），1.0.19 是**数据可读性与诚实展示补丁**：把已经返回但被丢掉的探索派遣、公开招募等明细真正解析出来；把本地外推、私定评级与未证实语义从“看似实时事实”降回它们应有的位置；用公开证据结构做离线回归。探针不登录、不调用认证接口、不伪造数值，也没有重做 UI 视觉。

逐项 from → to、A/B/C/D 结论、证据等级、仍未解析项与产品优先级见 [数据可读性审计与实现记录](android-data-availability-audit.md)。

## 从聚合到逐项：真实返回的 B 类缺口

- **原神探索派遣**：旧实现只数 Finished、取最近 timer 汇总一条，丢每角色头像与各条状态；expeditions 缺失但 max_expedition_num>0 时会显示合成进度，timer≤0 的非 Finished 也误计完成。现在逐条显示“探索派遣 #N”、从 avatar_side_icon 加载真实头像，保留 status 与原 remained_time；仅 Finished 计完成。Ongoing 显示剩余与按接口秒数换算的预计完成，0/负/缺失/未知只说明待同步或无法判断。缺/null、显式 []、未知 status 不生成整体完成比例；真实 Finished 数才进汇总。
- **星穹铁道探索派遣**：以前只统计列表，忽略 name、avatars；现在容错解析这些字段与 remaining_time/status，逐条展示项目名、真实头像与状态，并保留“仅计数、空数组、缺失、未知、真实完成数”区别。仍然不替 accepted_epedition_num 猜方向，不把合法 expeditions: [] 写成真实 0 条完成或已领取。公开结构 [#61](https://github.com/baiqwerdvd/StarRailUID/pull/61) / [HoYoAPI](https://vermaysha.github.io/hoyoapi/docs/api/interfaces/IHSRExpedition) 是第三方证据。
- **明日方舟公开招募**：旧版仅算 state==2 与其他数量。现在每栏位独立：state=2 标“招募中（state=2）”，解析 startTs、finishTs 与剩余，已过截止仍为 state=2 时只说待重新同步；其他 state 绝不称已完成或可领取。building.hire 单独保留 refreshCount/3 与 completeWorkTime 下次刷新，不本地 +1；3 来自第三方维护常量并已在文案注明。空/缺失/坏类型都有保守空态或未知态。森空岛登录绑定要求不变，未登录不会造栏位。
- **绝区零读对层级与名称**：根级 bounty_commission 优先于旧 hollow_zero 兼容；真实 num/total 0/8000 可展示为悬赏进度，null/不可用不造数。根 survey_points 的公开样例为 null、非空对象子字段无充分契约，故只显示原始形状与不可用，不拿猜测的 num/total 当进度。member_card 从错名“丽都城募”纠正为“绳网会员”，保留 is_open、member_card_state 原文及 exp_time 原始值；不把字符串当 Unix 时间，不猜全枚举。周常改回“丽都周纪”并显示 refresh_time。SaleStateDone 仅待结算、不宣称 RewardClaimable；刮刮卡未知 marker 不再推断未完成。

## 真实性：原值、推算与评级不再混为一谈

- **鸣潮结晶波片**：移除按本机时间把接口 cur 往上补的 live 显示。Current 只取接口原值，Detail 明示“接口原值，未本地外推”；只有接口 refreshTimeStamp 在未来且未满时才换算回满剩余，过期/缺失独立说明。以文档样例说明：旧公式会把历史 cur=146 的样本外推成更高值，新实现始终保留 146；回归用动态时间分别验证未来、过期、缺失与满值边界。
- **明日方舟理智**：移除 lastApAddTime 每 360 秒本地补理智以及缺失/过期时 now+(max-current)*360 造回满倒计时。Current/Max 只取 ap 原值；仅 completeRecoveryTime 在未来的回满剩余可显示，过期/缺失明示，已有真实满值不画倒计时。
- **终末地战争回响**：不再用历史赛季/周填补当前空白，也不再用 stars≥9→S+ 等私定阈值冒充官方评级；只显示接口原始 stars、赛季/周名与 allPlusTasks（兼容 all_plus_tasks）原始布尔，Max=0 不生成比例条。无当前区间、缺 stars/plus 时保守说明，不回退到旧高分周。_rating 是 [nonebot-plugin-skland](https://raw.githubusercontent.com/FrostN0v0/nonebot-plugin-skland/master/nonebot_plugin_skland/schemas/endfield/war_echoes.py) 的社区派生，不是游戏官方等级；[aKef](https://raw.githubusercontent.com/ShresthVaibhav/akef/main/akef/models/card.py) 模型只证实原始字段。

## 证据与离线回归

- 固定公开依据：[UIGF mihoyo-api-collect 采集](https://raw.githubusercontent.com/UIGF-org/mihoyo-api-collect/be9e975a797110fffa80bdfa989d812f08274f5a/hoyolab/user/game_account_info.md)（原神/星铁/绝区零字段与样例）、[HoYoAPI 类型](https://vermaysha.github.io/hoyoapi/docs/api/interfaces/IGenshinDailyNote)、[Kuro-API-Collection](https://github.com/TomyJan/Kuro-API-Collection)、[skland-api recruit](https://raw.githubusercontent.com/nemowang2003/skland-api/main/src/skland_api/modules/recruit.py) 与 [hire schema](https://raw.githubusercontent.com/nemowang2003/skland-api/main/src/skland_api/schemas/arknights/buildings/hire.py)、[OneDragon ZZZ 参考](https://github.com/OneDragon-Anything/ZenlessZoneZero-OneDragon/blob/2bbf1338967bd88f535a72e588c9a84cae82e642/skills/zzz-od-official-api/references/%E7%B1%B3%E6%B8%B8%E7%A4%BE/game-record.md)。
- 新增 [Round4DataAvailabilityTests.cs](../tests/CheckinHub.Tests/Round4DataAvailabilityTests.cs) 与 [Fixtures](../tests/CheckinHub.Tests/Fixtures/README.md)：纯离线、无网络/凭据/UID，仅第三方公开结构或 schema-shaped 样本。fixture 头像用 example.invalid，部分时间/数值为覆盖边界的派生测试数据；它们不是本账号抓包，不证明每账号/当前线上实际必返。
- **全量实测**：dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release → 退出码 0，**RESULT passed=70 failed=0**（原 47 + 新增 23 组）。覆盖逐条与汇总、正常/多个/空/缺失/未知/坏类型/边界、过期与未来时间戳、根/旧路径与不回退历史。
- 回归未删除 1.0.18 的卡池分类/独立分区/Motion v3/launcher 图标合同或旧状态语义；仅将旧断言里已被公开证据推翻的“SaleStateDone 可领”“丽都城募”“周常任务”和聚合式招募期望更正为事实口径。未新增依赖、未改 UI 动效与资源。

## 本地构建、归档与签名

- **正式 Release 构建**：dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal --nologo → 退出码 0，**0 errors / 112 warnings**，耗时 00:01:14.31。沿用工程 Release 的 build/keystore/release.keystore、AOT 与裁剪；版本项目值升为 1.0.19 / versionCode 21，应用内版本回退常量同步。
- **归档 APK**：dist/android/CheckinHub-1.0.19.apk，与 Signed 构建输出逐字节一致（cmp 退出 0），**18,028,532 bytes（约 17.19 MiB）**，SHA-256 **b95f858b7279cea869170b4a82b417b1e4a8cbeb704cd600f97af16d093533e7**。
- **包元数据**（aapt2 dump badging）：com.checkinhub.app，versionCode 21，versionName 1.0.19，minSdk 24，targetSdk/compileSdk 36，application-label CheckinHub，native-code arm64-v8a / x86_64。
- **签名**（apksigner verify --verbose --print-certs，退出 0）：Verifies；APK Signature Scheme v2 true、v3 true（v1/v3.1/v4 false），单一签名者 CN=CheckinHub, O=Read-More-Books, C=CN，RSA 4096，证书 SHA-256 7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4，与 1.0.18 正式包相同。
- 1.0.18 与更早的正式归档、tag、Release 说明未替换；发布前复核旧 1.0.18 SHA-256 仍是 466952cd36b0eb1ec3a2eb0b9a1fcacc157a788b2621a5f46992b76b21f0a456。

## 升级与未实测边界

- **1.0.15–1.0.18 → 1.0.19**：同包名、同正式证书，可手动覆盖安装或走既有应用内更新校验，正常保留本地数据；1.0.14 及更早调试签名仍需卸载重装（清本地账号及历史）。未放宽更新签名/包名/版本检查。
- **未用真实账号登录验证**：没有可用真机/模拟器或经同意的测试账号会话；未测试真机渲染新行/头像加载、各账号实际字段组合、当前游戏线上枚举是否新增、风控频率/令牌有效期、应用内下载安装。自动回归是离线字段/状态合同，不是线上实测。风控/绑定失效仍按现有 C 类错误提示并推荐官方游戏内/官方战绩页；没有绕过人机验证。
- 首轮审计中保留的 B/D 待后续：战双宿舍/活跃/囚笼等已返回字段、网易多 taskResults、ZZZ temple_running 等细项尚未在本次扩大实现；survey 非空子结构与会员枚举仍 D；不会以 0、随机值或假倒计时填充。

## 发布后独立核验（2026-12-24 UTC）

- **源码与标签**：发布提交 `0f72ab615dcfd265eb148dce16cd1b060c8d22a3` 已推送到 `origin/main`。`git push origin v1.0.19` 创建 annotated tag：远端对象 `86c9dc6043caa5bd87744f09f218910266e4740e`，`refs/tags/v1.0.19^{}` 解引用到同一发布提交；既有 `v1.0.18` tag 对象 `9749c213…` 仍指向 `f69511d6…`，未移动或覆盖。
- **GitHub Release**：发布 API 返回 numeric id **496247875**、node id `RE_kwDOWTPAn84dlCRD`、tag `v1.0.19`、名称 `CheckinHub v1.0.19`，`draft=false`、`prerelease=false`、`target_commitish=main`、`published_at=2026-12-24T14:53:14Z`；[公开 Release 页面](https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.19)。随后读取 `repos/Read-More-Books/CheckinHub/releases/latest` 返回同一 id/tag、两个布尔仍为 false；releases 列表中 v1.0.19 仅一条，无残留 draft。
- **公开资产**：asset id **935087507**（node id `RA_kwDOWTPAn843vE2T`），名称 `CheckinHub-1.0.19.apk`，`state=uploaded`，Content-Type `application/vnd.android.package-archive`，**18,028,532 bytes**，API digest `sha256:b95f858b7279cea869170b4a82b417b1e4a8cbeb704cd600f97af16d093533e7`。
- **无认证回下载与独立验包**：对公开 `releases/download/v1.0.19/CheckinHub-1.0.19.apk` 地址发起不带认证的下载，最终 HTTP 200、Content-Length 18,028,532。回下载文件 SHA-256 同为 `b95f858b…d093533e7`；与本地归档逐字节比较 `cmp` 退出 0；归档与 Signed 构建输出此前也已 `cmp` 退出 0，三者一致。对**回下载文件**重跑 aapt2：`com.checkinhub.app versionCode=21 versionName=1.0.19`；重跑 apksigner：Verifies、v2/v3 true、单一签名者证书 SHA-256 `7f9e5d08…f090ad4`，与旧正式包一致。
- **旧版本保留**：API 回读 v1.0.18 Release id **496213032**（published `2026-12-24T14:23:01Z`），asset id `934940421`、`CheckinHub-1.0.18.apk`、18,016,244 bytes、digest `sha256:466952cd…1f0a456`、uploaded；v1.0.17 Release id **496152122**，asset id `934686810`、`CheckinHub-1.0.17.apk`、18,519,980 bytes、digest `sha256:b17a6019…d4d2c0ac`、uploaded。两者 draft/prerelease 均 false；本地归档 1.0.17/1.0.18 SHA-256 与各自 digest 仍一致，未替换旧资产。
- **边界**：以上核验了发布引用、公开可下载性、文件完整性、版本与签名一致性；不是实体手机、真实账号登录或应用内更新流程的实测。
