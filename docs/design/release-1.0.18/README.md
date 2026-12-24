# CheckinHub 1.0.18 · 审阅证据与复现

发布状态（2026-12-24 独立回读）：公开 Release id 496213032，tag v1.0.18，latest，非 draft、非 prerelease；资产 CheckinHub-1.0.18.apk size 18,016,244，API digest sha256:466952cd36b0eb1ec3a2eb0b9a1fcacc157a788b2621a5f46992b76b21f0a456；无认证回下载与本地归档逐字节一致。旧 v1.0.17（id 496152122）保留。详见 [1.0.18 发布说明](../../release-notes-1.0.18.md)。

本目录只收录**实际生成**的审阅图，不冒充 Android 运行时截图。执行环境没有可用真机/模拟器，因此未得到卡池面板或 Motion v3 的实机截图、录屏与帧率。Android 侧的验证范围是编译、离线逻辑/合同测试、APK 元数据/签名与静态生命周期检查。

| 证据 | 产物 | 生成方式（可复现） | 实测 |
| --- | --- | --- | --- |
| 下载页 1.0.18 真实浏览器截图 | 本目录 `download-page.png` | Edge headless 打开仓库根目录 `index.html`，1280×1800，设备比例 1，禁滚动条；命令参数：`--headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 --window-size=1280,1800 --screenshot=…` | PNG 1280×1800，211,223 bytes，SHA-256 `6dec2a5e1027e7f4c687788eef5eda7f09ffe3b70e4f6a01f8e37ddbfb46b23c`；已用图像读取目检。截图是页面顶部 1800px 视口，后面的更新说明需滚动页面，不表示页面被截断。 |
| 图标 v4 审阅板 | [app-icon-v4/renders/render-board.png](../app-icon-v4/renders/render-board.png) | [app-icon-v4/preview.html](../app-icon-v4/preview.html) 加载同目录真实原生 PNG：1024 master、旧式 144/96/72/48 原生回退、圆形 192、真实透明单色 432 层；Edge 1440×980 截图 | PNG 1440×980，87,724 bytes，SHA-256 `54900d695cb733e24892f4d27858eba3d95e13e76b6e771c23e8892c7d366931`；暖纸三叶轮廓、红叶和小尺寸识别已目检。 |
| 真彩色自绘启动标志的几何同源 | `tools/icon_v4.py`、[app-icon-v4/README.md](../app-icon-v4/README.md)、`src/CheckinHub.Android/Ui/AnimatorUtil.cs` 的 `DaymarkArt` | 生成 25 个 Android launcher PNG，矢量源/实际资源检查用 `python tools/icon_v4.py --check` | 退出 0，`PASS: 25 launcher PNGs (15 adaptive layers + 10 legacy), vector sources and design masters verified.` 属于离线资源验证，不等同真机桌面。 |

## 运行时未取证边界

- 未在手机桌面安装后实拍 launcher；对自适应圆形/异形遮罩、OEM 单色主题缩放与动画的实际系统表现未实测。审阅板展示的是真实资源分层合成预览（CSS 圆角底、主题底色为预览容器），不是系统截图。
- 未在设备上运行新启动页、页面转场、卡池卡片入场或 Motion 档位；没有实测 fps、jank 比例、首帧时间、功耗。未调高 Jank 阈值，未用放宽阈值替代实测；这些指标仍待真机验收。
- 未以真实账号向米游社或库街区线上请求验证当前活动返回。解析器测试用合成 JSON 覆盖字段和边界；来源与字段依据源码和既有只读研究记录。原神/绝区零现有日历未提供可区分卡池字段，因此不展示其卡池，不以标题猜测补齐。
- 动效规范、before→after、token、降级与生命周期细节见 [motion-v3](../motion-v3/README.md)。发布与签名见 [1.0.18 发布说明](../../release-notes-1.0.18.md)。
