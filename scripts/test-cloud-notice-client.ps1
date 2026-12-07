$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
$sources=@(Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName)
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:CloudNoticeClientTests /out:work\CloudNoticeClientTests.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Security.dll /reference:System.Management.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll /reference:lib\BouncyCastle.Cryptography.dll $sources tests\CloudNoticeClientTests.cs
if($LASTEXITCODE -ne 0){throw 'Cloud client regression compile failed'}
Copy-Item -LiteralPath lib\BouncyCastle.Cryptography.dll -Destination work -Force
& .\work\CloudNoticeClientTests.exe
if($LASTEXITCODE -ne 0){throw 'Cloud client regression tests failed'}
