import importlib.util
from pathlib import Path
import tempfile
import unittest
import zipfile
ROOT = Path(__file__).resolve().parents[1]
ISS = (ROOT/'installer/Z-Passage.iss').read_text(encoding='utf-8-sig')
BUILD = (ROOT/'tools/Build-All.ps1').read_text(encoding="utf-8")
PACK = (ROOT/'tools/Build-Installer.ps1').read_text(encoding="utf-8")
COMPILE = (ROOT/'tools/Compile-Installer.ps1').read_text(encoding="utf-8")
RETRY = (ROOT/'tools/Retry-Installer.ps1').read_text(encoding="utf-8")
PROVISION = (ROOT/'tools/Provision-Inno.ps1').read_text(encoding="utf-8")
class InstallerContract(unittest.TestCase):
    def test_windows10_minimum(self):
        import xml.etree.ElementTree as ET
        manager = ROOT/'manager/ZPassage'
        project = ET.parse(manager/'ZPassage.csproj')
        self.assertIn('MinVersion=10.0.17763\n', ISS)
        self.assertEqual(project.findtext('.//TargetPlatformMinVersion'), '10.0.17763.0')
        self.assertEqual(project.findtext('.//SupportedOSPlatformVersion'), '10.0.17763.0')
        self.assertEqual(project.findtext('.//TargetFramework'), 'net8.0-windows10.0.19041.0')
        self.assertIn('maxversiontested Id="10.0.17763.0"', (manager/'app.manifest').read_text(encoding="utf-8"))
        for filename in ('MainWindow.xaml.cs', 'SettingsEditorWindow.cs', 'PersistentMaterialBackdrop.cs'):
            self.assertIn('OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000)', (manager/filename).read_text(encoding="utf-8"))
    def test_architecture(self):
        for s in ('#define AllowedArch "arm64"', '#define AllowedArch "x64compatible"', 'ArchitecturesAllowed={#AllowedArch}', 'ArchitecturesInstallIn64BitMode={#AllowedArch}', 'PreviousArch', 'CompareText(PreviousArch,'):
            self.assertIn(s, ISS)
        self.assertIn('--manager $manager --with-engine', PACK)
    def test_icons(self):
        self.assertIn('SetupIconFile={#IconFile}', ISS)
        self.assertIn('UninstallDisplayIcon={app}\\Assets\\Z-Passage.ico,0', ISS)
        self.assertIn('IconFilename: "{app}\\Assets\\Z-Passage.ico"', ISS)
        self.assertTrue((ROOT/'manager/ZPassage/Assets/Z-Passage.ico').is_file())
    def test_named_uninstall_shortcut_and_stable_log_directory(self):
        self.assertIn('UninstallFilesDir={app}\\Uninstall', ISS)
        line=next(l for l in ISS.splitlines() if l.startswith('Name: "{app}\\Uninstall Z-Passage"'))
        self.assertIn('Filename: "{uninstallexe}"',line)
        self.assertIn('IconFilename: "{app}\\Assets\\Z-Passage.ico"',line)
        self.assertNotIn('unins000.exe',ISS.lower())
        self.assertIn("RegQueryStringValue(HKLM64, UninstallKey, 'UninstallString', UninstallCommand)",ISS)
        self.assertIn("AddBackslash(InstalledLocation) + 'Uninstall\\'",ISS)
        self.assertIn("CustomMessage('UninstallLayout')",ISS)
        self.assertNotIn('RenameFile(',ISS)

    def test_start_menu_optional_and_default_selected(self):
        line=next(l for l in ISS.splitlines() if l.startswith('Name: "{commonprograms}'))
        self.assertIn('Z-Passage"',line)
        self.assertIn('Parameters: "--manager"',line)
        self.assertIn('Tasks: startmenuicon',line)
        tasks=ISS.split('[Tasks]\n',1)[1].split('[',1)[0]
        start=next(l for l in tasks.splitlines() if 'startmenuicon' in l)
        desktop=next(l for l in tasks.splitlines() if 'desktopicon' in l)
        self.assertNotIn('unchecked',start)
        self.assertIn('unchecked',desktop)
        self.assertIn('UsePreviousTasks=yes',ISS)
        self.assertLess(ISS.index("if not WizardIsTaskSelected('startmenuicon')"),ISS.index('CreateShellLink(LinkPath'))
        self.assertIn('DeleteFile(LinkPath)',ISS)
        self.assertIn("WizardIsTaskSelected('desktopicon')",ISS)
        self.assertNotIn('Check:',line)
        self.assertIn('FileExists(LinkPath)',ISS)
        self.assertIn('CreateShellLink(LinkPath',ISS)
        self.assertIn('Start menu shortcut verified:',ISS)
    def test_safe_upgrade(self):
        self.assertIn('UsePreviousAppDir=yes', ISS)
        self.assertIn('CloseApplications=no', ISS)
        self.assertIn('RestartApplications=no', ISS)
        self.assertEqual(ISS.split('[UninstallDelete]\n',1)[1].split('[',1)[0].strip(), 'Type: files; Name: "{commonprograms}\\Z-Passage.lnk"')
        self.assertNotIn('{localappdata}', ISS.split('function InitializeUninstall()',1)[0].lower())
        uninstall, setup = ISS.split('function InitializeUninstall()',1)[1].split('function InitializeSetup()',1)
        self.assertNotIn('{localappdata}', setup.lower())
        self.assertIn("SuppressibleMsgBox(CustomMessage('RemoveUserData'), mbConfirmation,",uninstall)
        self.assertIn('MB_YESNO or MB_DEFBUTTON2',uninstall)
        self.assertIn('if CurUninstallStep <> usUninstall then Exit;',uninstall)
        self.assertIn('DelTree(DataDir, True, True, True)',uninstall)
        self.assertIn("DataDir := Parent + '\\Z-Passage';",uninstall)
        self.assertIn('Parameters: "--manager"', ISS)
    def test_build_order(self):
        self.assertLess(BUILD.index('$iscc = Ensure-InnoSetup'), BUILD.index('Build-Engine.ps1'))
        self.assertLess(BUILD.index('Build-Manager.ps1'), BUILD.index('Build-Installer.ps1'))
        self.assertIn('Get-FileHash -LiteralPath $expected -Algorithm SHA256', COMPILE)
        self.assertIn('Compile-Installer.ps1', PACK)
        self.assertIn('if ($LASTEXITCODE -ne 0)', PACK)
        self.assertIn('installer-notices-$rid', BUILD)
    def test_resource_update_retry(self):
        self.assertIn("$env:LOCALAPPDATA 'Zele-Tech/BuildCache/installer-staging'", COMPILE)
        self.assertIn('$attempt -le 3', COMPILE)
        self.assertIn("[guid]::NewGuid()", COMPILE)
        self.assertIn('/O$stage', COMPILE)
        self.assertIn('EndUpdateResource failed|Resource update error', COMPILE)
        self.assertLess(COMPILE.index('if ($exitCode -eq 0)'), COMPILE.index('$completed = $candidate'))
        self.assertLess(COMPILE.index('Get-FileHash -LiteralPath $partial'), COMPILE.index('Move-Item -LiteralPath $partial'))
        self.assertIn('iscc.log', COMPILE)
    def test_installer_only(self):
        self.assertIn('Retry-Installer.ps1', BUILD)
        self.assertIn('FileMajorPart', RETRY)
        self.assertIn('Existing compiled manager version does not match the source', RETRY)
        self.assertIn('--manager $manager --with-engine', RETRY)
        self.assertIn('Compile-Installer.ps1', RETRY)
        for forbidden in ('Build-Engine.ps1', 'Build-Manager.ps1', 'Ensure-MsysTarget', 'Test-ManagerGui.ps1'):
            self.assertNotIn(forbidden, RETRY)
    def test_version_read_with_multiple_property_groups(self):
        import xml.etree.ElementTree as ET
        project = ET.parse(ROOT/'manager/ZPassage/ZPassage.csproj')
        # Simulate future unrelated MSBuild property groups without reintroducing a build mode.
        ET.SubElement(project.getroot(), 'PropertyGroup')
        self.assertGreater(len(project.findall('./PropertyGroup')), 1)
        versions=[n.text for n in project.findall('./PropertyGroup/Version')]
        self.assertEqual(len(versions),1)
        self.assertRegex(versions[0],r'^\d+\.\d+\.\d+$')
        manifest=ET.parse(ROOT/'manager/ZPassage/app.manifest')
        self.assertEqual(manifest.getroot().find('{urn:schemas-microsoft-com:asm.v1}assemblyIdentity').get('version'),versions[0]+'.0')
        for script in (PACK, RETRY):
            self.assertIn("SelectNodes('/Project/PropertyGroup/Version')", script)
            self.assertIn('$versionNodes.Count -ne 1', script)
            self.assertIn('$versionNodes[0].InnerText.Trim()', script)
            self.assertNotIn('$project.Project.PropertyGroup.Version', script)
    def test_retry_can_regenerate_missing_notices(self):
        self.assertIn("Join-Path $PSScriptRoot 'Build-Installer.ps1'", RETRY)
        self.assertIn('Move-Item -LiteralPath $notices -Destination $archive', RETRY)
        self.assertNotIn('Existing installer notices missing', RETRY)
        self.assertLess(RETRY.index('Existing compiled manager version does not match'), RETRY.index("Join-Path $PSScriptRoot 'Build-Installer.ps1'"))
    def test_dependency(self):
        self.assertIn('Inno Setup $major', PROVISION)
        self.assertIn('Registry64', PROVISION)
        self.assertIn('C:\\My Software', PROVISION)
        self.assertIn('if ($iscc) { return $iscc }', PROVISION)
        self.assertIn('Require-Install', PROVISION)
        self.assertIn('Get-AuthenticodeSignature', PROVISION)
        self.assertIn('is-7_1_1/innosetup-7.1.1-x64.exe', PROVISION)
    def test_compiler_probe(self):
        self.assertIn('function Test-InnoCompiler', PROVISION)
        self.assertIn('ArchitecturesAllowed=x64compatible or arm64', PROVISION)
        self.assertIn('ArchitecturesInstallIn64BitMode=x64compatible or arm64', PROVISION)
        self.assertIn('-DProbe=1', PROVISION)
        self.assertIn('WaitForExit(120000)', PROVISION)
        self.assertIn('$exitCode = $process.ExitCode', PROVISION)
        self.assertIn('$null -ne $exitCode -and $exitCode -eq 0', PROVISION)
        self.assertNotIn('FileMajorPart', PROVISION)
        self.assertIn('if ($found -or $registered)', PROVISION)
        self.assertIn('No automatic reinstall', PROVISION)
        self.assertIn('UninstallString', PROVISION)
        self.assertIn('App Paths', PROVISION)
        self.assertIn('Inno Setup $major*', PROVISION)
        self.assertIn('ISCC override is not a working compiler', PROVISION)
    def test_native_process_probe(self):
        probe=PROVISION.split('function Get-InnoPathFromCommand')[0]
        self.assertIn('New-Object System.Diagnostics.ProcessStartInfo', probe)
        self.assertIn('New-Object System.Diagnostics.Process\n', probe)
        self.assertIn('$start.UseShellExecute = $false', probe)
        self.assertIn('$process.Start()', probe)
        self.assertNotIn('$process = Start-Process', probe)
        self.assertNotIn('$process.Refresh()', probe)
        self.assertLess(probe.index('StandardOutput.ReadToEndAsync()'), probe.index('WaitForExit(120000)'))
        self.assertLess(probe.index('StandardError.ReadToEndAsync()'), probe.index('WaitForExit(120000)'))
        self.assertIn('Write-Host $stdoutText', probe)
        self.assertIn('Write-Host $stderrText', probe)
        self.assertIn('ISCC probe exit code: $exitCode', probe)
        self.assertIn('if ($timedOut)', probe)
        self.assertIn('Length -gt 1024', probe)
        self.assertIn('$process.Dispose()', probe)
    def test_source_archive(self):
        spec=importlib.util.spec_from_file_location('pack',ROOT/'tools/Pack-InstallerSource.py')
        mod=importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
        with tempfile.TemporaryDirectory() as temp:
            out=Path(temp)/'source.zip'; mod.pack(ROOT,out)
            with zipfile.ZipFile(out) as z:
                names=z.namelist(); self.assertIsNone(z.testzip())
                for relative in ('BUILD.cmd','upstream/tigervnc-1.16.2.zip','patches/0010-configurable-reconnect.patch','installer/Z-Passage.iss','tools/Compile-Installer.ps1','tools/Retry-Installer.ps1','docs/BUILD.md','engine-source/vncviewer/PlcNativeDialog.h','engine-source/LICENCE.TXT'):
                    self.assertIn(ROOT.name+'/'+relative,names)
                self.assertFalse(any(set(Path(n).parts)&mod.SKIP for n in names))
            with self.assertRaises(FileExistsError): mod.pack(ROOT,out)
if __name__=='__main__': unittest.main()
