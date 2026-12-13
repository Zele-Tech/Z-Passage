"""Static wiring checks, not a Windows GUI test."""
from pathlib import Path
import unittest
M=Path(__file__).resolve().parents[1]/'manager/ZPassage'
W=(M/'MainWindow.xaml.cs').read_text(encoding="utf-8")
E=(M/'SettingsEditorWindow.cs').read_text(encoding="utf-8")
class SettingsWindowTests(unittest.TestCase):
    def test_independent_native_window(self):
        self.assertIn('SettingsEditorWindow : Window',E)
        self.assertIn('(compactProfile ? 480 : 1050) * scale',E)
        self.assertIn('(compactProfile ? 620 : 800) * scale',E)
        self.assertIn('DisplayArea.GetFromWindowId(owner?.AppWindow.Id ?? AppWindow.Id',E)
        self.assertEqual(E.count('AppWindow.MoveAndResize('),1)
        for token in ('SetWindowPlacement','SetWindowSubclass','SetTitleBar(', 'ExtendsContentIntoTitleBar'):
            self.assertNotIn(token,E)
    def test_compact_profile_entry(self):
        block=W.split('private async Task Edit(PlcProfile? existing)',1)[1].split('private async Task ShowDiagnostics',1)[0]
        self.assertIn('compactProfile: true',block)
        self.assertIn('PlaceholderText = "192.168.1.100"',block)
        self.assertIn('PlcProfile.TryNormalizeAddress(ip.Text',block)
        self.assertIn('connectionDetails.Children.Add(port)',block)
        self.assertNotIn('panel.Children.Add(port)',block)
        self.assertIn('panel.Children.Add(connectionAdvanced)',block)
        self.assertIn('number is < 1 or > 65535',block)
        self.assertIn('p.Port == 5900 ? p.Ip',W)
        self.assertIn('compactProfile || e.NewSize.Width < 680',E)
    def test_sections(self):
        for section in ('General','HMI settings','Profiles and sync','About'):
            self.assertRegex(W, r'settings\.AddSection\(T\("[^"]+", "'+section+r'"\),')
        self.assertEqual(W.count('settings.AddSection('), 4)
        for group in ('Appearance', 'Startup', 'Updates', 'Profiles', 'Google sync'):
            self.assertRegex(W, r'AddGroup\(\w+, T\("[^"]+", "'+group+r'"\),')
        self.assertNotIn('MaxHeight = 500',W)
        self.assertIn('navigationColumn.Width = new GridLength(compact || singleSection ? 0 : 240)',E)
    def test_material_and_preview(self):
        self.assertIn('new PersistentMaterialBackdrop(material)',E)
        self.assertIn('surface.Background = SystemBackdrop is null',E)
        self.assertIn('surface.RequestedTheme = theme switch',E)
        self.assertIn('settings.Closed += (_, _) => disposeGoogle?.Invoke();',W)
        self.assertIn('await settings.ShowAsync();',W)
    def test_save_validation_and_single_editor(self):
        self.assertEqual(W.count('if (RevealSettingsEditor()) return;'),2)
        self.assertIn('save.Click += (_, _) => CommitFromButton(SaveAndClose);', E)
        self.assertIn('try { error.Visibility = Visibility.Collapsed; commit(); }',E)
        self.assertIn('apply.Click += (_, _) => CommitFromButton(ApplyChanges);',E)
        self.assertRegex(E, r'ApplyChanges\(\);\s+accepted = true;\s+Close\(\);')
        self.assertIn('ApplyChanges() => SaveAction?.Invoke()',E)
        self.assertIn('error.Text = UserFacingError.Describe(e, this.language)',E)
        self.assertIn('settings.SaveAction = () => {',W)
        self.assertIn('selected = viewerEditor.Read();',W)
        self.assertIn('if(previewBefore!=previewAfter)GooglePreviewPreference.Save(store,previewAfter);',W)
        self.assertIn('!previewBefore && previewAfter && GoogleTokenStore.Exists(store)',W)
        self.assertIn('if (await editor.ShowAsync() && savedId is not null)',W)
        self.assertIn('completion.TrySetResult(accepted)',E)
    def test_direct_hmi_settings_launch(self):
        app=(M/'App.xaml.cs').read_text(encoding="utf-8")
        direct=(M/'HmiSettingsWindow.cs').read_text(encoding="utf-8")
        contract=(M/'LaunchContract.cs').read_text(encoding="utf-8")
        block=app[app.index('string? settingsId = LaunchContract.ResolveHmiSettings'):app.index('bool startupManager = argv.SequenceEqual')]
        self.assertIn('config.Profiles.Single(p => p.Id == settingsId)',block)
        self.assertIn('editor.Reveal()',block)
        self.assertNotIn('new MainWindow',block)
        self.assertNotIn('LaunchContract.Open(',block)
        self.assertIn('args[0] != "--hmi-settings"',contract)
        self.assertIn('args.Length != 2 || !config.Profiles.Any(p => p.Id == args[1])',contract)
        self.assertIn('HmiSettingsControls.BuildOverride',direct)
        self.assertIn('HmiSettingsControls.BuildOverride',W)
        self.assertIn('DeviceViewerSettings.SaveOverride(store, profile.Id, controls.Read())',direct)
        self.assertNotIn('store.Update(',direct)
        self.assertNotIn('LaunchContract.Open(',direct)
        self.assertIn('new MaintenanceShutdown',direct)
        self.assertIn('AppearancePreferences.Load(store)',direct)
    def test_profile_editor_lease(self):
        direct=(M/'HmiSettingsWindow.cs').read_text(encoding="utf-8")
        lease=(M/'ProfileEditorSession.cs').read_text(encoding="utf-8")
        self.assertIn('ProfileEditorSession.TryOpen(profile.Id)',direct)
        self.assertIn('ProfileEditorSession.TryOpen(existing.Id)',W)
        self.assertIn('if (created) return new ProfileEditorSession',lease)
        self.assertIn('GetPropW(h, property)',lease)
        self.assertIn('SetForegroundWindow(h)',lease)
        self.assertIn('session.Dispose()',direct)
        self.assertNotIn('SetWindowPlacement',lease)
        self.assertNotIn('SetWindowPos',lease)
if __name__=='__main__': unittest.main()
