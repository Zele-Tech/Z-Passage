from pathlib import Path
import json,re,unittest
R=Path(__file__).resolve().parents[1];M=R/'manager/ZPassage'
class Phase09(unittest.TestCase):
 def test_automatic_sync_catalog(self):
  rows={k:json.loads('['+v+']') for k,v in re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},',(M/'UiLanguage.cs').read_text())}
  for removed in ['Google – sync review','Prepare review','Resolve selected conflicts','Confirm and sync','Review and maintenance']:
   self.assertNotIn(removed,rows)
  for key in ['Sign in with Google','Sync now','Allow synchronization','Enable password sync','Saved PLC passwords sync with encryption.','PLC passwords could not be synced. Z-Passage will retry.']:
   self.assertEqual(len(rows[key]),22);self.assertTrue(all(x.strip() for x in rows[key]))
 def test_post_login_sync_not_deferred_by_settings(self):
  s=(M/'GoogleSettings.cs').read_text().split('if(startSync&&!closed)',1)[1].split('async Task StartSync()',1)[0]
  self.assertIn('if(await ConfirmGoogleSyncConsentAsync((FrameworkElement)editor.Content,enablePasswords:true)&&!closed)',s);self.assertIn('await GoogleBackgroundTickAsync(manual:true)',s);self.assertNotIn('Close()',s)
 def test_review_sync_updates_timestamp_after_apply(self):
  s=(M/'GoogleBackground.cs').read_text().split('private async Task GoogleBackgroundTickAsync',1)[1]
  self.assertLess(s.index('await coordinator.ApplyAsync'),s.index('lastGoogleSync=DateTimeOffset.Now'));self.assertLess(s.index('lastGoogleSync=DateTimeOffset.Now'),s.index('GoogleAccountPresentation.Save'));self.assertIn('RememberGoogleProfile(session.Transport.Profile)',s)
