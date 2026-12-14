# Only package a freshly published and PE-verified target from Build-All.ps1.
param([Parameter(Mandatory=$true)][ValidateSet('ARM64','x64')][string]$Architecture,
      [Parameter(Mandatory=$true)][string]$ISCC,
      [Parameter(Mandatory=$true)][string]$Python,
      [Parameter(Mandatory=$true)][string]$DependencyPrefix,
      [Parameter(Mandatory=$true)][string]$MsysRoot,
      [Parameter(Mandatory=$true)][string]$Stamp)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$rid = if ($Architecture -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$manager = Join-Path $root "build/manager-$rid"
[xml]$project = Get-Content -LiteralPath (Join-Path $root 'manager/ZPassage/ZPassage.csproj') -Raw
$versionNodes = @($project.SelectNodes('/Project/PropertyGroup/Version'))
if ($versionNodes.Count -ne 1) { throw 'Expected exactly one project Version element' }
$version = $versionNodes[0].InnerText.Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid project version' }
$displayVersion = $version
& $Python (Join-Path $PSScriptRoot 'Verify-Windows-Binaries.py') --arch $Architecture --manager $manager --with-engine
if ($LASTEXITCODE -ne 0) { throw 'Installer payload architecture verification failed' }
foreach ($relative in @('Z-Passage.pri','App.xbf','MainWindow.xbf','Assets/HeaderIcon.png','Assets/GoogleG.png','Assets/Z-Passage.ico','engine/TigerVNC-LICENCE.txt')) {
    $file = Join-Path $manager $relative
    if (!(Test-Path -LiteralPath $file -PathType Leaf) -or (Get-Item -LiteralPath $file).Length -eq 0) { throw "Installer payload missing: $relative" }
}
# Do not package stale or substituted branding or updater trust material.
foreach ($name in @('HeaderIcon.png','GoogleG.png','update-public.pem')) {
    $source = Join-Path $root ('branding/' + $name)
    $target = Join-Path $manager ('Assets/' + $name)
    if ($name -eq 'update-public.pem' -and !(Test-Path -LiteralPath $source)) {
        if (Test-Path -LiteralPath $target) { throw 'Unexpected update trust key in installer payload' }
        continue
    }
    if (!(Test-Path -LiteralPath $target -PathType Leaf) -or (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash) { throw "Installer asset integrity check failed: $name" }
    if ($name -eq 'update-public.pem') {
        & $Python (Join-Path $PSScriptRoot 'Pack-InstallerSource.py') --verify-update-key
        if ($LASTEXITCODE -ne 0) { throw 'Invalid installer update trust key' }
    }
}
& $Python (Join-Path $PSScriptRoot 'Release-Checks.py') --prepare-payload $manager
if ($LASTEXITCODE -ne 0) { throw 'Payload privacy or OAuth verification failed' }
$notices = Join-Path $root "build/installer-notices-$rid"
if (Test-Path -LiteralPath $notices) { throw "Installer notices already exist: $notices" }
New-Item -ItemType Directory -Path $notices | Out-Null
& $Python (Join-Path $PSScriptRoot 'Pack-InstallerSource.py') --output (Join-Path $notices "Z-Passage-V$displayVersion-Source.zip")
if ($LASTEXITCODE -ne 0) { throw 'Source bundle creation failed' }
& $Python (Join-Path $PSScriptRoot 'Release-Checks.py') --source-scan (Join-Path $notices "Z-Passage-V$displayVersion-Source.zip")
if ($LASTEXITCODE -ne 0) { throw 'Public source privacy verification failed' }
& $Python (Join-Path $PSScriptRoot 'Inventory-Payload.py') --payload $manager --prefix $DependencyPrefix --pacman (Join-Path $MsysRoot 'usr/bin/pacman.exe') --arch $Architecture --output (Join-Path $notices 'PAYLOAD-INVENTORY.json')
if ($LASTEXITCODE -ne 0) { throw 'Payload inventory failed' }
foreach ($name in @('LICENSE','LICENSE-MIT.txt','COPYRIGHT.md','README.md')) { Copy-Item -LiteralPath (Join-Path $root $name) -Destination $notices }
Copy-Item -LiteralPath (Join-Path $root 'engine-source/FORK_CHANGES.md') -Destination $notices
# Capture toolchain package versions and available license texts, for audit.
$packages = & (Join-Path $MsysRoot 'usr/bin/pacman.exe') -Q
if ($LASTEXITCODE -ne 0) { throw 'Unable to record MSYS2 dependency versions' }
$packages | Set-Content -LiteralPath (Join-Path $notices 'MSYS2-packages.txt') -Encoding UTF8
$licenses = Join-Path $DependencyPrefix 'share/licenses'
if (Test-Path -LiteralPath $licenses) { Copy-Item -LiteralPath $licenses -Destination (Join-Path $notices 'MSYS2-licenses') -Recurse }
$tarExe = Join-Path $env:SystemRoot 'System32/tar.exe'
& $Python (Join-Path $PSScriptRoot 'Release-Checks.py') --dependencies $notices
if ($LASTEXITCODE -ne 0) { throw 'Exact dependency source verification failed' }
& $Python (Join-Path $PSScriptRoot 'Collect-SupplementalNotices.py') --inventory (Join-Path $notices 'PAYLOAD-INVENTORY.json') --notices $notices --tar $tarExe
if ($LASTEXITCODE -ne 0) { throw 'Supplemental dependency notices failed; installer not compiled' }
Copy-Item -LiteralPath (Join-Path $root 'installer/THIRD_PARTY.txt') -Destination $notices
& $Python (Join-Path $PSScriptRoot 'Release-Checks.py') --runtime-notices $notices --payload $manager --rid $rid
if ($LASTEXITCODE -ne 0) { throw 'Microsoft/.NET runtime notices verification failed' }
& (Join-Path $PSScriptRoot 'Compile-Installer.ps1') -Architecture $Architecture -ISCC $ISCC -Version $version -Stamp $Stamp
