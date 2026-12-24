# CheckinHub App Icon v4 · 三叶合签 / Three-leaf Daymark

本目录是 **1.0.18（versionCode 20）** 的 launcher 图标成品、矢量源和预览依据。它取代 [app-icon-v3](../app-icon-v3/README.md) 的极光墨底日印；v3 只保留为历史稿，不再进入构建。这里改的是手机桌面 / 应用抽屉上的 **CheckinHub 自身图标**，不是各游戏活动封面。

![实际 Edge 渲染的设计审阅板](renders/render-board.png)

## 1. 母题与视觉决定

**三叶合签**：多游戏的每日签到不是一堆互不相关的任务，而是从同一处展开的三张日签。图形由一条原创叶瓣轮廓复制定向三次构成：两片松墨 `#143D35`，一片朱砂 `#C84B31`，落在暖纸 `#F3E9D7` 上。朱砂只占三叶之一，是“今天已经落定”的印记，不是警告；纸色留白光孔 `r=2.9/108` 是三枚日签共用的枢纽，也是主题换底时的真透明负形。

- **不是通用日历 / 对勾 / 字母 / 齿轮 / 机器人**：没有日期格、勾形、字母 C/H、科技线框或渐变圆角底加字。轮廓是三个从同一点长出的叶瓣，中心有刻意的纸色孔。
- **扁平印刷而不是“未来感”**：只有三种平涂，无渐变、发光、玻璃、投影、纹理噪点、粒子或 3D 挤压。识别来自负形、三分构图与唯一朱砂重音，而不是滤镜。
- **小尺寸优先级**：先读三叶轮廓，再读三分之一的朱砂。没有细描边、细线或靠灰度差的层级；48 px 下 2.9 单位孔变成亚像素抗锯齿混色，但整体仍可辨。
- **非对称中的秩序**：两墨一朱打破三回旋的均匀感，让眼睛立即找到“今日”；三叶的曲率、角度、留白同源，不显得随手拼贴。

这是对 u-16 的具体落实：把前一版的深色极光渐变、光晕、线性日历符号全部撤掉，换成由签到凭证衍生的可描述图形；没有把“高级感”寄存在装饰标题或泛科技渐变上。

## 2. 几何、图层与文件

所有源均为本仓库代码原创生成，无外部图形、字体、游戏图标或第三方素材，随项目许可分发；不借用任何游戏商标。规范 viewBox 为 `0 0 108 108`，中心 `(54,54)`。

| 层级 / 变体 | 规则 | 生成文件 |
| --- | --- | --- |
| Adaptive background | 全幅纯暖纸 `#F3E9D7`，不透明 | `ic_launcher_background.svg` 与 5 档 PNG |
| Adaptive foreground | 透明底，三叶 150° / −90° 松墨、30° 朱砂；纸色枢纽透明；集中在中心安全区 | `ic_launcher_foreground.svg` 与 5 档 PNG |
| Adaptive monochrome | 同轮廓的纯白 alpha 遮罩，中心真透明镂空，由系统取主题色 | `ic_launcher_monochrome.svg` 与 5 档 PNG |
| Legacy square / round | 平涂暖纸圆角票根 / 圆片 + 三叶；外角 / 外圆之外透明 | `app-icon-legacy-square.svg`、`app-icon-legacy-round.svg` 与 mipmap 成品 |
| 1024 master | 审阅用大图，不是运行时放大素材 | `app-icon-master.svg`、`renders/icon-master-1024.png` |

- 叶瓣沿局部 +x 轴展开，以 `(0,0)` 为内尖，四段三次贝塞尔到外尖 `(46,0)` 再镜像返回；缩放 0.68，外尖距中心约 31.3，全部落在 66 直径安全圆内。相对 `(54,54)` 旋转 150° / −90° / 30°，分别填松墨 / 松墨 / 朱砂。中心最后以纸色画 `r=2.9` 共点孔；前景层与单色层的该孔为真 alpha=0。
- Adaptive PNG 在 `Resources/drawable-{mdpi,hdpi,xhdpi,xxhdpi,xxxhdpi}`，层边长 108/162/216/324/432 px；`mipmap-anydpi-v26/ic_launcher.xml` 与 `ic_launcher_round.xml` 引用以上三层。旧式方形与圆形分别在 `Resources/mipmap-{...}/ic_launcher.png`、`ic_launcher_round.png`，48/72/96/144/192 px；旧式票根 inset=2、圆角半径23，圆形 r=52（相对 108 坐标）。
- 源图案与 Android 运行时绘制共用同一几何：`tools/icon_v4.py` 生成 PNG/SVG，`src/CheckinHub.Android/Ui/AnimatorUtil.cs` 的 `DaymarkArt` 用相同三段叶瓣、色值与 `scale=.68` 自绘启动标志，避免安装包图标和启动页是两套形象。

### 重新生成、检查与实拍

```bash
python tools/icon_v4.py            # 重生成 25 个 Android PNG、矢量源与审核图
python tools/icon_v4.py --check    # 只检查，不写文件
```

> 准确的资产数：**25 个 Android PNG = 15 个 adaptive 层（3 层 × 5 档）+ 10 个 legacy 成品（2 形状 × 5 档）**。脚本另写本目录的 SVG、master 审阅图与各密度原生 PNG；成品栅格超采样后采样到目标尺寸，前景/单色小孔保留透明。

最终实跑 `python tools/icon_v4.py`：退出码 0，输出 `generated 25 Android PNG resources` 与  
`PASS: 25 launcher PNGs (15 adaptive layers + 10 legacy), vector sources and design masters verified.`

检查包含：尺寸、RGBA、背景纯平涂、前景与单色中心透明、单色仅白色像素、旧式外角透明；旧式 48 px mdpi 的中心孔小于一个像素，实测中心因抗锯齿为纸色混合（如 `(243,232,214)`），校验允许 RGB 各通道误差 ≤3/255 且 alpha 必须 255，不把这个物理采样现象冒称逐像素纯纸色。

**真实预览**：`preview.html` 是手写静态设计审阅板，直接加载上述实际成品 PNG；`renders/render-board.png` 是用本机 Microsoft Edge headless 实际渲染并写出的 1440×980 截图（SHA-256 `54900d695cb733e24892f4d27858eba3d95e13e76b6e771c23e8892c7d366931`，87,724 bytes）。回退尺寸区使用 144×144 / 96×96 / 72×72 / 48×48 **实际原生** PNG，不再由大图缩放。它验证了 SVG/PNG 图形与排版预览；**尚未在真实手机桌面、第三方 launcher 的圆形/水滴裁切或动态主题取色下截图实测**，安装与自适应层解析的最终证据见发布报告。

## 3. 颜色可读性与边界

- 松墨对暖纸明度对比高，承担主轮廓；朱砂只做 1/3 的落定重音，不单独承载必须读取的状态文字。图标没有需要读的小字，因此不靠低于 4.5:1 的装饰色传达含义。
- 单色层只留实心三叶，不靠朱砂/墨色差；系统着色改变的是整个前景。中心孔是真透明，若用主题纯色底会透出该底色，不假设是纸色。
- 不宣称属于任何已有商标的原创法律检索结论；图形由本项目用确定几何原创绘出，未嵌入第三方 SVG、位图或生成式图片水印。
