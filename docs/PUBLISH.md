# Publishing a release

Run `PUBLISH.cmd` from the source root after building both architectures and completing [release checks](RELEASE_CHECKLIST.md). The script prepares and verifies a signed update manifest, installers and corresponding source ZIP locally by default.

```powershell
PUBLISH.cmd --arm64 <ARM64.exe> --x64 <x64.exe> --notes-file <release-notes.txt> --private-key <private-signing-key.pem> --output <new-staging-directory>
```

For remote publication, first complete the release checklist and make the reviewed repository public explicitly. Supply `--upload --release-checks-complete --dependency-source <reviewed-dependency-source.zip> --r2-endpoint https://<account-id>.r2.cloudflarestorage.com --aws-profile z-passage`. The dependency archive must be outside the checkout and named `Z-Passage-VMAJOR.MINOR.PATCH-Dependency-Source.zip`. Its actual completeness and redistribution rights require separate review; ZIP integrity does not establish license compliance. Preserve the original installer SHA256 sidecars and build-generated notice folders. If source documentation or scripts change, regenerate the installer notices and packages before publication. Never approve a development-only build before review.

For official Zele-Tech/Z-Passage releases add `--sync-git` to stage only the validated public source paths, verify every Git blob, commit if required, create the version tag, and push main and the tag atomically. Existing staged changes, tracked files outside the public archive, divergent tags and non-fast-forward pushes cause refusal. Without `--sync-git`, the script requires the matching tag to have been pushed already. GitHub CLI and AWS CLI must be authenticated. The script never changes repository visibility, creates Cloudflare resources or deploys website changes. See [R2 integration](site-integration/README.md).

The script verifies the GitHub installers, project source and reviewed dependency-source asset, and R2 installer content before publishing the stable manifest bundle. It refuses to overwrite different versioned assets or replace a newer stable version. A private signing key is required locally; never upload it. A public verification key belongs in the repository. Keep the exact source, installers and release notes together. Rebuild from the cleaned source before the first public release to ensure the embedded source archive matches.

For the first Git commit, stage from the clean public archive, not from a development directory. After `git add .`, explicitly stage the two upstream files ignored by upstream rules: `git add -f -- engine-source/unix/vncserver/selinux/Makefile engine-source/unix/xserver/.gitignore`. Preserve source bytes (`.gitattributes`) and inspect the staged files before committing.

## Prepare GitHub draft from the complete build

Run `AZURIRAJ-GITHUB.cmd` after both architectures pass. Requires Git and an authenticated GitHub CLI (`gh auth login`). The helper validates the exact exported assets, shows the staged source diff, requires the owner to type `DRAFT`, updates main without force, and uploads and re-downloads the four assets for verification. It refuses existing published releases, conflicting tags, and unexpected tracked files. It does not change repository visibility or publish the draft. Actual runtime and redistribution review remain mandatory before publication. The separate signed Cloudflare publication procedure above remains applicable.

## Private Cloudflare staging

After both targets pass, the desktop export contains `ZA-CLOUDFLARE/R2-PRIVATE`, `WEB-PREVIEW` and `WORKERS`. Use an independently access-restricted R2 bucket without a public domain or public r2.dev access. Never upload the candidate to a root key served by the public updater. Keep the HR/EN preview local or behind authentication; noindex is not access control. The password-key Worker has the manual redirect fix already deployed and does not need redeployment. Preserve all existing secrets. `PRIPREMI-CLOUDFLARE.cmd` optionally signs the matching candidate locally with the existing key; no upload or stable-channel activation occurs. The public publication command above remains a separate reviewed action.
