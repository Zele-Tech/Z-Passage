"""Static handoff wiring tests. These do not simulate Windows, UAC or Inno."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
U=(M/'MainWindow.Updates.cs').read_text(); I=(R/'installer/Z-Passage.iss').read_text(encoding='utf-8-sig')
G=(M/'InstallationGate.cs').read_text(); A=(M/'UpdateInstall.cs').read_text()
class Phase13(unittest.TestCase):
    def test_separate_install_click_or_saved_opt_in(self):
        d=U.split('private async Task DownloadUpdateAsync()',1)[1].split('private bool AutomaticInstallAllowed',1)[0]
        self.assertNotIn('StartVerified',d)
        self.assertIn('verifiedUpdatePath = path;',d)
        self.assertIn('else if (verifiedUpdatePath is not null) Run(() => InstallUpdateAsync(false))',U)
        auto=U.split('private async Task TryAutomaticInstallAsync()',1)[1].split('private async Task InstallUpdateAsync',1)[0]
        self.assertIn('!AutomaticInstallAllowed()',auto)
        self.assertIn('AutoInstallAttempted',auto)
        self.assertIn('await InstallUpdateAsync(true)',auto)
    def test_recheck_and_consent(self):
        d=U.split('private async Task InstallUpdateAsync',1)[1].split('private void Update_Click',1)[0]
        for a,b in [('UpdateFeed.CheckAsync','OpenVerifiedAsync'),('OpenVerifiedAsync','InstallationGate.TryEnter'),('InstallationGate.TryEnter','HasRunningHmi'),('HasRunningHmi','StartVerified'),('StartVerified','updateInstallerStarted = true')]: self.assertLess(d.index(a),d.index(b))
        self.assertIn('googleOperation || settingsEditor is not null',d)
        self.assertIn('availableUpdate != asset',d)
        self.assertIn('updateLifetime.Token.ThrowIfCancellationRequested()',d)
        self.assertIn('fresh != asset',d)
        self.assertIn('MarkAutoInstallAttempt',d)
        self.assertIn('if (updateInstallerStarted) Close()',U)
    def test_verified_handle_and_no_forced_close(self):
        self.assertIn('FileShare.Read',A); self.assertIn('FileAttributes.ReparsePoint',A)
        self.assertIn('SHA256.HashDataAsync',A); self.assertIn('FixedTimeEquals',A)
        self.assertIn('UseShellExecute = true',A)
        self.assertIn('SessionState.Offline',A)
        for forbidden in ('Kill(', 'TerminateProcess', 'CloseMainWindow', '/SILENT', 'runas'):
            self.assertNotIn(forbidden,A)
    def test_gate_matches_both_launch_paths(self):
        self.assertIn(r'Global\ZeleTech.ZPassage.Installation.v1',G)
        self.assertIn(r'Global\ZeleTech.ZPassage.Installation.v1',I)
        self.assertIn('WaitOne(0)',G); self.assertIn('ReleaseMutex()',G)
        for f in ('App.xaml.cs','LaunchContract.cs'):
            self.assertIn('InstallationGate.TryEnter()', (M/f).read_text())
        l=(M/'LaunchContract.cs').read_text()
        self.assertLess(l.index('InstallationGate.TryEnter()'),l.index('store.GuardHmiLaunch'))
    def test_setup_holds_gate_until_payload_complete(self):
        p=I.split('function PrepareToInstall(',1)[1].split('function InitializeUninstall',1)[0]
        self.assertLess(p.index('AcquireInstallationGate()'),p.index('Result := CheckInstallationIdle;'))
        self.assertIn("if Result <> '' then ReleaseInstallationGate();",p)
        self.assertIn('procedure DeinitializeSetup()',p)
        s=I.split('procedure CurStepChanged',1)[1]
        self.assertLess(s.index('if InstallationGate = 0'),s.index('Problem := CheckInstallationIdle'))
        self.assertLess(s.index('if CurStep = ssPostInstall'),s.index('ReleaseInstallationGate();'))
        self.assertIn('Result := CloseInstalledApplications;',p)
