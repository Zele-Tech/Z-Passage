# Dot-sourced by Build-All.ps1. The caller owns $cache, $root, $NoInstall, $hostArch and logging.
function Invoke-Checked([string]$Exe, [string[]]$Arguments) {
    Write-Host "> $Exe $($Arguments -join ' ')"
    & $Exe @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Exe failed ($LASTEXITCODE)" }
}
function Require-Install([string]$What) {
    if ($NoInstall) { throw "Missing $What (-NoInstall requested)." }
    Write-Host "Installing missing dependency: $What" -ForegroundColor Yellow
}
function Get-Download([string]$Url,[string]$Name) {
    if ($Url -notmatch '^https://') { throw 'HTTPS required for downloads' }
    $file = Join-Path $cache $Name
    # Only use a fully received file, not a partially downloaded executable.
    if (!(Test-Path -LiteralPath $file)) {
        $tmp = "$file.partial"
        Invoke-WebRequest -Uri $Url -UseBasicParsing -OutFile $tmp
        Move-Item -LiteralPath $tmp -Destination $file -Force
    }
    return $file
}
function Assert-Microsoft([string]$File) {
    $sig = Get-AuthenticodeSignature -LiteralPath $File
    if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch '(^|,\s*)O=Microsoft Corporation(,|$)') {
        throw "Invalid Microsoft Authenticode signature: $File"
    }
}
function Start-Installer([string]$File,[string[]]$Arguments,[switch]$Admin) {
    Write-Host "> $File $($Arguments -join ' ')"
    $params = @{FilePath=$File; ArgumentList=($Arguments -join ' '); Wait=$true; PassThru=$true}
    if ($Admin) { $params.Verb = 'RunAs' }
    $p = Start-Process @params
    if ($p.ExitCode -in @(3010,1641)) { throw 'Installer requires a Windows restart. Restart and run BUILD.cmd again; installed components will be rechecked.' }
    if ($p.ExitCode -ne 0) { throw "Installer failed ($($p.ExitCode)): $File" }
}
function Get-VsWhere {
    $pf86 = ${env:ProgramFiles(x86)}
    if ($pf86) {
        $v = Join-Path $pf86 'Microsoft Visual Studio/Installer/vswhere.exe'
        if (Test-Path $v) { return $v }
    }
    return $null
}
function Find-VS([string[]]$Components) {
    $where = Get-VsWhere
    if (-not $where) { return $null }
    $queryArgs = @('-latest','-products','*','-version','[17.14,19.0)','-utf8','-property','installationPath')
    if ($Components.Count) { $queryArgs += @('-requires') + $Components }
    # Never pipe a native process to Select-Object -First: it can stop the
    # process before a genuine exit code is available (Windows PowerShell).
    # Wait for the actual process and capture both streams independently.
    $tag = [Guid]::NewGuid().ToString('N')
    $stdout = Join-Path $cache "vswhere-$tag.stdout"
    $stderr = Join-Path $cache "vswhere-$tag.stderr"
    try {
        Write-Host "> $where $($queryArgs -join ' ')"
        $proc = Start-Process -FilePath $where -ArgumentList ($queryArgs -join ' ') -RedirectStandardOutput $stdout -RedirectStandardError $stderr -NoNewWindow -Wait -PassThru
        $code = $proc.ExitCode
        $outLines = @(Get-Content -LiteralPath $stdout -Encoding UTF8)
        $errText = Get-Content -LiteralPath $stderr -Encoding UTF8 -Raw
        Write-Host "vswhere exit code: $code"
        if ($errText) { Write-Host "vswhere stderr: $errText" }
        if ($code -ne 0) {
            if ($outLines.Count) { Write-Host "vswhere stdout: $($outLines -join '; ')" }
            throw "vswhere failed with exit code $code. $errText"
        }
        $paths = @($outLines | ForEach-Object { $_.Trim() } | Where-Object { $_ })
        if (-not $paths.Count) {
            Write-Host 'vswhere: no matching complete installation.'
            return $null
        }
        $install = $paths[0]
        if (-not (Test-Path -LiteralPath $install -PathType Container)) { throw "vswhere returned missing installation directory: $install" }
        Write-Host "vswhere match: $install"
        return $install
    } finally {
        Remove-Item -LiteralPath $stdout,$stderr -Force -ErrorAction SilentlyContinue
    }
}
function Wait-VSReady([string[]]$Components) {
    $lastError = ''
    for ($attempt = 1; $attempt -le 6; $attempt++) {
        try {
            $install = Find-VS $Components
            if ($install) { return $install }
            $lastError = 'No installation matches all required components.'
        } catch {
            $lastError = $_.Exception.Message
        }
        Write-Host "Visual Studio registration check $attempt/6 : $lastError"
        if ($attempt -lt 6) { Start-Sleep -Seconds 5 }
    }
    throw "WinUI build tools not detected after installation. $lastError See Visual Studio installer logs in TEMP. Required: $($Components -join ', ')"
}
function Ensure-VisualStudio([string[]]$Targets) {
    $components = @('Microsoft.Component.MSBuild','Microsoft.VisualStudio.ComponentGroup.UWP.BuildTools','Microsoft.VisualStudio.Component.Windows11SDK.26100')
    # WinUI C# uses MSBuild/XAML targets, not the MinGW compiler.
    $install = Find-VS $components
    if (-not $install) {
        Require-Install 'Visual Studio WinUI 3 build tools / Windows SDK'
        $existing = Find-VS @()
        $extra = @('--add','Microsoft.VisualStudio.Workload.UniversalBuildTools','--add','Microsoft.VisualStudio.Component.Windows11SDK.26100','--quiet','--norestart')
        if ($existing) {
            $setup = Join-Path (Split-Path (Get-VsWhere)) 'setup.exe'
            if (!(Test-Path $setup)) { throw 'Visual Studio Installer setup.exe missing' }
            Assert-Microsoft $setup
            Start-Installer $setup (@('modify','--installPath',('"'+$existing+'"')) + $extra) -Admin
        } else {
            $bootstrap = Get-Download 'https://aka.ms/vs/17/release/vs_BuildTools.exe' 'vs_BuildTools-17.exe'
            Assert-Microsoft $bootstrap
            Start-Installer $bootstrap (@('--wait','--installPath',('"'+(Join-Path $env:ProgramFiles 'Zele-Tech VS Build Tools')+'"')) + $extra) -Admin
        }
        $install = Wait-VSReady $components
    }
    $bin = Join-Path $install 'MSBuild/Current/Bin'
    $candidates = if ($hostArch -eq 'ARM64') { @('arm64/MSBuild.exe','MSBuild.exe','amd64/MSBuild.exe') } else { @('amd64/MSBuild.exe','MSBuild.exe') }
    foreach ($candidate in $candidates) {
        $exe = Join-Path $bin $candidate
        if (Test-Path $exe) { Write-Host "Visual Studio ready: $exe"; return $exe }
    }
    throw 'MSBuild missing after Visual Studio detection'
}
function Find-DotNet {
    $paths = @()
    if ($env:ProgramFiles) { $paths += Join-Path $env:ProgramFiles 'dotnet/dotnet.exe' }
    $cmd = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($cmd) { $paths += $cmd.Source }
    foreach ($p in ($paths | Select-Object -Unique)) {
        if (Test-Path $p) {
            $sdks = & $p --list-sdks
            if ($LASTEXITCODE -eq 0 -and ($sdks -match '^8\.0\.\d+\s')) { return $p }
        }
    }
    return $null
}
function Ensure-DotNet {
    $exe = Find-DotNet
    if (-not $exe) {
        Require-Install '.NET 8 SDK'
        $meta = Invoke-RestMethod 'https://builds.dotnet.microsoft.com/dotnet/release-metadata/8.0/releases.json'
        $sdk = $meta.releases | ForEach-Object { $_.sdks } | Where-Object { $_.version -eq $meta.'latest-sdk' } | Select-Object -First 1
        $rid = if ($hostArch -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
        $asset = $sdk.files | Where-Object { $_.rid -eq $rid -and $_.name -like '*.exe' } | Select-Object -First 1
        if (-not $asset -or $asset.hash -notmatch '^[0-9a-fA-F]{128}$') { throw 'No verified SDK installer found in Microsoft release metadata' }
        $file = Get-Download $asset.url "dotnet-sdk-$($sdk.version)-$rid.exe"
        if ((Get-FileHash $file -Algorithm SHA512).Hash -ne $asset.hash) { throw 'SDK SHA512 mismatch' }
        Assert-Microsoft $file
        Start-Installer $file @('/install','/quiet','/norestart') -Admin
        $exe = Find-DotNet
        if (-not $exe) { throw '.NET 8 SDK still not detected' }
    }
    Write-Host ".NET SDK ready: $exe"
    return $exe
}
function Get-MsysConfig([string]$Arch) {
    if ($Arch -eq 'ARM64') { return @{Repo='clangarm64';Pkg='mingw-w64-clang-aarch64';Compiler='clang';Cxx='clang++';Rc='llvm-windres';Asset='arm64';Processor='aarch64'} }
    return @{Repo='ucrt64';Pkg='mingw-w64-ucrt-x86_64';Compiler='gcc';Cxx='g++';Rc='windres';Asset='x86_64';Processor='x86_64'}
}
function Test-MsysRepo([string]$Dir,[string]$Repo) {
    $conf = Join-Path $Dir 'etc/pacman.conf'
    return ((Test-Path (Join-Path $Dir 'usr/bin/pacman.exe')) -and (Test-Path $conf) -and ((Get-Content $conf -Raw) -match ('(?m)^\s*\['+[regex]::Escape($Repo)+'\]\s*$')))
}
# Official release: https://github.com/msys2/msys2-installer/releases/expanded_assets/2026-11-20
function Get-MsysInstallerAsset([string]$AssetArch) {
    $tag = '2026-11-20'
    switch ($AssetArch) {
        'arm64' { $sha = '727a09f3c010bacaaeb4af2f3a28f90893c3e7d6a632086dffa8d4eae2cc8759' }
        'x86_64' { $sha = '8b715fa9e2a667f5c21b34a02d75185eead325370b9a7e5851cf56ae09160370' }
        default { throw "Unsupported MSYS2 installer architecture: $AssetArch" }
    }
    $name = "msys2-$AssetArch-$($tag.Replace('-','')).exe"
    return @{Tag=$tag;Name=$name;Sha256=$sha;Url="https://github.com/msys2/msys2-installer/releases/download/$tag/$name"}
}
function Get-MsysRoot($cfg) {
    # Reuse a detected installation including the appropriate repository.
    $dedicated = Join-Path $env:SystemDrive "ZeleTech-msys-$($cfg.Repo)"
    $candidates = @($env:MSYS2_ROOT, (Join-Path $env:SystemDrive 'msys64'), (Join-Path $env:SystemDrive 'msys64-arm64'), $dedicated)
    $pac = Get-Command pacman.exe -ErrorAction SilentlyContinue
    if ($pac) { $candidates += (Split-Path (Split-Path (Split-Path $pac.Source))) }
    foreach ($dir in ($candidates | Where-Object { $_ } | Select-Object -Unique)) {
        if (Test-MsysRepo $dir $cfg.Repo) { Write-Host "MSYS2 found: $dir"; return $dir }
    }
    Require-Install "MSYS2 ($($cfg.Repo))"
    if (Test-Path $dedicated) { throw "Incomplete or incompatible MSYS2 at $dedicated; see log, will not overwrite." }
    # Pin a dated stable release and its published SHA256, not GitHub /latest:
    # the upstream repository may mark nightly-x86_64 as latest and its assets
    # have the suffix -latest.exe instead of a date. Both installers below
    # are from the same official stable release. Update this lock deliberately.
    $asset = Get-MsysInstallerAsset $cfg.Asset
    Write-Host "MSYS2 stable release: $($asset.Tag) | $($asset.Name)"
    $cached = Join-Path $cache $asset.Name
    if (Test-Path -LiteralPath $cached) {
        if ((Get-FileHash -LiteralPath $cached -Algorithm SHA256).Hash -ne $asset.Sha256) {
            Write-Host 'Discarding invalid cached MSYS2 installer; downloading again.'
            Remove-Item -LiteralPath $cached -Force
        }
    }
    $file = Get-Download $asset.Url $asset.Name
    if ((Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash -ne $asset.Sha256) {
        Remove-Item -LiteralPath $file -Force
        throw 'MSYS2 installer SHA256 mismatch; invalid download removed. No installer was executed.'
    }
    Write-Host 'MSYS2 installer SHA256 verified.'
    Start-Installer $file @('in','--confirm-command','--accept-messages','--root',('"'+$dedicated.Replace('\','/')+'"')) -Admin
    if (!(Test-MsysRepo $dedicated $cfg.Repo)) { throw "MSYS2 installed but repository $($cfg.Repo) missing" }
    return $dedicated
}
# A locked temporary executable is housekeeping, not a compiler failure.
# Each run uses a unique directory so a deferred cleanup cannot contaminate it.
function Remove-CompilerProbe([string]$Directory) {
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try {
            if (Test-Path -LiteralPath $Directory) {
                Remove-Item -LiteralPath $Directory -Recurse -Force -ErrorAction Stop
            }
            return
        } catch {
            if ($attempt -eq 5) {
                Write-Warning "Temporary probe cleanup deferred: $Directory | $($_.Exception.Message)"
                return
            }
            Start-Sleep -Milliseconds (200 * $attempt)
        }
    }
}
function Invoke-CompilerProbe([string]$Exe) {
    Write-Host "> $Exe"
    $start = New-Object System.Diagnostics.ProcessStartInfo
    $start.FileName = $Exe
    $start.WorkingDirectory = Split-Path -Parent $Exe
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $process = New-Object System.Diagnostics.Process
    $process.StartInfo = $start
    try {
        if (-not $process.Start()) { throw 'Compiler probe did not start.' }
        if (-not $process.WaitForExit(30000)) {
            try { $process.Kill() } catch [System.InvalidOperationException] { }
            $process.WaitForExit()
            throw 'Compiler probe execution timed out.'
        }
        $code = $process.ExitCode
        Write-Host "Compiler probe exit code: $code"
        if ($null -eq $code -or $code -ne 0) { throw "Compiler probe execution failed ($code): $Exe" }
    } finally { $process.Dispose() }
}
function Ensure-MsysTarget([string]$Arch) {
    $cfg = Get-MsysConfig $Arch
    $dir = Get-MsysRoot $cfg
    $pac = Join-Path $dir 'usr/bin/pacman.exe'
    $prefix = Join-Path $dir $cfg.Repo
    $bin = Join-Path $prefix 'bin'
    $suffix = @($cfg.Compiler,'cmake','ninja','python','pkgconf','fltk1.3','pixman','zlib','libjpeg-turbo','gnutls','nettle','gmp','gettext-tools','gettext-runtime','libiconv')
    if ($Arch -eq 'ARM64') { $suffix += 'llvm-tools' } else { $suffix += 'binutils' }
    $packages = @('git') + @($suffix | ForEach-Object { "$($cfg.Pkg)-$_" })
    $oldPath = $env:Path; $oldMsys = $env:MSYSTEM
    try {
        $env:Path = "$dir\usr\bin;$oldPath"; $env:MSYSTEM = 'MSYS'
        $missing = @()
        $installed = & $pac -Qq
        if ($LASTEXITCODE -ne 0) { throw 'Cannot query MSYS2 installed packages' }
        foreach ($package in $packages) { if ($installed -notcontains $package) { $missing += $package } }
        if ($missing.Count) {
            Require-Install ($missing -join ', ')
            # MSYS2 is rolling-release: full upgrade before adding packages, never partial -Sy.
            # Core runtime update may terminate the first shell; restart process and retry boundedly.
            $updated = $false
            for ($i=0; $i -lt 3; $i++) {
                & $pac -Syu --noconfirm | Out-Host
                if ($LASTEXITCODE -eq 0) { $updated = $true; break }
                Start-Sleep -Seconds 2
            }
            if (-not $updated) { throw 'MSYS2 system update failed; no build attempted.' }
            Invoke-Checked $pac @('-Syu','--noconfirm')
            Invoke-Checked $pac (@('-S','--needed','--noconfirm') + $packages)
        } else { Write-Host "All $Arch MSYS2 packages already present. No update/download." }
        Invoke-Checked $pac (@('-Q') + $packages)
    } finally { $env:Path = $oldPath; $env:MSYSTEM = $oldMsys }
    $cfg.Root = $dir; $cfg.Prefix = $prefix; $cfg.Bin = $bin; $cfg.Python = Join-Path $bin 'python.exe'
    $cfg.Arch = $Arch
    foreach ($f in @("$($cfg.Compiler).exe","$($cfg.Cxx).exe","$($cfg.Rc).exe",'cmake.exe','ninja.exe','python.exe','pkg-config.exe','msgfmt.exe','msgmerge.exe')) {
        if (!(Test-Path (Join-Path $bin $f))) { throw "Missing target tool: $bin/$f" }
    }
    if (!(Test-Path (Join-Path $prefix 'include/FL/Fl.H'))) { throw 'FLTK headers missing' }
    $prev = $env:Path
    try {
        $env:Path = "$bin;$dir\usr\bin;$prev"
        Invoke-Checked (Join-Path $bin 'cmake.exe') @('--version')
        Invoke-Checked (Join-Path $bin 'ninja.exe') @('--version')
        Invoke-Checked (Join-Path $bin 'python.exe') @('--version')
        Invoke-Checked (Join-Path $bin "$($cfg.Compiler).exe") @('--version')
        # Real compiler+linker smoke test; PE machine must match requested target.
        $probe = Join-Path $cache ("probe-" + $Arch + '-' + [guid]::NewGuid().ToString('N'))
        New-Item -ItemType Directory -Force $probe | Out-Null
        try {
            Set-Content -LiteralPath (Join-Path $probe 'main.cpp') -Encoding Ascii -Value '#include <FL/Fl.H>','static_assert(FL_MAJOR_VERSION == 1 && FL_MINOR_VERSION == 3, "FLTK 1.3 required");','int main(){return 0;}'
            Invoke-Checked (Join-Path $bin "$($cfg.Cxx).exe") @((Join-Path $probe 'main.cpp'),'-o',(Join-Path $probe 'probe.exe'))
            Invoke-Checked $cfg.Python @((Join-Path $PSScriptRoot 'Collect-EngineRuntime.py'),'--probe',(Join-Path $probe 'probe.exe'),'--arch',$Arch)
            Invoke-CompilerProbe (Join-Path $probe 'probe.exe')
            Write-Host "$Arch compiler/linker/runtime probe PASS" -ForegroundColor Green
        } finally { Remove-CompilerProbe $probe }
    } finally { $env:Path = $prev }
    return $cfg
}
function New-TargetToolchain($cfg,[string]$Stamp) {
    $dir = Join-Path $root 'work/toolchains'
    New-Item -ItemType Directory -Force $dir | Out-Null
    $out = Join-Path $dir "$($cfg.Repo)-$Stamp.cmake"
    $prefix = $cfg.Prefix.Replace('\','/')
    $bin = $cfg.Bin.Replace('\','/')
    $mappedRoot = $root.Replace('\','/')
    # Same Windows OS, target compiler can run generated ARM64/x64 binaries on Windows 11 ARM64.
    @"
set(CMAKE_C_COMPILER "$bin/$($cfg.Compiler).exe")
set(CMAKE_CXX_COMPILER "$bin/$($cfg.Cxx).exe")
set(CMAKE_C_FLAGS_INIT "-ffile-prefix-map=\"$mappedRoot\"=/_/Z-Passage")
set(CMAKE_CXX_FLAGS_INIT "-ffile-prefix-map=\"$mappedRoot\"=/_/Z-Passage")
set(CMAKE_RC_COMPILER "$bin/$($cfg.Rc).exe")
set(CMAKE_MAKE_PROGRAM "$bin/ninja.exe" CACHE FILEPATH "" FORCE)
set(CMAKE_PREFIX_PATH "$prefix" CACHE PATH "" FORCE)
set(CMAKE_FIND_ROOT_PATH "$prefix")
set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_PACKAGE ONLY)
set(PKG_CONFIG_EXECUTABLE "$bin/pkg-config.exe" CACHE FILEPATH "")
"@ | Set-Content -LiteralPath $out -Encoding Ascii
    return $out
}
