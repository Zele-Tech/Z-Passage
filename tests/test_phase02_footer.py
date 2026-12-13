import unittest
from pathlib import Path
import xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
class Phase02(unittest.TestCase):
 def test_footer(self):
  ns='{http://schemas.microsoft.com/winfx/2006/xaml/presentation}'; name='{http://schemas.microsoft.com/winfx/2006/xaml}Name'
  footer=next(e for e in ET.parse(M/'MainWindow.xaml').iter(ns+'Grid') if e.get('Grid.Row')=='3')
  panels=footer.findall(ns+'StackPanel'); self.assertEqual(panels[0].get('HorizontalAlignment'),'Left'); self.assertEqual(panels[1].get('HorizontalAlignment'),'Right')
  buttons=panels[1].findall(ns+'Button'); self.assertEqual([b.get(name) for b in buttons],['UpdateButton','SupportButton','SettingsButton']); self.assertTrue(all(b.get('Width')==b.get('Height')=='38' for b in buttons))
 def test_support(self):
  s=(M/'MainWindow.xaml.cs').read_text(); part=s.split('private void Support_Click',1)[1].split('private void Settings_Click',1)[0]; self.assertLess(part.index('await window.ShowAsync()'),part.index('LaunchUriAsync')); self.assertIn('https://ko-fi.com/zeletech',part); self.assertNotIn('WebView',part)
 def test_shortcut_icon(self):
  s=(R/'installer/Z-Passage.iss').read_text(); self.assertEqual(s.count('IconFilename: "{app}\\Assets\\Z-Passage.ico"'),3); self.assertIn('"Assets", "Z-Passage.ico"',(M/'StartupSettings.cs').read_text())
