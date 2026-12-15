# CheckinHub

米游社 / 库街区 / 森空岛 多账号日常签到工具（Windows，.NET 8 WinForms）。

## 功能

- **两步签到**：先做社区签到（米游社、库街区叫“社区签到”，森空岛叫“检票”），再做游戏签到奖励；两步分别显示成功/失败/已签到及获得的奖励。
- **按游戏/角色选择**：可在账号列表直接勾选或取消每个游戏角色，也可使用“选择游戏”弹窗；只玩原神等单个游戏的用户可只勾选对应角色。
- **多账号管理**：支持扫码登录、网页登录、手动导入 Cookie；同社区同身份重复添加会自动合并。
- **本地安全存储**：账号凭据用 Windows DPAPI 加密后保存在程序目录的 `data/accounts.json`，不会上传。

## 支持的社区与游戏

- 米游社：原神、崩坏：星穹铁道、绝区零、崩坏3、未定事件簿、崩坏学园2、星布谷地
- 库街区：战双帕弥什、鸣潮
- 森空岛：明日方舟、明日方舟：终末地

## 构建

需要 .NET 8 SDK（运行程序还需要 .NET 8 Desktop Runtime）：

```powershell
powershell -ExecutionPolicy Bypass -File build\publish.ps1
```

产物输出到 `dist/`：`CheckinHub-1.0.0.exe`、`WebView2Loader.dll`、`runtimes/`。发布脚本会保留 `dist/data/` 下的本地账号数据。

> 仓库不包含 `dist/`、`data/`、账号凭据、日志和构建产物；这些均已加入 `.gitignore`。

## 说明

- 首次双击 exe 时 Windows 可能显示“打开文件 - 安全警告”（未签名程序），点击“运行”即可。
- 米游社社区签到需要 App 会话（stoken）；若只导入网页 Cookie，游戏签到可以正常进行，社区签到会提示重新使用米游社 App 扫码登录。
