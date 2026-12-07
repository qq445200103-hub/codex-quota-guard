$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
New-Item -ItemType Directory -Path work -Force | Out-Null
$sources=@(Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:GameWatchTests /out:work\GameWatchTests.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Security.dll /reference:System.Management.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll /reference:lib\BouncyCastle.Cryptography.dll $sources tests\GameWatchTests.cs
if($LASTEXITCODE -ne 0){throw 'Game/watch test build failed'}
Copy-Item -LiteralPath lib\BouncyCastle.Cryptography.dll -Destination work -Force
& .\work\GameWatchTests.exe
if($LASTEXITCODE -ne 0){throw 'Game/watch client tests failed'}
node --test private/watch/watch.test.mjs
if($LASTEXITCODE -ne 0){throw 'Watch server tests failed'}
