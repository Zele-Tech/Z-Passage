# SPDX-License-Identifier: GPL-2.0-or-later
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
class GoogleMaintenanceUiTests(unittest.TestCase):
    def test_no_review_window_and_background_maintenance(self):
        self.assertFalse((M/'GoogleReviewWindow.cs').exists())
        s=(M/'GoogleBackground.cs').read_text()
        self.assertIn('!GoogleTokenStore.Exists(store)',s)
        self.assertIn('googleOperation',s)
        self.assertIn('await coordinator.PrepareRetentionAsync(ct)',s)
        self.assertIn('await coordinator.PruneReviewedHistoryAsync(retention,true,ct)',s)
        self.assertIn('await previews.SyncAllAsync(ct)',s)
    def test_recovery_guards(self):
        self.assertIn('state.Generation!=expectedGeneration',(M/'GoogleSyncCoordinator.cs').read_text(encoding="utf-8"))
        for f in ['GooglePreviewSyncCoordinator.cs','GooglePreviewJournal.cs']:
            s=(M/f).read_text(encoding="utf-8");self.assertIn('intent!=expectedIntent',s);self.assertIn('ensureAuthorized?.Invoke()',s)
        self.assertIn('drive.EnsureCurrentAuthorization()', (M/'GooglePreviewErase.cs').read_text(encoding="utf-8"))
    def test_download_only_batch(self):
        s=(M/'GooglePreviewSyncCoordinator.cs').read_text(encoding="utf-8")
        part=s.split('internal const int MaxDownloadBatch=16;',1)[1].split('internal async Task<GooglePreviewResult> ApplyAsync',1)[0]
        for x in ['r.LocalHash is not null','r.CachedHash==r.CloudVersion.File.Hash','r.GraphStamp!=first.GraphStamp','!explicitApproval','PreviewSyncChoice.UseCloud,true,false,ct','ct.ThrowIfCancellationRequested()']:
            self.assertIn(x,part)
        for x in ['io.Publish','io.Allocate','io.Prune']:
            self.assertNotIn(x,part)
        self.assertIn('previews.SyncAllAsync(ct)',(M/'GoogleBackground.cs').read_text())
        self.assertIn('Cached preview changed; review again.',s)
        runtime=(R/'manager/ContractTests/PreviewSyncTests.cs').read_text(encoding="utf-8")
        for x in ['batch is download only','resume skips identical cached preview','batch skips genuine local capture','authorization changed after HMI review']:
            self.assertIn(x,runtime)
