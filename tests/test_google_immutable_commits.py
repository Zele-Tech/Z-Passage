# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class ImmutableCommitTests(unittest.TestCase):
    def test_create_only_and_recovery(self):
        s=(M/'GoogleDriveTransport.cs').read_text(encoding="utf-8")
        part=s.split('internal async Task<RemoteFile> CreateCommitAsync',1)[1].split('// Explicit creation/replacement only.',1)[0]
        for x in ['files/generateIds?count=1&space=appDataFolder','Legacy configuration replacement disabled']:
            self.assertIn(x,s)
        for x in ['HttpMethod.Post','HttpStatusCode.Conflict','result.Id!=commit.Id','SequenceEqual(bytes)','if (!consent)']:
            self.assertIn(x,part)
        self.assertNotIn('HttpMethod.Patch',part)
    def test_graph_and_journal(self):
        s=(M/'GoogleConfigCommit.cs').read_text(encoding="utf-8")+(M/'GoogleConfigGraph.cs').read_text(encoding="utf-8")
        for x in ['MaxCommits = 128','MaxGraphBytes','Missing parent or cyclic','Commit discarded deletion history','!referenced.Contains(id)']:
            self.assertIn(x,s)
        s=(M/'GoogleSyncState.cs').read_text(encoding="utf-8")
        for x in ['PendingCommit','StageCommit','Recover pending commit first','GoogleConfigCommit.Parse(commit.Serialize())']:
            self.assertIn(x,s)
    def test_commit_allocation_scoped_to_sync_services(self):
        for f in M.glob('*.cs'):
            if f.name not in ['GoogleDriveTransport.cs','GoogleSyncState.cs','GoogleSyncCoordinator.cs']:
                for x in ['CreateCommitAsync(','GoogleSyncState.StageCommit(']+([] if f.name in ('GooglePreviewSyncCoordinator.cs','GooglePasswordSync.cs') else ['AllocateCommitIdAsync(']):
                    self.assertNotIn(x,f.read_text(encoding="utf-8"),f.name)
        password=(M/'GooglePasswordSync.cs').read_text(encoding='utf-8')
        self.assertIn('drive.CreatePasswordAsync(slot, id, record, ct)',password)
        self.assertLess(password.index('drive.EnsureCurrentAuthorization();',password.index('if (upload &&')),password.index('drive.AllocateCommitIdAsync('))
        self.assertIn('CommitGraphTests.Run()', (ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8"))
