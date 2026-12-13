# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class MergePreparationTests(unittest.TestCase):
    def test_pure_and_fail_closed(self):
        s=(M/'GoogleSyncMerge.cs').read_text(encoding="utf-8")
        for marker in ['baseline is not null && remote is null','RemoteConfigurationMissing','DeleteVsEdit','if (conflicts.Count != 0)','return new(null, null, conflicts','CredentialEndpoint(prior) == ProfileStore.CredentialEndpoint(next)','next.WithLocalPassword(prior)','CloudConfiguration.FromLocal(result)','cloud.Serialize()','choices.TryGetValue','Distinct(StringComparer.Ordinal)']:
            self.assertIn(marker,s)
        for marker in ['HttpClient','File.','Process.Start','AtomicWrite','store.Update','DateTime.UtcNow']:
            self.assertNotIn(marker,s)
    def test_not_activated(self):
        for f in M.glob('*.cs'):
            if f.name not in ['GoogleSyncMerge.cs','GoogleSyncCoordinator.cs']:
                self.assertNotIn('GoogleSyncMerge.Plan(',f.read_text(encoding="utf-8"),f.name)
    def test_contract_registered(self):
        self.assertIn('GoogleSyncMerge.cs',(ROOT/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))
        self.assertIn('SyncMergeTests.Run()', (ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8"))
        s=(ROOT/'manager/ContractTests/SyncMergeTests.cs').read_text(encoding="utf-8")
        for marker in ['first contact union','delete versus edit conflict','remote rename preserves password','missing remote file is not mass deletion','IP change preserves local credential']:
            self.assertIn(marker,s)
