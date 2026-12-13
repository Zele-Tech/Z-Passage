# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
class PreviewRecoverySourceTests(unittest.TestCase):
    def test_persistent_intent_before_publish(self):
        s=(M/'GooglePreviewSyncCoordinator.cs').read_text(encoding="utf-8")
        self.assertLess(s.index('GooglePreviewIntent.Stage(store,pending)'),s.index('await io.Publish(p,local,id,ct)'))
        for x in ['io.Find(p,intent.Id,ct)','local.Hash!=intent.Hash','io.Publish(p,local,intent.Id,ct)','state.Generation!=intent.Generation','GooglePreviewIntent.Complete(store,intent)']:
            self.assertIn(x,s)
        self.assertNotIn('io.Allocate',s.split('internal async Task<GooglePreviewResult> RecoverAsync',1)[1])
    def test_private_journal(self):
        s=(M/'GooglePreviewJournal.cs').read_text(encoding="utf-8")
        for x in ['oauth-tokens','preview-pending.local.json','AtomicWrite','UnmappedMemberHandling.Disallow','intent.Account!=account','Complete(store,intent)']:
            self.assertIn(x,s)
        for x in ['byte[] Png','ProtectedPassword','RefreshToken']:
            self.assertNotIn(x,s)
        self.assertIn('preview-pending.local.json',(R/'.gitignore').read_text(encoding="utf-8"))
        self.assertIn('preview-pending.local.json',(R/'tools/Pack-InstallerSource.py').read_text(encoding="utf-8"))
    def test_local_serialization_and_auth_binding(self):
        s=(M/'GoogleOperationLease.cs').read_text(encoding="utf-8")
        self.assertIn('FileShare.None',s)
        for f in ['GoogleSettings.cs','GoogleSyncCoordinator.cs','GooglePreviewSyncCoordinator.cs','GooglePreviewErase.cs','GooglePreviewContract.cs','GoogleDriveTransport.cs']:
            self.assertIn('GoogleOperationLease.Acquire(store)',(M/f).read_text(encoding="utf-8"),f)
        t=(M/'GoogleDriveTransport.cs').read_text(encoding="utf-8")
        self.assertIn('GoogleTokenStore.Fingerprint(store)!=authorization',t)
        self.assertIn('current.ClientId!=client.ClientId',t)
    def test_launch_guard(self):
        s=(M/'ProfileStore.cs').read_text(encoding="utf-8")
        self.assertIn('RequireNoRunningEngine();',s)
        self.assertLess(s.index('RequireNoRunningEngine();'),s.index('WriteConfiguration(GoogleSyncFinalization.Apply'))
        self.assertIn('GetProcessesByName("Z-Passage-HMI")',s)
        self.assertIn('GuardHmiLaunch(PlcProfile selected,Action<PlcProfile> launch) => WithProfileLock',s)
        self.assertIn('CredentialEndpoint(current)!=CredentialEndpoint(selected)',s)
        self.assertIn('store.GuardHmiLaunch(profile,current=>{', (M/'LaunchContract.cs').read_text(encoding="utf-8"))
    def test_runtime_scenarios_registered(self):
        s=(R/'manager/ContractTests/PreviewSyncTests.cs').read_text(encoding="utf-8")
        for x in ['LoseResponse','FailBeforePublish','original ID and hash','opt-out blocks pending preview retry']:
            self.assertIn(x,s)
        for x in ['GoogleOperationLease.cs','GooglePreviewJournal.cs']:
            self.assertIn(x,(R/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))

    def test_download_count_independent_of_progress_callback(self):
        s=(M/'GooglePreviewSyncCoordinator.cs').read_text(encoding="utf-8")
        body=s.split('internal async Task<int> ApplyDownloadBatchAsync',1)[1].split('internal async Task<GooglePreviewResult> ApplyAsync',1)[0]
        self.assertIn('completed++;',body)
        self.assertIn('progress?.Invoke(completed);',body)
        self.assertLess(body.index('completed++;'),body.index('progress?.Invoke(completed);'))
        self.assertNotIn('progress?.Invoke(++completed)',body)
        t=(R/'manager/ContractTests/PreviewSyncTests.cs').read_text(encoding="utf-8")
        self.assertIn('batch without progress callback actually installs image',t)
        self.assertIn('batch count and progress agree when callback supplied',t)
