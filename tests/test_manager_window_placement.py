"""Source guard against introducing competing window geometry owners. Not a GUI test."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
A=(M/'ManagerWindowActivation.cs').read_text(encoding="utf-8")
W=(M/'MainWindow.xaml.cs').read_text(encoding="utf-8")
T=(M/'TrayIcon.cs').read_text(encoding="utf-8")
class NativeManagerWindow(unittest.TestCase):
    def test_no_geometry_repair_or_minimize_subclass(self):
        self.assertFalse((M/'ManagerWindowPlacement.cs').exists())
        for token in ('SetWindowPlacement','SetWindowPos','SetWindowSubclass','DefSubclassProc','WmSysCommand','QueueRestore','beforeHide','lastVisible','TryEnqueue'):
            self.assertNotIn(token,A)
        self.assertNotIn('ManagerWindowPlacement',W+T)
    def test_initial_size_only(self):
        self.assertEqual(W.count('AppWindow.Resize('),1)
        self.assertNotIn('AppWindow.Move',W)
        self.assertNotIn('SetTitleBar(',W)
        self.assertNotIn('ExtendsContentIntoTitleBar = true',W)
        self.assertNotIn('IntegratedTitleBar',(M/'MainWindow.xaml').read_text(encoding="utf-8"))
    def test_explicit_reveal_preserves_visible_windows(self):
        self.assertIn('if (IsIconic(hwnd)) ShowWindow(hwnd, SwRestore);',A)
        self.assertIn('else if (!IsWindowVisible(hwnd)) ShowWindow(hwnd, SwShow);',A)
        self.assertIn('SetForegroundWindow(hwnd);',A)
        self.assertIn('activation.Trace("Tray show requested"); activation.Show();',T)
        self.assertIn('ThreadPool.RegisterWaitForSingleObject(signal',W)
        self.assertIn('activationWait?.Unregister(null)',W)
        self.assertNotIn('signal.WaitOne(0)',W)
        self.assertIn('activation.Trace("Secondary manager launch requested"); activation.Show();',W)
        self.assertIn('activation.Hide()',T)
    def test_tray_message_is_separate(self):
        self.assertIn('RegisterWindowMessage("ZeleTech.ZPassage.TrayCallback.v1")',T)
        self.assertNotIn('0x8001',T)
        self.assertIn('message == callbackMessage',T)
        self.assertIn('return DefSubclassProc(h, message, wp, lp);',T)
        self.assertNotIn('catch { Show(); }',T)
    def test_diagnostic_is_read_only_opt_in(self):
        self.assertIn('if (activation.TraceEnabled)',W)
        self.assertIn('AppWindow.Changed += (_, _) => activation.Trace(',W)
        self.assertIn('Z_PASSAGE_TRACE_WINDOW',A)
        self.assertIn('GetWindowPlacement(hwnd, ref p)',A)
        self.assertIn('if (!TraceEnabled) return;',A)
        self.assertNotIn('VerifyRoundTripAsync',W+A)
    def test_gui_is_separate_from_packaging(self):
        build = (R/'tools/Build-Manager.ps1').read_text(encoding="utf-8")
        allbuild = (R/'tools/Build-All.ps1').read_text(encoding="utf-8")
        diagnostic = (R/'tools/Test-ManagerGui.ps1').read_text(encoding="utf-8")
        app = (M/'App.xaml.cs').read_text(encoding="utf-8")
        self.assertNotIn('Start-Process',build)
        self.assertNotIn('Test-ManagerGui.ps1',allbuild)
        self.assertIn('GUI runtime not tested',allbuild)
        self.assertIn('if (!extended) { success(); return; }',W)
        self.assertIn('--test-manager-ui',app)
        self.assertIn('--smoke-test-manager',diagnostic)
        self.assertIn('--test-manager-ui',diagnostic)
        self.assertIn('catch (Exception e) { failure(e); }',W)
if __name__=='__main__': unittest.main()
