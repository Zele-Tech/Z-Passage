# Changelog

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
