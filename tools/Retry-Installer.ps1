# Installer-only recovery. No compilation, dependency upgrades or GUI tests.
param([ValidateSet('ARM64','x64')][string]$Architecture = 'ARM64')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
$NoInstall = $true
$cache = Join-Path $env:LOCALAPPDATA 'Zele-Tech/BuildCache'
New-Item -ItemType Directory -Force -Path $cache | Out-Null
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID
$logs = Join-Path $root 'build/logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$mutex = New-Object System.Threading.Mutex($false, 'Local\ZeleTech.ZPassage.Build')
$owns = $false; $transcript = $false; $rc = 0
try {
    try { $owns = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $owns = $true }
    if (!$owns) { throw 'Another Z-Passage build is running.' }
    Start-Transcript -Path (Join-Path $logs "installer-only-$stamp.log") | Out-Null; $transcript = $true
    [xml]$project = Get-Content -LiteralPath (Join-Path $root 'manager/ZPassage/ZPassage.csproj') -Raw
    $versionNodes = @($project.SelectNodes('/Project/PropertyGroup/Version'))
    if ($versionNodes.Count -ne 1) { throw 'Expected exactly one project Version element' }
    $version = $versionNodes[0].InnerText.Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version' }
    $displayVersion = $version -replace '\.0$',''
    $rid = if ($Architecture -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
    $manager = Join-Path $root "build/manager-$rid"
    $notices = Join-Path $root "build/installer-notices-$rid"
    foreach ($relative in @('Z-Passage.dll','Z-Passage.pri','App.xbf','MainWindow.xbf','Assets/HeaderIcon.png','Assets/Z-Passage.ico','engine/TigerVNC-LICENCE.txt')) {
        $file = Join-Path $manager $relative
        if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) { throw "Existing payload missing: $file. Run a full build first." }
    }
    $fileVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $manager 'Z-Passage.dll'))
    if ("$($fileVersion.FileMajorPart).$($fileVersion.FileMinorPart).$($fileVersion.FileBuildPart)" -ne $version) { throw 'Existing compiled manager version does not match the source. Use the original build folder.' }
    . (Join-Path $PSScriptRoot 'Provision-Windows.ps1')
    . (Join-Path $PSScriptRoot 'Provision-Inno.ps1')
    $cfg = Get-MsysConfig $Architecture
    $msysRoot = Get-MsysRoot $cfg
    $python = Join-Path $msysRoot "$($cfg.Repo)/bin/python.exe"
    if (!(Test-Path -LiteralPath $python -PathType Leaf)) { throw 'Existing MSYS2 Python not found.' }
    & $python (Join-Path $PSScriptRoot 'Verify-Windows-Binaries.py') --arch $Architecture --manager $manager --with-engine
    if ($LASTEXITCODE -ne 0) { throw 'Existing payload architecture verification failed' }
    $iscc = Find-InnoSetup
    if (!$iscc) { throw 'Existing Inno Setup compiler not found.' }
    # Always regenerate notices from the current matching source and verified payload.
    # An earlier failure can have occurred before any notices were created.
    if (Test-Path -LiteralPath $notices) {
        $archive = Join-Path $root "build/history/$stamp/$rid"
        New-Item -ItemType Directory -Force -Path $archive | Out-Null
        Move-Item -LiteralPath $notices -Destination $archive
    }
    $prefix = Join-Path $msysRoot $cfg.Repo
    $env:PYTHONUTF8 = '1'
    $env:Path = "$(Join-Path $prefix 'bin');$(Join-Path $msysRoot 'usr/bin');$env:Path"
    Write-Host "Reusing V$displayVersion $Architecture payload; no C++/C# rebuild." -ForegroundColor Green
    # Build-Installer.ps1 regenerates notices and delegates to Compile-Installer.ps1.
    & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -Architecture $Architecture -ISCC $iscc -Python $python -DependencyPrefix $prefix -MsysRoot $msysRoot -Stamp $stamp
} catch { Write-Host $_.Exception.Message -ForegroundColor Red; $rc = 1 }
finally {
    if ($transcript) { Stop-Transcript | Out-Null }
    if ($owns) { $mutex.ReleaseMutex() }; $mutex.Dispose()
}
exit $rc
