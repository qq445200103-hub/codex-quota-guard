# 实现报告 · 0.1.0

- 做了什么：中文星空透明 HUD；右上角、置顶、点穿、不抢焦点；60秒额度读取和推送、失败重连；绿黄红灰状态；30天本地历史；绝对/个人基线/预计耗尽检测；任务检查建议与通知冷却；官方重置卡数量；TIBO 双来源、规则分类、历史关注窗口、缓存、冲突和到账验证；托盘设置、显示/隐藏、开机启动、历史和来源查看。没有兑换重置、推理调用、自动中断或杀进程。
- 借用方案：D1NOOO/codex-usage-monitor 的 WinForms、app-server 通信/解析/查找与脱敏日志；abhuri/windowscodexmonitor 的日志尾和状态规则；Win-CodexBar 仅参考悬浮层与缓存架构。MIT 原文和 attribution 随包保留。
- 文件位置：./workspace/CodexQuotaGuard；参考在 _references；程序在 artifacts\CodexQuotaGuard；数据在 %LOCALAPPDATA%\CodexQuotaGuard。
- 启动：双击 CodexQuotaGuard.exe；程序已在本机启动。设置入口为系统托盘，可能在隐藏图标区。开机启动默认关闭，可从托盘开启。
- 关闭：托盘“退出”，或 CodexQuotaGuard.exe --exit。只关闭哨兵及其独立读取通道，保留用户的 Codex 工作。
- 测试结果：编译成功；48项离线自动断言通过（含指定时间 fixture、来源冲突、断网缓存、状态优先级、消耗、任务建议、自然重置排除和到账验证）；真实额度两次查询使用同一个子进程，5小时/周额度/重置卡均取得（最后冒烟测试77%/94%/2）；两个公共来源读取成功；Windows 实测透明分层/置顶/点穿/右上角/不抢焦点通过。HUD进程约64～66MB；10秒采样消耗CPU时间约0.016秒。
- 目前还缺什么：OpenTheRank 的确切网址未获提供，当前用 Codex Resets 做第二来源；多屏和不同DPI已有实现，但本机仅完成当前屏幕实测；真实重置到账尚无完整前后观察，现以历史 fixture 验证；进展只是事件代理，多任务消耗属于账户合计；未做签名安装器和自动更新。
- 下一步：取得 OpenTheRank 网址；收集正常使用的基线、验证一次真实到账；在不同DPI/多屏测试。IActiveTurnController 仅预留接口，AutoInterrupt 强制关闭，待可靠确认官方 active turn 后再研究第二阶段。
