# Release checklist

Before publishing Windows binaries:

- Build from the matching clean source commit for ARM64 and x64; run the normal tests and verify installation, upgrade, uninstall and actual runtime on both architectures.
- Inspect the actual installer payload and inventory. Verify license compatibility, redistribution rights and required matching source for every distributed dependency, including statically linked components. Preserve all upstream notices. A metadata check is not legal clearance.
- Check that the repository and release assets contain no private credentials, profiles, tokens, keys or internal handoff documents. Verify the embedded source ZIP in both installers.
- Verify production OAuth and privacy disclosures, consent, account deletion controls, and real two-PC synchronization using synthetic profiles.
- Verify the signed update bundle with the existing public verification key, test the R2 Worker and downloaded installer hashes, and verify the Git tag matches the source.
- Publish the approved website content, verify download links and HTTPS, then submit the sitemap to Google Search Console. Do not promise search ranking or indexing.

Only publish releases that have passed these checks. See [PUBLISH.md](PUBLISH.md).

## Technical package gates
BUILD.cmd checks the production Desktop OAuth configuration, removes debug symbols from the installer payload, scans project binaries and public source, verifies all 19 dependency sources and 19 signature hashes, checks exact dynamic package versions, and copies exact-version Microsoft and .NET notices. Option 3 prepares both installers and both source ZIPs in installer_output. A technical PASS is not a legal approval.

The Microsoft runtime terms acceptance is scoped to Microsoft components; it does not modify GPL rights. For a silent installation, review those terms first and explicitly pass /ACCEPTMICROSOFTTERMS=1. Original Manager source has an additional MIT licensing option (MIT OR GPL-2.0-or-later); use the MIT option for the Manager with separately licensed Microsoft components. Confirm the publisher controls the rights to the original Manager contributions; no third-party code or TigerVNC is relicensed. Preserve the independent HMI executable, GPL source delivery, and both license texts. Confirm Inno Setup terms for the owner's use. Review actual payload extraction and runtime before publication.
