# PocketMic Dictation for Windows

Experimental standalone companion. The installed PocketMic receiver and phone app remain independent. No installer or receiver changes are required. Closing with a session or text prompts before discarding pending audio and the unsaved transcript.

## Use

Route PocketMic to VB-Audio CABLE Input. This preview opens only the matching CABLE Output in shared mode and never changes Windows defaults. **Everything sent to that cable can be transcribed**, even when the phone is muted or disconnected. Stop dictation separately.

Choose English or Deutsch before starting. Whisper Large v3 Turbo is the default, with German initially selected. Start opens the manager when a required file is missing. Both the original PocketMic download and the separately verified T3 Whisper revision are supported. When both exist, PocketMic uses the verified T3 Whisper file and keeps its own download as a fallback. Manage models can remove the PocketMic backup independently. The source is shown while listening. Choose English Parakeet Unified for the original experience. Whisper uses a Vulkan GPU and warms up before capture. Both Parakeet choices use the CPU. Wait for Listening before speaking. English finalizes after about 640 ms of silence. German waits about 1.4 seconds for more context. Continuous speech is split at 20 seconds for English and 32 seconds for German Parakeet or 28.8 seconds for German Whisper, which can cut words. Stop finishes the last phrase. Cancel discards pending speech and keeps completed text. Clear removes the text from the window. Copy writes to the system clipboard, which may have its own history or sync. The optional global Ctrl+Alt+D shortcut toggles Start and Stop while the window is open. Save as writes a text file only when requested. There is no automatic insertion, transcript saving or audio recording. The last model choice is remembered.

## Manage models

Choose **Manage models…** in the recognition dropdown or beside it. Dictation must be stopped. The microphone works independently of these optional downloads. Starting with missing files opens the manager without starting capture or downloading anything.

The manager verifies exact GGUF filenames, sizes and SHA-256 hashes in the PocketMic models folder, a linked folder, POCKETMIC_MODELS, T3 Code, Downloads and known Hugging Face cache locations. It checks the default hub or HF_HUB_CACHE / HF_HOME for matching blobs and pinned snapshots. Use **Link folder** for other locations and **Unlink folder** to forget that path. Only one linked directory is remembered. Shared files remain under the control of their original application.

**Download** requests confirmation and includes Silero if missing. If only Silero is missing, download it on its own row. English and German Whisper use a single file. After cancelling, rescan and choose Download again to resume. Partial downloads use the .pocketmic-part suffix and consume disk space. **Remove** asks before sending a verified PocketMic copy to the Windows Recycle Bin. Emptying that bin is a separate Windows action. Never remove shared weights through this tool.

## Build and test

Use Windows x64, .NET 8 SDK, Node.js 24 x64, Visual C++ 2015–2022 x64 runtime 14.40 or later, and the existing VB-Cable installation. Run in this directory.

```powershell
npm ci --ignore-scripts --no-audit --no-fund
dotnet build -c Release -o bin/library
dotnet run --project ../windows-dictation-tests -c Release
.\bin\library\PocketMic.Dictation.exe
```

The model tests use isolated fixtures. Add `-- --shared-whisper` to check precedence and fallback on a PC with both verified copies installed (read-only). Add `-- --online` for an isolated Silero download. The standalone Node test scripts use the T3 cache (or POCKETMIC_MODELS) for English and Silero and the PocketMic folder for the other weights. Run `node test.mjs --german` after installing those dependencies. Run `node compare.mjs` with both packs and Vulkan available to compare the English and German public samples three times each. The reported inference times exclude model startup, warm-up, silence detection and device latency. Tests use Windows PowerShell speech synthesis and optionally fetch a pinned public [FLEURS German sample](https://github.com/handy-computer/transcribe.cpp/blob/fcdf11ce393741db1bf7a84c9d3b6d74c6684866/samples/README.md). They do not open the microphone. Keep the build below this folder so Node can resolve the locked dependencies. Only rebuild when this copy is closed.

The worker reads silero-vad-v6.2-F32.gguf and, for English Parakeet, parakeet-unified-en-0.6b-Q8_0.gguf from the existing T3 speech cache under ~/.t3/userdata/speech/models or the POCKETMIC_MODELS directory. It checks SHA-256 before loading. The optional [Whisper Large v3 Turbo Q8 model](https://huggingface.co/handy-computer/whisper-large-v3-turbo-gguf) shares a folder with PrimeLine. The [PrimeLine model](https://huggingface.co/handy-computer/parakeet-primeline-gguf) lives in %LOCALAPPDATA%/PocketMic/Dictation/models. T3 files are never modified. The prototype does not redistribute weights. Review the applicable model and runtime licenses before packaging.

## Isolation checks

The UI supplies 16 kHz mono PCM through a bounded queue to a separate worker process. Check that the receiver keeps receiving packets across start, cancel, stop and a worker failure. Verify that an unavailable cable never opens the default microphone. Test real voices, long speech, noise, language switching and resource use before considering release. This preview is independent of the receiver's audio engine and has no direct phone control.
