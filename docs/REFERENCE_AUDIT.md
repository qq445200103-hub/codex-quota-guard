# 参考审计

底座：D1NOOO/codex-usage-monitor，MIT，版本 0.2.2，提交 32e7c2ff4a010eed356d75ef4b5ebbb5f91ffbfd。

- 直接复用 src/CodexRateMonitor.cs 中 AppServerClient、NativeCodexResolver、DesktopAppProcess、DiagnosticLog、额度模型及 Localization.cs。保留初始化、stdin/stdout JSON、推送、generation 隔离、安装路径解析；原项目已用系统 .NET Framework 编译成功。
- 原 desktop overlay 是可交互卡片，不符合彻底点穿和透明背景；新增 WinForms 分层窗口，沿用 TOOLWINDOW、NOACTIVATE、Topmost 思路，不更换框架。
- 原重置卡读取使用私有接口：不带入业务程序；改从官方 rateLimitResetCredits.availableCount 读取，不兑换、不访问 token。
- abhuri/windowscodexmonitor（b63d90e891f73a8c0e5adb53b1a290b98c66d8e9）：借鉴 64KB 日志尾、完成/等待/活动事件及 90秒/600秒状态判断，新增监听避免反复遍历。
- nesszer/Win-CodexBar（09b4a95ce9814fc9521747e3f7ace8739e53d5cb）：只参考独立悬浮层、显示器工作区恢复、缓存与超时刷新分离；不复制多 Provider/Tauri 体系。
- 官方仅核对 app-server 文档和少量 v2 类型：窗口按 duration 识别；read 完整、push 稀疏；重置卡 null 是未知；未知字段保持兼容。未克隆官方仓库。

必须新增：中文星空 HUD、阈值配置、历史 JSONL、消耗与任务建议、TiboIntelligenceService、来源冲突/缓存/到账验证、离线 fixture 测试和打包。

MIT 原文保存在 licenses/；分发包含 LICENSE、THIRD_PARTY_NOTICES.md 和 licenses/。参考仓库隔离在 _references/，不纳入分发。复用文件注明来源和修改范围。

选择原因：现有原生 C# 数据路径已经可用，本机无需安装 SDK，改动集中且依赖轻；没有必须更换底座的技术障碍。
