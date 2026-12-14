# Z-Passage

![Z-Passage icon](branding/Z-Passage.svg)

**Industrial VNC access. Built for automation.**

I am a PLC programmer who works with VNC-enabled controllers and industrial HMI systems. I developed Z-Passage to simplify everyday access to these systems for PLC programmers, automation specialists, machine operators and control-room personnel.

Z-Passage is a native Windows VNC client designed for industrial PLC and HMI access, including VNC-enabled HMI/SCADA operator stations. It combines a WinUI 3 device manager with a separate native C++ viewer derived from TigerVNC 1.16.2. Local access requires neither a Google account nor an internet connection (network access to the device is required).

The goal is to let operators focus on their machines instead of managing remote connections. HMI windows can start with Windows and stay open during temporary connection interruptions, including PLC application downloads or restarts. When the VNC server becomes reachable again, Z-Passage can reconnect automatically; communication and control are unavailable during the interruption. Z-Passage is a viewer, not a SCADA platform.

## Features

- Saved PLC profiles, individual device shortcuts and independent HMI windows.
- Automatic HMI startup with Windows, configurable fullscreen and display scaling.
- Persistent HMI windows and automatic reconnection after temporary interruptions, including PLC application downloads and restarts.
- Windows x64 and ARM64 builds; localized interface.
- Optional Google Drive synchronization of profiles and supported settings, with optional encrypted password synchronization and HMI previews.
- Automatic synchronization without per-change review dialogs. Active HMI sessions are protected from disruptive remote changes.
- Signed update manifests with verified installer downloads.

## Download

See [GitHub Releases](https://github.com/Zele-Tech/Z-Passage/releases) for published versions and matching source archives. Choose ARM64 for Windows on ARM (including Snapdragon), or x64 for Intel/AMD Windows. If no release is listed, public installers are not available yet. The website is [z-passage.zele-tech.com](https://z-passage.zele-tech.com/).

## Build from source

See [Build instructions](docs/BUILD.md). Run `BUILD.cmd` on Windows. The integrated C++ engine, original TigerVNC archive and patches are included. Google synchronization is optional; see [Google setup](docs/GOOGLE_SYNC_SETUP.md) for distributor and fork configuration. Do not publish local credentials or private update signing keys.

## Privacy and industrial safety

Only connect to equipment you are authorized to access. Z-Passage is a remote viewer, not a machine safety system or emergency stop. HMI previews may be stale. Saved passwords are protected locally; when password synchronization is authorized, passwords are encrypted before transfer to Google Drive. The Cloudflare key service authenticates Google identity and provides the account-specific key; this is not a zero-knowledge system. See the [privacy policy](https://z-passage.zele-tech.com/privacy) and [terms](https://z-passage.zele-tech.com/terms).

## License and credits

Original Manager source: MIT OR GPL-2.0-or-later. The TigerVNC-derived HMI retains its GPL and upstream terms; other original contributions remain GPL-2.0-or-later unless specified otherwise. See [LICENSE-MIT.txt](LICENSE-MIT.txt), [LICENSE](LICENSE), [COPYRIGHT.md](COPYRIGHT.md), [engine notices](engine-source/FORK_CHANGES.md) and [third-party notices](installer/THIRD_PARTY.txt). Upstream: [TigerVNC](https://github.com/TigerVNC/tigervnc). Third-party components and marks retain their respective terms. Z-Passage is independent and not endorsed by TigerVNC or Google.

Developed by Ivan Zelenika — Zele-Tech.

See [CHANGELOG](CHANGELOG.md), [CONTRIBUTING](CONTRIBUTING.md) and [SECURITY](SECURITY.md).
