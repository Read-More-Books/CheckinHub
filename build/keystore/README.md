# Android 签名密钥

本目录存放 CheckinHub Android 版的两份签名密钥：

- `debug.keystore`：仅用于 Debug 构建，保持原有调试证书，方便本地开发覆盖安装。
- `release.keystore`：用于 Release 构建（1.0.15 起）的自用正式签名证书。

> **这是自用签名，公开仓库不介意公开口令。** 它不是发布级/企业级保密凭据，请勿把它当成安全密钥或用于其他项目。放在仓库里是为了让任何一台机器 clone 后都能构建出证书一致、可覆盖安装的 APK。

## debug.keystore（Debug 构建）

- **类型**：Android 标准调试密钥（证书主体 `CN=Android Debug, O=Android, C=US`，RSA 2048，SHA256withRSA）。
- **别名**：`androiddebugkey`
- **密码**：`android`（keystore 密码与 key 密码相同，PKCS12 格式）
- **证书 SHA-256**：`C7:E4:9A:33:C4:D3:73:A6:67:D7:DC:CD:FD:F4:B0:C9:58:17:F8:0D:F9:C9:F7:F7:06:19:3B:CE:5D:53:0A:55`

只用于 Debug 构建；Release 构建不再使用这张证书。

## release.keystore（Release 构建，1.0.15 起）

- **类型**：自用 RSA 4096 证书（PKCS12，SHA384withRSA）。
- **证书主体 / 颁发者**：`CN=CheckinHub, O=Read-More-Books, C=CN`
- **别名**：`checkinhub`
- **密码**：`checkinhub`（keystore 密码与 key 密码相同）
- **有效期**：10000 天（2026-12-24 至 2054-05-11）
- **证书 SHA-256**：`7F:9E:5D:08:B7:C5:2B:C4:18:ED:48:9A:1F:A8:5E:A6:93:D7:F6:78:E5:6A:45:78:FB:24:47:F7:4F:09:0A:D4`
- **证书 SHA-1**：`26:27:23:39:A7:22:9D:57:7E:55:F8:77:B5:53:B6:BC:BC:88:F1:CC`

生成命令（可复现，仅用于说明；仓库已包含生成好的密钥文件）：

```powershell
keytool -genkeypair -keystore build\keystore\release.keystore -storetype PKCS12 `
  -alias checkinhub -keyalg RSA -keysize 4096 -validity 10000 `
  -dname "CN=CheckinHub, O=Read-More-Books, C=CN" `
  -storepass checkinhub -keypass checkinhub
```

## 构建时如何使用

`src/CheckinHub.Android/CheckinHub.Android.csproj` 已按配置分流：

```xml
<!-- Debug -->
<AndroidSigningKeyStore>..\..\build\keystore\debug.keystore</AndroidSigningKeyStore>
<AndroidSigningKeyAlias>androiddebugkey</AndroidSigningKeyAlias>
<AndroidSigningKeyPass>android</AndroidSigningKeyPass>
<AndroidSigningStorePass>android</AndroidSigningStorePass>

<!-- Release -->
<AndroidSigningKeyStore>..\..\build\keystore\release.keystore</AndroidSigningKeyStore>
<AndroidSigningKeyAlias>checkinhub</AndroidSigningKeyAlias>
<AndroidSigningKeyPass>checkinhub</AndroidSigningKeyPass>
<AndroidSigningStorePass>checkinhub</AndroidSigningStorePass>
```

每次构建后可用以下命令核对 APK 证书（keytool 随 JDK 17 提供）：

```powershell
keytool -printcert -jarfile dist\android\CheckinHub-1.0.15.apk
```

Release APK 应显示 `Owner: CN=CheckinHub, O=Read-More-Books, C=CN` 与上面的 SHA-256 指纹。

## 换签名的影响（1.0.15 一次性代价）

Android 只允许同一张证书签名的 APK 覆盖安装。1.0.14 及更早版本使用 `debug.keystore` 签名，1.0.15 起 Release 改用 `release.keystore`，因此：

- 已装旧版（调试签名）的用户**不能直接覆盖安装** 1.0.15，必须先卸载旧版再安装新版。
- 卸载会清空应用私有目录中的本地账号与签到历史（应用内未做云同步）。
- 安装 1.0.15 后，后续版本只要继续用 `release.keystore` 签名，就可以正常覆盖安装和应用内自动更新。
- 应用内自动更新（`Platform/AutoUpdater.cs`）没有硬编码旧证书 SHA-256，而是运行时比较「当前安装证书」与「下载 APK 证书」，所以新版本装好之后会自动识别 `release.keystore` 签名的后续更新；但旧版用户首次升级仍只能手动卸载重装。

## 丢失后果

任一 keystore 一旦丢失（且没有备份），就无法再生成同一张证书，也就**无法再为对应签名的已安装用户发布可覆盖安装的更新**。已装用户只能卸载重装，或者改用全新的包名/发布证书另起新应用。因此请始终从仓库使用它，并避免只留一份在本机。
