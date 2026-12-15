import unittest
from pathlib import Path
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
class Phase04(unittest.TestCase):
 def test_feed(self):
  s=(M/'UpdateFeed.cs').read_text()
  for x in ['if (!Configured)','AllowAutoRedirect = false','buffer.Length + n > limit','RuntimeInformation.ProcessArchitecture','UpdateRelease.Verify','stable.sig']:
   self.assertIn(x,s)
 def test_ui(self):
  s=(M/'MainWindow.Updates.cs').read_text()
  for x in ['updateSchedule.IsDue(Environment.TickCount64)','UpdateFeed.AutoEnabled(store)','Visibility.Collapsed','dialog.PrimaryButtonClick','updateLifetime.Cancel()','UpdateDownload.DownloadAsync']:
   self.assertIn(x,s)
  self.assertNotIn('Process.Start',s)  # Shell execution is isolated in UpdateInstall.
 def test_key_packaging(self):
  s=(R/'tools/Build-Manager.ps1').read_text()
  self.assertIn('BEGIN PUBLIC KEY',s)
  import importlib.util
  spec=importlib.util.spec_from_file_location('pack',R/'tools/Pack-InstallerSource.py'); pack=importlib.util.module_from_spec(spec);spec.loader.exec_module(pack)
  key=R/'branding/update-public.pem'
  if key.exists(): self.assertTrue(pack.is_public_update_key(R,key))
