param([string]$OutputFile)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = 'Program.cs', 'Dashboard.cs', 'PrivacyScreen.cs', 'SessionMonitor.cs', 'Unlock.cs', 'Recovery.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
if (-not $OutputFile) { $OutputFile = Join-Path $PSScriptRoot 'UUPrivacy.exe' }
$icon = Join-Path $PSScriptRoot 'privacy-lock.ico'
& $compiler /nologo /noconfig /optimize+ /target:winexe /platform:x64 /codepage:65001 /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "/win32icon:$icon" "/out:$OutputFile" @sources
if ($LASTEXITCODE -ne 0) { throw "Compiler returned $LASTEXITCODE." }
