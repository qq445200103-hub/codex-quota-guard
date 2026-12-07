# 支付宝 5 元激活码联调记录

更新：2026-10-11。当前为已部署、关闭销售的预览；没有进行真实付款或退款。

## 已完成

- 购买页：https://example.com/quota-guard/buy/ 。显示“购买尚未开放”，购买按钮禁用；原下载首页保留。
- 固定人民币 5.00 元、随机订单号、支付宝电脑网站支付链接、RSA2 通知验签、订单/金额/AppID/商户校验、签名查询补查。
- SQLite 事务与唯一约束保证同一订单只发一个码；重复通知、并发查询重复返回原结果。
- 激活码加密保存；凭随机购买凭证恢复订单。订单号本身不能领取码；凭证遗失需作者人工核实付款记录。
- 客户端新增购买窗口、保存购买凭证、查询订单、付款确认后自动尝试绑定；原有激活码入口保留。
- 授权检查：首次、激活后 2/24/72 小时，此后每 72 小时；时间持久化，失败后重试。断网或服务错误继续使用，仅接受签名有效、绑定匹配的明确撤销结果。
- 原 HUD、TIBO、额度业务未修改；现有激活接口、作者后台与小茶灵路由保留。

## 编译与测试

- 原业务/HUD：125 项通过；原客户端授权：25 项通过；新增客户端购买/授权检查：26 项通过。
- 服务端：21 项通过，涵盖原激活、模拟支付、真实 RSA2 算法验签、篡改、金额/商户错误、重复通知、跨数据库连接并发发码、退款、限流、网络/服务故障及重定向拒绝。
- 支付宝网关由本地模拟器替代，测试禁止外网网关请求；没有消耗真实 Codex 额度。
- 已编译 `artifacts/PaymentPreview/CodexQuotaGuard.exe`，预览便携包 `artifacts/CodexQuotaGuard-PaymentPreview.zip`。
- 预览 ZIP SHA-256：`857D9BF18A87AEE28BC25309B623F7203349DD9F850D4109682C9D6E700C8116`。
- 公网健康检查 200、版本 0.1.3；购买配置返回 `salesEnabled:false`；创建订单返回销售关闭；服务正常运行，支付订单数量为 0。
- 浏览器查看了真实购买页与窄窗口；未验证实体手机、真实支付宝付款、真实退款或真实付款后的客户端自动绑定。
- 公开 EXE/ZIP 未替换。新支付授权类型为 `perpetual-refund-aware-v1`，旧客户端不接受；开放销售前必须发布并验证包含购买/撤销检查的新客户端安装版与便携版。

## 尚需核对

- 已找到并在本机验证应用 RSA2048 密钥对与支付宝公钥格式；未重新生成，也未上传服务器或放入安装包。
- 仍缺签约商户 seller_id/PID、应用主体与签约商户主体一致的确认、该 AppID 已配置对应应用公钥的确认。
- 用户提供的 AppID 为 `2021007107646112`；“开发中”为用户提供状态。开放平台当前要求登录，尚未独立核实审核状态。
- 登录支付宝开放平台后核对上述信息及电脑网站支付签约/应用审核。无需再寻找密钥文件，也不要把私钥粘贴到聊天。
- 正式配置参考 `private/server/payment-config.example.json`；真实配置放 `/var/lib/codex-quota-guard/payment-config.json`，权限 600，密钥文件同样限制权限。当前服务器没有该配置，也没有支付宝私钥。
- 三个开关 `appApproved`、`merchantVerified`、`salesEnabled` 只有完成对应核对后才可开启；本轮保持关闭。

## 首笔 5 元验收

1. 应用审核通过、商户和公钥核对完成，准备正式配置和新客户端；由作者明确确认开始真实收款验收。
2. 打开购买页或新客户端，保存购买凭证，由作者本人完成一次 5 元付款。
3. 确认服务器验签后订单变为已支付、只发一个码；刷新/恢复仍返回同一码，再验证本机绑定与第二设备拒绝。
4. 如需真实退款，另行取得作者确认并由作者在支付宝操作；检查服务器确认退款后，新客户端收到有效撤销结果停止监控。

## 退款边界与依赖风险

- 未实现自动发起真实退款。作者在支付宝处理退款，服务端通过可信通知触发签名交易查询，已付订单确认全额退款关闭后记录退款撤销。
- 部分退款不自动撤销；换机重置与退款记录独立，退款授权不能通过重置绑定恢复。
- 原版 v0.1.3 永久离线客户端不能远程撤销。新客户端断网仍可用，撤销需联网收到有效结果；不能阻止专业修改客户端或永久隔离网络。
- `npm audit` 仍报告官方 SDK 的间接依赖 urllib 存在 1 项高危重定向泄露通告。支付请求已绕过其 HTTP 实现，改用禁止重定向的原生 HTTPS fetch，并测试 302 拒绝；这属于调用路径缓解，不是上游依赖已修复。后续升级仍需复查。

## 部署与回滚

- 服务目录 `/opt/codex-quota-guard`，服务名 `codex-quota-guard`；页面 `/var/www/codex-quota-guard/buy/`。
- 仅在原 quota-guard 配置引入 `/etc/nginx/snippets/quota-guard-payments.conf`，新增精确支付/状态接口和购买页静态路由。
- 部署脚本 `scripts/deploy-payments-preview.ps1`：白名单上传、依赖安装、数据库在线备份、`nginx -t` 通过后重启并检查服务，再重载 Nginx。
- 功能部署前基线备份：`/var/backups/codex-quota-guard/payment-preview-20261011-005604`。
- 最近修正前备份：`/var/backups/codex-quota-guard/payment-preview-20261011-005815`。
- 回滚：从基线的 `service/.` 恢复服务目录，从基线 `quota-guard.conf` 恢复 `/etc/nginx/snippets/quota-guard.conf`；执行 `nginx -t`，成功后重载 Nginx 并重启服务，复核健康检查与旧激活接口。旧配置不再引用购买页路由。
- 回滚默认保留当前授权数据库；新增表不影响旧代码。备份含 SQLite 一致性副本，但产生新订单/授权后不能直接覆盖数据库，避免丢失记录。

## 修改范围

- 服务：`private/server/{alipay-provider,payments,service,main}.mjs`、支付 schema/config 示例及对应测试、依赖清单。
- 客户端：`CommerceClient.cs`、`LicenseWatchdog.cs`、`PurchaseWindow.cs`，以及 `LicenseCore.cs`、`FirstRunWindow.cs`、`GuardApp.cs` 的接入点。
- 网站：独立 `site/download/buy/`；部署片段、构建/测试/私有打包脚本；测试夹具与忽略规则。
- 本地改动前备份：`work/backups/alipay-20261010-214811/before.zip`。

参考：[支付宝官方 Node SDK](https://github.com/alipay/alipay-sdk-nodejs-all)、[urllib 安全通告](https://github.com/advisories/GHSA-hq3h-g68c-hp78)。
