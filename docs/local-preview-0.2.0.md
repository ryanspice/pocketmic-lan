# PocketMic 0.2.0 local preview for Windows x64

Run PocketMicReceiver.exe from this extracted folder. Keep modern and dictation beside it. This local build includes the modern tray receiver, the classic fallback and optional on-device dictation. It is not a public release or an installer.

The preview has its own activation channel and receiver-preview.json in the usual PocketMic settings folder. First use copies existing pairing and audio preferences locally and starts stopped. Exit the old receiver from its tray before starting the new one on the same UDP port. Reopen the installed version to roll back after exiting the preview. Use --classic --show to select the compatibility interface when the preview is closed.

For dictation, route playback to VB-Audio CABLE Input. Choose Open dictation in the receiver or its tray menu. Opening the companion does not start recording. Select the language, check the model and press Start only when ready. All sound sent to that cable can be transcribed. Dictation runs independently of the receiver. Stop it separately. Copy any wanted text before closing the window. Closing with text or an active session asks for confirmation.

Whisper Large v3 Turbo uses Vulkan and starts with German selected. English and German Parakeet are CPU alternatives. Manage models verifies files and supports shared caches and local downloads. No model weights are bundled. See dictation/README.md for model management, cancellation, shortcut and privacy details. This package is for local testing only.
