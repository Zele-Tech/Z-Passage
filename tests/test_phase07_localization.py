from pathlib import Path
import json,re,unittest
R=Path(__file__).resolve().parents[1];M=R/'manager/ZPassage';E=R/'engine-source/vncviewer'
NEW=['zh-CN','zh-TW','ja','ko','he','ar','hi','vi','th','id']
class Phase07(unittest.TestCase):
 def test_catalog_column_alignment(self):
  s=(M/'UiLanguage.cs').read_text();codes=json.loads('['+re.search(r'Codes = \{ (.*?) \}',s)[1]+']');names=json.loads('['+re.search(r'Names = \{ (.*?) \}',s)[1]+']');self.assertEqual(len(codes),25);self.assertEqual(len(names),25);self.assertEqual(codes[-10:],NEW);self.assertEqual(len(set(codes)),25)
  rows={k:json.loads('['+v+']') for k,v in re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},',s)};self.assertGreaterEqual(len(rows),180);self.assertTrue(all(len(v)==22 and all(x.strip() for x in v) for v in rows.values()));self.assertEqual(rows['Settings'][-10:],['设置','設定','設定','설정','הגדרות','الإعدادات','सेटिंग्स','Cài đặt','การตั้งค่า','Pengaturan']);self.assertTrue(all('(' in names[codes.index(c)] for c in NEW))
 def test_culture_and_direction(self):
  s=(M/'UiLanguage.cs').read_text();self.assertIn('parts.Contains("hant")',s);self.assertIn('parts.Contains("tw")',s);self.assertIn('Resolve(code) is "he" or "ar"',s)
  w=(M/'MainWindow.xaml.cs').read_text();self.assertIn('Root.FlowDirection = UiLanguage.IsRightToLeft',w);self.assertIn('var language = new ComboBox { FlowDirection = FlowDirection.LeftToRight',w);self.assertIn('var addressLabel = new TextBlock { FlowDirection = FlowDirection.LeftToRight',w);self.assertIn('FlowDirection="LeftToRight"',(M/'MainWindow.xaml').read_text());self.assertIn('surface.FlowDirection = rightToLeft',(M/'SettingsEditorWindow.cs').read_text())
 def test_native_auth_routes(self):
  w=(E/'vncviewer.cxx').read_text();h=(E/'PlcNativeDialog.h').read_text();self.assertIn('catch (const rfb::auth_error&)',w);self.assertIn('plc::nativeAuthFailure(fl_xid(window),lang)',w);self.assertIn('if(choice<0)',w);self.assertIn('UserDialog::chooseAuthRetry(choice)',w);self.assertIn('TDF_RTL_LAYOUT',h);self.assertIn('cfg.nDefaultButton=100',h);self.assertIn('selected==101?1:selected==102?2:0',h)
 def test_native_catalogs(self):
  for f,n in [('PlcAuthText.h',15),('PlcConnectionText.h',26),('PlcRetryText.h',14)]:
   s=(E/f).read_text();codes=json.loads('['+re.search(r'codes\[\]=\{(.*?)\};',s)[1]+']');self.assertEqual(codes[-10:],NEW);rows=re.findall(r'^    \{\s*(".*?")\s*\},',s,re.M);self.assertEqual(len(rows),n);self.assertTrue(all(len(json.loads('['+v+']'))==24 for v in rows))
