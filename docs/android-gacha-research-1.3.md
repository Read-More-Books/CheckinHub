# v1.3 抽卡登录直读与离线导入调研

> 调研/实现边界记录 · 2026-12-26 · 对应 CheckinHub Android 1.3。v1.2 的图源、统计口径与隐私基础仍适用，见 [1.2 调研](android-gacha-research-1.2.md)。

v1.2 已经能解析用户手动复制的官方抽卡历史分享链接，不保存 `authkey`。用户反馈复制门槛高，并问能否“直接登录读取”。本轮把路径分成三类：已有登录复用（原神/绝区零）、官方扫码后签只读授权（原神/绝区零）、离线标准备份文件导入（原神/星铁/绝区零）。星铁和鸣潮没有被套上不适用的登录路径。

## 1. 为什么是 genAuthKey，为什么星铁没有照抄

### 原神 / 绝区零

- 米游社登录成功后得到的是会话 `stoken`，不是抽卡接口直接认识的 `authkey`。社区客户端（TeyvatGuide 的 BBS/Takumi 请求头与 genAuthKey 调用、genshin-can 等）采用：已登录 `stoken`/`mid`/`account_id` 等 Cookie → 固定 Takumi 域 `POST /binding/api/genAuthKey`，请求 `auth_appid=webview_gacha`、对应游戏 `game_biz` 与角色 UID/区服 → 官方返回短期 `authkey`。再用与 v1.2 相同的分享链接查询格式读取抽卡记录。
- 本轮核对到 TeyvatGuide 当前实现声明 App 版本 `2.121.0`、使用对应客户端 DS 签名结构；v1.3 采用其 `stoken → genAuthKey` 路径与游戏业务映射（原神 `hk4e_cn`、绝区零 `nap_cn`），未把游戏内抽卡接口换成第三方镜像。参考资料：<https://github.com/BTMuli/TeyvatGuide>、<https://github.com/lipopo/genshin-can>、<https://github.com/whr0115/moongazer-mobile>。客户端版本、公开签名盐和所需头可能随官方更新变化，这是未用真实账号长期验证的外部依赖。
- 原神/绝区零的官方二维码创建路径 `createQRLogin` 已做匿名可达探测：返回 HTTP 200、`retcode=0` 且有 QR URL/ticket；复用仓库已有 MiHoYo QR 会话轮询实现，没有自造扫码协议。确认后只在内存里把 `stoken` 换成角色列表并申请只读抽卡授权，不调用保存账号路径。仓库已有的旧扫码账号登录/手机号登录没有删除或改语义。
- 签发的 `authkey` 仅放内存对象；日志不打印，不保存为设置字段、不写进抽卡记录。`authkey_ver/sign_type` 按官方响应填，查询串做一次 URL 编码；只访问固定官方域，不允许输入文本决定主机。旧的手动链接验证、分页、节流、增量/完整度口径不变。

### 星铁 / 鸣潮的明确边界

- 星铁标准跃迁不能由上述 `genAuthKey`（原神/绝区零业务）签发。UIGF 社区 issue #105 的讨论（2025-07、2026-07 回复）表明 Star Rail 侧没有该直接方法，只能走云星铁网页或浏览器抓链接。资料：<https://github.com/UIGF-org/UIGF-org.github.io/issues/105>。因此 v1.3 的 `SupportsDirectLogin` 只允许原神与绝区零，星铁 UI 明说不支持，不给假入口。
- 鸣潮仍只沿用官方分享链接解析（record_id/player_id）和旧本机统计；未新增登录直读，也不接受 UIGF/SRGF 作为鸣潮记录导入。其在线可用性仍没有本轮真实凭据回验。

## 2. 实际验证到哪一步

| 项目 | 已做证据 | 没做/不能据此推断 |
| --- | --- | --- |
| 官方签发端点可达 | 用当前调研版本/签名形状的无有效会话探测，`api-takumi.mihoyo.com/binding/api/genAuthKey` 返回 HTTP 200、`retcode -100`「登录状态失效，请重新登录」；另用实际发布的 C# `GachaLoginService.IssueAuthKeyAsync` 以无效探测会话跑通网络请求与解析，返回 `ok=False`、登录失效提示、`keyLength=0`（未写记录）。旧签名同样被拒，不能拿这些证明正确签名被接受 | 未持有真实有效米游社登录去完成签发；签名客户端版本若已轮换，UI 会显示重新登录或兼容提示，用户可回退链接 |
| 官方 QR | `createQRLogin` 匿名返回 200/retcode 0 并带 ticket | 未真机扫码确认/相册保存/唤起米游社 |
| 代码纯逻辑 | 只允许 genshin/zzz、DS1 固定向量、响应解析错误分支、候选角色筛选、缺 token/UID/区服不发请求；全部离线 | 不是生产成功路径回验 |
| 旧手动链接/分页 | v1.2 原有 R9 测试保留并通过；方法重构为可复用 FetchWithLinkAsync | v1.3 仍未用真实 authkey 做手机端到端拉取 |

## 3. 离线文件标准与读取规则

标准来源：UIGF 官方文档仓库 <https://github.com/UIGF-org/UIGF-org.github.io>（当前 v4.2 的 Uniformed Interchangeable GachaLog Format 标准）与同一组织的 Star Rail GachaLog Format Standard v1.0（SRGF）。本轮阅读并保存其规范文本为本地调研材料，代码只实现下列子集，不复制规范正文。

- **UIGF v4.x**：`info.version` 是 `v4.*`（夹具用 v4.2），顶层 `hk4e`/`hkrpg`/`nap` 分区为数组；每个 account 有 UID 和 `list`。映射 `hk4e→genshin`、`hkrpg→hsr`、`nap→zzz`。`hk4e_ugc` 与其它未知分区不导入。
- **SRGF v1.0**：`info.srgf_version` 存在且 `info.uid` 合法，顶层 `list` 作为星铁记录。
- 每条记录要求：`id` 为纯数字字符串且长度合理（保留雪花 ID 字符串，不转浮点）、`time` 精确 `yyyy-MM-dd HH:mm:ss`（不猜时区/本地化日期）、`rank_type` 1..9 整数、池型非空。坏时间/坏稀有度/坏 ID 的单条跳过并增加 `SkippedRecords`，不会让整个文件崩溃；全无有效记录则错误。
- 池型沿用 `GachaGameCatalog.NormalizePoolType`：原神 400→301；绝区零 UIGF 短别名 1/2/3/5/…→1001/2001/3001/5001/…，S=4/A=3 的统计口径沿用 v1.2；星铁保留官方池号。
- `name`、`item_type` 缺失时用明确占位，不让统计崩溃；`count` 不扩张成多次抽，一条 item 对应一条记录，与官方递增 ID 去重口径一致。
- 旧版顶层 `uigf_version`（UIGF v2/v3 的扁平单游戏结构）明确拒绝并提示重新导出；没有猜测迁移。鸣潮没有通用互换格式支持。
- 最大 32 MiB、UTF‑8 JSON。Android 通过 `ACTION_OPEN_DOCUMENT` 只读取用户授权的 URI 流，在后台线程读取/解析/合并；不申请广泛存储权限，不上传、不写外部文件。

### 合并、完整度和认证表述

- 导入按解析集（游戏、外层 UID）追加入本地 `GachaRecordStore`，入站 ID 覆盖同 ID、其余保留；重复导入同一文件新增 0，不删除官方已抓记录。
- 新导入文件不自动设置 `Complete=true`：官方完整抓取与第三方备份不是同一证明。已有完整状态不被削弱；下次联网仍可全量补齐。
- SRGF 规范要求同时支持导入与导出才可声明跨工具认证；本版**仅导入、不导出**，所以文档只写“支持读取 UIGF v4.x / SRGF v1.0 的离线备份”，不写通过认证、不把导入说成可互换生态成员。
- 文件本身可能有用户名/UID/导出器元数据，解析后只落盘本机统计所需记录字段，不把导出 App 名、路径或原始文件存档进记录库。

## 4. 隐私与运行边界

- 已有签到账号的 `stoken` 原本就保存在本机账号存储；本次没有新增明文持久化。读取时仅在内存取出，用于官方换取短期抽卡授权；失败信息不包含 token/key。
- 新扫码只读流程不把临时账号写入账号列表，不改签到登录状态。二维码图片同机辅助路径会临时插入系统相册，关闭弹窗尝试删除；进程被杀死/系统拒绝删除时可能残留短时有效二维码，不把它说成绝对零残留。
- 所有图片、扫码、签发、导入都未上传到项目方服务器；应用没有项目方后端。签发请求直接到官方固定域，文件导入纯离线。
- 登录授权/导入是附加只读入口，不自动抽卡、不修改游戏数据、不做账号交易或代练。

## 5. 后续应做的真实环境回验

1. Android 手机分别用已保存有效原神/绝区零会话点击直读，核对签发、全量/增量、失效重新扫码提示。
2. 核对现版本的客户端版本/签名变化时的错误码；若长期不接受，优先回退官方分享链接路径，不把失效签名硬编码成唯一方案。
3. 真机分别测试星铁/原神/绝区零来自真实工具的 UIGF v4.x 与 SRGF v1.0 文件，大文件取消/失败/权限撤销，大小上限。
4. 真机验证保存相册→唤起米游社→取消/确认→关闭清理全流程，以及系统 Wi‑Fi 面板跳转。
5. 用真机截图复核透明立绘、星铁合并卡池只剩一组、所有板块 44/28 标题图标与窄屏抽屉滚动。离线源码断言不能替代这些验收。