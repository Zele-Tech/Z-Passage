# Explicit owner-only key preparation. No upload; no overwrite; encrypted private key.
[CmdletBinding()]
param([string]$OpenSSL)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$keyDir = Join-Path $env:LOCALAPPDATA 'Zele-Tech/Z-Passage-ReleaseKeys'
$private = Join-Path $keyDir 'zp-update-private.pem'
$public = Join-Path $keyDir 'update-public.pem'
$dest = Join-Path $root 'branding/update-public.pem'
if (Test-Path -LiteralPath $keyDir) { throw "Key directory already exists: $keyDir. Reuse the existing key; do NOT generate a new one." }
if (Test-Path -LiteralPath $dest) { throw 'Project already contains a public key. Do not replace it.' }
# Accept stable OpenSSL 3 and 4. Key format and algorithm remain unchanged.
$explicit = [bool]$OpenSSL
$candidates = @()
if ($explicit) {
    $candidates = @($OpenSSL)
} else {
    foreach ($base in @($env:ProgramFiles, $env:ProgramW6432, ${env:ProgramFiles(x86)}) | Where-Object { $_ } | Select-Object -Unique) {
        foreach ($sub in @('OpenSSL-Win64/bin/openssl.exe','OpenSSL-Win64-ARM/bin/openssl.exe','OpenSSL-Win64-ARM64/bin/openssl.exe','OpenSSL-Win32/bin/openssl.exe','OpenSSL/bin/openssl.exe')) {
            $candidates += Join-Path $base $sub
        }
    }
    $candidates += @(Get-Command openssl.exe -CommandType Application -All -ErrorAction SilentlyContinue | ForEach-Object { $_.Source })
    foreach ($dir in @($env:MSYS2_ROOT, (Join-Path $env:SystemDrive 'msys64'), (Join-Path $env:SystemDrive 'msys64-arm64'), (Join-Path $env:SystemDrive 'ZeleTech-msys-clangarm64'), (Join-Path $env:SystemDrive 'ZeleTech-msys-ucrt64')) | Where-Object { $_ }) {
        foreach ($sub in @('clangarm64/bin/openssl.exe','ucrt64/bin/openssl.exe','usr/bin/openssl.exe')) {
            $candidates += Join-Path $dir $sub
        }
    }
}
$found = @()
foreach ($file in $candidates | Where-Object { $_ } | Select-Object -Unique) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { continue }
    $file = (Get-Item -LiteralPath $file).FullName
    try {
        $versionText = (& $file version) -join ' '
        if ($LASTEXITCODE -ne 0) { continue }
        if ($versionText -match '^OpenSSL ([34]\.\d+\.\d+)(?:\s|$)') {
            $found += [pscustomobject]@{ Path = $file; Version = [version]($Matches[1]); Text = $versionText }
        }
    } catch {
        if ($explicit) { throw }
    }
}
$selected = $found | Sort-Object Version -Descending | Select-Object -First 1
if (-not $selected) { throw 'Stable OpenSSL 3.x or 4.x not found. Install from https://slproweb.com/products/Win32OpenSSL.html or specify -OpenSSL with the full path to openssl.exe. No key generated.' }
$OpenSSL = $selected.Path
Write-Host "Using $($selected.Text)"
Write-Host "OpenSSL executable: $OpenSSL"
# Avoid accidentally creating the private key in a checkout or on a redirected network path.
$keyDirFull = [IO.Path]::GetFullPath($keyDir)
$rootFull = [IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
if ($keyDirFull.StartsWith($rootFull,[StringComparison]::OrdinalIgnoreCase) -or $keyDirFull.StartsWith('\\')) { throw 'Unsafe private key directory.' }
Write-Host "Encrypted PRIVATE key will stay here: $keyDir"
Write-Host 'Do not send the private key or its password to anyone. Keep a protected backup.'
if ((Read-Host 'Type CREATE to generate the first production update key') -cne 'CREATE') { Write-Host 'Cancelled. No key generated.'; exit 0 }
New-Item -ItemType Directory -Path $keyDir -ErrorAction Stop | Out-Null
& $OpenSSL genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -aes-256-cbc -out $private
if ($LASTEXITCODE -ne 0) { throw 'Private key creation failed. Inspect existing files before retrying; nothing overwritten.' }
& $OpenSSL pkey -in $private -pubout -out $public
if ($LASTEXITCODE -ne 0) { throw 'Public key export failed. Keep the existing private key and export it manually.' }
# Only copy the public SPKI key; File.Copy(false) will never overwrite another key.
[IO.File]::Copy($public,$dest,$false)
Write-Host "Public verification key: $dest" -ForegroundColor Green
Write-Host "PRIVATE key: $private (keep private; do not send or upload)"
Write-Host 'Backup the encrypted key and password separately; reuse this pair for future releases.'
Write-Host 'For release signing/verification, use the same OpenSSL installation on PATH.'
