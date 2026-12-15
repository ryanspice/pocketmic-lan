# Android Shade control integration candidate

2026-10-23. This is a bounded companion patch for Metro Shade's requested PocketMic quick action. It does not change the transport, crypto, audio engine, pairing storage, desktop/Apple/website releases or published tags.

`ShadeControlActivity` is exported only behind `com.canopydigital.pocketmic.permission.CONTROL`, a signature-level permission. The visible/resumed Activity accepts only desired `start` or `stop`; it never accepts receiver/key/configuration extras. Start uses the existing AppPrefs configuration and microphone permission. An already active session is retained, and missing permission/configuration opens the existing UI. The ordinary launcher and pmic pairing entry remain unchanged. Stop releases the existing service through Android's normal stop path.

The 0.2.0 working build includes these controls by default. The 0.1.8 command and receipts below describe the historical candidate only.

```powershell
.\android\gradlew.bat -p android -PshadeControlCandidate=true --offline --no-daemon --max-workers=4 :app:testDebugUnitTest :app:lintDebug :app:assembleDebug
```

That opt-in produces com.canopydigital.pocketmic0.1.8/code10800. Default/published cross-platform identity remains0.1.7/code10700, and `scripts/verify_release_versions.py` still checks that default identity. The integration switch is an Android-only candidate, not a published multi-platform release.

The candidate build, lint and111 JVM tests (including6 new control-policy tests) passed. The final Shade handoff records exact APK/source hashes and native companion checks. Phone installation, matching the installed PocketMic signer, microphone permission/setup, actual start/stop, receiver/audio delivery, lifecycle and measured latency remain separate acceptance gates. No real microphone, pairing data, device defaults, accounts or physical phone was changed during authoring. Do not uninstall an installed app to resolve a signer mismatch.

Historical source authority is clean HEAD642ec3502f2b2cb9035ee948411e9b84f8a45312 before this change. Scope: signature permission/activity declaration, control Activity/policy/tests, shared visibility of the existing start helper, opt-in Android candidate version, ignored/.ai and this record. Before-images/logs are in `.ai/shade-control-20261023/`. No commit, push, release or external delivery occurred.
