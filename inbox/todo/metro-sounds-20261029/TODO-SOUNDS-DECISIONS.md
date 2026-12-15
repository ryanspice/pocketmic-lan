# pocketmic: sound ownership, settings and rooted/non-rooted support

Status: TODO â€” design/research queue; runtime implementation NOT STARTED.


Owner: current pocketmic app owner, coordinating with metro sounds and AndroidUAP/shared-contract owners.
This authored TODO is not an imported patch and must not trigger archive application.

Keep microphone/transmitter/monitor audio separate from UI cues. Prevent feedback/recording contamination, avoid beeps during capture by default, and preserve routing, pairing credentials and restoration of user-selected audio defaults.

## Current source and Git

- `android/app/build.gradle.kts`: `applicationId = "com.canopydigital.pocketmic"`; `versionCode = 10700`; `versionName = "0.1.7"`; `versionCode = 10800`; `versionName = "0.1.8"`

Observed at 2026-10-30T01:33:15.600618+00:00: Git root `B:/Dev/android/MetroOS/Android/pocketmic-lan`; HEAD `d30e8791ebe2d3b2c3ddd5d28cde5c7f4f48c0ab`; app-local .git `True`. Scoped status has 9 entries; exact pre-queue output is in the central Git snapshot. An ancestor Git root is not an independently versioned app repository.

## Decisions required before implementation

- [ ] Inventory current audible events, players, raw/assets files, setting screens, preference keys/defaults/migrations, channel IDs and every consumer. Record exact paths and lines. A silent app can explicitly remain silent; do not invent events or replace content/capture audio.
- [ ] Resolve file ownership using storage decision (`B:/Dev/android/MetroOS/Android/INBOX/todo/metro-sounds-20261029/TODO-STORAGE-OWNERSHIP.md`). Record current versus agreed source fallback path, downloaded encoded files, staging/cache, metadata/index, profile preferences, system-readable publication and per-app decoded buffers. Specify removal/offline/backup and upgrade behavior, stable IDs/URIs, licensing/provenance and who cleans each copy.
- [ ] Design this app's native Settings > sounds surface using settings decision (`B:/Dev/android/MetroOS/Android/INBOX/todo/metro-sounds-20261029/TODO-SETTINGS-INTERFACE.md`): optional follow metro sounds profile, local override or silent, relevant event roles, preview, quiet policy/volume, current effective value and source, permission/unsupported states, and open metro sounds. Central bulk apply should avoid visiting every app after any required one-time participation choice; specify consent/default/migration first.
- [ ] Provide both non-rooted and rooted-phone support in the capability plan. Non-root must remain usable; rooted capability is optional and explicitly granted through the central spike, with denied/revoked/missing-root fallback. List supported, manual, unsupported and not-yet-tested targets separately. No app-local root shell is required merely to support a rooted phone. Preserve stricter app contracts, including read-only root in Files and no-root Photos process.
- [ ] Resolve Git ownership and first-commit decision (`B:/Dev/android/MetroOS/Android/INBOX/todo/metro-sounds-20261029/TODO-GIT-OWNERSHIP.md`). Decide independent app repo versus deliberate monorepo and owner-approved initial baseline/remotes. Do not initialize, broadly stage, commit or push from this TODO.
- [ ] Return an agreed design with exact paths, preference owner/keys, profile contract version, notification channel plan where relevant, capability table for both device types, migration/fallback rules and focused acceptance cases. Link this item from the app's authoritative roadmap when its owner schedules implementation; avoid competing status records.

Dependencies: suite queue (`B:/Dev/android/MetroOS/Android/INBOX/todo/metro-sounds-20261029/INDEX.md`); central download/apply spike (`B:/Dev/android/MetroOS/Android/INBOX/todo/metro-sounds-20261029/TODO-CENTRAL-APPLY-SPIKE.md`); fork update (`B:/Dev/android/MetroOS/Android/INBOX/todo/metro-sounds-20261029/TODO-WINDOWS-SOUNDS-FORK.md`).


Completion gate: record the decisions and current source evidence first; then prepare a separately scoped implementation against refreshed hashes. Preserve existing preferences, signing/package identity, content, imports and concurrent work. Do not replace audio from a filename/hash difference alone. Source, compilation/tests, device audio, visual/accessibility and owner acceptance are separate gates. Android builds, emulators and deployment must use the suite-exclusive `.ai/build.lock`, one Gradle worker and no overlapping Android phases. This TODO does not authorize implementation, root commands, installation, publication or Git initialization.
