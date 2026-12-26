# Android 图标系统 v2.0 · 圆角双相

> 适用范围：CheckinHub Android 的 **47 个自绘语义图标**（`res/drawable/ic_*.xml`）。
> 设计模式：**Operate 为主，Craft / Motion 为辅**——高频、短时、可能单手操作的原生工具界面，图标首先要在 14–24dp 一眼读懂，再提供愉悦但不喧宾夺主的性格。
> 状态：v2.0 全量替换旧自绘轮廓，随 v2.0（versionCode 32）发布。未做真机屏幕验收，见发布说明。

![圆角双相图标总览（实际 Android 矢量资源渲染）](design/android-icons-v2/preview-light.png)

## 1. 参考了什么、没有照搬什么

逐项阅读了 [Lucian UX/UI Prompt 中文版](https://uxui.skyagentai.xyz/) 的 480 条交互提示词（200 个界面组件、200 个动效、80 个网站必备组件），从中选了 5 条与「状态图标、图标导航、设置与凭据、功能入口、扫码/复制」最相关的思路。站点是交互提示词目录，不是可下载的整包图标库；因此只取设计原则，不复制演示代码、渐变光效或第三方标志。

| 参考条目 | 站点里的做法 | 在原生图标系统中的取舍 |
| --- | --- | --- |
| **008 复制转对勾按钮** | 叠放方块被重绘成勾，结果由同一个位置、同一种线条接住 | `ic_copy` 保留双层圆角纸片；`ic_check` / `ic_checkin` 共用厚实圆头折线。复制与完成是一对，不再一个极细、一个很粗。沿用 20% 强调底相作为「动作前」的安静底层，不引入网页端扫光或气泡。 |
| **040 展开式侧边栏 / 041 带凹槽的底部标签栏** | 只有图标时也要独立可读，选中时图标有明确焦点 | 导航组 `ic_overview`、`ic_history`、`ic_banner`、`ic_gacha`、`ic_settings` 统一成粗轮廓、大留白、圆角填充块的轮廓；14dp 时仍能靠外形辨认，不依赖旁边文字。凹槽/圆形升起留给现有导航指示条，避免同时改布局与图标导致定位风险。 |
| **350 锁梁抬起的挂锁开关** | 挂锁有实体感：圆角锁体、锁梁、锁孔各司其职 | `ic_lock` 换成圆角锁体 + 锁梁，锁孔处有清楚负形；`ic_key` 用大圆头与齿口配对。强调层让安全类图标看起来像一枚温润实体，而不是细线稿；不下发「开/关」动画语义，锁始终表示保护。 |
| **420 产品功能卡片** | 每张小图标可以有自己的一点性格，但共同服从卡片系统 | 保留可识别的独特轮廓：魔杖星屑代表动效、票券缺口代表星铁、电视天线代表绝区零、潮汐波纹代表鸣潮。性格来自外形，不靠每枚图标不同线宽或不同配色。 |
| **478 二维码分享卡片** | 小尺寸仍靠定位方块和紧凑留白识别；复制后的对勾是明确的完成反馈 | `ic_qr_code` 以圆角定位块替代硬方角，像素密度适配 tint；`ic_star_filled` 是唯一刻意实心的成员，保证五星/重点标记的实心分量，其余都保留双相底。 |

没有采用的：霓虹渐变、玻璃磨砂、悬浮抬升/长时循环等网页展示效果。它们在单色 `SrcIn` tint 的 Android `ImageView`、省电/低端机、减少动效模式和 14dp 尺寸下会失去一致性或增加负担。

## 2. 新的视觉语法：圆角双相 Rounded Duotone

- **24dp 基准、256 单位母网格**：轮廓端点与拐角自带圆度；图形本体落在约 16–20dp 安全范围，四周留呼吸。
- **两层、一个色源**：主轮廓 100% 着色；底相同色 20% alpha。应用继续用 `SetColorFilter(tint, SrcIn)`，所以同一枚图标在青绿重点、冷蓝信息、紫罗兰、琥珀金、危险红中都能成立，不新增硬编码装饰色。
- **较厚的「墨量」与更少的细枝末节**：相比旧版 1.7–1.8px 线稿和许多 10–14% 小面积底，这版主笔画更饱满，缩小后不消失；强调面从「淡淡铺一层」变为清楚可辨的同色机理。
- **实体感来自轮廓，而非阴影**：铃、锁、钥匙、胶片屏幕等都有完整外形；视觉重心居中，不依赖基线对齐的字体图标。
- **状态不变形过度**：`ic_star_filled` 实心表示评分；`ic_spinner` 保留缺口圆用于旋转；`ic_circle_dashed` 虚线表示等待/占位；`ic_checkin_all` 双勾区别于单次签到。图标变化都服务语义。

### 全量映射

| 分组 | 成员（资源名去掉 `ic_`） |
| --- | --- |
| 导航与身份 | overview、banner、gacha、gacha_genshin、gacha_hsr、gacha_zzz、gacha_wuwa、history、settings、moon、motion、gamepad、character、weapon、log_in、key、lock、phone、qr_code、copy、download |
| 签到与任务 | alarm、calendar_check、checkin、checkin_all、check_circle、check、stop、refresh、spinner、circle_dashed、bolt、eye、folder_open、trash、plus、close、x_circle、alert_triangle、info_circle |
| 系统设置 | vibrate、wifi、more、arrow_right、chevron_down、menu、star_filled |

完整上游名称与许可见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)。

## 3. 已确定、明确不改的资产

- **应用图标**：`mipmap-*`、`drawable-*/ic_launcher_*` 与历史应用图标设计稿。它们是品牌标识，不属于语义图标。
- **游戏与社区标识**：`g_*.jpg`、`c_*.jpg` 与 `GameIconView` / `CommunityIconView` 使用的官方图；不重画、不改色、不裁切。
- **官方立绘与活动图**：`drawable-nodpi/act_*.png`、下载缓存及 `ActivityIconView`。无图时的占位仍沿用现有逻辑。
- **控件几何与数据可视化**：自绘开关/复选框/加载环、进度条、二维码矩阵、启动动画、背景极光、四格空态插画是控件或插画，不是本轮语义图标；不改其行为。`ic_spinner` 和 `ic_qr_code` 是图标资源，已更新。

## 4. 兼容性与落地

- 47 个资源名、24dp 尺寸、白色填充及 alpha 层全部保持 `SrcIn` 可着色；调用点无需换 ID，也不引入图片加载器、字体或运行时依赖。
- 上游包仅作为生成期来源与许可记录；**没有把 npm 包、node_modules 或生成脚本加进运行时**。构建仍只使用仓库内的 VectorDrawable。
- 深色「极光墨」/浅色「晨光纸」预览均由实际 Android XML 路径渲染：[深色预览](design/android-icons-v2/preview-dark.png)。它们是资源审阅图，不是手机截图。
- 自动验证：47/47 资源存在且通过 aapt2；46 枚双相各两层（强调层 alpha=0.20），1 枚实心星；没有描边/彩色硬编码，原生 PNG brand assets 的 Git blob 未变化。详见 [v2.0 发布说明](release-notes-2.0.md)。
