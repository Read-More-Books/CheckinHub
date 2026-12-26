# CheckinHub v1.5（versionCode 31）修复说明

**v1.5 是 v1.4 的替代安装包：撤回 v1.4，修复系统提示安装包损坏的可定位打包回归、启动品牌偏离整屏中心，以及更新可能沿用旧缓存/重复安装同版本的问题。** 请直接从 [Gitee 主源](https://gitee.com/whyatt/checkin-hub/releases/download/v1.5/CheckinHub-1.5.apk) 或 GitHub 备用 Release 下载 v1.5，手动覆盖安装；原神登录直读、真实账号与上版新 UI 的真机边界仍见 [v1.4 发布说明](release-notes-1.4.md) 第 7 节。

## 1. 用户实测暴露的问题

- 安装 v1.4 时，手机系统安装器提示「安装包已损坏」（不是本应用自行报错，应用内没有这句提示）。
- v1.3 的启动加载页，品牌图标、动画不是整屏正中心；该布局问题在 v1.4 仍在。
- 按旧步骤下载更新，最终下载/安装的仍是当前同版本。桌面端回读只能证明官方链接的字节正确，不能替代手机安装器、下载链路和真实升级验证。

## 2. v1.4 为什么会被拒：已定位并清除的打包回归

- v1.4 已发布 APK 的 **包名、versionCode 30、正式证书、v2/v3 签名、zipalign、aapt2/apksigner/apkanalyzer、DEX 解析在桌面端全部通过**；但「桌面工具可解析」不等于手机 OEM 安装器接受。
- 与手机实际能运行的同签名 v1.3 做全量 ZIP 对照：v1.3 有 **277** 个条目；v1.4 有 **606** 个条目，新增 **329** 个全部是依赖 JAR 在打包时带入的 **非运行元数据/许可文本**：`commonMain/**`、`nativeMain/**`、`unixMain/**` 等 Kotlin Multiplatform `*.knm` 链接数据，`kotlin/*.kotlin_builtins`，`META-INF/androidx*.version`、`META-INF/services/kotlinx.coroutines*`、`META-INF/proguard*`、`META-INF/maven*`、`META-INF/kotlin*` 与多份 LICENSE/NOTICE。它们把 `META-INF/MANIFEST.MF` 从 31 KB 撑到 76 KB、APK 的 ZIP 标志/压缩分布也随之改变；这是两版除版本号、新代码与新 drawable 之外最主要的包结构差异。
- v1.5 在 [Android 项目](../src/CheckinHub.Android/CheckinHub.Android.csproj) 用 SDK 的 `AndroidPackagingOptionsExclude` 精确排除这些已知非运行元数据（通配符必须用 MSBuild Escape 原样传给打包任务），并移除 SDK 默认对 `*.kotlin_builtins` 的重新 Include。**没有排除任何 JNI `.so`、DEX、Android 资源、AndroidX 运行代码或最终 APK 签名。**
- 清理后新 APK **284 个条目 = 可用 v1.3 的 277 项 + 本轮有意新增的 7 个自绘 drawable**；对 v1.3 没有任何条目丢失（`old-new = []`），总压缩体积比 v1.4 减少约 261 KB。`aapt2 dump badging` 可正常读取应用标签、launcher icon、versionCode 31/versionName1.5、minSdk24/target36、arm64-v8a+x86_64。
- **证据边界**：本环境没有真机和可用模拟器，未取得手机安装器的底层错误码；因此「多带的 Kotlin/AndroidX 元数据是唯一拒装原因」尚不能写成已证实。可以说的是：这是相对可运行 v1.3 的明确、可复现的打包回归，现已在 v1.5 清除到只剩有意差异；v1.5 仍须用你的手机完成最终安装确认。若系统仍报错，请记录机型/系统版本与完整提示、关闭 VPN 后重新从官方链接下载并核对第 7 节哈希。

## 3. 启动图标与动画：从「局部视图中心」改为「整窗中心」

- 根因在源码中确定：`_root` 的 `InsetsListener` 会执行 `v.SetPadding(0, top, 0, bottom)`，底部还取系统栏与输入法的较大值。原 `LaunchView` 是 `_root` 的 MatchParent 子视图，却用自身 `Width/2、Height/2` 绘制。顶部状态栏和底部导航栏高度通常不对称，padding 把视图中心整体推离屏幕中心（例如上下差 128 px 时，局部中心会偏 64 px），不是图标素材本身偏心。
- v1.5 在业务根外新增不接收内容 inset 的 `_windowRoot`；业务页仍只挂在带安全区 padding 的 `_root`，所以其他页面布局不变。启动层直接挂到 `_windowRoot`，在所有重建、退场、移除路径都不再进入 `_root`。
- `LaunchView.ResolveWindowCenter` 以 **DecorView 整窗宽高 / 2 减去 `GetLocationInWindow` 偏移**，换算到当前局部坐标；图标的暖纸底纸、朱砂后签/松墨前签、对勾、字标与下方七格波纹全部共用这条真实中轴。`_windowLocation` 复用数组，不在每帧分配。
- 修复也覆盖 v1.3 的同一缺陷；它是几何/布局修复，未做真机截图美学验收，不声称所有 ROM 的手势栏/挖孔/分屏形态均完全一致。

## 4. 下载与安装同版本：旧流程的两个实质缺口

- **固定缓存名/URI 复用**：旧流程每次都写入 `CacheDir/updates/checkinhub-update.apk`，交给系统的 content URI 也永远相同。若系统安装器/ROM 按 URI 缓存之前复制过的更新包，或旧文件未清干净，就可能再次装上旧内容；仅核对界面显示的「新版本号」不能发现。并且此前只检查 APK 的版本名，不检查其 SHA-256、versionCode 或是否真的高于已安装版本。
- **v1.5 改为版本专属文件**：例如 `updates/CheckinHub-1.5.apk`，传给系统的 ClipData 标签也用实际文件名；开始下载前清理其他旧 APK/部分文件。下载仍写入独立 `.part`，只有全部校验通过才原子改名。
- **新增官方完整性清单附件 `CheckinHub-update.json`**（Gitee、GitHub 每个正式 Release 同时上传）：`schema=1、version、tag、versionCode、apk、size、sha256`。字段逐个绑定到本次 Release 标签、选中的 APK 名称和版本；未知 schema、版本/文件名不符、size≤0、versionCode≤0、非64位十六进制哈希全部拒绝。v1.5 更新流程要求每个新版本都带该附件，未上传完整则明确提示而不降级为「只验签名就装」。
- **下载前**先读取官方 HTTPS 清单，限定 Gitee/GitHub 官方域，限制清单大小≤64 KiB；若发布接口还带 size/digest（GitHub），必须与清单一致，否则拒绝。**下载时**将 HTTP Content-Length 与清单大小比对，流式读取时立即拒绝超出，结束后要求落盘字节精确等于清单 size；关闭文件后计算 SHA-256，以固定时间比较与清单哈希一致。任何不符都会删除临时文件并报明原因，**不会生成可安装 APK，也不会打开系统安装器**。Gitee 匿名接口不提供 size 的问题由清单补足。
- **签名关再查版本代码**：`VerifyApkSignature` 继续要求包名与当前正式签名证书一致、版本名等于发布版本，并新增：归档 versionCode 必须等于清单（31），且必须 **严格大于** 当前已安装 versionCode；等于或更小直接标注不会重复安装/不降级。GitHub 备用源数据此前还被标成 Gitee，现明确标记 GitHub。
- **为什么这次仍要你手动装 v1.5**：这些新代码只存在于 v1.5 安装包中。v1.3/v1.4 的旧应用无法被远端热修；而且 v1.4 正被你的手机拒绝，不能靠「旧版自动更新到 v1.4 再升1.5」。请用手机浏览器打开官方入口手动下载 v1.5 覆盖。安装 v1.5 后，后续更新才进入新的清单+SHA-256+版本代码门禁。
- 发布端也做了回查：事故时 GitHub Pages 实测返回的 index 与仓库文件 SHA-256 相同且指向 v1.5 前的唯一1.4直链；两端1.4匿名下载哈希均正确。故服务器资产不是旧1.3，未发现页面下载链接误指旧版本；已确认的缺陷是客户端固定缓存 URI/缺少内容身份检查，具体到某台手机是否命中系统缓存仍需 logcat，不编造实测日志。

## 5. 版本与兼容

- v1.5：`ApplicationVersion=31`，`ApplicationDisplayVersion=1.5`；包名 `com.checkinhub.app` 不变，与 v1.0.15–1.4 同一把正式证书，可直接覆盖 v1.3（数据保留）；继续要求 Android 7.0+（minSdk24）、target/compile 36，内置 arm64-v8a 与 x86_64。v1.5 不新增任何账号/抽卡数据类型、不改云端协议，v1.4 的 UI/抽卡功能全部保留。
- 归档文件：`CheckinHub-1.5.apk`，**18,165,948 bytes**（约17.32 MiB），SHA-256 `0fd8f878c2e38640522cde221c3e4da5124b0c192ea72003c5c04a0ccc0249`。
- 配套 `CheckinHub-update.json`：size 18165948、versionCode31、sha256 同上，是后续应用内更新的校验依据；请勿改哈希或回填到其他版本。

## 6. 回归测试（离线，非真机）

- 全套 **RESULT passed=148 failed=0**：保留原有143组并更新 v1.5/新调用断言，新增5组 R18：清单正反例/字段绑定；Gitee/GitHub官方附件URL与GitHub digest；更新流程源码级先后顺序（验哈希在 atomic move 前、同/旧版本拦截、版本专属文件名、旧固定名消失）；启动层全窗居中接线；打包排除项原样传递与默认 builtins 重新Include移除。
- Android **Release clean rebuild：0 errors / 113 warnings**（旧 nullable/过时API警告为主；本轮含新代码产生的警告，未隐藏或关闭分析器）；Core随测试与Android构建成功。构建后重新跑 `apksigner verify --verbose --print-certs`：**Verifies，v2/v3 true，Signer SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`**；`zipalign -c -P16 -v 4`退出0；`aapt2 dump badging` versionCode31/versionName1.5、minSdk24/target36、native-code arm64-v8a/x86_64；`sha256sum` 归档与 Signed 输出逐字节一致。
- 包结构复核：ZIP CRCs全部通过；284条目，仅有7个drawable是相对v1.3新增；`resources.arsc` 正常增加新资源；DEX可由dexdump解析；无重复ZIP名。
- **没有验证**：没有真机/模拟器，未实际安装 v1.5、未实测启动画面像素或手势/挖孔屏、未实际走一遍 v1.5→未来版本的应用内更新，也未用真实账号重测登录直读/双UP。发布后只做双端匿名回读、完整回下载哈希/签名与生产解析器真实响应检查，见下节。

## 7. 正式发布回验

2026-12-26 发布后回验（以下是发布产物与桌面工具回读，**不代替手机实际安装**）：

- **源码**：功能提交 `2c8d6eb31d26531449f5db98da2aef9676722a73` 已推 GitHub main / Gitee master；annotated tag `v1.5` 对象 `3232a18a49fb6214871adfc042bcf25747f9c3e0` 指向该提交并推两端。
- **Gitee 主源**：Release id **1519393**，非预发行，target 为该功能提交；上传回执 APK id **4371552**（18,165,948 bytes）、完整性清单 id **4371553**（216 bytes）。匿名 `/releases/latest` 返回 v1.5 且 assets 同时列出 `CheckinHub-1.5.apk`、`CheckinHub-update.json`（匿名接口仍省略 id/size）。匿名完整下载 APK：HTTP200，**18,165,948 bytes**、SHA-256 `0fd8f878…c0249`、与本地归档逐字节一致；TTFB **1.001072 s**、总 **10.39615 s**、约 **1,747,373 B/s（约1.67 MiB/s）**，落盘到 Gitee foruda 文件域。匿名下载清单：HTTP200 216 bytes、SHA-256 `79d7af57ee72283a5e8573316823dc43e466a6b92a3da19221c2e1e158cbcbf7`，与本地清单逐字节一致，TTFB 0.839927 s。对回下载 APK 重跑 apksigner：Verifies、v2/v3 true、同正式证书；zipalign -P16 退出0；aapt2 读到 package `com.checkinhub.app` versionCode **31** / versionName **1.5**、ABIs arm64-v8a+x86_64。
- **GitHub 备用**：Release id **498305389**，非 draft / 非 prerelease，published `2026-12-26T10:46:10Z`。asset **945898997** `CheckinHub-1.5.apk` state uploaded、size18,165,948、API digest `sha256:0fd8f878…c0249`；asset **945898993** `CheckinHub-update.json` size216、API digest `sha256:79d7af57…bcbf7`。匿名下载 APK HTTP200、同大小/同哈希、与本地/Gitee回下载逐字节一致；TTFB **1.657111 s**、总 **3.520352 s**、约 **5,160,264 B/s（约4.92 MiB/s）**（本机单次）。匿名下载清单 216 bytes、与本地逐字节一致，TTFB1.54181 s、总1.542077 s。对 GitHub 回下载包重跑 apksigner Verifies v2/v3 true、同证书、zipalign退出0、aapt2 versionCode31/name1.5。
- **清单核对**：两端回下载 `CheckinHub-update.json` 均为 `schema=1, version=1.5, tag=v1.5, versionCode=31, apk=CheckinHub-1.5.apk, size=18165948, sha256=0fd8f878…c0249`；清单 SHA-256 `79d7af57…bcbf7`。实际两端 APK 字节/大小/SHA-256 与清单一致。新 Core `UpdateIntegrityParser.Parse` 对两端实际下载清单均返回 parsed=True、code31、size18165948、sha同值。
- **真实 feed 生产解析**（新版 `UpdateFeedParser`）：Gitee 当前1.4 → `UPDATE tag=v1.5 version=1.5 apk=CheckinHub-1.5.apk`、`integrity=https://gitee.com/whyatt/checkin-hub/releases/download/v1.5/CheckinHub-update.json`、digest absent/size0由清单补足；当前1.5 → `NO_UPDATE UpToDate=True`。GitHub 当前1.4 → UPDATE、size18165948、digest为上述完整SHA、integrity为该 Release 的 `CheckinHub-update.json`；当前1.5 → NO_UPDATE。**Android 层 `DownloadAsync` 的哈希/版本代码门禁与真机安装不能在本环境实际运行；其逻辑由纯 Core 正反例与源码接线测试覆盖，不写成设备实测。**
- **撤回旧版后复核**：Gitee v1.4 Release1519181 已设 prerelease=true、标题加「已撤回·请安装v1.5」、正文加撤回通知、APK附件4370911已删除（保留源码归档）；GitHub v1.4 Release498270980 已设 prerelease、标题/说明加撤回通知、坏APK附件945722983已删除。两端匿名下载入口与宣布页最终状态在收尾复核，不以旧 v1.4 下载链接作为推荐。
