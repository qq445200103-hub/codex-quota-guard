# ClawBot 云端连接验收

2026-10-16，北京时间。客户端仍为0.1.4.5；没有修改额度读取、HUD、TIBO采集、授权、支付或网站下载文件。

## 已验证

- 用户确认迁移后本人扫码；服务器仅为扫码本人保存加密凭据，不存聊天正文、不接入模型、不迁移旧AI聊天。
- 用户明确确认收到唯一一条“额度哨兵云端微信连接测试”，不是模拟官方公告。本轮没有真实电话请求。
- 22:46 ClawBot状态ready；本机和服务器的PushPlus/ClawBot开关均开启，云端已确认保护，心跳年龄约11秒，程序单实例。
- 本机原设置、许可与加密通知凭据保留，电话尝试记录1→1；服务器凭据0600且所有者为独立watch服务。
- 本轮新增5项协议边界测试，服务端43项全部通过；原461项覆盖基础未删。原激活服务仍0.1.3，HTTPS健康检查200，主站等6个保护文件哈希未变。

## 发现并修复

- 按腾讯官方协议，getUpdates允许省略ret；不能把这种响应直接当失败并丢弃可验证的本人会话。
- 发送回执字段不完整时可能已到手机：改为unknown、不自动重试、不清除有效会话；明确非零ret/errcode仍拒绝，-14进入会话失效保护。本次原始回执未保留，不能追溯断言具体返回字段。历史失败记录保留，用户送达确认单独记录。
- 作者一次性设置工具的Windows原子替换备份须在同盘，再复制到项目备份；修复跨盘失败，原设置已保留。一次性恢复已确认送达的本人会话时，补齐加密文件的服务账号所有权，最终状态已复核。

## 待真实验证与限制

- 尚未在双通道开启后制造断网/关机或真实游戏掉线；不因此宣称所有故障都能及时双重送达。
- 可信TIBO官方源仍未接通，当前不能承诺会自动收到真实官方预告电话。
- 微信会话会失效；失效时需本人主动发消息或重新扫码，PushPlus继续作为另一通道。云端只发通知，暂不回复AI对话。
- 新增服务端修正无需更换客户端安装包；没有更换网站0.1.3下载或开放新收费入口。

证据：`work/clawbot-final-validation.json`、`clawbot-enable-audit.json`、`clawbot-health-protected-audit.json`、`claw-send-receipt-tests.txt`、`claw-send-receipt-deployment.txt`。

备份：本机 `work/backups/clawbot-enable-20261016-224527`；源码 `work/backups/claw-sync-20261016-223649` 与 `claw-send-receipt-20261016-224342`；服务器 `/var/backups/codex-quota-watch/20261016-224408`。回退前先关闭ClawBot并保存，保留当前费用历史和授权，不能用旧state.json清空次数。

协议依据：[腾讯官方协议](https://github.com/Tencent/openclaw-weixin/blob/main/docs/protocol.md)、[官方同步实现](https://github.com/Tencent/openclaw-weixin/blob/main/src/monitor/monitor.ts)。
