# TIBO 重置上下文与预警修正 · 0.1.4.11

## 已确认的消息

- 原帖：https://x.com/thsottiaux/status/2113162277688070445 ，TIBO说“it’s reset day today”。后续回复 https://x.com/thsottiaux/status/2113162413008884099 ：“Lands tomorrow before 10am PST.”。这是重置预告，尚非完成或本账户到账证明。
- 匿名公开页面含明确的回复关系；云端读取该关系，并分别从官方oEmbed核对两个原帖的作者和正文，不以页面上两个帖相邻作为关联依据。不上传用户X登录凭据。
- 预告最晚时间范围为北京时间10月23日01:00～02:00；范围保留PST/PDT用词歧义，不能当成确定到账时间，也不采用第三方估计作为官方精确时刻。

## 原因和修复

- 旧显示只保留最新单句，未携带上文；旧预警识别Landing而未识别Lands，造成该条未进入核验。现已补上严格的官方回复关系证明、上文、作者核验，并同时处理最新动态和追踪站候选公告。
- 标红改为“已核验、仍有效的额度重置预告”，与显示语言无关。普通额度说明、额度卡、已完成、过期或未核验消息不标红，也不因此打电话。主额度状态颜色不改。
- HUD下方对有效预告显示“已核验重置预告，请查看并安排现有任务”；不继续显示正常使用建议，也不要求为了重置烧额度。
- 修复延迟核验的漏报：公告在6小时内、独立核验的预告期限仍在未来时，允许首次核验后补发一次预警；电话任务最多保留30分钟且不跨过最早截止时刻。首次部署不补历史，公告ID去重、重启去重和原有费用/次数/冷却保护保留。
- 可信度从未核验升级为已核验时，文字通知只补一次核验更新；后续轮询不重复发。

## 验证与运行

- 161项核心/HUD、26项原TIBO、136项通知、117项服务器/来源检查通过。覆盖孤立回复不预警、错误作者/无关系不预警、额度卡不打、PST期限范围、延迟核验、过期取消和两通去重等。
- 已更新独立watch服务与Cloudflare采集器，本机安装0.1.4.11并保持单进程。实际缓存已包含上文及已核验预告；5项配置/授权/凭据哈希保留。原额度读取、业务主站、激活API和支付不改，6项服务器受保护文件哈希保持。
- 本轮没有付费“测试”电话。此次真实、仍有效的TIBO预告按用户已开启的原设置产生两通实际预警：北京时间15:59:14.519、16:00:44.528，PushPlus均返回accepted，间隔90秒。用户随后明确确认“收到两通”，本次手机来电送达已验证；接听及实际计费以手机记录和平台账单为准。
- PushPlus微信请求已受理；ClawBot文字通道此次失败（clawbot），未宣称双路送达。未取得真实桌面截图，不宣称视觉验收通过。

## 文件与回滚

- 客户端：TiboPostFeed.cs、TiboHudSummary.cs、GuardCore.cs、GuardApp.cs、TiboIntelligenceService.cs、StarHud.cs、版本/打包脚本、HudTests.cs。服务器：tibo-relay-source.mjs、cloud-alerts.mjs、watch-http.mjs。采集器：tibo-latest.mjs、tibo-relay.mjs，以及对应测试。
- 包仍为artifacts/CodexQuotaGuard-Setup-0.1.4-watch-preview.exe和对应ZIP，内含0.1.4.11；SHA256见artifacts/WATCH_PREVIEW_SHA256.txt。没有替换网站公开下载。
- 源码/旧包备份见work/tibo-context-backup.txt；用户数据备份work/backups/tibo-context-user-20261022-155943/userData。退出软件后运行备份0.1.4.10安装器，保留授权和通知记录。
- 服务备份：/var/backups/codex-quota-watch/20261022-155754-relay/service。仅停止独立watch服务、恢复备份程序并重启，保留当前数据库与密钥，避免重复拨号。Cloudflare可在Worker版本历史回退；无需改域名、Nginx或激活数据库。
