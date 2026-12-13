import json, re, struct, unittest
import xml.etree.ElementTree as ET
from pathlib import Path
ROOT = Path(__file__).resolve().parents[1]
M = ROOT / 'manager/ZPassage'
class TestLocalization(unittest.TestCase):
    def test_catalog_coverage(self):
        source = (M/'UiLanguage.cs').read_text(encoding='utf-8')
        rows = re.findall(r'\["([^"\n]+)"\] = new\[\] \{ (.*?) \},', source)
        keys = set(re.findall(r'T\("(?:[^"\\]|\\.)*"\s*,\s*"((?:[^"\\]|\\.)*)"\)', '\n'.join(p.read_text(encoding='utf-8') for p in M.glob('*.cs') if p.name!='UiLanguage.cs')))
        google_keys = set(re.findall(r'T\("[^"]*",\s*"([^"]*)"\)', (M/'GoogleSettings.cs').read_text(encoding='utf-8')+(M/'GoogleConsentUi.cs').read_text(encoding='utf-8')))
        catalog=set(k for k,v in rows)
        # All live navigation, consent and status controls require translations.
        for required in ['Sign in with Google','Disconnect Google account','Sync now','Allow cloud HMI previews','Account connected.','Allow synchronization','Allow']:
            self.assertIn(required,catalog)
            self.assertIn(required,google_keys)
        page_keys = set(re.findall(r'UiLanguage.Translate\(lang,"[^"]*","([^"]*)"\)', (M/'GoogleOAuthPage.cs').read_text(encoding="utf-8")))
        self.assertTrue(page_keys <= catalog)
        error_keys = set(re.findall(r'UiLanguage.Translate\([^,]+,\s*"[^"]*",\s*"([^"]*)"\)', (M/'App.xaml.cs').read_text(encoding='utf-8')+(M/'UserFacingError.cs').read_text(encoding='utf-8')))
        self.assertTrue(error_keys <= catalog)
        self.assertTrue(keys | google_keys | page_keys | error_keys <= catalog, (keys | google_keys | page_keys | error_keys)-catalog)
        live='\n'.join(p.read_text(encoding='utf-8') for p in M.glob('*.cs') if p.name!='UiLanguage.cs')
        self.assertFalse({k for k in catalog if '"'+k+'"' not in live})
        self.assertEqual(len(rows), len(catalog))
        for k,v in rows:
            values = json.loads('['+v+']')
            self.assertEqual(len(values), 22, k)
            self.assertTrue(all(x.strip() for x in values), k)
    def test_icon(self):
        data = (M/'Assets/Z-Passage.ico').read_bytes()
        zero, typ, count = struct.unpack_from('<HHH', data)
        self.assertEqual((zero, typ, count), (0,1,7))
        sizes=[]
        for i in range(count):
            w,h,_,_,_,_,length,offset=struct.unpack_from('<BBBBHHII', data, 6+16*i)
            self.assertEqual(w,h)
            sizes.append(w or 256)
            self.assertLessEqual(offset+length,len(data))
            self.assertGreater(length,0)
        self.assertEqual(sorted(sizes),[16,24,32,48,64,128,256])
    def test_ui_contract(self):
        xaml=(M/'MainWindow.xaml').read_text(encoding='utf-8')
        cs=(M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        self.assertNotIn('OpenManagerButton',xaml)
        self.assertNotIn('ThemeButton',xaml)
        self.assertNotIn('ThemeButton',cs)
        self.assertIn('var theme = new ComboBox',cs)
        self.assertIn('panel.Children.Add(SettingsLayout.Row(theme))',cs)
        self.assertIn('Grid.SetColumn(connect, 1)',cs)
        self.assertIn('connect.Click += (_, _) => Run(() => Open(p))',cs)
        self.assertIn('AppWindow.SetIcon(iconPath)',cs)
        self.assertIn('Assets/Z-Passage.ico',(M/'ZPassage.csproj').read_text(encoding="utf-8"))
        self.assertIn('Assets/Z-Passage.ico',(ROOT/'tools/Build-Manager.ps1').read_text(encoding="utf-8"))
    def test_plc_row_action_alignment(self):
        cs = (M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        row = cs.split('private void RefreshList()',1)[1].split('private PlcProfile? Selected()',1)[0]
        self.assertIn('const double actionHeight = 34;', row)
        self.assertEqual(row.count('Height = actionHeight'), 2)
        self.assertIn('Grid.SetColumn(connect, 1); addressRow.Children.Add(connect)', row)
        self.assertIn('Grid.SetColumn(more, 2); addressRow.Children.Add(more)', row)
        self.assertNotIn('row.Children.Add(more)', row)
        self.assertEqual(row.count('addressRow.ColumnDefinitions.Add('), 3)
        for name in ('connect', 'more'):
            declaration = next(line for line in row.splitlines() if f'var {name} = new Button' in line)
            self.assertIn('VerticalAlignment = VerticalAlignment.Center', declaration)
            self.assertIn('Margin = new Thickness(0)', declaration)
    def test_header_branding(self):
        ns = '{http://schemas.microsoft.com/winfx/2006/xaml/presentation}'
        name = '{http://schemas.microsoft.com/winfx/2006/xaml}Name'
        tree = ET.parse(M/'MainWindow.xaml')
        header = next(e for e in tree.iter() if e.get(name) == 'HeaderText')
        icon = next(e for e in header if e.get(name) == 'HeaderIcon')
        self.assertEqual(icon.tag, ns+'Image')
        self.assertEqual(icon.get('Width'), '44')
        footer = next(e for e in tree.iter(ns+'StackPanel') if any(c.get('Text') == 'Solutions by Ivan Zelenika' for c in e))
        self.assertEqual([c.get(name) for c in footer if c.get(name)=='VersionLabel'], ['VersionLabel'])
        self.assertEqual([c.get('Text') for c in footer], [None,'Solutions by Ivan Zelenika'])
        self.assertIn('VersionLabel.Text = DisplayUpdateVersion(InstalledUpdateVersion)',(M/'MainWindow.xaml.cs').read_text(encoding='utf-8'))
        png = (ROOT/'branding/HeaderIcon.png').read_bytes()
        self.assertEqual(png[:8], b'\x89PNG\r\n\x1a\n')
        self.assertEqual(struct.unpack_from('>II', png, 16), (128,128))
        self.assertNotIn('HeaderIcon.png', (M/'ZPassage.csproj').read_text(encoding="utf-8"))
        self.assertFalse(list(M.rglob('HeaderIcon.png')), 'Header icon must be outside project PRI discovery')
        build = (ROOT/'tools/Build-Manager.ps1').read_text(encoding="utf-8")
        self.assertIn('branding/HeaderIcon.png', build)
        self.assertIn("Join-Path $assets 'HeaderIcon.png'", build)
        self.assertIn('Header icon publication integrity check failed', build)
        cs = (M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        self.assertNotIn('ms-appx:///Assets/HeaderIcon.png', cs)
        self.assertIn('Path.Combine(AppContext.BaseDirectory, "Assets", "HeaderIcon.png")', cs)
        self.assertIn('bitmap.SetSourceAsync(stream)', cs)
        self.assertIn('HeaderIcon.Source = bitmap', cs)
        self.assertIn('headerIconLoaded.Task.WaitAsync', cs)
    def test_compact_search(self):
        ns = '{http://schemas.microsoft.com/winfx/2006/xaml/presentation}'
        name = '{http://schemas.microsoft.com/winfx/2006/xaml}Name'
        tree = ET.parse(M/'MainWindow.xaml')
        header = next(e for e in tree.iter() if e.get(name) == 'HeaderGrid')
        controls = {e.get(name): e for e in header}
        self.assertEqual(controls['Search'].get('Visibility'), 'Collapsed')
        self.assertEqual(controls['Search'].get('Grid.Column'), '1')
        self.assertEqual(controls['SearchButton'].get('Grid.Column'), '2')
        self.assertEqual(controls['AddButton'].get('Grid.Column'), '3')
        self.assertEqual(controls['SearchButton'].find(ns+'SymbolIcon').get('Symbol'), 'Find')
        self.assertEqual(controls['Search'].get('KeyDown'), 'Search_KeyDown')
        cs = (M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        self.assertIn('Search.Text = ""; RefreshList();', cs)
        self.assertIn('VirtualKey.Escape', cs)
        self.assertIn('Search.Focus(FocusState.Programmatic)', cs)
        self.assertIn('Grid.SetColumn(Search, compact ? 0 : 1)', cs)
    def test_native_title_bar(self):
        cs = (M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        for item in ('AppWindowTitleBar.IsCustomizationSupported()', 'AppWindow.TitleBar.PreferredTheme', 'TitleBarTheme.Dark', 'TitleBarTheme.Light', 'TitleBarTheme.UseDefaultAppMode', 'ApplyTheme(config.Theme);'):
            self.assertIn(item, cs)
        self.assertNotIn('ExtendsContentIntoTitleBar = true', cs)
        self.assertNotIn('SetTitleBar(', cs)
        self.assertNotIn('IntegratedTitleBar', (M/'MainWindow.xaml').read_text(encoding="utf-8"))
        self.assertIn('Native title bar theme did not apply.', (M/'MainWindow.AppearanceDiagnostics.cs').read_text(encoding='utf-8-sig'))
        self.assertIn('Search did not filter the test profile.', cs)
    def test_material_contract(self):
        cs = (M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        for token in ('PersistentMaterialBackdrop.Supports(mode)','new PersistentMaterialBackdrop(mode)','new AcrylicBrush','ApplySolidBackground()', 'AppearancePreferences.Save(store, PreviewMaterial())','await settings.ShowAsync();','settings.Closed += (_, _) => disposeGoogle?.Invoke();'):
            self.assertIn(token, cs)
        self.assertNotIn('theme.SelectionChanged', cs)
        self.assertNotIn('backdrop.SelectionChanged', cs)
        prefs = (M/'AppearancePreferences.cs').read_text(encoding='utf-8')
        self.assertIn('"appearance-v1.json"', prefs)
        self.assertIn('ProfileStore.AtomicWrite', prefs)
        self.assertIn('"mica-alt", "mica", "acrylic", "solid"', prefs)
        self.assertNotIn('appearance-v1.json', (M/'ProfileStore.cs').read_text(encoding='utf-8'))
    def test_persistent_material_focus_policy(self):
        cs = (M/'PersistentMaterialBackdrop.cs').read_text(encoding='utf-8')
        for token in ('MicaKind.BaseAlt', 'MicaKind.Base', 'new DesktopAcrylicController()',
                      'visualConfig = new SystemBackdropConfiguration()',
                      'GetDefaultSystemBackdropConfiguration(connectedTarget, xamlRoot)',
                      'visualConfig.IsInputActive = true;', 'ElementTheme.Dark => SystemBackdropTheme.Dark',
                      'visualConfig.IsHighContrast = defaults.IsHighContrast;',
                      'visualConfig.HighContrastBackgroundColor = defaults.HighContrastBackgroundColor;',
                      'controller.SetSystemBackdropConfiguration(visualConfig)',
                      'OnDefaultSystemBackdropConfigurationChanged', 'SyncConfiguration(xamlRoot)',
                      'previous.RemoveSystemBackdropTarget(disconnectedTarget)',
                      '((IDisposable)previous).Dispose()', 'MicaController.IsSupported()',
                      'DesktopAcrylicController.IsSupported()'):
            self.assertIn(token, cs)
        self.assertNotIn('defaults.IsInputActive =', cs)
        self.assertNotIn('SetForegroundWindow', cs)
        self.assertNotIn('controller.SetSystemBackdropConfiguration(defaults)', cs)
        main = (M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
        self.assertIn('backdrop.HasPersistentVisualConfiguration', main)
if __name__=='__main__': unittest.main()
