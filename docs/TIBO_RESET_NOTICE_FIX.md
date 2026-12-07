# 2026-10-18 重置预告漏报修正

个人测试版已升级并启动0.1.4.6；网站正式0.1.3下载及云端服务未改。

## 原因

- 公开API的scheduled项已经收录“Landing sometime today by EOD PST”，发布时间北京时间00:21:13，reset_type为regular；旧关键词未识别landing，归为弱信号，通知适配器过滤后没有TIBO通知事件。
- 可信官方公告来源仍未配置。原帖本轮访问返回403，不能把整理站转述或其scheduled_for推算提升为官方验证；电话规则因此不成立。官方预告自动电话能力尚未完成。
- 云端ClawBot目前显示needs_message，需要用户主动发一句话续会话；不是重新填写Token。

## 已修复、已验证

- 识别有重置上下文的肯定landing预告及done-and-dusted完成表述；未知上下文、疑问、否定、缺原帖和重置卡仍分别处理。
- HUD数据改为“重置预告／第三方转述·时刻待核验”，不改绘制结构、主题、颜色或额度状态机。
- 来源估算截止时间与官方明确时间分开，前者只用于有限通知有效期；不生成官方倒计时，不推定套餐范围，不触发付费电话。
- 22项新增回归；原客户端402项和服务器64项通过，共488项。模拟去重和双文字通道，无真实电话测试。
- 02:05左右本次预告已补报：PushPlus受理1次，手机送达待确认；ClawBot因待续会话拒绝1次，尚未补发，不宣称已送达。电话历史1→1。
- 02:07实测额度快照年龄9.4秒、心跳年龄3.4秒，云端已确认保护；原设置、永久授权、DPAPI凭据保持哈希一致，单实例运行。
- 五个保护源码（额度入口、上游读取、HUD绘制、授权、原设置）哈希未改。公开包13文件，未包含源码、Token、私钥或数据库。

## 待用户验证与仍有风险

- 手机是否收到本次标注“第三方情报、未独立核实”的预告；ClawBot发一句“恢复额度提醒”后还需核验会话及补发。
- 可信官方源、TIBO真实电话、真实全局重置、本账户受影响情况均未验收。不能声称今天15:00或16:00必定重置。
- 旧进程的缓存/通知JSON文件曾停更，历史采集仍在继续；升级重启后恢复写入。旧进程停更的具体原因未确定，需继续观察，不能把本次分类修正等同于已解决所有持久化故障。
- 新HUD文案通过数据/布局回归；未取得新版实机截图，不宣称人工视觉验收。

## 文件与备份

- 修改：`src/TiboIntelligenceService.cs`、`src/NotificationAnnouncements.cs`、`src/AssemblyInfo.cs`、`scripts/package-watch-preview.ps1`、`docs/WATCHDOG_USER_GUIDE.md`。
- 新增：`tests/TiboResetNoticeTests.cs`、`scripts/test-tibo-reset-notices.ps1`，本报告。作者临时安装/审计脚本仅在work，不进入公开包。
- 源码/旧安装包：`work/backups/tibo-notice-fix-20261018-015952`；本机配置/许可/状态：`work/backups/tibo-notice-user-20261018-020509`。回滚只换程序，不用旧state.json覆盖最新费用和历史；保持当前通知开关。
- 安装包：`artifacts/CodexQuotaGuard-Setup-0.1.4-watch-preview.exe`，SHA-256 `6C4BFD9F1DAA82C94DDF071E862D4E18CC72D4762AD81940DB907E0F5E72CB5E`。
- 便携包：`artifacts/CodexQuotaGuard-Portable-0.1.4-watch-preview.zip`，SHA-256 `E4B575AAA4564F863B3F73237AB2D9D03D7C4C09DE0736E53DF5808AAD0C9EB6`。

证据：`work/tibo-notice-fix-regression.txt`、`work/tibo-notice-install-audit.json`、`work/tibo-notice-final-audit.json`及`work/tibo-fix-*.txt`；公开源快照`work/tibo-reset-investigation-feed-20261018.json`。
