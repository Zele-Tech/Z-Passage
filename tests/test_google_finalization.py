# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class FinalizationTests(unittest.TestCase):
    def test_journal_before_local_apply(self):
        s=(M/'GoogleSyncState.cs').read_text(encoding="utf-8")
        for x in ['PendingLocalSnapshot = local','BaselineCommitId = commit.Id','PendingCommit = null, PendingLocalSnapshot = null','store.GuardSyncSnapshot(state.PendingLocalSnapshot!, commit.Configuration','GoogleSyncFinalization.VerifyCompletion']:
            self.assertIn(x,s)
        self.assertLess(s.index('GoogleSyncFinalization.VerifyCompletion(state, verifiedGraph)'),s.index('store.GuardSyncSnapshot(state.PendingLocalSnapshot!'))
    def test_graph_and_consent(self):
        s=(M/'GoogleSyncFinalization.cs').read_text(encoding="utf-8")
        for x in ['VerifyGraphAnchor','Unanchored legacy baseline','graph.Append(commit)','heads.Length != 1','remote.Serialize().SequenceEqual(commit.Serialize())','Local deletion requires approval','Endpoint change requires approval','next.WithLocalPassword(old)','CredentialEndpoint(old) == ProfileStore.CredentialEndpoint(next)']:
            self.assertIn(x,s)
    def test_guard_and_no_live_caller(self):
        s=(M/'ProfileStore.cs').read_text(encoding="utf-8").split('internal T GuardSyncSnapshot',1)[1].split('public string ViewerOverridePath',1)[0]
        for x in ['ReadConfiguration(ConfigFile)','SameProjection(actual, target)','SameProjection(actual, expected)','WriteConfiguration(GoogleSyncFinalization.Apply','return complete()']:
            self.assertIn(x,s)
        self.assertNotIn('Load()',s.replace('startup.Load()',''))
        self.assertLess(s.index('startup.Update('),s.index('WriteConfiguration(GoogleSyncFinalization.Apply'))
        for f in M.glob('*.cs'):
            if f.name not in ['GoogleSyncState.cs','GoogleSyncCoordinator.cs']: self.assertNotIn('GoogleSyncState.CompletePending(',f.read_text(encoding="utf-8"),f.name)
        self.assertIn('FinalizationTests.Run(root)',(ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8"))

    def test_engine_guard_isolated_only_in_contract_tests(self):
        source=(M/'ProfileStore.cs').read_text(encoding="utf-8")
        self.assertIn('engineRunning = HasRunningEngine',source)
        self.assertIn('if (engineRunning()) throw',source)
        self.assertIn('GetProcessesByName("Z-Passage-HMI")',source)
        self.assertIn('internal ProfileStore(string root, Func<bool> engineRunning)',source.split('#if PLC_CONTRACT_TESTS',1)[1].split('#endif',1)[0])
        self.assertIn('PLC_CONTRACT_TESTS',(ROOT/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))
        self.assertNotIn('PLC_CONTRACT_TESTS',(M/'ZPassage.csproj').read_text(encoding="utf-8"))
        cases=(ROOT/'manager/ContractTests/FinalizationTests.cs').read_text(encoding="utf-8")
        for marker in ['engineRunning=true','engineRunning=false','when(e.Message=="simulated state write failure")','active engine blocks endpoint change before clearing local data','old endpoint startup and temporary engine mirror cleared','changed endpoint preserves latest local credential']:
            self.assertIn(marker,cases)

    def test_password_identity_independent_of_endpoint(self):
        s=(M/'ProfileStore.cs').read_text(encoding="utf-8").split('internal PlcProfile WithLocalPassword',1)[1].split('// Preserve the old Go',1)[0]
        self.assertIn('prior.Id == Id',s)
        self.assertIn('ProtectedPassword?.ToArray() ??',s)
        self.assertIn('keepSaved',s)
        self.assertNotIn('CredentialEndpoint',s)
        ui=(M/'MainWindow.xaml.cs').read_text(encoding="utf-8")
        self.assertIn('p.WithLocalPassword(x, keep.IsChecked == true)',ui)
        self.assertNotIn('sameEndpoint && keep',ui)
        for name in ['GoogleSyncMerge.cs','GoogleSyncFinalization.cs']:
            body=(M/name).read_text(encoding="utf-8")
            self.assertLess(body.index('next.WithLocalPassword('),body.index('if (ProfileStore.CredentialEndpoint('))
        runtime=(ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8")
        for marker in ['manual IP and port edit retains DPAPI password','retained password decrypts after endpoint edit and reopen','explicit clear still supported','explicit replacement wins','new profile at same endpoint does not inherit password']:
            self.assertIn(marker,runtime)
