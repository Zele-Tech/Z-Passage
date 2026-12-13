# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
class ConfigRetentionSourceTests(unittest.TestCase):
    def test_wire_compatibility(self):
        s=(M/'GoogleConfigCommit.cs').read_text(encoding="utf-8")
        for x in ['Schema is not (1 or 2)','JsonIgnoreCondition.WhenWritingNull','Invalid checkpoint shape','Duplicate or self receipt']:
            self.assertIn(x,s)
    def test_graph_checks(self):
        s=(M/'GoogleConfigGraph.cs').read_text(encoding="utf-8")
        for x in ['MaxReceipts=4096','MaxEdges=65536','Contradictory configuration receipts','covered.SetEquals','Checkpoint altered its parent configuration','Commit discarded deletion history','MatchesBaseline','MatchesPublication','Missing parent or cyclic']:
            self.assertIn(x,s)
        self.assertIn('nodes.ContainsKey(bases[0])',(M/'GoogleBranchMerge.cs').read_text(encoding="utf-8"))
        self.assertIn('MatchesBaseline(state.BaselineCommitId,state.Baseline)',(M/'GoogleSyncFinalization.cs').read_text(encoding="utf-8"))
        self.assertIn('MatchesPublication(pending)',(M/'GoogleSyncState.cs').read_text(encoding="utf-8"))
    def test_reviewed_retention(self):
        s=(M/'GoogleConfigRetention.cs').read_text(encoding="utf-8")
        for x in ['PruneBatchLimit=8','GoogleConfigGraph.Validate(new[]{checkpoint})','remainder.Nodes.Count!=graph.Nodes.Count','r.Matches(x.Value)','verified sole checkpoint head']:
            self.assertIn(x,s)
        s=(M/'GoogleSyncCoordinator.cs').read_text(encoding="utf-8")
        part=s.split('internal async Task<GoogleSyncState> PublishCheckpointAsync',1)[1]
        self.assertLess(part.index('GoogleSyncState.StageCommit'),part.index('await io.Publish(checkpoint'))
        self.assertIn('VerifyRetentionAsync(review,ConfigRetentionAction.PruneCovered',part)
        self.assertIn('Take(GoogleConfigRetention.PruneBatchLimit)',part)
        self.assertIn('Stamp(expected)!=Stamp(remaining)',part)
    def test_exact_transport(self):
        s=(M/'GoogleDriveTransport.cs').read_text(encoding="utf-8").split('internal async Task DeleteCoveredCommitAsync',1)[1].split('// Explicit creation/replacement only.',1)[0]
        self.assertIn('!explicitApproval',s)
        self.assertIn('GoogleConfigRetention.Covered(graph,checkpointId)',s)
        self.assertLess(s.index('await VerifyExact(checkpoint)'),s.index('await VerifyExact(candidate)'))
        self.assertLess(s.index('await VerifyExact(candidate)'),s.index('HttpMethod.Delete'))
        self.assertIn('SequenceEqual(bytes)',s)
        self.assertNotIn('HttpMethod.Patch',s)
    def test_runtime_suite_linked(self):
        s=(R/'manager/ContractTests/ConfigRetentionTests.cs').read_text(encoding="utf-8")
        for x in ['concurrent checkpoints','lost delete reply','offline PC reviews tombstones','old PC adopts checkpoint']:
            self.assertIn(x,s)
        self.assertIn('await ConfigRetentionTests.RunAsync(root)',(R/'manager/ContractTests/Program.cs').read_text(encoding="utf-8"))
