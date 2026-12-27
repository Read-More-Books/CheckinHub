# 星铁 AuthKey 真机账号隔离验证报告

- 验证日期：2026-12-27（本机时间）
- 结论：**验证未通过。立即停止星铁登录直读开发。**
- 性质：用户本人在独立验证窗口完成官方短信登录；程序用该次原生登录态实际请求官方接口。不是模拟、不是公开资料转述。
- 产品代码：本次验证没有修改现有产品认证、抽卡解析、存储或界面代码；临时探针与脱敏输出只在 `build/hsr-auth-probe/`。

## 1. 授权与隐私

- 只使用用户在隔离窗口亲自完成官方滑块、短信验证的账号；没有再次发码绕过验证，没有询问或记录手机号、短信码、Token 给对话。
- 原生短信登录通过项目现有 `MiHoYoAdapter`，没有重新设计认证。SToken、Cookie、AuthKey 只在临时进程内存；日志只写存在性、长度、形态与官方错误类别。
- 验证结束已终止探针、HTTP 中转和专用浏览器进程，端口 9337/9341/9342 均已关闭，临时浏览器资料目录已删除。
- 写入报告的日志经凭据形态扫描无命中；报告不含手机号、验证码、完整 UID、SToken、Cookie、AuthKey。

## 2. 实际调用结果

| 步骤 | 官方接口/动作 | 实际结果 | 脱敏证据 |
|---|---|---|---|
| 原生登录发码 | 现有短信登录 + 官方极验 | 用户在窗口本人完成滑块，短信发送成功 | `CAPTCHA_SOLVED`、`SMS_SEND_OK` |
| 原生短信验证 | 现有 `loginByMobileCaptcha` 及换票/角色读取 | 成功；返回原生 SToken 与角色列表 | `NATIVE_SMS_OK stoken_present=True stoken_len=156 stoken_shape=v2 mid_present=True aid_present=True`；`roles_count=5` |
| 选择目标角色 | 从同一登录 Cookie 的角色列表取星铁国服角色 | 取得目标 UID/区服；UID 与社区登录 identity 不是同一标识 | `hsr_region=prod_gf_cn hsr_uid_matches_login_identity=False`；目标 UID 为接口返回、长度 9，不公开完整值 |
| 申请星铁授权 | `POST https://api-takumi.mihoyo.com/binding/api/genAuthKey`，`game_biz=hkrpg_cn`、`game_uid=目标角色UID`、`region=prod_gf_cn`、`auth_appid=webview_gacha` | **HTTP 200，retcode=0，message=OK，确实返回 AuthKey** | `key_len=344 key_shape=opaque authkey_ver_present=True sign_type_present=True` |
| 普通角色活动池第一页 | `GET .../common/hkrpg_gacha_record/api/getGachaLog`，`gacha_type=11,page=1,size=20,end_id=0` | **HTTP 200，retcode=-100，message=`authkey error`** | 无 `data` 键；验证有效记录 0；无返回 UID/天数/稀有度/游标 |
| 普通光锥活动池第一页 | 同上，`gacha_type=12` | HTTP 200，retcode=-100，message=`authkey error` | 同上 |
| 常驻跃迁第一页 | 同上，`gacha_type=1` | HTTP 200，retcode=-100，message=`authkey error` | 同上 |
| 新手跃迁第一页 | 同上，`gacha_type=2` | HTTP 200，retcode=-100，message=`authkey error` | 同上 |
| 联动角色第一页 | `GET .../api/getLdGachaLog`，`gacha_type=21` | HTTP 200，retcode=-100，message=`authkey error` | 同上 |
| 联动光锥第一页 | `GET .../api/getLdGachaLog`，`gacha_type=22` | HTTP 200，retcode=-100，message=`authkey error` | 同上 |

探针最终状态：`RESULT PROBE_FINISHED`。六个池全部被官方记录接口拒绝，未进入下一页，未得到可核对的真实记录 UID。探针解析器把非成功错误应答标为 `Malformed` 是因为它只将成功结构解析为正式页；根因应读官方 `retcode=-100 / authkey error`，不能误报成官方返回了乱码成功数据。

## 3. 请求是否完整转发

- 使用的是项目现有生产 `BuildIssueHeaders` 签名/请求头构造与 `HsrGachaProtocol.BuildPageUrl`，未更换登录流程、未猜参数、未模拟私有游戏协议。
- `genAuthKey` 返回的 `authkey_ver`、`sign_type` 按应答原值，随候选 AuthKey、`auth_appid=webview_gacha`、`lang=zh-cn`、`game_biz=hkrpg_cn`、`region=prod_gf_cn` 传给跃迁接口。
- 生成后立即测试，授权并非长期未用或手动过期；每条请求仅隔 500ms，六池全部一致错误。AuthKey 值未写入日志或报告。

## 4. 门槛判定

| 进入自动读取开发的条件 | 实际 |
|---|---|
| 当前原生 SToken 能成功签发星铁 AuthKey | **通过**：真实 HTTP 200 / retcode 0，有非空 344 字符候选 key |
| 星铁跃迁接口接受该 AuthKey | **失败**：普通四池与联动两池均 retcode -100 / authkey error |
| 能返回真实抽卡记录 | **失败**：返回有效条数 0，没有成功页可读 |
| 返回 UID 与目标账号一致 | **无法验证**：错误应答未返回 UID；不能把请求 UID 当返回 UID 声称匹配 |

只有第一项通过，其余关键门槛失败。**不满足进入下一阶段条件。** `genAuthKey` 表面成功不等于星铁认可它；这正说明必须继续请求真实第一页。

## 5. 后续决定

- 停止星铁登录直读开发；不加入 `SupportsDirectLogin`，不创建伪成功或空记录。
- 不再尝试 GameToken、二维码旁路、云游戏、抓包、私有游戏协议或其他猜测参数。
- 保留现有星铁记录解析、UIGF/SRGF 导入、本机数据存储与分析。
- 此前未发布的本地候选里曾有暂定星铁云游戏入口，不因本次失败变成可用方案；发布前应从产品移除该入口及相关引导，不能把验证失败当作上架云游戏的依据。

完整脱敏调用轨迹（仅临时探针输出，不是产品日志）：`build/hsr-auth-probe/status.txt`。
