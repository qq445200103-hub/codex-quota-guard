# Third-party notices

- BouncyCastle.Cryptography 2.7.0 — https://www.bouncycastle.org/ — MIT, The Legion of the Bouncy Castle. Used only to verify Ed25519 license signatures on .NET Framework. Full license: licenses/BouncyCastle.LICENSE.md. DLL SHA-256: see docs/SECURITY_0.1.3.md.

Codex Quota Guard 0.1.0 uses the native .NET Framework/WinForms approach of:

- D1NOOO/codex-usage-monitor — https://github.com/D1NOOO/codex-usage-monitor — MIT, copyright (c) 2026 Codex Rate Monitor contributors. AppServerClient, native Codex resolution, DesktopAppProcess, quota models, DiagnosticLog, Localization.cs, and the icon were copied/adapted at commit 32e7c2ff4a010eed356d75ef4b5ebbb5f91ffbfd. Changes add official reset-count parsing, safe read/push normalization, request bounds, privacy redaction and graceful shutdown. Full license: licenses/codex-usage-monitor.LICENSE.
- abhuri/windowscodexmonitor — https://github.com/abhuri/windowscodexmonitor — MIT, copyright (c) 2026 A.Bhuri. Session tail parsing and watchdog classification are adapted in C# from commit b63d90e891f73a8c0e5adb53b1a290b98c66d8e9. Full license: licenses/windowscodexmonitor.LICENSE.
- nesszer/Win-CodexBar — https://github.com/nesszer/Win-CodexBar — MIT, copyright (c) 2025 Peter Steinberger. Architecture/UI reference only at commit 09b4a95ce9814fc9521747e3f7ace8739e53d5cb; no Rust/Tauri/React implementation copied. License retained for attribution: licenses/Win-CodexBar.LICENSE.

OpenAI protocol types were inspected, not compiled into the application. The small schema excerpts in _references/official-protocol retain generated comments and the upstream Apache 2.0 LICENSE.

Public intelligence is collected from Codex Resets (https://codex-resets.com/api/resets) and Codex Reset Radar (https://codex-reset.aiplanwatch.com/). Their linked @thsottiaux posts are public-source attribution, not an affiliation with OpenAI. The application contains no third-party tracker implementation and invokes no LLM. Duplicate trackers quoting the same original post are not independent official confirmations.
