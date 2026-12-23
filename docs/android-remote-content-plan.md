# Android「远程时效内容通道」（兑换码 / 时效信息）实施计划

> 状态：**仅计划，已暂停实现**。本文档用于后续续做，不包含任何应用代码改动。
> 目标版本：Android `1.0.5`（versionCode `7`，待实施时再升版本并构建）。
> 关联约束：另一条线正在改信息面板与适配器（`MainActivity.Info.cs`、`CheckinHub.Core/Adapters`、`GameInfoService`），本线应尽量只新增文件，公共 Shell/Info 文件只做最小挂接。

---

## 0. 当前状态（如实记录，供续做核对）

### 0.1 已写文件

- **无应用代码改动**。本轮只完成了只读调研与本计划文档（`docs/android-remote-content-plan.md`）。
- 已补充外部项目调研结论（`kissnavel/genshin`、`MyMasWayVPN/genshin-checkin`，证据与拆解见 §5.4、§6.3–§6.6），并据此更新 P0/P1/P3/P4 章节。
- 未新增 `content/` 内容文件；未新增内容服务、Ed25519 校验、页面、资源或种子内容。
- 未修改 `CheckinHub.Android.csproj`（当前仍为 `ApplicationVersion=6` / `ApplicationDisplayVersion=1.0.4`）。
- 未构建、未生成 / 未替换 `dist/android` 下 APK；当前最新 APK 仍为 `dist/android/CheckinHub-1.0.4.apk`。
- 未创建 `docs/android-remote-content-progress.md` 进度笔记（实施开始后每完成一步追加一条）。
- 未触碰工作区里另一条线已有的未提交改动（`MainActivity.Info.cs`、`MainActivity.Shell.cs`、`MainActivity.Pages.cs`、`Core/Adapters/*`、`GameInfoService.cs` 等）。

### 0.2 调研到的现有基线

- Android 工程：`src/CheckinHub.Android/CheckinHub.Android.csproj`（`net10.0-android`，当前 1.0.4 / versionCode 6，`EmbedAssembliesIntoApk=true`，`RuntimeIdentifiers=android-arm64;android-x64`）。
- 核心库：`src/CheckinHub.Core/CheckinHub.Core.csproj`（`net8.0`，Android 工程引用它）。
- 导航：`AppPage` 枚举在 `MainActivity.cs`；页面路由在 `MainActivity.Pages.cs::RenderPage`；侧栏/轨道/抽屉与标题在 `MainActivity.Shell.cs`。
- 现有网络工具：`Core/Net/HttpUtil.cs`（`SocketsHttpHandler`、gzip/deflate/br、`ServerDate` 已可读），但连接超时为 15s，不满足本通道的 4s 双段超时与对冲需求，因此内容通道使用**独立 HttpClient**，不影响现有适配器。
- 更新器 `Platform/AutoUpdater.cs` 已使用 GitHub 仓库 `Read-More-Books/CheckinHub`。
- 当前工作区分支 `main`，`origin` 为 `https://github.com/Read-More-Books/CheckinHub.git`。
- 现有构建记录（来自 `docs/android-ui-redesign-progress.md`）：`dotnet build -c Debug` 可生成 APK，产物复制到 `dist/android/`；签名证书沿用既有 debug keystore。
- 运行环境：当前无 Android 真机 / 模拟器，验收以编译、APK badging/内容检查、Core 层测试与静态验证为主。

---

## 1. 目标与非目标

### 1.1 目标

1. 前瞻兑换码、获奖兑换码等短期有效信息**无需发版**即可更新。
2. 内容可离线兜底、可校验完整性、按**服务端校准时间**判断生效/过期，不把旧缓存当最新展示。
3. 弱网/单源故障时通过超时、对冲、退避重试和多源回退提高成功率。
4. 控制单文件体积（gzip 后个位数 KB），为后续国内对象存储 / CDN 迁移留出配置位。
5. 界面提供独立「兑换码」页：按游戏分组、按剩余时间排序，临期提示、过期折叠。

### 1.2 非目标（本期不做）

- 不做自动签到/自动领奖，不保存或上传账号凭据到内容通道。
- 不做后台常驻轮询、推送、桌面小组件。
- 不把抓取结果未经人工审核直接发布。
- 不实现账号注册、域名备案代办或实际云厂商资源购买；仅给出 P5 方案与占位配置。
- 暂不实现 `events.json` 活动通道（格式与代码路径预留，是否落地见 P0.6）。

---

## 2. P0：内容格式与签名规范

### 2.1 仓库目录与分片

为控制单文件体积，采用「签名清单 + 按游戏分片」：

```text
content/
  codes.json                  # 签名清单（索引），目标 gzip 后 < 1 KB
  codes/
    genshin.json              # 按游戏分片，目标每个 gzip 后 1–3 KB；记录内含 region（cn/global/all）
    hsr.json
    zzz.json
    wuwa.json
    arknights.json
    ...                       # 国服/国际服不合并为同一码池；单游戏记录过多时可按 game+region 再拆
  events.json                 # 可选，预留；本期不做客户端展示
  events/<game>.json
```

同时，APK 内置一份与仓库同构的种子快照，保证首装离线可见：

```text
src/CheckinHub.Android/Assets/content/codes.json
src/CheckinHub.Android/Assets/content/codes/<game>.json
```

> 种子与仓库内容由同一份生成工具产出（见 P3），避免手工维护两份。

### 2.2 清单 `content/codes.json`

```json
{
  "schemaVersion": 1,
  "kind": "codes",
  "revision": "2026-12-23.1",
  "issuedAt": "2026-12-23T08:00:00Z",
  "updatedAt": "2026-12-23T08:00:00Z",
  "serverTime": "2026-12-23T08:00:00Z",
  "shards": [
    {
      "id": "genshin",
      "game": "genshin",
      "gameName": "原神",
      "path": "content/codes/genshin.json",
      "sha256": "<分片原始字节的 SHA-256，小写 hex>",
      "count": 2
    }
  ],
  "signature": {
    "alg": "Ed25519",
    "keyId": "checkinhub-content-2026-01",
    "value": "<对 canonical 签名串的 64 字节 Ed25519 签名，Base64>"
  }
}
```

字段说明：

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `schemaVersion` | int | 是 | 当前固定 `1`；客户端遇到更高主版本应拒绝未知格式并回落缓存 |
| `kind` | string | 是 | `codes` / `events` |
| `revision` | string | 是 | 内容版本，建议 `yyyy-MM-dd.N`，每次发布递增 |
| `issuedAt` | ISO8601 UTC | 是 | 本清单下发时间（`Z`） |
| `updatedAt` | ISO8601 UTC | 是 | 内容最后修改时间（`Z`） |
| `serverTime` | ISO8601 UTC | 否 | 发布端生成时间，用于响应无 `Date` 头时校准时钟；签发时应等于或早于 `updatedAt` |
| `shards[].id` | string | 是 | 分片稳定 ID |
| `shards[].game` | string | 是 | 游戏 key，映射客户端图标：`genshin`/`hsr`/`zzz`/`hi3`/`tot`/`ggz`/`starvalley`/`pgr`/`wuwa`/`arknights`/`endfield`/`onmyoji` |
| `shards[].gameName` | string | 是 | 展示用游戏名 |
| `shards[].path` | string | 是 | 相对仓库根的内容路径，客户端按源拼接 URL |
| `shards[].sha256` | hex string | 是 | 分片原始字节哈希，客户端下载后必须逐一校验 |
| `shards[].count` | int | 是 | 分片记录数，用于客户端快速一致性检查 |
| `signature.alg` | string | 是 | 固定 `Ed25519` |
| `signature.keyId` | string | 是 | 公钥 ID，客户端内置公钥表按此选择 |
| `signature.value` | string | 是 | Base64 签名 |

### 2.3 分片 `content/codes/<game>.json`

```json
{
  "schemaVersion": 1,
  "kind": "codes",
  "game": "genshin",
  "gameName": "原神",
  "issuedAt": "2026-12-23T08:00:00Z",
  "updatedAt": "2026-12-23T08:00:00Z",
  "records": [
    {
      "id": "genshin-202612-forward-01",
      "code": "GENSHIN2026XMAS",
      "game": "genshin",
      "gameName": "原神",
      "region": "cn",
      "category": "forward",
      "sourceKind": "official",
      "reward": "原石 ×60",
      "issuedAt": "2026-12-20T00:00:00Z",
      "startsAt": "2026-12-23T00:00:00Z",
      "endsAt": "2027-01-15T15:59:59Z",
      "lastVerifiedAt": "2026-12-23T08:00:00Z",
      "sourceUrl": "https://example.com/official/notice",
      "reviewStatus": "approved",
      "note": "示例文案，可留空"
    }
  ]
}
```

记录字段说明（对应用户要求的字段）：

| 字段 | 类型 | 必填 | 说明 |
| --- | --- | --- | --- |
| `id` | string | 是 | 全局唯一稳定 ID；更新同一条码时不改 ID |
| `code` | string | 是 | 兑换码本体，仅允许可打印 ASCII、去首尾空白，客户端区分大小写展示与复制 |
| `game` | string | 是 | 适用游戏 key，必须存在于白名单 |
| `gameName` | string | 是 | 适用游戏展示名 |
| `region` | string | 是 | `cn`（国服）/ `global`（国际服）/ `all`（通用）；国服与国际服兑换码是不同码池，**不得混用**（调研依据见 §6.3–§6.6） |
| `category` | string | 是 | `forward`（前瞻） / `award`（获奖） / `other` |
| `sourceKind` | string | 是 | `official`（官方公告/官方接口）/ `aggregator`（第三方汇总站）/ `manual`；用于审核与风险评估，不参与客户端过滤 |
| `reward` | string | 是 | 奖励内容，简短中文描述 |
| `issuedAt` | ISO8601 UTC | 是 | 该信息下发时间 |
| `startsAt` | ISO8601 UTC | 是 | 生效开始时间 |
| `endsAt` | ISO8601 UTC | 是 | 失效结束时间；必须晚于 `startsAt` |
| `lastVerifiedAt` | ISO8601 UTC | 是 | 最近一次人工核验 / 来源确认时间 |
| `sourceUrl` | https URL | 是 | 来源链接（官方公告优先），客户端点击外部浏览器打开 |
| `reviewStatus` | string | 是 | `approved` / `pending` / `rejected`；**客户端只展示 `approved`** |
| `note` | string | 否 | 补充说明 / 区服限制；客户端仅做短文本展示 |

时间规范：

- 内容文件中所有时间统一为 **UTC、ISO8601 带 `Z`**；展示时统一转设备本地时区。
- 过期/未开始/临期判断全部基于「校准后 UTC 时间」，不直接使用设备本地绝对时间。
- 客户端解析时容忍带偏移的 ISO8601，但内部统一 `DateTimeOffset.ToUniversalTime()`。

区服与来源约束（来自外部调研，详见 §6）：

- 国服与国际服必须分开建模，且同一兑换码在 `id` 中应区分区服（例如 `genshin-cn-...` / `genshin-global-...`），避免同一字符串码在两个区服误合并；若某码官方确认两服通用才填 `all`。
- 第三方聚合源的 `unverified` 标记必须映射为 `reviewStatus=pending`，不能直接 `approved`；`approved` 必须有 `sourceUrl` 和 `lastVerifiedAt`。
- 不把来源站点的“无过期时间”推断为长期有效：缺失 `endsAt` 的记录必须经人工核验后补全明确 UTC 失效时间，否则保持 `pending`。

### 2.4 签名与完整性规范

- 算法：Ed25519（RFC 8032），签名 64 字节 Base64；公钥 32 字节 Base64 内置客户端。
- 清单签名串（UTF-8，`\n` 分隔，无多余空格/尾随换行）：

```text
checkinhub-content-v1
<kind>
<revision>
<issuedAt>
<updatedAt>
<按 shard.path 升序排列的 path=sha256 行，每行一个>
```

示例最后一段：

```text
content/codes/arknights.json=<sha256>
content/codes/genshin.json=<sha256>
```

- 校验流程：
  1. 拉取 `codes.json` 原始字节，解析 JSON；
  2. 按 `keyId` 取内置公钥，对上述签名串做 Ed25519 验签；
  3. 验签失败 → **丢弃整份内容**（不更新缓存、不采纳该源结果），可继续尝试其他源，最终回落本地缓存 / 内置种子；
  4. 逐分片下载并计算 `sha256(rawBytes)`，必须等于清单值，且 `records.Count == shard.count`；
  5. 任一分片失败 → 整次更新失败并回落上一份完整缓存，避免新旧内容混用。
- 分片不单独签名，由「已签名的清单 + 分片 SHA-256」保证完整性，减少文件体积与签名次数。
- 密钥管理：
  - 私钥**只存在于发布环境 / 本地安全目录**，绝不入库；建议 CI Secret + 离线备份。
  - 仓库只保存公钥对应的 `keyId` 与客户端内置公钥。
  - 轮换密钥时客户端同时内置新旧两把公钥，按 `keyId` 选择。
- 目前已约定客户端侧实现：由于 `CheckinHub.Core` 目标为 `net8.0` 且需在 Android 可靠运行，计划自带一份精简、纯 C# 的 Ed25519 验签实现（`Core/Security/Ed25519.cs`），并用 RFC 8032 测试向量 + 本仓库实际签名样例做单元验证；不引入额外 NuGet 依赖。

### 2.5 审核状态与展示过滤

- `approved`：唯一允许展示的状态，且必须满足 `endsAt > calibratedNow`（过期进入折叠区）。
- `pending` / `rejected`：客户端解析后直接过滤，不展示；`pending` 不参与排序与计数。定时发现任务产出的候选、聚合站的 `unverified` 码一律先进入 `pending`。
- `startsAt` 晚于校准当前时间：可显示「即将开始」并排在有效内容之后（P2 细化，默认按剩余时间排序时置于有效内容末尾）。
- 客户端按 `region` 显示「国服 / 国际服」标签（`all` 显示「通用」），默认不把两服混排为同一条记录；筛选交互在 P2 实现时再细化。

### 2.6 体积与分片策略

- 目标：清单 gzip 后 < 1 KB；单游戏分片 gzip 后 1–3 KB（个位数 KB）。
- 单游戏活跃记录建议 ≤ 50 条；超出时按月份或活动拆分子路径，并在清单中增加 `month` 字段（预留，非本期必需）。
- 客户端限制单文件解压后上限（建议 256 KB）与分片数量上限（建议 32），防止异常内容撑爆内存。

### 2.7 `events.json`（可选，预留）

- 与 `codes.json` 相同的清单 + 分片 + 签名规范，`kind=events`，记录字段可复用 `startsAt`/`endsAt`/`sourceUrl`/`reviewStatus`，另加 `title`、`summary`、`bannerUrl`（可选）。
- 本期客户端只在兑换码页内展示兑换码；`events` 可先由 CI 校验与发布，后续再接入独立页面或总览卡片。

---

## 3. P1：客户端取数策略

### 3.1 源与回退顺序

仓库不公开自建 Worker 的真实地址前，源采用配置常量，顺序如下：

1. **jsDelivr**：`https://cdn.jsdelivr.net/gh/Read-More-Books/CheckinHub@main/<path>`
2. **GitHub raw**：`https://raw.githubusercontent.com/Read-More-Books/CheckinHub/main/<path>`
3. **自建 Worker（第三备）**：占位配置 `https://checkinhub-content.workers.dev/<path>`（未部署前可配置为空字符串跳过）
4. **GitHub API 内容/资产端点（第四备）**：`https://api.github.com/repos/Read-More-Books/CheckinHub/contents/<path>?ref=main`，请求头 `Accept: application/vnd.github.raw`，读取原始字节

策略：

- 默认前两源 **对冲（hedged）**：先请求第 1 源；**1.5 秒**内未拿到响应头（或已失败）则并发请求第 2 源；两者先成功者胜出并取消其余请求。
- 若前两源都失败，再依次尝试第 3 源（Worker）、第 4 源（GitHub API）。
- **记住上次成功的源**：缓存中保存 `preferredSource`/`lastSource`，下次刷新优先把它放到第 1 位，其余按默认顺序排列；仍保留 1.5 秒对冲，避免被单一故障源卡住。
- 每个源可携带独立的 `If-None-Match`（缓存 `etags` 以 `sourceId|path` 为键），避免不同 CDN 的 ETag 混用。
- 只对幂等 `GET` 执行重试与对冲，不带请求体。
- **客户端只读静态内容，不做发现/抓取**：Game8、Fandom、GameWith、gachage.win、petiti-planet 等上游页面只允许出现在 P3 的离线发现任务/维护流程中，不由手机端直接请求；客户端不调用任何兑换接口，也不携带账号 Cookie（对比见 §6）。

### 3.2 双段超时与错误分类

- 独立 `HttpClient`（`SocketsHttpHandler`，`UseCookies=false`，`ConnectTimeout` 由自定义 `ConnectCallback` 控制）：
  - **连接超时 4 秒**：DNS/TCP 建连阶段超过 4s 记为 `ConnectTimeout`，失败记为 `ConnectFailed`（独立异常类型）。
  - **读取超时 8 秒**：建连成功后，等待响应头 ≤ 8s；读取响应体 ≤ 8s，超时或中途断开记为 `TransferTimeout` / `TransferInterrupted`。
  - **整体预算 20 秒**：整个刷新流程（含对冲、回退、退避等待）共用 20s 预算；预算耗尽立即结束并回落缓存，不无限重试。
- 错误分类用于 UI 文案与重试判定：
  - 可重试：连接失败/超时、传输中断/超时、HTTP 408/429/5xx、签名校验失败且还有其他源（继续尝试下一源）。
  - 不重试：HTTP 400/401/403/404/410（直接切换下一源，不消耗同源重试次数）、解析失败且非签名问题（视作内容错误，记录并回落缓存）。
- gzip：请求显式 `Accept-Encoding: gzip`，`SocketsHttpHandler.AutomaticDecompression = GZip | Deflate | Brotli`，保证 CDN/Worker 返回 gzip 时自动解压。
- 响应体大小上限：256 KB，超限视为内容错误并丢弃。

### 3.3 重试与抖动退避

- 最多 3 次尝试（首次 + 2 次重试），退避序列 `0.5s / 1.5s / 4s`（最多用到前 2 个间隔；第三间隔保留给将来放宽重试次数时使用）。
- 每次实际等待 = 基值 × `[0.75, 1.25]` 随机抖动，并受 20s 总预算约束。
- 每轮尝试内部按 §3.1 做多源对冲/回退；一轮内所有源都失败后，才进入退避等待并开始下一轮。
- 若一轮中拿到有效内容但签名不通过：丢弃该源结果并继续尝试同轮其他源；全轮失败后回落缓存，不把未验签内容写入缓存。

### 3.4 缓存与 ETag

本地缓存文件（应用私有目录）：`files/data/content/codes-cache.json`（实现时建议落在 `_dataDirectory/content/` 下），结构大致：

```json
{
  "cacheVersion": 1,
  "preferredSource": "jsdelivr",
  "lastSource": "jsdelivr",
  "fetchedAtUtc": "2026-12-23T08:00:05Z",
  "clockOffsetSeconds": 1.234,
  "clockCalibrated": true,
  "manifestRaw": "{...}",
  "shards": {
    "content/codes/genshin.json": "{...}"
  },
  "etags": {
    "jsdelivr|content/codes.json": "\"abc\"",
    "raw|content/codes.json": "\"def\""
  }
}
```

流程：

1. 启动/进入页面先读缓存，验签 + 校验分片哈希后立即渲染（离线可用），再后台拉取。
2. 请求清单携带对应源的 `If-None-Match`：
   - `304 Not Modified`：直接复用缓存清单与分片，不重新下载分片；用本次响应的 `Date` 更新时钟校准与 `fetchedAtUtc`，状态标为在线最新。
   - `200 OK`：验签清单 → 按分片 `sha256` 拉取（支持分片级缓存与 `If-None-Match`；可并发但限制并发数 ≤ 4）→ 全部校验通过后**原子替换**缓存文件（先写临时文件再重命名）；任一分片失败则保留旧缓存。
3. 缓存读取时再次验签与校验哈希，防止本地文件被篡改；不通过则忽略缓存，回落内置种子。
4. 内存中做请求去重：同一时刻只允许一个刷新任务，重复触发返回进行中的任务。

### 3.5 服务端时间校准

- 收到响应后立即记录本地 UTC 时间 `localRecv = DateTimeOffset.UtcNow`。
- 优先取 HTTP 响应头 `Date`（`response.Headers.Date`）；若无/解析失败，则取清单中的 `serverTime`（再退到 `updatedAt`）。
- 计算 `offset = serverTime - localRecv`，持久化到缓存。
- 之后所有过期/生效/临期判断：

```text
calibratedNowUtc = DateTimeOffset.UtcNow + offset
```

- 离线时仍使用上次持久化的 `offset` 推进时间；不使用手机本地时钟直接判定过期。
- 极端边界：首装完全离线、仅有内置种子且从未联网校准时，`clockCalibrated=false`。此时界面必须标注「离线 · 时间未校准 · 数据时间 {issuedAt}」，记录可用本地时钟做**临时排序/初步过滤**但不得显示为「最新」，联网成功后立即用服务端时间重算；此降级行为写入文档与 UI 提示。
- 展示时所有时间字段调用 `ToLocalTime()` 转设备本地时区；状态栏/卡片显示剩余时长基于 `calibratedNowUtc` 计算。

### 3.6 离线、过期与状态展示

- 在线最新：`已同步 · 服务端时间 {local HH:mm} · 数据 {local yyyy-MM-dd HH:mm}`。
- 使用缓存（拉取失败/超时/离线）：强制显示 **「离线 · 数据时间 {local yyyy-MM-dd HH:mm}」**，使用 warning/danger 色，不得出现「已同步」「最新」字样。
- 使用内置种子：显示 **「离线 · 内置种子数据 · 数据时间 {local ...}」**；若未校准追加「时间未校准」。
- 内容过期：`endsAt <= calibratedNowUtc` 的记录从有效列表移入底部「已过期」折叠区，默认折叠；折叠区记录整体降饱和/弱化，不显示「剩余」倒计时。
- 临期：剩余 ≤ 48 小时用 warning 文案「即将过期 · 剩余 X 小时 Y 分」；其余显示「剩余 X 天 Y 小时 / X 小时 Y 分」。
- 签名失败回落：状态提示可附加「内容校验失败，已回落到本地缓存」，但不要把技术堆栈暴露给普通用户。
- 区服展示：卡片与折叠区均显示 `region` 标签（国服 / 国际服 / 通用）；不同区服同码不合并，用户可按标签区分后再复制。
- 不作自动兑换：点击只复制兑换码或打开来源链接，不向游戏接口提交兑换请求（避免 Cookie 暴露与 429 风控，见 §6.6）。

### 3.7 内置种子

- APK 内置 `Assets/content/codes.json` + 对应分片，内容与仓库 `content/` 同构（同一生成工具产出）。
- 首次安装离线时直接读取 Assets，保证兑换码页可见；一旦在线拉取成功并验签，写入缓存并以缓存为准（后续即使离线也读缓存，不再回退到旧种子，除非缓存损坏）。
- 种子同样做清单验签与分片哈希校验；失败则视为无内容并显示错误态。
- 若最终决定不启用 Ed25519 公钥校验前，种子校验失败不得静默展示未验签内容。

---

## 4. P2：兑换码页面

### 4.1 新增文件（主）

- `src/CheckinHub.Android/MainActivity.Codes.cs`：页面状态、加载/刷新调度、UI 构建、倒计时重绘、复制与打开来源链接。
- `src/CheckinHub.Android/Content/RemoteContentConfig.cs`：源 URL、仓库路径、公钥（按 `keyId`）、超时/重试参数、种子资源读取实现（`IContentAssetProvider`）。
- `src/CheckinHub.Android/Resources/drawable/ic_code.xml`：兑换码页导航/卡片图标（遵循既有线性图标风格）。
- 可选：把页面卡片/状态条拆成 `Ui/CodeWidgets.cs`，保持 `MainActivity.Codes.cs` 可读。

### 4.2 公共文件最小挂接（冲突控制）

只做必要的几处改动，不改 `MainActivity.Info.cs`、`Core/Adapters`、`GameInfoService`：

1. `MainActivity.cs`：
   - `AppPage` 枚举增加 `Codes`；
   - `InitServicesAfterProfile()` 中调用一次内容服务初始化（新 partial 方法）；
   - `OnDestroy()` 中停止页面计时器并取消内容请求（新 partial 方法）。
2. `MainActivity.Pages.cs`：
   - `RenderPage` 的 `switch` 增加 `case AppPage.Codes: BuildCodesPage(content); break;`；
   - `RefreshFromPullAsync` 在 `_page == AppPage.Codes` 时改为刷新内容通道（不走游戏信息/登录校验）。
3. `MainActivity.Shell.cs`：
   - 侧栏 / 轨道 / 抽屉导航在「工作台」加入 `AppPage.Codes`；
   - `BuildNavItem` 增加「兑换码」标题与 `ic_code` 图标分支；
   - `PageTitle()` / `BuildSubtitle()` 增加兑换码页标题与状态副标题。
4. `CheckinHub.Android.csproj`：实施时升版本到 `1.0.5` / versionCode `7`；确认 `Assets/content/**` 被作为 `AndroidAsset` 打包（若默认 glob 未包含则补 `AndroidAsset Include`）。
5. 文档：每步一条进度笔记写入 `docs/android-remote-content-progress.md`。

### 4.3 页面信息结构

自上而下：

1. **页头**（非 Compact）：标题「兑换码」+ 副标题「前瞻 / 获奖兑换码 · 按剩余时间排序 · 服务端时间校准」+ 右侧「刷新」按钮（加载中显示 Spinner/禁用）。
2. **状态条**：按 §3.6 显示在线/离线/种子/未校准/错误/签名回落状态；右侧显示当前使用的源（如 `via jsDelivr`，便于排障，文案可弱化）。
3. **有效分组列表**：
   - 按游戏分组；组内按 `endsAt` 升序（剩余时间最短优先），`startsAt` 未到的排在组内有效项之后；
   - 分组头：游戏图标（复用 `GameIconView`）+ 游戏名 + 条数徽标 + 「最早剩余」提示；
   - 分组顺序按组内最早 `endsAt` 升序（最紧急在前）；没有有效记录的分组不渲染。
4. **兑换码卡片**：
   - 第一行：游戏图标 22dp + 游戏名 + 类别胶囊（前瞻 / 获奖）+ 右侧临期胶囊（≤48h 用 warning）；
   - 第二行：兑换码（mono、加粗、可换行/省略中间）、右侧「复制」图标按钮；点击码本体或按钮复制到剪贴板并 Toast「已复制兑换码」；
   - 第三行：奖励内容；
   - 第四行：有效期（本地时区）`生效 {MM-dd HH:mm} · 结束 {MM-dd HH:mm}` + 剩余时长；
   - 底部弱化行：`已核验 · {lastVerifiedAt local}` + 来源链接「查看来源 ↗」（`Intent.ActionView` 打开 `sourceUrl`，仅允许 https）。
5. **过期折叠区**：底部「已过期（N）」行，点击展开/折叠；默认折叠；`N=0` 时不渲染。展开后卡片弱化显示，不显示剩余倒计时。
6. **空状态 / 错误态**：
   - 加载中且无任何内容：显示 Spinner + 「正在读取兑换码…」；
   - 无有效内容：空状态提示「当前没有可用的兑换码」+ 说明（可展开过期区；离线时提示检查网络）；
   - 全部源失败且无缓存/种子：错误态 + 原因（连接超时 / 读取失败 / 内容校验失败）+「重试」按钮。
7. **交互与刷新**：
   - 进入页面时若距上次成功拉取超过 5 分钟，静默摘要刷新；启动时（初始化服务后）先读缓存/种子渲染，再后台拉取；
   - 下拉刷新强制联网刷新；
   - 页面可见时每 30 秒重绘一次相对时间/临期状态，不可见时停止；
   - Compact 布局沿用顶部 AppBar 标题与副标题（`PageTitle`=「兑换码」，`BuildSubtitle` 显示在线/离线/条数摘要），宽屏沿用 `BuildPageHeader`。
8. **无障碍与动效**：复制/刷新按钮设置 `ContentDescription`；卡片入场使用既有 `UiKit.StaggerIn`（受动效开关控制）；状态不只依赖颜色，同时用文字标注。

### 4.4 页面状态机

- `Idle` → `LoadingSeedOrCache` → 有内容即渲染 → `Refreshing` → `FreshOnline` / `OfflineCache` / `OfflineSeed` / `Error`。
- 刷新中保留旧内容，不闪烁；刷新失败保留旧内容并切到离线状态条，不把旧内容标为最新。
- 页面销毁时取消请求与计时器；配置变化导致 `Recreate()` 后从缓存重新加载。

---

## 5. P3：内容运营与 CI 校验

### 5.1 内容发布流程

1. 运营/维护者从官方公告或游戏内邮件收集兑换码，填写审核状态与字段；
2. 按游戏写入 `content/codes/<game>.json`，按 `lastVerifiedAt` 记录核验时间；
3. 更新 `content/codes.json` 的 `revision`、`issuedAt`、`updatedAt`、`serverTime` 与各分片 `sha256`/`count`；
4. 用签名工具（不在仓库内保存私钥）对清单签名串生成 `signature.value`；
5. 用 CI 校验通过后合并到 `main`，客户端下次启动/进入页面即可获取；无需发版；
6. 紧急下线某条码：将其 `reviewStatus` 改为 `rejected` 或缩短 `endsAt`，重新签名发布；必要时为恶意内容准备回滚 revision。

### 5.2 自动校验项（新增脚本 + CI）

建议新增 `scripts/content/validate.py`（或 PowerShell，二选一）并在 GitHub Actions / 本地执行：

- JSON Schema 结构校验：必填字段、类型、枚举（`kind`/`category`/`region`/`sourceKind`/`reviewStatus`/`alg`）；
- 时间校验：ISO8601 带时区且统一 UTC（要求 `Z`），`startsAt < endsAt`，`issuedAt/updatedAt/lastVerifiedAt` 合法；过期记录是否允许保留由策略决定（允许，客户端折叠）；
- 唯一性：`id` 全局唯一、同 `(game, region)` 下 `code` 不重复（不同区服同码允许各自存在）；
- 游戏 key 白名单校验；`region=global` 的记录不得指向只列国服的来源；
- `sourceKind=aggregator` 或抓取来源标记 `unverified` 的记录不得为 `approved`，必须为 `pending`（人工复核后才能改）；
- `sourceUrl` 必须 https、域名非空；
- `reviewStatus=approved` 的记录必须有 `lastVerifiedAt` 且不晚于 `updatedAt`（允许少量时钟容差）；
- 清单与分片一致性：`count` 匹配、`path` 存在、`sha256` 匹配，`revision` 格式合法；
- Ed25519 验签（CI 使用内置公钥，只验不签）；
- 体积校验：清单/分片 gzip 后大小阈值（如清单 < 1 KB、单分片 < 10 KB），防止体积失控；
- 种子同步校验：比较 `content/` 与 `src/CheckinHub.Android/Assets/content/`，不一致时 CI 失败（或在 CI 中由内容生成种子）。
- 若后续引入自动抓取：增加“每条记录必须有可追溯 `sourceUrl` 与人工 `reviewStatus`”检查，禁止未审核数据自动变 `approved`。
- 过期清理策略校验：发布生成时移除 `endsAt < now - 保留期` 的过期记录（示例保留期 7 天，以控制分片体积），但单次删除比例超过阈值（如 >50%）时阻断并要求人工确认，防止上游解析故障误清空内容。
- 工作流安全校验：禁止在工作流日志/提交中出现私钥、账号 Cookie、Telegram Token；`ALL_SECRETS_JSON` 这类把全部 secrets 注入进程的做法不得照搬（参考项目的问题见 §6.4）。

### 5.3 工具与密钥

- 新增签名/打包脚本（本地维护者使用，不放进公开 CI 的明文环境）：读取 `content/`、生成 sha256、写清单、调用私钥签名、同步生成 Android Assets 种子。
- CI 持有公钥做校验；私钥仅放发布者本地或受保护的 CI Secret（如需自动签名），并制定轮换预案。
- 建议增加 `docs/android-remote-content-progress.md`，每完成实现/验证一步写一条状态记录（对应原要求「每完成一步写一条进度笔记到 docs」）。

### 5.4 「定时发现 + 产出 JSON + 客户端只读」落地设计（参考 MyMasWayVPN/genshin-checkin）

> 参考项目证据见 §6.4。它用 GitHub Actions 定时抓取并直接提交 `promo-codes.json`；我们采用其“定时发现 + JSON 产物 + 客户端只读”的骨架，但补齐审核、签名、原子发布与失败兜底。

#### 谁跑、跑在哪

| 角色 | 运行位置 | 权限 | 职责 |
| --- | --- | --- | --- |
| 定时发现（discover） | 本仓库 GitHub Actions（`ubuntu-latest`，cron + `workflow_dispatch`），或独立私有运维仓库 / 自建 runner | `contents: read`、可开 PR 的 bot token；**不持有签名私钥** | 抓取公开来源，产出候选 JSON（全部 `reviewStatus=pending`）与差异报告，上传 artifact / 创建待审核 PR |
| 人工审核 | 维护者（PR 界面或本地） | 仓库写权限 | 核对来源链接、区服、奖励、生效/失效时间，将确认项改为 `approved` |
| 签发发布（publish） | 受保护的 GitHub Environment（如 `content-publish`，要求审批）或维护者本地 | 签名私钥仅在此环境可用 | 生成清单、计算 sha256、Ed25519 签名、同步 Android Assets 种子、运行校验脚本 |
| 客户端 | 用户手机 | 只读 | 拉取签名后的静态 JSON；不抓取、不提交、不携带 Cookie |

- 若暂不接入 Actions Secrets，可先完全本地：维护者手动跑发现脚本 → 审核 → 本地签名 → 提交 PR/合并；模式不变，只是触发方式从 cron 改为手动。
- 本仓库当前为公开仓库，**禁止在 `pull_request` 触发的工作流中使用签名私钥或账号 Cookie**；签名 job 只能由受保护分支/Environment 审批后触发。

#### 触发方式与频率

- 基础频率：GitHub Actions cron 每 **1–2 小时**一次（参考项目为 `0 */5 * * *` 每 5 小时；对前瞻直播码偏慢，可在直播/版本更新窗口临时提高频率或人工触发）；必须支持 `workflow_dispatch`。
- 直播窗口加速（可选）：在已知前瞻直播时段额外 cron 每 15–30 分钟跑一次，或由维护者手动触发；**不以更高频率长期轮询**，避免攻击上游或触发 Cloudflare/429。
- 并发与预算：设置 `concurrency`（同一时间只跑一个发现任务，避免重叠写冲突），`timeout-minutes: 20`（沿用参考项目），单次发现最多 3 次重试、总预算 ≤ 5 分钟，超时即失败退出且不产出。
- 触发工作流不要用 `paths` 过滤自身提交导致循环；若用 bot commit 发布内容，不受 `GITHUB_TOKEN` 触发限制，必要时用 `workflow_run` 或 PR 审核流程串联校验。

#### 抓取来源与解析策略

按 P4 调研的教训，来源分层且接口化，任何单一来源变动只影响一个 adapter：

1. **官方/准官方优先**：如官方前瞻直播接口（`miyolive/index` + `refreshCode`）、HoYoLAB material 等公开端点，仅在确认公开可用且条款允许时使用；
2. **第三方聚合/维基**：gachage.win（国服原神/星铁/绝区零）、petiti-planet（星布谷地）、Game8、Fandom、GameWith（国际服），作为官方不可得时的候选来源；
3. 每个源独立解析器，输出统一中间结构 `{game, region, code, reward, startsAt?, endsAt?, sourceUrl, sourceKind, unverified}`；解析失败/HTML 结构变更时该源记失败并切换下一源，不抛全局异常。
4. 请求礼仪：每源单次超时 8–15 秒；失败重试 2–3 次线性/指数退避（参考项目 2s×(i+1) 可作为起点）；检测 Cloudflare/WAF 挑战页标记，命中即视为失败并降级，不用代理绕过；遵守目标站条款，必要时配置官方 API 或人工维护。Jina Reader 只作为可选代理（需 `JINA_API_KEY` 且注意 403 限制），默认不启用。
5. 不自动兑换：参考项目会在发现新码后自动用账号 Cookie 批量兑换；我们不照搬，发现任务不加载用户账号、不持有游戏 Cookie（原因见 §6.6）。

#### 判定、去重与写入

- 归一化：去首尾空白；码格式校验（`^[A-Za-z0-9_-]{3,64}$` 一类白名单，按来源放宽）；同一码以 `(game, region, code 规范化值)` 作为去重键。
- 有效性：只接受来源明确标记有效/未过期的条目；来源“无过期时间”不等于永久有效，`endsAt` 缺失的候选必须 `pending` 并交人工核验补全；来源仅给日期时，结合来源声明时区明确转为 UTC 当日结束时间并写入文档，不能直接用 runner 本地时区/本地时钟（参考项目此处存在时区与本地钟风险）。
- 合并保留：与已发布的 `approved` 记录合并时，以 `id` 为主键，保留已有 `first_seen`/`issuedAt`/人工填写的 `endsAt`，只补充缺失字段或标记来源变化；新候选写入 `reviewStatus=pending`，不得覆盖已审核记录。
- 过期清理：生成候选时过滤明显过期条目；发布阶段仅清理 `endsAt < now - 保留期` 的记录，并设置删除比例阈值（见 §5.2），防止解析异常导致整份内容变空。
- 输出结构：
  - 发现阶段产出 `content-candidates.json`（或 `pending` 分片）与一份人工可读的 diff/summary（新增、变更、过期待删、来源失败），通过 artifact + 待审核 PR 呈现；
  - 审核后写入 P0 的 `content/codes/<game>.json`（记录带 `region`、`sourceKind`、`sourceUrl`、`lastVerifiedAt`、`reviewStatus=approved`），生成签名清单和 Android 种子；
  - 客户端只消费签名后的 `codes.json` + 分片，不读取候选文件。

#### 失败与限流兜底

| 场景 | 行为 |
| --- | --- |
| 单个来源超时/5xx/解析失败 | 重试后切换下一来源；记录该源失败原因到摘要；不影响其他来源候选 |
| 全部来源失败 | 发现 job 失败退出，**不改动 `content/`、不提交、不清理过期项**；保留上一次已验证发布内容；输出告警（Actions 失败通知 / Issue / 可选 Telegram） |
| 解析结果为 0 条但旧内容非空 | 视为疑似上游故障，不自动删除旧内容；生成告警并等待人工确认（对比参考项目：会直接 filter 掉过期码，存在误清空风险） |
| 上游 429 / 限流 | 尊重 `Retry-After`（参考 kissnavel 的 `getCdkRetryDelay` 思路），本轮退避后停止该源请求，不用多账号/多代理绕过；下个周期再试 |
| 签名/校验失败 | CI 阻断合并，不更新 `main` 与 `Assets`；保留上一版本签名内容，客户端继续用旧缓存兜底 |
| 发布后发现问题 | 人工将记录改 `rejected` 或缩短 `endsAt`，重新签名发布；必要时回滚到上一 revision |
| 工作流提交失败/冲突 | 不做强制推送；重新基于最新 `main` 生成 PR；并发锁避免两个发布任务同时写 |

#### 与参考项目的关键差异（必须保留）

1. **不直接写 `main`**：参考项目在 `continue-on-error` 下仍 `always()` 提交 `promo-codes.json`；我们只允许校验通过、审核通过的变更进入发布分支。
2. **两步权限隔离**：发现 job 无签名私钥、无用户 Cookie；发布 job 在受保护环境审批后签名。
3. **所有自动发现先 `pending`**：绝不自动变 `approved`，客户端只展示已审核签名内容。
4. **失败不改旧内容、不误删**：全部来源失败或结果异常时保持 last-good，宁可不更新也不清空。
5. **不向进程注入全部 secrets**：参考项目的 `ALL_SECRETS_JSON: ${{ toJSON(secrets) }}` 扩大了凭据暴露面，禁止照搬；按 job 最小化注入所需 secret。
6. **统一 UTC ISO8601 + 服务端时间校准**：不沿用参考项目的日期字符串 + runner 本地 `new Date()` 判定。

---

## 6. P4：自动抓取的可选性与风险

### 6.1 定位

- **默认不做全自动抓取发布**。内容通道的核心价值是「不发版更新已审核内容」，自动抓取只能作为**候选收集**手段，不能绕过人工审核与签名发布。
- 可选形态（优先级从低到高）：
  1. 半自动：脚本抓取官方公告/社媒公开页，生成待审核草稿 `reviewStatus=pending`，人工确认后改 `approved` 并发布；
  2. 人工为主、脚本辅助校验链接可达与时间格式；
  3. 全自动抓取 + 自动发布：本期明确不做。

### 6.2 主要风险

- **准确性与时效**：兑换码可能区服不同、一次性使用、已过期或来源为二手转载；误报会让用户白费操作，必须保留来源链接与 `lastVerifiedAt`。
- **站点条款与反爬**：官方公告、社媒/论坛可能限制抓取频率或禁止自动化；抓取频率、User-Agent、缓存策略需合规，不绕过验证码/风控。
- **来源不可靠 / 恶意内容**：任何外部内容进入客户端前必须经人工审核 + 签名；签名私钥泄露会导致内容通道被投毒，需要保护与轮换。
- **过期判断依赖时间准确性**：已通过服务端时间校准缓解本地时钟问题；但内容 `endsAt` 填写错误仍会误隐藏/误展示，CI 需校验时间区间与合理性。
- **运营负担**：兑换码生命周期短，若无人维护，页面会大量进入「已过期」折叠区；需要明确维护频率与下线机制。
- **抓取脚本本身的维护成本**：页面结构变化即失效，且可能引入网络依赖/超时；应让抓取失败不影响客户端与内容发布主流程。
- **合规与隐私**：抓取只访问公开页面，不采集用户数据，不把抓取账号凭据入库；遵守目标站点 robots/条款。

### 6.3 外部拆解①：kissnavel/genshin（Yunzai 插件）

> 仓库：<https://github.com/kissnavel/genshin>（调研快照 `master` 提交 `d2b5353b6b514263e0f29c1740ab96c120b2fe98`）。
> 该插件把“国服直播兑换码”“国服可用兑换码（第三方汇总）”“国际服”拆成不同命令和不同数据源，且全部在用户发命令时按需请求，没有定时任务。

#### 6.3.1 数据来源与请求方式

| 场景 | 入口/代码位置 | 数据来源与请求方式 | 频率/缓存 |
| --- | --- | --- | --- |
| 国服前瞻直播码 | [`apps/exchange.js`](https://github.com/kissnavel/genshin/blob/d2b5353b6b514263e0f29c1740ab96c120b2fe98/apps/exchange.js) L90–170 `getCode()`；L290–317 `getData()` | 1) 从米游社官方账号帖子列表找 `act_id`：`bbs-api.mihoyo.com/painter/api/user_instant/list?...&uid=...`（L294），正则从 `post.structured_content` 的米游社直播链接提取 `act_id`（L346–349）；找不到则走备份 `bbs-api.miyoushe.com/apihub/api/home/new?...` 导航项匹配 `前瞻\|特别节目` + `act_id=`（L295、L354–366）。2) `api-takumi.mihoyo.com/event/miyolive/index`（L292）判断 `data.live.remain` 是否 >0（L135–137），读取 `code_ver`。3) `api-takumi-static.mihoyo.com/event/miyolive/refreshCode?version=...&time=...`（L293）获取 `data.code_list[].code`（L151）；请求头 `x-rpc-act_id`（L300–304），GET。 | 仅用户发 `#原神兑换码` 等命令时触发；无定时轮询；无码列表缓存；每次实时请求 chat/static 接口 |
| 国服可用兑换码（汇总） | [`apps/exchange.js`](https://github.com/kissnavel/genshin/blob/d2b5353b6b514263e0f29c1740ab96c120b2fe98/apps/exchange.js) L58–88 `cncode()`；[`model/CnCodes.js`](https://github.com/kissnavel/genshin/blob/d2b5353b6b514263e0f29c1740ab96c120b2fe98/model/CnCodes.js) 全文 | `CnCodes.js` L3–8：原神/星铁/绝区零抓 `gachage.win/zh/<game>/codes/`；星布谷地调用 `petiti-planet.holyfox.net/api/codes` JSON。`readSource()`（L41–45）用 `node-fetch` + `AbortSignal.timeout(10_000)`，非 2xx 抛错；失败时由 `cncode()` 回“来源暂时无法读取”（`exchange.js` L65–73）。 | 仅按需触发；无缓存；无重试；每次 `Date.now()` 作为判断基准 |
| 国际服前瞻直播码 | [`apps/exchange.js`](https://github.com/kissnavel/genshin/blob/d2b5353b6b514263e0f29c1740ab96c120b2fe98/apps/exchange.js) L91–92、L382–420 `getHoyoCode()` | 消息含“国际服”时由 `getCode()` 转到 `getHoyoCode()`；用 `MysApi('', '', { game: 'bbs' })` 调 `material`（按游戏传 `game_id=2/6/8`，L402–404），取 `data.modules[0].exchange_group.bonuses[].exchange_code`，遇到第一个空值 `break`（L407–411）。 | 按需；无到期时间解析；无缓存 |
| 国际服可用兑换码（GameWith） | L422–448 `hoyocode()` → L450–488 `gethoyoCode()` | 抓日文站 `gamewith.jp` 对应文章（原神/星铁/绝区零/星布谷地，L453–461）；`fetch(url)` 未显式设置超时/头；去掉 HTML 注释（L466）后正则匹配 `<div class="w-clipboard-copy-ui">...</div>`（L468–474），返回所有命中码。 | 按需；无缓存；无过期/有效性过滤；`replyCodeList()` 仅做 `Set` 去重（L200–202） |

#### 6.3.2 国服与国际服区分

- 命令层区分：`getCode()` 先判断消息是否含“国际服”，有则走 `getHoyoCode()`（L91–92）；`hoyocode()` 专用于“国际服可用兑换码”（L422）；其余走国服逻辑。
- 数据源层区分：国服官方直播走 miHoYo 国服接口；国服可用码走 `CnCodes.js` 的“国服”面板/接口；国际服走 HoYoLAB material 或 GameWith。
- 兑换时会校验 `pending.region` 与 UID 区服是否匹配（`useCode()`，L540–555 附近），不匹配直接拒绝批量兑换；这是值得保留的“区服不混用”思路。

#### 6.3.3 有效性、过期与清理

- gachage：跳过带 `is-expired` 类的行（`CnCodes.js` L18）；解析 `data-expires`，`Date.parse(expires) > now` 才保留（L19–20）；带 `unverified` 类的码仍返回但单独标为“有效状态待核实”（L22–24，`exchange.js` L82–87）。没有 `expires` 属性的行会被当作有效（只要无 `is-expired`）。
- petiti-planet：`expires_at` 存在且 `<= now` 时跳过（L34–36）；所有码统一标记为 `unverified`（L38）。
- 官方直播码：用 `index_data.remain > 0` 判断“尚未公布”（`exchange.js` L135–137）；过期时间不是接口直接给的，而是按帖子创建时间/首次获取时间加固定天数**估算**（L332–345：星铁 +1 天、崩三 +5 天、绝区零 +1 天、原神 +5 天；备份路径 L368–380 用 `to_get_time` 加 1/2/3 天），仅用于文案展示，不是权威失效时间。
- 国际服：`getHoyoCode()` 与 `gethoyoCode()` **没有做任何过期判断**，依赖源页面顺序/首空截断；GameWith 会返回页面所有 clipboard 码，可能包含已过期或非当前有效码。
- 兑换结果侧：`formatCdkResult()`（`exchange.js` L242–277）才根据服务端返回区分 `used`（-2017/已使用）、`expired`（-2018/-2020/过期失效）、`invalid`（-2016/-2001/-2002/不存在无效）与 429 限流（L243–253）；这只能用于“尝试兑换后”的反馈，不能解决获取列表时过滤过期码的问题。
- 清理策略：只在读取时过滤；没有持久化码库，因此没有“定期清理”机制；`unverified` 码仍展示（带提示），存在误报风险。

#### 6.3.4 缓存、去重与限流

- 去重：`CnCodes.js`/`replyCodeList()` 使用 `Set` 对码字符串去重（`CnCodes.js` L14–24、L30–38；`exchange.js` L201）。
- 缓存：没有码列表缓存或 ETag；只有批量兑换用的 Redis：
  - `savePendingCodes()` / `getPendingCodes()`（L181–196）把一次命令获取的 `{codes, region, game}` 存 6 小时 TTL（L12）供“批量兑换全部”按钮共用；
  - 兑换结果存 Redis 7 天（L644）；批次状态用 Lua 脚本保证并发点击不重复提交（L16–20、L493–508）。
- 请求频率：获取码本身按需一次请求；批量兑换时每个码间隔 5 秒（L611 `common.sleep(5000)`），遇到 429 读取 `retryAfter` 设置冷却（L22–28、L581–607）；这是兑换接口的限流处理，不是抓取页面的限流处理。

### 6.4 外部拆解②：MyMasWayVPN/genshin-checkin（定时发现 + JSON）

> 仓库：<https://github.com/MyMasWayVPN/genshin-checkin>（调研快照 `main` 提交 `f3f821a3b9b3aa6bbb4a467c5d95fe8edb181226`）。
> 该项目的 `scheduled promo-code discovery` 由 GitHub Actions 定时跑 Node 脚本，抓取第三方页面，合并/清理后写回 `promo-codes.json`，并可选自动用账号 Cookie 兑换。

#### 6.4.1 触发方式与频率

- 工作流：[`.github/workflows/promo-codes.yml`](https://github.com/MyMasWayVPN/genshin-checkin/blob/f3f821a3b9b3aa6bbb4a467c5d95fe8edb181226/.github/workflows/promo-codes.yml)
  - `on.schedule.cron: '0 */5 * * *'`（UTC 每 5 小时一次：WIB 07:00/12:00/17:22:00/03:00 等）+ `workflow_dispatch` 手动触发；
  - `permissions: contents: write`，`runs-on: ubuntu-latest`，`timeout-minutes: 20`；Node 20 + `npm ci`；
  - 运行 `npm run promo-codes`，`continue-on-error: true`，通过 `BOT_TOKEN` / `TELEGRAM_CHAT_ID` / `ALL_SECRETS_JSON` 注入凭据；
  - 之后的 `Commit promo codes data` 步骤带 `if: always()`，检测 `promo-codes.json` 变化就 `git commit` + `git push`；
  - 最后 `Fail job if monitor failed` 根据 `steps.promo.outcome == 'failure'` 让 job 失败。
- 频率特点：5 小时一次，适合长期常驻码但**对前瞻直播短时效码偏慢**；没有并发锁（`concurrency`），也没有直播窗口加速；失败时依然尝试提交（见 §6.6 风险）。

#### 6.4.2 抓取来源与解析

- 脚本：[`scripts/promo-codes.js`](https://github.com/MyMasWayVPN/genshin-checkin/blob/f3f821a3b9b3aa6bbb4a467c5d95fe8edb181226/scripts/promo-codes.js)
  - axios + cookie jar，全局请求超时 30 秒（L23–27）；
  - 来源常量 L17–20：
    - Game8 主源：`game8.co/games/Genshin-Impact/archives/304759`
    - Fandom 页面：`genshin-impact.fandom.com/wiki/Promotional_Code`
    - Fandom MediaWiki API：`genshin-impact.fandom.com/api.php?action=parse&page=Promotional_Code&format=json&prop=text`
  - 回退链 `scrapeCodes()`（L421–435）：Game8 → Fandom API → Fandom Page。
- 反爬/失败处理：
  - `getWithRetry(url, attempts=3)`（L92–109）：失败间隔 `2000 * (i + 1)` ms 线性退避；
  - 请求头（L63–90）：Game8 用固定 Chrome UA + Sec-Fetch 等完整头，其他源用 `getRandomUserAgent()`（`scripts/user-agents.js`）并带 Referer；
  - 直接访问 Game8 时检查 `cf-browser-verification` / `challenge-running` / `<title>Just a moment...</title>` 判断 Cloudflare WAF（`scrapeViaGame8()` L301–320）；
  - 失败后尝试 Jina Reader 代理 `https://r.jina.ai/<GAME8_URL>`（L322–350），可用 `JINA_API_KEY`，15 秒超时，显式提示匿名 403 限流；解析返回的 Markdown（`scrapeFromGame8Markdown()` L222–299，按标题识别 Global-Exclusive/Latest Redeem/Special Program 等区块并抽取 `gift?code=`）。
- 解析细节：
  - Game8 HTML（`scrapeFromGame8()` L111–220）：抽取 `input.a-clipboard__textInput` 的值（正则 `^[A-Z0-9]{4,30}$` 不区分大小写），跳过标题或表头含 `expired` 的表格（L126–129）；奖励取第二列 `.align`；发布日期从 `Date Added` 解析；只对 Livestream/Global 表从表格前段落匹配 `after/until Month DD, YYYY` 得到 `expired`（L153–165）；`support_server` 硬编码为 `America/Europe/Asia/TW/HK/Macao`（L173–178），因此 Game8 路径默认只产出国际服数据；第二策略解析 `gift?code=` 链接（同函数后半段）。
  - Fandom（`scrapeFromHtml()` L352–405）：解析 `table.wikitable tbody tr` 的 4 列 [code, server, reward, date]；清理脚注后把码规范化并校验格式；server 按逗号切分为数组；reward 取 `.item-text`；日期列用 `Discovered`/`Valid until` 正则解析；因此 Fandom 路径可以带 `China`（见 `promo-codes.json` 中的 `YuanShen`）。
- 脚本不调用官方直播接口；主要依赖第三方英文攻略/维基页面，属于“社区维护清单 + 页面抓取”。

#### 6.4.3 有效性、过期、合并与清理

- 日期与有效性：`formatDate()`（L29–35）把 `Month DD, YYYY UTC` 转成 `DD/MM/YYYY` 字符串；`getStatus(date)`（L57–61）用 `new Date() <= new Date(y, m-1, d, 23, 59, 59)`，即**按运行器本地时区**（Actions 默认 UTC）当日 23:59:59 判活；`if (!date) return true`（L58）——没有过期时间就视为永久有效。
- 合并（`main()` L462–486）：
  - 读取旧 `promo-codes.json`，建 `savedCodesMap`（按 `kode`）与 `savedKode` 集合；
  - 用本次抓取结果覆盖旧记录同码字段，保留旧 `first_seen`；旧记录只有在 `saved.status && getStatus(saved.expired)` 且本次未出现时才保留（L475–481）；
  - `activeCodes = merged.filter(code => code.status && getStatus(code.expired))`（L484）后直接 `saveCodes(activeCodes)`（L486）——**自动清除所有过期码**；
  - `newCodes = activeCodes` 中不在旧集合的项（L488–490），无新码且非手动触发时直接返回，避免每 5 小时都发 Telegram（L492–496）。
- 与参考项目 README 一致：`promo-codes.json` 只保存“仍有效”的码，过期自动删除。
- 无签名、无 schema 版本、无人工审核状态、无每条记录的来源链接（只有 `source` 名称如 `Fandom`/`Game8`），且 `release`/`expired` 是 `DD/MM/YYYY` 日期字符串、`first_seen` 为印尼 locale 格式时间。

#### 6.4.4 输出 JSON 结构

[`promo-codes.json`](https://github.com/MyMasWayVPN/genshin-checkin/blob/f3f821a3b9b3aa6bbb4a467c5d95fe8edb181226/promo-codes.json) 顶层是数组（当前快照 14 条），每条结构：

```json
{
  "kode": "TsaritsasCallToArms",
  "support_server": ["America", "Europe", "Asia", "TW/HK/Macao"],
  "reward": ["Primogem ×40", "Mora ×20,000", "Hero's Wit ×3"],
  "release": "16/12/2026",
  "expired": null,
  "status": true,
  "source": "Fandom",
  "first_seen": "16/12/2026, 22.47.19"
}
```

局限：无 `region` 枚举（国际服硬编码为 4 个 server，国服只在 Fandom 数据里零散出现 `China`）；`expired: null` + `status: true` 表示不过期；无法表达 `startsAt`/`lastVerifiedAt`/审核状态/来源 URL；也不支持未来按游戏分片或版本化。

#### 6.4.5 失败、限流与自动执行

- 抓取全部失败时 `main()` 抛出；`main().catch`（L604–622）尝试发 Telegram 告警并 `process.exit(1)`；由于写文件在抓取之后，抛错时通常不会覆盖旧 JSON。但工作流设置了 `continue-on-error: true` + `if: always()` 提交，然后才让 job 失败——如果脚本“先写了文件、后段兑换/通知失败”，仍可能把未完成的写入提交到 `main`，随后 job 标红。
- 限流/重试：页面抓取只有 3 次线性重试（2s/4s）；对 Cloudflare 走 Jina 代理（可能 403 限流）；没有专门的 429 `Retry-After` 解析（这点不如 kissnavel 的兑换限流处理）。
- 自动兑换副作用（非内容通道所需）：`main()` 之后会用 `loadAccounts()` 读取账号，对每个账号/角色调用 `redeemCode()`（L527–600），每码间隔 5.5 秒、账号间 3–5 秒随机延迟（L586、L595），并处理已领取/限流。它把“发现内容”和“使用用户凭据执行操作”耦合在同一个工作流里，扩大了凭据暴露与误操作/风控风险。

### 6.5 两个项目对比

| 维度 | kissnavel/genshin | MyMasWayVPN/genshin-checkin | 对本方案的结论 |
| --- | --- | --- | --- |
| 数据来源 | 国服官方直播接口 + gachage.win / petiti-planet + 国际服 HoYoLAB material / GameWith | Game8（主，Cloudflare）+ Jina Reader 代理 + Fandom API/Page | 采用“官方优先、第三方兜底”的分层来源；每个来源隔离为 adapter，记录 `sourceKind` 与 `sourceUrl` |
| 请求方式与频率 | 用户命令触发、按需 GET；10s 超时的 node-fetch；无定时任务/无重试 | GitHub Actions cron 每 5 小时 + 手动触发；axios 30s 超时、3 次线性重试；失败走代理/备用源 | 由 P3 的定时发现 job 负责抓取；客户端永远只拉静态签名 JSON；频率按来源设限并支持直播窗口临时加速 |
| 国服/国际服 | 命令与数据源显式分流；批量兑换前校验 UID 区服与 `region` 匹配；默认码池不混 | `support_server` 数组；Game8 硬编码 4 个国际服；Fandom 含 China；没有统一的 region 字段/校验 | P0 增加必填 `region`（`cn`/`global`/`all`），同码按区服分 ID；客户端显示区服标签，避免混用 |
| 有效性/过期 | gachage 看 `is-expired`/`data-expires`；pet 看 `expires_at`；官方直播 `remain` + 启发式到期；国际服基本不校验；`unverified` 仅提示仍展示 | 只解析直播/Global 的到期日期；按运行器本地日终判活；缺失过期时间视为永久；状态未复核 | 只采信来源明确的有效性；统一 UTC ISO8601 + `startsAt/endsAt`；缺失 `endsAt` 或 `unverified` 一律 `pending` 人工复核；客户端用服务端校准时间判断 |
| 清理/去重 | 读时过滤；`Set` 去重；无持久化清理 | 按 `kode` 合并、保留旧 `first_seen`、自动清除过期项后写回 JSON | 采用 `(game, region, code)` 去重 + 保留首次发现时间；清理保留期 + 删除比例阈值，异常不误删 |
| 缓存/持久化 | 无码列表缓存；Redis 仅存 6h 批量兑换批次与 7 天兑换结果 | 每次全量写 `promo-codes.json` 并提交到仓库；无版本/无签名/无归档 | 服务端生成带 revision 的签名清单+分片；客户端 ETag/304 + 本地缓存 + 内置种子（P1） |
| 失败/限流 | 获取失败直接告知用户；兑换侧 429 读 `retryAfter`、Redis 锁、5s 间隔 | 3 次重试 + 多源回退 + Jina；工作流 `continue-on-error` 后仍提交；失败 Telegram 告警 | 发现 job 失败不改旧内容；独立告警；429 尊重 `Retry-After` 并停止该源；发布原子化 |
| 安全与边界 | 客户端本地运行、需用户 Cookie 才能自动兑换；第三方源无签名 | 工作流 `contents: write`、把 `ALL_SECRETS_JSON` 注入脚本；抓到新码直接自动用账号 Cookie 兑换 | 客户端只读无凭据；发现 job 无签名私钥；发布 job 审批+最小权限；不做自动兑换 |

### 6.6 可借鉴与不适合照搬

**值得借鉴**

1. **来源分层与区服显式建模**：kissnavel 按国服/国际服拆命令与来源、兑换前校验区服匹配；P0 增加 `region` 必填字段，避免同码跨服误用。
2. **`unverified` 状态显式保留**：聚合站未核实码不混入正式列表；映射为 `reviewStatus=pending`，人工复核后才能 `approved`。
3. **官方接口线索**：`miyolive/index` + `refreshCode`（`exchange.js` L291–296）与 HoYoLAB `material`（L382–420）可作为发现任务的候选来源之一（实施前确认公开可用与条款）。
4. **多源回退 + WAF 识别 + 超时/重试**：参考项目的 3 次重试、10–30s 超时、Cloudflare 挑战页检测、按来源选择请求头，可复用到发现 job；但客户端侧保持我们自己的 4s/8s/20s 双段超时与对冲，不混为一谈。
5. **轻量去重与时间戳保留**：`Set` 去重、按码合并并保留 `first_seen`、保留人工已填写的 `endsAt` 与最早发现时间；P3 的合并策略可沿用并扩展为 `(game, region)`。
6. **定时工作流骨架**：`schedule.cron + workflow_dispatch`、`timeout-minutes`、Node 校验与提交步骤，可作为 P3 §5.4 的参考骨架；但提交必须改为“校验/审核通过后 PR 发布”。
7. **限流意识**：kissnavel 对兑换 429 使用 `Retry-After`/冷却（L22–28、L581–607）并避免并发点击；发现任务对上游 429 也应尊重 `Retry-After` 并停止本轮该源。

**不适合直接照搬**

1. **客户端直接抓第三方页面**：GameWith/Fandom/Game8 页面结构变动、Cloudflare、地域可用性都不可控；我们的客户端只读签名 JSON，抓取全部放 P3 离线任务。
2. **自动用账号 Cookie 兑换**：两个参考项目都做/支持兑换提交（kissnavel 批量兑换、myMasWayVPN 新码自动兑换）。这会把用户凭据带入定时任务，且受 429/风控/已使用状态影响；本通道只复制码/打开来源，不做自动兑换。
3. **用设备/运行器本地时钟与日期字符串判过期**：myMasWayVPN 用 `DD/MM/YYYY` + runner 本地 `new Date()`（L29–61），kissnavel 用 `Date.now()` 和估算到期（`exchange.js` L332–380）。我们坚持 UTC ISO8601 + `Date`/`serverTime` 时钟校准。
4. **缺失过期时间 = 永久有效**：两个项目都有类似弱点（myMasWayVPN `if (!date) return true` L58；gachage 无 `data-expires` 行保留）；我们要求缺失 `endsAt` 的候选必须人工补全。
5. **抓取结果直接提交 `main`/自动删除旧码**：myMasWayVPN 的 `if: always()` 提交与 `activeCodes` 过滤有误清空/提交半成品风险；我们要求校验通过 + 人工审批 + 原子发布，全部来源失败时保持 last-good。
6. **把全部 secrets 注入脚本**：`ALL_SECRETS_JSON: ${{ toJSON(secrets) }}`（`.github/workflows/promo-codes.yml`）不应出现在公开仓库；按 job 最小化注入。
7. **写死第三方站点/服务器列表**：Game8 路径硬编码四个国际服（`promo-codes.js` L173–178），Fandom 数据格式依赖页面表格；我们通过 adapter + 来源白名单 + CI 校验，定期人工复核来源可用性。
8. **用估算时间当权威失效时间**：kissnavel 按 +1/+5 天估算直播码失效（L332–345、L368–380）；我们的 `endsAt` 必须来自官方公告/可靠来源或人工确认，估算值不得直接 `approved`。

### 6.7 建议策略（结合调研更新）

- 先人工运营 2–4 周，验证兑换码页使用价值与更新频率；
- 之后按 §5.4 增加只产出 `pending` 候选 PR 的定时发现 job（GitHub Actions 每 1–2 小时 + 手动触发 + 直播窗口临时加速），来源按官方优先、第三方兜底；
- 任何自动结果不得直接以 `approved` 进入清单；CI 强制检查 `sourceUrl`、`lastVerifiedAt`、`reviewStatus`、`region`、`sourceKind` 与体积；
- 发现/解析失败、0 条候选、删除比例异常时保持 last-good，不提交、不清空，并触发告警；
- 不把自动兑换纳入内容通道；若未来确需自动发布，要求：白名单官方来源 + 双重校验（结构与时间/重复码）+ 人工可一键下线 + 签名密钥隔离 + 受保护 Environment 审批。

---

## 7. P5：国内对象存储与 CDN 方案（账号 / 域名 / 备案 / 成本）

> 当前客户端仍以 GitHub raw / jsDelivr / Worker 为源；国内加速属于后续可选部署，**需要用户提供账号与域名并完成备案**，本期不实际开通。

### 7.1 需要准备的资源

1. **云厂商账号**：阿里云（OSS + CDN）或腾讯云（COS + CDN）任一，完成实名认证（个人/企业主体决定可备案类型与内容合规）。
2. **域名**：
   - 一个已注册域名（或子域名，如 `content.example.com`）；
   - 域名在中国大陆 CDN/OSS 绑定自定义域名时，需要 **ICP 备案**（通过云厂商备案系统提交，通常需要主体证件、域名证书、网站负责人信息；审核周期以管局为准，通常数天到数周）；
   - 部分地区/场景还需公安联网备案（按当地要求）；
   - 若只使用 CDN 默认测试域名或海外节点可暂不备案，但国内访问稳定性/可用性受限，不适合正式发布。
3. **HTTPS 证书**：云厂商提供免费 DV 证书或使用 ACME 自动续期；CDN/OSS 需配置 TLS。
4. **对象存储 Bucket**：
   - 权限设为公共读（仅存放公开内容，绝不放凭据/私钥）；
   - 开启静态网站/默认首页非必需；设置 `Content-Type: application/json; charset=utf-8`，开启 gzip 压缩或由 CDN 压缩；
   - 配置缓存策略：清单 `Cache-Control: no-cache`（依赖 ETag/If-None-Match）；分片可 `max-age=300` 或按 revision 路径缓存；
   - 开启版本/备份与访问日志（可选）。
5. **CDN 加速域名**：
   - CNAME 指向 CDN；
   - 开启 gzip/brotli 压缩、HTTPS、HTTP/2、缓存规则（清单短缓存、分片可缓存）；
   - 配置 CORS 非必需（Android 原生 HTTP 客户端不受浏览器 CORS 限制，但建议保留可控来源）；
   - 防刷/流量封顶告警，避免被恶意刷流量产生费用。
6. **Worker（可选第三备）**：Cloudflare Workers / 国内边缘函数；国内访问稳定性有限，仅作为备用，不作为主源。
7. **发布链路**：签名打包脚本增加 `upload` 步骤（OSS/COS SDK 或 CLI），上传 `content/codes.json` 与分片到 Bucket；客户端源配置增加该 CDN Base URL（放在 Worker/GitHub API 之前或按需调整顺序）。

### 7.2 成本量级（仅估算，实际以云厂商当期价格为准）

- 内容体积：清单 + 若干分片总计 gzip 后约数 KB；若每日更新名单几十次，流量极小（按 GB 计远低于 1 GB/月）。
- 对象存储：少量存储 + 请求次数，月费通常几元以内（有新用户免费额度时可能为 0）。
- CDN 流量：按量计费常见约 0.2–0.3 元/GB（国内阶梯价，具体看厂商与活动）；客户端每次刷新只拉几 KB，1000 次刷新也仅几 MB。
- 域名：约 30–100 元/年（取决于后缀与活动）。
- HTTPS 证书：免费 DV 足够。
- 备案：本身通常免费，但需时间与材料。
- 主要风险不是常规流量费，而是**未设防刷/封顶时的异常流量**；建议设置 CDN 流量封顶告警与访问频率限制。

### 7.3 迁移步骤（后置）

1. 开通 Bucket 与 CDN、完成备案与 HTTPS；
2. 在客户端 `RemoteContentConfig` 增加国内 CDN 源（可先作为首选，jsDelivr/raw 保留对冲/备用）；
3. 用现有 CI 校验后上传内容，验证 ETag/304、gzip、`Date` 头与签名；
4. 观察可用性与流量，确认稳定后再调整源优先级；
5. 在 P0/P1 文档记录源地址与运维责任人（不记录密钥）。

---

## 8. 验收标准

### 8.1 内容与安全

- [ ] 仓库存在 `content/codes.json` 与至少一个按游戏分片，字段完整（兑换码、适用游戏、`region`、奖励、`sourceKind`、生效/失效时间、来源链接、审核状态、下发/最后核验时间）。
- [ ] `docs` 中有字段说明与签名规范文档；清单 Ed25519 验签通过；篡改任一字节（清单或分片）后客户端拒绝采用。
- [ ] `pending`/`rejected` 记录不展示；`unverified`/聚合站候选不会自动进入 `approved`；过期记录进入折叠区；时间统一 UTC 存储并按本地时区展示正确。
- [ ] 清单与全部内容文件按 P0/P3 规范校验（区服枚举、同 `(game, region)` 去重、来源 URL、体积等）；CI 通过。
- [ ] 清单/单分片 gzip 后达到个位数 KB 目标，CI 体积与结构校验通过。
- [ ] 内置种子与仓库内容一致，首次安装离线可看到兑换码页且明确标注离线/数据时间。

### 8.2 网络

- [ ] 连接 4s、读取 8s、整体 20s 预算可验证；连接失败与传输中断在日志/状态中可区分。
- [ ] 主源 1.5s 无响应时并发请求第二源，先成功者胜出并取消其余；失败源不会无限阻塞。
- [ ] 退避重试最多 3 次尝试，带 0.5/1.5/4 秒序列与抖动；仅 GET。
- [ ] 记住上次成功源并在下次优先；jsDelivr / GitHub raw / Worker / GitHub API 四源回退路径存在且可配置。
- [ ] ETag / If-None-Match 生效：304 时复用缓存内容，不重复解析/展示闪烁；gzip 响应正确解压。
- [ ] 服务端时间校准：从响应 `Date` 或内容 `serverTime` 计算偏移，后续过期判断使用校准时间；离线沿用保存的偏移；未校准时 UI 明确提示。

### 8.3 界面与体验

- [ ] 导航可进入「兑换码」页（Compact / Rail / Expanded 三种布局均可达）。
- [ ] 按游戏分组、组内按剩余时间升序；国服/国际服标签可见且不混排；临期（≤48h）有文字+颜色提示；过期折叠区默认收起且可展开。
- [ ] 客户端不直接请求 Game8/Fandom/gachage 等抓取源，不调用兑换接口/不携带账号 Cookie。
- [ ] 使用缓存/种子时显示「离线 · 数据时间 ...」，不得显示为最新；支持手动刷新与下拉刷新。
- [ ] 复制兑换码成功并提示；来源链接可外部打开；加载/空/错误状态均有清晰文案与重试入口。
- [ ] 所有新增 API 调用在页面销毁/切换时正确取消，无泄漏。

### 8.4 工程与交付

- [ ] 仅新增必要的服务/页面/资源/内容/文档文件；公共文件改动限于最小挂接点，未修改 `MainActivity.Info.cs`、`Core/Adapters`、`GameInfoService`。
- [ ] 如实施定时发现工作流：仅产出 `pending` 候选 PR/artifact；失败或 0 条候选不改动已发布内容；发现 job 无签名私钥、无账号 Cookie；发布 job 需审批且最小化 secrets；工作流有 `concurrency` 与超时。
- [ ] 每完成一步在 `docs/android-remote-content-progress.md` 追加进度笔记。
- [ ] 版本升至 `1.0.5` / versionCode `7`，`dotnet build -c Debug` 通过；`dist/android/CheckinHub-1.0.5.apk` 已更新，APK badging 版本号正确，签名与 1.0.4 一致（沿用既有 debug keystore），且 APK 内确认包含种子资源与新增页面代码。
- [ ] 交付说明中如实列出未完成部分（例如无真机验证、Worker 未实际部署、国内 CDN/备案未开通、`events.json` 未接入展示、自动抓取未做等）。

---

## 9. 后续实施顺序建议（续做时按此推进）

1. P0：写内容与生成/签名工具，产出示例 `content/codes.json` + 分片 + 字段说明；实现并单测 Ed25519 验签。
2. P1：实现 Core 内容模型/解析/验签/缓存/时钟 + 独立 HttpClient 双段超时/对冲/退避；用本地 mock HTTP / 单元测试验证 304、gzip、超时、签名失败回落、时钟偏移。
3. P2：Android 内容宿主/种子读取/配置 + 兑换码页 + 最小导航挂接；构建验证。
4. P3：校验脚本/CI 与种子同步；按 §5.4 先落地“本地手动触发 → pending 候选 → 人工审核签名”的最小闭环，再接 GitHub Actions cron；写进度笔记。
5. 版本 1.0.5 构建 APK 并更新 `dist/android`；补齐未完成说明。
6. P4/P5 视运营与用户提供资源后另行推进；自动抓取按 §6.6/§6.7 的边界执行，不进入客户端、不自动兑换。
