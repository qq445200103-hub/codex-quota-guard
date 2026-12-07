param([ValidateSet('Status','Start')][string]$Operation='Status',[switch]$AcknowledgeMigration,[switch]$ReplaceExisting)
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
if($Operation -eq 'Start' -and !$AcknowledgeMigration){throw '扫码可能替换旧本地ClawBot连接；云端当前只做通知，不自动迁移旧AI聊天。请确认后使用 AcknowledgeMigration。'}
$sources=@(Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:ClawPairingTool /out:work\ClawPairingTool.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Security.dll /reference:System.Management.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll /reference:lib\BouncyCastle.Cryptography.dll $sources tests\ClawPairingTool.cs
if($LASTEXITCODE -ne 0){throw 'ClawBot setup helper build failed'}
Copy-Item -LiteralPath lib\BouncyCastle.Cryptography.dll -Destination work -Force
$helperArgs=@();if($Operation -eq 'Start'){$helperArgs+='--begin';$helperArgs+='--acknowledge-migration'};if($ReplaceExisting){$helperArgs+='--replace-existing'}
& .\work\ClawPairingTool.exe @helperArgs
if($LASTEXITCODE -ne 0){throw 'ClawBot连接未完成；没有输出凭据。'}
