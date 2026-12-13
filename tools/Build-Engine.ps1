# Windows development build. A matching MinGW-compatible toolchain and dependency prefix are required.
# For ARM64 a Windows-targeting aarch64 MinGW-compatible compiler is required; MSVC is rejected by upstream.
param(
  [Parameter(Mandatory=$true)][ValidateSet('x64','ARM64')][string]$Architecture,
  [Parameter(Mandatory=$true)][string]$ToolchainFile,
  [Parameter(Mandatory=$true)][string]$DependencyPrefix,
  [string[]]$RuntimeDll = @(),
  [string]$RuntimePrefix = '',
  [string]$NettleCompiler = ''
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$toolchain = (Resolve-Path $ToolchainFile).Path
$prefix = (Resolve-Path $DependencyPrefix).Path
$rid = if ($Architecture -eq 'ARM64') { 'win-arm64' } else { 'win-x64' }
$src = Join-Path $root "work/tigervnc-$rid"
$build = Join-Path $root "work/build-engine-$rid"
$out = Join-Path $root "build/engine-$rid"
foreach ($dir in @($src,$build,$out)) { if (Test-Path $dir) { throw "Refusing to overwrite $dir" } }
function Assert-Exit([string]$step) { if ($LASTEXITCODE -ne 0) { throw "$step failed ($LASTEXITCODE)" } }
& python (Join-Path $PSScriptRoot 'Prepare-PlcEngine.py') --output $src
Assert-Exit 'Prepare integrated PLC engine source'
& python (Join-Path $root 'tests/test_hmi_options.py') --source $src
Assert-Exit 'HMI settings source integration'
$fltkCache = Join-Path $PSScriptRoot 'cmake/Installed-FLTK13.cmake'
& cmake -S $src -B $build -G Ninja "-DPLC_FLTK_PREFIX=$prefix" -C $fltkCache "-DCMAKE_TOOLCHAIN_FILE=$toolchain" "-DCMAKE_PREFIX_PATH=$prefix" -DCMAKE_BUILD_TYPE=Release -DBUILD_VIEWER=ON -DBUILD_WINVNC=OFF -DBUILD_JAVA=OFF -DENABLE_H264=ON -DENABLE_NLS=ON -DENABLE_GNUTLS=ON -DENABLE_NETTLE=ON
Assert-Exit 'Configure PLC HMI engine'
if ($NettleCompiler) {
  & python (Join-Path $root 'tests/test_window_title.py') --source $src --compiler $NettleCompiler --work-dir (Join-Path $build 'caption-test')
  Assert-Exit 'HMI caption regression test'
  $retryProbe = Join-Path $build 'retry-policy-test.exe'
  & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/vncviewer" (Join-Path $root 'tests/retry_policy_test.cxx') -o $retryProbe
  Assert-Exit 'Compile retry policy regression test'
  & $retryProbe
  Assert-Exit 'Run retry policy regression test'
  $menuProbe = Join-Path $build 'plc-menu-text-test.exe'
  & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/vncviewer" (Join-Path $root 'tests/plc_menu_text_test.cxx') -o $menuProbe
  Assert-Exit 'Compile native HMI menu text test'
  & $menuProbe
  Assert-Exit 'Run native HMI menu text test'
  $toolbarProbe = Join-Path $build 'plc-toolbar-policy-test.exe'
  & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/vncviewer" (Join-Path $root 'tests/plc_toolbar_policy_test.cxx') -o $toolbarProbe
  Assert-Exit 'Compile floating toolbar policy test'
  & $toolbarProbe
  Assert-Exit 'Run floating toolbar policy test'
  $liveProbe = Join-Path $build 'plc-live-settings-test.exe'
  & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/vncviewer" (Join-Path $root 'tests/plc_live_settings_test.cxx') -o $liveProbe
  Assert-Exit 'Compile live HMI snapshot regression test'
  & $liveProbe
  Assert-Exit 'Run live HMI snapshot regression test'
  $authProbe = Join-Path $build 'plc-auth-text-test.exe'
  & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/vncviewer" (Join-Path $root 'tests/plc_auth_text_test.cxx') -o $authProbe
  Assert-Exit 'Compile authentication localization test'
  & $authProbe
  Assert-Exit 'Run authentication localization test'
  foreach ($name in @('plc_connection_text_test','plc_retry_text_test','plc_security_text_test')) {
    $textProbe = Join-Path $build "$name.exe"
    & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/vncviewer" (Join-Path $root "tests/$name.cxx") -o $textProbe
    Assert-Exit "Compile $name"
    & $textProbe
    Assert-Exit "Run $name"
  }
  $scaleProbe = Join-Path $build 'plc-scaling-test.exe' 
  & $NettleCompiler -std=c++11 -O2 -UNDEBUG "-I$src/vncviewer" (Join-Path $root 'tests/plc_scaling_test.cxx') -o $scaleProbe
  Assert-Exit 'Compile local scaling regression test'
  & $scaleProbe
  Assert-Exit 'Run local scaling regression test'
  $probe = Join-Path $build 'nettle-compat-test.exe'
  & $NettleCompiler -std=c++11 -UNDEBUG "-I$src/common" "-I$prefix/include" (Join-Path $root 'tests/nettle_compat_test.cxx') "-L$prefix/lib" -lnettle -o $probe
  Assert-Exit 'Compile Nettle compatibility test'
  & $probe
  Assert-Exit 'Run Nettle compatibility test'
}
& cmake --build $build --target vncviewer --parallel
Assert-Exit 'Compile PLC HMI engine'
& cmake --build $build --target translations --parallel
Assert-Exit 'Compile translations'
$exe = Join-Path $build 'vncviewer/Z-Passage-HMI.exe'
if (!(Test-Path $exe -PathType Leaf)) { throw "Compiled viewer missing: $exe" }
New-Item -ItemType Directory -Path $out | Out-Null
Copy-Item $exe $out
foreach ($dll in $RuntimeDll) {
  $file = Get-Item -LiteralPath $dll
  if ($file.PSIsContainer -or $file.Extension -ne '.dll') { throw "Expected a DLL: $dll" }
  if (Test-Path (Join-Path $out $file.Name)) { throw "Duplicate dependency: $($file.Name)" }
  Copy-Item -LiteralPath $file.FullName -Destination $out
}
if ($RuntimePrefix) {
  & python (Join-Path $PSScriptRoot 'Collect-EngineRuntime.py') --arch $Architecture --engine $out --prefix $RuntimePrefix
  Assert-Exit 'Resolve native runtime imports'
}
# The HMI uses its own gettext domain relative to its executable directory.
foreach ($mo in (Get-ChildItem (Join-Path $build 'po') -Filter '*.mo' -File)) {
  $dest = Join-Path $out "locale/$($mo.BaseName)/LC_MESSAGES"
  New-Item -ItemType Directory -Force $dest | Out-Null
  Copy-Item $mo.FullName (Join-Path $dest 'z-passage-hmi.mo')
}
& python (Join-Path $PSScriptRoot 'Verify-Windows-Binaries.py') --arch $Architecture --engine $out
Assert-Exit 'Engine architecture verification'
Copy-Item (Join-Path $src 'LICENCE.TXT') (Join-Path $out 'TigerVNC-LICENCE.txt')
Write-Host "Development engine: $out"
Write-Warning 'Dynamic runtime imports, GPL corresponding source delivery and actual Windows launch still require validation. Not an installer.'
