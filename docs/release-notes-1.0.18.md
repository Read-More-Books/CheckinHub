# CheckinHub Android 1.0.18（versionCode 20）Release 说明

> 卡池独立分区、Motion v3 动效体系、原创「三叶合签」应用图标。发布页：https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.18　·　下载资产：`CheckinHub-1.0.18.apk`

## 这一版是什么

承接同签名正式版 1.0.17（应用内更新证书修复），1.0.18 专注三件事：让各游戏的**限时卡池有自己明确的数据分类和可辨识的视觉区**；把“专业动效”落成**克制、统一、可降级的实际代码**；重设计 **CheckinHub launcher 图标**。不是堆特效或给标题换皮。

## 卡池单拎出来

- **分类是数据，不是字符串猜谜。** 为进度模型新增 `Section`（Activity / Banner）与 `BannerType`（Character / Weapon / LightCone / 未注明）；`Period` 只作展示。只有显式 Banner 才进入卡池。星铁只读米游社日历明确的 `avatar_card_pool_list`（角色）与 `equip_card_pool_list`（光锥）两个数组；普通活动/挑战数组保持普通活动/挑战。鸣潮改为认库街区 wiki 的 `events-side` 正式栏目并精确匹配“角色活动唤取”“武器活动唤取”，不再因标题含“角色/武器”就归卡池。原神与绝区零现有活动日历未提供可区分的卡池字段，本版不以“祈愿/调频”等名称推断；没有卡池来源的适配器不造卡池。光锥是《星穹铁道》的游戏内类型，不误标为武器。
- **概览与社区各有独立「卡池」面板。** 不再混在“活动与卡池”里：面板有专属票根图标、按游戏分组、真实官方图标有则显示、无则不留空位。每张卡先给类型与阶段（开放中 / 即将开始 / 已结束 / 时间待确认），再给名称和本机时区起止时间；开放中也显示结束倒计时。左侧状态色脊与文字双重编码，不提供概率、抽卡建议、虚构奖励或缺失字段。
- **不重复、乱序少、空状态诚实。** 以游戏+名称+类型+起止精确身份去重；排序为开放中（先结束的靠前）→ 即将开始（先开始的靠前）→ 时间待确认 → 已结束（最近结束的靠前）。时间未注明时保持“时间待确认”，已结束不伪装开放；源接口中已过期的卡池仍不抓取。
- **“显示未开放活动”语义保留。** 关闭后卡池同样隐藏即将开始项，但保留开放/已结束/未知；如果所有候选都被开关隐藏，空态明确写“已隐藏尚未开放的卡池，可在设置→显示未开放活动重新开启”，不谎称数据不存在；未选游戏/正在读取/游戏无来源各有单独文案。卡池分区不误用普通活动区的“即将结束/游戏”局部过滤，自己的刷新按钮会强制更新。

## Motion v3：少而准的节奏，而不是更多特效

完整设计依据、before→after、token、编排、安全边界和未实测项见 [docs/design/motion-v3/README.md](https://github.com/Read-More-Books/CheckinHub/blob/main/docs/design/motion-v3/README.md)。

- **启动品牌重做**：撤掉极光氛围底、模糊、渐变及每帧新绘制对象的旧启动场景。新启动页用暖纸票根与三叶合签的扁平品牌，全档（540ms）内三片墨叶依次揭示、字标轻抬、七格日签错落入位；结束即停、不循环。品牌退出 140ms 用 Exit 曲线轻抬淡出，同时内容以 240ms Enter 曲线从 6dp 下方接棒，非对称且不断成黑屏。Reduced 只留字标 100ms alpha；LowEnd 静态驻留 160ms；Off 立即。
- **页面转场**：正常进入沿一致的纵轴，220ms 从 +6dp 落位；减少动态/低端档 ≤100ms 纯淡入，无位移缩放，Off 即时。每次入场先取消旧动画，新 epoch 防重入与陈旧延迟。
- **卡池卡片**：首次进入时每卡 220ms 从 +10dp、0.985→1 柔和落位，按可见顺序最多四拍、每拍 36ms；其余同批到达，不拖到用户等。只有在建面板首次进入才播放，原地刷新不重复逐张表演。减少动态/低端为 100ms 纯透明度、零延迟位移缩放；无廉价弹跳或过冲。
- **交互反馈与降级**：按压 90ms 缩至 0.975、松开 170ms 回位仅 Full；勾选/开关在 Reduced/LowEnd 仍有约 100ms 轻状态过渡，不再被错误地永久关掉；加载旋转只 Full，其他档静止真实指示。继续用 owner/generation、强引用租约登记、detach/Invalidate/CancelAndDispose 与有界动画集合保护生命周期；未调高任何 Jank 阈值，未删除低端门控。旧的装饰极光底层已换成静止暖纸/深墨色，不再持续重绘。
- 规范 token（毫秒）：按压 90/170、状态 180、普通进入 200、页面 220、卡池 220、退出 140、刷新收束规范 180、减少动态/低端 100、启动 540；曲线为 Standard (.20,0,0,1)、Enter (.05,.70,.10,1)、Exit (.30,0,.80,.15)，均无过冲。未把所有历史控件重新配速，实际覆盖/未迁移范围在规范中逐项列明。

## 全新 launcher 图标「三叶合签」

- 原创母题：三张从共同枢纽展开的日签叶瓣，两片松墨（#143D35）代表日常，一片朱砂（#C84B31）标记今天已落定，暖纸 #F3E9D7 上的纸色镂空孔是真透明。三种平涂，无渐变、光晕、投影、玻璃、粒子、字母或通用日历/勾形状；48px 回退仍可辨轮廓和一抹朱砂。
- 真正重做全部运行时资源：adaptive 的 background / foreground / monochrome 五档，旧式方形与圆形 mipmap 五档，共 **25 个 Android PNG** 由 `tools/icon_v4.py` 同源生成并验证；矢量源、1024 审阅图和实际 Edge 截取的审核板在 [docs/design/app-icon-v4](https://github.com/Read-More-Books/CheckinHub/blob/main/docs/design/app-icon-v4/README.md)。v3 只留作历史稿。

## 验证与产物

- **全量离线回归**：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release` → 退出码 0，`RESULT passed=47 failed=0`（原 35 + 新增 12）。新增覆盖显式卡池分类/时间阶段/开关空态前提/稳定去重排序/签名/真实解析器合同，以及动效档位、非对称曲线、非满档零位移零缩放、预算上界；原全量保留。测试是模型/源码合同，不等同真机运行。
- **图标资产检查**: `python tools/icon_v4.py` 退出 0：`PASS: 25 launcher PNGs (15 adaptive layers + 10 legacy), vector sources and design masters verified.` 实际 Edge headless 渲染审核板：1440×980、87,724 bytes、SHA-256 `54900d695cb733e24892f4d27858eba3d95e13e76b6e771c23e8892c7d366931`。
- **正式 Release 构建**：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal` → 退出码 0，**0 errors / 112 warnings**（既有 API/可空性类警告），沿用工程 Release 的 `build/keystore/release.keystore`、AOT 与裁剪。
- **归档 APK**：`dist/android/CheckinHub-1.0.18.apk`，与 Signed 构建输出逐字节一致（`cmp` 退出 0），**18,016,244 bytes（约 17.18 MiB）**，SHA-256 `466952cd36b0eb1ec3a2eb0b9a1fcacc157a788b2621a5f46992b76b21f0a456`。
- **包元数据**（`aapt2 dump badging`）：`com.checkinhub.app`，versionCode `20`，versionName `1.0.18`，minSdk `24`，targetSdk/compileSdk `36`，`arm64-v8a` 与 `x86_64`。
- **签名**（`apksigner verify --verbose --print-certs` 退出 0）：`Verifies`；APK Signature Scheme v2 true、v3 true（v1/v3.1/v4 false），单一签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`，与线上 1.0.17 正式包的证书逐项相同。

## 升级、保留与未实测项

- **1.0.15 / 1.0.16 / 1.0.17 → 1.0.18**：同包名、同证书，可正常覆盖安装；应用内更新仍按现有签名/包名/版本校验，不放宽。1.0.14 及更早调试签名仍需卸载后安装，卸载清本地账号与历史。
- v1.0.15、v1.0.16、v1.0.17 的 Release、tag、归档与各自说明保留；不强制推送、不替换旧资产。
- **未实测**：当前执行环境无可用真机或可运行模拟器，未做手机桌面实拍、实机启动帧时间/掉帧/内存耗电测量、录屏/GIF 动态验收、TalkBack 或全厂商 ROM 检查；动效为编译与静态/纯逻辑证据，图标为实际 SVG/PNG 与 Edge 渲染证据。未用真实账号实测星铁/鸣潮线上最新卡池返回，原神/绝区零的卡池来源缺口按数据事实保留，未造数据补齐。实际发布核验见下。

## 发布后独立核验（2026-12-24）

- 发布主提交 `f69511d6bac70979e96566feccdfef38c635f394` 已推送 `main`；annotated tag `v1.0.18` 对象 `9749c2131be016255813a7d1cd8156af1d202f6a` 指向该提交，远端 `refs/tags/v1.0.18^{}` 与 `refs/heads/main` 均已回读一致；未强制推送。
- GitHub Release：[v1.0.18](https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.18)（id `496213032`），`draft=false`、`prerelease=false`，`published_at=2026-12-24T14:23:01Z`；`/releases/latest` 返回该 id 与 tag。
- 公开资产 `CheckinHub-1.0.18.apk`（GitHub asset id `934940421`）：`state=uploaded`，size `18,016,244`，API `digest=sha256:466952cd36b0eb1ec3a2eb0b9a1fcacc157a788b2621a5f46992b76b21f0a456`。另通过公开 `releases/download/v1.0.18/…apk` URL 无认证回下载，SHA-256 相同、`cmp` 与本地归档逐字节一致（退出 0）。
- 旧版保留：v1.0.17 Release 仍为 id `496152122`，tag `v1.0.17`，非 draft/非 prerelease，资产 `CheckinHub-1.0.17.apk` `uploaded` 18,519,980 bytes；本地旧归档 SHA-256 仍为 `b17a6019a50e7150c2cdce4f953fc28ece5a3faa1f7723eb1e9f2d39b4d2c0ac`，未替换或删除旧资产。
