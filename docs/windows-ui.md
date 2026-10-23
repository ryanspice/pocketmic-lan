# Windows interface and lifecycle

Status: current implementation guide based on 0.1.7. Detailed reproduction history and dated acceptance remain in the [Mica release record](releases/0.1.7/mica.md).

## Modern canvas and compatibility

The root launcher in `windows-receiver/` selects `windows-receiver-winui/` on Windows 11 22H2 and newer. The modern window uses `MicaBackdrop`, transparent root/scrolling/page containers, native Fluent controls and system theme-resource card brushes. Preserve that full-canvas design rather than replacing the content with a flat dark background. Mica itself is an opaque wallpaper-influenced material; Windows controls its active/inactive, accessibility, transparency and power fallbacks.

Older Windows uses the classic WinForms interface. `PocketMicReceiver.exe --classic --show` selects it explicitly. An early modern startup failure opens the compatibility interface with a notice. Both front ends use the shared engine, settings and activation endpoint. The classic interface intentionally has an opaque readable control area and a bounded native Mica gutter; do not restore the full-client glass experiment that erased GDI text.

## Packaging contract

Publish the complete recursive `modern/` payload, including `App.xbf`, the app PRI file, Windows App SDK/runtime files and applicable notices. A project build that contains those files is not proof that publish copied them. The project/publisher must fail clearly when required resources are absent; verify the final ZIP as well as the directory.

The Windows package includes the Android-derived multi-size icon for executable, window, tray and shortcuts. [Package instructions](../windows-receiver/PACKAGE-README.md) remain a publisher input. [Development](development.md) explains the separate Opus DLL input for local publishing.

## Activation, tray and settings

- Keep the tray icon present while the window is visible or hidden. X hides; tray Exit stops audio and restores only microphone assignments still owned by PocketMic.
- A subsequent launch sends SHOW over the current-user/session activation channel and restores the existing receiver. Preserve the named mutex, current-user-only pipe, exact-process foreground grant and resilient listener after a disconnected client.
- Installer EXIT is distinct from SHOW and must validate the installed executable path. Preserve bounded teardown and the previous installation/settings; do not close unrelated development copies.
- Settings remain in `%APPDATA%\PocketMic\receiver.json`. The installer preserves them. Explicit `--show` must not be defeated by a minimized-start preference.
- Bounded modern startup diagnostics are local and must not expose pairing keys. Secondary activation must preserve the primary process's startup log.

## Optional Windows sign-in startup

The Windows startup card in both interfaces has an opt-in **Launch PocketMic when I sign in to Windows** control. It writes only this user's `PocketMic Receiver` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, with a quoted executable path and `--startup`. The packaged modern interface registers the root launcher. Reading settings or opening the app never enables registration. Keep a portable copy in a permanent folder before enabling it. Windows can independently disable startup through its Startup apps settings; PocketMic does not override that decision. See [Microsoft's Run-key documentation](https://learn.microsoft.com/en-us/windows/win32/setupapi/run-and-runonce-registry-keys).

Sign-in launches remain in the tray. **Start listening automatically** still controls whether the receiver opens its audio/network endpoints; enabling launch at sign-in alone does not enable listening or start the phone microphone. The startup delay defaults to 10 seconds and accepts 0–300 seconds. Optional network waiting then checks for an operational IPv4 address for at most 60 seconds, without requiring internet access or contacting an external service. A virtual adapter can satisfy this local readiness check. A network address is not phone authentication or audio delivery.

If the network wait expires, automatic startup stays stopped and opens an explanation. Manual Start skips the pending wait; turning automatic listening off or exiting cancels it. The wait is one-shot and cannot restart a receiver after a manual start/stop. An ordinary launch skips the sign-in delay. `--show` overrides tray startup and skips that delay too. A duplicate `--startup` launch leaves the existing instance untouched; an ordinary subsequent launch still sends SHOW. Neither path changes Windows microphone defaults.

Device lists refresh before listening so a device that appeared during the delay can be selected by its saved name. An unavailable saved playback or enabled monitor output remains marked unavailable and blocks start, preserving the saved name until the user chooses another device. This avoids silently playing through a fallback at sign-in. Physical device arrival/removal remains a separate acceptance scenario.

Registration owned by another PocketMic copy cannot be replaced or removed by this copy. Turn startup off in the registered copy first. If that copy was moved/deleted, use Registry Editor to inspect the exact per-user Run value above and remove only that stale `PocketMic Receiver` value, then enable startup in the intended copy. Do not clear the Run key or change unrelated entries. Disabling an entry in Windows Startup apps alone does not remove its registration. Updates installed at the same executable path retain it; portable-to-installed migration requires this explicit ownership change.

## Verification boundary

The release owner confirmed the corrected Mica appearance, close-to-tray and Start-menu reactivation for 0.1.7. Native paint/activation tests and the full suite provide separate deterministic evidence. High contrast, older Windows, mixed DPI, accessibility, scrolling/theme transitions and prolonged sessions require the relevant [manual checks](testing.md); do not expand a source or unit-test pass into visual acceptance.
