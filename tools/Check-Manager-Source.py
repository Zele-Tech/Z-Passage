#!/usr/bin/env python3
"""Static contract checks only; cannot replace Windows C#/XAML compilation."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET
root = Path(__file__).resolve().parents[1]
manager = root / 'manager/ZPassage'
for file in [*manager.glob('*.xaml'), *manager.glob('*.csproj'), manager/'app.manifest']:
    ET.parse(file)
    print('XML parsed:', file.name)
for file in manager.glob('*.xaml'):
    code = '\n'.join(p.read_text(encoding='utf-8') for p in [file.with_suffix('.xaml.cs'), *sorted(manager.glob(file.stem + '.*.cs'))] if p.is_file())
    for element in ET.parse(file).iter():
        for attr in ('Click', 'DoubleTapped', 'TextChanged', 'KeyDown', 'SizeChanged'):
            if attr in element.attrib:
                handler = element.attrib[attr]
                assert re.search(r'\b' + re.escape(handler) + r'\s*\(', code), handler
print('Declared XAML event handler names found in source')
project = (manager/'ZPassage.csproj').read_text(encoding='utf-8')
assert '<UseWinUI>true</UseWinUI>' in project and 'win-x64;win-arm64' in project
assert '<WindowsAppSDKSelfContained>true</WindowsAppSDKSelfContained>' in project
assert all('WebView' not in p.read_text(encoding='utf-8') for p in [*manager.glob('*.xaml'), *manager.glob('*.csproj'), *manager.glob('*.cs')])
launcher = (manager/'LaunchContract.cs').read_text(encoding='utf-8')
patches = '\n'.join(p.read_text(encoding='utf-8') for p in sorted((root/'patches').glob('*.patch')))
for flag in ('PLCPersistentWindow', 'PLCPreviewPath', 'PLCProfileName', 'PLCProtectedPasswordPath', 'PLCProfileId', 'PLCDiagnosticsPath', 'PLCLanguage', 'PLCAutoReconnect', 'PLCRetrySeconds', 'PLCRetryLimit', 'PLCStartupFullscreen'):
    assert '"-' + flag + '=' in launcher and '"' + flag + '"' in patches, flag
assert 'start.Environment.Remove("VNC_PASSWORD")' in launcher
assert 'ProtectedData.Protect' in (manager/'ProfileStore.cs').read_text(encoding='utf-8')
assert 'CryptUnprotectData' in patches
assert 'shortcut.Arguments = "--plc " + profile.Id' in launcher
print('Source contract checks PASS (NOT compiler, DPAPI or GUI runtime tests)')

# V0.7 bridge: both peers must use the same named event contract.
signals = (manager/'SessionSignals.cs').read_text(encoding='utf-8')
for suffix in ('Session','Alive','Connected','Retrying','Failed','Paused','Stopped','RefreshPreview'):
    assert '"'+suffix+'"' in signals and '".'+suffix+'"' in patches, suffix
assert 'Shell_NotifyIconW' in (manager/'TrayIcon.cs').read_text(encoding='utf-8')
assert 'WaitForSingleObject(lock, 0)' in patches and 'ReleaseMutex(lock)' in patches
assert 'restorePlcPlacement' in patches and 'savePlcPlacement' in patches
assert 'requestPreview' in patches and 'refreshFramebuffer();' in patches
version = ET.parse(manager/'ZPassage.csproj').findtext('./PropertyGroup/Version')
assert version and re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+', version)
assert ET.parse(manager/'app.manifest').getroot().find('{urn:schemas-microsoft-com:asm.v1}assemblyIdentity').get('version') == version + '.0'
assert 'x:Name="VersionLabel"' in (manager/'MainWindow.xaml').read_text(encoding='utf-8')
assert 'VersionLabel.Text = DisplayUpdateVersion(InstalledUpdateVersion)' in (manager/'MainWindow.xaml.cs').read_text(encoding='utf-8')
print('IPC, tray, placement and version source checks PASS (static only)')
assert 'DiagnosticsPath' in launcher and 'ShowDiagnostics' in (manager/'MainWindow.xaml.cs').read_text(encoding='utf-8')
assert 'checkStartupTimeout' in patches and 'h264_decode_error' in patches
print('V0.8 diagnostics and startup/codec source checks PASS (static only)')

assert "toggle_plc_retry" in patches and "RetryGate" in patches and "setRetryControl(false, false)" in patches
print("V0.9 pause/resume source checks PASS (static only)")

# V1.00.5 startup contract (static, not WinUI runtime).
ns = {'x': 'http://schemas.microsoft.com/winfx/2006/xaml/presentation'}
app = ET.parse(manager/'App.xaml')
merged = app.find('x:Application.Resources/x:ResourceDictionary/x:ResourceDictionary.MergedDictionaries', ns)
assert merged is not None and list(merged)[0].tag == '{using:Microsoft.UI.Xaml.Controls}XamlControlsResources'
assert '{StaticResource ' not in (manager/'MainWindow.xaml').read_text(encoding='utf-8')
assert '--smoke-test-manager' in (manager/'App.xaml.cs').read_text(encoding='utf-8')
assert 'Root.Loaded +=' in (manager/'MainWindow.xaml.cs').read_text(encoding='utf-8')
assert 'PASS: MainWindow visual tree loaded' in (root/'tools/Test-ManagerGui.ps1').read_text(encoding='utf-8')
print('V1.00.5 startup contract PASS (static only)')
