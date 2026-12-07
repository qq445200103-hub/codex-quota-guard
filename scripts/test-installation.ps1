$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
$installPath=Join-Path $env:LOCALAPPDATA 'Programs\CodexQuotaGuard'
$dataPath=Join-Path $env:LOCALAPPDATA 'CodexQuotaGuard'
$licensePath=Join-Path $dataPath 'license.bin'
$settingsPath=Join-Path $dataPath 'settings.json'
$licenseHash=(Get-FileHash -LiteralPath $licensePath).Hash
$settingsHash=if(Test-Path -LiteralPath $settingsPath){(Get-FileHash -LiteralPath $settingsPath).Hash}else{''}
$setupPath=Join-Path $projectRoot 'artifacts\CodexQuotaGuard-Setup-0.1.3.exe'
function Install-TestPackage {
 $process=Start-Process -FilePath $setupPath -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-' -WindowStyle Hidden -PassThru -Wait
 if($process.ExitCode -ne 0){throw 'Installer failed'}
}
function Stop-TestGuard {
 param([Diagnostics.Process]$Process,[string]$Exe)
 $stop=Start-Process -FilePath $Exe -ArgumentList '--exit' -WindowStyle Hidden -PassThru -Wait
 if(!$Process.WaitForExit(8000)){throw 'Graceful exit failed'}
}
function Check-Unactivated {
 param([string]$Exe)
 $savedPath=Join-Path $projectRoot 'work\installation-license-preserve.bin'
 if(Test-Path -LiteralPath $savedPath){throw 'Preserved license file already exists'}
 Move-Item -LiteralPath $licensePath -Destination $savedPath
 try{
  $process=Start-Process -FilePath $Exe -PassThru
  Start-Sleep -Seconds 2
  $process.Refresh()
  if($process.HasExited -or $process.MainWindowTitle -notlike '*激活*'){throw 'Missing license did not show activation gate'}
  Write-Output 'PASS missing license shows activation gate'
  Stop-TestGuard -Process $process -Exe $Exe
 }finally{Move-Item -LiteralPath $savedPath -Destination $licensePath -Force}
}
Install-TestPackage
$installedExe=Join-Path $installPath 'CodexQuotaGuard.exe'
if(!(Test-Path -LiteralPath $installedExe)){throw 'Installed EXE missing'}
$linkPath=Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\Codex 额度哨兵\Codex 额度哨兵.lnk'
if(!(Test-Path -LiteralPath $linkPath)){throw 'Start menu entry missing'}
Write-Output 'PASS per-user installer and Chinese start menu'
Check-Unactivated $installedExe
$portablePath=Join-Path $projectRoot 'work\portable-0.1.3-test'
Expand-Archive -LiteralPath 'artifacts\CodexQuotaGuard-Portable-0.1.3.zip' -DestinationPath $portablePath -Force
$portableExe=Join-Path $portablePath 'CodexQuotaGuard.exe'
Check-Unactivated $portableExe
$process=Start-Process -FilePath $portableExe -PassThru
Start-Sleep -Seconds 2
if($process.HasExited){throw 'Activated portable launch failed'}
$duplicate=Start-Process -FilePath $installedExe -PassThru
if(!$duplicate.WaitForExit(4000)){throw 'Duplicate process was allowed'}
Write-Output 'PASS activated portable launches; installed duplicate exits'
Stop-TestGuard -Process $process -Exe $portableExe
$process=Start-Process -FilePath $installedExe -PassThru
Start-Sleep -Seconds 2
Install-TestPackage
if(!$process.WaitForExit(4000)){throw 'Upgrade did not stop old process'}
Write-Output 'PASS upgrade gracefully stops running guard'
$uninstall=Start-Process -FilePath (Join-Path $installPath 'unins000.exe') -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -WindowStyle Hidden -PassThru -Wait
if($uninstall.ExitCode -ne 0){throw 'Uninstall failed'}
if((Get-FileHash -LiteralPath $licensePath).Hash -ne $licenseHash){throw 'Uninstall changed license'}
Install-TestPackage
if((Get-FileHash -LiteralPath $licensePath).Hash -ne $licenseHash){throw 'Reinstall changed license'}
if($settingsHash -and (Get-FileHash -LiteralPath $settingsPath).Hash -ne $settingsHash){throw 'Installation changed old settings'}
Write-Output 'PASS uninstall/reinstall preserves authorization and settings byte-for-byte'
$process=Start-Process -FilePath $installedExe -PassThru
Start-Sleep -Seconds 2
if($process.HasExited){throw 'Installed launch failed'}
Write-Output 'PASS installed program started after reinstall'
