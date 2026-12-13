# SPDX-License-Identifier: GPL-2.0-or-later
"""Source guards; actual PNG/difference and fake-cloud scenarios are in ContractTests."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]
M=R/'manager/ZPassage'
class AutomaticPreviewTests(unittest.TestCase):
    def test_reference_and_strict_threshold(self):
        s=(M/'GooglePreviewObservation.cs').read_text(encoding="utf-8")
        self.assertIn('ChangedPixels(local,reference)*5>SampleLength/3',s)
        self.assertIn('ColorTolerance=16',s)
        self.assertIn('160*120*3',s)
        self.assertIn('"oauth-tokens","preview-observations",account,profile.Id',s)
        a=(M/'GooglePreviewAutomatic.cs').read_text(encoding="utf-8")
        self.assertIn('observed.CloudHash==latest.File.Hash?observed.Reference',a)
        self.assertIn('new GooglePreviewObservation(localHash,latest.File.Hash,reference)',a)
        self.assertIn('new GooglePreviewObservation(localHash,localHash,sample)',a)
    def test_missing_only_and_no_repeat(self):
        s=(M/'GooglePreviewAutomatic.cs').read_text(encoding="utf-8")
        self.assertIn('local is null&&cached is not null',s)
        self.assertIn('observed?.LocalHash==local.Hash',s)
        self.assertLess(s.index('observed?.LocalHash==local.Hash'),s.index('await io.List(p,ct)'))
        self.assertIn('CloudPreview.ReadLocal(store,p,true) is null&&CloudPreview.ReadCached(store,p) is null',s)
        self.assertEqual(s.count('store.InstallCloudPreview('),1)
        self.assertIn('if(known.Valid)return capture',(M/'ProfileStore.cs').read_text(encoding="utf-8"))
        self.assertNotIn('MaxDownloadBatch',s)
    def test_automatic_guard(self):
        s=(M/'GooglePreviewAutomatic.cs').read_text(encoding="utf-8")
        for x in ['!initial.PreviewConsent','!GooglePreviewPreference.Load(store)','GoogleOperationLease.Acquire(store)','await VerifyCurrent()','GooglePreviewIntent.Stage(store,intent)','GooglePreviewIntent.Complete(store,intent)']:
            self.assertIn(x,s)
        self.assertLess(s.index('GooglePreviewIntent.Stage(store,intent)'),s.index('await io.Publish(p,local,id,ct)'))
        b=(M/'GoogleBackground.cs').read_text(encoding="utf-8")
        for x in ['!GoogleTokenStore.Exists(store)','settingsEditor is not null','ResolveAutomatically','ApplyAsync(review,true,true,ct)','GooglePreviewIntent.Read(store)','alreadyCurrent','SyncAllAsync(ct)','TimeSpan.FromMinutes(3)']:
            self.assertIn(x,b)
        self.assertNotIn('ContentDialog',b)
        self.assertNotIn('Process.Start',b)
        self.assertFalse((M/'GoogleReviewWindow.cs').exists())
    def test_runtime_cases_linked(self):
        s=(R/'manager/ContractTests/PreviewSyncTests.cs').read_text(encoding="utf-8")
        for x in ['exactly 20 percent never uploads','one pixel above 20 percent uploads','cumulative difference over 20 percent','seed not repeatedly downloaded','local capture wins','automatic sharing needs account consent']:
            self.assertIn(x,s)
        for x in ['GooglePreviewObservation.cs','GooglePreviewAutomatic.cs']:
            self.assertIn(x,(R/'manager/ContractTests/ContractTests.csproj').read_text(encoding="utf-8"))
