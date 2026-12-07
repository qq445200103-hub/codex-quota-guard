# TIBO 预告显示北京时间 · 0.1.4.12

- 原HUD保留“明天上午10点（PST）”，用户容易把美国时间当成北京时间。中文HUD改为“额度重置预告 · 北京时间10/23 01:00–02:00前（最晚上限，非到账点）”。日期和范围从现有已核验UTC证据换算，不写死公告日期、不重新推测时区，不受VPN地区影响。
- 根据原帖发出时的美国西海岸日期，PDT上午10点对应北京时间10月23日01:00；严格按原文PST则为02:00。原文用词有一小时歧义，因此保留范围；“before”指最晚上限，允许提前，不能当作一定在01:00～02:00期间到账。
- 原文模式仍保留英文原句；“查看TIBO来源”增加北京时间上限解释，同时保留UTC证据及原文。5小时/周额度的个人自然刷新时间继续独立显示。
- 修改：TiboHudSummary.cs、TiboPostFeed.cs、版本、打包脚本及HudTests.cs。只改显示，不改额度读取、HUD绘制、服务器、重置判断或电话调度。没有新付费调用。
- 验证：167项核心/HUD、26项原TIBO、136项通知检查通过；覆盖固定北京时间、跨日/跨年、明确单点不伪造范围、无效时间不展示、证据不被格式化修改。实际安装0.1.4.12，单进程，5项配置/授权/凭据哈希保留；实际客户端缓存产生上述北京时间摘要，ResetUrgent=true。未取得新的实际桌面截图，不宣称视觉验收通过。
- 安装版和便携包沿用artifacts内watch-preview文件名，内含0.1.4.12；校验值见artifacts/WATCH_PREVIEW_SHA256.txt。未替换网站公开下载。
- 备份/回滚：work/tibo-beijing-time-backup.txt指向旧源码、旧包和旧安装目录；用户数据备份work/backups/tibo-beijing-time-user-20261022-204322/userData。正常退出后运行备份中的0.1.4.11安装器，保留当前用户数据、授权和电话去重记录。
- 核对依据：https://www.nist.gov/pml/time-and-frequency-division/local-time-faqs （PST UTC−8 / PDT UTC−7）；https://www.nist.gov/pml/time-and-frequency-division/popular-links/daylight-saving-time-dst （2026夏令时3月8日至11月1日）。未声称TIBO已确认采用PDT措辞。
