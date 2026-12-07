param(
 [string]$InnoCompiler=(Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
 [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')][string]$FileVersion='0.1.4.16',
 [string]$BinaryDirectory,
 [string]$OutputDirectory
)
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$version=$FileVersion+'-watch-preview'
$outputPath=if($OutputDirectory){[IO.Path]::GetFullPath($OutputDirectory)}else{Join-Path $projectRoot ('artifacts\releases\'+$version)}
if(!$outputPath.StartsWith($projectRoot+'\artifacts\',[StringComparison]::OrdinalIgnoreCase)){throw 'Preview output must stay inside this project artifacts directory'}
if(Test-Path -LiteralPath $outputPath){throw 'Preview output already exists; select a new output directory to preserve the previous package'}
$binaryPath=if($BinaryDirectory){[IO.Path]::GetFullPath($BinaryDirectory)}else{Join-Path $outputPath 'bin'}
$stagePath=Join-Path $outputPath ('CodexQuotaGuard-'+$version)
if(!(Test-Path -LiteralPath $InnoCompiler)){throw 'Inno Setup compiler not found'}
if($BinaryDirectory){
 if((Get-Item -LiteralPath (Join-Path $binaryPath 'CodexQuotaGuard.exe')).VersionInfo.FileVersion -ne $FileVersion){throw 'Unexpected watch preview version'}
}else{
 & (Join-Path $PSScriptRoot 'build.ps1') -OutputDirectory $binaryPath
}
if((Get-Item -LiteralPath (Join-Path $binaryPath 'CodexQuotaGuard.exe')).VersionInfo.FileVersion -ne $FileVersion){throw 'Unexpected watch preview version'}
New-Item -ItemType Directory -Path (Join-Path $stagePath 'docs') -Force | Out-Null
foreach($name in @('CodexQuotaGuard.exe','CodexQuotaGuard.exe.config','BouncyCastle.Cryptography.dll')){Copy-Item -LiteralPath (Join-Path $binaryPath $name) -Destination $stagePath}
foreach($name in @('LICENSE','THIRD_PARTY_NOTICES.md')){Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination $stagePath}
Copy-Item -LiteralPath (Join-Path $projectRoot 'licenses') -Destination $stagePath -Recurse
foreach($name in @('WATCHDOG_USER_GUIDE.md','NOTIFICATION_V1_USER_GUIDE.md','LICENSE_0.1.3.md','PREVIEW_0.1.4.16_USER_GUIDE.md')){Copy-Item -LiteralPath (Join-Path $projectRoot ('docs\'+$name)) -Destination (Join-Path $stagePath 'docs')}
Copy-Item -LiteralPath (Join-Path $projectRoot 'docs\PREVIEW_0.1.4.16_USER_GUIDE.md') -Destination (Join-Path $stagePath 'README.md')
if(Get-ChildItem -LiteralPath $stagePath -File -Recurse | Where-Object { $_.Extension -in @('.bin','.json','.jsonl','.pem','.key','.pfx','.env','.cs','.sqlite','.db','.mjs','.ps1') }){throw 'Unexpected private/source/data file in package'}
$zipPath=Join-Path $outputPath ('CodexQuotaGuard-Portable-'+$version+'.zip')
Compress-Archive -Path (Join-Path $stagePath '*') -DestinationPath $zipPath
& $InnoCompiler ('/DProjectRoot='+$projectRoot) ('/DAppVersion='+$version) ('/DAppFileVersion='+$FileVersion) ('/DStageDir='+$stagePath) ('/DPackageOutputDir='+$outputPath) (Join-Path $projectRoot 'installer\QuotaGuard.iss')
if($LASTEXITCODE -ne 0){throw 'Watch installer build failed'}
$setupPath=Join-Path $outputPath ('CodexQuotaGuard-Setup-'+$version+'.exe')
$hashes=foreach($file in @((Join-Path $binaryPath 'CodexQuotaGuard.exe'),$zipPath,$setupPath)){$hash=Get-FileHash -LiteralPath $file -Algorithm SHA256;$hash.Hash+'  '+[IO.Path]::GetFileName($file)}
$hashes | Set-Content -LiteralPath (Join-Path $outputPath ('SHA256-'+$version+'.txt')) -Encoding UTF8
$outputPath
$hashes
