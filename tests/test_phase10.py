"""Static checks for phase 10; Windows execution remains unverified."""
from pathlib import Path
import unittest,re,json
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
class Phase10(unittest.TestCase):
 def test_reuse_collision_copy(self):
  s=(M/'UpdateDownload.cs').read_text()
  self.assertIn('Guid.TryParseExact(suffix, "N", out _)',s)
  self.assertIn('await IsReusableAsync(candidate, asset, ct)',s)
  self.assertIn('FileAttributes.ReparsePoint',s)
  self.assertLess(s.index('await IsReusableAsync(candidate'),s.index('client.GetAsync'))
  self.assertIn('UpdateRelease.MatchesAsync(path, asset, ct)',s)
 def test_stale_release(self):
  s=(M/'MainWindow.Updates.cs').read_text()
  self.assertLess(s.index('checkingUpdate || availableUpdate != asset'),s.index('await UpdateDownload.DownloadAsync'))
 def test_catalog(self):
  rows={k:json.loads('['+v+']') for k,v in re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},',(M/'UiLanguage.cs').read_text())}
  for removed in ['Google workspace status','Recover pending profile write','Allow HMI previews for this account','Disable HMI previews for this account','HMI preview consent','Consent removed. Cloud images were not deleted.']:
   self.assertNotIn(removed,rows)
  for k in ['Check for updates again.','Allow cloud HMI previews','Connect Google for automatic sync.','PLC profiles and settings sync automatically.']:
   self.assertEqual(len(rows[k]),22);self.assertTrue(all(x.strip() for x in rows[k]))
