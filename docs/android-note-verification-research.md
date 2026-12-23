# 米游社实时便笺 1034 / 绝区零 10035：开源实现调研与应用内联动验证方案

> 调研日期：2026-12-23  
> 目标：确认 1034（原神/星铁等记录接口）与 10035（绝区零便笺）能否在客户端内用同一会话完成官方极验验证，并给出可追溯的开源证据，再按证据实现。

## 1. 结论摘要

- **原神 1034 可以在客户端内完成官方验证**：多个仍在维护的项目使用同一套流程：
  1. 便笺接口返回 `retcode=1034`；
  2. 调 `createVerification` 拿极验参数（v3 的 `gt/challenge` 或 v4 的 `captcha_id/risk_type`）；
  3. 客户端弹出官方极验（`gt4.js` / `gt.0.4.9.js`），拿到 `validate`；
  4. 调 `verifyVerification`，返回 `data.challenge`；
  5. 原便笺请求带上请求头 `x-rpc-challenge: <challenge>` 重试，成功返回 `retcode=0`。
- **绝区零 10035 与 1034 属于同一类「查询遇到验证码」**：Yunzai 插件（ZZZ-Plugin、Miao-Yunzai）把 `1034/10035` 一起归为验证码；`loveMys` 明确同时处理 `[1034, 10035]`，同样走 `createVerification → 极验 → verifyVerification → 带 x-rpc-challenge 重试原接口`。
- **但绝区零 10035 的「便笺接口接受 x-rpc-challenge」缺少当前仍在维护项目的直接证明**：
  - ZZZ-Plugin 自身不实现过码，只把 10035 交给外部 `mys.req.err` Handler；
  - Miao-Yunzai / ZZZ-Plugin 在无人处理时直接提示「遇到验证码，请稍后再试」；
  - 现行有效的 `x-rpc-challenge_path` 例子只覆盖原神 `dailyNote`（Snap.Hutao / paimon-webext）和星铁 `challenge`（genshin.py）。
- 因此实现采用：**原神走已被当前项目验证的 `card/wapi` + `misc/api` 兜底流程；绝区零按 `loveMys` 的通用流程尝试同一套验证，失败/取消后如实降级，不承诺 100% 绕过。** 同时按 Miao-Yunzai / Starward / xiaoyao-cvs-plugin 的做法，向 `/device-fp/api/getFp` 申请服务端签发并持久化的 `device_fp`，稳定设备信息，降低再次触发风控的概率。

## 2. 开源证据（仓库、提交与代码位置）

### 2.1 TeyvatGuide（当前仍在维护，2026-12-22）

- 仓库：`BTMuli/TeyvatGuide`，commit `07d61a8d2804c2a5e7c4358dd17f054f33a52883`（master）
- 便笺 1034 联动验证：`src/components/pageHome/ph-comp-game-status.vue`
  - 第 109-119 行：`buildSignCookie()` 只取 `stoken / stuid / mid`；
  - 第 128-162 行：`fetchDailyNoteWithCaptcha`：先请求便笺；`retcode===1034` 时调用 `miscReq.challenge(buildSignCookie())`；成功拿到 `challenge` 后 `recordReq.daily(cookie, acc, challengeGet)` 重试；用户取消验证则返回失败；
  - 第 164-184 行：`canVerifyDailyNote` + `verified` 标记，保证一次刷新最多弹一次验证（只对当前账号/单账号），避免批量角色时反复弹窗。
- 极验 challenge 获取与回执：`src/request/miscReq.ts`
  - 第 26-43 行：`GET https://bbs-api.miyoushe.com/misc/api/createVerification?is_high=true`；
  - 第 53-70 行：`POST https://bbs-api.miyoushe.com/misc/api/verifyVerification`，返回 `data.challenge`。
- 重试请求头：`src/request/recordReq.ts` 第 358-371 行：`dailyNote` 收到 `challenge` 时追加请求头 `x-rpc-challenge`。
- 请求头与签名：`src/utils/network/getRequestHeader.ts` 第 104-122 行（PC UA、`x-rpc-app_version`、`x-rpc-client_type: 5`、device_id/fp、DS、Cookie）；`src/utils/bbs/TGBbs.ts` 第 8-35 行（BBS 版本 2.121.0，X4 salt）。
- 极验组件：`src/components/func/geetest.ts` 与 `geetest.vue`，同时支持 v3（`initGeetest`）和 v4（`initGeetest4`）。

### 2.2 Snap.Hutao.Remastered（活跃，main）

- 仓库：`SnapHutaoRemasteringProject/Snap.Hutao.Remastered`（main）
- 便笺 1034 自动处理：`src/Snap.Hutao.Remastered/Snap.Hutao.Remastered/Web/Hoyolab/Takumi/GameRecord/GameRecordClient.cs`
  - 第 33-51 行：`GetDailyNoteAsync` 请求 `.../game_record/app/genshin/api/dailyNote` 后调用 `RetryIf1034Async`；
  - 第 239-260 行：`RetryIf1034Async` 收到 1034 → `geetestService.TryVerifyXrpcChallengeAsync(userAndUid.User, headers, token)` → 拿到 challenge → 设置 `x-rpc-challenge` 并重新签名发送。
- 验证接口：`Web/Hoyolab/Takumi/GameRecord/CardClient.cs` 第 28-62 行
  - `GET /game_record/app/card/wapi/createVerification?is_high=true`
  - `POST /game_record/app/card/wapi/verifyVerification`
  - 请求头：`x-rpc-challenge_game`（原神为 2）与 `x-rpc-challenge_path`（便笺地址）；Gen2 + X4 盐 DS。
- 路径与游戏号：`CardVerifiationHeaders.cs` 第 21-24、56-64 行：`CreateForDailyNote`，`ChallengeGame = 2`，path 为 `.../game_record/app/genshin/api/dailyNote`。
- 极验流程：`Service/Geetest/GeetestService.cs` 第 34-80 行（`TryVerifyXrpcChallengeAsync`：create → 极验 → verify → `result.Challenge`），第 82-185 行（aigis 登录与 v3/v4 判定）。
- 端点常量：`ApiEndpoints.csv` 第 40-41 行（create/verify）、第 51-52 行（dailyNote 及其 path）。

### 2.3 paimon-webext（浏览器扩展，commit `03d57a6`）

- 仓库：`daidr/paimon-webext`（main）
- `src/utils/utils.ts`
  - 第 203-255 行：`getRoleDataByCookie` 请求原神 `dailyNote`，`retcode===1034` 作为风控返回；同时记录响应头 `x-trace-id` 到 `traceId_<uid>`；
  - 第 257-313 行：`createVerification` 调 `/game_record/app/card/wapi/createVerification?is_high=true`，带 `x-rpc-challenge_path`（原神 dailyNote）与 `x-rpc-challenge_trace`；
  - 第 315-364 行：`verifyVerification` 调 `/game_record/app/card/wapi/verifyVerification`，成功后写入 `challenge_<uid>`；
  - 第 555-579 行：`appendDeviceFp` 使用 `device-fp/api/getFp` 服务端下发的 fp 并持久化。
- 注意：其 `appendChallenge`（第 581-591 行）把请求头拼错成 `x-rpc-chellange` 且用完即清，属于参考仓库里的缺陷，本实现不照搬该拼写，改用正确头 `x-rpc-challenge`。

### 2.4 loveMys（Yunzai 插件，明确同时处理 1034/10035，commit `7a44608`）

- 仓库：`babanbang/loveMys`（master，2024-02-21）
- `apps/handler.js` 第 24-42 行：监听 `mys.req.err`，对 `1034` 和 `10035` 统一调用 `loveMys.getvali(...)`。
- `model/loveMys.js`
  - 第 6-38 行：`getvali` 先请求原接口，失败则 `geetest()` 取 `data.challenge`，给原接口 `headers['x-rpc-challenge'] = challenge` 后重试一次；
  - 第 40-81 行：`geetest` 里星铁使用 `createGeetest/verifyGeetest`（`/event/toolcomsrv/risk/...`，`x-rpc-challenge_game: 6`）；原神/绝区零走 `createVerification/verifyVerification`（`card/wapi`）。
- `model/mys/apiTool.js` 第 23-47、53-65 行：上述端点、`is_high=true`、极验回执体 `geetest_challenge/geetest_validate/geetest_seccode`；`getFp` 请求 `/device-fp/api/getFp` 并注明「fp 参数用于减少验证码」。

### 2.5 MiyoQian（活跃，2026-12-18，commit `dffbb2e`）

- 仓库：`Marchen-orz/MiyoQian`
- `miyouqian/core/verification.py` 第 1-132 行：
  - 文件头注释即为「米游社 1034 人机验证：createVerification → 打码 → verifyVerification → 带 x-rpc-challenge 重发」；
  - 第 19-43 行：App 请求头（stoken cookie、`x-rpc-client_type: 2`、`x-rpc-app_version: 2.106.2`、K2 盐 DS、固定设备、fp 可用才带）；
  - 第 68-88 行：`send` 最多 `max_retries`（默认 3）次，每次重新获取验证码（旧 challenge 一次性作废）；
  - 第 96-132 行：`createVerification` / `verifyVerification` 走 `bbs-api.miyoushe.com/misc/api/...`。
- `miyouqian/core/captcha.py` 第 43-100 行：v3 回执体 `{geetest_challenge, geetest_validate, geetest_seccode}`；v4 回执体 `{captcha_version:"v4", lot_number, captcha_output, pass_token, gen_time}`；第 107-136 行：`createVerification` v3 识别 `gt+challenge`，v4 识别 `captcha_id/risk_type` 或 `gt+risk_type`。

### 2.6 Yunzai 系便笺插件（Miao-Yunzai / ZZZ-Plugin / miao-plugin）

- `yoimiya-kokomi/Miao-Yunzai` commit `171cf1be6ef4f3900b4e2be452f3015974296cc6`（2026-12-18）：
  - `plugins/genshin/model/mys/apiTool.js` 第 34、172、264 行：三款游戏 `getFp` 均注释「体力接口 fp 参数用于避开验证码」；
  - `plugins/genshin/model/mys/mysApi.js` 第 100-125 行：请求前自动 `getFp` 并把 `device_fp` 放入 `x-rpc-device_fp`；
  - `plugins/genshin/model/mys/mysInfo.js` 第 454-482 行：`10035/1034` 统一视为「遇到验证码」，优先调用 `mys.req.err` Handler，无人处理时提示稍后再试。
- `ZZZure/ZZZ-Plugin` commit `0dd0db4a7a2ae9683fe1b5826ffe8d42c9cdde8e`（2026-12-13）：
  - `dist/lib/error.js` 第 8-23 行：`10102` 未公开/未绑定；`10041/5003` 账号异常；`10035/1034` 验证码；
  - `dist/lib/mysapi.js` 第 244-259 行：`1034/10035/10041` 交给外部 Handler，仓库内无过码实现；
  - `dist/lib/mysapi/tool.js` 第 43-46 行：绝区零便笺端点为 `/event/game_record_zzz/api/zzz/note`（与本项目一致）。
- `miao-plugin` commit `aeeb694fc1d11971a51969d253c817b141aaa2c0`（2026-12-22）：仓库内没有便笺请求/过码实现，便笺能力来自上述 mys 模型；仅 `apps/profile/ProfileGrow.js` 里出现阈值数字，与 1034 无关。
- `xiaoyao-cvs-plugin` commit `b28cb247ab21bb02effd231ed919fa9d50133ea7`（2026-12-23）：
  - `model/mys/device.js` 第 4-23 行：明确说明「设备反复变化、或 device_id 与型号对不上，比稳定设备更容易被要求验证（retcode 1034）」，因此按 ltuid 固定 device_id/device_name/device_model/sys_version，并强调 device_fp 由 `/device-fp/api/getFp` 下发；
  - `model/mys/mihoyoApi.js` 第 271-287 行：早期 `misc/api/createVerification` + `verifyVerification` 的 v3 用法。

### 2.7 其它旁证

- `Scighost/Starward`（main）：`GameRecordClientBase.cs` 第 104-124 行统一带服务端 `x-rpc-device_fp / device_name / device_model / sys_version / channel`；`DeviceFpClient.cs` 第 69-88 行 POST `https://public-data-api.mihoyo.com/device-fp/api/getFp`（JSON，无 DS）。
- `seriaati/genshin.py` commit `3ea001fa140216c873b4b426e965705e78b62c6d`（2026-12-23）：`genshin/constants.py` 第 145 行 `GEETEST_RETCODES = {10035, 5003, 10041, 1034}`；`errors.py` 第 386-406 行仅抛 `DailyGeetestTriggered`，未自动处理便笺验证。
- 说明：GitHub 搜索未找到与用户提到的「SnakeGDK」同名的便笺实现（可能未公开或改名）；已用上述活跃项目覆盖同等能力。

## 3. 选定实现方式（按证据落地）

### 3.1 触发与错误码分类

- `1034`：原神便笺风控验证码（也用于其它米游社记录接口的极验风控）。
- `10035`：绝区零便笺风控验证码；`5003/10041` 按开源分类是账号异常，不当作极验处理。
- `10102`：数据未公开/未开启便笺，继续单独提示。
- 只在便笺请求上触发应用内验证，不因为活动日历/战绩失败反复弹窗。

### 3.2 稳定设备指纹（降低触发率）

- 请求 `/device-fp/api/getFp`（Miao-Yunzai / Starward / xiaoyao-cvs-plugin），把服务端返回的 `device_fp` 持久化到账号 `Meta["deviceFp"]` 并标记 `deviceFpServer=1`；取不到时回退现存随机值，不覆盖已取得的服务端值。
- 仍使用每个账号固定的 `deviceId` 与 `deviceFp`，避免每次请求换设备。

### 3.3 验证接口与重试

1. 便笺请求（`dailyNote` / `event/game_record_zzz/api/zzz/note`）返回 `1034` 或 `10035`。
2. 优先用缓存 challenge（短时 10 分钟）带 `x-rpc-challenge` 重试一次。
3. 无可用 challenge 且不在冷却期，则调 `createVerification`：
   - 首选 `GET /game_record/app/card/wapi/createVerification?is_high=true`（Snap.Hutao / paimon-webext / loveMys），按记录接口签名（X4 + Gen2）与 Cookie；原神带 `x-rpc-challenge_game: 2` 与 `x-rpc-challenge_path: https://api-takumi-record.mihoyo.com/game_record/app/genshin/api/dailyNote`；星铁带 `x-rpc-challenge_game: 6`；绝区零按 loveMys 的通用方式不带 challenge_path/game；
   - 若首选失败，兜底走 `GET https://bbs-api.miyoushe.com/misc/api/createVerification?is_high=true`（TeyvatGuide / MiyoQian），使用 `mid/stoken/stuid` 签名 Cookie + BBS 请求头。
4. 把返回数据规范化后交给 Android 现有官方极验层（`SolveMiHoYoCaptchaAsync`）：
   - v3：保留 `gt + challenge`；
   - v4：把 `captcha_id` 映射为 `gt`，保留 `risk_type`，不携带 `challenge` 字段，避免被误判成 v3。
5. 用户完成后回执：
   - v3 提交 `{geetest_challenge, geetest_validate, geetest_seccode}`；
   - v4 提交 `{captcha_version:"v4", lot_number, captcha_output, pass_token, gen_time}`（MiyoQian）。
   - 与创建同通道 `verifyVerification`；主通道失败时尝试另一通道，取 `data.challenge`。
6. 原便笺请求加 `x-rpc-challenge` 重试一次；成功则正常展示数据，并写入会话标记；失败/取消按降级文案展示。

### 3.4 防反复弹窗与限流

开源项目普遍不长期缓存 challenge（TeyvatGuide 一次刷新最多验证一次；MiyoQian 每次重取、最多 3 次；loveMys 重试一次）。本实现按用户要求补充更保守的会话控制：

- **challenge 复用**：验证成功后缓存 `challenge` 10 分钟；下次 1034 先尝试复用，成功不再弹窗。
- **成功会话标记**：验证成功后 5 分钟内再次遇到风控，不立即重复弹窗（先试缓存 challenge，失败则直接降级说明）。
- **取消/失败冷却**：用户取消或验证失败后 3 分钟内不再弹出；同一账号 3 分钟内最多弹出一次（避免多角色/连续刷新连环弹窗）。
- **重试上限**：一次请求最多重试 1 次；create/verify 每个通道只做 1 次，不循环刷接口；验证前等待 250ms 再重试。
- **后台任务**：后台提醒/Worker 没有界面 `CaptchaSolver`，不会尝试弹窗，直接按风控失败处理并在应用内提示；只有前台刷新才触发验证层。

### 3.5 仍无法绕过的情况（如实告知）

- 服务端对该账号/IP 强制要求官方 App 客户端环境（设备证明、签名、私有风控），完成验证后仍返回 1034/10035：此时只提示原因，不承诺绕过。
- `createVerification` / `verifyVerification` 拒绝当前 stoken 会话、需要重新登录或账号被限制：提示重新登录或稍后重试。
- 极验组件脚本无法加载（无网络/被拦截）：验证层报错，降级为说明文案。
- 同一账号多角色同时被要求验证：按 TeyvatGuide 思路一次刷新只主动弹一次，其余角色复用/等待下次刷新，避免连环弹窗。
- 绝区零 10035 虽有 loveMys 的通用成功先例，但缺少当前活跃项目对该端点的直接证明，因此按「尝试同一流程 + 失败降级」处理，不作为保证可用承诺。

## 4. 选定方案落地位置（本轮代码）

- Core：`src/CheckinHub.Core/Adapters/MiHoYoAdapter.cs`
  - 稳定服务端设备指纹：`EnsureServerDeviceFpAsync`（约 L3043，调用 `/device-fp/api/getFp` 并持久化到 `Meta`），在便笺/战绩查询入口使用（约 L963、L1072）；
  - 便笺请求与验证联动：`QueryNoteWithVerificationAsync`（约 L1491）、`RequestNoteVerificationChallengeAsync`（约 L1590）、`SolveAndVerifyNoteAsync`（约 L1650 起）、`BuildVerificationBody`（约 L1782）、`BuildMiscVerificationHeaders`（约 L1840）；
  - 降级文案：`DescribeNoteFailure`（约 L1870）。
- Android：`src/CheckinHub.Android/MainActivity.Dialogs.cs` 第 ~1995 行：官方极验层复用登录组件，标题改为通用「完成官方极验验证后继续」。
- 相关但独立的改动：活动官方图标（`ProgressStat.IconUrl`、`ActivityIconView`、`BuildProgressRow`）、自动更新失败浏览器按钮（`AutoUpdater.ReleaseUrl`、`OpenInBrowser`），见 `docs/android-game-info-research.md` §10 进度记录。
