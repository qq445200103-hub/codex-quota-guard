param([string]$InnoCompiler=(Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'))
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outPath=Join-Path $projectRoot 'artifacts\CodexQuotaGuard'
$stagePath=Join-Path $projectRoot 'artifacts\public\CodexQuotaGuard-0.1.3'
if(Test-Path -LiteralPath $stagePath){
 $resolved=[IO.Path]::GetFullPath($stagePath)
 if(!$resolved.StartsWith($projectRoot+'\artifacts\public\',[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe staging path'}
 Remove-Item -LiteralPath $resolved -Recurse -Force
}
New-Item -ItemType Directory -Path "$stagePath\docs" -Force | Out-Null
foreach($name in @('CodexQuotaGuard.exe','CodexQuotaGuard.exe.config','BouncyCastle.Cryptography.dll')){Copy-Item -LiteralPath (Join-Path $outPath $name) -Destination $stagePath}
foreach($name in @('LICENSE','THIRD_PARTY_NOTICES.md')){Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination $stagePath}
Copy-Item -LiteralPath "$projectRoot\licenses" -Destination $stagePath -Recurse
foreach($name in @('INSTALL_0.1.3.md','LICENSE_0.1.3.md')){Copy-Item -LiteralPath "$projectRoot\docs\$name" -Destination "$stagePath\docs"}
Copy-Item -LiteralPath "$projectRoot\docs\INSTALL_0.1.3.md" -Destination "$stagePath\README.md"
Compress-Archive -Path "$stagePath\*" -DestinationPath "$projectRoot\artifacts\CodexQuotaGuard-Portable-0.1.3.zip" -Force
if(!(Test-Path -LiteralPath $InnoCompiler)){throw 'Install the official Inno Setup compiler or provide -InnoCompiler'}
& $InnoCompiler ('/DProjectRoot='+$projectRoot) "$projectRoot\installer\QuotaGuard.iss"
if($LASTEXITCODE -ne 0){throw 'Installer build failed'}
Write-Output 'Public packages created from the file allowlist; author files and user data excluded.'
