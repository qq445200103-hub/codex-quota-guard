# 0.1.4.16 预览版集成交付

2026年10月28日完成本机升级和独立通知服务更新。当前运行0.1.4.16，单实例；本机额度快照和云端心跳正常推进。公开下载网站和正式0.1.3下载包未替换。

## 模块结果

| 模块 | 真实完成情况 |
|---|---|
| 新主题 | 新增蓝晶面板、月白面板，共6种；深/浅半透明圆角底、清晰数字、分组额度行；原有透明主题保留 |
| 状态语义 | 绿/黄/红/灰语义及原有优先级保留，主题不改变预警结论 |
| 配置与位置 | 主题/回退可选，左上和右上继续支持；本机切到蓝晶面板，保留升级前右上角及其他设置 |
| ClawBot诊断 | 服务端和客户端已贯通needs_message、session_expired、storage、not_connected；只允许安全状态值进入界面和日志，未知响应不会回显或导致自动重发 |
| 打包 | 安装版、便携版、SHA-256清单已生成；新版本目录不覆盖旧包，脚本复用已构建程序 |
| 本机交付 | 便携包实际启动通过；生成的安装器实际升级退出码0，安装后程序启动通过，授权/通知配置/两项加密凭据哈希一致 |
| 服务端交付 | 独立通知服务修订0.1.4.16-diagnostics.1，来源正常；nginx检查通过，原站/激活健康及6个受保护文件保持正常 |

## UI参考

检查了[Codex Minibar](https://github.com/vertopolkaLF/codex-minibar)及其官网可见的明暗界面，以及[CodexBar](https://codexbar.app/)的用量分组示例。借鉴清楚的信息层级、对齐和稳定对比度，在现有绘制框架内实现两套可选面板；没有复制其品牌图标、示例账户数据或更换技术栈。

work/themes-integration/theme-gallery.png展示旧清晰对比与两套新主题在模拟亮/暗背景上的实际绘制结果。图中额度和情报均为模拟，不是真实账户或新公告。真实窗口可见、位置和原生置顶/点穿/不抢焦点标志已核对；当前界面工具没有列出透明HUD窗口，未取得真实桌面截图，不能声称所有真实壁纸及多显示器DPI视觉验收完成。

## 测试证据

- 核心/HUD240项通过，包含6主题、四状态、100%/125%/150%绘制、透明外边缘、颜色语义、配置兼容。
- 云端/采集/翻译226项本地通过；部署前服务器同样226项通过。
- 通知136项、游戏/心跳56项、通知内容34项、存储14项、云端客户端22项通过；均用模拟发送器或模拟HTTP服务。
- 合计728项检查；不把不同环境复跑同一测试再重复计数。Claw模块早期50项子集已包含在226项中。
- ZIP文件白名单检查14个文件，未发现私密数据/源码/凭据扩展名，许可证声明和说明齐全。
- 本轮电话任务总数更新前后均为5，待拨0；没有真实电话测试，没有新增电话任务。

## 当前错误和未完成项

1. 交付时ClawBot状态为needs_message；用户发新消息后恢复ready，随后单次文字测试由用户确认“已收到测试文字”，本次实际收信已验证。平台原始回执仍为unknown/protocol，单独保留用户确认。历史泛化错误clawbot仍保留；未来会话到期或每次送达仍需分别判断。
2. 本机长时间通知停滞的底层原因仍未完全定位。此次短时额度/心跳刷新正常，不代表长时间运行已经稳定。
3. X公开采集仍不是全量订阅，回复缺失、来源延迟和平台最终送达均有边界；下一次真实预告电话尚需手机验证。
4. 真实桌面复杂壁纸、多显示器和不同DPI的人工视觉检查仍待确认；预览图不作真实截图证据。

日志摘录（原始日志UTC；此处注明北京时间）：

```text
10月28日08:03:56 watch-clawbot-status state=needs_message error=clawbot
10月28日08:03:56 watch-heartbeat-confirmed
```

原始安全摘录：work/themes-integration/native-final.json。服务端历史ClawBot失败、测试结果、安装日志和交付检查位于同目录。没有打印Token、原始平台响应或私钥。

上一轮外观设置的脚本替换失败没有复现在本次正常同卷原子保存中，本轮AtomicSettingsSave=true。此前空备份路径/跨盘备份的调用与软件本身的长期停滞不能直接等同。

## 交付位置

artifacts/releases/0.1.4.16-watch-preview/：

- CodexQuotaGuard-Setup-0.1.4.16-watch-preview.exe
- CodexQuotaGuard-Portable-0.1.4.16-watch-preview.zip
- SHA256-0.1.4.16-watch-preview.txt

进入软件：开始菜单“Codex 额度哨兵”；已启动时右下角托盘→设置。外观页选择主题、强度、缩放和位置，消息提醒页查看ClawBot的具体原因。

## 修改与备份

UI：GuardCore.cs、HudAppearance.cs、HudAppearancePanel.cs、StarHud.cs、AssemblyInfo.cs及HudTests.cs。

ClawBot：clawbot-bridge.mjs、watch-service.mjs、CloudWatchClient.cs、ClawBotNotificationTransport.cs、NotificationModels.cs及对应模拟测试。watch-http.mjs只更新修订与能力，deploy-tibo-relay.ps1增加桥接文件部署。

交付：package-watch-preview.ps1、QuotaGuard.iss和PREVIEW_0.1.4.16_USER_GUIDE.md。额度读取、TIBO判读、电话预算、历史数据库、授权及原站业务代码未更改。

- 主备份：work/backups/themes-integration-20261028-022644，含修改前UI/部署文件、升级前完整本机userData和installed目录。
- Claw备份：work/backups/claw-diagnostics-20261028-022710。
- 打包脚本备份：work/backups/preview-packaging-20261028-022652。
- 云端备份：/var/backups/codex-quota-watch/20261028-080208-relay。

回滚时正常退出本机程序，恢复备份installed中的程序文件及需要恢复的外观设置，再启动。保留当前授权、历史、通知去重和电话预算。云端只恢复备份service代码并重启独立通知服务，不用旧数据库覆盖新通知记录。
