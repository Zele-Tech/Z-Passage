"""Static wiring checks; actual logon, shell registration and WinUI tests run on Windows."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
S=(M/'StartupSettings.cs').read_text(encoding="utf-8")
A=(M/'App.xaml.cs').read_text(encoding="utf-8")
W=(M/'MainWindow.xaml.cs').read_text(encoding="utf-8")
I=(R/'installer/Z-Passage.iss').read_text(encoding='utf-8-sig')
P=(R/'patches/0011-startup-fullscreen.patch').read_text(encoding="utf-8")
class StartupContract(unittest.TestCase):
    def test_defaults_and_storage(self):
        self.assertIn('public bool StartManager { get; init; }',S)
        self.assertIn('Devices { get; init; } = new();',S)
        self.assertIn('0, 5, 10, 30, 60',S)
        self.assertIn('startup-v1.json',S)
        self.assertNotIn('StartupSettings', (M/'ProfileStore.cs').read_text(encoding="utf-8"))
        self.assertIn('ProfileStore.AtomicWrite',S)
    def test_startup_link_guard(self):
        for key in ('SpecialFolder.Startup','Z-Passage.dll','0.28.0.0','--startup','FileMajorPart','FileMinorPart','FileBuildPart','FilePrivatePart','!settings.Needed(store.Load())','File.Delete(link)'):
            self.assertIn(key,S)
        self.assertNotIn('ExecutionPolicy',S)
        self.assertNotIn('ProtectedPassword',S)
    def test_independent_plan(self):
        self.assertIn('OrderBy(p => p.Value.DelaySeconds)',S)
        self.assertIn('initial.Plan(store.Load())',A)
        self.assertIn('watch.Elapsed',A)
        self.assertIn('SessionSignals.Read(profile.Id) != SessionState.Offline',A)
        self.assertIn('LaunchContract.Open(store, profile, current.Fullscreen, requireStartupConsent:true)',A)
        self.assertIn('RunStartup(store); Exit(); return;',A)
        self.assertIn('start.ArgumentList.Add("--startup-manager")',A)
    def test_manager_tray_activation(self):
        self.assertIn('AcquireManager(!startupManager)',A)
        self.assertIn('managerActivation.Set()',A)
        self.assertIn('manager.WatchActivation',A)
        self.assertIn('if (hidden && tray?.IsAvailable == true) tray.Hide()',W)
        self.assertIn('ThreadPool.RegisterWaitForSingleObject(signal',W)
    def test_edit_wiring(self):
        for key in ('startManager.Checked','startInTray.IsEnabled','autoStart.Checked','startupDelay.IsEnabled','startupFull.IsEnabled','c.Devices[savedId]','c.Devices.Remove(p.Id)','StartupRegistration.Sync(store)'):
            self.assertIn(key,W)
    def test_fullscreen_and_missing_monitor(self):
        self.assertIn('PLCStartupFullscreen',P)
        self.assertIn('(r.fullscreen || plcStartupFullscreen) && !missing',P)
        self.assertIn('if (startupFullscreen) start.ArgumentList.Add("-PLCStartupFullscreen=1")',(M/'LaunchContract.cs').read_text(encoding="utf-8"))
    def test_upgrade_and_downgrade_contract(self):
        self.assertIn('AppId={{B6D43F9C-1D6E-4D52-9E07-32BFBD37F85E}',I)
        self.assertIn('UsePreviousAppDir=yes',I)
        self.assertIn('Flags: ignoreversion recursesubdirs createallsubdirs',I)
        self.assertEqual(I.split('[UninstallDelete]\n',1)[1].split('[',1)[0].strip(), 'Type: files; Name: "{commonprograms}\\Z-Passage.lnk"')
        self.assertNotIn('{localappdata}', I.split('function InitializeUninstall()',1)[0].lower())
        uninstall, setup = I.split('function InitializeUninstall()',1)[1].split('function InitializeSetup()',1)
        self.assertNotIn('{localappdata}', setup.lower())
        self.assertIn("SuppressibleMsgBox(CustomMessage('RemoveUserData'), mbConfirmation,",uninstall)
        self.assertIn('MB_YESNO or MB_DEFBUTTON2',uninstall)
        self.assertIn('if CurUninstallStep <> usUninstall then Exit;',uninstall)
        self.assertIn('DelTree(DataDir, True, True, True)',uninstall)
        self.assertIn("DataDir := Parent + '\\Z-Passage';",uninstall)
        self.assertNotIn('startup-v1.json',I)
        self.assertIn('public int Schema { get; init; } = 1;', (M/'ProfileStore.cs').read_text(encoding="utf-8"))
if __name__=='__main__': unittest.main()
