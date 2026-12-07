$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
New-Item -ItemType Directory -Path 'work' -Force | Out-Null
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:exe /main:GuardTests /out:work\GuardTests.exe /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Security.dll /reference:System.Management.dll /reference:lib\BouncyCastle.Cryptography.dll $sources tests\GuardTests.cs tests\ValidationTests.cs tests\HudTests.cs
if ($LASTEXITCODE -ne 0) { throw 'Test build failed' }
Copy-Item -LiteralPath 'lib\BouncyCastle.Cryptography.dll' -Destination 'work' -Force
& .\work\GuardTests.exe
if ($LASTEXITCODE -ne 0) { throw 'Tests failed' }
