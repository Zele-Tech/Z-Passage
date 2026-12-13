# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
class CoordinatorSourceTests(unittest.TestCase):
    def test_branch_resolution(self):
        s=(M/'GoogleBranchMerge.cs').read_text(encoding="utf-8")
        for x in ['common.IntersectWith','bases.Length == 1','branches.SelectMany(c => c.DeletedIds)','changed.Select(x => x.Value).Distinct()','Branch choice no longer matches current heads','return new(null, heads, baseId, conflicts)']:
            self.assertIn(x,s)
        self.assertIn('Commit removed a profile without deletion history',(M/'GoogleConfigGraph.cs').read_text(encoding="utf-8"))
    def test_review_and_durable_intent(self):
        s=(M/'GoogleSyncCoordinator.cs').read_text(encoding="utf-8")
        for x in ['Stamp(graph)!=review.GraphStamp','SameProjection(local,review.Local)','fresh.RequiresDestructiveApproval','StageExistingHead','SupersedePending','StageCommit','state.PendingAdoption','ReadForSync()','Legacy cloud configuration requires explicit migration']:
            self.assertIn(x,s)
        self.assertLess(s.index('GoogleSyncState.StageCommit('),s.index('await io.Publish(commit,ct)'))
        self.assertLess(s.index('var verified=await ReadGraph(ct)'),s.index('GoogleSyncState.CompletePending(',s.index('var verified=await ReadGraph(ct)')))
    def test_capture_provenance(self):
        s=(M/'ProfileStore.cs').read_text(encoding="utf-8")
        for x in ['PreviewEndpointHash','previews-v2','previews-cloud-v2','CloudPreviewCachePath','AtomicWrite(CloudPreviewCachePath(current),preview.Png)','ReadConfiguration(ConfigFile).Profiles.SingleOrDefault']:
            self.assertIn(x,s)
        self.assertIn('store.PreviewPath(profile)',(M/'LaunchContract.cs').read_text(encoding="utf-8"))
        self.assertIn('store.PreviewPath(profile)',(M/'GooglePreviewContract.cs').read_text(encoding="utf-8"))
        self.assertIn('store.DisplayPreviewPath(profile)',(M/'MainWindow.xaml.cs').read_text(encoding="utf-8"))
        self.assertIn('p.WithLocalPassword(x, keep.IsChecked == true)',(M/'MainWindow.xaml.cs').read_text(encoding="utf-8"))
    def test_preview_consent_and_versioning(self):
        s=(M/'GooglePreviewSyncCoordinator.cs').read_text(encoding="utf-8")
        for x in ['!state.PreviewConsent || !GooglePreviewPreference.Load(store)','state.PendingCommit is not null','heads[0]!=state.BaselineCommitId','local?.Hash!=review.LocalHash','remote?.Version!=review.CloudVersion','!explicitReview','InstallCloudPreview','retentionApproved && !concurrent']:
            self.assertIn(x,s)
        v=(M/'GoogleDrivePreviewVersions.cs').read_text(encoding="utf-8")
        for x in ['spaces=appDataFolder','HttpStatusCode.Conflict','OrderByDescending(v=>v.Created)','SequenceEqual(bytes)','listed[0]!=reviewedLatest','listed.Skip(1)','HttpMethod.Delete','current.SequenceEqual(reviewed.OrderBy','Preview inventory changed; review again.']:
            self.assertIn(x,v)
        self.assertNotIn('HttpMethod.Patch',v)
    def test_private_artifacts_and_ui_gate(self):
        s=(ROOT/'tools/Pack-InstallerSource.py').read_text(encoding="utf-8")
        for x in ['previews-v2','previews-cloud-v2','diagnostics']:
            self.assertIn(x,s)
        for f in M.glob('*.cs'):
            if f.name not in ['GoogleSyncCoordinator.cs','GooglePreviewSyncCoordinator.cs','GooglePreviewErase.cs','GoogleReviewWindow.cs','GoogleBackground.cs','GoogleConsentUi.cs']:
                for x in ['GoogleSyncCoordinator.OpenAsync(', 'GooglePreviewSyncCoordinator.OpenAsync(', 'GooglePreviewErase.OpenAsync(']:
                    self.assertNotIn(x,f.read_text(encoding="utf-8"),f.name)
        bg=(M/'GoogleBackground.cs').read_text(encoding="utf-8")
        self.assertFalse((M/'GoogleReviewWindow.cs').exists())
        self.assertIn('!GoogleTokenStore.Exists(store)',bg)
        self.assertIn('await coordinator.ApplyAsync(review,true,true,ct)',bg)
        self.assertIn('await previews.SyncAllAsync(ct)',bg)
        self.assertIn('signIn.IsEnabled = (!saved||(reconnect&&configured)) && !googleOperation',(M/'GoogleSettings.cs').read_text(encoding="utf-8"))
        self.assertNotIn('EnableGoogleSyncLab',(M/'ZPassage.csproj').read_text(encoding="utf-8"))
        self.assertNotIn('-GoogleTest:$GoogleTest',(ROOT/'tools/Build-All.ps1').read_text(encoding="utf-8"))
        consent=(M/'GoogleConsentUi.cs').read_text(encoding="utf-8");self.assertLess(consent.index('!GoogleTokenStore.Exists(store)'),consent.index('GoogleSyncCoordinator.OpenAsync('))
        p=(ROOT/'manager/ContractTests/Program.cs').read_text(encoding="utf-8")
        for x in ['BranchMergeTests.Run(root)','await CoordinatorTests.RunAsync(root)','await PreviewSyncTests.RunAsync(root)']:
            self.assertIn(x,p)
