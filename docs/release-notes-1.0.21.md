# CheckinHub Android 1.0.21（versionCode 23）发布说明

> 官方 Release：https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.21
> 下载资产：CheckinHub-1.0.21.apk

## 这一版解决什么

1.0.21 是对日常提示做的一次“从用户眼睛看界面”的整理：数据解析与日志不变，把内部播报式的话改成用户需要知道的事情，把还没开始的放回它该在的位置，把时间写得像日常说话。保留 1.0.20 的全部真实数据修复、1.0.19 的逐条解析、1.0.18 的独立卡池、Motion v3 与原创图标，不改数据来源或声称做了真机测试。

## 1. 即将开始的活动/卡池排在最后

- 活动、事件列表里，只有真实开始时间在未来或接口明确标记未开放的条目才算“即将开始”；不按标题猜，未知/缺时间仍保持保守。进行中、可领取等依旧按原业务优先级，未开始全部放在非未开始之后；同为预告按开放时间由近到远，稳定且不修改源数据。
- 卡池先按开放 → 时间未知 → 已结束 → 即将开始排列，再由界面全局后置：某款游戏只有预告，也不会排到其他游戏正在开放的卡池前面。若同一游戏同时有开放与预告，底部预告组会带“即将开始”说明。
- “即将结束”的数量、筛选和活动到期提醒不再把尚未开始的项目当作快结束。
- “显示未开放活动”关闭时仍然全部隐藏；开启时才显示并排在最后，不留空壳。

## 2. 提示说人话，不播报“系统刚才做了什么”

只改 Android 呈现层，适配器的原始 Detail、错误与诊断日志仍保留精确原值、枚举、字段名和时间戳，供技术定位。

| 场景 | 改前（原始数据层仍保留） | 界面现在显示 |
| --- | --- | --- |
| 原神/星铁进行中的派遣 | `status=Ongoing · 剩余 12 小时 35 分 · 预计 2026-12-26 09:05 完成（按接口剩余秒数推算）` | 剩余 12 小时 35 分 · 预计 明日 09:05 完成 |
| 已完成的派遣行 | `status=Finished · remained_time=0`，右侧还写已完成 | 只显示右侧已完成，不再重复原始秒数 |
| 派遣未知枚举 | `未知 status=Paused，未推断完成状态 · avatars 2 个` | 状态暂未确认，请稍后刷新 |
| 派遣混合汇总 | `接口列表共 5 条：Finished 1 条、Ongoing 3 条、状态未识别 1 条；不推断整体完成比例` | 已完成 1 项 · 进行中 3 项 · 1 项状态待确认 |
| 方舟招募截止已过 | `招募中（state=2） · 截止 2026-12-25 19:00 · 接口记录的 finishTs 已到/已过…` | 招募中 · 截止 19:00 已过，状态待同步 |
| 方舟标签刷新有效 | `刷新次数 2/3（refreshCount 接口原值；3 为第三方维护的常量） · 下次刷新 2026-12-26 09:05 · 剩余 …` | 刷新次数 2/3 · 下次刷新 明日 09:05 · 剩余 12 小时 35 分 |
| 方舟刷新次数无效但截止已过 | 含 `接口记录的 completeWorkTime=…已到/已过` | 刷新次数待确认 · 19:00 已过，请重新同步（不丢掉返回过的时间） |
| 录像店营业 | `正在营业（SaleStateDoing）` | 正在营业 |
| 理智/体力字段缺失 | `接口未返回理智字段（curStamina / maxStamina）` | 暂时无法获取，请稍后刷新 |
| 加载空态/错误 | “暂未读取到实时资源数据（可能…接口未返回）…”、“socket…”等 | 暂时无法获取实时资源，请稍后重试；网络连接异常，请检查网络后重试；登录已过期，请重新登录 |
| 检查/签到状态时间 | 带 `HH:mm:ss` | 只到分钟 `HH:mm`；内部日志仍有毫秒 |

还清理了资源卡、日常/活动、战绩详情、角色账号行与提示中的同类开发口吻。完整检查口径、保留/舍弃规则见 [用户文案与显示审计](ux-copy-audit-1.0.21.md)。去冗余不等于美化失败：无法确认、尚未开始、已过期、待重新同步、没有可领奖次数、待结算与可领取等仍明确区分，不会为短而伪造 0、完成、可领或结束。

## 3. 时间像日常说话

以设备本地时区与本地日历日为准，统一由 `UserTime` 格式化并接入活动/卡池/战绩/最近签到等已有出口：

| 关系 | 显示 | 例子（假设现在本地 2026-12-25 20:30） |
| --- | --- | --- |
| 今日 | 只显示 `HH:mm`，不带日期前缀或秒 | 09:05、21:00 |
| 明日 | `明日 HH:mm` | 明日 09:05 |
| 昨日（刚过去） | `昨日 HH:mm` | 昨日 23:59 |
| 同年其他日期 | 简洁日历 `M月D日 HH:mm`（日期没有具体时刻时不硬补 00:00） | 12月27日 08:07 |
| 跨年 | 只有确有歧义时保留年份 | 2027年1月1日 00:05 |

- 活动紧急标签由“今天结束/剩余不足1天/剩余N天”等混合口吻统一为结束时刻，例如“21:00 结束”“明日 09:05 结束”“12月27日 08:07 结束”；紧急程度内部仍决定颜色与排序。
- 卡池开放中“至 21:00 · 剩余 X”；预告“明日 10:00 开放 · 18:00 结束”同一天不重复“明日”；已结束“结束于 昨日 21:00”。
- 预计完成时刻用短时间表达；“预计”仍表明是估算，剩余时长保留，但不再重复长串原始日期与秒。午夜跨日、闰年/年尾由本地日历与固定时钟测试，午夜后“明日”会变成当日纯时刻。
- 仅供程序读写的文件名、存储键、CSV 导出、通知去重键与内部诊断不变，复制日志仍能精准定位。

## 验证与发布

- 离线回归：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` 退出 0，**RESULT passed=81 failed=0**。原有 73 项中更新 2 条被新需求明确替代的旧期望（未来项不再进入到期提醒；卡池预告后置），数据边界回归未删未放宽；新增 8 项 R12 测试覆盖时间格式/时区/跨午夜、活动与卡池后置及不修改输入、开关、派遣/招募/刷新/资源/错误文案，以及 Android 呈现层确实接入的源码接线审计。结果日志见本地 `build/r12-tests.log`（未随源码提交）。
- Android Release 构建：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo -v minimal` 退出 0，**0 errors / 112 warnings**。本次为增量 Release 构建，未声称 clean 构建或与上一包逐字节复现。产物归档 [dist/android/CheckinHub-1.0.21.apk](../dist/android/CheckinHub-1.0.21.apk) 与 Signed 输出逐字节一致：**18,040,820 bytes（约 17.21 MiB）**，SHA-256 **`6915f1a05e89f18f33730d031c120e2ae1482ab07aa353dd6dc1afe75c7a475b`**。
- 包元数据：`aapt2 dump badging` 得 `com.checkinhub.app`、versionCode **23**、versionName **1.0.21**、minSdk **24**、targetSdk/compileSdk **36**，ABI arm64-v8a、x86_64。
- 签名：`apksigner verify --verbose --print-certs` 退出 0，Verifies，APK Signature Scheme v2=true、v3=true；单签名者 CN=CheckinHub,O=Read-More-Books,C=CN，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，与此前正式包相同。
- 升级：同包名同正式证书，1.0.15–1.0.20 可按原方式覆盖；1.0.14及更早仍需卸载旧调试签名版本。旧版 tag、Release、资产与说明保留。未更改更新校验、登录、绑定或发奖行为。

## 未验证边界

- 没有真机/模拟器上的实际渲染截图、字体截断、点击命中、帧率或功耗测试；不能用离线字符串断言声称真机视觉已验收。新文案整体更短、时间为固定格式，但仍建议用户在真机实际查看。
- 未登录真实游戏账号或访问实时认证接口；文案回归使用与适配器当前输出一致的具代表原始字符串及公开结构，无真实账号隐私数据。真实线上若返回全新的未知格式，保守兜底会显示“暂无法确认/请稍后刷新”，必要时在后续版本补规则，而不是泄漏原始字段。
- 未测试应用内下载安装全链路、OEM 主题或不同系统语言/12小时制；本次显示统一24小时制HH:mm。未反汇编 AOT 证明每条新分支，仅源码构建、离线测试、签名包元数据与后续公开回验可核。

## 正式发布与回验

以下为 2026-12-25 完成发布后的实际核验。发布的 APK 就是上文同一归档，没有为发布重新构建、修改或换包。

- **源码提交与 annotated tag**：正式源码提交 `c2de38f2b7e0137969ee40da916a39950f161799`（`feat(android): humanize daily info and move upcoming items last`）已推送 `origin/main`；annotated tag `v1.0.21` 的对象为 `888c474c4145fd52b8cfedb5b1fcf96424415f90`，解引用到上述提交。`git ls-remote origin refs/heads/main refs/tags/v1.0.21 refs/tags/v1.0.21^{}` 回读的 main 与 tag 目标均为 `c2de38f2b7e0137969ee40da916a39950f161799`，tag 对象为 `888c474c4145fd52b8cfedb5b1fcf96424415f90`。未移动旧 tag、未强推。
- **GitHub Release**：REST API `/repos/Read-More-Books/CheckinHub/releases/latest` 实际返回 numeric id **497334596**、node id `RE_kwDOWTPAn84dpLlE`、tag `v1.0.21`、名称 `CheckinHub v1.0.21 — 清爽提示 · 预告后置 · 自然时间`，`draft=false`、`prerelease=false`、`target_commitish=main`、`published_at=2026-12-25T13:07:50Z`；仅一个资产。[公开 Release 页面](https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.21)。
- **已上传的公开资产**：asset id **940681323**（node id `RA_kwDOWTPAn844Eahr`），名称 `CheckinHub-1.0.21.apk`，`state=uploaded`，Content-Type `application/vnd.android.package-archive`，**18,040,820 bytes**，API digest **`sha256:6915f1a05e89f18f33730d031c120e2ae1482ab07aa353dd6dc1afe75c7a475b`**。下载 URL：https://github.com/Read-More-Books/CheckinHub/releases/download/v1.0.21/CheckinHub-1.0.21.apk 。
- **回下载、逐字节与哈希**：通过已登录的 GitHub CLI 按 Range 分片读取 GitHub 实际提供的 Release 资产并保存为本地回下载文件；这与 REST API 返回的 `size=18040820`、`digest=sha256:6915…475b` 一致。回下载文件实测 SHA-256 为 `6915f1a05e89f18f33730d031c120e2ae1482ab07aa353dd6dc1afe75c7a475b`，与 `dist/android/CheckinHub-1.0.21.apk` 和 `src/CheckinHub.Android/bin/Release/net10.0-android/com.checkinhub.app-Signed.apk` 分别 `cmp` 均为退出 0。此次下载走 GitHub API 认证传输，不声称完成了无认证 `curl` 的全量下载。
- **对回下载 APK 独立重跑验包工具**：`aapt2 dump badging` 显示 `com.checkinhub.app`、versionCode **23**、versionName **1.0.21**、minSdkVersion **24**、targetSdkVersion 36，native-code `arm64-v8a`、`x86_64`。`apksigner verify --verbose --print-certs` 退出 **0**：`Verifies`，v2 scheme true、v3 scheme true（v1/v3.1/v4 false），单一签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，与旧正式包一致。
- **文档与资产的关系**：本回验记录与索引中的版本元数据是发布后的文档补丁，不修改产品源码、不重签或替换资产、不移动 `v1.0.21`（仍解引用到 `c2de38f`）。托管 Release 正文同步包含本记录；之后仅提交文档，资产保持同一 id/size/digest。
- **仍属未验证**：上述仅证明发布元数据、下载内容完整性、包身份与签名；没有因此完成真机/模拟器渲染、真实游戏账号在线或应用内安装更新测试。
