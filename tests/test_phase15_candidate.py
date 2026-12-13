from pathlib import Path
import json,re,unittest
import xml.etree.ElementTree as ET
R=Path(__file__).resolve().parents[1]; V=R/'engine-source/vncviewer'; M=R/'manager/ZPassage'
class Phase15(unittest.TestCase):
 def test_security_catalog(self):
  s=(V/'PlcSecurityText.h').read_text(); rows=re.findall(r'^    \{(.*?)\}, // \w+$',s,re.M)
  self.assertEqual(len(rows),12)
  for row in rows:
   values=json.loads('['+row+']');self.assertEqual(len(values),24);self.assertTrue(all(x.strip() for x in values))
 def test_localized_consent_no_auto_trust(self):
  s=(V/'PlcNativeDialog.h').read_text().split('inline int nativeSecurityConsent',1)[1].split('inline int nativeAuthFailure',1)[0]
  self.assertIn('cfg.nDefaultButton=100',s);self.assertIn('return selected==101?1:0;',s);self.assertIn('prompt.original',s);self.assertIn('TDF_EXPANDED_BY_DEFAULT',s)
  d=(V/'UserDialog.cxx').read_text().split('bool UserDialog::showMsgBox',1)[1]
  self.assertIn('if(consent>=0)return consent==1;',d);self.assertIn('MB_YESNO|MB_DEFBUTTON2|MB_ICONWARNING)==IDYES',d);self.assertIn('+prompt.original',d)
 def test_managed_connection_no_raw_tcp_error(self):
  s=(V/'CConn.cxx').read_text();raw=s.index('abort_connection(_("Failed to connect');near=s[raw-200:raw]
  self.assertIn('if (persistentWindow)',near);self.assertIn('abort_connection_with_unexpected_error(e);',near)
  self.assertIn('plc::ConnectionText::OpenSavedPlc',(V/'vncviewer.cxx').read_text())
 def test_candidate_versions(self):
  version=ET.parse(M/'ZPassage.csproj').findtext('./PropertyGroup/Version')
  self.assertRegex(version,r'^\d+\.\d+\.\d+$')
  self.assertEqual(ET.parse(M/'app.manifest').getroot().find('{urn:schemas-microsoft-com:asm.v1}assemblyIdentity').get('version'),version+'.0')
  self.assertIn('x:Name="VersionLabel"',(M/'MainWindow.xaml').read_text())
  self.assertIn('VersionLabel.Text = DisplayUpdateVersion(InstalledUpdateVersion)',(M/'MainWindow.xaml.cs').read_text())
  self.assertIn('typeof(MainWindow).Assembly.GetName().Version!', (M/'MainWindow.Updates.cs').read_text())
 def test_normal_build_runs_phase_tests(self):
  self.assertIn('Run-SourceTests.py',(R/'tools/Build-All.ps1').read_text())
  self.assertIn("glob('test_*.py')",(R/'tools/Run-SourceTests.py').read_text())
  self.assertIn("'plc_security_text_test'",(R/'tools/Build-Engine.ps1').read_text())
if __name__=='__main__': unittest.main()
