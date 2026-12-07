param([string]$InnoCompiler=(Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'))
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$version='0.1.4-notify-preview'
$binaryPath=Join-Path $projectRoot 'artifacts\NotificationPreview'
$stagePath=[IO.Path]::GetFullPath((Join-Path $projectRoot ('artifacts\public\CodexQuotaGuard-'+$version)))
if(!(Test-Path -LiteralPath $InnoCompiler)){throw 'Inno Setup compiler not found; use -InnoCompiler'}
& (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $binaryPath
if((Get-Item -LiteralPath (Join-Path $binaryPath 'CodexQuotaGuard.exe')).VersionInfo.FileVersion -ne '0.1.4.0'){throw 'Unexpected preview binary version'}
if(!$stagePath.StartsWith($projectRoot+'\artifacts\public\',[StringComparison]::OrdinalIgnoreCase) -or [IO.Path]::GetFileName($stagePath) -ne 'CodexQuotaGuard-0.1.4-notify-preview'){throw 'Unsafe preview staging path'}
if(Test-Path -LiteralPath $stagePath){Remove-Item -LiteralPath $stagePath -Recurse -Force}
New-Item -ItemType Directory -Path (Join-Path $stagePath 'docs') -Force | Out-Null
foreach($name in @('CodexQuotaGuard.exe','CodexQuotaGuard.exe.config','BouncyCastle.Cryptography.dll')){Copy-Item -LiteralPath (Join-Path $binaryPath $name) -Destination $stagePath}
foreach($name in @('LICENSE','THIRD_PARTY_NOTICES.md')){Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination $stagePath}
Copy-Item -LiteralPath (Join-Path $projectRoot 'licenses') -Destination $stagePath -Recurse
foreach($name in @('NOTIFICATION_V1_USER_GUIDE.md','LICENSE_0.1.3.md')){Copy-Item -LiteralPath (Join-Path $projectRoot ('docs\'+$name)) -Destination (Join-Path $stagePath 'docs')}
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\NOTIFICATION_V1_USER_GUIDE.md') -Destination (Join-Path $stagePath 'README.md')
# Only the public file allowlist above enters the packages. No data directory or source tree.
$allFiles=@(Get-ChildItem -LiteralPath $stagePath -File -Recurse)
if($allFiles | Where-Object {$_.Extension -in @('.bin','.json','.jsonl','.pem','.key','.pfx','.env','.cs','.sqlite','.db')}){throw 'Unexpected private/source/data file in public stage'}
$zipPath=Join-Path $projectRoot ('artifacts\CodexQuotaGuard-Portable-'+$version+'.zip')
Compress-Archive -Path (Join-Path $stagePath '*') -DestinationPath $zipPath -Force
& $InnoCompiler ('/DProjectRoot='+$projectRoot) ('/DAppVersion='+$version) '/DAppFileVersion=0.1.4.0' ('/DStageDir='+$stagePath) (Join-Path $projectRoot 'installer\QuotaGuard.iss')
if($LASTEXITCODE -ne 0){throw 'Preview installer build failed'}
$setupPath=Join-Path $projectRoot ('artifacts\CodexQuotaGuard-Setup-'+$version+'.exe')
$hashLines=foreach($file in @((Join-Path $binaryPath 'CodexQuotaGuard.exe'),$zipPath,$setupPath)){$hash=Get-FileHash -LiteralPath $file -Algorithm SHA256;$hash.Hash+'  '+[IO.Path]::GetFileName($file)}
$hashLines | Set-Content -LiteralPath (Join-Path $projectRoot 'artifacts\NOTIFICATION_PREVIEW_SHA256.txt') -Encoding UTF8
$hashLines
