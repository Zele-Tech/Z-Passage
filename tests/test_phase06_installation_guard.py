"""Static checks only: Inno execution and launch races require Windows tests."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
I=(R/'installer/Z-Passage.iss').read_text(encoding='utf-8-sig')
U=(R/'manager/ZPassage/MainWindow.Updates.cs').read_text(encoding='utf-8')
class Phase06(unittest.TestCase):
    def test_install_requests_shutdown_only_interactively(self):
        self.assertIn('CloseApplications=no', I)
        b=I.split('function PrepareToInstall(',1)[1].split('function InitializeUninstall',1)[0]
        self.assertIn('Result := CheckInstallationIdle;',b)
        self.assertIn("(Result = CustomMessage('CloseManually')) and not WizardSilent",b)
        self.assertIn('Result := CloseInstalledApplications;',b)
    def test_fail_closed_idle_check(self):
        b=I.split('function CheckInstallationIdle()',1)[1].split('function PrepareToInstall',1)[0]
        self.assertIn("InstalledProcesses(ExpandConstant('{app}'), True)",b)
        self.assertIn("if Pids.Count <> 0 then Result := CustomMessage('CloseManually')",b)
        self.assertIn("Result := CustomMessage('CloseCheckFailed')",b)
        self.assertEqual(I.count("if Strict then RaiseException('Unable to identify a potentially active Z-Passage process.')"),2)
    def test_second_check_before_install(self):
        b=I.split('procedure CurStepChanged',1)[1]
        self.assertLess(b.index('if CurStep = ssInstall'),b.index('if CurStep = ssPostInstall'))
        self.assertIn("if Problem <> '' then RaiseException(Problem)",b)
    def test_failed_check_invalidates_offer(self):
        b=U.split('catch (Exception ex)',1)[1].split('finally',1)[0]
        self.assertIn('SetUpdateOffer(null)',b)
        setter=U.split('private void SetUpdateOffer',1)[1].split('private async Task<string>',1)[0]
        self.assertIn('availableUpdate = asset;',setter)
        self.assertIn('asset is null ? Visibility.Collapsed',setter)
        self.assertNotIn('Process.Start',U)
