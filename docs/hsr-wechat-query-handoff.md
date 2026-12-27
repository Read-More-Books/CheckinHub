# 星铁抽卡页：微信官方小程序查询交接

## 用户流程

1. 抽卡页选择「星铁」→「读取记录」。
2. 点次级按钮「去微信查询跃迁记录」。
3. 应用把公开名称「崩坏星穹铁道官方」写入剪贴板并启动已安装的微信。
4. 用户在微信搜索框粘贴名称，自行进入官方小程序、按官方页面绑定账号并查看跃迁统计。

按钮不做账号绑定、不读取微信数据、不自动带回记录。页面明确说明：这里只提供查询入口，不会自动导入；官方小程序展示近期五星统计，不是完整逐抽历史，不能转换成完整 UIGF/SRGF。

## 为什么不是直接落到小程序页面

微信小程序直达需要官方小程序 appid/路径或微信后台签发的 URL Link token。本次公开检索只找到官方名称及功能说明，没有可核验的公开 appid、路径或长期有效链接；不猜 appid、不伪造 `weixin://` token，也不使用剪贴板口令或第三方短链。因此实现为：打开标准微信包 + 复制名称供用户搜索。它没有声称一键直达。

## 修改文件

- 新增 `src/CheckinHub.Android/MainActivity.WeChatMiniProgram.cs`：用户点击后通过 `GetLaunchIntentForPackage("com.tencent.mm")` 打开微信；剪贴板只写公开小程序名称；未安装微信/启动异常给明确提示，不改记录、不崩溃。未调用任何网络、WebView、Cookie 或认证服务。
- 新增 `src/CheckinHub.Android/Properties/AndroidManifest.xml`：Android 11+ 包可见性只声明查询官方微信包 `com.tencent.mm`，没有新增运行时权限、没有 `QUERY_ALL_PACKAGES`。合并后 manifest 仍为 `com.checkinhub.app`、原有 MainActivity、versionCode40/versionName3.4。
- 修改 `src/CheckinHub.Android/MainActivity.Gacha.cs`：仅在星铁读取面板追加一个 Secondary 按钮及说明。原神、绝区零、鸣潮、星铁既有其他控件均未改；不触碰认证/凭证、不改抽卡解析、存储或统计。
- 新增 `tests/CheckinHub.Tests/Round23WeChatHandoffTests.cs` 并注册到 `Program.cs`：三组静态接线/边界回归。
- 更新 CHANGELOG、候选说明、相关验证摘要里的最终测试数/APK 哈希，并新增本说明。

## 验证（2026-12-27，本机）

- 离线回归：`dotnet run --project tests/CheckinHub.Tests -c Release --no-restore` → **EXIT 0，passed=213 failed=0**（此前210，新增 Round23 三组）。
- Debug 编译通过；强制完整 Release `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -f net10.0-android --no-restore --no-incremental -v:minimal` → **EXIT 0，0 errors / 137 warnings**；新文件无编译器警告。
- 最终候选 `build/wuwa-v34/CheckinHub-3.4.apk`：**25,240,798 bytes**，SHA-256 `55bf75a5715b0aeef2ce4e4d14f00aecb00610b6488d14e7e70a8e1273dacabc`。
- apksigner v2/v3 校验通过，同一正式证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`；zipalign -c 4 退出0；aapt2 versionCode40/versionName3.4。ZIP805项 CRC无坏，523个图鉴 WebP 完整；arm64/x64 链接程序集均保留新处理方法名。
- aapt2 合并清单确认 `<queries><package android:name="com.tencent.mm"/></queries>` 在最终 APK；未新增权限。

## 未真机验证

没有连接真机/模拟器。未实际验证安装包上点击后微信是否成功切到前台、不同 Android 版本/厂商剪贴板提示、未装微信提示的界面显示。微信小程序入口名称「崩坏星穹铁道官方」来自公开搜索结果/转载；CN 官方公告只写“微信官方小程序”，未在微信界面独立复核。若官方更名或用户使用微信分身，应手动搜索公告中的官方小程序名称。该按钮只是查询便利入口，不改变星铁直读已实测失败、云游戏未真机验证且不作为发布依据的结论。
