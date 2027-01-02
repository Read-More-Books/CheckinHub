# CheckinHub v4.0.1 发布记录

## 版本与产物

- 类型：小改／修订（+0.01），基于已发布 v4.0，versionCode 67→68，versionName 4.0.1。
- Release 源码：本记录所在的最终 main 提交（在版本提交 f6d94d4 之后补入本轮五份核心判定修复；签名 APK 构建自包含这些修复的同一工作树）。annotated tag v4.0.1 指向该最终提交。
- APK：CheckinHub-4.0.1.apk，96,944,419 bytes（92.45 MiB），SHA-256 c08609cf33987b254c2bef1e7a7d8c85a93dca536e58fa7d9b3d8942c49acc3e。
- apksigner verify：v2 true、v3 true（RC=0）；zipalign -c -P 16 -v 4 RC=0；zipfile.testzip None，2882 entries，内嵌 1042 个 gacha-portraits。
- aapt2 badging：com.checkinhub.app versionCode 68 versionName 4.0.1，compile/target SDK 36。

## 自动验证

- dotnet run tests -c Release --no-restore：RESULT passed=355 failed=0。含新增 Round87Release401Tests：六游戏标准池不判歪、不标未判定；五类折叠去重；官方名；等宽两行；方舟多 UP 等权顺序。
- Android Debug WIP 构建 0 errors；release publish RC=0。离线 AVD 实装 Debug 预览（保留本机合成演习数据）截图：build/r87-gacha-final.png（官方游戏书名签与概览）、build/r87-final-pool.png（Genshin 紧凑卡池与唯一底部折叠入口）、build/r87-final-hsr.png 与 build/r87-final-hsr-pools.png（星铁官方统计及卡池）。截图是 v4.0.1 UI 构建预览，不是签名正式包的重新安装；正式包仅做版本/签名/对齐/完整性校验。真实账号读取与实体手机仍由用户验证。

## 双端发布与匿名回读（2026-01-02）

- GitHub：release/tag v4.0.1 已创建；gh api 查到检查包状态 uploaded，size 96944419，digest sha256:c08609cf…acc3e。GitHub 原始清单与更新清单匿名 HTTP 200，各 1463 bytes，字段 4.0.1 / v4.0.1 / 68 / 实际 size 与 sha 一致。GitHub APK 完整匿名下载因网络中断未完成，以上以 GitHub API 服务端 digest 与清单回读为准。
- Gitee：release id 1562217，tag v4.0.1；附件 id 4518072 APK（96944419）与 4518073 feed（1463）。APK 通过匿名地址完整下载并逐字节算 SHA-256，等于 c08609cf…acc3e；Gitee raw 两份清单匿名 HTTP 200且字段一致。
- Gitee 附件配额 1GB 已因历史包占满。上传前只归档删除了已被 v4.0.1 取代的 v3.15 APK 与 update 清单两个旧附件；v4.0 附件保留。随后上传 201 成功。
