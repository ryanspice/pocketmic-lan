# Windows startup feature verification

Date: 2026-10-23, America/Toronto. Source baseline: `642ec35` plus the startup changes recorded here. App versions remain `0.1.7`; Android/Apple build identities are unchanged. This records the local candidate before installation; subsequent owner-authorized [installation checks](windows-startup-install-2026-10-23.md) have their own receipt. No release was published.

## Scope

Both Windows interfaces now expose opt-in per-user sign-in registration, automatic listening, a 0–300 second sign-in delay (default 10), optional network waiting bounded to 60 seconds, and open-in-tray preference. Background duplicate launches leave an existing receiver untouched. Manual Start and Exit cancel pending startup. Saved missing audio destinations remain visible and are refreshed before start. [Windows UI guidance](../windows-ui.md#optional-windows-sign-in-startup) owns the full behaviour and stale-registration recovery.

The [Android integration plan](../plans/android-quick-start.md) and [Analytics/outreach plan](../plans/launch-outreach.md) are separate deliverables. No Android source or telemetry integration changed.

## Independently executed checks

| Check | Result / boundary |
| --- | --- |
| Classic and WinUI Release builds | PASS; both interfaces compile with the installed x64 SDK. The first shell-resolved x86 `dotnet` had no SDK; no machine configuration was changed. |
| Windows test project Release build | PASS, zero warnings/errors. |
| Full Windows suite | PASS: 223 passed, zero failed/skipped. Includes native Opus and new delay, timeout, cancellation, settings, isolated registry and duplicate-activation tests. |
| Native decoder input | Rebuilt x64 shared Opus 1.5.2 using the CI CMake flags. Source archive SHA-256 `65c1d2f78b9f2fb20082c38cbe47c951ad5839345876e46941612ee87f9a7ce1` was independently verified before extraction. |
| Protocol validator | PASS: protocol structure and AES-256-GCM round trip. No protocol framing/crypto change. |
| Receiver logic validator | PASS: sequence rollover, buffering, latency trimming and stale-run guards. |
| Version validator | PASS: all platform versions `0.1.7`, Android/Apple build `10700`. |
| Installer regression script | PASS: inert isolated fixtures cover nested staging, rollback, inaccessible/unrelated processes, bounded stop, graceful update exit, corrupt payloads and unsafe manifest paths. No real installation or shortcuts changed. |
| Documentation and whitespace | PASS; see final local command receipt for the candidate-specific link count. |
| Launch helper smoke checks | PASS: six unique local drafts, maximum estimated X length 260, relative/dated modes, validation and exclusive file creation. No external scheduling. |

The native DLL was staged into the test output before `dotnet test --no-build`. Results are retained under `windows-receiver-tests/TestResults/startup-feature-final.trx`. The publisher is a separate packaging check and was not treated as a test run.

## Consultation and independent review

The explicitly requested T3 conversation, **PocketMic Windows startup and Android integration ideas**, completed on the selected Hermes Sol 6.1 profile with `hermes-reasoning=xhigh`. Its advice led to re-enumerating devices after the startup wait, retaining unavailable saved destinations, refreshing displayed addresses and quiet classic tray hiding. The machine-local consultation receipt records the exact provider/model selection and run identity; model advice did not stand in for tests.

A separate source reviewer found that classic tray Show during the wait could be re-hidden when startup completed. `RestoreFromTray()` now records the explicit show request. The reviewer re-read the fix and reported no outstanding findings. That review did not execute either UI or establish runtime acceptance.

## Durable local artifacts and open acceptance

Task-local outputs and receipts are under `release/startup-feature-20261023/`: the final complete candidate ZIP, package checksum verification, source-file hashes, T3 consultation selection/run receipt, external-setup blocker receipt and six local launch drafts. These ignored artifacts are retained in place. The ZIP includes modern and classic interfaces, pinned Opus and notices; use its final verification receipt for the exact SHA-256.

**Initial build-only limits:** actual Windows sign-in, focus/hidden-first tray behaviour, OS-disabled startup, device arrival/removal, visual/Mica/accessibility acceptance and physical phone-to-PC/destination-app audio were not tested by these build checks. At that stage no candidate app had been executed/installed and actual Windows logon registration was not enabled. Registry unit tests use a unique isolated test key rather than the Windows Run key. The later [installation record](windows-startup-install-2026-10-23.md) identifies the installed checks and remaining limits.

**BLOCKED BEFORE ACCOUNT ACCESS:** Edge control returned `Browser is not available: edge` on two attempts despite a healthy read-only doctor result. No signed-in Analytics/X identity was established. No Google Analytics property, Firebase app, X account, external schedule, post, ad, publication, deployment, commit or push occurred. The setup packet and drafts remain **PREPARED - NOT SENT**. A working authorized account/browser connection is required to continue those external steps.
