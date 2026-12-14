# Copyright and licensing

Z-Passage contains separately licensed components. Original authors retain copyright. These grants cover only original contributions for which the respective contributors hold the necessary rights; they do not relicense third-party material.

| Component | License |
|---|---|
| Original Manager source and its contract tests (`manager/`, excluding artwork and third-party material) | MIT OR GPL-2.0-or-later; choose either [LICENSE-MIT.txt](LICENSE-MIT.txt) or [LICENSE](LICENSE). |
| TigerVNC-derived HMI (`engine-source/`, `patches/`) | Original upstream per-file terms and GPL for the fork's GPL contributions. See `engine-source/LICENCE.TXT`, `FORK_CHANGES.md`, and the matching source. |
| Other original Z-Passage contributions, including build scripts, other tests, service code and original artwork | GPL-2.0-or-later, unless expressly stated otherwise. |
| Microsoft, .NET, MSYS2 and other third-party components | Their own licenses and redistribution terms; see `installer/THIRD_PARTY.txt` and installed notices. |

Copyright (c) 2026 Zele-Tech for original Z-Passage contributions. Earlier GPL permissions remain valid. The additional MIT option for original Manager code permits its use with separately licensed Microsoft runtime components; it does not grant rights to Microsoft code or change the HMI engine license. The Manager launches the native HMI executable as a separate process; they exchange settings and status through process arguments and external files. Both programs' source is supplied. This is not a legal determination about all possible combinations.

Third-party artwork and marks retain their respective rights. Google sign-in artwork is identified in `branding/GoogleSignIn-PROVENANCE.txt` and remains subject to Google's branding rules. No endorsement by TigerVNC, Google or Microsoft is implied.

The distributor must retain notices, provide matching corresponding source where required, and comply with applicable redistribution conditions. No additional restriction on MIT or GPL rights is imposed by this document.
