# 0.1.3 激活服务部署说明（作者私有）

已复用现有腾讯云服务器和 example.com HTTPS，独立服务目录 /opt/codex-quota-guard；不修改小茶灵应用代码、数据库或其运行进程。

- 运行：现有 Node v24.18.0；Node 内置 HTTP/crypto/SQLite，无外部运行依赖。
- 进程：systemd codex-quota-guard，仅监听 localhost:3019；开机自动启动，异常退出自动恢复。
- HTTPS 入口：https://example.com/quota-guard/。Nginx 独立片段剥离此前缀；内部提供 POST /activate，GET /health。
- 数据/秘密：/var/lib/codex-quota-guard，目录 0700、文件 0600。server-secrets.json 中保存签名私钥、激活码哈希密钥和作者管理凭据。私钥在服务器生成，本轮未下载。
- 数据库：licenses.sqlite，SQLite WAL；schema.sql 创建授权、事件和持久限流表。激活码 HMAC-SHA256，设备仅存匿名哈希。
- 首次绑定：BEGIN IMMEDIATE 事务和条件更新；同码不同设备 409，同机恢复重新签发永久凭证。
- 限流：每来源 IP 30 次/分钟、2000 次/日，每码 10 次/分钟，全局 5000 次/分钟；Nginx 另限制请求，超限 429 或 Nginx 503。IP 只以加密派生哈希作为限流键；不保存原始 IP。代理覆写来源头，服务只接受本机连接。
- 管理：POST /admin/create、stats、list（1000 条分页）、query、sold、revoke、reset。均需 Bearer 管理凭据；人工修改需原因，保留审计。激活接口不写完整码日志，Nginx 此入口禁用访问日志。

维护命令：

```sh
sudo systemctl status codex-quota-guard
curl -fsS https://example.com/quota-guard/health
sudo journalctl -u codex-quota-guard --no-pager -n 30
```

本地发布：scripts/build.ps1 -Package；作者工具：scripts/build-author.ps1。部署脚本 scripts/deploy-activation.ps1 使用已有 SSH 密钥，上传文件白名单、备份原 Nginx/服务/停止后数据库，保留既有秘密并返回公钥。新公钥固定编译进客户端；升级部署不要重新生成私钥或哈希密钥。

重建服务器：使用受保护的旧秘密和数据库恢复。若改用新服务器，更新服务配置/域名/部署脚本，再发布固定相应公钥的客户端；不能随意替换签名密钥。部署脚本对应当前确认的现有环境，不适合直接对未知服务器执行。

回滚：在 /var/backups/codex-quota-guard/ 的对应时间目录恢复服务及 Nginx 配置，先 nginx -t 再 reload；保持当前授权数据，只有确认数据故障才停服务恢复数据库。该备份含私密数据，仅保留在服务器受保护目录；生产销售后需作者建立异地加密备份，不放公开仓库。

目前不需要新增服务器账号、域名或 Cloudflare 资料。当前长期 SSH 密钥可用，HTTPS 已有。若以后更换服务器或让另一位作者操作，才需安全提供对应权限。

技术依据：[Node SQLite](https://nodejs.org/download/release/v24.18.0/docs/api/sqlite.html)、[Node Ed25519](https://nodejs.org/api/crypto.html#cryptosignalgorithm-data-key-callback)。现用 Node 的 SQLite 接口处于 release candidate；固定现有运行时并已做本地及线上验证。
