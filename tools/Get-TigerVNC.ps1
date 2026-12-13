# Run on a Windows development computer with Git and internet access.
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
$Target = Join-Path $Root 'upstream\tigervnc'
if (Test-Path $Target) { throw "Upstream already exists; do not overwrite local patches: $Target" }
New-Item -ItemType Directory -Force (Split-Path -Parent $Target) | Out-Null
& git clone --branch v1.16.2 --depth 1 https://github.com/TigerVNC/tigervnc.git $Target
if ($LASTEXITCODE -ne 0) { throw 'TigerVNC clone failed' }
$Commit = & git -C $Target rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $Commit -notlike 'b555312*') { throw "Unexpected upstream commit: $Commit" }
Write-Host "TigerVNC source fetched: $Commit. Review upstream licence and build instructions before integration."
