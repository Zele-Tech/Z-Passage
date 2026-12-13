"""Source-level regression checks, not execution of WinUI or real Google API."""
from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
class InlineSyncTests(unittest.TestCase):
    def test_manual_path_does_not_close_editor(self):
        ui=(M/'GoogleSettings.cs').read_text(); bg=(M/'GoogleBackground.cs').read_text(); main=(M/'MainWindow.xaml.cs').read_text()
        manual=ui.split('async Task StartSync()',1)[1].split('signIn.Click',1)[0]
        self.assertIn('await GoogleBackgroundTickAsync(manual:true)',manual)
        self.assertNotIn('requestReview',manual)
        self.assertNotIn('Close()',manual)
        self.assertIn('settingsEditor is { RefreshSyncedSettings: null }',bg)
        self.assertNotIn('reviewButton.Click',ui)
        self.assertNotIn('google-review',main)
        self.assertNotIn('ConfirmGoogleSyncConsentAsync',manual)
    def test_feedback_and_guard(self):
        ui=(M/'GoogleSettings.cs').read_text(); bg=(M/'GoogleBackground.cs').read_text()
        self.assertIn('googleOperation||manualBusy||closed',ui)
        self.assertIn('syncAnimation.Stop()',ui)
        self.assertIn('255,234,179,8',ui)
        self.assertIn('255,22,163,74',ui)
        self.assertLess(bg.index('await previews.SyncAllAsync(ct)'),bg.index('lastGoogleSync=DateTimeOffset.Now'))
        self.assertLess(bg.index('lastGoogleSync=DateTimeOffset.Now'),bg.index('googleSyncFeedback=SyncFeedback.Success'))
        self.assertIn('if(googleSyncFeedback==SyncFeedback.Running)googleSyncFeedback=SyncFeedback.Warning',bg)
        self.assertIn('coordinator.ApplyAsync(review,true,true,ct)',bg)
        self.assertIn('settingsEditor?.RefreshSyncedSettings?.Invoke(config)',bg)
    def test_language_order_does_not_change_translation_indices(self):
        ui=(M/'UiLanguage.cs').read_text();main=(M/'MainWindow.xaml.cs').read_text()
        self.assertIn('"Magyar (Hungarian)"',ui)
        self.assertIn('"Hrvatski (Croatian)"',ui)
        self.assertIn('UiLanguage.Codes[languageOrder[',main)
        self.assertIn('UiLanguage.Codes[i]=="en"?0',main)
        self.assertIn(' / Language',main)
