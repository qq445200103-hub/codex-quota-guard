param([string]$OutputDirectory)
$ErrorActionPreference='Stop'
$projectRoot=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outputPath=if($OutputDirectory){[IO.Path]::GetFullPath($OutputDirectory)}else{Join-Path $projectRoot 'artifacts\private\作者激活码管理工具'}
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /main:AuthorProgram /platform:x64 /optimize+ /out:"$outputPath\CodexQuotaGuard-Author.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Security.dll /reference:System.Net.Http.dll /reference:System.Web.Extensions.dll "$projectRoot\private\author\AuthorManager.cs"
if ($LASTEXITCODE -ne 0) { throw 'Author tool build failed' }
Copy-Item -LiteralPath "$projectRoot\src\CodexQuotaGuard.exe.config" -Destination "$outputPath\CodexQuotaGuard-Author.exe.config" -Force
