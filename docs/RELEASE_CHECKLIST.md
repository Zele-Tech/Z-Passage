# Release checklist

Before publishing Windows binaries:

- Build from the matching clean source commit for ARM64 and x64; run the normal tests and verify installation, upgrade, uninstall and actual runtime on both architectures.
- Inspect the actual installer payload and inventory. Verify license compatibility, redistribution rights and required matching source for every distributed dependency, including statically linked components. Preserve all upstream notices. A metadata check is not legal clearance.
- Check that the repository and release assets contain no private credentials, profiles, tokens, keys or internal handoff documents. Verify the embedded source ZIP in both installers.
- Verify production OAuth and privacy disclosures, consent, account deletion controls, and real two-PC synchronization using synthetic profiles.
- Verify the signed update bundle with the existing public verification key, test the R2 Worker and downloaded installer hashes, and verify the Git tag matches the source.
- Publish the approved website content, verify download links and HTTPS, then submit the sitemap to Google Search Console. Do not promise search ranking or indexing.

Only publish releases that have passed these checks. See [PUBLISH.md](PUBLISH.md).
