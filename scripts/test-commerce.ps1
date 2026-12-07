$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
node tests/license-fixtures.mjs work/license-fixtures.json
if($LASTEXITCODE -ne 0){throw 'Fixture generation failed'}
$sources=@(Get-ChildItem -LiteralPath 'src' -Filter '*.cs' | ForEach-Object FullName)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:CommerceTests /out:work\CommerceTests.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Security.dll /reference:System.Management.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll /reference:lib\BouncyCastle.Cryptography.dll $sources tests\CommerceTests.cs
if($LASTEXITCODE -ne 0){throw 'Commerce test build failed'}
Copy-Item -LiteralPath 'lib\BouncyCastle.Cryptography.dll' -Destination 'work' -Force
& .\work\CommerceTests.exe
if($LASTEXITCODE -ne 0){throw 'Commerce tests failed'}
node --test private/server/server.test.mjs private/server/payments.test.mjs private/server/alipay-provider.test.mjs
if($LASTEXITCODE -ne 0){throw 'Payment server tests failed'}
