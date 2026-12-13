"""Static source wiring; not an installer or Windows runtime test."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
W=(M/'MainWindow.xaml.cs').read_text(encoding="utf-8")
H=(M/'MaintenanceShutdown.cs').read_text(encoding="utf-8")
I=(R/'installer/Z-Passage.iss').read_text(encoding='utf-8-sig')
P=(R/'patches/0019-plc-maintenance-shutdown-branding.patch').read_text(encoding="utf-8")
class MaintenanceTests(unittest.TestCase):
    def test_protocol_identity(self):
        name='ZeleTech.ZPassage.MaintenanceClose.v1'
        for source in (H,I,P): self.assertIn(name,source)
        self.assertIn('message == WmQueryEndSession) return 1;',H)
        self.assertIn('message == WmEndSession && wp != 0',H)
        self.assertIn('msg==WM_ENDSESSION && wp',P)
        self.assertIn('disconnect(); return 0;',P)
    def test_manager_shutdown_bypasses_tray(self):
        self.assertIn('new MaintenanceShutdown(WindowNative.GetWindowHandle(this), RequestMaintenanceExit)',W)
        self.assertIn('if (!exiting && tray?.IsAvailable == true)',W)
        block=W.split('private void RequestMaintenanceExit()',1)[1].split('private void ConfigureTray()',1)[0]
        self.assertLess(block.index('exiting = true;'),block.index('DispatcherQueue.TryEnqueue(() => Close())'))
        self.assertIn('maintenance.Dispose()',W)
        self.assertIn('SetWindowSubclass(hwnd, callback, SubclassId, 0)',H)
        self.assertIn('RemoveWindowSubclass(hwnd, callback, SubclassId)',H)
        for name in ('WM_SIZE','SetWindowPlacement','SetWindowPos','ShowWindow','WM_SYSCOMMAND'):
            self.assertNotIn(name,H)
    def test_installer_scope_and_confirmed_exit(self):
        for name in ('CompareText(ImagePath, ManagerPath) = 0','CompareText(ImagePath, EnginePath) = 0','Pids.IndexOf(IntToStr(Pid)) >= 0','PlcPostMessage(Wnd, MsgId, 0, 0)','PrepareToInstall(var NeedsRestart: Boolean)','InitializeUninstall(): Boolean','Problem := CloseInstalledApplications;','CloseApplications=no','RestartApplications=no'):
            self.assertIn(name,I)
        self.assertLess(I.index('SuppressibleMsgBox(CustomMessage(\'CloseForMaintenance\')'),I.index('RequestMaintenanceClose(Pids);'))
        self.assertIn('for I := 1 to 16 do',I)
        self.assertIn('Maintenance: installed Z-Passage processes have exited.',I)
        for name in ('taskkill','CloseApplications=force'):
            self.assertNotIn(name,I)
    def test_fallback_only_after_consent_and_grace(self):
        close=I.split('function CloseInstalledApplications: String;',1)[1].split('function PrepareToInstall',1)[0]
        self.assertLess(close.index("SuppressibleMsgBox(CustomMessage('CloseForMaintenance')"),close.index('RequestMaintenanceClose(Pids);'))
        self.assertLess(close.index('for I := 1 to 16 do'),close.index('StopVerifiedRemaining(Pids, AppDir);'))
        self.assertLess(close.index('StopVerifiedRemaining(Pids, AppDir);'),close.index('for I := 1 to 10 do'))
        self.assertIn('installed Z-Passage processes have exited after fallback.',close)
    def test_fallback_uses_verified_handle(self):
        block=I.split('procedure StopVerifiedRemaining',1)[1].split('function InstalledProcesses',1)[0]
        self.assertIn('Handle := PlcOpenProcess($00101001, 0, Pid)',block)
        self.assertLess(block.index('ImagePath := ProcessImagePath(Handle)'),block.index('if IsInstalledImage(ImagePath, AppDir) then'))
        self.assertLess(block.index('if IsInstalledImage(ImagePath, AppDir) then'),block.index('PlcTerminateProcess(Handle, 1)'))
        self.assertIn('PlcWaitProcess(Handle, 2000)',block)
        self.assertIn('finally\n        PlcCloseHandle(Handle)',block)
        self.assertIn('QueryFullProcessImageNameW@kernel32.dll',I)
        self.assertIn('Setup will first request a normal exit',I)
        self.assertIn('CloseApplications=no',I)
    def test_branding_preserves_attribution(self):
        self.assertIn('+            VALUE "FileDescription", "Z-Passage HMI',P)
        self.assertIn('+            VALUE "ProductName", "Z-Passage',P)
        self.assertIn('Based on TigerVNC 1.16.2 (GPL)',P)
        self.assertIn('LegalCopyright", "Copyright (C) 1999-2026 TigerVNC team',P)
        self.assertNotIn('-            VALUE "LegalCopyright"',P)
if __name__=='__main__': unittest.main()
