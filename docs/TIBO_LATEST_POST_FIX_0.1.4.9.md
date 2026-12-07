# 最新 TIBO 动态修正 · 0.1.4.9

- 原因：0.1.4.8 摘要仍取自重置追踪站，普通新推文不在该数据源内，因此错误显示旧重置消息。与当时是否挂后台无关。
- 修复：独立读取公开主页及最新主题的跟帖，以官方 oEmbed 再核对作者、原帖和发布时间；按发布时间选最新动态。HMAC、时间戳和持久化防重放保持，动态展示与重置/电话判断分开。
- 实测：云端定时任务于北京时间 2026-10-22 11:47:50 自动取得原帖 https://x.com/thsottiaux/status/2113029854417600834 。发布时间为 10月22日06:09:10，原文“Fully included in the Pro plan, doesn't draw on your weekly usage.”；本机新缓存已经取得相同原帖。
- HUD 显示发布时间和“Pro套餐已包含此功能，不消耗每周额度。”；有“额度”则标红，不改变主状态色或电话权限。每分钟拉取一次，失败或超过5分钟会提示延迟，不再用旧重置消息冒充最新动态。
- 验证：145项核心/HUD、26项原TIBO、136项通知、106项服务器/公开来源测试通过；真实HTTPS公开接口与本机缓存一致。安装0.1.4.9成功，单进程、心跳继续、5项配置/授权/凭据哈希保留。额度读取源文件和原服务器预警文件哈希未变；网站/激活/Nginx等6项受保护文件未变。没有真实付费测试。
- 范围：匿名公开页面可能限流、改版或不展示全部独立回复；不能保证覆盖TIBO所有X动态。界面来源窗口会显示范围、原文、发布时间及采集时间。未知英文保留简短原文，不猜测公告内容，不调用收费翻译模型。未取得真实桌面截屏，不宣称桌面视觉验收通过。
- 文件：新增`src/TiboPostFeed.cs`、`private/cloudflare/tibo-latest.mjs`及测试；增量修改`GuardApp.cs`、`TiboHudSummary.cs`、版本/打包脚本、`tibo-relay.mjs`、`tibo-relay-source.mjs`、`watch-http.mjs`及部署脚本/测试。原额度读取、HUD布局、授权和支付不改。
- 包：`artifacts/CodexQuotaGuard-Setup-0.1.4-watch-preview.exe`、对应便携ZIP，内含0.1.4.9；哈希见`artifacts/WATCH_PREVIEW_SHA256.txt`。未替换网站公开0.1.3包。
- 回滚：源码和旧安装包见`work/latest-tibo-posts-backup.txt`；用户数据备份`work/backups/latest-tibo-user-20261022-114842/userData`。正常退出后运行源码备份目录中的旧安装包，保留当前用户数据及通知记录。服务器备份`/var/backups/codex-quota-watch/20261022-114640-relay/service`；仅停止独立watch服务、恢复该目录文件并重启，保留当前数据库和密钥，不覆盖激活数据库。Cloudflare可在对应Worker版本历史回滚至上一版本；不需要改域名或Nginx。
