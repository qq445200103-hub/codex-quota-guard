$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
& (Join-Path $PSScriptRoot 'build-author.ps1')
$stagePath=Join-Path $projectRoot ('work\private-package-'+[Guid]::NewGuid().ToString('N'))
foreach($name in @('private\server','private\author','src','scripts','docs','作者激活码管理工具')){New-Item -ItemType Directory -Path (Join-Path $stagePath $name) -Force | Out-Null}
foreach($name in @('service.mjs','main.mjs','init-secrets.mjs','schema.sql','payments.mjs','alipay-provider.mjs','payment-schema.sql','payment-config.example.json','package.json','package-lock.json','server.test.mjs','payments.test.mjs','alipay-provider.test.mjs','codex-quota-guard.service','quota-guard.nginx.conf')){Copy-Item -LiteralPath "$projectRoot\private\server\$name" -Destination "$stagePath\private\server"}
foreach($name in @('AuthorManager.cs','Bootstrap.cs')){Copy-Item -LiteralPath "$projectRoot\private\author\$name" -Destination "$stagePath\private\author"}
foreach($name in @('CodexQuotaGuard-Author.exe','CodexQuotaGuard-Author.exe.config')){Copy-Item -LiteralPath "$projectRoot\artifacts\private\作者激活码管理工具\$name" -Destination "$stagePath\作者激活码管理工具"}
Copy-Item -LiteralPath "$projectRoot\src\CodexQuotaGuard.exe.config" -Destination "$stagePath\src"
Copy-Item -LiteralPath "$projectRoot\LICENSE" -Destination $stagePath
foreach($name in @('deploy-activation.ps1','build-author.ps1')){Copy-Item -LiteralPath "$PSScriptRoot\$name" -Destination "$stagePath\scripts"}
foreach($name in @('AUTHOR_0.1.3.md','DEPLOYMENT_0.1.3.md','SECURITY_0.1.3.md','RELEASE_0.1.3.md')){Copy-Item -LiteralPath "$projectRoot\docs\$name" -Destination "$stagePath\docs"}
if(Get-ChildItem -LiteralPath $stagePath -File -Recurse | Where-Object {$_.Name -match '\.bin$|\.sqlite|\.pem$|\.key$|secrets\.json|bootstrap\.json|\.csv$'}){throw 'Unexpected secret/data file in private source package'}
& "$stagePath\scripts\build-author.ps1" -OutputDirectory "$projectRoot\work\private-rebuild-test"
npm ci --prefix "$stagePath\private\server" --ignore-scripts --no-audit --no-fund
if($LASTEXITCODE -ne 0){throw 'Packaged server dependency installation failed'}
node --test "$stagePath\private\server\server.test.mjs" "$stagePath\private\server\payments.test.mjs" "$stagePath\private\server\alipay-provider.test.mjs"
if($LASTEXITCODE -ne 0){throw 'Packaged server tests failed'}
Compress-Archive -Path "$stagePath\*" -DestinationPath "$projectRoot\artifacts\CodexQuotaGuard-Private-0.1.3.zip" -Force
Write-Output 'Private package created and independently rebuilt/tested; no credentials or issued codes included.'
