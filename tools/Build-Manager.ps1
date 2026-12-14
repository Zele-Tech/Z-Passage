# Development build only. Requires Windows, Visual Studio 2022 with WinUI/.NET desktop workload and .NET 8 SDK.
param([ValidateSet('x64','ARM64')][string]$Architecture = 'x64', [string]$EngineDirectory = '', [string]$MSBuildPath = 'msbuild')
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'manager/ZPassage/ZPassage.csproj'
$rid = if ($Architecture -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$out = Join-Path $root "build/manager-$rid"
if (Test-Path $out) { throw "Output exists: $out (remove manually before rebuilding)" }
$verify = Join-Path $PSScriptRoot 'Verify-Windows-Binaries.py'
if ($EngineDirectory) {
  & python $verify --arch $Architecture --engine $EngineDirectory
  if ($LASTEXITCODE -ne 0) { throw 'Engine architecture gate failed' }
}
# Use Visual Studio Developer PowerShell (MSBuild, not Linux dotnet, for native XAML targets).
& $MSBuildPath $project /restore /t:Publish /p:Configuration=Release /p:Platform=$Architecture /p:RuntimeIdentifier=$rid "/p:PublishDir=$out/" /p:SelfContained=true /p:WindowsAppSDKSelfContained=true /p:DebugType=none /p:DebugSymbols=false "/p:PathMap=$root=/_/Z-Passage"
if ($LASTEXITCODE -ne 0) { throw "WinUI build failed ($Architecture)" }
# Unpackaged WinUI SDK can omit project PRI/XBF from Publish (WindowsAppSDK #6720).
# Use only the exact target's freshly built output, never a different RID or an old publish.
$compiled = Join-Path (Split-Path -Parent $project) "bin/$Architecture/Release/net8.0-windows10.0.19041.0/$rid"
& python (Join-Path $PSScriptRoot 'Publish-XamlResources.py') --compiled $compiled --publish $out
if ($LASTEXITCODE -ne 0) { throw 'WinUI application resource publication failed' }
$assets = Join-Path $out 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null
Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $project) 'Assets/Z-Passage.ico') -Destination $assets -Force
# Keep the header PNG outside the WinUI project and its automatic PRI resource items.
$headerSource = Join-Path $root 'branding/HeaderIcon.png'
$headerDestination = Join-Path $assets 'HeaderIcon.png'
Copy-Item -LiteralPath $headerSource -Destination $headerDestination -Force
if ((Get-FileHash -LiteralPath $headerSource -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $headerDestination -Algorithm SHA256).Hash) { throw 'Header icon publication integrity check failed' }

# Google mark supplied by the project owner; copied without recoloring.
$googleMark = Join-Path $root 'branding/GoogleG.png'
if (!(Test-Path -LiteralPath $googleMark -PathType Leaf)) { throw 'Google sign-in mark missing' }
$googleDestination = Join-Path $assets 'GoogleG.png'
Copy-Item -LiteralPath $googleMark -Destination $googleDestination -Force
if ((Get-FileHash -LiteralPath $googleMark -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $googleDestination -Algorithm SHA256).Hash) { throw 'Google mark publication integrity check failed' }
# Public release verification key only; private signing material is never packaged.
$updateKey = Join-Path $root 'branding/update-public.pem'
if (Test-Path -LiteralPath $updateKey -PathType Leaf) {
  $keyText = Get-Content -LiteralPath $updateKey -Raw
  if ($keyText -cnotmatch '^-----BEGIN PUBLIC KEY-----\s+[A-Za-z0-9+/=\r\n]+-----END PUBLIC KEY-----\s*$' -or (Get-Item -LiteralPath $updateKey).Length -gt 16384) { throw 'Expected public update key only' }
  & python (Join-Path $PSScriptRoot 'Pack-InstallerSource.py') --verify-update-key
  if ($LASTEXITCODE -ne 0) { throw 'Update public key verification failed' }
  $updateDestination = Join-Path $assets 'update-public.pem'
  Copy-Item -LiteralPath $updateKey -Destination $updateDestination -Force
  if ((Get-FileHash -LiteralPath $updateKey -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $updateDestination -Algorithm SHA256).Hash) { throw 'Update key publication integrity check failed' }
}
# Optional distributor-provided Desktop OAuth configuration. Never package tokens or a Web client.
# The private staging directory is excluded from corresponding-source archives.
$oauth = Join-Path $root 'credentials/google-oauth.production.json'
if (Test-Path -LiteralPath $oauth -PathType Leaf) {
  if ((Get-Item -LiteralPath $oauth).Length -gt 65536) { throw 'Invalid desktop OAuth configuration size' }
  $client = Get-Content -LiteralPath $oauth -Raw | ConvertFrom-Json
  if (!$client.installed -or $client.web -or $client.type -or $client.installed.client_id -cnotmatch '^[0-9]+-[A-Za-z0-9_-]+\.apps\.googleusercontent\.com$' -or $client.installed.client_secret -cnotmatch '^[A-Za-z0-9_-]{1,512}$') { throw 'Expected Google Desktop OAuth configuration' }
  $oauthDestination = Join-Path $out 'google-oauth.local.json'
  Copy-Item -LiteralPath $oauth -Destination $oauthDestination
  if ((Get-FileHash -LiteralPath $oauth -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $oauthDestination -Algorithm SHA256).Hash) { throw 'OAuth publication integrity check failed' }
  Write-Host 'Desktop OAuth configuration included (not a user token).'
}

if ($EngineDirectory) {
  if (!(Test-Path (Join-Path $EngineDirectory 'Z-Passage-HMI.exe'))) { throw 'Missing patched engine' }
  New-Item -ItemType Directory -Path (Join-Path $out 'engine') | Out-Null
  Copy-Item (Join-Path $EngineDirectory '*') (Join-Path $out 'engine') -Recurse
  & python $verify --arch $Architecture --manager $out --with-engine
  if ($LASTEXITCODE -ne 0) { throw 'Combined architecture gate failed' }
  Write-Warning 'Core PE architectures verified; runtime not verified. Not a release.'
} else {
  & python $verify --arch $Architecture --manager $out
  if ($LASTEXITCODE -ne 0) { throw 'Manager architecture gate failed' }
  Write-Warning 'Manager only. Connect is unavailable until a patched engine is supplied.'
}
# GUI automation is deliberately separate from compilation/packaging.
Write-Host 'GUI runtime: NOT TESTED (optional Test-ManagerGui.ps1; no automatic window manipulation).'
Write-Host "Development output: $out"
