# CheckinHub v4.0.2 发布记录

## 版本与产物

- 类型：小改／修订（+0.01），基于已发布 v4.0.1，versionCode 68→69，versionName 4.0.2。只调整卡池卡片排版与六星名单标签，不改变抽卡、签到、更新及数据口径。
- 发布源码：本地提交 3a1ded4e59f5d688e3f004332025ac5038ddf9fb；GitHub 经 Git Data API 写入同一文件树 1a9e817fcab881d4f0d7a75f6a107031ea46d354，API 提交为 799bc38db433c8d4276f6d7eea2147205af49cbd（仅提交消息末尾换行归一化，内容相同）。双端标签 v4.0.2 均指向各自的发布源码提交；本发布记录随后作为独立 docs 提交追加，双端 main 均包含该记录。
- APK：CheckinHub-4.0.2.apk，96,940,323 bytes（92.45 MiB），SHA-256 b6dec14556d0340e9f74fd8cd49a9dbb3dd99e25a1816e2a774d9362e51042d2。
- apksigner verify：v2 true、v3 true，Verification successful（RC=0），与上一版相同证书；zipalign -c -P 16 -v 4 RC=0；ZIP 完整性测试 None，2882 entries，内嵌 1042 张 gacha-portraits。
- aapt2 badging：com.checkinhub.app versionCode 69 versionName 4.0.2，compile/target SDK 36。

## 自动验证

- dotnet run tests -c Release --no-restore：RESULT passed=360 failed=0（build/r88-tests-final.log）。含新增 Round88BannerTypographyTests：全游戏共享构建器、单图 96dp 头部、名单标签与名字分层、行距与组间隔、时间页脚、六星中文标签。
- Android Debug 构建 0 errors；Release publish RC=0，APK 从该次 Release 构建的 publish 目录复制到 dist/android（构建输入包含 v4.0.2 版本号与六星标签修正）。
- 离线 AVD 实装 Debug 预览（本地合成演习数据，包内既有官方美术经本机 HTTP 提供）：build/r88-banners-top.png（浅色，星铁开放中角色卡＋即将开始光锥卡）、build/r88-banners-mid.png（原神双 UP 多图武器卡＋绝区零）、build/r88-banners-late.png（方舟与终末地；该 Debug 构建早于六星中文标签的最后一行修正，最终标签由 360 项回归锁定）、build/r88-banners-dark.png（深色主题卡片层级）。截图为调试预览，不是签名正式包的重新安装；真实账号数据、实体手机与多厂商屏幕仍由用户真机确认。

## 双端发布与匿名回读（2026-01-02）

- Gitee：release id 1562336，v4.0.2；APK 附件 id 4518389（96940323 bytes），更新清单附件 id 4518392。APK 通过匿名发行地址完整下载，HTTP 200，实际 96940323 bytes，SHA-256 等于 b6dec145…1042d2，耗时 47.4 秒。Gitee raw 的 docs/update/latest.json 与 docs/update/CheckinHub-update.json 匿名 HTTP 200，各 1406 bytes，字段 4.0.2 / v4.0.2 / 69 / 实际 size 与 sha 一致。main、master 均指向 3a1ded4，标签 v4.0.2 同样指向该提交。
- GitHub：release id 507484666，v4.0.2；APK asset id 988988763，state uploaded，size 96940323，digest sha256:b6dec14556d0340e9f74fd8cd49a9dbb3dd99e25a1816e2a774d9362e51042d2；清单 asset id 988988764。raw.githubusercontent.com 的两份更新清单匿名 HTTP 200，各 1406 bytes，字段与 Gitee 完全一致。GitHub 发行地址的完整匿名 APK 传输在环境网络中长时间未完成而终止，因此 GitHub 包体以官方 Release API 返回的 state、size 与 digest 为核验依据，不声称完成了完整下载。
- Gitee 附件配额有限。上传 v4.0.2 前只移除了已被它取代的 v4.0.1 APK 与旧更新清单附件（4518072、4518073），历史 release 与标签保留，v4.0 附件未动；记录见 build/r88-gitee-quota-cleanup.json。
