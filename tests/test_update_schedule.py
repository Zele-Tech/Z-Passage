# SPDX-License-Identifier: GPL-2.0-or-later
"""Source wiring checks; actual timing policy is exercised by the C# contract suite on Windows."""
from pathlib import Path
import unittest
R = Path(__file__).resolve().parents[1]
M = R / 'manager/ZPassage'
U = (M / 'MainWindow.Updates.cs').read_text(encoding='utf-8')
S = (M / 'UpdateCheckSchedule.cs').read_text(encoding='utf-8')
H = (M / 'MaintenanceShutdown.cs').read_text(encoding='utf-8')

class UpdateScheduleWiring(unittest.TestCase):
    def test_intervals(self):
        for value in ('TimeSpan.FromHours(1)', 'TimeSpan.FromMinutes(5)', 'TimeSpan.FromSeconds(15)'):
            self.assertIn(value, S)
        self.assertNotIn('FromHours(24)', U)
        self.assertIn('success ? RegularInterval : RetryInterval', S)
        self.assertIn('updateSchedule.Complete(Environment.TickCount64, succeeded)', U)
    def test_deadline_and_busy_gate(self):
        block = U.split('private void RunDueUpdateCheck()', 1)[1].split('private void SetUpdateOffer', 1)[0]
        for value in ('!ready', 'exiting', 'checkingUpdate', 'downloadingUpdate', 'installingUpdate', 'updateSchedule.IsDue(Environment.TickCount64)', 'UpdateFeed.AutoEnabled(store)'):
            self.assertIn(value, block)
        self.assertIn('updateSchedule.Begin(Environment.TickCount64)', U)
        self.assertIn('!running && now >= dueAt', S)
    def test_network_transition_and_dispatch(self):
        self.assertIn('NetworkConnectivityLevel.InternetAccess', U)
        self.assertIn('online && !updateInternetAvailable', U)
        self.assertIn('DispatcherQueue.TryEnqueue(ObserveUpdateNetwork)', U)
        self.assertIn('NetworkInformation.NetworkStatusChanged += UpdateNetworkChanged', U)
        self.assertIn('NetworkInformation.NetworkStatusChanged -= UpdateNetworkChanged', U)
    def test_resume_and_cleanup(self):
        self.assertIn('WmPowerBroadcast = 0x0218, PbtApmResumeAutomatic = 0x0012', H)
        self.assertIn('Resumed?.Invoke()', H)
        self.assertIn('return DefSubclassProc(h, message, wp, lp);', H)
        self.assertIn('maintenance.Resumed += UpdateSystemResumed', U)
        self.assertIn('maintenance.Resumed -= UpdateSystemResumed', U)
        self.assertIn('DispatcherQueue.TryEnqueue(RequestAutomaticUpdateCheck)', U)
        self.assertIn('updateLifetime.Cancel()', U)
    def test_contract_suite_wired(self):
        self.assertIn('UpdateCheckSchedule.cs', (R/'manager/ContractTests/ContractTests.csproj').read_text())
        self.assertIn('UpdateScheduleTests.Run()', (R/'manager/ContractTests/Program.cs').read_text())
        self.assertIn('ContractTests.csproj', (R/'tools/Build-All.ps1').read_text())
