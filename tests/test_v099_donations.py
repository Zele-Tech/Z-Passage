"""V0.99 source/geometry contracts; actual Windows UI remains a runtime check."""
import hashlib, importlib.util, json, re, unittest, xml.etree.ElementTree as ET
from pathlib import Path
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'
class V099(unittest.TestCase):
    def test_exact_donation_contract(self):
        s=(M/'MainWindow.xaml.cs').read_text(encoding='utf-8').split('CreateTipsWindow()',1)[1].split('private void Settings_Click',1)[0]
        self.assertEqual(re.findall(r'https://ko-fi\.com/[^" ]+',s),['https://ko-fi.com/zeletech/donate','https://ko-fi.com/zeletech/donate?amount=8','https://ko-fi.com/zeletech/donate?amount=14'])
        self.assertIn('new[] { 3, 8, 14 }',s)
        self.assertIn('T("Napojnice", "Tips")',s)
        self.assertIn('MaxWidth = 386',s)
        self.assertIn('links[cards.SelectedIndex]',s)
        self.assertLess(s.index('await window.ShowAsync()'),s.index('LaunchUriAsync'))
        self.assertNotIn('NumberBox',s); self.assertIn('Ivan Zelenika',s)
    def test_vector_assets_and_selection(self):
        s=(M/'DonationCards.cs').read_text(encoding='utf-8')
        art=s.split('string[] art = {',1)[1].split('var canvas',1)[0]
        vectors=re.findall(r'"""\s*(.*?)\s*"""',art,re.S)
        self.assertEqual(len(vectors),3)
        for v in vectors:
            root=ET.fromstring('<Canvas>'+v+'</Canvas>')
            self.assertGreater(len(root),3)
            self.assertTrue(all(e.tag in ('Path','Ellipse','Rectangle') for e in root))
        for x in ('49B8F2','48C99A','E5BC60','options[0].IsChecked = true','SelectedIndex = selected','GridUnitType.Star','AutomationProperties.SetName','ContentPresenter','LightSelected','DarkSelected'):
            self.assertIn(x,s)
    def test_public_password_reset_and_patch(self):
        s=(R/'engine-source/vncviewer/CConn.h').read_text()
        self.assertEqual(s.count('void resetPassword();'),1)
        self.assertLess(s.index('public:'),s.index('void resetPassword();'))
        self.assertLess(s.index('void resetPassword();'),s.index('protected:'))
        self.assertTrue((R/'patches/0033-password-reset-access.patch').is_file())
    def test_donation_translation_columns(self):
        s=(M/'UiLanguage.cs').read_text(encoding='utf-8')
        rows={k:json.loads('['+v+']') for k,v in re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},',s)}
        for key in ('Coffee','Sandwich','Pizza','Continue to Ko-fi','Thank you for using Z-Passage!','Many hours of development, testing and refinement have gone into Z-Passage.','If the app makes your everyday work easier, you can treat me to a coffee, a sandwich or a pizza and help support its continued development.'):
            self.assertEqual(len(rows[key]),22);self.assertTrue(all(v.strip() for v in rows[key]))
    def test_optional_production_config_shape(self):
        spec=importlib.util.spec_from_file_location('pack',R/'tools/Pack-InstallerSource.py'); pack=importlib.util.module_from_spec(spec);spec.loader.exec_module(pack)
        key=R/'branding/update-public.pem'; oauth=R/'credentials/google-oauth.production.json'
        if key.exists(): self.assertTrue(pack.is_public_update_key(R,key))
        if oauth.exists():
            d=json.loads(oauth.read_bytes());self.assertEqual(set(d),{'installed'});self.assertEqual(d['installed']['project_id'],'z-passage')
            self.assertFalse({'access_token','refresh_token'} & d['installed'].keys())
        self.assertIn('OAuth publication integrity check failed',(R/'tools/Build-Manager.ps1').read_text())
