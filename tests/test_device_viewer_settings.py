"""Static wiring checks; behavioral C# cases are executed by BUILD.cmd on Windows."""
import unittest
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
M=ROOT/'manager/ZPassage'
P=(M/'ViewerPreferences.cs').read_text(encoding='utf-8')
W=(M/'MainWindow.xaml.cs').read_text(encoding='utf-8')
H=(M/'HmiSettingsControls.cs').read_text(encoding='utf-8')
L=(M/'LaunchContract.cs').read_text(encoding='utf-8')
S=(M/'ProfileStore.cs').read_text(encoding='utf-8')
class DeviceViewerSettingsTests(unittest.TestCase):
    def test_separate_storage(self):
        self.assertIn('ProfilePath(id, "viewer-overrides-v1", ".json")',S)
        self.assertIn('ProfileStore.AtomicWrite(path, data)',P)
        self.assertNotIn('DeviceViewerSettings',S)
        self.assertIn('public int Schema { get; init; } = 1;',S)
    def test_inheritance(self):
        self.assertIn('LoadOverride(store, id) ?? Global(store)',P)
        self.assertIn('if (value is null) {',P)
        self.assertIn('if (File.Exists(path)) File.Delete(path);',P)
        self.assertIn('PublishLive(store,id,Global(store))',P)
        self.assertIn('Viewer = ViewerPreferences.Load(store), Advanced = AdvancedViewerPreferences.Load(store)',P)
    def test_launch(self):
        for arg in ('DeviceViewerSettings.Resolve(store, profile.Id)','effective.Viewer.Arguments()','effective.Advanced.Arguments()','effective.AutoReconnect','effective.RetrySeconds','effective.RetryLimit'):
            self.assertIn(arg,L)
    def test_window_and_quality_grouping(self):
        self.assertIn('display.Children.Add(SettingsLayout.Row(maximize))',H)
        self.assertIn('StartMaximized = maximize.IsOn',H)
        self.assertIn('"-Maximize=" + B(StartMaximized)',P)
        self.assertIn('picture.Children.Add(SettingsLayout.Row(autoQuality))',H)
        self.assertNotIn('panel.Children.Add(SettingsLayout.Row(autoQuality))',H)
        self.assertLess(H.index('picture.Children.Add(SettingsLayout.Row(autoQuality))'),H.index('picture.Children.Add(SettingsLayout.Row(enc))'))
        window=(ROOT/'engine-source/vncviewer/DesktopWindow.cxx').read_text(encoding='utf-8')
        main=(ROOT/'engine-source/vncviewer/vncviewer.cxx').read_text(encoding='utf-8')
        self.assertIn('else if (::maximize && !plcStartupFullscreen)',window)
        self.assertIn('maximizeWindow();',window)
        self.assertNotIn('maximize.setParam(false)',main)
    def test_editor_uses_typed_initial_settings(self):
        editor=H.split('BuildViewerEditor(DeviceViewerSettings initial,',1)[1]
        self.assertIn('var viewer = initial.Viewer;',editor)
        self.assertIn('var advanced = initial.Advanced;',editor)
        self.assertNotIn('Advancedinitial',W)
        self.assertIn('public AdvancedViewerPreferences Advanced { get; init; }',P)
    def test_same_editor_and_reset(self):
        self.assertIn('BuildViewerEditor(savedOverride ?? DeviceViewerSettings.Global(store), T)',H)
        self.assertIn('BuildViewerEditor(DeviceViewerSettings.Global(store), T)',H)
        self.assertIn('inherit.IsOn = true;',H)
        self.assertIn('inherit.IsOn ? null : viewerEditor.Read()',H)
        self.assertIn('pendingViewer = overrideEditor.Read()',W)
        self.assertIn('DeviceViewerSettings.SaveOverride(store, savedId, pendingViewer)',W)
        self.assertIn('DeviceViewerSettings.SaveOverride(store, p.Id, null)',W)
if __name__=='__main__': unittest.main()
