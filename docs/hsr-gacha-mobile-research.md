# 崩坏：星穹铁道抽卡记录：手机端读取方式调研

检索时间：2027-01-01（本机时间）。范围：只使用手机的读取路线，优先不进入云游戏、不进入游戏本体；同时收录开源与闭源工具、社区教程、官方公告与协议实现。本文只做调研，不改 CheckinHub 代码，未使用真实账号抓取或验证任何凭据。

## 0. 结论先说

1. **想把“完整逐抽”（含三星、四星、五星、每抽时间、常驻/限定/联动分池）从官方抽卡接口读出来，目前所有可靠实现都仍需要官方历史页产生的长 `authkey`。** 这个链接只能在官方历史页（游戏本体或官方云游戏网页）打开一次时产生；手机上有多种办法把它取出来，不需要电脑，但首次获取绕不开“打开一次历史页”。
2. **确实存在一条“完全不用进游戏、也不用云游戏”的手机路线，但只能拿到五星与垫抽统计，不是完整逐抽。** 这是官方“跃迁记录统计”/HoYoLAB 同源网页接口：用米游社/HoYoLAB 登录 Cookie（必要时 stoken 刷新）换取 `e_hkrpg_token`，再调用 `brief`、`pool_stat`、`five_star_list`。返回官方五星列表、官方 `is_up`（是否 UP）标记、每个五星垫了多少抽、当前垫抽、以及各卡池的抽取次数与 UP 统计。**没有四星/三星逐抽明细**。
3. **现有 CheckinHub 的星铁“云游戏自动读取”属于路线 C（官方云游戏 WebView 旁听），不是唯一路线。** 如果目标是尽量不进云游戏，首选把路线 A 做成免游戏/免云的官方统计来源；完整逐抽改为引导用户用开源工具 Ascent / HoYoGet Next 等在**本机游戏**里打开一次历史页取链后粘贴，或接入同类按钮。
4. **旧的 `stoken → genAuthKey` 短授权对完整 `getGachaLog` 仍然不可用。** 本仓库 [hsr-authkey-validation-report.md](hsr-authkey-validation-report.md) 记录的真实测试是：genAuthKey 返回 200/retcode 0，但普通四池与联动两池全部 `retcode=-100 authkey error`。路线 A 是另一个网页统计接口，不能与完整抽卡接口混为一谈，也不能把路线 A 的宣传成“登录直读完整记录”。

## 1. 路线总览

| 路线 | 只用手机 | 需要进云游戏 | 需要进游戏本体 | 需要电脑 | 数据完整度 | 开源情况 |
| --- | --- | --- | --- | --- | --- | --- |
| A. 官方小程序/HoYoLAB 跃迁统计接口（Cookie + e_hkrpg_token） | 是 | 否 | 否 | 否 | 仅五星逐次、官方 UP 标记、垫抽、池统计；无三四星逐抽 | 有完整开源协议实现（genshin.py、xhh-TL） |
| B. 本机游戏打开历史页 + Android 日志捕获（Ascent 等） | 是 | 否 | 是（打开一次历史页） | 否 | 完整逐抽（含三四五星、时间、池类型） | Ascent、HoYoGet Next、wish-export、Android Tool Suite 均开源 |
| C. 官方云游戏 + 手机浏览器书签/WebView 旁听 | 是 | 是 | 否 | 否 | 完整逐抽 | 教程公开；HoYoGet Next/CheckinHub 开源实现 |
| D. iOS Stream 本地 VPN/证书抓包（本机游戏） | 是 | 否 | 是（打开一次历史页） | 否 | 完整逐抽 | Stream 闭源 |
| E. 已用过第三方云端小程序后的导出（小助手/工坊） | 是 | 否（但首次同步仍需链接） | 否（但首次仍需取链） | 否 | 小助手可导出四池完整 JSON；工坊只有五星+UP+四星总数 | 闭源第三方云服务 |
| F. Hoyo Buddy/非小酋/小黑盒等分析平台 | 是（分析） | 通常仍需先取链 | 取链环节通常仍需 | 部分教程给 PC 脚本 | 取决于导入的链接/文件 | 多为闭源服务 |

## 2. 路线 A：官方“跃迁记录统计”接口（公开源码可复现的免游戏/免云路线，但只到五星）

### 2.1 官方功能来源与边界

- 官方在 4.5 版本更新公告中上线微信小程序【跃迁记录统计】：绑定游戏账号后，在小程序首页查看**最近的 5 星角色/光锥跃迁记录**，点查看详情可看各类跃迁的详细记录，如已获取的 5 星角色/光锥累计跃迁次数统计。
  - 转载：[17173《更新电台 V4.5 挥掷千星的筹码》](https://news.17173.com/content/08222026/181315751.shtml)
  - 官方公众号原文（微信环境可能要求验证）：[小程序跃迁记录统计功能上线](http://mp.weixin.qq.com/s?__biz=MzkwNzI2NTQ2OA==&mid=2247571484&idx=2&sn=4bd28fb883a108b92580a95c1ccceee4)
  - 另一篇官方工具说明（搜索摘要）：最近获取五星汇总最多 15 个；跃迁次数统计仅展示近 3 个游戏版本；累计 43 抽、20 抽这类数据；5 星获取记录可查看最近 12 个月；数据更新有 1～2 小时延迟。
- 社区用户转述：官方小程序只展示五星获取记录、近 12 个月、最多最近 15 个；近版本次数统计；部分活动池（角色/光锥联动等）分开列。
- 结论：**官方这个功能从设计上就是“五星统计”，不是完整逐抽历史**。适合回答“什么时候必定出金（当前垫抽）”“这个五星歪没歪（官方 is_up）”“某池抽了多少发”，不能拿来做全部三四星明细。

### 2.2 开源协议实现与接口事实

**seriaati/genshin.py（MIT，Python 异步米游社/HoYoLAB API 封装）** 把它做成正式组件，文档与源码最清晰：

- 文档：[docs/hsr_warp_records.md](https://github.com/seriaati/genshin.py/blob/master/docs/hsr_warp_records.md)
  - 原文说明：这是 HoYoLAB feature，展示 recently obtained 5-star items、per-banner warp counts、each banner type 的 5-star items 与 current pity。
  - 文档示例给出四个方法：`get_starrail_warp_brief()`、`get_starrail_warp_pool_stats(banner)`、`get_starrail_five_star_warps(banner)`；注释明确 “All pages are fetched, so this returns every 5-star item ever obtained from the given banner type.”（最终以官方窗口为准，见下）
- 组件源码：[genshin/client/components/hsr_warp_records.py](https://github.com/seriaati/genshin.py/blob/master/genshin/client/components/hsr_warp_records.py)
- 响应模型：[genshin/models/starrail/warp_records.py](https://github.com/seriaati/genshin.py/blob/master/genshin/models/starrail/warp_records.py)
- 路由：[genshin/client/routes.py](https://github.com/seriaati/genshin.py/blob/master/genshin/client/routes.py)（`HKRPG_GACHA_RECORD_URL`、`BADGE_LOGIN_URL`）
- 鉴权：[genshin/client/components/badge.py](https://github.com/seriaati/genshin.py/blob/master/genshin/client/components/badge.py)

接口与模型（截至检索时的 master）：

| 项 | 内容 |
| --- | --- |
| 国内统计接口基址 | `https://api-takumi.mihoyo.com/event/rpg_gacha_record`（genshin.py）；miao-plugin PR 使用 `https://act-api-takumi.mihoyo.com/event/rpg_gacha_record`，两者都有公开实现，建议以实际可达为准 |
| 海外统计接口基址 | `https://sg-act-public-api.hoyolab.com/event/rpg_gacha_record` |
| 国内 badge 登录 | `POST https://api-takumi.mihoyo.com/common/badge/v1/login/account` |
| 海外 badge 登录 | `POST https://sg-act-public-api.hoyolab.com/common/badge/v1/login/account` |
| badge 请求体 | `game_biz`（国服 `hkrpg_cn`，海外按区服 prod game biz）、`lang`、`region`（如 `prod_gf_cn`）、`uid` |
| badge 之后拿到的 Cookie | 响应 Set-Cookie 下发 `e_hkrpg_token`，同时还有 `e_lrsag`、`SERVERID` 等辅助 Cookie；genshin.py 注释称 token 约 48 小时有效 |
| `brief` | 所有池最近获得的五星：`version_id`、`items[]`，每项含 `item`（item_id/name/icon/big_icon/item_type/rarity）与 `count` |
| `pool_stat?gacha_type=...` | 某池类型下每个卡池：`gacha_id`（模型字段 banner_id）、`version`、`pool_name`（模型字段 name）、`total_count`（该池总抽数）、`up_count`、`up_item`（可能为空） |
| `five_star_list?gacha_type=...&version_id=...&max_id=...` | 分页返回：`list[]`、`has_more`、`version_id`、`next_max_id`。有物品的条目是五星：`id`、`uuid`、`item`、`is_up`（官方是否 UP）、`gacha_count`（出这个五星垫了多少抽）；**没有 `got_item` 的那一行是在途垫抽**，`gacha_count` 即当前保底进度 |
| 六个池的 `gacha_type` 字符串 | `GachaType_AvatarUp`（角色活动 11）、`GachaType_EquipmentUp`（光锥活动 12）、`GachaType_Standard`（常驻 1）、`GachaType_Newbie`（新手 2）、`GachaType_CollabAvatarUp`（联动角色 21）、`GachaType_CollabEquipmentUp`（联动光锥 22） |
| 国服请求头 | badge 与统计接口需要米游社 DS 签名头（`x-rpc-lang` / `x-rpc-language` 等），genshin.py `_badge_headers` 调用 `ds.get_ds_headers`；miao-plugin PR 直接带 `Cookie`、`Origin: https://act.mihoyo.com`、`Referer: https://act.mihoyo.com/sr/event/gt-aio/gacha-records/index.html` 和移动 UA |
| 关键坑 | genshin.py 代码明确：badge login 会拒绝带着 `x-rpc-device_id` 铸造出来的 token，因此调用 badge login 时必须临时去掉 `x-rpc-device_id`；国内 badge token 失效（-100）时若保存了 `stoken`，可用它刷新 cookie token 后重试一次 |
| 官方 H5 页面 | `https://act.mihoyo.com/sr/event/gt-aio/gacha-records/index.html`（HTTP 200，SPA 壳；Referer 即此页） |

**鉴权流程（手机 App 可直接原生实现，无需 WebView 进游戏）：**

1. 用户通过官方米游社/HoYoLAB 扫码/短信/密码登录，拿到网页登录态 Cookie（至少 cookie token，如 `ltoken`/`ltuid`；要自动续期还需 `stoken`）。
2. 国内按米游社 DS 规则，带登录 Cookie、去掉 `x-rpc-device-id`，POST badge login 换 `e_hkrpg_token`；海外实现不需要国内 DS，直接带对应登录 Cookie。
3. 带登录 Cookie + `e_hkrpg_token` GET `pool_stat`、`brief`、`five_star_list`，按 `has_more` 用 `version_id` 与 `next_max_id` 翻页。
4. 若业务只展示五星/垫抽/UP 标记，做到这里就能在手机原生应用里完成，全程不打开游戏、不打开云游戏、不需要 authkey。

**其他开源佐证：**

- [cchanlan/xhh-TL（MIT，Yunzai 插件）](https://github.com/cchanlan/xhh-TL) 的 [docs/usage.md 星铁抽卡记录一节](https://github.com/cchanlan/xhh-TL/blob/master/docs/usage.md#星铁抽卡记录) 写明：走 stoken 换 `e_hkrpg_token`，**不需要抽卡链接、不需要 authkey**；六个池全拉（角色/光锥/联动角色/联动光锥/新手/常驻），小程序接口只给五星和垫抽。它还直言：为了总抽数与保底成立，五星之间用三星占位补足，代价是“未出四星”偏大，四星统计仍得靠链接或导入。
- [yoimiya-kokomi/miao-plugin PR #1337](https://github.com/yoimiya-kokomi/miao-plugin/pull/1337)（标题“feat: 星铁抽卡记录更新与导入”，状态 closed、未合并，2026-11-22 创建；改动 12 文件 +1736/-25）：PR 正文写“使用已绑定 CK（或扫码登录的 stoken）从米游社抽卡记录接口拉取五星与垫抽，无需抽卡链接”；同时又保留“发送星铁抽卡链接拉取完整逐抽记录”。补丁里 `SrGachaApi.js` 的 `fetchFiveStars`、`fetchPoolStat`、`badgeLogin` 正是上述三个端点与 badge login。维护者评论明确：“那个接口给的抽卡记录没有四星，不建议使用”。这既能证明路线存在，也直接限定了它不能做完整逐抽。
- 搜索到的 [Axiu-Plugin 文档](https://gitcode.com/AxiuCN/Axiu-Plugin/tree/master) 也写：`*更新星铁抽卡记录：官方小程序接口 + badge login，拉 6 个池的五星 / 垫抽 / 池统计，镜像进 srJson`，与上面一致。

### 2.3 路线 A 的能力边界（必须对用户明示）

- **有**：五星角色/光锥逐次记录；官方 `is_up` 是否 UP（比第三方按 UP 名单推断更权威）；每个五星消耗抽数 `gacha_count`；当前池的垫抽（在途行）；各卡池的总抽数、UP 次数、UP 物品与池名/版本；新手/常驻/角色活动/光锥活动/两个联动共六类。
- **没有**：三星与四星的逐抽名称/时间/抽数；完整逐抽时间线；不能从该接口得到“每一条四星是什么”。把五星之间填三星占位只能伪造出抽数，不能恢复真实低星记录，属于错误数据，不应在 CheckinHub 中这么做。
- **窗口限制**：官方小程序公告说最近 12 个月、最多 15 个最近五星、次数仅近几个版本，且统计有 1～2 小时延迟；`five_star_list` 的公开实现称会翻完所有页，但 xhh-TL 文档仍把它称为“官方窗口”，并说强制重建会删除窗口外历史。因此不能承诺“开服至今全部五星”；真实窗口以账号/区服/版本返回的 `has_more` 与 `version_id` 为准。
- **凭据敏感性**：Cookie/stoken/`e_hkrpg_token` 能读取账号游戏数据；只应发往官方域名，不应交给第三方服务器。手机 App 可只在内存使用 cookie token，必要时用 stoken 刷新；`e_hkrpg_token` 有有效期、会过期。
- **证据等级**：以上来自公开源码/文档/官方公告；我没有用真实账号实际调用过该端点，也没有在本机验证当前线上 retcode。接口是官方网页/小程序内部接口，未承诺长期稳定。

## 3. 路线 B：本机游戏 + 手机端日志捕获（免云、免电脑，但需打开一次游戏历史页）

### 3.1 原理

星铁手机客户端在打开 `跃迁 → 查看详情 → 历史记录` 时，Unity WebView 会把含 `authkey` 的官方历史页/接口 URL 打印进 Android 系统日志 logcat。手机上的捕获工具通过以下任一权限读取 logcat 并用正则提取：

- Shizuku（无线调试启动的 shell 权限，不需要 Root）；
- Root；
- Android 11+ 无线调试配对协议（Ascent 直接模拟 ADB pairing/connect，自行开 shell 读 logcat，不需要 Shizuku）。

拿到完整 URL 后，不依赖捕获工具自带的解析：CheckinHub 已有 `HsrGachaProtocol` 可直接消费该 URL。普通四池走 `/common/hkrpg_gacha_record/api/getGachaLog`，联动角色/光锥（21/22）走 `/common/hkrpg_gacha_record/api/getLdGachaLog`；每页 `size=20`，下一页用上一页最后一条 `id` 作 `end_id`；返回完整逐抽记录（id、uid、gacha_type、item_id、name、item_type、rank_type 3/4/5、time、gacha_id 等）。

### 3.2 可用开源工具

1. **[4o3F/Ascent](https://github.com/4o3F/Ascent)（AGPL-3.0，Flutter/Dart + Rust，Android）**
   - README：`A tool for retrieving wish link from Mihoyo games on Android with single device, no Root or PC required.` 通过模拟 ADB 无线调试配对/连接，读取 Unity WebView 日志并过滤历史 URL。
   - 支持品牌（README）：Xiaomi、Honor、Samsung、Vivo/iQOO（仅 Android 14，其他版本需与客服交互等限制）、多数品牌；Huawei/Honor 无无线调试需 PC 开启的机型不在支持范围。最新 release v2.5.1-beta.1（2026-12-04）有 arm64-v8a/armeabi-v7a/x86_64/universal APK。
   - 非小酋《[星铁跃迁记录怎么导入？Windows、安卓和 iPhone 取链指南](https://feixiaoqiu.com/guides/star-rail-import.html)》（更新于 2026-12-31）明确：**安卓手机用 Ascent，需要无线调试；按教程配对连接后，打开游戏里的跃迁历史，列表加载完回到 Ascent 复制链接，随后关闭无线调试。**
   - 源码 `lib/main.dart` 还支持接收分享进来的文件（`android.intent.action.SEND`）作为 System Trace/日志文本过滤；对没有无线调试或不想常驻无线调试的设备，社区 gist 提供通过 Android 开发者选项“系统跟踪/System Tracing”保存跟踪文件，再分享给 Ascent 读取链接的备选法（[Mirai0009 的追踪文件说明](https://gist.github.com/Mirai0009/074ab719abe7b6362c277b7d172149ab)、[Ascent 无线调试指南](https://gist.github.com/Mirai0009/8615e52e09083de9c0ea2dc00dc62ea8)）。
   - 实测限制：需要打开游戏历史页并翻到列表出现；不同厂商系统可能有后台/通知/无线调试限制。

2. **[VanillaNahida/HoYoGet-Next](https://github.com/VanillaNahida/HoYoGet-Next)（GPL-3.0，Kotlin + Compose，Android 7.0+）**
   - README：三种方式一套应用——账号登录（仅原神/绝区零）、ADB 获取（全部米游，支持 Shizuku / Stellar / Root）、云游戏获取（原神/崩铁）。
   - ADB 获取：通过 Shizuku/Stellar 的 AIDL 用户服务（或 Root）执行 `logcat -d`，正则提取含 authkey 的链接复制到剪贴板；分段轮询避开 Binder 1MB 限制，兼容模式适配部分机型。**明确警告：没有在游戏内真正打开过抽卡记录页，日志里不会出现 authkey。**
   - 对星铁来说它不能账号登录直读；免云路线就是用它的 ADB 方式在本地游戏里打开一次历史页。
   - 另有原版 HoYoGet（`com.playerdeveloper.yuanshenget`，作者 masm611；第三方 APK 分发，公开页面未给出源码）。Next 是按原版行为独立重写、去广告/统计的开源版，可审计性更好。

3. **[KOW-tools/wish-export](https://github.com/KOW-tools/wish-export)（MIT，Kotlin，Android 8.0+）**
   - README：支持 Genshin Impact、Honkai: Star Rail、Zenless Zone Zero；需要 Shizuku 或 Root。
   - 操作：打开 Wish Export 选 Shizuku/Root → Capture → 打开游戏进入抽卡/跃迁历史页 → 等待找到 URL → 复制 → 粘贴到分析器。
   - 源码 `LogcatCaptureService.kt` 用 `logcat` 流式读取，`GameConfig.kt` 用通用正则 `https://\S+\.(?:mihoyo|hoyoverse)\.com/\S*authkey=\S+` 同时匹配三游戏；因此 HSR 链接同样可抓。

4. **[android-tool-suite/plugin-gacha-analysis](https://github.com/android-tool-suite/plugin-gacha-analysis) + [宿主 App](https://github.com/android-tool-suite/app) + [plugin-shizuku-auth](https://github.com/android-tool-suite/plugin-shizuku-auth)（源码公开，仓库快照未见 LICENSE 文件）**
   - 插件 README：原神/星铁抽卡记录插件，format v3 Web Tool，需装宿主并从仓库装插件；提供四种链接获取方式（原神国服米游社登录、近期系统日志、官方云游戏、手动粘贴）；星铁用前三种（登录仅原神）。
   - 工作方式：`plugin-shizuku-auth` 的 `SystemLogSearch.java` 在 Shizuku 提供的 shell 下执行 `/system/bin/logcat -d -v raw -e <terms>`，可按时间范围过滤；gacha 插件 `src/web/network.js` 的 `fromSystemLogs()` 检索 `auth_appid=webview_gacha` / `authkey=` 匹配行，取最新匹配并解析 URL；默认搜索系统仍保留的全部日志，也可选 5 分钟/30 分钟/2 小时/24 小时；被系统覆盖的日志无法恢复。
   - 缺点：安装与权限链较长（宿主 + Shizuku 授权插件 + gacha 插件 + Shizuku 本体），且是较新的项目；优点：开源可审计、说明较严谨。

### 3.3 路线 B 的边界

- 不需要云游戏，不需要电脑，不需要把账号密码/ Cookie 交给任何第三方服务器（Shizuku/Ascent 都在本机读 logcat）。
- 仍要进入游戏本体并打开一次历史页；这是获取官方长 `authkey` 的源头。若日志已被轮转清空且没保存旧链接，就必须再进一次游戏。
- 链接含 authkey，等同临时授权，不要发群/截图/第三方代取。链接会过期、限频；官方完整记录接口有查询窗口（社区常说 180 天，当前以官方实际返回为准），过期旧记录无法靠重新取链找回。
- 若接入 CheckinHub：Ascent 是 AGPL-3.0、HoYoGet-Next 是 GPL-3.0、wish-export 是 MIT；直接复制 AGPL/GPL 代码会带来开源许可义务。更稳妥的是让用户用这些工具取链后粘贴到 CheckinHub，或独立实现取链逻辑/仅做接口衔接并遵守许可证。

## 4. 路线 C：官方云游戏 + 手机端取链（免游戏本体，但用云游戏）

如果手机没有无线调试/不愿装 Shizuku，仍可完全不装游戏本体、只用官方云游戏网页：

1. 手机浏览器（安卓用 Via 等支持地址栏 JavaScript 的浏览器）打开官方云游戏 `https://sr.mihoyo.com/cloud` 并登录；
2. 进入游戏后打开 `跃迁 → 查看详情 → 历史记录`，等记录加载；
3. 在浏览器地址栏运行读取 iframe `src` 并弹窗复制的脚本；iOS 用 Safari + 快捷指令；PC 用开发者工具控制台；完成后复制弹出的完整链接。
   - 教程：[故与南辞《崩坏：星穹铁道抽卡链接获取教程》](https://b.storyo.cn/archives/srlink)（更新于 2026-08-26）。原文脚本：`javascript:(function(){var e=document.querySelector("iframe");if(e){console.log(e.src);prompt("请全选复制以下链接：", e.src);}else{console.error("没有找到抽卡链接，请点击跃迁里的查看详情！");}})();`
4. 或使用内置 WebView 的应用（HoYoGet-Next 云游戏获取，原神/崩铁；CheckinHub 当前星铁云游戏自动读取），在 WebView `shouldInterceptRequest` 旁听官方历史请求自动截取；以及非小酋网页教程对云端场景的说明。

缺点：需要官方云排队、登录和云内操作，网络/画质/时长受云服务影响；用户明确想尽量避开的就是这一步。它仍是“完整逐抽”在没有本机日志捕获时的手机内备选。

## 5. 路线 D：iOS 本地 VPN/HTTPS 抓包（本机游戏，无电脑无云）

- 非小酋星铁指南写明：**iPhone/iPad 使用 Stream，需要在这台设备安装游戏并设置 VPN 和信任证书**；步骤为：App Store 安装 Stream → 按应用内 HTTPS 抓包说明安装 CA 证书并在“设置 → 通用 → 关于本机 → 证书信任设置”信任 → 开始抓包 → 打开游戏 `跃迁 → 查看详情 → 历史记录` 等加载 → 停止抓包 → 打开抓包历史最新记录，按官方域名筛选（国服 `public-operation-hkrpg.mihoyo.com`，国际服 `public-operation-hkrpg-sg.hoyoverse.com`）→ 找到路径 `/common/hkrpg_gacha_record/api/getGachaLog`（联动 `/getLdGachaLog`）的请求 → 复制完整请求 URL → 停止抓包、关闭 VPN、按需移除临时证书。
- 工具：[Stream（App Store，闭源）](https://apps.apple.com/cn/app/stream/id1312141691)。社区小红书/小黑盒跃迁分析教程也反馈 Stream 证书必须在“VPN 与设备管理”里安装并信任，否则只看到域名/失败。
- 同类闭源 iOS 抓包工具（Quantumult X、Thor 等）理论上可做 HTTPS MITM，但本次检索到的星铁具体教程明确用的是 Stream；未逐一验证其它工具对星铁页面的兼容性。
- 安卓若愿意装 CA 证书也可用 HttpCanary/Reqable 等抓包，但 Ascent/Shizuku 路线不需要全局 VPN/证书，更省事。

## 6. 路线 E：第三方云端小程序的存档/导出（已用过才有效）

这两者都是闭源第三方微信小程序，不是官方新入口；它们能帮“已经同步过”的玩家导出旧记录，但首次数据仍来自官方链接/游戏历史。

1. **星铁小助手（小程序，社区常称“小助手”）**
   - xhh-TL 文档说：在“星铁小助手”小程序点“同步云端 → 导出 JSON”，私聊发送文件即可导入；导出为四池完整逐抽 JSON，含三星/四星；联动记录按每条卡池类型分开。
   - 搜索到的教程/用户反馈：小程序要求输入抽卡分析地址（官方链接）分析；成功查询后系统将记录保存到云端并合并历史，以保存超过一年/180 天的记录；查询页截图显示输入框示例为 `https://api-takumi.mihoyo.com/common/gacha_record/api/getGachaLog..#/log`。
   - 结论：**手机端提取已保存记录可以完全不开游戏/云**，但前提是之前在该小程序里同步过；首次同步仍要官方链接。数据在第三方云端，隐私与长期可用性取决于该闭源服务。

2. **星穹工坊（崩坏星穹铁道工坊，小程序/公众号）**
   - xhh-TL 文档说：工坊导入只查询本人已绑定的 UID，补历史五星与 UP 标记；不拿旧云端垫抽覆盖新进度；未找到记录需先在“星穹工坊”小程序同步云端记录；工坊提供四星总数但没有四星逐抽明细，四星仍以文件或游戏链接为准；联动 `rd_card_*` 对应 21/22 池。
   - 社区 NGA 讨论：工坊从开服到现在的记录可保留（需一直使用/定期同步），小程序记录一般有保存期限；未定期同步过的更早记录无法凭空恢复。
   - 结论：适合补历史五星/UP，不足以当完整逐抽来源。

## 7. 路线 F：分析/导入平台（不是独立取链方式）

- **Hoyo Buddy（Discord bot，开源底座 seriaati/hoyo-buddy）**：功能表显示 `/gacha-log` 支持原神/星铁/绝区零；但[官方文档“抽卡记录网址”](https://docs.hb.seria.moe/zh-cn/gacha-log/) 仍是教用户先获取很长的抽卡记录网址（PC 给 PowerShell 脚本，iOS/安卓给视频教程），再把网址交给 bot。它不做星铁免链接登录直读，[studiobutter/gacha-stuff](https://github.com/studiobutter/gacha-stuff) 也只是 PC PowerShell 取链脚本集合。
- **非小酋（feixiaoqiu.com）**：星铁网页版明确“只支持用官方跃迁查询链接导入”，米游社扫码仅原神国服；安卓取链用 Ascent，iPhone 用 Stream。它是分析器/存档器，不是取链器。
- **StarRailStation、Gacha Tracker 等**：同样要粘贴官方 URL、上传 UIGF/SRGF 文件，或按教程先用脚本取链；没有查到手机端免游戏/免云直读星铁完整记录的实现。
- **小黑盒**：闭源 App，有星铁跃迁分析；iOS 教程显示需要 Stream HTTPS 抓包证书后才能用，说明它同样依赖用户从官方历史页取到请求/链接；不是独立数据源。
- **miao-plugin / Axiu 等 Yunzai 机器人插件**：可在电脑/服务器侧用路线 A 拉五星与垫抽，或粘贴链接拉完整逐抽、导入小助手/工坊文件；属于 bot 后端，不是纯手机方案，但代码可作为协议参考。

## 8. 只在电脑上跑、不符合“只用手机”的工具（作为对照）

| 项目 | 平台/方式 | 为什么不符合 |
| --- | --- | --- |
| [biuuu/star-rail-warp-export](https://github.com/biuuu/star-rail-warp-export)（MIT） | Windows Electron；读游戏日志或代理模式取 authKey | 需 Windows 64 位，非手机 |
| [lgou2w/HoYo.Gacha](https://github.com/lgou2w/HoYo.Gacha)（MIT/Apache-2.0） | Windows 10 Tauri；读 Chromium 硬盘缓存取链接 | 需 Windows/WebView2；支持星铁完整记录，协议可参考 |
| [TremblingMoeNew/StarRailWarpObserve](https://github.com/TremblingMoeNew/StarRailWarpObserve)（STARWO） | Windows .NET Framework，Titanium-Web-Proxy | 需 Windows |
| [sarpowsky/PityPal](https://github.com/sarpowsky/PityPal)（GPL-3.0） | Windows 桌面，且仅原神 | 非星铁/非手机 |
| 星铁官方 PC 客户端/PowerShell 脚本、非小酋 Windows 读 webCaches | Windows | 需电脑 |

## 9. 给 CheckinHub 的落地建议（按“尽量不进云游戏/游戏本体”排序）

1. **先做路线 A 作为独立数据源：官方跃迁统计（免游戏、免云、仅手机）**
   - 复用 App 现有米游社登录能力获取/刷新网页 Cookie（若当前仅支持原神/绝区零的 stoken 登录，可复用同一 official 登录适配器，只把 badge login 的 `game_biz` 换成 `hkrpg_cn` 并填星铁 UID/region；注意 `x-rpc-device-id` 必须去掉，否则 badge token 会被拒）。
   - 请求 `brief`、`pool_stat`、`five_star_list`，在星铁页新增“官方统计（免游戏/免云）”来源：展示官方五星列表（名称、星数、是否 UP、垫抽数）、当前垫抽进度条（直接从在途 `gacha_count` 得到，而不是自己猜）、各卡池抽取次数与 UP 统计。
   - 明确标注“仅五星与垫抽/池统计；不含四星/三星逐抽，不含完整逐抽时间线；官方数据有延迟与窗口限制”。并保留“再按 UID/账号”区分多角色。
   - 这能直接满足用户“对星铁也知道什么时候必定出金、五星歪没歪”的大部分需求，且不需要进入游戏或云游戏。

2. **完整逐抽：把“本机取链”作为主推荐，云游戏只留兜底**
   - 短期：保留手动粘贴链接入口，步骤指引改为“先装 Ascent（无需 Root/PC）或 HoYoGet-Next（Shizuku），在手机本地星铁里打开一次跃迁历史拿到链接，再粘贴到 CheckinHub”。给出清晰的 A 工具来源/开源许可/品牌限制说明。
   - 中期：可评估在 App 内实现无线调试/Shizuku 日志旁听，但需处理 Ascent AGPL-3.0 / HoYoGet Next GPL-3.0 的许可证兼容，或自行独立实现（不复制其代码）。更保守的集成是“取链后跳回 CheckinHub 自动读剪贴板/一键读取”，把取链工具选择权交给用户。
   - 仍保留 iOS Stream 教程/官方云网页取链兜底；不在文案里把云游戏说成唯一方式。

3. **历史数据补齐：支持导入小助手/工坊导出**
   - 星铁官方完整接口只返回近期窗口；若用户以前在星铁小助手同步过，可增加导入小助手 JSON（四池完整逐抽含三四星）并在本机长期保存；工坊只有五星与 UP 标记、四星总数，不能补四星逐抽。导入时保留原始 ID/池类型/时间，按本仓现有规则去重，不伪造低星。
   - CheckinHub 已有 UIGF/SRGF 备份导入，若小助手/工坊导出能转成这两种标准，也可直接复用；具体导出格式需拿到真实样例再定映射。

4. **不要把路线 A 与完整 `getGachaLog` 混用**：路线 A 的 `GachaType_*`、`is_up`、`gacha_count` 只能用于五星/垫抽数据源；当前 `HsrGachaProtocol` 的 numeric `gacha_type`（11/12/1/2/21/22）+ authkey 协议继续服务完整逐抽。两套来源合并时要标注来源与覆盖范围，路线 A 不能生成假的四星行来凑总抽。

## 10. 本次调研未验证/可能变化的点

- 我没有真实米游社/HoYoLAB 登录态，也没有实机调用 `rpg_gacha_record`；路线 A 的 retcode、返回窗口、字段完整度来自开源实现与官方公告转述，上线前应使用测试账号抓一次脱敏响应核对。
- 官方小程序公告与 genshin.py 文档对“全部五星”的口径有差异：官方说最近 12 个月/最多 15 个近期五星，genshin.py 说 `five_star_list` 翻完所有页返回每个池类型的所有五星。可能是不同入口/版本/窗口，也可能文档描述理想化；实现时以实际 `has_more` 与返回为准，不承诺全历史。
- `rpg_gacha_record` 的国内主机在 genshin.py（`api-takumi`）与 miao PR（`act-api-takumi`）不一致；可能一个为活动页网关、一个是 API 网关或某一实现已过时，需实测确认。
- 路线 A 的 badge token 有效期、DS 签名版本、风控/验证码行为会随官方更新；不保证长期稳定，且不应绕过验证码，遇验证应让用户在官方页面完成。
- Ascent 对星铁的支持来自非小酋安卓/iPhone 取链指南与社区 gist；其 README 只笼统写 Mihoyo games，且品牌支持有差异，实际机型需按工具说明测试。Ascent 最新 release 是 beta 标签（v2.5.1-beta.1），安装前留意版本与签名。
- “星铁小助手导出四池完整 JSON/含三四星”“星穹工坊四星总数无逐抽”来自 xhh-TL 文档与社区讨论，未独立验证小程序当前版本 UI 与导出字段；闭源小程序可能改名/改功能/限制导出。
- 所有第三方工具仅建议用于自己的账号并自行核对来源；完整链接/ Cookie/stoken 不要发到群里或交给不明服务。

## 11. 参考来源清单

### 官方/社区公告与教程
- [17173 转载：更新电台 V4.5 挥掷千星的筹码（小程序跃迁记录统计上线）](https://news.17173.com/content/08222026/181315751.shtml)
- [米游社用户帖：微信官方小程序跃迁记录统计说明（最近五星/近三版本/12 个月）](https://www.miyoushe.com/sr/article/79517801)
- [故与南辞：崩坏：星穹铁道抽卡链接获取教程（安卓 Via 书签/iOS 快捷指令/PC）](https://b.storyo.cn/archives/srlink)
- [非小酋：星铁跃迁记录怎么导入？Windows、安卓和 iPhone 取链指南](https://feixiaoqiu.com/guides/star-rail-import.html)
- [非小酋：获取查询链接（安卓 Ascent 步骤、iPhone Stream 步骤）](https://feixiaoqiu.com/guides/wish-link.html?device=android)
- [Hoyo Buddy 文档：抽卡记录网址](https://docs.hb.seria.moe/zh-cn/gacha-log/)

### 开源实现/协议证据
- [seriaati/genshin.py：docs/hsr_warp_records.md](https://github.com/seriaati/genshin.py/blob/master/docs/hsr_warp_records.md)
- [seriaati/genshin.py：hsr_warp_records.py](https://github.com/seriaati/genshin.py/blob/master/genshin/client/components/hsr_warp_records.py)
- [seriaati/genshin.py：warp_records.py 模型](https://github.com/seriaati/genshin.py/blob/master/genshin/models/starrail/warp_records.py)
- [seriaati/genshin.py：badge.py 鉴权](https://github.com/seriaati/genshin.py/blob/master/genshin/client/components/badge.py)
- [cchanlan/xhh-TL：docs/usage.md（星铁抽卡记录）](https://github.com/cchanlan/xhh-TL/blob/master/docs/usage.md)
- [yoimiya-kokomi/miao-plugin PR #1337：星铁抽卡记录更新与导入（closed 未合并）](https://github.com/yoimiya-kokomi/miao-plugin/pull/1337)
- [4o3F/Ascent](https://github.com/4o3F/Ascent)
- [VanillaNahida/HoYoGet-Next](https://github.com/VanillaNahida/HoYoGet-Next)
- [KOW-tools/wish-export](https://github.com/KOW-tools/wish-export)
- [android-tool-suite/app](https://github.com/android-tool-suite/app) / [plugin-gacha-analysis](https://github.com/android-tool-suite/plugin-gacha-analysis) / [plugin-shizuku-auth](https://github.com/android-tool-suite/plugin-shizuku-auth)
- [biuuu/star-rail-warp-export](https://github.com/biuuu/star-rail-warp-export)
- [lgou2w/HoYo.Gacha](https://github.com/lgou2w/HoYo.Gacha)
- [TremblingMoeNew/StarRailWarpObserve](https://github.com/TremblingMoeNew/StarRailWarpObserve)
- [Mirai0009：Ascent Android 无线调试指南 gist](https://gist.github.com/Mirai0009/8615e52e09083de9c0ea2dc00dc62ea8)
- [Mirai0009：Tracing System file 说明 gist](https://gist.github.com/Mirai0009/074ab719abe7b6362c277b7d172149ab)

### 闭源工具/平台
- [Stream（iOS App Store）](https://apps.apple.com/cn/app/stream/id1312141691)
- 星铁小助手 / 星穹工坊（微信小程序，无公开源码；用法见 xhh-TL 文档与社区讨论）
- 原版 HoYoGet（第三方 APK，公开页面未提供源码；HoYoGet-Next 为其开源重写）
- 非小酋 feixiaoqiu.com、StarRailStation、Hoyo Buddy、小黑盒等分析平台（见正文说明）

### 本仓库内相关既有证据
- [CheckinHub 星铁 AuthKey 真机账号隔离验证报告](hsr-authkey-validation-report.md)：genAuthKey 短 key 被完整抽卡接口 retcode -100 拒绝的真实测试记录。
- [CheckinHub 星铁抽卡记录读取说明](hsr-gacha-import.md)：现有云游戏 WebView 旁听、数字池号与 `getLdGachaLog` 联动池实现、离线验证与未真机验证边界。
- [CheckinHub 抽卡记录计划](gacha-record-plan.md)：六游戏卡池/保底口径与边界。

## 18. v3.10 实现落地（2027-01-01）

- 已按路线 A 实现：`HsrWarpStatsProtocol/Service/Store`、`GachaLoginService.FindHsrOfficialStatsLogins`、`MiHoYoAdapter` 的 Cookie 复用/一次续期入口、Android「官方统计」页签与星铁读取页入口，详见 [v3.10 发布说明](release-notes-3.10.md)。
- 登录约束：只复用 App 账号页已加密保存的米游社登录态；首次用已有登录态换取一次 `e_hkrpg_token` 并按账号加密缓存，后续直接复用；单次读取 badge 最多 2 次、stoken 续期最多 1 次，验证/限流/结构异常立即停止并保留旧快照，不循环登录。
- 边界不变：官方统计仅五星/官方 UP 标记/官方垫抽与各池统计，不含三四星逐抽；完整逐抽仍走手机本机取链或导入。真实已登录账号线上响应仍需登录一次后核验，当前离线证据为协议测试（294 项通过）、Release 签名构建与模拟器合成快照冒烟。
