# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class StateTests(unittest.TestCase):
    def test_account_binding(self):
        s=(M/'GoogleSyncState.cs').read_text(encoding="utf-8")
        for x in ['SHA256.HashData','if (!explicitConsent)','state.Account != account','current.Generation != expectedGeneration','ProfileStore.AtomicWrite','Mutex','FileNotFoundException','Deletion history cannot be discarded','PreviewConsent','Baseline']:
            self.assertIn(x,s)
        for x in ['ProtectedPassword','RefreshToken','AccessToken','EmailAddress']:
            self.assertNotIn(x,s)
    def test_minimum_scope_and_pinned_session(self):
        s=(M/'GoogleDriveTransport.cs').read_text(encoding="utf-8")
        self.assertIn('about?fields=user%28permissionId%2Cme%2CdisplayName%2CemailAddress%2CphotoLink%29',s)
        self.assertIn('Task.FromResult(token.AccessToken)',s)
        self.assertIn('JsonValueKind.True',s)
        self.assertIn('Optional("emailAddress",512)',s)
        self.assertIn('uri.Scheme==Uri.UriSchemeHttps',s)
        self.assertIn('.googleusercontent.com',s)
        self.assertNotIn('ct => GoogleOAuth.RefreshAsync',s)
    def test_tombstone_contract(self):
        s=(M/'GoogleSyncMerge.cs').read_text(encoding="utf-8")
        for x in ['deleted.UnionWith(baseline.DeletedIds)','if (deleted.Contains(id)) continue','deleted.Add(id)','Schema = 2']:
            self.assertIn(x,s)
        c=(M/'GoogleSyncContract.cs').read_text(encoding="utf-8")
        for x in ['MaxDeletedIds = 50000','DeletedIds.Distinct','Missing deletion history','Deleted PLC ID also present']:
            self.assertIn(x,c)
    def test_no_production_caller(self):
        for f in M.glob('*.cs'):
            if f.name not in ['GoogleSyncState.cs','GoogleDriveTransport.cs','GoogleSyncCoordinator.cs','GooglePreviewSyncCoordinator.cs','GooglePreviewErase.cs','GoogleReviewWindow.cs','GoogleBackground.cs']:
                for x in ['GoogleSyncState.Bind(','GoogleSyncState.RecordCommittedBaseline(','OpenBoundAsync(']:
                    self.assertNotIn(x,f.read_text(encoding="utf-8"),f.name)
        ui=(M/'GoogleBackground.cs').read_text(encoding="utf-8")
        self.assertLess(ui.index('!GoogleTokenStore.Exists(store)'),ui.index('GoogleDriveTransport.OpenBoundAsync(',ui.index('private async Task GoogleBackgroundTickAsync')))
        self.assertIn('One-time account consent is required',(M/'GoogleSettings.cs').read_text(encoding="utf-8"))
    def test_contract_registered(self):
        self.assertIn('GoogleSyncState.cs',(ROOT/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))
        self.assertIn('SyncStateTests.Run(root)',(ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8"))
        self.assertIn('stale new computer cannot resurrect deleted PLC',(ROOT/'manager/ContractTests/SyncMergeTests.cs').read_text(encoding="utf-8"))
