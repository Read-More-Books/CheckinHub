# 青笺苔墨 / Mossletter · CheckinHub Android v3.0 视觉规范

参考：用户提供的三张方向图（签到总览、抽卡记录、设置）。只参考信息结构、阅读顺序、纸面与水彩气质；没有复制其中的 logo、角色画、文字或位图。实现完全由 Compose 之外的现有原生 Android Views、Canvas、GradientDrawable 与 Font 构成，无新增依赖。合成预览见 [总览](design/mossletter-v3.0/preview-overview.png)（示例数据，不是设备截图）。

## 1. 原则

1. **纸是底，内容是印。** 暖米纸和低饱和晕染退到后面，深绿墨字是主体；不再用炫亮青渐变、星屑、发光焦点吸引注意。
2. **先给答案，再给明细。** 总览先回答「今日签到落定多少、本周走到哪」，再列账号。抽卡先选游戏，再读官方出金图与统计；设置先选分类再进组。
3. **颜色从不独自担责。** 选中同时有图标底、字重/文字、短横；七日节奏同时有日期、周几和状态文案；图加载失败不充当官方美术。
4. **官方图仍讲自己的语言。** 游戏图标、角色和武器卡面保持官方原色原图，不被统一染成单色。皮肤给的 pastel 只是图标背后的纸色。

## 2. 语义 token（浅色 / 深色）

| 角色 | Light | Dark | 用途 |
| --- | --- | --- | --- |
| Bg | `#F4EFE4` | `#0B1715` | 暖米纸 / 夜松林 |
| Bg2 / Bg3 | `#EDE7D8` / `#E4EBDD` | `#0F211D` / `#142C26` | 抽屉、次级底 |
| Surface | `#FFFDF8` | `#12241F` | 象牙纸卡 |
| Surface2 | `#F5F0E3` | `#193029` | 行内小纸签、日期药丸 |
| Text / Text2 | `#1E302B` / `#405C54` | `#F1F5ED` / `#B8C9BE` | 主字、正文 |
| Text3 / Text4 | `#4F6A61` / `#586F67` | `#9AAFA7` / `#859E95` | 元信息、脚注 |
| Accent | `#0E6F65` | `#82DCC8` | 深青墨主状态、主文字强调 |
| Info / Violet / Amber | `#2A6D86` / `#665894` / `#8C5E1A` | `#8DCBDD` / `#B9B0E6` / `#E7C783` | 分类、四星、出金与暖金提示 |
| Coral / Success / Warning / Danger | `#A25258` / `#176D50` / `#94621C` / `#A3453F` | `#F0A69D` / `#83DAB7` / `#EFD08D` / `#F39F99` | 胭脂、成功、提醒、错误 |
| WarmLeaf | `#C6A35D`（深色）/ `#D9B76D`（浅色） | — | 仅植物水印，不表示警告 |

主按钮渐变浅色 `#1B7D71 → #0A5C54` 配白字；深色 `#56D5BE → #2BB09D` 配深墨字。原生 `colors.xml` 的 bg_light/accent_light/bg_dark/accent_dark 与 token 同步，冷启动和窗口底层不闪旧色。

### 对比度实测（WCAG 2.x 相对亮度）

- 浅色 on Surface `#FFFDF8`：Text 13.65、Text2 7.18、Text3 5.79、Text4 5.32、Accent 5.94、Violet 6.10、Amber 5.54、Danger 5.94；在纸面 `#F4EFE4` 上 Text4 4.71、Amber 4.91、Warning 4.55，全部小字达到 4.5:1。
- 深色 on Surface `#12241F`：Text 14.66、Text2 9.35、Text3 6.98、Text4 5.64、Accent 10.03、Danger 7.88；全部通过。
- 浅色主按钮白字 4.98（起点）至 7.86（终点）；深色主按钮深墨字 9.35 至 6.25。Accent2 只用于图标/渐变端点，不单独承担小字。

## 3. 版式与组件

- **字体**：页面标题 23sp 手机 / 24sp 平板，系统 `serif` Bold；正文 `sans-serif`。数字大号用系统衬线（随平台可用字形回退）；元信息继续等宽。不要通过把说明压到 8sp 以下来塞信息。
- **背景**：`BotanicalArt.DrawPaper` 的径向淡洗染、78 条以内短纸纤维、右缘及左上叶枝；浅色强调透明，深色降低 alpha。全部静态、确定性种子，不分配每帧对象，不启动 ValueAnimator。
- **卡片**：GlassPanel/CardBackground 圆角 18/16dp、Surface 象牙底、1.1dp 低透明青灰线；只有浅色加 1.2dp elevation。危险/成功语义仍由原色前景表达，不靠改变整卡底色。
- **按钮**：AuroraButton 主操作圆角 14dp、实心深青渐变；次操作暖纸底；图标旁文字粗体；小按钮 12dp。头部的辅助刷新/停止用 `SetIconOnly` 的 44dp 圆钮，保留完整 ContentDescription；签到进行中刷新圆钮隐藏避免挤压。
- **页头**：手机不再绘制旧 56dp 通栏 appbar。页内标题行 = 44dp 圆菜单（打开抽屉）/ 衬线标题 / 可选嫩叶；下面是状态圆点＋短说明。总览的特殊动作同一行：44dp 刷新圆钮＋主按钮；其他有多动作的页面，动作放下一行并可横向滚动。平板保留原有侧栏/轨道及页头。

## 4. 手机底部导航

宽 < 600dp 的 compact shell 显示，固定在页面内容之下、系统栏 inset 之内，不覆盖最后一行。外部透明，内部一张 30dp 圆角的 Surface 托盘、1dp 青灰描边，浅色 6dp elevation。五个目标与既有 AppPage 一一对应，非新路由：

| 顺序 | 标签 | 图标 | AppPage |
| --- | --- | --- | --- |
| 1 | 总览 | ic_overview | Overview（以及四个社区子页的归属高亮） |
| 2 | 卡池 | ic_banner | Banners |
| 3 | 抽卡记录 | ic_gacha | Gacha |
| 4 | 签到记录 | ic_history | Records |
| 5 | 设置 | ic_settings | Settings |

每项宽等分、至少 54dp 高；默认图标/文字 Text3，选中淡青洗染圆角图标底（48×28dp）＋Accent 图标与粗体文字＋18×3dp 实心 Accent 短横。整项 Ripple 18dp；ContentDescription 写「xxx，当前页面」或「xxx」。模态打开时托盘隐藏/被遮罩覆盖，不触发底层点击。再点当前总览（抽屉原本关闭）打开全部功能抽屉；菜单圆钮在各页都能打开抽屉，次级社区页仍可到达，返回手势/返回键沿用原行为。平板（Expanded/Rail）不渲染托盘，避免双导航。

## 5. 今日日签 hero（PulseDeckView）

高度 280dp，圆角 24dp，Canvas 内布局（相对 canvas 顶）：水平 pad 18dp；右环圆心 `cx = width - pad - stroke/2 - radius`、`cy=112dp`，半径47dp、环宽8dp；环外 1.05dp 虚线纹和淡 AccentSoft 光晕只表示聚焦，不编码数据。底部一周中心 `height-82dp`，七列等分。200% 字体下画布不自动放大：所有关键数据有 ContentDescription 文本替代；普通页面说明/账号/抽卡数值均为可缩放的原生 TextView。

状态表：

| 日状态 | 圆内 | 底下文案 | 颜色（同时有文字/形态） |
| --- | --- | --- | --- |
| 过去完成 | 日期数字 | 已完成 | Accent 实心，白/深墨字 |
| 今天正在签到 | 日期数字 | 签到中 | 浅纸底 Accent 环 |
| 今天待办（有记录但未签到完也非失败？保留真实 Empty） | 日期数字 | 待签到 | 浅纸底 Accent 环＋外圈 |
| 过去/今天未完成 | 日期数字 | 未完成 | WarningSoft 底、Warning 描边/字 |
| 过去无记录 | 日期数字 | 无记录 | Surface2 底、Text4 |
| 未来 | 日期数字 | 未到 | Surface2 底、Text4，不凭旧状态填完成 |

完成日之间连线描深青；其余走低透明基线。环形进度 fill：SweepGradient Accent2→Accent3→PrimaryStart→PrimaryEnd；轨道 AccentTint；未开始不画弧。环内大数字是已落定数，旁边是 /目标；下方同一 ratio 四舍五入百分比；外左侧同样的大号已落定数，日期用 `yyyy.MM.dd 周X` 纸签。动画 360ms 同步更新弧、环心/左侧数字和百分比；关闭动效/低端直接终态。中心落定日印动画时暂让位，结束后恢复。外层区块标题已写「今日日签」时画布不再重复标题，只保留嫩叶；进行中/等待首签/详情等不同状态才画短状态句。

**诚实范围**：只展示真实汇总/七日签到，不假造每项委托或中间奖励；原神每日委托等原子任务进度条未在这次实现中改动。七日空记录是“未完成/待办/无记录”的实际含义，不写成“已签 0 次”之类误导。

## 6. 抽卡页

1. **书签**：四枚等宽、间隔6dp、至少112dp高的圆角20dp浅染纸签。tone 顺序 Genshin→Accent 苔绿、HSR→Info 烟蓝、ZZZ→Violet 藕紫、Wuwa→Coral 胭脂。默认 wash alpha .075/outline .23；选中 .17/.64、1.6dp 边框＋底部20×3dp同色短横；获取中非活动项 alpha .46。内部官方 GameIconView 46dp 是最大对象，短名13.5sp，抽数预览9.5sp；完整描述含游戏、记录数与是否当前。导入标题图标44dp、概览62dp 不变。
2. **指标**：每格圆角16dp、同 tint 8.5%底/20%细线；38dp 圆角12 tint 底图标；数值19sp mono bold、标签9.7sp Text2、单行省略。沿用现有指标与不歪率 GachaMeter。
3. **最近出金**：GlassPanel 内标题不变；每条为 Surface2、圆角16、1dp 淡边的独立小卡，行距8dp；官方原图44dp优先，无图才通用类别徽章42dp；名称语义冷蓝/暖金、右列垫抽与UP/歪不改变。
4. **月度竖柱 GachaMonthChartView**：高182dp，绘图区 left29dp/right4dp/top19dp/bottom45dp；三条刻度（max、中点、0），虚线网格。柱宽 min(22dp, slot×.55) 最小3dp，柱高=plotH×Total/Max，max至少1；Total=0只画基线上的小短横不画假柱。柱顶渐变为Accent→Info(浅62%/深72%)，顶部2dp内缩柔光。柱顶数字、底部 `yyyy.MM`、有出金才显示 ★n。所有来源 MonthStat.Total / TopCount，不改 Core 计算。展开超过6个月时回退原横向 GachaMeter 明细。

## 7. 设置与其他页面

设分类锚点仍是 HorizontalScrollView 中的圆角胶囊：未选 InputBg暖纸＋细青线、Accent2图标和Text2字；选中 PrimaryStart→PrimaryEnd深青渐变、AccentInk字/图标、FakeBold 状态、ContentDescription 当前分类。点击先 Select(targetIndex) 再 Jump，首项初始化选中；不代替真实滚动监听，所以它是“最近点击的锚点”而不是跟踪滚动位置。其余表单/开关/日志/卡池/社区页面共用全局 token与页头/卡片/按钮更新，业务状态与数据逻辑未改。

## 8. 不做什么

- 不用网络热链做主题装饰；不新增字体/水彩纹理位图、第三方图标库、传感器或遥测。
- 不把官方游戏或角色/武器图标替换成参考图中的非官方风格徽记；不把 UI 配色当作用户数据状态。
- 不把合成预览说成真机截图；未在真机检查过的渲染、字体回退和升级路径都在发布说明列为待确认。
