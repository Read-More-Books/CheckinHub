# Android 调试签名密钥

本目录存放 CheckinHub Android 版当前使用的签名密钥 `debug.keystore`。

- **类型**：Android 标准调试密钥（证书主体 `CN=Android Debug, O=Android, C=US`，RSA 2048，SHA256withRSA）。
- **别名**：`androiddebugkey`
- **密码**：`android`（keystore 密码与 key 密码相同，PKCS12 格式）
- **证书 SHA-256**：`C7:E4:9A:33:C4:D3:73:A6:67:D7:DC:CD:FD:F4:B0:C9:58:17:F8:0D:F9:C9:F7:F7:06:19:3B:CE:5D:53:0A:55`

## 用途

只用于给 Debug 构建的 APK 签名，保证应用内更新能覆盖安装：Android 只允许用同一张证书签名的 APK 覆盖已安装的应用，且应用内更新下载的新包也必须与当前安装包证书一致。把这份 keystore 放进仓库，任何一台开发机构建出的 APK 都使用同一张证书，不会因为本机工具链自动生成新调试密钥而导致已装用户更新失败。

这不是发布级安全密钥，密码公开，请勿用于正式渠道发布，也不要把它当成保密凭据。

## 丢失后果

这份 keystore 一旦丢失（且没有备份），就无法再生成同一张证书，也就**无法再为已安装用户发布可覆盖安装的更新**。已装用户只能卸载重装，或者改用全新的包名/发布证书另起新应用。因此请始终从仓库使用它，并避免只留一份在本机。

## 构建时如何使用

`src/CheckinHub.Android/CheckinHub.Android.csproj` 已固定指向本文件：

```xml
<AndroidKeyStore>true</AndroidKeyStore>
<AndroidSigningKeyStore>..\..\build\keystore\debug.keystore</AndroidSigningKeyStore>
<AndroidSigningKeyAlias>androiddebugkey</AndroidSigningKeyAlias>
<AndroidSigningKeyPass>android</AndroidSigningKeyPass>
<AndroidSigningStorePass>android</AndroidSigningStorePass>
```

每次构建后可用以下命令核对 APK 证书 SHA-256 是否与上面一致（keytool 随 JDK 17 提供）：

```powershell
keytool -printcert -jarfile dist\android\CheckinHub-1.0.5.apk
```
