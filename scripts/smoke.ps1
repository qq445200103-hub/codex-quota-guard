$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
Set-Location -LiteralPath $projectRoot
New-Item -ItemType Directory -Path 'work' -Force | Out-Null
$sources = @(Get-ChildItem -LiteralPath (Join-Path $projectRoot 'src') -Filter '*.cs' | ForEach-Object { $_.FullName })
$compilerPath = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
foreach($name in @('DesktopProbe','LiveProbe')) {
    & $compilerPath /nologo /target:exe /main:$name /out:"work\$name.exe" /reference:System.dll /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll /reference:System.Web.Extensions.dll /reference:System.Net.Http.dll /reference:System.Security.dll /reference:System.Management.dll /reference:lib\BouncyCastle.Cryptography.dll $sources "tests\$name.cs"
    if($LASTEXITCODE -ne 0) { throw "$name compilation failed" }
    Copy-Item -LiteralPath 'lib\BouncyCastle.Cryptography.dll' -Destination 'work' -Force
    & ".\work\$name.exe"
    if($LASTEXITCODE -ne 0) { throw "$name failed" }
}
