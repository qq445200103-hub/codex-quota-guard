param([switch]$Enable,[string]$ServerHost='YOUR_SERVER_IP',[string]$ServerUser='ubuntu',[string]$SshKeyPath=(Join-Path $env:USERPROFILE '.ssh\xiaochaling_deploy_ed25519'))
$ErrorActionPreference='Stop'
$directory=Join-Path $env:LOCALAPPDATA 'CodexQuotaGuard\notifications'
$path=Join-Path $directory 'watch-cloud.bin'
if(Test-Path -LiteralPath $path){throw '本机已有配对凭据，拒绝重复创建；若需更换，先暂停并人工撤销旧监控绑定'}
$sshArgs=@('-i',$SshKeyPath,'-o','IdentitiesOnly=yes','-o','BatchMode=yes','-o','StrictHostKeyChecking=yes','-o','ConnectTimeout=12')
# Capture directly to memory. Do not print/store the raw remote pairing response.
$raw=& ssh @sshArgs ('{0}@{1}' -f $ServerUser,$ServerHost) 'sudo -u codex-quota-watch /opt/node-v24.18.0-linux-x64/bin/node --no-warnings /opt/codex-quota-watch/manage.mjs create'
if($LASTEXITCODE -ne 0){throw '云端配对失败，未保存凭据'}
try{$credential=($raw -join '') | ConvertFrom-Json -ErrorAction Stop}catch{throw '云端配对响应格式错误，未输出响应内容'}
if($credential.Id -notmatch '^[a-f0-9]{32}$' -or $credential.Secret -notmatch '^[a-f0-9]{64}$'){throw '云端配对结果无效，未输出内容'}
Add-Type -AssemblyName System.Security
$json=$credential | Select-Object Id,Secret | ConvertTo-Json -Compress
$bytes=[Text.Encoding]::UTF8.GetBytes($json)
$encrypted=[Security.Cryptography.ProtectedData]::Protect($bytes,[Text.Encoding]::UTF8.GetBytes('CodexQuotaGuard/commerce-v1'),[Security.Cryptography.DataProtectionScope]::CurrentUser)
New-Item -ItemType Directory -Path $directory -Force | Out-Null
$temporary=$path+'.'+[Guid]::NewGuid().ToString('N')+'.tmp'
[IO.File]::WriteAllBytes($temporary,$encrypted)
[IO.File]::Move($temporary,$path)
[Array]::Clear($bytes,0,$bytes.Length);$json=$null;$raw=$null;$credential=$null
if($Enable){
 $settingsPath=Join-Path $directory 'settings.json'
 $settings=Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
 if(!$settings.WechatEnabled){throw '配对已保存；微信尚未启用，未自动打开云端保护'}
 $settings | Add-Member -NotePropertyName GameWatchEnabled -NotePropertyValue $true -Force
 $settings | Add-Member -NotePropertyName CloudWatchEnabled -NotePropertyValue $true -Force
 $settings | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath $settingsPath -Encoding UTF8
}
Write-Output '本机专用云端配对凭据已用 Windows 当前用户加密保存；未显示秘密。'
