# PocketMic UDP protocol

PocketMic sends one authenticated encrypted datagram for each 10 ms microphone frame.
Two protocol versions are in active use: v1 carries raw PCM16, v2 carries Opus-compressed audio.

## Audio

### Protocol v1 (PCM16)
- signed PCM16 little-endian;
- mono;
- 48,000 Hz;
- 480 samples / 960 plaintext bytes per packet;
- 100 packets per second;
- 768 kbit/s raw audio.

### Protocol v2 (Opus)
- Opus-encoded audio (libopus, VOIP application, FEC enabled);
- mono;
- 48,000 Hz;
- 480 samples / 10 ms frames;
- 32–48 kbit/s target bitrate;
- 100 packets per second;
- ~384 kbit/s at 48 kbit/s (6× compression over PCM).

## Datagram

Header integers are big-endian. Audio samples inside the encrypted payload are little-endian.

| Offset | Bytes | Field |
|---:|---:|---|
| 0 | 4 | ASCII `PMIC` |
| 4 | 1 | protocol version (`1`) |
| 5 | 1 | flags; bit 0 means AES-GCM encrypted |
| 6 | 2 | header length (`24`) |
| 8 | 8 | random stream session ID |
| 16 | 4 | unsigned packet sequence |
| 20 | 4 | sample rate (`48000`) |
| 24 | 960 | AES-GCM ciphertext |
| 984 | 16 | AES-GCM authentication tag |

Total datagram length: exactly `1000` bytes.

### Protocol v2 datagram (Opus)

Header integers are big-endian. The header is 4 bytes longer than v1, adding a payload length field.

| Offset | Bytes | Field |
|---:|---:|---|
| 0 | 4 | ASCII `PMIC` |
| 4 | 1 | protocol version (`2`) |
| 5 | 1 | flags; bit 0 = AES-GCM encrypted, bit 1 = Opus codec |
| 6 | 2 | header length (`28`) |
| 8 | 8 | random stream session ID |
| 16 | 4 | unsigned packet sequence |
| 20 | 4 | sample rate (`48000`) |
| 24 | 4 | payload length in bytes (before encryption) |
| 28 | *n* | AES-GCM ciphertext (Opus-encoded audio) |
| 28+*n* | 16 | AES-GCM authentication tag |

Total datagram length: `28 + n + 16` bytes, where *n* is the Opus payload length (typically 60–150 bytes at 48 kbit/s).

The receiver determines the codec from the version byte: version 1 = PCM16, version 2 = Opus. The Windows receiver supports both versions. The current macOS preview supports v1 PCM only; it reports a compatibility warning when it detects a structurally valid v2 Opus datagram. Select PCM on an Android sender before connecting to the Mac. The current iOS publisher sends v1 PCM.

## Encryption

- key: `SHA-256(UTF-8(pairing key))`;
- cipher: AES-256-GCM;
- nonce: 8-byte session ID followed by 4-byte sequence;
- authenticated data: complete header (24 bytes for v1, 28 bytes for v2);
- authentication tag: 128 bits.

The session ID changes when a stream starts. Every sequence value is used at most once within that session. The Android sender terminates the stream before sequence reuse.

Recovering a dropped link does **not** start a stream. The sender keeps the same session ID, the same cipher and the same sequence counter across a reconnect, and only the destination may change; a reconnect that reset the counter would repeat a (key, nonce) pair, which is a total loss of confidentiality and authenticity for every message under that key. A genuine restart draws a new random session ID, which makes the sequences already used unreachable rather than merely unlikely.

## Receiver sequencing policy

- the first valid packet establishes the current session and sequence;
- modular unsigned-32-bit arithmetic handles rollover;
- already-played or reordered older packets are dropped;
- gaps of 1–20 packets (up to 200 ms) are concealed by repeating the last good frame at a
  decaying level, ending in digital silence at the ceiling — not by inserting hard digital
  silence, which a run of would be heard as crackle;
- larger jumps clear playback and require a fresh prebuffer;
- a new authenticated session ID clears playback and sequence state;
- playback starts after a 100 ms prebuffer and, while the input is quiet, buffered audio is
  trimmed above the high-water mark (220 ms at the default prebuffer; the prebuffer is
  user-adjustable from 40 to 300 ms on the receiver, and the high-water mark is derived from
  it — at least 120 ms above it, and at least twice it when that is larger);
- malformed lengths, headers, tags, or sample rates are rejected.

These receiver rules do not alter the wire format.

## Control channel

Carried on UDP `audioPort + 1`, separate from the audio stream. Every datagram is exactly 256 bytes, zero padded, so a reply can never exceed the request that triggered it and the discovery responder cannot be used as a traffic amplifier.

The macOS PCM preview implements authenticated STATS feedback for a manually selected IPv4
endpoint; it does not implement PROBE/ANNOUNCE discovery or CONFIG processing. It sends from
the actual receiving LAN address on `audioPort + 1` to the authenticated sender's IPv4 address
on that same companion port, not to the sender's ephemeral audio-source port. This specific
local bind leaves the driver's separate `127.0.0.1:49501` PCM bridge available. Mac audio ports
are `1..65534` except `49501`, which is reserved for that bridge.

Windows receivers also answer PROBE on the standard discovery port `49501` when their audio port is custom. This listener accepts only discovery probes; CONFIG and STATS remain on `audioPort + 1`. The ANNOUNCE payload carries the actual audio port. Phones probe both the configured control port and `49501`, plus the saved or scanned address directly, and retain a bounded list of receivers that have replied within five seconds. A QR or manually selected endpoint is pinned; automatic discovery prefers an authenticated, compatible receiver. Unauthenticated replies expose only the sender address and a key-mismatch notice. If audio itself occupies `49501`, the extra discovery listener cannot be opened and QR/manual pairing is required.

| Offset | Bytes | Field |
|---:|---:|---|
| 0 | 5 | ASCII `PMCTL` |
| 5 | 1 | control protocol version (`1`) |
| 6 | 1 | message type: 1 PROBE, 2 ANNOUNCE, 3 STATS, 4 CONFIG, 5 DSP_RELEASE |
| 7 | 1 | reserved (`0`) |
| 8 | 2 | payload length, big endian |
| 10 | 214 | payload area, zero padded |
| 224 | 32 | HMAC-SHA256 over bytes 0–223 |

The control key is `HMAC-SHA256(SHA-256(UTF-8(pairing key)), "pocketmic-control-v1")`, domain separated so one key is never used for both AES-GCM and HMAC. The control socket is bound to `audioPort + 1`, so the audio port range is `1..65534` and control port `65535` remains representable.

Parsing and authentication are deliberately separate steps on both sides. A receiver replies to a probe it cannot authenticate, and the phone parses a reply whose HMAC fails, so that "a receiver answered but the key is wrong" is reportable as itself rather than collapsing into silence.

A probe carries a fresh random 16-byte nonce, and the announce echoes it back. The phone only
accepts an announce that echoes a probe it sent in the current or immediately previous round:
an authenticated announce carrying an older nonce is a recorded replay of a genuine exchange
(the HMAC cannot distinguish one) or a reply so delayed it should not be believed, and either
way it must not refresh discovery state. The next 1 Hz probe round supersedes it.

### ANNOUNCE payload

| Offset | Bytes | Field |
|---:|---:|---|
| 0 | 16 | probe nonce, echoed back |
| 16 | 2 | audio port, big endian |
| 18 | 1 | host name length in bytes (UTF-8, capped at 63 characters and 96 bytes) |
| 19 | *n* | host name |
| 19+*n* | 1 | audio protocol version |
| 20+*n* | 1 | control protocol version |
| 21+*n* | 1 | receiver front end: 0 unknown, 1 classic, 2 modern |
| 22+*n* | 1 | build version length in bytes (UTF-8, capped at 16) |
| 23+*n* | *m* | build version |

The version trailer follows the variable-length name rather than sitting at a fixed offset, so a phone built before the trailer existed reads the nonce, port and name exactly as it always did and ignores what follows. A payload that ends before the trailer is valid and means "this receiver did not state its versions", which is not the same as, and must not be reported as, a mismatch.

A datagram whose framing version is not the reader's is rejected before anything else is parsed, on both sides — but the version itself stays readable, so a peer speaking a version we do not is reported as a version disagreement rather than as no peer at all.

### STATS payload (45 bytes)

The receiver pushes this back to the phone every 500 ms while audio is arriving. All integers
big endian.

| Offset | Bytes | Field |
|---:|---:|---|
| 0 | 8 | packets received and authenticated |
| 8 | 8 | lost (missing sequence gap) |
| 16 | 8 | late (older than already played) |
| 24 | 8 | rejected (malformed, unauthenticated, or wrong protocol version) |
| 32 | 8 | trimmed (discarded to claw back latency) |
| 40 | 4 | buffered playback depth in milliseconds |
| 44 | 1 | playing flag: 1 while output is running |

Mac feedback is triggered only by authenticated, supported PCM packets that pass its
session/sequence acceptance checks, at most once per 500 ms. Wrong keys, tampered or malformed
datagrams, unsupported Opus, duplicate/older sequences and replayed prior sessions cannot
trigger a reply. When accepted audio stops, STATS stops; Android retains the 2-second liveness
timeout and 5-second initial grace. Android disconnects 30 seconds after the last confirmed audio progress, or after 30 seconds from stream start if delivery was never confirmed. Feedback is
submitted only on a ready return connection, with at most one send outstanding; it does not
build a heartbeat backlog while the route is unavailable. Stop/restart invalidates pending
callbacks and clears reception/session state.

The Mac reports accepted authenticated packet, gap, late and rejection counters. Its driver
bridge supplies no playback acknowledgement, so trimmed count, playback depth and playing
remain zero/false. Authenticated STATS confirms packet reception at the app; it does not
confirm a driver consumer, selected-app input, audible output or measured latency. The same
boundary applies to the Mac's authenticated-packet display.

### CONFIG payload (7 bytes)

The phone pushes voice-processing settings to the receiver at any time; the PC applies them
live. Fire and forget over UDP — the sliders are continuous, so a dropped update is corrected
by the next one.

| Offset | Bytes | Field |
|---:|---:|---|
| 0 | 1 | processing enabled flag |
| 1 | 1 | high-pass frequency in Hz ÷ 4 |
| 2 | 1 | noise gate amount, 0–100 |
| 3 | 1 | compressor amount, 0–100 |
| 4 | 1 | presence EQ boost in dB × 10 |
| 5 | 1 | make-up gain, 0–100 |
| 6 | 1 | noise reduction amount, 0–100 |

### Optional session-qualified delivery receipt

Windows may append 13 bytes to the existing 45-byte STATS prefix: extension version `1` at offset 45, the last accepted audio session ID (uint64 big-endian) at 46, and its sequence (uint32 big-endian) at 54. The payload is then 58 bytes; the authenticated control frame remains 256 bytes. Receivers omit this trailer before any audio has been accepted. Old Android clients read the unchanged prefix. New clients match the receipt to their current stream session and require forward sequence progress; unchanged or older receipts never extend audio delivery health. Control reachability and receiver playback remain separate signals.

Legacy receivers supply counters only. New Android clients establish a counter baseline, require advancement, and require two lower-counter advances before accepting a receiver reset. This fallback cannot strongly distinguish sufficiently delayed historical statistics or another same-key sender. Session-qualified receipts remove that ambiguity for updated peers; neither mode proves audible output in a destination app. Discovery/probing changes must not clear audio sequence history during an active stream.

### DSP_RELEASE payload (empty)

`DSP_RELEASE` is type 5 with a zero-length payload and the normal control-channel HMAC. It
releases only an active phone Custom DSP takeover. On the first Custom CONFIG, the receiver
captures its live desktop DSP preset; release restores that captured state and is idempotent.
A deliberate desktop enable or preset/strength change ends phone ownership, so a later release
cannot overwrite that desktop choice. Persisted desktop settings are never rewritten by the
phone release. Both Windows front ends share this engine behavior.

Android sends the current ownership at stream start, on reconnect/recovery and when changing
capture mode. Custom sends CONFIG; Clean and Voice send DSP_RELEASE. UI effects provide a
foreground update, while the service-owned sends cover background recovery. Legacy receivers
that know only CONFIG safely ignore the unknown type 5, but therefore retain their previous
Custom DSP until their existing desktop controls or a newer receiver changes it.

### Receiver session admission

After authentication, the receiver admits the initial session and then retires each previous
active session only when a packet from a new session successfully decodes and commits. A fixed
FIFO remembers the most recent 32 retired IDs. Packets from those IDs are rejected before codec,
playback, ordering, source-address or liveness changes. Same-session codec changes and duplicate/
reordered sequences remain rejected by the existing policy. Malformed or failed-decode candidate
packets do not retire the active session or apply gap concealment/resync effects. The Windows
Opus decoder uses an isolated fresh decoder to validate the first packet of a new session before
promoting it.

This is bounded, receiver-process-local replay protection, not durable global replay prevention.
Restart clears the cache; eviction after 32 later committed session transitions permits an old
authenticated ID again. Senders sharing a pairing key share this receiver-wide admission history,
so one sender can retire another sender's stream. A legitimate new session is accepted unless
its random ID is still in the bounded retired set. Audio AES-GCM key derivation, session/sequence
nonce construction, and wire audio framing are unchanged.

Gap concealment is staged before decoding the following Opus packet, using a shallow copy of the active decoder state (as guaranteed by libopus). New sessions and large-gap resync use a fresh decoder. Failed candidates dispose that private state and cannot enqueue PLC, reset playback, retire a session or alter delivery/source state. Successful candidates are promoted without a subsequent decoder reset.

Android retries DSP_RELEASE three times within 500 ms; a subsequent Custom update or endpoint change cancels unsent release retries. This bounded retry is not an acknowledgement protocol and does not guarantee delivery or network ordering. Older receivers ignore DSP_RELEASE and retain Custom until the operator selects a desktop preset or restarts the receiver. Discovery timestamp refreshes alone do not resend Custom and undo a deliberate desktop override. Desktop settings persistence uses the pre-Custom desktop snapshot, not the temporary reflected controls.
