# Changelog

## 1.0.12 (V1.00.12)

- Automatic Google Drive synchronization for supported profile changes and deletions, without per-change approval dialogs.
- Persistent deletion records prevent stale devices from reintroducing deleted profiles. Independent changes are merged; competing changes are resolved deterministically, not by a strict wall-clock last-write-wins rule.
- Five-minute periodic synchronization after each completed cycle; local changes schedule a cycle after a short debounce (approximately three seconds). Initial scheduling is approximately 15 seconds after launch.
- Removed the default PLC launch feature while preserving device shortcuts and automatic HMI startup. Older cloud records remain readable.
- Existing account consent, optional encrypted password synchronization, local credential protection and active-HMI safeguards are retained.

Public binary availability is determined by GitHub Releases. Source changes alone do not certify Windows runtime behavior.
