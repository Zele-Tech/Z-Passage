# Dot-sourced after Provision-Windows.ps1. Validate the actual compiler, not its PE version resource.
function Test-InnoCompiler([string]$Path) {
    $probe = Join-Path $cache ('inno-probe-' + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $probe | Out-Null
    $scriptFile = Join-Path $probe 'probe.iss'
    $process = $null
    try {
        # Both architecture expressions and the preprocessor are required by our real installer.
        @'
#ifndef Probe
  #error Missing command-line preprocessor definition
#endif
[Setup]
AppName=Z-Passage compiler probe
AppVersion=1.0
DefaultDirName={autopf}\Z-Passage compiler probe
ArchitecturesAllowed=x64compatible or arm64
ArchitecturesInstallIn64BitMode=x64compatible or arm64
OutputDir=.
OutputBaseFilename=probe
Uninstallable=no
'@ | Set-Content -LiteralPath $scriptFile -Encoding ASCII
        Write-Host "Testing installed ISCC: $Path"
        # Own the native process handle from creation. Start-Process -PassThru
        # with redirected streams can lose the exit code (PowerShell #5421).
        $start = New-Object System.Diagnostics.ProcessStartInfo
        $start.FileName = $Path
        $start.Arguments = '-DProbe=1 "' + $scriptFile + '"'
        $start.WorkingDirectory = $probe
        $start.UseShellExecute = $false
        $start.CreateNoWindow = $true
        $start.RedirectStandardOutput = $true
        $start.RedirectStandardError = $true
        $process = New-Object System.Diagnostics.Process
        $process.StartInfo = $start
        if (-not $process.Start()) { throw 'ISCC process did not start.' }
        # Both pipes must be drained concurrently to avoid a deadlock.
        $stdoutTask = $process.StandardOutput.ReadToEndAsync()
        $stderrTask = $process.StandardError.ReadToEndAsync()
        $timedOut = -not $process.WaitForExit(120000)
        if ($timedOut) {
            try { $process.Kill() } catch [System.InvalidOperationException] { }
            $process.WaitForExit()
        }
        $exitCode = $process.ExitCode
        $stdoutText = $stdoutTask.GetAwaiter().GetResult()
        $stderrText = $stderrTask.GetAwaiter().GetResult()
        if ($stdoutText) { Write-Host $stdoutText }
        if ($stderrText) { Write-Host $stderrText }
        Write-Host "ISCC probe exit code: $exitCode"
        if ($timedOut) { Write-Host 'ISCC probe timed out.'; return $false }
        $output = Join-Path $probe 'probe.exe'
        if ($null -ne $exitCode -and $exitCode -eq 0 -and (Test-Path -LiteralPath $output -PathType Leaf) -and (Get-Item -LiteralPath $output).Length -gt 1024) {
            Write-Host "Inno Setup ready (compiler probe PASS): $Path" -ForegroundColor Green
            return $true
        }
        Write-Host "ISCC probe failed (exit $exitCode; expected output: $output)."
        return $false
    } catch { Write-Host "ISCC probe failed: $($_.Exception.Message)"; return $false }
    finally {
        if ($process) { $process.Dispose() }
        Remove-Item -LiteralPath $probe -Recurse -Force -ErrorAction SilentlyContinue
    }
}
function Get-InnoPathFromCommand([string]$Value) {
    # Extract executable path from quoted or unquoted registry command/icon values.
    if ($Value -match '^\s*"([^\"]+\.exe)"' -or $Value -match '^\s*(.+?\.exe)(?:\s|,|$)') {
        return [Environment]::ExpandEnvironmentVariables($Matches[1])
    }
}
function Find-InnoSetup {
    $candidates = @()
    $registered = $false
    if ($env:ISCC) {
        $explicit = [Environment]::ExpandEnvironmentVariables($env:ISCC.Trim().Trim('"'))
        if (Test-Path -LiteralPath $explicit -PathType Container) { $explicit = Join-Path $explicit 'ISCC.exe' }
        if ((Test-Path -LiteralPath $explicit -PathType Leaf) -and (Test-InnoCompiler $explicit)) { return (Get-Item -LiteralPath $explicit).FullName }
        throw "ISCC override is not a working compiler: $explicit. Correct the ISCC environment variable; no reinstall attempted."
    }
    $commands = @(Get-Command ISCC.exe -CommandType Application -All -ErrorAction SilentlyContinue)
    foreach ($command in $commands) { $candidates += $command.Source }
    $bases = @($env:ProgramFiles,${env:ProgramFiles(x86)},$env:ProgramW6432,(Join-Path $env:LOCALAPPDATA 'Programs'),'C:\My Software')
    # Preserve PLC Connect V4's standard paths, plus versioned/64-bit directory names.
    foreach ($major in @(7,6)) {
        foreach ($base in ($bases | Where-Object { $_ } | Select-Object -Unique)) {
            $candidates += Join-Path $base "Inno Setup $major\ISCC.exe"
            if (Test-Path -LiteralPath $base -PathType Container) {
                foreach ($dir in @(Get-ChildItem -LiteralPath $base -Directory -Filter "Inno Setup $major*" -ErrorAction SilentlyContinue)) {
                    $candidates += Join-Path $dir.FullName 'ISCC.exe'
                }
            }
        }
    }
    # Registry entries can refer to a custom install directory or only its uninstaller/icon.
    foreach ($hive in @('LocalMachine','CurrentUser')) {
        foreach ($view in @('Registry64','Registry32')) {
            $baseKey = $null; $uninstall = $null; $appPath = $null
            try {
                $baseKey = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]$hive,[Microsoft.Win32.RegistryView]$view)
                $appPath = $baseKey.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\ISCC.exe')
                if ($appPath) { $path = [string]$appPath.GetValue(''); if ($path) { $candidates += [Environment]::ExpandEnvironmentVariables($path.Trim('"')) } }
                $uninstall = $baseKey.OpenSubKey('SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall')
                if ($uninstall) {
                    foreach ($name in $uninstall.GetSubKeyNames()) {
                        $entry = $uninstall.OpenSubKey($name)
                        if ($entry) {
                            try {
                                if ([string]$entry.GetValue('DisplayName') -match '^Inno Setup\b' -or $name -match '^Inno Setup\b') {
                                    $registered = $true
                                    $location = [string]$entry.GetValue('InstallLocation')
                                    if ($location) { $candidates += Join-Path ([Environment]::ExpandEnvironmentVariables($location.Trim('"'))) 'ISCC.exe' }
                                    foreach ($value in @('DisplayIcon','UninstallString','QuietUninstallString')) {
                                        $exe = Get-InnoPathFromCommand ([string]$entry.GetValue($value))
                                        if ($exe) { $candidates += Join-Path (Split-Path -Parent $exe) 'ISCC.exe' }
                                    }
                                }
                            } finally { $entry.Dispose() }
                        }
                    }
                }
            } catch { Write-Host "Inno registry search $hive/$view : $($_.Exception.Message)" }
            finally { if ($appPath) { $appPath.Dispose() }; if ($uninstall) { $uninstall.Dispose() }; if ($baseKey) { $baseKey.Dispose() } }
        }
    }
    $found = $false
    foreach ($path in ($candidates | Where-Object { $_ } | Select-Object -Unique)) {
        Write-Host "Checking Inno path: $path"
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $found = $true
            $item = Get-Item -LiteralPath $path
            Write-Host "Found ISCC: $($item.FullName) | file version: $($item.VersionInfo.FileVersion) | product version: $($item.VersionInfo.ProductVersion)"
            if (Test-InnoCompiler $item.FullName) { return $item.FullName }
        }
    }
    if ($found -or $registered) {
        throw 'Existing Inno Setup detected but no compiler passed the probe. See the paths and compiler output above. No automatic reinstall. If installed elsewhere, set ISCC to the full ISCC.exe path and rerun BUILD.cmd.'
    }
    return $null
}
function Ensure-InnoSetup {
    $iscc = Find-InnoSetup
    if ($iscc) { return $iscc }
    Require-Install 'Inno Setup 7.1.1 (ISCC)'
    # Official immutable stable release. Verify the Windows Authenticode chain and publisher.
    $file = Get-Download 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe' 'innosetup-7.1.1-x64.exe'
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '(?i)(^|,\s*)(CN|O)=Pyrsys B\.V\.(,|$)') {
        Remove-Item -LiteralPath $file -Force
        throw 'Inno Setup download signature invalid. Cached file removed; rerun BUILD.cmd.'
    }
    $installBase = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
    $installDir = Join-Path $installBase 'Inno Setup 7'
    $installLog = Join-Path $cache 'innosetup-install.log'
    Start-Installer $file @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/SP-',('/DIR="' + $installDir + '"'),('/LOG="' + $installLog + '"')) -Admin
    $iscc = Find-InnoSetup
    if (-not $iscc) { throw "Inno Setup installed but ISCC not found. Installer log: $installLog" }
    return $iscc
}
