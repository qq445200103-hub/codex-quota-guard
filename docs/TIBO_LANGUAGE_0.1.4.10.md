# TIBO 显示语言 · 0.1.4.10

- 设置位置：托盘右键 → 设置 → 外观与原设置 → TIBO 情报语言，可选“中文 / 原文”。默认中文，切换立即预览，点击保存后保留；直接关闭则恢复原选择。旧配置自动使用中文，不更改其他配置。
- 截图中的真实原文“Lands tomorrow before 10am PST.”现显示“原帖预告明天上午10点前推出（PST）。”，保留原时区及预告措辞，不补成额度重置，也不据此触发电话。推文发布时间仍显示北京时间。
- 中文是本地摘要规则，没有接入新的翻译账号或付费服务；无法可靠概括的新句子提示“新动态暂无中文摘要，可在来源查看原文”。完整原文始终保存在“查看TIBO来源”；选择“原文”可在HUD显示原文节选。
- 修改：GuardCore.cs、HudAppearancePanel.cs、GuardApp.cs、TiboPostFeed.cs、TiboHudSummary.cs，以及版本、打包脚本和HUD测试。仅增加显示偏好和摘要格式。额度读取、HUD绘制、采集、服务器、授权、微信及电话规则不改。
- 验证：154项核心/HUD、26项原TIBO、136项通知测试通过，包括配置兼容/选择持久化/未保存撤销、原文不变、否定句、不捏造重置、时间边界和过期提示。实际缓存验证中文与原文输出正确。安装0.1.4.10成功，单进程，5项设置/授权/凭据哈希保留。无真实付费测试、无服务器修改。
- 绘制预览：work/tibo-language-settings-preview.png；是控件绘制图，不能作为实际桌面截图验收。原窗口工具未能取得透明HUD截图，不宣称已完成桌面视觉验收。
- 安装包和便携包：artifacts/CodexQuotaGuard-Setup-0.1.4-watch-preview.exe及对应ZIP，内含0.1.4.10；SHA256见artifacts/WATCH_PREVIEW_SHA256.txt。未替换网站公开下载。
- 回滚：源码、旧包及旧安装目录备份见work/tibo-language-backup.txt；完整用户数据备份work/backups/tibo-language-user-20261022-154018/userData。正常退出后运行备份中的0.1.4.9安装器，保留当前授权和通知历史。
