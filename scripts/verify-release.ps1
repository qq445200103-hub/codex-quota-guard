$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$stagePath=Join-Path $projectRoot 'artifacts\public\CodexQuotaGuard-0.1.3'
$expected=@('CodexQuotaGuard.exe','CodexQuotaGuard.exe.config','BouncyCastle.Cryptography.dll','LICENSE','README.md','THIRD_PARTY_NOTICES.md','docs\INSTALL_0.1.3.md','docs\LICENSE_0.1.3.md','licenses\BouncyCastle.LICENSE.md','licenses\codex-usage-monitor.LICENSE','licenses\windowscodexmonitor.LICENSE','licenses\Win-CodexBar.LICENSE')
$actual=@(Get-ChildItem -LiteralPath $stagePath -File -Recurse | ForEach-Object {$_.FullName.Substring($stagePath.Length+1)})
if(Compare-Object ($expected | Sort-Object) ($actual | Sort-Object)){throw 'Unexpected public package files'}
if((Get-FileHash -LiteralPath "$stagePath\BouncyCastle.Cryptography.dll").Hash -ne '4F96977E9C67334742C683410B3A361258219F0D3084A5E0BC10FBA96CF23A0D'){throw 'Verification library checksum mismatch'}
$source=Get-Content -LiteralPath "$projectRoot\src\LicenseCore.cs" -Raw
if($source -match 'Ed25519PrivateKeyParameters|PRIVATE KEY|AuthorVault|adminToken|server-secrets'){throw 'Private server material in public client source'}
$baseline=Get-Content -LiteralPath "$projectRoot\work\0.1.3-protected-hashes.json" -Raw | ConvertFrom-Json
foreach($item in $baseline){if((Get-FileHash -LiteralPath $item.Path).Hash -ne $item.Hash){throw 'Protected HUD/business source changed'}}
$backup=Get-Content -LiteralPath "$projectRoot\work\0.1.3-backup-path.txt" -Raw
$before=Get-Content -LiteralPath (Join-Path $backup.Trim() 'src\GuardApp.cs') -Raw
$after=Get-Content -LiteralPath "$projectRoot\src\GuardApp.cs" -Raw
if($before.Substring($before.IndexOf('    internal sealed class GuardContext')) -cne $after.Substring($after.IndexOf('    internal sealed class GuardContext'))){throw 'GuardContext changed'}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive=[IO.Compression.ZipFile]::OpenRead((Join-Path $projectRoot 'artifacts\CodexQuotaGuard-Portable-0.1.3.zip'))
try{$entries=@($archive.Entries|Where-Object Length -gt 0|ForEach-Object {$_.FullName.Replace('/','\')});if(Compare-Object ($expected|Sort-Object) ($entries|Sort-Object)){throw 'Unexpected portable archive entries'}}finally{$archive.Dispose()}
$health=Invoke-RestMethod -Uri 'https://example.com/quota-guard/health' -TimeoutSec 15
if(!$health.ok -or $health.version -ne '0.1.3'){throw 'Online API not healthy'}
Write-Output 'PASS exact public allowlist, crypto DLL hash, no private client material, 9 unchanged sources, unchanged GuardContext, portable manifest, HTTPS 0.1.3 health'
