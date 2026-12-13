# Package into a fresh local directory, independent of the project/Desktop.
param([Parameter(Mandatory=$true)][ValidateSet('ARM64','x64')][string]$Architecture,
      [Parameter(Mandatory=$true)][string]$ISCC,
      [Parameter(Mandatory=$true)][string]$Version,
      [Parameter(Mandatory=$true)][string]$Stamp)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version' }
$projectVersion = [version]$Version
$displayVersion = '{0}.{1:00}' -f $projectVersion.Major, $projectVersion.Minor
if ($projectVersion.Build -gt 0) { $displayVersion += ".$($projectVersion.Build)" }
$out = Join-Path $root 'installer_output'
$filename = "Z-Passage-V$displayVersion-Setup-$Architecture"
$rid = if ($Architecture -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$expected = Join-Path $out "$filename.exe"
$script = Join-Path $root 'installer/Z-Passage.iss'
$cacheDir = Join-Path $env:LOCALAPPDATA 'Zele-Tech/BuildCache/installer-staging'
$completed = $null
for ($attempt=1; $attempt -le 3; $attempt++) {
    $stage = Join-Path $cacheDir ([guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Force -Path $stage | Out-Null
    Write-Host "=== $Architecture : Inno Setup attempt $attempt/3 ===" -ForegroundColor Cyan
    Write-Host "Staging: $stage"
    $isccArgs = @("/DTargetArch=$Architecture", "/DAppVersion=$Version", "/O$stage", "/F$filename")
    if (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $ISCC) 'Languages/Croatian.isl')) { $isccArgs += '/DHasCroatian=1' }
    else { Write-Host 'Croatian installer translation unavailable; using English. App languages unchanged.' }
    $lines = New-Object 'System.Collections.Generic.List[string]'
    $oldPreference = $ErrorActionPreference
    try {
        # Native stderr must be collected, not interpreted as terminating PowerShell errors.
        $ErrorActionPreference = 'Continue'
        & $ISCC @isccArgs $script 2>&1 | ForEach-Object { $line = $_.ToString(); $lines.Add($line); Write-Host $line }
        $exitCode = $LASTEXITCODE
    } finally { $ErrorActionPreference = $oldPreference }
    $lines | Set-Content -LiteralPath (Join-Path $stage 'iscc.log') -Encoding UTF8
    $candidate = Join-Path $stage "$filename.exe"
    if ($exitCode -eq 0) {
        if (!(Test-Path -LiteralPath $candidate -PathType Leaf) -or (Get-Item -LiteralPath $candidate).Length -lt 1024) { throw "Installer missing or incomplete: $candidate" }
        $completed = $candidate
        break
    }
    if (($lines -join "`n") -notmatch 'EndUpdateResource failed|Resource update error') { throw "Inno Setup compilation failed ($exitCode). See $stage\iscc.log" }
    if ($attempt -lt 3) { Write-Warning 'Resource update failed. Retrying in a fresh staging directory; no compiler or app rebuild.'; Start-Sleep -Seconds (2 * $attempt) }
    else { throw "Inno Setup resource update failed after 3 attempts. See $stage\iscc.log. Check Windows Security protection history or other file-locking software; do not disable security globally." }
}
if (!$completed) { throw 'No complete installer produced' }
$hash = (Get-FileHash -LiteralPath $completed -Algorithm SHA256).Hash.ToLowerInvariant()
# Never publish an aborted compiler output. Preserve the completed staging file
# if another process prevents publication in the project directory.
try {
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $partial = "$expected.$([guid]::NewGuid().ToString('N')).partial"
    Copy-Item -LiteralPath $completed -Destination $partial
    if ((Get-FileHash -LiteralPath $partial -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { throw 'Installer copy integrity check failed' }
    if ((Test-Path -LiteralPath $expected) -or (Test-Path -LiteralPath "$expected.sha256")) {
        $archive = Join-Path $root "build/history/$Stamp/installers"
        New-Item -ItemType Directory -Force -Path $archive | Out-Null
        foreach ($old in @($expected,"$expected.sha256")) { if (Test-Path -LiteralPath $old) { Move-Item -LiteralPath $old -Destination $archive } }
    }
    Move-Item -LiteralPath $partial -Destination $expected
    if ((Get-FileHash -LiteralPath $expected -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hash) { throw 'Published installer integrity check failed' }
    "$hash  $([IO.Path]::GetFileName($expected))" | Set-Content -LiteralPath "$expected.sha256" -Encoding Ascii
} catch { throw "Installer compiled successfully at $completed (SHA256 $hash), but publishing failed: $($_.Exception.Message)" }
Write-Host "INSTALLER READY: $expected" -ForegroundColor Green
