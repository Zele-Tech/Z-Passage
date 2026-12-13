"""Source contracts only, not a substitute for C# compilation or network testing."""
import unittest
from pathlib import Path
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
class Phase03(unittest.TestCase):
 def test_support(self):
  s=(M/'MainWindow.xaml.cs').read_text().split('CreateTipsWindow()',1)[1].split('private void Settings_Click',1)[0]
  self.assertIn('new[] { 3, 8, 14 }',s)
  self.assertNotIn('NumberBox',s)
  self.assertLess(s.index('await window.ShowAsync()'),s.index('LaunchUriAsync'))
  self.assertIn('links[cards.SelectedIndex]',s)
  self.assertEqual(s.count('https://ko-fi.com/zeletech/donate'),3)
 def test_manifest(self):
  s=(M/'UpdateRelease.cs').read_text()
  for text in ('RSASignaturePadding.Pss','version <= installed','Architecture.Arm64','Architecture.X64','approvedOrigin.IdnHost','FixedTimeEquals'):
   self.assertIn(text,s)
 def test_download(self):
  s=(M/'UpdateDownload.cs').read_text()
  for text in ('SHGetKnownFolderPath','374DE290-123F-4565-9164-39C4925E467B','AllowAutoRedirect = false','FileMode.CreateNew','overwrite: false','if (ownsPartial)','total > asset.Size'):
   self.assertIn(text,s)
  self.assertNotIn('Process.Start',s)
