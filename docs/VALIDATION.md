# 验证记录

2026-10-08，Windows 本机，.NET Framework 系统编译器，无额外 SDK。

- `scripts/test.ps1`：48 项离线断言通过；fixture 不依赖实时网络。
- `scripts/smoke.ps1`：额外的真实 app-server 与 Windows 窗口验证。需要哨兵已启动、Codex 已登录；会访问公共 tracker，网络错误按降级处理。
- app-server：同一 PID 连续两次成功读取，实测两窗口和可用重置数。常驻程序每60秒再次读取，日志已观察到使用比例变化，未每次重启进程。
- TIBO：2 个公共来源，61 条归一化记录，无冲突。记录只是公共情报；同一原帖的转载不等于两次独立确认。
- Windows：原生窗口样式包含 LAYERED、TRANSPARENT、TOOLWINDOW、NOACTIVATE、TOPMOST；WindowFromPoint 落到下层窗口；实际工作区右上角；显示测试窗口前后 foreground HWND 一致。
- 性能：HUD进程约64MB；10秒采样CPU时间约0.016秒（约单核0.16%）。该数据不含独立 app-server；短时CPU抽样只代表本机当前负载。
- 退出：已验证 --exit 正常退出、可重新启动；应用代码无 Kill/taskkill、consume、turn/start、turn/interrupt 调用，也未读取认证文件。

源码编译与离线测试脚本随源码包提供。多屏/DPI切换、真实公共重置到账和长期内存行为待后续实测。
