# 消息预警系统 V1 交付记录

2026-10-15；版本 **0.1.4-notify-preview**，程序集/文件版本 **0.1.4.0**。本机已安装并启动，保留单实例运行。

后续个人游戏/云端失联保护已在`0.1.4-watch-preview`增量完成，当前安装状态见`WATCHDOG_VALIDATION.md`；本文保留基础通知版的历史验收记录。

## 原项目与保护

- 完整源码：`./workspace/CodexQuotaGuard\src`；入口 `GuardApp.cs / GuardProgram.Main`。继续使用 C#、WinForms、.NET Framework 4.8、Windows x64 和原 Inno Setup。
- 基线为0.1.3。没有 Git 仓库；实施前已备份117个文件及私有用户数据，附 SHA-256 清单。
- 备份：`./workspace/CodexQuotaGuard\work\backups\notify-20261015-194457`，清单 `manifest.json`。
- 对照备份核对93个原项目/产物文件，只有下列5个原文件发生修改。额度 RPC、HUD 绘制/主题、TIBO 采集、状态机、原历史、授权/支付源文件及旧0.1.3发布包校验值均未改变。
- 实机升级后原 `settings.json`、`license.bin` 哈希未变，8个旧额度历史文件原内容完整保留，新读取继续追加；5小时、周额度、重置卡均取得新真实值。

## 修改文件

- 修改 `src/GuardApp.cs`：协调层订阅额度/TIBO 事件，增加消息设置页及小屏尺寸保护；未替换采集算法。`src/BuildVersion.cs`、`src/AssemblyInfo.cs`：预览版本号。
- 修改 `installer/QuotaGuard.iss`：允许传入预览版本和公开文件目录；原默认配置保持0.1.3。`tests/TraySettingsProbe.cs`：适配设置页容器并检查新页面。
- 新增 `src/NotificationModels.cs`、`NotificationEngine.cs`：事件、渠道记录、持久队列、去重、故障/恢复与预算。
- 新增 `src/PushPlusNotificationTransport.cs`：HTTPS 微信/voice 适配及模拟服务；`NotificationAnnouncements.cs`：原情报适配、本地模拟接收、未来签名云公告接收。
- 新增 `src/NotificationRuntime.cs`、`NotificationSettingsPanel.cs`：独立数据目录、应用接入和中文设置页。
- 新增 `tests/NotificationTests.cs`、`scripts/test-notifications.ps1`、`scripts/package-notification-preview.ps1` 以及本报告/用户说明。

## 已完成

- 微信开关、DPAPI 当前用户加密 Token、替换/删除、测试入口、最近受理/未知/失败状态及中文处理建议；默认关闭。
- 电话开关及启用确认、每次测试的费用确认、北京时间每日/滚动24小时次数限制、冷却、预估费用；默认关闭。所有尝试含测试、未知结果均计入保护，落盘失败禁止外发，电话不重试。
- 9类事件、UTC 存储/北京时间展示、跨来源及跨重启去重、首次公告基线、预告/完成区分、有限微信重试、断网/睡眠/恢复处理。
- 新微信阈值默认低于20%，保留原 HUD 的10%灰色门槛及红>灰>黄>绿优先级。稀疏推送里的缓存周额度不作为新低值。
- 原双来源 TIBO 始终标第三方；本机刷新/到账标本机观测，均不会触发官方电话。
- 未来 HTTPS 公告适配、独立 Ed25519 信任配置、用途/来源/时间检查及持久防重放游标；未配置生产 URL 或公告密钥，无开放本机端口。
- 明显标注的独立模拟源→接收校验→事件→模拟微信/电话全流程，不读取真实 Token、不污染真实通知记录/预算。
- 可替换通知服务/权益判断接口与接收配置标识；沿用现有永久授权，未新增会员收费限制。

## 测试结果

**原197项 + 新113项 = 310项自动化测试通过。** 原197项为额度/HUD125、客户端授权25、支付客户端26、服务端合并21；授权脚本额外重复执行的9项服务端用例不重复计数。

新增覆盖：请求/业务返回码与脱敏、重复/跨来源/重启、确认取消、电话并发及发送中崩溃、持久预算/跨午夜/时钟回退、落盘失败、超时未知不重发、微信重试上限与限流、20%边界、5小时/周刷新不误拨、故障/睡眠、模拟隔离、云签名/用途/篡改/过期/重放、DPAPI 与 UI。

另有本机检查：实际托盘/原三主题/新页签通过；最终 ZIP 解压12个公开文件逐项校验并启动通过；最终安装包运行返回0、安装后二进制与发布哈希一致；单实例、HUD 置顶/点穿/右上角/不抢焦点通过；真实额度继续读取，历史继续保存。没有发起模型任务或人为消耗额度。

100%/125%/150%控件与字体缩放渲染、滚动及底部按钮可达检查通过；生成的是 `DrawToBitmap` 渲染图，**不是完整实机多 DPI/多显示器视觉验收**。图位于 `work/notification-ui-*.png`、`work/notification-ui-bottom-*.png` 和 `work/notification-settings-integrated.png`。

证据：`work/notification-{test,regression,license,commerce,tray-settings,portable-desktop,installed-desktop}-results.txt`，以及 `notification-install-audit.json`、`notification-portable-audit.json`、`notification-live-data-results.json`。打包验收时真实通知请求/电话尝试均为0，当时未配置真实 Token；后续个人微信实测见下节。

## 个人微信真实验收（2026-10-16）

- 用户已完成 PushPlus 实名，并明确确认收到测试微信、保存了设置。
- 本机只读核对：程序正在运行；加密 Token 文件和通知设置文件存在；微信开关为开启，电话开关为关闭。
- 通知记录有2条微信请求受理成功，各尝试1次，无错误；受理状态本身不代表送达，实际收到由用户确认。
- 电话尝试记录为0；没有拨打真实电话。未读取或输出 Token 内容，未改动额度、HUD、授权或支付逻辑。
- 本次只确认作者本人的一对一微信提醒；梦幻西游掉线识别、客户云代发、月卡及官方云公告均未因此启用。

## 配置与费用

入口：托盘右键 → 设置 → 消息提醒。先准备自己的 PushPlus 账户及“消息 Token”，在平台完成对应微信关注/实名配置；在软件中点“安全保存 Token”，测试微信，再勾选微信开关并点底部“保存”。不需要把 Token 发给作者。

如需电话：在 PushPlus 自行绑定手机，核对实名、积分及语音权限；软件不读取或保存手机号。“测试电话”每次需单独确认费用。按本版查阅的[官方语音说明](https://www.pushplus.plus/doc/channel/voice.html)，每次30积分约¥0.30，最终以平台现行价格/实际扣费为准，软件许可不含通话费。默认每日/滚动24小时最多1次，冷却60分钟。

“已受理”不代表手机送达/接听；本轮没有申请高权限 AccessKey 或最终投递查询。错误 Token 的报错和脱敏已模拟验证；个人微信送达已由用户确认，真实电话接听仍未验证。

## 仍需后续或用户验证

- **云端公告监控尚未启用。** 当前真实 TIBO 仍用原第三方整理源及刷新频率；无可信官方源时，生产自动电话不会触发，保留用户单次确认的真实测试电话入口。
- V1 依赖本机运行和联网。关机后独立监测/通知、真实官方源接入、云端用户分发及会员后台属于后续云端工作，本轮未部署公网或更改支付/激活服务。
- 个人微信已完成实际接收验证；页面底部仍可运行免费模拟。真实电话需用户明确愿意承担费用后单独测试；开发未产生电话费用。
- 实机多屏/不同系统 DPI、长时间运行及平台实际限额仍待真实使用验证。通知记录不可用时会停止外发并显示原因，不影响本机 HUD；当前不承诺网络服务恰好投递一次。

## 发布文件与启动

- 安装包：`./workspace/CodexQuotaGuard\artifacts\CodexQuotaGuard-Setup-0.1.4-notify-preview.exe`（4,623,847字节）。
- 便携包：`./workspace/CodexQuotaGuard\artifacts\CodexQuotaGuard-Portable-0.1.4-notify-preview.zip`（2,818,361字节）。
- 独立运行目录：`./workspace/CodexQuotaGuard\artifacts\NotificationPreview\CodexQuotaGuard.exe`；ZIP 请完整解压后启动。
- 本机启动：开始菜单“Codex 额度哨兵”，或 `%LOCALAPPDATA%\Programs\CodexQuotaGuard\CodexQuotaGuard.exe`。新版当前已在运行。
- 公开文件仅含程序、依赖及许可/说明，未包含作者管理工具、源码、真实 Token、私钥、本机授权或历史。`notifications` 私有目录未打包；旧0.1.3产物未覆盖。

SHA-256（另存 `artifacts/NOTIFICATION_PREVIEW_SHA256.txt`）：

```text
BF61FA8997EB7EABA8E33B0581A50F36D100F91CE1F8D45D52244A4D81B03300  CodexQuotaGuard.exe
BFA73BBCC7C2E80D17A4D8EB295F762F07F0FBB3E7AB40039D6E28B5D6CB83E5  CodexQuotaGuard-Portable-0.1.4-notify-preview.zip
50A086CCF13E482442F8CF21E99E5E3C2096430704DF8778817C5546BD0DAADD  CodexQuotaGuard-Setup-0.1.4-notify-preview.exe
```

## 回滚

1. 托盘退出新版本，运行保留的 `artifacts\CodexQuotaGuard-Setup-0.1.3.exe`，或完整解压旧0.1.3便携包后运行。
2. 原设置和授权无需还原，旧版忽略新增 `notifications` 目录。保留该目录及电话预算，避免以后升级丢失费用保护。
3. 仅在数据确实受损时，程序退出后先另备份当前数据，再从上述 `private-user-state` 选择对应文件恢复。**不要用旧历史覆盖升级后新增的真实记录。** 源码可从同一备份恢复；旧产物也已在该备份中保存。

本轮止于消息预警 V1 预览交付，不启用真实销售或云端电话通知。
