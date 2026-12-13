"""Source integration assertions on the prepared engine; not GUI/runtime tests."""
import argparse
from pathlib import Path
p=argparse.ArgumentParser(); p.add_argument('--source',type=Path,required=True); a=p.parse_args()
root=Path(__file__).resolve().parents[1]; v=a.source/'vncviewer'; m=root/'manager/ZPassage'
assert (a.source/'media/icons/z-passage.ico').read_bytes()==(m/'Assets/Z-Passage.ico').read_bytes()
assert '/media/icons/z-passage.ico' in (v/'vncviewer.rc.in').read_text(encoding="utf-8")
viewport=(v/'Viewport.cxx').read_text(encoding='utf-8')
start=viewport.index('if (plcPersistentWindow && keySym == XK_F8)'); end=viewport.index('if (!cc->readyForInput())',start)
assert 'showPlcMenu();' in viewport[start:end] and 'return;' in viewport[start:end]
assert 'self->setCursor();' in viewport[viewport.index('void Viewport::handleOptions'):]
assert 'cursorIsBlank && alwaysCursor && (cursorType == "system")' in viewport
window=(v/'DesktopWindow.cxx').read_text(encoding='utf-8')
assert all(x in window for x in ('WM_COMMAND','SetWindowSubclass','DefSubclassProc','RemoveWindowSubclass','DwmSetWindowAttribute','FL_F + 8','FL_F + 11'))
assert 'comctl32 dwmapi' in (v/'CMakeLists.txt').read_text(encoding="utf-8")
assert 'PLCWindowTheme' in (v/'parameters.cxx').read_text(encoding="utf-8")
assert 'effective.Viewer.Arguments()' in (m/'LaunchContract.cs').read_text(encoding="utf-8")
assert '-AlwaysCursor=' in (m/'ViewerPreferences.cs').read_text(encoding="utf-8") and '"viewer-v1.json"' in (m/'ViewerPreferences.cs').read_text(encoding="utf-8")
print('HMI options, icon, local F8, caption and persisted defaults source contract PASS (not a Windows GUI test)')

# Reconnect must be painted into a private offscreen bitmap, never directly
# into the visible live framebuffer on the normal Windows path.
start=window.index('void DesktopWindow::draw()'); end=window.index('// X11 needs an off screen buffer',start)
block=window[start:end]
assert block.index('fl_begin_offscreen(')<block.index('drawDisconnected();')<block.index('fl_end_offscreen()')<block.index('fl_copy_offscreen(')
assert 'reconnectBuffer->width != w()' in block and 'reconnectBuffer->height != h()' in block
assert 'releaseReconnectBuffer();' in window[window.index('void DesktopWindow::frameReady()'):window.index('const rfb::PixelFormat &DesktopWindow::getPreferredPF()')]
assert 'releaseReconnectBuffer();' in window[window.index('DesktopWindow::~DesktopWindow()'):window.index('void DesktopWindow::attachConnection(')]
assert 'fraction = plc::retryPaintFraction(fraction, plcRetrySeconds);' in window
print('Reconnect offscreen paint, resize, release and presentation-only contract PASS (static)')

# Local display and remote framebuffer must never be conflated.
assert 'PLCFitWindow' in (v/'parameters.cxx').read_text(encoding='utf-8')
assert 'viewport->resizeFramebuffer(new_w, new_h)' in window
assert 'plc::fitRect(viewport->nativeWidth(),viewport->nativeHeight(),w(),h())' in window
assert 'viewport->resize(rect.x,rect.y,rect.w,rect.h)' in window
assert 'plc::sourcePixel(pos.x,w(),nativeWidth())' in viewport
assert 'plc::sourcePixel(pos.y,h(),nativeHeight())' in viewport
assert 'event == FL_PUSH || event == FL_MOUSEWHEEL' in viewport
surface=(v/'Surface_Win32.cxx').read_text(encoding='utf-8')
assert 'plc::scalePixels(data,w,h' in surface
assert 'width,height,clipX-x,clipY-y,clipW,clipH' in surface
assert 'plc::scaledDamage(r.tl.x,r.tl.y,r.br.x,r.br.y,' in viewport
assert 'frameBuffer->scaledDraw(dst, x(), y(), w(), h(), X, Y, W, H)' in viewport
assert surface.index('GdiFlush();') < surface.index('plc::scalePixels(data,w,h')
assert 'effective.Advanced.Arguments()' in (m/'LaunchContract.cs').read_text(encoding='utf-8')
prefs=(m/'ViewerPreferences.cs').read_text(encoding='utf-8')
for key in ('PLCFitWindow','PreferredEncoding','FullColor','LowColorLevel','NoJPEG','QualityLevel','CustomCompressLevel','CompressLevel','Shared','EmulateMiddleButton','FullscreenSystemKeys','PointerEventInterval','ShortcutModifiers','SecurityTypes','X509CA','X509CRL','RemoteResize'):
    assert '"-'+key+'=' in prefs, key
assert '"viewer-v1.json"' in prefs and '"viewer-v2.json"' in prefs
assert '"-RemoteResize=0"' in prefs
print('Local scaling, mouse mapping, advanced option launch and separate settings source contract PASS (static)')

# The new ring uses actual RGB coverage, not the GDI pie primitives.
ring=window[window.index('const int ringWidth='):window.index('line(std::to_string(retrySecondsLeft)')]
assert 'diameter/10' in ring and 'plc::retryRing(' in ring and 'fl_draw_image(' in ring
assert 'fl_pie(' not in ring and 'fl_arc(' not in ring
button=window[window.index('class PlcReconnectButton'):window.index('DesktopWindow::DesktopWindow(')]
assert 'Fl_Button::handle(event)' in button and 'Fl::focus()==this' in button
assert 'plc::retryButtonFace(' in button and 'draw_label(' in button
assert 'draw_focus(' not in button
print('Antialiased reconnect ring and custom accessible focus source contract PASS (static)')

# Windows PLC mode must never instantiate or invoke the upstream popup.
assert 'if (plcPersistentWindow || !contextMenu) return;' in viewport
assert 'if (!plcPersistentWindow) {\n    contextMenu = new Fl_Menu_Button' in viewport
assert 'if (plcPersistentWindow) ((DesktopWindow*)window())->showPlcMenu();' in viewport
assert 'if (!plcPersistentWindow && modifierMask)' in window
for token in ('ensureToolbar(hwnd,window)','CreateWindowExW(WS_EX_NOACTIVATE','PlcFit','PlcFullscreen','PlcRefresh','PlcInfo','PlcSettings','PlcClose','L"--hmi-settings "','self->cc->readyForInput()','Fl::remove_timeout(handlePlcMenu, this)'):
    assert token in window, token
assert 'addPlcSystemMenu' not in window
labels=(v/'PlcMenuText.h').read_text(encoding='utf-8')
for language in ('en','hr','de','fr','es','pt','pl','sl','it','cs','tr','ru','nl','hu'):
    assert '{"'+language+'",' in labels, language
assert 'SetMenu(hwnd,menu)' not in window and 'TrackPopupMenu(' not in window
for token in ('WS_CHILD','WS_CLIPCHILDREN','GetAsyncKeyState(VK_LBUTTON)','SetCapture(hwnd)','ReleaseCapture()','WM_MOUSEWHEEL','WM_MOUSEHWHEEL','WM_MOUSEACTIVATE','MA_NOACTIVATE','GetDpiForWindow','WM_NCDESTROY','TTM_ADDTOOLW','t->policy.toggle','t->policy.pinned','queuePlcMenu(commands[hit])'):
    assert token in window, token
assert 'repositionWidgets' not in window[window.index('static void placeToolbar'):window.index('void DesktopWindow::prepareViewOnly()')]
print('Floating HMI toolbar, local shortcuts, input isolation and translations PASS (static only)')

# V0.37: SetWindowSubclass and RemoveWindowSubclass must use the SAME
# callback pointer, not the numeric subclass identifier (Win32 SUBCLASSPROC).
import re
callback = re.search(r'LRESULT CALLBACK (\w+)\(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp,\s*UINT_PTR id,\s*DWORD_PTR data\)', window)
assert callback, 'Native subclass callback missing'
name = callback.group(1)
assert f'SetWindowSubclass(hwnd,{name},plcMenuSubclass,' in window
assert f'RemoveWindowSubclass(hwnd,{name},id)' in window
assert 'RemoveWindowSubclass(hwnd,plcMenuSubclass,id)' not in window
print('Win32 subclass registration/removal callback identity PASS (static)')

# V0.48 presentation only: classify explicit failure branches, and keep the
# existing retry scheduler and input guard independent of presentation.
conn=(v/'CConn.cxx').read_text(encoding='utf-8')
loop=(v/'vncviewer.cxx').read_text(encoding='utf-8')
for key in ('TcpTimeout','TcpFailed','LocalLink','HandshakeTimeout','FrameTimeout','PeerClosed','Codec'):
    assert 'LossReason::'+key in conn, key
assert 'if (!exitError) lastLoss = kind;' in loop
assert loop.index('window->setLossReason(lastLoss);') < loop.index('retryGate.failed(')
assert 'window->setConnectionStage(1);' in loop
assert 'persistentWindow->setConnectionStage(2);' in conn and 'desktop->setConnectionStage(3);' in conn
assert 'if (self->retryView==1) disconnect(); else plc_retry_now();' in window
assert 'lossReason=plc::LossReason::None;' in window
assert 'self->cc->connectionInfo()' in window and 'self->cc->getUpdateCount()' in window
print('Connection reason, real startup phase, cancel and connection info integration PASS (static only)')

# The gear opens only the selected profile's editor. No manager activation or reconnection.
action=window[window.index('case PlcSettings: {'):window.index('case PlcClose: disconnect();')]
for token in ('plcProfileId.getValueStr()', 'find_first_not_of("0123456789abcdef")', 'ShellExecuteExW(&launch)', 'AllowSetForegroundWindow(pid)', 'CloseHandle(launch.hProcess)'):
    assert token in action, token
assert 'L"--manager"' not in action and 'L"--plc' not in action
print('Direct per-PLC settings toolbar launch PASS (static only)')

# V0.52: PLC credentials use our own prompt and existing DPAPI profile schema.
auth=(v/'UserDialog.cxx').read_text(encoding='utf-8')
prompt=(v/'PlcAuthDialog.h').read_text(encoding='utf-8')
bridge=(v/'PlcAuthWin.h').read_text(encoding='utf-8')
launch=(m/'LaunchContract.cs').read_text(encoding='utf-8')
store=(m/'ProfileStore.cs').read_text(encoding='utf-8')
manager=(m/'MainWindow.xaml.cs').read_text(encoding='utf-8')
app=(m/'App.xaml.cs').read_text(encoding='utf-8')
assert auth.index('if (plcPersistentWindow) {',auth.index('void UserDialog::getUserPasswd')) < auth.index('char *envUsername')
assert 'plc::promptPassword(secure_,user,*password' in auth and 'input.type(FL_SECRET_INPUT)' in prompt
assert 'save.value(editing && allowSave ? 1 : 0)' in prompt and 'input.value("")' in prompt
assert 'Fl_Window win(530,user?365:315,"Z-Passage")' in prompt
assert 'if (candidateSave) confirmed=plc::saveAuthenticatedPassword(candidatePassword,candidateReplace);' in auth
assert conn.index('dlg.authenticationSucceeded();') > conn.index('void CConn::initDone()')
assert 'CryptProtectData' in bridge and 'CryptUnprotectData' in auth
assert bridge.index('CryptProtectData') < bridge.index('WriteFile') < bridge.index('CreateProcessW')
assert 'GetExitCodeProcess' in bridge and 'DeleteFileW(pending.c_str())' in bridge
assert 'L" --save-hmi-password "' in bridge or '--save-hmi-password' in bridge
assert 'store.CommitAuthenticatedPassword(argv[1], argv[2], argv[3])' in app
assert 'CredentialEndpoint(profile) != endpoint' in store and 'profile.ProtectedPassword is { Length: > 0 }' in store
assert 'CryptographicOperations.ZeroMemory(plain)' in store and 'ProtectedPassword = cipher' in store
assert 'start.ArgumentList.Add("-PLCProtectedPasswordPath=" + secret);' in launch and 'start.ArgumentList.Add("-PLCCredentialTarget=" + endpoint);' in launch
assert 'PasswordRevealMode = PasswordRevealMode.Peek' in manager and 'finally { pass.Password = ""; }' in manager
assert 'ProtectedData.Unprotect' not in manager and 'p.WithLocalPassword(x, keep.IsChecked == true)' in manager
assert 'prior.Id == Id ? prior.ProtectedPassword?.ToArray() : null' in store
print('PLC authentication dialog, post-authentication DPAPI commit and write-only credential UI PASS (static only)')
