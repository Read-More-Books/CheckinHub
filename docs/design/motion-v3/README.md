# CheckinHub Motion v3 · 专业动效规范与 1.0.18 落地记录

状态：**已实现进 1.0.18 源码并离线验证**。本文记录 before→after 的设计依据、参数、安全边界和证据等级；它是设计规范与诚实交付记录，不把纯逻辑/构建检查冒充实机帧率测试。历史 [motion-v2](../motion-v2/README.md) 的调研保留，v3 取代其中“只出设计、不改实现”的边界。

## 1. Before：到底哪里“枯燥”

| 观察到的旧实现 | 为什么显得机械、廉价或费电 | v3 的处理 |
| --- | --- | --- |
| 启动页是持续运动的极光氛围底，多个模糊/渐变/光晕随帧绘制；品牌只是落印与文字 | 装饰比内容更抢眼；每帧分配绘制对象与模糊成本，品牌与产品关系说不清 | 撤掉极光位图与持续背景；用新三叶合签扁平纸签，三段错峰落定后停住；退出与内容交接是设计好的有限帧序列 |
| 背景 `AuroraBackgroundView` 一直重绘渐变、星屑 | 装饰运动与任务无关，喧宾夺主且耗主线程 | 改为静止暖纸/深墨纯色底层，`NotifyScrollActivity` 保留空实现兼容调用方；不再创建装饰动画 |
| 各页多数是统一 160ms 淡入 + 微小位移，品牌/页面/卡片没有层级节奏 | 每次切换同一种淡入像刷新画面，不像位置关系 | 品牌 540ms 完成编排；页面 220ms/6dp 落位；卡池卡片 220ms/10dp，按可见次序最多四拍编排；局部内容与控件用更短 token |
| 卡池只是“活动与卡池”里的一堆同质行；新面板出现无重点 | 值得优先扫读的信息埋在混排里 | 独立卡池面板块、专属票根轮廓、状态色脊、分类/阶段先行；只在首次进入做一次克制的错峰，刷新不重播表演 |
| 控件的按压/勾选/开关在 Reduced 档可能停掉或跳变 | 动效档位被误当成总开关；短反馈是可用性不是奢侈品 | 控件仍走 100ms 微过渡；只有 Full 才有按压缩放与持续旋转；总开关关闭/系统动画缩放关闭才即时 |
| 动效时长、距离、曲线散落在调用点；旧回调与生命周期靠零散判断 | 改一个场景不会带动系统；重入/disposed animator 是真实回归风险 | Core 的 `MotionSpec` 是唯一预算来源；新入场用 epoch + 按帧 generation，ValueAnimator 走强引用租约登记 |

这不是“全 App 推倒重画”：既有认证、更新、数据语义、其他页面布局保持范围；v3 重做启动品牌、装饰底层和本任务新增/迁移的运动路径。旧控件内部仍可能有历史硬编码时长，不能声称全仓库每一处都已 token 化。

## 2. 节奏语法与 token

三项原则：**反馈跟手、进入有落点、退出不拖尾**。只改变 `alpha`、`translationY`、`scale` 等表现属性或自绘内容，不通过动画驱动整个页面的重新测量。所有位移是朝最终位置的收敛，无旋转入场、无抖动、无弹性过冲、无循环闪烁、无逐帧数字滚动。

| Token | Full 值 | 语义 |
| --- | --- | --- |
| `PressInMs` / `PressOutMs` | 90 / 170 ms | 按下立刻缩到 0.975；松开较慢回 1，避免闪缩 |
| `StateMs` / `ControlMs` | 180 ms | 勾选、选中等状态着色/滑移；Reduced/LowEnd 为 100ms，Off 0 |
| `EnterMs` | 200 ms | 普通局部内容/行进入 |
| `PageEnterMs` | 220 ms | 页面沿同一纵轴从下方 6dp 落位；不自称可跨 activity 共享元素 |
| `BannerEnterMs` | 220 ms | 卡池卡片，较普通行略重但不拖沓 |
| `ExitMs` | 140 ms | 退出更快、位移更小，不抢下一次进入 |
| `RefreshSettleMs` | 180 ms | 刷新回执收束的规范值；不强制替换既有已校准的 PullRefresh 物理参数 |
| `BrandIntroMs` | 540 ms | 启动标志+字标+七格的总节奏，结束即停 |
| `StaggerStepMs` / `StaggerMaxItems` | 36ms / 4 | 仅首次进入的可见前四拍；第 4 个以后同批到达，不让用户排队等 |
| 距离 | Enter 8dp、Page 6dp、Banner 10dp、Exit 3dp | 小到解释层级，不把内容甩来甩去 |
| 缩放/透明度 | 普通/卡池进入起点 0.985→1；按压 0.975→1；退出 0.99/0；alpha 进入0→1、退出→0 | 透明度是必要的；缩放只是按压/轻落位，不夸张弹跳 |
| 曲线（cubic-bezier） | Standard `(.20,0,0,1)`；Enter `(.05,.70,.10,1)`；Exit `(.30,0,.80,.15)` | 标准即时；进入快速离起、柔软落位；退出即快离不拖尾。控制点均在 [0,1]，不过冲 |

**编排**：普通动态只有 Full 才有位移/缩放/错峰；Enter 与 Exit 非对称（进入 200/220ms 有余地，退出 140ms 更短更小）。`MotionSpec.EnterPlanFor`、`BannerEnterPlanFor`、`PageEnterPlanFor`、`LaunchEnterPlanFor`、`ExitPlanFor` 把时长、延迟、纵向距离、起始缩放建模成纯数据；Android 层只消费计划，不在每个调用点另造曲线。

## 3. After：落在哪些真实场景

### 3.1 启动品牌 → 内容的手势过渡（重写 `Ui/LaunchView.cs`、`MainActivity.Shell.cs`）

Full（540ms 预算，全部由 `MotionOwner` 的 generation 守卫写入自绘状态 `_t`，不是每帧新对象）：

1. 0–160ms 暖纸圆角票根淡入；0–360ms 三叶整体从 0.94 柔和放大到 1（Enter 曲线，无过冲）。
2. 约 40ms 起第一片松墨叶沿自身轮廓揭示（240ms）；100ms 起第二片松墨叶（220ms）；200ms 起朱砂“今日”最后落定（220ms）。三次揭示不是同时闪出，也不循环。
3. 260–540ms 字标随笔抬升最多 6dp 并淡入；310ms 起七个星期格依次以 24ms 步距/每格 80ms 从 4dp 下方、0.92 缩放入位；今日格用朱砂/Accent 填实并带勾。总长包含最后格，结束停在清晰静态终态。
4. 内容已布局后与品牌退出重叠交接：品牌用 Exit 曲线 140ms 上提最多 3dp 淡出；同一时间起点 `PlayEntrance(_pageHost, LaunchEnterPlanFor(Full))` 让内容 240ms、从 6dp 下方以 Enter 曲线落位。退出比进入短，品牌退位同时内容接手，避免旧实现先黑一段再淡入的层级断裂。
5. Reduced：图形直接终态，仅字标 alpha 100ms 交叉；LowEnd：160ms 静态驻留，不做 540ms 编排/循环；Off：0ms 直接呈现，迁出后移除启动覆盖。Reduced/LowEnd 的退出与内容落位均为 80/100ms 的纯透明度，无位移缩放。低端/省电判断来自现成 `MotionSpec.Resolve`，不靠降低帧率或放宽 Jank 阈值掩盖。

证词边界：以上是已编译实现与纯计划断言；没有高速摄像机或真机帧时间序列，不声称每个中间帧已由人眼/录屏验收。

### 3.2 页面转场与共享纵轴（`MainActivity.Pages.cs`）

旧：整页容器统一 FadeIn160ms/4dp。新：正常页面进入由 `AnimatorUtil.PlayEntrance(root, MotionSpec.PageEnterPlanFor(...))` 控制，Full 为 alpha 0→1、translationY 从 +6dp 收敛到 0，220ms Enter 曲线，scale=1 不为了效果缩整页；Reduced/LowEnd 100ms 纯透明度无位移，Off 立即终态。页面/区块共享“从下方回到自己的位置”的纵轴语法；筛选后的内容仍保留 110ms 的轻淡入（低档≤100ms、Off 即时），不与整页移动混在一起。`CancelView` 在每次入场前取消同一视图旧动画，随后用新 epoch 登记；`PostDelayed` 真正触发前重核 epoch 与 attached，旧延迟不会写入新页面。

### 3.3 独立卡池卡片（`MainActivity.Banners.cs`）

每张卡是暖纸面上的一张小票根：Surface2 平涂、12dp 圆角、低对比 1dp 描边、左缘 3dp 状态色脊；元信息行先显示 光锥/角色/武器 + 开放中/即将开始/已结束/时间待确认，标题用 13.5sp 粗体，时钟用等宽数字与第二级文本；只有官方 IconUrl 或已映射真实本地图标才出现 22dp 图标，无图不占位。状态用文字+颜色双重编码，朱砂/天青等颜色不是唯一线索；没有伪造概率、推荐或奖励。

首次进入时，每张可见卡由 `PlayEntrance(card, MotionSpec.BannerEnterPlanFor(UiKit.MotionMode,index))`：Full 220ms、从 +10dp、scale0.985→1，延迟=min(index,3)×40ms（总预算≤340ms）；Reduced/LowEnd 则 100ms 纯透明度、无延迟无位移无缩放；Off 直接终态。卡片正文用 Click? 无整卡点击作假反馈，只有实际“刷新”按钮才可操作。只对首次进入的面板构建捕获 `_entranceAnimate`；数据刷新/原地重建不应再逐张播一次入场——层级只在第一次建立时解释，陈旧刷新不闪烁。

### 3.4 数据刷新、进度与空/错误/成功

- **卡池原地刷新**：`RebuildBody()` 在数据更新后仍执行既有 `AnimatorUtil.FadeIn(body,110,0f,100)`；完整档只淡入内容，不重播错峰移动；关闭/系统动画缩放下直接显示。新卡池面板登记 `ComputeBannerSectionSignature`（含类型、起止、状态等）且实时更新走该路径；未开放的隐藏语义见第 5 节。没有把“刷新成功”强行做成全屏动画或把错误藏进插画。
- **加载/空/错误**：卡池面板在读取时用有真实生命周期的 Spinner（Full 才持续旋转，其他档静止弧）；空状态区分“未勾选任何游戏”“已隐藏尚未开放卡池”“所选游戏暂未提供可展示卡池”，沿用 GlassPanel/普通文字行，不伪造卡池；错误回执仍由现有内联重试条/诊断路径承担，不把网络失败说成没有卡池。扫描/成功条等旧场景未重写，只确认未移除其可访问退出路径。
- **概览脉冲、进度条、日历格等既有运动**：保留原有业务绑定与 `AnimatorUtil.Start` 强引用登记。进度条只在首次出现且非低端、非关闭时播一次，加载/后续增量不反复动；概览签数组不因本次新增卡池而改成持续炫技。它们未被全部重新配速，`RefreshSettleMs`/`ExitPlanFor` 属规范预留，不能把 token 常量等同于所有旧调用已经使用。
- **表单/按钮即时反馈**：`AuroraButton` 保留类名兼容，但按下/松开改读 `MotionSpec.PressInMs` / `PressOutMsFor`；仅 Full 且允许运动时按下 90ms 缩到 0.975，松开/取消用 170ms Standard 回 1，非 Full/失焦/禁用归位。复选框、开关仅由 `SetMotion(_motionEnabled)` 决定总闸；Reduced/LowEnd 仍以 100ms 微过渡着色/位移，Off 即时。修复了旧 fallback 把 `UiKit.MotionEnabled`（只代表 Full）写进控件永久 `_motion` 的 bug；detach 会取消自家动画并收束到逻辑状态，不抛已释放异常。Spinner Full 780ms Linear 循环，其他档静止显示半透明弧；不把加载指示硬删掉导致用户不知道正在工作。

## 4. 生命周期、防重入、减少动态与低端降级

**权威档位**：`MotionSpec.Resolve(userEnabled, animatorDurationScale, lowRamDevice, powerSave)`。用户关闭或系统动画倍率≈0 → Off；否则低内存设备 → LowEnd（优先于省电和倍率）；否则省电或倍率<0.999 → Reduced；否则 Full。`UiKit.MotionMode` 保存档位，`UiKit.MotionEnabled` 只表示 Full；用户总开关 `_motionEnabled` 单独保存，避免把 Reduced/LowEnd 误判成 Off。启动视图 Policy 也遵守这一点。已有“界面动效”设置立即刷新档位并重设控件；关闭后全部即时终态。

| 档位 | 品牌/页面/卡池进入 | 按压、勾选、开关 | 持续装饰/旋转 |
| --- | --- | --- | --- |
| Full | 200–540ms 计划内位移/缩放/错峰；曲线不过冲 | 90/170ms 按压缩放；状态180ms | 仅加载 Spinner 等有意义的进行中指示 |
| Reduced（系统减少动态或省电/动画倍率降低） | ≤100ms 纯 alpha；无位移、无缩放、无延迟错峰；启动字标100ms、红印不落定动画 | 压缩位移/缩放取消；勾选/开关等约100ms 轻过渡 | 无持续装饰、Spinner 静止弧 |
| LowEnd（低内存） | ≤100ms 纯 alpha；启动静态停留160ms | 仅必要短反馈，无按压缩放 | 无持续装饰、进度条不新建动画器 |
| Off（用户关/系统动画关） | 0ms 直接终态、覆盖层即时移除 | 即时 | 无 |

**强引用登记与代次**：`MotionOwner.Next()/Invalidate()` 分配/作废代次。`AnimatorUtil.Start(animator, owner, generation, onFinished?)` 把 animator 登记到单个 `AnimationLease`，`Running` 字典在播期间强引用；回调前再次核对租约仍是当前项与代次，`AnimationEnd` 只做一次释放，移除强引用再安全 dispose；错误/取消/重复 End 不重复回调。`CancelOwned/Invalidate` 在离屏、重入新一帧时清旧动画并阻止旧回调写状态。新 `LaunchView` 的 brand/fade driver 与 Spinner 等新改路径采用该 API；其 `OnDetachedFromWindow` 和 `StopAnimators` 都 Invalidate 并取消。`PlayEntrance` 的 ViewPropertyAnimator 用独立 epoch：同步取消旧、登记新；延迟用新 epoch 守卫；结束/取消/重置均清登记。CheckBox/Toggle/按钮自己的 animator 保留原字段取消并 dispose，再把可访问逻辑态落到终态。Activity 销毁仍走现有 `AnimatorUtil.CancelAll`。没有重现已释放 animator 的旧模式作为新增动画基础。

**性能**：只动 alpha/transform 或新启动页直接写浮点进度后 Invalidate 自绘，每帧不生成位图、不模糊、不重新布局；新背景零 animator、零持续重绘。去掉旧启动页每帧新 Paint/Gradient/Blur；未提高任何慢操作/Jank 阈值，未删除低端机门控。**未实测**：无可用实机/模拟器运行时，因此不提供真实 60fps、掉帧、PSS/电量曲线；编译成功与算法预算不等于帧率实测。

## 5. 数据边界与纯逻辑验收（R9 关联）

- `ProgressStat.Section` 是成员资格唯一权威（默认 Activity，显式 Banner）；`BannerType` 区分 Character / Weapon / LightCone / Unspecified。`Period` 只用于展示，不参与 `BannerCatalog.IsBanner`。`BannerCatalog.Partition` 把卡池从 Activities/Events 合集中拆出，普通活动顺序保持；以 Label+类型+起止时间的 Ordinal 精确身份去重，不把名称含“卡池/祈愿”的普通活动升级。
- 星铁只从日历 `avatar_card_pool_list` / `equip_card_pool_list` 两个明确数组生成角色/光锥卡池；普通 `act_list` 仍是活动、`challenge_list` 仍是挑战。鸣潮只认库街区 wiki `events-side` 正式栏目的精确标题“角色活动唤取”“武器活动唤取”，不再用包含“角色/武器”子串；其他带这些字的攻略/养成活动留普通活动。原神、绝区零当前读取的活动日历没有明确卡池分类字段，不凭宣传名推断；其他适配器无此来源则不造卡池。
- 独立“卡池”面板只在概览/社区（含该社区所选账号快照）按显式 Section 展示；活动面板只处理非卡池普通项，不再出现“活动与卡池”混排。时间阶段由 `BannerCatalog.Describe`：显式未开放或 Start>now → 即将开始；End>0 且 End≤now →已结束；有起或止且未结束→开放中；无时间→时间待确认。已结束卡池不因源过滤而伪造“开放中”；缺失结束时间也不被当作过期丢弃。
- **显示未开放活动**仍用同一持久化设置与 `ProgressVisibility.Accepts`：关闭时卡池隐藏 Upcoming，保留开放/已结束/未知；空结果说明“已隐藏尚未开放”而不谎称没有卡池。读取中/未选游戏/所选游戏暂未提供等状态各有真实文案。卡池局部区不受活动区的游戏/即将结束临时筛选误伤；这点与“显示未开放”是两个不同筛选纬度。变更签名含分类意义字段，避免切换类型但标题相同不刷新。卡池没有概率、抽取建议、奖励推断或虚构图标。

## 6. 离线证据与复现

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release`：**47 通过 / 0 失败**（原 35 + `Round3Tests` 新增 12）。覆盖显式分类、时间边界、开关/空态前提、稳定拆分与精确去重、排序、签名分类字段、星铁 JSON 数组白名单、鸣潮精确标题/来源合同、动效策略解析、曲线值/时长上界/非满档零位移零缩放零编排。静态合同检查约束适配器只赋显式 Section、BannerCatalog 不读 Period/标题；它们是源码/纯逻辑测试，不替代真机生命周期压测。
- `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal`：最终 1.0.18/code20 候选 **0 errors / 112 warnings**，已有平台/过时警告，无新增编译错误；签名核验、大小与哈希见 [1.0.18 发布说明](../../release-notes-1.0.18.md)。
- **视觉证据**：`docs/design/app-icon-v4/renders/render-board.png` 是实际 Edge 渲染的新图标成品审阅板；`preview.html` 可本地打开。新启动页/页面/卡片是 Android 自绘与原生控件，当前环境没有可运行模拟器或真机，**没有伪造应用运行截图、录屏或帧时间图**。动效参数、状态迁移与源码合同可离线核对，实际手感、字体渲染、硬件桌面 launcher 适配列为未实测，由主会话/后续真机检查。
- **范围提醒**：测试通过只证明所断言模型/合同；未真实登录游戏账号拉取最新星铁/鸣潮卡池，未验证游戏接口日后字段变更，未在低内存实体机、辅助功能 TalkBack、全品牌 ROM 上实测。图标为真实 PNG/SVG 渲染但未在手机桌面实拍。
