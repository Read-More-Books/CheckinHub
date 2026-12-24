# CheckinHub Android 1.0.17（versionCode 19）Release 说明

> **修复应用内更新误报“安装包已损坏”。** 请下载本页对应的 `CheckinHub-1.0.17.apk`。发布页：https://github.com/Read-More-Books/CheckinHub/releases/tag/v1.0.17

## 为什么更新后仍可能从旧版看到报错

问题在旧版 App 读取归档 APK 证书的方式，不是下载文件损坏。1.0.16 在 Android 9 及以上只带 `GET_SIGNING_CERTIFICATES` 请求 `PackageManager.GetPackageArchiveInfo()`，再只取 `SigningInfo`。受影响的系统实现（例如公开的 AOSP Android 13 r1 源码）只有看到 `GET_SIGNATURES` 才收集 APK 证书，于是系统一边解析出 APK 的包名、版本，一边返回空 `SigningInfo`；旧版把空证书直接报成“更新包已损坏或不是有效的 APK”。Android 14 r1 已修正该框架分支，所以并非每个设备都会复现。

**旧版里的读取逻辑不会随新版本发布而改变。** 如果已安装的 1.0.15 / 1.0.16 在“检查更新”后出现该报错，请在手机浏览器打开发布页下载 1.0.17 覆盖安装。

## 本版改动

- 新增纯 Core `AndroidApkSignaturePolicy`：API 28+ 同时请求 `GET_SIGNING_CERTIFICATES | GET_SIGNATURES`（`0x08000040`），低版本只请求旧标志；先取 v2/v3 当前签名，空或不可用时才使用同一查询返回的第一张非空旧证书。
- 已安装证书继续优先用签名历史首证、其次当前 modern 证书，空/不可用才回退旧列表；证书仍用 SHA-256 固定时间比较，包名、版本、证书任一不匹配仍拒绝。没有绕过校验，也没有把下载、缓存、FileProvider 或安装器换成“不验证”的路径。
- 区分“系统无法解析 APK”与“已解析但系统未返回证书”；后者不再武断称安装包损坏，并报告 Android API 与查询标志便于反馈设备。
- 新增四项防回归测试；原有功能保持不变。版本升为 **1.0.17 / versionCode 19**，继续用 `release.keystore`。旧 v1.0.15、v1.0.16 的 tag、Release、资产与说明保留作历史。

## 升级与安装

- **1.0.15 / 1.0.16 → 1.0.17**：同包名、同证书，可直接手动安装 `CheckinHub-1.0.17.apk` 覆盖，无需卸载，应用数据保留。若旧版应用内更新已报错，这是推荐路径。
- **1.0.14 及更早版本**：仍是调试签名，必须先卸载旧版再手动安装 1.0.17；卸载会清空本地账号与签到历史（应用内无云同步）。
- 请只从 [官方下载页](https://github.com/Read-More-Books/CheckinHub/blob/main/index.html) 或 GitHub Releases 下载，并按 [Android 安装指引](https://github.com/Read-More-Books/CheckinHub/blob/main/docs/android-install-guide.md) 操作。不要为安装更新关闭系统签名校验或使用第三方改包；无法读取证书时不会继续安装。

## 回归、构建与产物核验

- `dotnet run --project tests/CheckinHub.Tests/CheckinHub.Tests.csproj -c Release`：退出码 0，`RESULT passed=35 failed=0`。新增测试覆盖双标志、模拟受影响 API 33 归档解码、modern→legacy 回退、已安装历史钉选/回退和错误证书仍拒绝；测试模型不冒充真实 Android 运行时。
- `dotnet build src/CheckinHub.Android/CheckinHub.Android.csproj -c Release -v minimal`：退出码 0，**0 errors / 118 warnings**；使用既有 `build/keystore/release.keystore` 的 Release 配置、AOT 与裁剪。
- 归档 `dist/android/CheckinHub-1.0.17.apk` 与 Signed 构建输出逐字节一致：**18,519,980 字节（约 17.66 MiB）**，SHA-256 `b17a6019a50e7150c2cdce4f953fc28ece5a3faa1f7723eb1e9f2d39b4d2c0ac`。
- `aapt2 dump badging`：包名 `com.checkinhub.app`，versionName `1.0.17`，versionCode `19`，含 `arm64-v8a` 和 `x86_64` 原生库。
- `apksigner verify --verbose --print-certs` 退出码 0：`Verifies`；APK Signature Scheme **v2: true、v3: true**（v1/v3.1/v4: false）。单一签名者 `CN=CheckinHub, O=Read-More-Books, C=CN`，RSA 4096，证书 SHA-256 `7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`，与已有正式版一致。

## 验证范围与未实测项

- 已核对上游 AOSP Android 10 / 13 / 14 原始源码、独立项目的实际 ROM 反汇编报告、本应用旧代码与自动回归。公开发布的 1.0.17 资产可下载性、回下载哈希、版本和证书另行在发布后核验。
- 本机可用的是 Android 15 / API 35 x86_64 模拟器。它可验证常规安装链路，但框架行为不代表所有 Android 13 设备，也不等于实体 Android 14 arm64 真机。未在用户的实体手机、各厂商 ROM、低内存/存储不足、网络代理或恶意改包场景实测。
- 若安装 1.0.17 后仍出现安装器报“解析软件包时出现问题”等错误，那是另一阶段（系统安装器解析/交接或厂商策略）的现象；请保留设备型号、Android 版本、下载后文件 SHA-256 和错误截图反馈，勿用未经验证的关闭校验或重打包方式规避。
