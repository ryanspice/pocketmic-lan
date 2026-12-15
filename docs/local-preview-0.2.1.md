# PocketMic 0.2.1 · Windows x64 local candidate

Run PocketMicReceiver.exe from the extracted folder. Keep the modern and dictation folders beside it. This portable candidate is for local testing only.

## Start the receiver

1. Exit an earlier 0.2 preview before launching this one. They share the preview activation channel and receiver-preview.json. A first preview launch copies existing receiver preferences locally and starts stopped.
2. If the installed receiver is listening, exit it from its tray before using the same UDP port. Check the playback output, then press Start receiver. Use Pair phone for a new phone.
3. Click the tray icon for quick controls, double-click for the full receiver or right-click to start, stop or exit. Closing the main window hides it. Use Receiver startup for Manual or Auto. The gear opens Advanced settings, including the option to open in the tray.
4. After a headset or cable change, stop the receiver and choose Refresh devices. A missing saved output requires an explicit replacement in the modern interface.

## Dictate locally

Start the receiver, open Dictation and select **Phone · Direct** (the default). Choose your model and press **Start dictation**. Wait for the model to load before speaking. Only incoming phone audio reaches the recognizer. Playback and monitoring continue on the selected devices, so use headphones to avoid feedback. No virtual cable is needed for this input.

**Stop dictation** finishes the last phrase. Stopping the receiver or losing an established stream for eight seconds also ends direct dictation. Start dictation again to resume. Opening the panel leaves capture off.

Choose **Virtual cable · CABLE Output** explicitly to transcribe everything routed to VB-CABLE, even with the receiver stopped. The standalone classic companion uses this input. Neither mode switches microphones automatically.

To type in another app, enable **Type in another app** in Dictation and leave **Phone · Direct** selected. With the receiver running, click an editable field and press **Ctrl+Alt+D**. Wait for the ready notification, then speak. Press the shortcut again to finish and keep the field focused until the last phrase arrives. The regular **Start dictation** button only fills the transcript.

The shortcut is off by default and remembered locally. PocketMic also keeps a transcript during typing. If the field changes or typing fails, check the transcript before copying missing text. Password fields, elevated apps and some custom editors are unsupported. PocketMic sends text without pressing Enter or replacing the clipboard.

### Dictation options and vocabulary

Expand **Dictation options and vocabulary** while stopped. The modern receiver saves these choices locally.

- **Keep model warm** retains the loaded model for five minutes after a clean stop. Capture is off while idle. Changing models, managing files, cancelling or exiting releases the worker. The first start still verifies and loads the model.
- **Floating indicator** shows audio levels on the active display without taking keyboard focus. **Live preview** shows provisional words on that bar and in Dictation. Previews can change and cost extra processing time. Only completed phrases are typed. Disable previews when sharing your screen.
- **Voice commands** recognizes a whole phrase after a pause. Say “new line”, “new paragraph”, “comma”, “period”, “question mark”, “exclamation mark”, “colon” or “semicolon”. Say “delete that” to remove the last dictation change or “undo” to reverse a change, including a deletion. German examples include “neuer Absatz”, “Komma”, “das löschen” and “rückgängig”. Turn commands off to dictate those phrases literally.
- **Custom vocabulary** accepts one preferred spelling per line or a correction such as `Pocket Mike = PocketMic`. Matching ignores case and respects word boundaries. These are local text corrections after recognition, not training data.

Changes to previous words and paragraph breaks in another app require a compatible native editor with a verifiable selection. When PocketMic cannot safely edit the destination it stops typing and keeps the corrected transcript. It never sends a global Undo or Enter shortcut.

Whisper Large v3 Turbo uses Vulkan. English and German Parakeet use the CPU. German Whisper is the initial choice. The last selection is remembered locally. Use Manage models to verify or add files. Model weights are external. The model library can reuse a verified T3 Whisper file.

For first use, open Manage models. If neither file is available, downloading Whisper and Silero together takes about 888 MB. Review the sizes and confirm the download. After an interruption, choose Rescan and retry to resume. Repair replaces an unverified PocketMic copy only after checking the download and keeps the original as a backup in the models folder. Shared files stay untouched.

Copy text or choose Save as to write a text file. No transcript is saved automatically. Exit prompts before discarding pending dictation or text. Closing to the tray keeps the session running.

For the classic interface, exit the preview first and run PocketMicReceiver.exe --classic --show. Classic opens a separate companion with an optional Ctrl+Alt+D shortcut. See dictation/README.md. To roll back, exit the candidate and reopen the previous build.

## After a receiver interruption

If PocketMic closed unexpectedly while acting as the Windows microphone, reopen the same preview and choose **Restore previous Windows microphone**. The receiver keeps a local record of the previous microphone for each Windows role. Recovery only changes roles still assigned to the cable and requires your explicit choice. If Windows already uses the cable and there is no saved record, choose your microphone in Windows Sound settings.
