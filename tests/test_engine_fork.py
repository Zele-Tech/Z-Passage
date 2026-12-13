from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
E=ROOT/'engine-source'; V=E/'vncviewer'
class EngineFork(unittest.TestCase):
    def test_binary_contract(self):
        for f in ('manager/ZPassage/LaunchContract.cs','tools/Build-Engine.ps1','tools/Build-Manager.ps1','tools/Collect-EngineRuntime.py','tools/Verify-Windows-Binaries.py'):
            s=(ROOT/f).read_text(encoding="utf-8");self.assertIn('Z-Passage-HMI.exe',s)
        self.assertIn('OUTPUT_NAME "Z-Passage-HMI"',(V/'CMakeLists.txt').read_text(encoding="utf-8"))
        rc=(V/'vncviewer.rc.in').read_text(encoding="utf-8")
        for t in ('"FileDescription", "Z-Passage HMI','"OriginalFilename", "Z-Passage-HMI.exe','Copyright (C) 1999-2026 TigerVNC team'):
            self.assertIn(t,rc)
    def test_isolation(self):
        main=(V/'vncviewer.cxx').read_text(encoding="utf-8"); params=(V/'parameters.cxx').read_text(encoding="utf-8"); dirs=(E/'common/core/xdgdirs.cxx').read_text(encoding="utf-8")
        self.assertIn('Zele-Tech-Z-Passage-HMI',dirs)
        self.assertNotIn('TigerVNC',dirs)
        self.assertNotIn('Software\\\\TigerVNC',params)
        self.assertNotIn('initFileLogger(',main)
        self.assertIn('#ifndef WIN32\n  /* Load the default parameter settings */',main)
        self.assertIn('if (!plcPersistentWindow || listenMode',main)
        self.assertIn('#ifndef WIN32\n    if (vncServerName[0]',main)
        self.assertIn('fl_message_title_default("Z-Passage");',main)
    def test_security_fail_closed(self):
        s=(V/'UserDialog.cxx').read_text(encoding="utf-8"); dialog=s.split('bool UserDialog::showMsgBox',1)[1]
        self.assertIn('MB_YESNO|MB_DEFBUTTON2',dialog)
        self.assertIn('MB_OKCANCEL|MB_DEFBUTTON2',dialog)
        self.assertIn('text,buttons|icon',dialog)
        self.assertIn('return result==IDYES || result==IDOK;',dialog)
        self.assertIn('MessageBoxW(owner,text.c_str()', (V/'PlcNativeDialog.h').read_text(encoding="utf-8"))
    def test_owned_upgrade(self):
        s=(ROOT/'installer/Z-Passage.iss').read_text(encoding='utf-8-sig')
        self.assertIn('Type: filesandordirs; Name: "{app}\\engine"',s)
        self.assertIn("Name = ''Z-Passage-HMI.exe''",s)
        self.assertIn('IsInstalledImage(ImagePath, AppDir)',s)
        self.assertNotIn('Software\\TigerVNC',s)
        self.assertIn('PrepareToInstall(var NeedsRestart: Boolean)',s)
        self.assertIn('Check: OwnInstalledPayload',s)
        self.assertIn('InstallLocation',s)
    def test_build_source(self):
        self.assertIn('Prepare-PlcEngine.py',(ROOT/'tools/Build-Engine.ps1').read_text(encoding="utf-8"))
        self.assertIn('engine-source',(ROOT/'tools/Pack-InstallerSource.py').read_text(encoding="utf-8"))
        self.assertIn('GPL',(V/'PlcNativeDialog.h').read_text(encoding="utf-8"))
        self.assertTrue((E/'LICENCE.TXT').is_file())
if __name__=='__main__':unittest.main()
