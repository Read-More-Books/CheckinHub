# Android UI 改版补齐 · 进度笔记（1.0.4 / 1.0.5 线）

> 1.0.5 进展（最新）：日签卡历史六格已接入 `HistoryStore` 真实按天聚合（新文件 `MainActivity.DaySigns.cs`，`PulseDeckView.Update(..., dayStates)`；完成/未完成/无记录三态；今天无记录为空态、运行中为进行中）；弹层已加 `MaxHeightScrollView` 内部滚动容器 + `UpdateModalMaxHeight` 可视区（含 IME inset）/键盘聚焦滚动，网易登录弹层宽屏限宽 520dp，常规 420dp；安全验证 WebView 自定义层加 420dp 限宽 + 按可视区收缩 WebView 高度。**编译通过，待 APK 构建/校验**。

> 用途：小段推进记录，断线后从本文件继续。设计基线见 [android-ui-redesign.md](android-ui-redesign.md)。
> 约束：另一条线在改适配器与总览信息面板（`MainActivity.Info.cs` / `Core/Adapters` / `GameInfoService`），本轮不改这些文件；只动 `Ui/Views.cs`、`MainActivity.cs`、`MainActivity.Shell.cs`、`MainActivity.Checkin.cs`、主题资源与文档。

## 当前进度

- [x] 1. 今日日签卡：`Ui/Views.cs` 重绘为 60dp 进度环（落定/总数）+ 标题/日期/副标题 + 右侧 7 格日签方块（10×18dp、2dp 间距、完成/今日/空状态、勾选）+ 底部四态统计条（彩点 + 文案 + mono 数字，等分四列带竖分隔）。高度 128dp、纯色 surface + 1dp 线，保留运行外虚线环、进度缓动与落定印章。**待编译验证**。
- [x] 2. 弹层：`MainActivity.cs` OpenModal/CloseModal 改为 Compact 底部弹层（顶圆角 20dp、底部贴底、顶部 grabber、上滑/下滑动画）；宽屏居中卡片最大宽度 420dp。**待编译验证**。
- [x] 3. 慢网提示条：`MainActivity.Shell.cs` 将 `_slowStrip` 从主列移为根布局顶部悬浮层（圆角、投影、按布局切 top margin：Compact 60dp / 其余 10dp），不再推挤页面。**待编译验证**。
- [x] 4. 深色冷启动：新增 `values-night/colors.xml`、`values-night/styles.xml`；`values/styles.xml` 拆分 `AppTheme`（浅色）与 `AppTheme.Dark`（深色），两份主题都写入 `windowSplashScreenBackground`；`MainActivity` 启动时 `SyncApplicationNightMode`（API 31+ `UiModeManager.SetApplicationNightMode` 持久化应用级 night）并在 `SetTheme` 显式选择主题；切换主题前同步应用 night 模式。**待编译验证**。
- [x] 5. 单账号刷新：`MainActivity.Checkin.cs` `ValidateSelectedAccountAsync` 改为 2s 慢网提示、6s 总超时、离线检测、超时/重试恢复缓存会话状态，复用全局悬浮提示条与「重试」。**待编译验证**。
- [x] 6. 升版本：`ApplicationVersion=6` / `ApplicationDisplayVersion=1.0.4`；`dotnet build -c Debug` 成功；已更新 `dist/android/CheckinHub-1.0.4.apk`（45,346,798 字节，SHA-256 `88D5809E…`），签名证书与 1.0.2/1.0.3 一致（`c7e49a33…`），APK 内含 `style/AppTheme`、`style/AppTheme.Dark`、`style/AppTheme.Light`。
- [x] 1.0.5：日签历史六格真实聚合 + 弹层最大高度/内部滚动/键盘避让/宽屏 420/520 分场景；`ApplicationVersion=7` / `ApplicationDisplayVersion=1.0.5`；`dotnet build -c Debug` 成功（含另一条线已合入的战绩/抽卡/活动/体力提醒改动）；已更新 `dist/android/CheckinHub-1.0.5.apk`，签名证书一致（`c7e49a33…`）。
- 冲突说明：期间另一条线在 `MainActivity.Stamina.cs` / `Platform/StaminaReminder*.cs` 处于编辑中导致构建短暂失败，未改动其文件，等待其修复后重新构建成功；另一次打包因对方并行构建锁文件失败，等待后重试成功。
- 额外修正：`AppTheme.Light` 使用不被 night 覆盖的 `bg_light` / `accent_light`，避免手动浅色 + 系统深色时 `SetTheme` 误取 night 颜色；单账号校验超时后点提示条重试只重试该账号；宽屏悬浮慢网条下移到页头下方（top 78dp）。
- 未改 `MainActivity.Info.cs`、`Core/Adapters`、`GameInfoService`，避免与另一条线冲突。

## 验证状态

- 编译通过；APK badging（versionCode 6 / versionName 1.0.4）、资源打包、签名校验通过。
- 当前环境无 Android 设备 / 模拟器，**未做真机运行验证**。

## 触达文件记录

- `src/CheckinHub.Android/Ui/Views.cs`（今日日签卡）
- `src/CheckinHub.Android/MainActivity.cs`（底部弹层 / 宽屏最大宽 / 主题拆分与应用 night 模式）
- `src/CheckinHub.Android/MainActivity.Shell.cs`（慢网提示条悬浮）
- `src/CheckinHub.Android/MainActivity.Checkin.cs`（单账号 2s/6s 收敛）
- `src/CheckinHub.Android/Resources/values/colors.xml`
- `src/CheckinHub.Android/Resources/values/styles.xml`
- `src/CheckinHub.Android/Resources/values-night/colors.xml`
- `src/CheckinHub.Android/Resources/values-night/styles.xml`
