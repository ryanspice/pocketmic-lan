# PocketMic LAN — Windows receiver

This x64 Windows preview receives encrypted audio from PocketMic over your private local network. The ZIP includes .NET and the Windows App SDK; you do not need to install either runtime separately. The Windows preview is not code-signed.

## Try audio through your speakers

1. Extract every file from the ZIP into one folder.
2. Run `Install-PocketMic.cmd` to install for your Windows account and create Desktop and Start Menu shortcuts. Settings are preserved, and an existing install is retained in a timestamped backup folder. You can also run `PocketMicReceiver.exe --show` directly for portable use.
3. On Android, scan the QR code shown by the receiver. On iOS, enter the receiver's IP address, audio port, and pairing key in the app; iOS QR pairing is not included in this preview.
4. Select your speakers in PocketMic Receiver, then start the mobile app's microphone stream.

## Dictate from your phone

In builds with Dictation, start the modern receiver and open Dictation. Leave **Phone · Direct** selected, choose a local model and press **Start dictation**. Wait until the model is ready and stream audio from your phone. This input bypasses VB-CABLE. Receiver playback stays on your chosen output. Stop dictation to finish the last phrase. If the phone stops streaming for eight seconds, start dictation again when it reconnects.

**Virtual cable · CABLE Output** and the classic companion capture all audio on that cable, including other applications.

To type in another app, enable **Type in another app** in Dictation and leave **Phone · Direct** selected. With the receiver running, click an editable field and press **Ctrl+Alt+D**. Wait for the ready notification, then speak. Press the shortcut again to finish and keep the field focused until the last phrase arrives. The regular **Start dictation** button only fills the transcript.

The shortcut is off by default and remembered locally. PocketMic also keeps a transcript during typing. If the field changes or typing fails, check the transcript before copying missing text. Password fields, elevated apps and some custom editors are unsupported. PocketMic sends text without pressing Enter or replacing the clipboard.

Expand **Dictation options and vocabulary** for a floating level indicator, live drafts, optional five-minute model retention and custom spellings such as `Pocket Mike = PocketMic`. With voice commands enabled, speak “new paragraph”, “comma”, “delete that” or “undo” as separate phrases. Some editors only support plain typing. Check the transcript if an edit cannot be applied.

## Route audio into another Windows app

1. Install VB-Audio VB-CABLE separately from [vb-audio.com/Cable](https://vb-audio.com/Cable/).
2. In PocketMic Receiver, choose `CABLE Input` as the playback device.
3. In the target app (for example, Discord, Teams, OBS, or a game), choose `CABLE Output` as its microphone.

VB-CABLE is third-party software and is not included in this ZIP. The receiver's **Use PocketMic as Windows microphone** control changes Windows recording defaults; check the selected cable before using it.

## Optional startup with Windows

In **Windows startup**, enable **Launch PocketMic when I sign in to Windows** for this Windows user. It is off until you enable it. Sign-in launches stay in the tray; Desktop/Start Menu shortcuts still bring the window forward. Keep a portable copy in a permanent folder before registering it.

**Start listening automatically** separately controls whether the receiver starts listening. The sign-in delay defaults to 10 seconds (0–300 allowed), followed by an optional wait of up to 60 seconds for a local network address. No internet connection is required. Start receiver skips a pending wait; Exit or disabling automatic listening cancels it. If no network becomes ready, the receiver stays stopped and shows an explanation. Start the microphone on the phone; a listening receiver or local network address is not proof of connected audio.

Saved output/monitor choices are preserved if their devices are temporarily unavailable. Connect the device or choose another output to start. Windows Startup apps can also disable launch; PocketMic does not override that setting.

Only the registered copy can turn its entry off. To migrate from a portable copy, disable startup there before enabling it in the installed copy. If the old copy was deleted, inspect `HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Run` in Registry Editor and remove only its stale `PocketMic Receiver` value. Do not remove other values or the Run key. Disabling it in Windows Startup apps does not remove that registration.

## Network and troubleshooting

- Keep the phone and PC on the same private network. Do not port-forward the receiver.
- The default UDP audio port is `49500`. If Windows Firewall prompts, allow PocketMic only on a trusted **Private network**.
- Pairing keys must match. A wrong key prevents audio from being accepted.
- If the phone cannot discover the PC, start the receiver first, verify its displayed IP and port, and use manual entry.
- Select the PC speakers first to separate receiver playback issues from VB-CABLE or target-app routing issues.
- `opus.dll` enables Opus v2 reception. PCM v1 remains available if the native decoder is unavailable.
- Windows 11 22H2 and newer open the WinUI 3 interface with Mica as the window canvas and native Fluent controls. Windows manages its light/dark, accessibility and material fallback policy. Older Windows opens the classic interface; `PocketMicReceiver.exe --classic --show` explicitly selects it for troubleshooting.
- Keep the `modern` directory with the main executable. It contains the modern interface and its runtime.
- Opening PocketMic again brings the existing receiver forward. Closing the window leaves it running in the notification area; choose **Exit** from the PocketMic tray menu to stop it. The tray icon remains present while the window is visible too.

For current project information and source, visit [PocketMic LAN on GitHub](https://github.com/ryanspice/pocketmic-lan). License notices are in the accompanying `PocketMic-LICENSE.txt` and `THIRD-PARTY-NOTICES.txt`; `OPUS-COPYING.txt` is also included when `opus.dll` is present.

### Connection help

Both Windows interfaces offer **Connection help**. It provides the no-reply checklist and opens manual Windows firewall settings, or requests elevation for an explicit scoped repair. Repair configures only the running receiver executable, UDP audio/control plus standard discovery ports, Private profile and LocalSubnet. It does not change the network profile, remove explicit blocking rules or touch another installation's rules. An explicit block is reported because an Allow rule cannot override it. Denying elevation applies no repair. Verify the trusted LAN's profile and any reported blocks manually.

## Starting and pairing

Choose Manual to keep the receiver stopped on launch. Choose Auto to listen at launch. Pairing is saved independently. In Manual mode, start the receiver before expecting the phone to discover it. Start transmission on the phone when ready. Dictation stays off until you start it. Right-click the PocketMic microphone in the tray for Windows microphone privacy and sound settings.

In the dictation build, choose Open dictation and Manage models to reuse or download verified speech models. Whisper and Silero together require about 888 MB if missing. The model files are separate from the installer.
