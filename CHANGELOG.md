# Changelog

## 1.0.19 (V1.00.19)

- Check for updates automatically at startup and hourly instead of every 24 hours; retry failed checks after five minutes.
- Request a prompt update check when Windows resumes or reports restored internet connectivity, coalescing overlapping events and deferring while a transfer or installation is in progress.
- Keep automatic checks silent and respect the existing automatic-check preference, signed feed verification and active-HMI installation safeguards.

## 1.0.18 (V1.00.18)

- Maintenance release to exercise the end-to-end update path from V1.00.17.
- No intended application behavior changes; retains the compact updater, background downloads and existing safeguards.

## 1.0.17 (V1.00.17)

- Fixed update downloads being cancelled and losing their install-ready state when the update dialog is closed.
- Added automatic background downloading and an opt-in automatic interactive installer launch when no HMI sessions are active.
- Reuse verified installers after restarting the Manager; recheck the signed stable release and installer SHA-256 before launch.
- Simplified the update dialog to version, short status and numeric 0–100% progress; download, cancel and install actions stay visible in the dialog footer. Detailed release notes remain on GitHub.
- Highlight verified, ready-to-install updates in yellow and allow explicit download cancellation without automatically restarting the same release.
- Retain the release publication and emergency rollback tools.

## 1.0.16 (V1.00.16)

- Simplified owner-operated publishing using the locally protected R2 profile, verified build export and existing update key.
- Public website reads the verified signed stable release dynamically.
- No intended application behavior changes.

## 1.0.15 (V1.00.15)

- Original Manager code has an additional MIT licensing option; existing GPL rights, TigerVNC and vendor licenses remain unchanged. Both license texts accompany the source and installers.

- Password-key Worker uses manual redirect handling and rejects all non-success responses; Google identity and account-key derivation are unchanged.
- Versioned GitHub and Cloudflare staging folders are exported after both installers pass technical gates.
- Private release preparation is separated from public downloads and stable updates.
- Persistent, hash-verified native source cache is retained across versions.

## 1.0.12 (V1.00.12)

- Automatic Google Drive synchronization for supported profile changes and deletions, without per-change approval dialogs.
- Persistent deletion records prevent stale devices from reintroducing deleted profiles. Independent changes are merged; competing changes are resolved deterministically, not by a strict wall-clock last-write-wins rule.
- Five-minute periodic synchronization after each completed cycle; local changes schedule a cycle after a short debounce (approximately three seconds). Initial scheduling is approximately 15 seconds after launch.
- Removed the default PLC launch feature while preserving device shortcuts and automatic HMI startup. Older cloud records remain readable.
- Existing account consent, optional encrypted password synchronization, local credential protection and active-HMI safeguards are retained.

Public binary availability is determined by GitHub Releases. Source changes alone do not certify Windows runtime behavior.
