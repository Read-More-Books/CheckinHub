# CheckinHub v1.0.24 发布说明

> 2026-12-26 · 更正奖励口径 · 社区打卡与游戏签到分别结算 · 已到账的今日奖励不再叫“预览”

## 先更正上一版的错误判断

上一轮你说明“打卡未成功，签到奖励确实领取了”。核对截图后确认：同一米游社账号下，**社区签到（每日打卡）**与**游戏签到福利**是两条独立渠道。

- 红色的「社区签到 · 原神」「社区签到 · 崩坏：星穹铁道」返回 retcode 1034，需要安全验证，这两项社区打卡确实没有完成。
- 蓝色的「游戏签到 · 原神」「游戏签到 · 崩坏：星穹铁道」由服务端 `is_sign = true` 确认今日已签到，游戏内奖励也确实到账；你已确认实际领取。奖励名称来自当日奖励日历，并不代表它只是预告或没有发放。

因此，不能把“社区打卡未完成”和“游戏奖励已领取”当成互相矛盾，也不能用红字否定已到账的奖励。v1.0.23 把日历奖励名称统一叫作「仅排期预览」，这是由上一轮过度推断造成的错误文案，v1.0.24 更正：

| 条目 | 真实状态 | v1.0.24 显示 |
| --- | --- | --- |
| 社区签到 · 原神（1034） | 本版块打卡未完成，待验证 | 未完成 · 待安全验证；不显示奖励 |
| 游戏签到 · 原神（is_sign=true） | 今日已签到，奖励已到账 | 已完成 · 已签到；今日签到奖励 · 杏仁豆腐 ×3；本月第 26 天 |
| 同一账号的两项合并 | 一项完成、一项未完成 | 已完成 1 · 未完成 1（1 项待验证） |

### 哪些结论保留，哪些撤回

- **撤回**：“你的奖励只是日历预览、不能证明领取”“数字 `success=1` 的 bug 就是截图里奖励出现的原因”。截图中的两条已完成来自 `is_sign = true` 路径，你已确认真实到账；没有当天原始响应，不应把两件事强行归成一条因果。
- **保留**：旧 `ReadBool` 不能识别数字 `1` 是确定的独立缺陷，已有离线反射探针。风控挑战可能因此被误记为成功，v1.0.23 起的三态解析保留：只有明确 `0/false/"0"/"false"` 才记本次成功，缺失/未知则报告未完成 · 无法确认。
- **保留**：1034 的社区签到仍是未完成，不能因为游戏奖励到账就改成已完成；已完成的游戏签到也不会因为社区打卡被拦截而被撤销。
- **保留**：自动签到、自动检查更新默认关闭；同账号被要求验证后停止继续自动提交；派遣首次展开、便笺告警与全页图标修复均保留。

## v1.0.24 具体改动

1. **已完成游戏签到正常显示今日奖励**：米游社游戏签到成功或已签到时，奖励胶囊用强调色显示「今日签到奖励 · 杏仁豆腐 ×3」。新记录、旧历史记录都按此显示，不再出现“仅排期预览”“非本次领取凭证”。
2. **日历只负责奖励名称**：`RewardIsCalendar` 仍保留为内部名称来源标记，不参与成功判定，也不表示未到账。是否完成仍只由服务端 `is_sign = true`、明确的本次签到成功或明确的已签到响应决定。
3. **未完成项绝不展示奖励**：社区签到待验证、普通失败或提前放弃的行不显示奖励胶囊，即使记录里残留奖励文字；历史 CSV 也只给已完成项导出奖励内容并去掉旧的“排期预览/非领取凭证”前缀。
4. **风控说明写清影响范围**：社区 1034 与熔断跳过提示新增“这只影响社区打卡，已确认完成的游戏签到与今日奖励不受影响，也不会被撤销”。同一账号的已完成与未完成继续分别计数、分别着色。

本版相对 v1.0.23 只更正展示口径、导出和说明文字，不改变网络请求、风控熔断、签到成功判定或自动启动默认值。

## 验证记录

- 离线回归：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` 退出 0，**RESULT passed=98 failed=0**。保留三态解析、1034 未完成、默认关闭、派遣与图标回归；奖励断言改为“已完成游戏签到保留真实奖励文案”，并新增跨渠道回归：同一账号社区待验证 + 游戏已签到带奖励时，完成 1、未完成 1、待验证 1；待验证行无奖励，已签到行保留「今日签到奖励 · 杏仁豆腐 ×3」，账号与总标题同时显示两面。
- Release 构建：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo -v minimal` 退出 0，**0 errors / 114 warnings**，约 1:14.42。较上次构建日志多出的两条 CS8602 位于未改动的 `KuroAdapter.cs` 与 `SklandAdapter.cs`；本轮改动文件未新增编译警告。
- 版本：**1.0.24（versionCode 26）**；归档 `dist/android/CheckinHub-1.0.24.apk` 与 `com.checkinhub.app-Signed.apk` 一致，**18,160,173 bytes**，SHA-256 `2cd80c7431ec4cd5e5dc41a161b138bc8e6cdb2c7f16ea3a75d8c989fab33e06`。
- 本地 `aapt2 dump badging`：`com.checkinhub.app`，versionCode 26 / versionName 1.0.24，minSdk 24，target/compile 36，ABI arm64-v8a、x86_64；`apksigner verify --verbose --print-certs` 退出 0，v2/v3 true，单签名者 CN=CheckinHub, O=Read-More-Books, C=CN，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，可覆盖 1.0.15–1.0.23。

## 未实测边界

- 本轮修改由离线逻辑测试、源码接线与构建/签名验证覆盖；没有连接真机、模拟器或真实账号重新执行签到。你在真机上确认的到账事实用于更正产品口径，不被冒充成本轮在线测试。
- 1034 是否再次出现、900 ms 间隔是否足够降低再次验证的概率仍取决于米游社服务端；应用不绕过官方验证。

## 正式发布与回验

- **2026-12-26**：正式源码提交 `8744ca073a869ed7d5b9ff25af907a8ef2cffc3f` 已推 `origin/main`；annotated tag `v1.0.24` 对象 `e45fd7c4fad21a2c2aeac71cb7d19fa4f52cbbda` 解引用到该提交。公开 [GitHub Release v1.0.24](https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.24) id **498164147**（node `RE_kwDOWTPAn84dsWGz`），非草稿、非预发行，`target_commitish=main`，`published_at=2026-12-26T07:43:03Z`，`/releases/latest` 返回同一 id/tag。
- **公开资产**：API 回读唯一资产 `CheckinHub-1.0.24.apk` id **945155963**（node `RA_kwDOWTPAn844Ve97`），`state=uploaded`，**18,160,173 bytes**，`digest=sha256:2cd80c7431ec4cd5e5dc41a161b138bc8e6cdb2c7f16ea3a75d8c989fab33e06`。下载直链：<https://github.com/Read-More-Books/CheckinHub/releases/download/v1.0.24/CheckinHub-1.0.24.apk>。
- **独立回验**：从已公开 Release 下载的资产与 `dist/android/CheckinHub-1.0.24.apk`、`com.checkinhub.app-Signed.apk` 两次 `cmp` 逐字节一致，SHA-256 均为 `2cd80c74…fab33e06`；对回下载包重跑 `aapt2 dump badging`：`com.checkinhub.app`、versionCode 26 / versionName 1.0.24、minSdk 24、target/compile 36、ABI arm64-v8a 与 x86_64；`apksigner verify --verbose --print-certs` 退出 0：Verifies，v2=true、v3=true，单签名者 CN=CheckinHub, O=Read-More-Books, C=CN，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`。旧 v1.0.23 / v1.0.22 / v1.0.21 / v1.0.20 / v1.0.19 / v1.0.18 的提交、标签、下载资产全部保留。
- **范围**：这里只验证公开源码、Release APK、元数据和离线测试，不替代真机或真实账号在线重测。