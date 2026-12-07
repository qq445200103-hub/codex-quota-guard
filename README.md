# Codex Quota Guard

> 对应备选清单编号：**08**（Windows 轻量悬浮 HUD 额度监控与重置预告工具）

## 简介 / Overview
面向高频 AI 编码用户的 Windows C# / WinForms 桌面悬浮 HUD 原型：
- 实时读取本地额度变化、展示剩余比例与历史趋势；
- 区分个人自然刷新与全局重置预告，支持多主题悬浮窗与通知通道适配。

## 脱敏与构建说明
- 已彻底剔除私有调试目录 `private/`、Cloudflare `.wrangler/`、打包产物、第三方二进制 DLL 以及个人通知凭据。
- 第三方组件许可详见 `THIRD_PARTY_NOTICES.md` 与 `licenses/`；构建前请自行还原 `BouncyCastle.Cryptography` 等依赖。
