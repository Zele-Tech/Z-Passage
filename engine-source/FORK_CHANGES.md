# Z-Passage fork changes

Base: TigerVNC 1.16.2 (bundled archive and SHA256SUMS).
Original author and licence notices remain in place. V0.54 adds dated notices on 2026-12-02.
Historical dates below are the dates of the archived patches, not an independently reconstructed commit history.

| Patch | Archive date |
|---|---|
| 0001-plc-persistent-window.patch | 2026-11-29 |
| 0002-plc-connect-preview.patch | 2026-11-29 |
| 0003-plc-manager-bridge.patch | 2026-11-29 |
| 0004-plc-single-session.patch | 2026-11-29 |
| 0005-plc-session-status-placement.patch | 2026-11-29 |
| 0006-plc-startup-codec-diagnostics.patch | 2026-11-29 |
| 0007-plc-retry-control.patch | 2026-11-29 |
| 0008-nettle4-winsock-compat.patch | 2026-11-29 |
| 0009-plc-window-title.patch | 2026-11-29 |
| 0010-configurable-reconnect.patch | 2026-11-29 |
| 0011-startup-fullscreen.patch | 2026-11-29 |
| 0012-hmi-options-cursor-branding.patch | 2026-11-29 |
| 0013-buffered-reconnect-paint.patch | 2026-11-29 |
| 0014-plc-local-scaling.patch | 2026-11-29 |
| 0015-thick-reconnect-ring.patch | 2026-11-29 |
| 0016-native-plc-menu.patch | 2026-11-29 |
| 0017-plc-floating-toolbar.patch | 2026-11-29 |
| 0018-plc-local-link-liveness.patch | 2026-11-30 |
| 0019-plc-maintenance-shutdown-branding.patch | 2026-11-30 |
| 0020-reconnect-antialias-focus.patch | 2026-11-30 |
| 0021-connection-presentation.patch | 2026-11-30 |
| 0022-direct-hmi-settings.patch | 2026-12-01 |
| 0023-plc-authentication-dialog.patch | 2026-12-01 |
| 0024-dedicated-plc-engine.patch | 2026-12-01 |
| 0025-licence-notices.patch | 2026-12-02 |
| 0026-quality-local-scaling.patch | 2026-12-09 |
| 0027-plc-maximized-window.patch | 2026-12-09 |
| 0028-z-passage-branding.patch | 2026-12-11 |
| 0029-live-settings-authentication.patch | 2026-12-11 |

## Modified upstream files
- `common/core/xdgdirs.cxx`
- `common/core/xdgdirs.h`
- `common/rdr/AESInStream.cxx`
- `common/rdr/AESOutStream.cxx`
- `common/rdr/FdInStream.cxx`
- `common/rfb/CConnection.cxx`
- `common/rfb/CConnection.h`
- `common/rfb/CSecurityDH.cxx`
- `common/rfb/CSecurityRSAAES.cxx`
- `common/rfb/Exception.h`
- `common/rfb/H264Decoder.cxx`
- `common/rfb/SSecurityRSAAES.cxx`
- `vncviewer/CConn.cxx`
- `vncviewer/CConn.h`
- `vncviewer/CMakeLists.txt`
- `vncviewer/DesktopWindow.cxx`
- `vncviewer/DesktopWindow.h`
- `vncviewer/OptionsDialog.cxx`
- `vncviewer/ServerDialog.cxx`
- `vncviewer/Surface.h`
- `vncviewer/Surface_Win32.cxx`
- `vncviewer/UserDialog.cxx`
- `vncviewer/UserDialog.h`
- `vncviewer/Viewport.cxx`
- `vncviewer/Viewport.h`
- `vncviewer/parameters.cxx`
- `vncviewer/parameters.h`
- `vncviewer/vncviewer.cxx`
- `vncviewer/vncviewer.h`
- `vncviewer/vncviewer.rc.in`

- `vncviewer/EmulateMB.h`

## New fork files
- `common/core/PlcNettleCompat.h`
- `media/icons/z-passage.ico`
- `vncviewer/PlcAuthDialog.h`
- `vncviewer/PlcAuthText.h`
- `vncviewer/PlcAuthWin.h`
- `vncviewer/PlcWindowAppearance.h`
- `vncviewer/PlcCodecPolicy.h`
- `vncviewer/PlcConnectionText.h`
- `vncviewer/PlcDiagnostics.cxx`
- `vncviewer/PlcDiagnostics.h`
- `vncviewer/PlcMenuText.h`
- `vncviewer/PlcLiveSettings.h`
- `vncviewer/PlcNativeDialog.h`
- `vncviewer/PlcPreview.cxx`
- `vncviewer/PlcPreview.h`
- `vncviewer/PlcReconnectPaint.h`
- `vncviewer/PlcRetryGate.h`
- `vncviewer/PlcRetryPresentation.h`
- `vncviewer/PlcRetryText.h`
- `vncviewer/PlcScaling.h`
- `vncviewer/PlcStartup.h`
- `vncviewer/PlcTcp.cxx`
- `vncviewer/PlcTcp.h`
- `vncviewer/PlcToolbarPolicy.h`

The new icon is also present as `manager/ZPassage/Assets/Z-Passage.ico` and a PNG.
The upstream archive is unmodified. The ordered patch series plus the icon reproduces the integrated source.

## Patch 0030 — V0.98 development phase 07 (2026-12-11)
Expanded dedicated PLC HMI authentication, connection, retry and menu catalogues to 24 languages. Route authentication failures through localized labels, with an optional Windows Unicode task dialog and a localized FLTK fallback. Runtime Windows testing remains pending.

## Patch 0032 — V0.98 candidate (2026-12-11)
- `vncviewer/PlcSecurityText.h`: localized security prompt summaries and decisions in 24 languages. All original technical details preserved; no changes to TLS or RSA certificate/key verification or acceptance rules.

## Patch 0033 — V0.99 (2026-12-11)
- `vncviewer/CConn.h`: expose the existing password-reset method to the external explicit authentication retry caller. No change to password handling or security decisions.
