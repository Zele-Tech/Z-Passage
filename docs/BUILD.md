# Build and test on Windows

Run `BUILD.cmd` from the project directory. The bootstrap provisions required tools and dependencies; review prompts before installation. The .NET SDK target is defined in `global.json`. Windows ARM64 is required for the supported ARM64 build path; on Windows x64 choose the x64 build. On a supported ARM64 host choose option 3 to build both architectures. Output is under `installer_output/`. After a successful two-architecture build, a timestamped `Z-Passage-<version>-OBJAVA-*` folder on the Windows Desktop contains `ZA-GITHUB` (the four release assets, SHA256SUMS and instructions) and `ZA-CLOUDFLARE` (private R2 installer staging, HR/EN website preview and separate Worker source copies). No deployment is performed by BUILD.cmd.

The build compiles the integrated `engine-source/` tree, the WinUI 3 Manager and the installer. The original TigerVNC 1.16.2 archive and SHA256 are in `upstream/`; `patches/` contains the ordered fork changes. Run `python tools/Verify-Engine-Fork.py` to reconstruct and verify the fork. The public update verification key is in `branding/update-public.pem`; never replace the production trust key accidentally. Local OAuth configuration is described in [GOOGLE_SYNC_SETUP.md](GOOGLE_SYNC_SETUP.md).

## Tests

- `python tools/Run-SourceTests.py` — source/fixture tests.
- `python tools/Verify-SourceLicenses.py` — license metadata check, not redistribution clearance.
- `python tools/Check-Manager-Source.py` — manager source checks.
- `node --test tools/password-key-service/worker.test.mjs` and `node tests/cloudflare_updates_test.mjs` — isolated service tests.
- The normal Windows build runs C# contract tests and native engine checks; do not bypass them. Verify actual ARM64/x64 installation, upgrade and runtime on Windows before distribution.

`python tools/Pack-InstallerSource.py --output <new-archive.zip>` creates the corresponding public source package, excluding private development records and local settings. The installer embeds this package, so rebuild installers from the exact source intended for publication. See [RELEASE_CHECKLIST.md](RELEASE_CHECKLIST.md) before publishing.


## Supplemental native dependency notices (V1.00.12)

For this release, the owner verified the 19 MSYS2 source archives and detached
signatures. The build caches exact archives and signatures permanently under
`%LOCALAPPDATA%/Zele-Tech/Z-Passage/Dependency-Sources`. Verified older local copies are reused when available; missing files are downloaded from MSYS2 and checked against the pinned SHA-256 manifest. The cache is outside the project and must not be cleared between builds. The installer step checks the recorded hashes and extracts upstream
notices for GMP, GnuTLS, Nettle, libidn2 and p11-kit. Changed package versions
or missing sources stop packaging. This is not a complete license approval.

For official builds with Google synchronization, restore the existing Desktop
OAuth configuration locally as `credentials/google-oauth.production.json`.
Do not commit it. Keep the original signing key separately.
