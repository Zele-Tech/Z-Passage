# Optional developer diagnostics; no build or installer changes, no real PLC profiles.
param([ValidateSet('ARM64','x64')][string]$Architecture = 'ARM64', [switch]$Extended)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$rid = if ($Architecture -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$out = Join-Path $root "build/manager-$rid"
$exe = Join-Path $out 'Z-Passage.exe'
if (!(Test-Path -LiteralPath $exe)) { throw "Build the selected architecture first: $exe" }
$arg = if ($Extended) { '--test-manager-ui' } else { '--smoke-test-manager' }
$marker = if ($Extended) { 'PASS: Extended manager GUI diagnostics' } else { 'PASS: MainWindow visual tree loaded' }
Write-Host "Testing $Architecture : $arg (optional)"
$p = Start-Process -FilePath $exe -ArgumentList $arg -WorkingDirectory $out -PassThru
$startupLog = Join-Path $env:LOCALAPPDATA "Zele-Tech/Z-Passage/diagnostics/startup-$($p.Id).log"
try {
    if (-not $p.WaitForExit(60000)) { $p.Kill(); $p.WaitForExit(); throw 'GUI diagnostic timed out' }
    $p.Refresh()
    if ($p.ExitCode -ne 0) { throw "GUI diagnostic failed ($($p.ExitCode)); log: $startupLog" }
    if (!(Test-Path -LiteralPath $startupLog) -or !(Select-String -LiteralPath $startupLog -SimpleMatch $marker -Quiet)) { throw 'GUI diagnostic did not produce its success marker' }
    Write-Host $marker -ForegroundColor Green
} finally {
    if (Test-Path -LiteralPath $startupLog) { Get-Content -LiteralPath $startupLog | ForEach-Object { Write-Host $_ } }
    $p.Dispose()
}
