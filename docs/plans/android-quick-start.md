# Android quick start and MetroOS integration

Status: proposed backlog, source inspected 2026-10-23 against PocketMic revision `642ec35`. This request adds a plan only; desktop startup is the active implementation scope. No Android, Metro Shade, Home or Cortana source, package versions, installed applications or phone settings are changed by this document. The [roadmap](roadmap.md) owns sequencing.

## Existing implementation and source ownership

PocketMic already has a microphone foreground service. The proposed work connects deliberate user actions to that service instead of creating a second audio engine.

| Owner | Source inspected | Current boundary |
| --- | --- | --- |
| PocketMic Android | [AndroidManifest.xml](../../android/app/src/main/AndroidManifest.xml), [MainActivity.kt](../../android/app/src/main/java/com/canopydigital/pocketmic/MainActivity.kt), [MicStreamingService.kt](../../android/app/src/main/java/com/canopydigital/pocketmic/MicStreamingService.kt) | Package `com.canopydigital.pocketmic`, min SDK 26, target SDK 36; microphone service is non-exported, has explicit internal START/STOP actions, a foreground notification with Stop and `START_NOT_STICKY`. |
| Saved configuration and status | [MicConfig.kt](../../android/app/src/main/java/com/canopydigital/pocketmic/MicConfig.kt), [StreamingState.kt](../../android/app/src/main/java/com/canopydigital/pocketmic/StreamingState.kt), [ControlChannel.kt](../../android/app/src/main/java/com/canopydigital/pocketmic/ControlChannel.kt) | Pairing key is encrypted separately from ordinary preferences. `autoConnect` controls receiver discovery/selection; it does not start microphone capture. Manual selection disables discovery fallback. |
| Metro Shade | `metro-shade/`, package `com.canopydigital.metroshade`, source version `0.13.0` / 56 | Custom overlay Action Center with ordered/hidden quick actions and a separate app quick-launch row. It is distinct from Android SystemUI. |
| Cortana/search companion | `dot-tiles-android-v0.2.0/dot-tiles-android-v0.2.0/`, package `ca.canopydigital.dottiles`, source version `0.4.1` / 5 | Visible search can launch an exported installed app component. Its companion shortcut tray asks Home to launch a component. Neither path currently implements PocketMic Start/Stop commands. |
| Shared companion contracts | `AndroidUAP/contracts/cortana/` | Versioned, authenticated Home/Cortana messages. AndroidUAP is a shared library, not the Cortana application. Current Home-only trust gates must remain scoped to their callers. |
| Lumia Home | `lumia-home-0.3.0-source/lumia-home-0.3.0/` | `TileSpec.java` models pinned app components. `LiveTileData.java` implements specific public RSS/weather snapshots; it does not establish a generic PocketMic status provider. |

The MetroOS paths above are relative to that suite's `Android/` directory. They identify inspected source locations, not deployment or installed-version evidence. Revalidate the consumer checkout, signing identity and any newer changes before implementing a separate cross-app patch.

## Intended behaviour

Offer three distinct controls:

1. **Open PocketMic** opens the app and existing configuration.
2. **Start PocketMic** starts transmission to the saved, validated receiver following explicit user intent and applicable permission checks. Repeating Start while active is harmless.
3. **Stop PocketMic** cancels any pending start and stops capture/transmission. Repeating Stop is harmless.

Add an optional **Start transmitting when I open PocketMic** setting, off by default and separate from receiver auto-connect. Explain that opening the app will use the microphone. Apply it once per deliberate ordinary app launch, not on rotation, process restoration, return from permission/settings screens or notification navigation. Opening a pairing link must still ask before accepting the link and must not start capture or inherit an external host/key as a start instruction. Provide a visible cancellation window if a start delay is offered.

Before capture, validate the saved endpoint, key, LAN availability and fresh authenticated receiver/protocol readiness. Use a bounded wait with a visible reason and Cancel; stop waiting when the user cancels, changes receiver, revokes permission or leaves the permitted start context. Re-evaluate foreground-start eligibility after waiting: a prior tap does not grant indefinite background permission. Receiver discovery/readiness and a successful service start are separate from confirmed audio delivery. Preserve a manually selected host even if another paired receiver advertises itself.

Keep capture in the existing foreground microphone service after a permitted start. Preserve its notification, destination description and Stop action while the activity is closed. Never start capture from boot, package replacement, background polling, a widget refresh or a tile becoming visible. Microphone consent and a user action remain prerequisites.

## Phase 1: one PocketMic-owned start path

Extract the validation/permission/start orchestration currently in `MainActivity.kt` into a small PocketMic-owned coordinator usable by the activity and future entry points. Keep codec, crypto, sequence/session, reconnection and decoder contracts unchanged. Load the saved configuration inside PocketMic; external callers do not supply pairing keys, hosts, ports, codec or microphone options.

Add the opt-in preference and one-launch consumption policy in `MicConfig.kt`/`MainActivity.kt`, with the existing streaming state as the service truth. Distinguish Idle, Waiting for receiver, Starting, Streaming, Reconnecting, Needs permission and Error in the UI. A pending Start may not resurrect capture after Stop, a lost activity, or a failed permission flow. Release recorder/network resources on every failed or cancelled path.

Design an explicit external command contract with bounded, versioned Start/Stop/Open requests and a status response. Keep `MicStreamingService` non-exported. The public browser pairing scheme remains pairing-only. A visible PocketMic activity route is the baseline fallback for permission, pairing, locked-device and background-start restrictions. Do not expose a generic exported microphone-start broadcast.

For trusted suite integration, evaluate a signature-protected gateway with actual caller UID/package/signer checks, or a PocketMic-created immutable `PendingIntent` capability after opt-in. Agree the authorization and revocation model before any service-only start. Different developer signing keys must produce a clear unsupported/fallback state, never an implicit trust bypass. Status contains only necessary state and a user-approved receiver label; no pairing material or microphone content.

## Phase 2: Android Quick Settings tile and home-screen control

Add a PocketMic-owned `TileService` and manifest declaration protected by `android.permission.BIND_QUICK_SETTINGS_TILE`, plus an optional in-context add-tile prompt on supported Android versions. The tile should control Start/Stop, refresh from actual state when listening and show unavailable/permission-needed states. Long press opens settings. Do not start anything from `onStartListening()` or repeatedly prompt users who declined adding it. Android's [Quick Settings guidance](https://developer.android.com/develop/ui/views/quicksettings-tiles) documents the tile lifecycle and user-controlled placement.

Add a small **Start / Stop / Open** app widget using a PocketMic-owned `AppWidgetProvider` with RemoteViews or Glance after a dependency/toolchain check. Show current or explicitly stale state without high-frequency level-meter polling. Use explicit immutable actions, avoid credentials in widget data, and refresh after service transitions and process death. A widget tap can use an allowed service-only path after prior setup; otherwise open PocketMic's visible consent/setup route. The [Android widget overview](https://developer.android.com/develop/ui/views/appwidgets/overview) describes control widgets and the supported implementation choices.

Treat Lumia Home live-tile support as a separate consumer patch. First support a normal pinned PocketMic launcher entry with the opt-in start-on-open setting. Then define a bounded status contract for a live tile using `TileSpec.java`, `TileView.java` and the actual launcher activation path. Do not assume Android widgets are automatically hosted by Home or that RSS/weather support supplies a generic live-tile API. Preserve pinned layouts; installing an update must not duplicate the Start entry or repin it automatically.

## Phase 3: Metro Shade top quick action

Add an optional **PocketMic** button to the top quick-action grid, available for the user's compact row and expanded grid. Keep the existing saved ordering and hidden-item choices. A first implementation may open PocketMic and let its explicit start-on-open option act; a later trusted capability may support Start/Stop without showing the activity when permitted. A long press opens PocketMic settings. If PocketMic is absent or the trusted contract is unavailable, show an accurate explanation instead of a fake active toggle.

Metro Shade integration files, relative to `metro-shade/`:

- `app/src/main/java/com/canopydigital/metroshade/core/model/ShadeModels.kt`: add a `QuickActionKind` and capability/state representation.
- `app/src/main/java/com/canopydigital/metroshade/system/QuickActionLauncher.kt`: resolve the explicit PocketMic action, handle absent/disabled apps and distinguish activity fallback from accepted Start/Stop.
- `app/src/main/java/com/canopydigital/metroshade/system/QuickActionStatus.kt` and `QuickActionMonitor.kt`: observe authenticated state while the shade is visible; clear stale state and own observer lifetime.
- `app/src/main/java/com/canopydigital/metroshade/shade/MetroShadeOverlayService.kt`: wire tap/long-press and top-row behaviour without interfering with quick-action expansion, touch gestures or the existing separate quick-launch row.
- `app/src/main/java/com/canopydigital/metroshade/core/settings/MetroSettingsRepository.kt`: retain order/hide preferences when the enum grows; do not replace the four existing compact defaults.
- `app/src/main/java/com/canopydigital/metroshade/shade/MetroQuickGlyphs.kt`, relevant resources and manifest: use a properly sourced microphone glyph and narrowly scoped package visibility/permission declarations.

The overlay's existence, notification-listener access or any optional root backend is not authorization for PocketMic capture. No root or SystemUI changes are needed for this integration.

## Phase 4: Cortana/search launch commands

Add explicit results for **Open PocketMic**, **Start PocketMic microphone** and **Stop PocketMic microphone** to the visible search companion. Keep normal text search side-effect free: typing, receiving results or showing a suggestion never starts capture. Require deliberate selection/command submission and use the same PocketMic-owned authorization and permission path. A future voice trigger needs its own verified recognizer/assistant role; this plan does not claim it already exists.

Integration seams, relative to `dot-tiles-android-v0.2.0/dot-tiles-android-v0.2.0/`, are `app/src/main/java/ca/canopydigital/dottiles/cortana/CortanaActivity.kt` (`launchApp`, visible search/result selection), `LauncherSearchClient.java` (Home-backed search) and `CortanaService.java` (authenticated shortcut tray); all three are in that `cortana/` source directory. Preserve unlock checks, exported-component validation, exact launch targets and app availability handling. Do not reinterpret the existing Home-only `SEARCH` or `LAUNCH_SHORTCUT` messages as unrestricted app-control commands. If shared capabilities are needed, extend `AndroidUAP/contracts/cortana/src/main/java/ca/canopydigital/androiduap/cortana/CompanionContract.java` compatibly with explicit capability negotiation and existing expiry/replay/caller gates.

## Android platform limits

Android restricts background foreground-service starts and applies additional while-in-use microphone checks. A previously granted `RECORD_AUDIO` result alone does not establish current background-start eligibility. Documented exemptions include direct widget/notification interactions and a `PendingIntent` sent by another visible app; each entry path still needs implementation and device validation. Delayed or overlay-originated starts require fresh eligibility checks and an activity fallback. See [foreground-service background restrictions](https://developer.android.com/develop/background-work/services/fgs/restrictions-bg-start).

Retain `FOREGROUND_SERVICE`, `FOREGROUND_SERVICE_MICROPHONE`, the microphone service type and prior runtime microphone consent. Keep notification permission handling and a clearly accessible Stop control. Do not promise silent boot microphone capture or bypass restrictions with battery exemptions, alarms or WorkManager. See [microphone foreground-service requirements](https://developer.android.com/develop/background-work/services/fgs/service-types#microphone). Official guidance was checked on 2026-10-23; recheck it for the implementation's target SDK.

## Acceptance before any Android release

- Unit-test opt-in migration/default, once-per-launch consumption, permission denial/revocation, bounded waiting, cancellation, duplicate Start/Stop, stale state and a pending Start followed by Stop.
- Verify untrusted/malformed/stale/replayed external requests cannot start capture or change receiver/configuration; confirm caller signing mismatch and missing/disabled app fallbacks.
- Run PocketMic's documented build, lint and JVM tests via `scripts/build-android.ps1`; run the actual affected MetroOS consumer compile/check commands separately. Build checks are not phone acceptance.
- On named Android 12, 14 and target-SDK-era devices, test tile/widget/Metro Shade/Cortana user taps, locked screen, background restriction errors, permission setup, denied notifications and return from settings. Record when a visible activity is required.
- On the intended physical phone, verify start-on-open opt-out/opt-in, saved manual receiver retention, delayed receiver availability and authenticated readiness versus actual PC audio delivery.
- Close PocketMic's activity after a valid start: confirm ongoing capture, foreground indicator/notification, Stop from every exposed surface and recorder/network cleanup. Confirm boot, app update, ordinary widget refresh and process restoration never start capture.
- Upgrade in place with the correct signing identity; verify saved pairing, gain/codec, discovery choice and launcher layout persist. Record visual/gesture/accessibility acceptance and real audio evidence separately from build/source checks.

All Android implementation, build, installation and physical acceptance items above remain **NOT RUN** for this planning change. No release version is reserved or changed.
