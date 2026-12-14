# One entry point: provision the selected target(s), test, build. Windows PowerShell 5.1+.
[CmdletBinding()]
param([ValidateSet('ARM64','x64','Both')][string]$Architecture,
      [switch]$PrepareOnly, [switch]$NoInstall)
$ErrorActionPreference = 'Stop'
# Make Python source/test decoding independent of the Windows ANSI code page.
$env:PYTHONUTF8 = '1'
$root = Split-Path -Parent $PSScriptRoot
Set-Location -LiteralPath $root
$hostArch = if ($env:PROCESSOR_ARCHITEW6432) { $env:PROCESSOR_ARCHITEW6432 } else { $env:PROCESSOR_ARCHITECTURE }
if ($hostArch -notin @('ARM64','AMD64')) { throw "Unsupported host: $hostArch" }
if (-not $Architecture) {
    Write-Host ''
    Write-Host '================================================' -ForegroundColor Cyan
    Write-Host '                 Z-PASSAGE' -ForegroundColor Cyan
    Write-Host '                  by Zele-Tech' -ForegroundColor Cyan
    Write-Host '================================================' -ForegroundColor Cyan
    [xml]$managerProject = Get-Content -LiteralPath (Join-Path $root 'manager/ZPassage/ZPassage.csproj') -Raw
    $version = [version]$managerProject.SelectSingleNode('/Project/PropertyGroup/Version').InnerText.Trim()
    $displayVersion = 'V{0}.{1:00}' -f $version.Major, $version.Minor
    if ($version.Build -gt 0) { $displayVersion += ".$($version.Build)" }
    Write-Host "Version:           $displayVersion (Windows test candidate)"
    Write-Host "Host architecture: $hostArch"
    Write-Host '------------------------------------------------'
    Write-Host '  [1]  Build ARM64 + Installer'
    Write-Host '  [2]  Build x64 + Installer'
    Write-Host '  [3]  Build BOTH (ARM64 + x64) + Installers'
    Write-Host ''
    Write-Host '  [4]  Exit'
    Write-Host '  [5]  Retry ARM64 installer only (existing build)'
    Write-Host '  [6]  Retry x64 installer only (existing build)'
    Write-Host '------------------------------------------------' 
    switch (Read-Host 'Select 1-6') {
        '1' { $Architecture = 'ARM64' } '2' { $Architecture = 'x64' }
        '3' { $Architecture = 'Both' } '4' { exit 0 }
        '5' { & (Join-Path $PSScriptRoot 'Retry-Installer.ps1') -Architecture ARM64; exit $LASTEXITCODE }
        '6' { & (Join-Path $PSScriptRoot 'Retry-Installer.ps1') -Architecture x64; exit $LASTEXITCODE }
        default { throw 'Invalid selection' }
    }
}
$targets = if ($Architecture -eq 'Both') { @('ARM64','x64') } else { @($Architecture) }
# The ARM64 MSYS2 compiler is itself ARM64 and cannot execute on an Intel/AMD host.
if ($hostArch -eq 'AMD64' -and $targets -contains 'ARM64') {
    throw 'This bootstrap supports native ARM64 and emulated x64 builds on Windows ARM64. On AMD64 use x64; ARM64 cross-toolchain on AMD64 is not implemented.'
}
$logs = Join-Path $root 'build/logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$stamp = (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + $PID
$log = Join-Path $logs "$stamp.log"
$cache = Join-Path $env:LOCALAPPDATA 'Zele-Tech/BuildCache'
New-Item -ItemType Directory -Force $cache | Out-Null
$mutex = New-Object System.Threading.Mutex($false, 'Local\ZeleTech.ZPassage.Build')
$owns = $false
$transcript = $false
$rc = 0
try {
    try { $owns = $mutex.WaitOne(0) } catch [System.Threading.AbandonedMutexException] { $owns = $true }
    if (-not $owns) { throw 'Another Z-Passage build is running.' }
    Start-Transcript -Path $log | Out-Null; $transcript = $true
    if (-not $PrepareOnly) {
        $marker = Join-Path $root 'installer_output/github-export.json'
        if (Test-Path -LiteralPath $marker) { Remove-Item -LiteralPath $marker -Force }
    }
    . (Join-Path $PSScriptRoot 'Provision-Windows.ps1')
    . (Join-Path $PSScriptRoot 'Provision-Inno.ps1')
    Write-Host "Targets: $($targets -join ', ') | Log: $log"
    if (-not $NoInstall) { Write-Host 'Missing tools may be installed from Microsoft/MSYS2/Inno Setup. Windows may request UAC. Existing complete toolchains are reused. If packages are missing, MSYS2 requires a full repository upgrade; an existing MSYS2 installation may be updated.' }
    if (-not $PrepareOnly -and !(Test-Path -LiteralPath (Join-Path $root 'credentials/google-oauth.production.json') -PathType Leaf)) {
        throw 'Missing credentials/google-oauth.production.json. Copy the existing Google Desktop OAuth JSON before building.'
    }
    # Shared dependencies are required for all targets. Target-specific failures are isolated.
    $vs = Ensure-VisualStudio $targets
    $dotnet = Ensure-DotNet
    $iscc = Ensure-InnoSetup
    $basePath = $env:Path
    $env:DOTNET_ROOT = Split-Path $dotnet
    $env:Path = (Split-Path $dotnet) + ';' + (Split-Path $vs) + ';' + $basePath
    $basePath = $env:Path
    $results = @{}
    foreach ($arch in $targets) {
        try {
            $env:Path = $basePath
            Write-Host "=== $arch : dependency preparation ===" -ForegroundColor Cyan
            $cfg = Ensure-MsysTarget $arch
            if ($PrepareOnly) { $results[$arch] = 'PASS (dependencies)'; continue }
            $env:Path = "$($cfg.Bin);$($cfg.Root)\usr\bin;$basePath"
            $env:PKG_CONFIG_PATH = "$($cfg.Prefix)\lib\pkgconfig;$($cfg.Prefix)\share\pkgconfig"
            $env:PKG_CONFIG_LIBDIR = $env:PKG_CONFIG_PATH
            $env:PKG_CONFIG_SYSROOT_DIR = ''
            $env:MSYSTEM = $cfg.Repo.ToUpperInvariant()
            $env:CC = ''; $env:CXX = ''; $env:CFLAGS = ''; $env:CXXFLAGS = ''; $env:LDFLAGS = ''
            $env:INCLUDE = ''; $env:LIB = ''; $env:LIBPATH = ''; $env:CMAKE_PREFIX_PATH = ''; $env:CMAKE_TOOLCHAIN_FILE = ''
            $rid = if ($arch -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
            Invoke-Checked $cfg.Python @((Join-Path $PSScriptRoot 'Release-Checks.py'),'--preflight')
            $tc = New-TargetToolchain $cfg $stamp
            Write-Host "=== $arch : source and PE tests ==="
            Invoke-Checked $cfg.Python @((Join-Path $PSScriptRoot 'Check-Manager-Source.py'))
            Invoke-Checked $cfg.Python @((Join-Path $PSScriptRoot 'Verify-SourceLicenses.py'))
            Invoke-Checked $cfg.Python @((Join-Path $PSScriptRoot 'Run-SourceTests.py'))
            # Test shared C# contract once per target with the host SDK. On ARM64 both target apps can run, but the tests are host-native.
            Invoke-Checked $dotnet @('run','--project',(Join-Path $root 'manager/ContractTests/ContractTests.csproj'),'--configuration','Release')
            # Keep previous results, including failed intermediate directories, out of the new build.
            $archive = Join-Path $root "build/history/$stamp/$rid"
            foreach ($rel in @("work/tigervnc-$rid","work/build-engine-$rid","build/engine-$rid","build/manager-$rid","build/installer-notices-$rid")) {
                $old = Join-Path $root $rel
                if (Test-Path -LiteralPath $old) {
                    $dest = Join-Path $archive $rel
                    New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
                    Move-Item -LiteralPath $old -Destination $dest
                }
            }
            & (Join-Path $PSScriptRoot 'Build-Engine.ps1') -Architecture $arch -ToolchainFile $tc -DependencyPrefix $cfg.Prefix -RuntimePrefix $cfg.Bin -NettleCompiler (Join-Path $cfg.Bin "$($cfg.Cxx).exe")
            & (Join-Path $PSScriptRoot 'Build-Manager.ps1') -Architecture $arch -EngineDirectory (Join-Path $root "build/engine-$rid") -MSBuildPath $vs
            Write-Host "COMPILED AND PE VERIFIED: build/manager-$rid (GUI runtime not tested)" -ForegroundColor Green
            & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -Architecture $arch -ISCC $iscc -Python $cfg.Python -DependencyPrefix $cfg.Prefix -MsysRoot $cfg.Root -Stamp $stamp
            $results[$arch] = 'PASS (installer ready; GUI runtime not tested)'
        } catch {
            $results[$arch] = 'FAIL: ' + $_.Exception.Message
            Write-Host "$arch failed: $($_.Exception.Message)" -ForegroundColor Red
            if ($_.ScriptStackTrace) { Write-Host $_.ScriptStackTrace }
            $rc = 1
        } finally { $env:Path = $basePath }
    }
    if ($rc -eq 0 -and -not $PrepareOnly -and $Architecture -eq 'Both') {
        Invoke-Checked $cfg.Python @((Join-Path $PSScriptRoot 'Release-Checks.py'),'--release-assets','--desktop',([Environment]::GetFolderPath('DesktopDirectory')))
    }
    Write-Host '=== Target results ==='
    foreach ($arch in $targets) {
        $color = if ($results[$arch] -like 'PASS*') { 'Green' } else { 'Red' }
        Write-Host ("{0}: {1}" -f $arch,$results[$arch]) -ForegroundColor $color
    }
    if ($rc -eq 0) {
        if ($PrepareOnly) { Write-Host 'Dependency preparation completed. No application build requested.' }
        else { Write-Host 'Selected builds and test installers completed: installer_output' -ForegroundColor Green }
    } else { Write-Host 'One or more targets failed. Successfully created installers are retained in installer_output. See target results and log.' -ForegroundColor Yellow }
    if (-not $PrepareOnly) { Write-Host 'Installer installation/uninstallation and real PLC runtime are not tested by this build.' }
} catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    if ($_.ScriptStackTrace) { Write-Host $_.ScriptStackTrace }
    Write-Host "Stopped. Re-run BUILD.cmd after fixing the logged error or after a requested reboot. Log: $log"
    $rc = 1
} finally {
    if ($transcript) { Stop-Transcript | Out-Null }
    if ($owns) { $mutex.ReleaseMutex() }; $mutex.Dispose()
}
exit $rc
