# Windows startup installation verification

Date: 2026-10-23, America/Toronto. This follows the [candidate build verification](windows-startup-2026-10-23.md). The owner authorized installing the candidate and preserving pairing/audio settings. Version remains `0.1.7`; no release or website publication occurred.

## Installed candidate and preservation

The candidate ZIP SHA-256 is `bcef4c8788f44955e3a4dba2df9c909778cb4634a4ae8265757a119e25e20cd6`. The existing per-user installer installed it at `%LOCALAPPDATA%\Programs\PocketMic Receiver`, retained a timestamped previous installation, and verified all 816 payload files against the package manifest.

All 14 pre-existing settings properties, including the pairing key, remained unchanged. Existing choices included a custom audio port, VB-CABLE playback, a Focusrite monitor selection with monitoring disabled, automatic buffering and voice settings. All six Windows default capture/render roles remained unchanged. Settings backups are restricted to the current Windows account and SYSTEM; no pairing material is included in this document or public receipts.

## Installed behaviour checks

| Check | Result and evidence boundary |
| --- | --- |
| Sign-in registration | PASS: enabled through the installed interface; the per-user Run entry points to the installed root launcher with `--startup`. No OS-level startup-disable state was detected. |
| Delay | PASS: replaying that exact registered command bound the saved audio port 10.376 seconds after startup dispatch, matching the configured 10-second delay. |
| Hidden startup | PASS: no visible receiver window was returned during the sign-in-style launch. The network was already available; late/no-network scenarios were not exercised on the installed machine. |
| Close to tray | PASS: closing the window hid it while the receiver process and listening sockets remained active. |
| Background duplicate | PASS: a second `--startup` returned success, retained the same process and did not reopen the hidden window. |
| Subsequent visible launch | PASS: `--show` restored the existing receiver instead of replacing it. |
| Graceful shutdown | PASS: the exact-installation update Exit command was acknowledged and the receiver exited without a forced kill. This exercised the shared shutdown callback, not a physical tray-menu click. |
| Reception after initial update | PASS: the installed interface showed receiving audio and increasing packet counts from the phone. This is reception evidence, not audible destination-app acceptance. |

Final settings retain automatic listening, start-in-tray and the prior audio choices, with the new 10-second startup delay and network-wait option enabled.

## Receipts and limits

Ignored local receipts are under `release/startup-install-20261023-7c98e46d/`: `install-result.json`, `registered-startup-delay.json`, `tray-close-and-duplicate.json`, `preservation-and-final-state.json` and before/final audio-default snapshots. `private-backup/` holds protected settings backups. The original candidate/source/test receipt remains under `release/startup-feature-20261023/`.

The owner stopped Computer Use with physical Escape during the final UI check, so UI automation ended. An actual reboot/sign-in, final tray-icon/menu visual inspection, late/no-network cases, device arrival/removal and audible destination-app routing remain **NOT TESTED** for this candidate. Later instructions explicitly prohibit computer/browser interaction while the owner is using the machine; repository documentation work does not reopen these checks.
