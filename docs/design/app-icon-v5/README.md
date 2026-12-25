# CheckinHub 图标 v5 · 双签落印

> Two slips, one settled day. 这枚图形不是装饰：它把 CheckinHub 每天做的事画成一次具体的「叠签、落定」。

![原创图标母版](renders/icon-master-1024.png)

## 设计依据

CheckinHub 是跨原神、星穹铁道、绝区零、鸣潮、明日方舟等多个游戏的签到与日常信息中枢。旧版 v4「三叶合签」主要表达三片日签汇到一个枢纽，但整体更接近通用叶片/风车符号，不能一眼读出「签到落定」。v5 从应用自己的物件取材：每天翻过的日历签、叠起来的多个游戏与账号，以及签完后的那一个勾。

- **朱砂后签**：叠在后面的那张日签，代表其他游戏、其他账号与还未翻开的今天；从后向前探出，意味着同一套习惯把多份日常一起整理。
- **松墨前签**：压在最上面的一张日签，代表此刻正在 CheckinHub 完成的这一笔。两签同为圆角方签，错开叠放，重心自然落在暖纸底纸中心。
- **暖纸落勾**：一枚粗圆头对勾不是另贴的徽章，而是盖在前签上的印；它只占前景的可读焦点，说明「今天落定」。
- **三种平涂**：暖纸 `#F3E9D7`、松墨 `#143D35`、朱砂 `#C84B31`。不用渐变、玻璃、体积光、阴影、发光或杂乱粒子。图形缩小到 48 px 仍由两片重叠的菱形轮廓与一条粗勾组成，轮廓优先于微小装饰。

这是 CheckinHub 的原创程序矢量构图；没有借用任何游戏商标、角色立绘或第三方图标。未调用本地 ComfyUI：本图标需要与启动页共享精确坐标、在 48 px 到 1024 px 的多档尺寸保持一致，原生矢量比生成式位图更适合这一枚图形标记。

## 交付形状

| 用途 | 文件 | 处理 |
| --- | --- | --- |
| Android 自适应前景/单色 | [foreground](renders/layer-foreground-432.png) · [monochrome](renders/layer-monochrome-432.png) | 两签与对勾作为一个整体绕中心缩到 `0.74`；单色层只保留纯白不透明蒙版，对勾是真正镂空，不是另一块灰色。 |
| Android 自适应背景 | [background](renders/layer-background-432.png) | 纯暖纸实色，供圆形、圆角方形、水滴等厂商蒙版裁切。 |
| 圆形启动器合成 | [adaptive-circle-432.png](renders/adaptive-circle-432.png) | 背景 + 前景按 Android 72/108 dp 视口圆形蒙版真实合成，检查无裁边。 |
| 传统方形、圆形回退图标 | `renders/legacy-square-*.png`、`renders/legacy-round-192.png` | 保留较满的视觉大小；48/72/96/144/192 px 全部由同一母版生成。 |
| 矢量母版与各层 | [app-icon-master.svg](app-icon-master.svg) 等六份 SVG | 与 Pillow 生成器同一坐标，颜色和圆角可直接编辑。 |

资源接入全部五种密度：`drawable-{mdpi,hdpi,xhdpi,xxhdpi,xxxhdpi}/ic_launcher_{background,foreground,monochrome}.png` 共 15 张自适应层，`mipmap-*/ic_launcher{,_round}.png` 共 10 张传统回退。`python tools/icon_v5.py` 可重建并校验；`python tools/icon_v5.py --check` 只读核对。旧 `docs/design/app-icon-v4/` 保留为历史，不参与当前资源生成。

## 启动页：中心、动效与信息层级

加载页由 `Ui/LaunchView.cs` 绘制，与 launcher 使用同一 `DaymarkArt` 几何。暖纸底纸的几何中心严格取屏幕 `(Width / 2, Height / 2)`，主图可见边长 `116 dp`；旧版把图标放在高度 39% 处、下方再塞日期/七格/口号的做法已经移除。品牌字标与一行加载说明只作为图标下方独立层次，不挤占或偏移底纸。

1. **完整的 540 ms 品牌合成**：暖纸底纸先显形并轻微收束到终态；朱砂后签先滑入，松墨前签随后压上，最后暖纸对勾分两段落笔。只有渐显和一次性收束，无弹跳、过冲、旋转或连续闪烁。
2. **等待本地数据**：若品牌帧已结束而本地读取仍在进行，图标留在中心不消失；朱砂后签在松墨前签背后缓慢探出再收回（周期 2200 ms，连续起止），下方七条短日签做柔和的行波，只表示仍在载入，不伪装真实进度百分比。前签与对勾不再重复入场。
3. **动效可关闭**：完整动效走既有 `MotionSpec`/`MotionOwner`/`AnimatorUtil` 票据生命周期，离屏、进入后台、新一帧或重建都会取消旧代次；减少动态模式仅渐显字标，低端/关闭动效保持确定的静态构图，不启动循环动画。
4. **字标**：`Checkin` 用正文墨色、`Hub` 用应用强调色，基线在图标下方；加载字幕更轻，颜色层级由版面建立而不是投影。

![圆形自适应实际合成预览](renders/adaptive-circle-432.png)

上图为程序生成的真实合成预览。应用内加载页的 Motion 由 Android `Canvas` 绘制，本目录的静态图不冒充真机截屏。

## 自动校验与诚实边界

`tools/icon_v5.py` 的输出：`PASS: 25 launcher PNGs (15 adaptive layers + 10 legacy), 6 vector sources and master render verified.` 校验覆盖：RGBA/尺寸、暖纸背景纯色、前景两签与对勾取样、单色仅纯白且对勾透明、传统图标透明角与中心、自适应前景所有非透明像素距中心不超过 33/108 dp。各密度实测最大半径：mdpi 32.50、hdpi 31.67、xhdpi 31.25、xxhdpi 30.58、xxxhdpi 30.43 dp。

当前环境没有 Android 模拟器或连接真机，因此未做真机桌面各厂商蒙版截图、启动耗时、帧率或功耗测量。`aapt2` 打包时会对部分密度的单色索引 PNG 重压缩，逐像素解码核对相同；详见 [1.0.22 发布说明](../../release-notes-1.0.22.md)。
