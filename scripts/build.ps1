param([switch]$Package,[string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$outPath = Join-Path $projectRoot 'artifacts\CodexQuotaGuard'
if($OutputDirectory){$outPath=[IO.Path]::GetFullPath($OutputDirectory)}
New-Item -ItemType Directory -Path $outPath -Force | Out-Null
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
& $compilerPath /nologo /target:winexe /main:CodexRateMonitorNative.GuardProgram /optimize+ /platform:x64 /out:"$outPath\CodexQuotaGuard.exe" /win32icon:"$projectRoot\assets\app.ico" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Security.dll /reference:System.Management.dll /reference:"$projectRoot\lib\BouncyCastle.Cryptography.dll" $sources
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
Copy-Item -LiteralPath (Join-Path $projectRoot 'src\CodexQuotaGuard.exe.config') -Destination $outPath -Force
Copy-Item -LiteralPath (Join-Path $projectRoot 'lib\BouncyCastle.Cryptography.dll') -Destination $outPath -Force
Write-Output "Built: $outPath\CodexQuotaGuard.exe"
if ($Package) {
    & (Join-Path $PSScriptRoot 'package-release.ps1')
}
