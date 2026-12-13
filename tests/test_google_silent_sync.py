from pathlib import Path
import unittest
M=Path(__file__).resolve().parents[1]/'manager/ZPassage'
class SilentSyncTests(unittest.TestCase):
    def test_scheduled_and_coalesced(self):
        bg=(M/'GoogleBackground.cs').read_text(); main=(M/'MainWindow.xaml.cs').read_text()
        self.assertIn('AddMinutes(5)',bg); self.assertNotIn('AddMinutes(2)',bg)
        self.assertIn('googleLocalChangeDue=DateTimeOffset.UtcNow.AddSeconds(3)',bg)
        self.assertIn('DateTimeOffset.UtcNow<googleLocalChangeDue.Value',bg)
        self.assertIn('googleOperation=true;googleLocalChangeDue=null',bg)
        self.assertGreaterEqual(main.count('ScheduleGoogleSync();'),4)
    def test_automatic_deletion_and_recovery(self):
        bg=(M/'GoogleBackground.cs').read_text(); co=(M/'GoogleSyncCoordinator.cs').read_text(); merge=(M/'GoogleSyncMerge.cs').read_text()
        self.assertIn('RecoverAutomaticallyAsync(ct)',bg); self.assertIn('ResolveAutomatically(await coordinator.PrepareAsync(ct))',bg)
        self.assertIn('ApplyAsync(review,true,true,ct)',bg)
        self.assertNotIn('TryRecoverNonDestructiveAsync',bg)
        self.assertIn('deleted.UnionWith(locallyRemoved.Where(id=>!l.ContainsKey(id)))',merge)
        self.assertIn('RequireNoAffectedHmi(local,target)',co)
        self.assertIn('Cloud configuration missing; preserve local data and retry.',co)
    def test_no_review_ui_and_legacy_default_only(self):
        self.assertFalse((M/'GoogleReviewWindow.cs').exists())
        for f in ('MainWindow.xaml.cs','GoogleSettings.cs','GoogleBackground.cs'):
            s=(M/f).read_text(); self.assertNotIn('google-review',s); self.assertNotIn('OpenGoogleReviewAsync',s); self.assertNotIn('reviewButton',s)
        for f in ('MainWindow.xaml.cs','LaunchContract.cs','App.xaml.cs','ProfileStore.cs'):
            self.assertNotIn('DefaultPlc',(M/f).read_text())
        self.assertIn('LegacyDefaultPlc',(M/'GoogleSyncContract.cs').read_text())
