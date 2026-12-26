# CheckinHub v1.1 发布说明

> 正式版 · versionName `1.1` · versionCode `27` · 2026-12-26

v1.1 把 Android 应用内更新的主通道从 GitHub 迁到国内可直连的 **Gitee**。Gitee 是主源，GitHub 只在主源失败、没有正式发行版或缺少 APK 时备用；下载后的包名、版本号、安装包签名校验一项都没有放宽。v1.0.24 的签到事实口径、大图标、派遣展开、默认关闭自动任务等改动全部保留。

## 老用户怎么升级到 v1.1

- **v1.0.15–v1.0.24 的旧版应用内更新仍只认识 GitHub**，无法在旧安装包里热切换到 Gitee。旧版可照常从 GitHub Release 发现 v1.1（因此 v1.1 同时发布 GitHub 镜像）；如果当前网络打不开 GitHub，请用手机浏览器直接打开 [Gitee 发行版](https://gitee.com/whyatt/checkin-hub/releases)，手动下载并安装 v1.1。同签名可直接覆盖，应用数据保留。
- **安装 v1.1 后**，应用内「检查更新」先访问 Gitee 主源并优先从 Gitee 下载 APK；之后的新版本不再把 GitHub API 和 GitHub 资产域名作为必经链路。只有 Gitee 检查失败、暂无正式版、缺 APK，或主源不可用时才回退 GitHub。
- 本版不改变签到网络请求、适配器、成功判定、风控边界或任何账号数据；升级只替换更新发现/下载通道并显示更新源。

## 具体改动

1. **Gitee 主源**：新增纯 Core 的 `UpdateFeedParser`，直接解析 Gitee API v5 `/repos/whyatt/checkin-hub/releases/latest` 与 GitHub `/repos/Read-More-Books/CheckinHub/releases/latest` 的发行版 JSON。统一比较数字版本，`v1.1 > v1.0.24`，`v1.1.0 == v1.1`；草稿、预发行版、缺 APK 都不会被当成可安装更新。
2. **优先只选上传的真实 APK**：Gitee 发行版同时返回自动归档 `.zip/.tar.gz`，解析器只接受 `.apk` 附件，不把源码压缩包误当安装包。Gitee 当前资产 JSON 没有 `size` 字段，缺失大小如实记为 0；下载进度优先取 Gitee 下载响应的 `Content-Length`，不编造服务器未给的大小。
3. **来源与下载域约束**：APK 附件只接受 Gitee/GitHub 官方域的 HTTPS 地址；Gitee 的 `gitee.com/releases/download/...` 会经过两次 302 到 `foruda.gitee.com` 签名附件地址，下载客户端保持自动跟随重定向。最终安装仍由系统 `PackageManager` 校对包名、versionName 与当前安装同 SHA-256 的证书；从 Gitee 下载不会跳过签名校验。
4. **提示说清楚来源与降级**：手动检查更新时明确显示「Gitee 主源 · 国内直连」或「GitHub 备用源」；下载弹层也保留来源。Gitee 失败才尝试 GitHub，两边都失败时同时说明，并给出 Gitee 发行版作为可复制/浏览器打开的页面。原先写死“连不上 GitHub”“官方 GitHub Release”的提示已改为新主源口径。
5. **版本**：Android `versionName=1.1`、`versionCode=27`，归档 `dist/android/CheckinHub-1.1.apk`；上一版 `1.0.24` 的 APK、标签、说明与资产保留。

## 验证

- 离线测试：`dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release --nologo` 退出 0，**RESULT passed=105 failed=0**。新增 7 组更新回归：版本大小、Gitee 真实响应形状（无 size、带源码归档）、GitHub 备用形状、当前已是最新、草稿/预发行/缺 APK、非官方/非 HTTPS 下载地址拒绝、Android 调用顺序与签名校验接线。
- Release 构建：`dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release --nologo -v minimal` 退出 0，**0 errors / 112 warnings**。
- 产物：`dist/android/CheckinHub-1.1.apk`，**18,184,749 字节**，SHA-256 `ecb915304d9f1cbdff67679578a20d6dded325d9ebd94e091aa3410f3e56271b`；与 `com.checkinhub.app-Signed.apk` 同一文件。aapt2：`com.checkinhub.app`、versionCode 27 / versionName 1.1、minSdk 24、target/compileSdk 36、ABI arm64-v8a + x86_64；apksigner：Verifies，v2=true、v3=true，签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，证书 SHA-256 `7f9e5d08b7c52bc418ed489a1fa85ea693d7f678e56a4578fb2447f74f090ad4`。

## 正式发布与回验

待正式推送、上传后回填。

## 未实测边界

- **未在 OPPO 真机或关闭 VPN 的移动网络上实测更新弹窗、实际下载速度和安装替换**。可确认的是 Gitee 公开资产可匿名 HTTPS 下载、重定向与客户端一致；不能把某一次测速当作所有地区、运营商、时段的保证。
- Gitee 接口或附件可能限频、临时不可用或调整字段；解析失败或主源失败时回退 GitHub，两边都不通时应用内更新会失败，仍可手动打开 Gitee 发行版下载。
- Gitee 发行版是否对单文件大小、下载频次或外链有额外限制，以正式上传后回验为准；应用内没有实现分段断点续传，也未改系统安装权限流程。
