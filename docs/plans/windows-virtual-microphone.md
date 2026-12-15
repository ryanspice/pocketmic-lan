# Optional Windows microphone for PocketMic

Feasibility review, 15 December 2026. This is a proposal for a private prototype. No driver is included in the current Windows package.

## Decision

Prototype a selectable **PocketMic** recording endpoint if users need to choose the phone directly in calling and recording apps. Keep the receiver and dictation usable without a driver installation. A driver adds little value to the tray opening time. That delay came from the desktop double-click timer.

The modern [dictation panel](../../windows-receiver-winui/DictationPanel.cs) defaults to **Phone · Direct**. It converts decoded 48 kHz mono phone audio to 16 kHz before playback buffering. **Virtual cable** remains available as an explicit alternative. Neither input starts automatically. Compare real phone latency and accuracy before claiming performance gains.

## Prototype boundary

- Use [Microsoft’s SysVAD sample](https://learn.microsoft.com/en-us/samples/microsoft/windows-driver-samples/sysvad-virtual-audio-device-driver-sample/) as a reference for a minimal WaveRT capture endpoint. The sample simulates capture with a tone. A prototype must replace that source with real, paced phone audio and test it independently. See the [sample implementation](https://github.com/microsoft/Windows-driver-samples/tree/main/audio/sysvad). A normal WASAPI client consumes an existing endpoint. Loopback capture alone does not give Teams or OBS a new input.
- Keep networking, authentication, decoding, packet ordering, concealment, clock correction and voice processing inside the [receiver](../../windows-receiver-core/PocketMicEngine.cs). Provide a bounded, nonblocking copy of playout audio with a single timing source. A tap on raw packet arrival would inherit network jitter. Preserve silence, concealment and discontinuity semantics. Downsample for dictation outside the audio callback.
- For the endpoint, evaluate a virtual render/capture pair first. The ordinary Windows render path lets the receiver write to the pair without exposing a custom kernel control interface. Compare that with a capture-only device plus a private producer if isolating unrelated renderers justifies the extra complexity. Identify endpoints by stable device identity. Never claim an unrelated cable by display name.
- If the producer disconnects, stalls, loses its session or closes, deliver silence. Never repeat a stale frame. Do not switch Windows defaults on install. Preserve the existing per-role restoration checks and speaker monitoring.
- Keep driver setup separate and optional. Validate install, upgrade, rollback and removal on an isolated Windows test machine. Neither a test driver nor a change to Windows security settings belongs on a daily-use PC for this experiment.

## Go or stop

1. Verify a single input in Windows Sound, Teams, Discord and OBS. Test concurrent clients, physical microphone changes, sleep, resume, receiver crash, network loss, reconnect and removal while a client is open.
2. Compare against the same phone, network, buffer setting and cable route. Record signal-to-capture median and p95, underruns, CPU and time to first usable microphone. Test dictation separately. The existing prebuffer and output latency settings are targets, not measured end-to-end delay.
3. Confirm a viable [Microsoft signing account and certificate](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/code-signing-reqs) and budget for HLK, maintenance and support. Microsoft documents [attestation as testing only](https://learn.microsoft.com/en-us/windows-hardware/drivers/dashboard/driver-signing-offerings). Public Windows Update distribution requires the hardware compatibility program.
4. Proceed to a supported release only if setup is materially simpler and the endpoint passes reliability and removal checks. Otherwise keep the external cable and focus on direct dictation.
