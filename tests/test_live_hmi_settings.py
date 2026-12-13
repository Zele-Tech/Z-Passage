from pathlib import Path
import unittest
R=Path(__file__).resolve().parents[1]; M=R/'manager/ZPassage'; E=R/'engine-source/vncviewer'
def read(p): return p.read_text(encoding='utf-8')
class LiveHmiTests(unittest.TestCase):
 def test_live_path_and_profile_scoped_writes(self):
  p=read(M/'ViewerPreferences.cs'); launch=read(M/'LaunchContract.cs'); app=read(M/'App.xaml.cs')
  self.assertIn('LivePath(store,id)',p);self.assertIn('ProfileStore.AtomicWrite(LivePath',p)
  self.assertIn('SetViewOnly(ProfileStore store,string id,bool enabled)',p)
  self.assertIn('current.Viewer with { ViewOnly=enabled }',p)
  self.assertIn('DeviceViewerSettings.PublishAll(store)',read(M/'MainWindow.xaml.cs'))
  self.assertIn('DeviceViewerSettings.SaveOverride(store, profile.Id, controls.Read())',read(M/'HmiSettingsWindow.cs'))
  self.assertIn('-PLCLiveSettingsPath=',launch);self.assertIn('--set-view-only',app)
 def test_readonly_input_and_toolbar(self):
  w=read(E/'DesktopWindow.cxx');v=read(E/'Viewport.cxx')
  self.assertIn('toolbarCount=8',w);self.assertIn('PlcViewOnly,0,PlcClose',w)
  self.assertIn('self->prepareViewOnly(); viewOnly.setParam(true);',w)
  self.assertIn('if (persistViewOnly(next))',w)
  self.assertIn('writePointerEvent(lastPointerPos,0)',v);self.assertIn('resetEmulation();',v)
  self.assertIn('if (viewOnly || !sendClipboard) return 1;',v)
  self.assertIn('waitForNeutralPointer=true;',v)
 def test_explicit_auth_retry(self):
  w=read(E/'vncviewer.cxx');u=read(E/'UserDialog.cxx');c=read(E/'CConn.cxx');a=read(E/'PlcAuthText.h')
  self.assertIn('if(authFailed)',w);self.assertIn('A::Cancel',w);self.assertIn('A::Retry',w);self.assertIn('A::Edit',w)
  self.assertIn('UserDialog::chooseAuthRetry(choice)',w)
  self.assertIn('if (cc->persistentWindow) plc_auth_failed();',c)
  self.assertIn('if(mode==2)',u);self.assertIn('plc::promptPassword(secure_,user,*password,allowSave,true)',u)
  self.assertIn('Uredi lozinku',a)
 def test_no_credentials_in_live_channel(self):
  p=read(M/'ViewerPreferences.cs').split('internal static void PublishLive',1)[1].split('internal static void PublishAll',1)[0]
  self.assertNotIn('ProtectedPassword',p); self.assertNotIn('SecurityTypes',p)
  w=read(E/'vncviewer.cxx');self.assertIn('FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE',w)
  self.assertIn('parseLiveOptions',w);self.assertIn('next==applied',w)
if __name__=='__main__': unittest.main()
