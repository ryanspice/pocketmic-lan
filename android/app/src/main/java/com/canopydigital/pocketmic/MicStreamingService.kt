package com.canopydigital.pocketmic

import android.Manifest
import android.content.Context
import kotlin.math.min
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioRecord
import android.media.AudioTimestamp
import android.media.MediaRecorder
import android.net.wifi.WifiManager
import android.net.Network
import android.os.Build
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock
import android.util.Log
import androidx.annotation.RequiresPermission
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.channels.BufferOverflow
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.security.SecureRandom
import kotlin.math.max
import kotlin.math.sqrt

class MicStreamingService : Service() {
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    @Volatile
    private var streamJob: Job? = null

    @Volatile
    private var activeAudioRecord: AudioRecord? = null

    @Volatile
    private var destroying = false

    private var wakeLock: PowerManager.WakeLock? = null

    private var wifiLock: WifiManager.WifiLock? = null

    /** The mode the held lock was created with; a WifiLock's mode cannot change after creation. */
    private var wifiLockModeHeld = 0

    /** Machine name of the receiver, supplied by discovery. Blank when entered manually. */
    private var peerName: String = ""

    /** Screen state drives Wi-Fi lock policy: LOW_LATENCY is wasteful when the screen is off. */
    @Volatile
    private var screenOn = true

    private var screenReceiver: BroadcastReceiver? = null

    override fun onCreate() {
        super.onCreate()
        ControlChannel.acquireStream(this)
        createNotificationChannel()
    }

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        try {
            when (intent?.action) {
                ACTION_STOP -> stopStreaming()
                ACTION_START -> startStreaming(intent)
                else -> stopSelf(startId)
            }
        } catch (error: Exception) {
            StreamingState.update {
                it.copy(
                    status = StreamStatus.ERROR,
                    level = 0f,
                    error = error.message ?: error.javaClass.simpleName,
                )
            }
            stopSelf(startId)
        }
        return START_NOT_STICKY
    }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onDestroy() {
        destroying = true
        streamJob?.cancel()
        stopActiveAudioRecord()
        unregisterScreenReceiver()
        releaseWakeLock()
        stopForeground(STOP_FOREGROUND_REMOVE)
        scope.cancel()
        if (StreamingState.state.value.status != StreamStatus.ERROR) {
            StreamingState.reset()
        }
        ControlChannel.releaseStream(this)
        super.onDestroy()
    }

    private fun startStreaming(intent: Intent) {
        if (streamJob != null) return

        peerName = intent.getStringExtra(EXTRA_PEER_NAME).orEmpty()

        val config = MicConfig(
            host = intent.getStringExtra(EXTRA_HOST).orEmpty().trim(),
            port = intent.getIntExtra(EXTRA_PORT, DEFAULT_PORT),
            pairingKey = intent.getStringExtra(EXTRA_KEY).orEmpty(),
            captureMode = CaptureMode.fromWireValue(intent.getStringExtra(EXTRA_MODE)),
            gain = intent.getFloatExtra(EXTRA_GAIN, 1.0f).coerceIn(0.5f, 3.0f),
            codec = AudioCodec.fromWireValue(intent.getStringExtra(EXTRA_CODEC)),
        )

        val configError = validate(config)
        if (configError != null) {
            StreamingState.update { it.copy(status = StreamStatus.ERROR, error = configError) }
            stopSelf()
            return
        }

        val notification = createNotification(config)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            startForeground(
                NOTIFICATION_ID,
                notification,
                ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE,
            )
        } else {
            startForeground(NOTIFICATION_ID, notification)
        }

        StreamingState.update {
            StreamingSnapshot(
                status = StreamStatus.CONNECTING,
                destination = describeDestination(config),
            )
        }

        acquireWakeLock()
        registerScreenReceiver()
        val runToken = Any()
        ControlChannel.beginStreamRun(this, runToken)
        val job = scope.launch { runStream(config, runToken) }
        streamJob = job
        job.invokeOnCompletion {
            if (streamJob === job) streamJob = null
        }
    }

    private suspend fun runStream(config: MicConfig, runToken: Any) {
        var audioRecord: AudioRecord? = null
        var socket: RebindableSocket<Network?, DatagramSocket>? = null
        var senderJob: Job? = null
        var sendQueue: Channel<ByteArray>? = null
        var terminalError: String? = null
        var opusEncoder: OpusEncoder? = null

        try {
            val allowFallback = AppPrefs.loadUi(this).autoConnect
            ControlChannel.startStream(this, runToken, this, config.pairingKey, config.port, probe = false,
                host = config.host, allowFallback = allowFallback)
            sendCurrentDspOwnership(config, runToken)
            if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
                error(getString(R.string.error_microphone_permission))
            }

            val coroutineContext = currentCoroutineContext()
            coroutineContext.ensureActive()

            val address = InetAddress.getAllByName(config.host)
                .firstOrNull { it is Inet4Address }
                ?: error(getString(R.string.error_receiver_ipv4))
            coroutineContext.ensureActive()

            // Keep the UDP socket unconnected. A connected DatagramSocket can surface an ICMP
            // port-unreachable error when the PC receiver starts after the phone; unconnected
            // sends allow the stream to keep running until the receiver is ready.
            // Take ownership before configuration so finally closes it even if binding fails.
            val initialNetwork = ControlChannel.lanNetwork(this@MicStreamingService)
            fun openAudioSocket(network: Network?): DatagramSocket {
                val candidate = DatagramSocket()
                try {
                    candidate.sendBufferSize = UDP_SEND_BUFFER_BYTES
                    network?.bindSocket(candidate)
                    return candidate
                } catch (error: Exception) {
                    candidate.close()
                    throw error
                }
            }
            val audioSocket = RebindableSocket(initialNetwork, openAudioSocket(initialNetwork))
            socket = audioSocket

            val samplesPerPacket = SAMPLE_RATE / PACKETS_PER_SECOND
            val pcmBytes = ByteArray(samplesPerPacket * Short.SIZE_BYTES)
            val samples = ShortArray(samplesPerPacket)
            val minBuffer = AudioRecord.getMinBufferSize(
                SAMPLE_RATE,
                AudioFormat.CHANNEL_IN_MONO,
                AudioFormat.ENCODING_PCM_16BIT,
            )
            check(minBuffer > 0) {
                getString(R.string.error_pcm_not_supported)
            }

            // Four packets gives the recorder room to survive short scheduler stalls without
            // forcing the previous 80 ms minimum on devices whose native buffer is smaller.
            // The capture loop no longer sends on this thread, so the buffer only has to cover
            // scheduling, not socket stalls — but the floor stays: a smaller native buffer
            // would make the phone's own scheduler the limiting factor.
            val audioBufferBytes = max(minBuffer, pcmBytes.size * MIN_BUFFER_PACKET_MULTIPLIER)
            val format = AudioFormat.Builder()
                .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                .setSampleRate(SAMPLE_RATE)
                .setChannelMask(AudioFormat.CHANNEL_IN_MONO)
                .build()

            // Capture is deliberately single-layer. VOICE_COMMUNICATION already applies the
            // vendor's AEC/NS/AGC inside the source; stacking software effects on top of that
            // was the double-DSP that made the default path hissy and pumped. The device layer
            // alone is the one the handset vendor tuned, and it is the only processing this
            // mode applies. (AcousticEchoCanceler specifically has no reference signal here:
            // the phone plays nothing, so cancelling the phone's own playback is a no-op that
            // can only cost CPU.)
            val recorder = createStartedAudioRecord(config.captureMode, format, audioBufferBytes)
            audioRecord = recorder
            activeAudioRecord = recorder

            val streamSessionId = secureRandom.nextLong()
            ControlChannel.beginDeliveryRun(streamSessionId)

            // Opus is optional on devices/ABIs without the native library. Surface the
            // actual codec so a fallback cannot be mistaken for a compressed session.
            opusEncoder = if (config.codec == AudioCodec.OPUS) {
                OpusEncoder.create(
                    sampleRate = SAMPLE_RATE,
                    channels = 1,
                    bitrate = OPUS_BITRATE,
                )
            } else {
                null
            }
            val activeCodec = if (opusEncoder != null) AudioCodec.OPUS else AudioCodec.PCM
            val codecNotice = if (config.codec == AudioCodec.OPUS && activeCodec == AudioCodec.PCM) {
                "Opus could not be initialized on this device; this session is using PCM16."
            } else {
                null
            }
            StreamingState.update { it.copy(activeCodec = activeCodec, codecNotice = codecNotice) }

            val encryptor = PacketCrypto.Encryptor(
                key = PacketCrypto.deriveKey(config.pairingKey),
                sessionId = streamSessionId,
                sampleRate = SAMPLE_RATE,
                pcmBytes = pcmBytes.size,
                codec = activeCodec,
            )
            var sequence = 0
            var uiTick = 0
            var framesConsumed = 0L
            var readStalls = 0
            var overruns = 0
            val senderTelemetry = SenderTelemetry()

            // Link state. `streaming` false means RECONNECTING: still capturing, still
            // transmitting, no longer being confirmed. Every one of these is a local of this
            // function, which is what structurally guarantees a reconnect can never restart the
            // sequence — recovery never leaves this frame, and the only way to reach a fresh
            // `sequence = 0` is to leave it and build a new encryptor with a new session id.
            //
            // All liveness timestamps use the monotonic clock. Wall-clock time can jump
            // backwards (NTP correction), which used to make statistics look perpetually fresh
            // and the link never lost; elapsedRealtime only moves forward.
            val streamStartedAt = SystemClock.elapsedRealtime()
            var streaming = true
            var reconnectStartedAt = 0L
            var reconnects = 0
            var targetHost = config.host
            var targetPort = config.port
            var lastWifiPolicyCheck = streamStartedAt
            var lastCaptureCheck = streamStartedAt
            var micSilenced = false

            coroutineContext.ensureActive()

            StreamingState.update {
                it.copy(status = StreamStatus.STREAMING, error = null)
            }

            // ---- the send side, on its own coroutine -------------------------------------
            //
            // The capture loop must never block on the network. A stalled socket.send() used to
            // stall the AudioRecord read loop, and any stall longer than the 40 ms hardware
            // buffer silently dropped samples with no error. The sender owns the socket, the
            // queue decouples them, and DROP_OLDEST bounds latency: when the network cannot
            // keep up, the freshest packets win and the backlog can never grow without limit.
            val queue = Channel<ByteArray>(
                capacity = SEND_QUEUE_PACKETS,
                onBufferOverflow = BufferOverflow.DROP_OLDEST,
                // Every packet the queue evicts (or that is still queued at shutdown) is
                // reported here, so the dropped counter is exact. Written on the capture
                // thread only, so a plain @Volatile field is sufficient.
                onUndeliveredElement = { senderTelemetry.dropped += 1 },
            )
            sendQueue = queue
            val sendTarget = SendTarget(address, config.port)
            senderJob = scope.launch(Dispatchers.IO) {
                val senderDatagram = DatagramPacket(ByteArray(0), 0, address, config.port)
                // Packet pacing: enforce even 10 ms inter-packet spacing to prevent
                // bursty transmission that overwhelms the receiver's jitter buffer.
                // Without pacing the sender fires as fast as the queue delivers, which
                // produces bursts of back-to-back datagrams followed by silence.
                var nextSendTime = SystemClock.elapsedRealtime()
                var lastNetworkCheck = 0L
                while (currentCoroutineContext().isActive) {
                    val packet = queue.receiveCatching().getOrNull() ?: break
                    // Sleep in small increments until the next pacing slot arrives.
                    var now = SystemClock.elapsedRealtime()
                    if (now - lastNetworkCheck >= NETWORK_RECHECK_MS) {
                        lastNetworkCheck = now
                        val network = ControlChannel.lanNetwork(this@MicStreamingService)
                        val refreshed = runCatching { audioSocket.updateNetwork(network, ::openAudioSocket) }
                        if (refreshed.isSuccess) ControlChannel.refreshNetwork(this@MicStreamingService, runToken, this@MicStreamingService, network)
                    }
                    while (now < nextSendTime && coroutineContext.isActive) {
                        Thread.sleep(min(5L, nextSendTime - now))
                        now = SystemClock.elapsedRealtime()
                    }
                    // If we fell more than one interval behind (queue was drained or
                    // a long stall cleared), reset the timeline to avoid a catch-up burst.
                    if (now > nextSendTime + PACING_INTERVAL_MS) {
                        nextSendTime = now
                    }
                    nextSendTime += PACING_INTERVAL_MS

                    senderDatagram.setData(packet, 0, packet.size)
                    senderDatagram.socketAddress = sendTarget.endpoint
                    val sendStarted = SystemClock.elapsedRealtime()
                    senderTelemetry.send {
                        val activeSocket = audioSocket.current() ?: throw java.io.IOException("Audio socket unavailable")
                        activeSocket.send(senderDatagram)
                    }
                    val sendMs = (SystemClock.elapsedRealtime() - sendStarted).toInt()
                    if (sendMs > senderTelemetry.maxSendMs) senderTelemetry.maxSendMs = sendMs
                    if (sendMs >= SEND_STALL_THRESHOLD_MS) senderTelemetry.stalls += 1
                }
            }

            while (coroutineContext.isActive) {
                val readStartedAt = SystemClock.elapsedRealtime()
                var samplesRead = 0
                while (samplesRead < samples.size && coroutineContext.isActive) {
                    val read = recorder.read(
                        samples,
                        samplesRead,
                        samples.size - samplesRead,
                        AudioRecord.READ_BLOCKING,
                    )

                    if (!coroutineContext.isActive) break
                    when {
                        read > 0 -> samplesRead += read
                        read == 0 -> continue
                        else -> error(audioReadError(read))
                    }
                }
                if (!coroutineContext.isActive) break
                if (samplesRead != samples.size) continue

                framesConsumed += samplesRead
                val readMs = SystemClock.elapsedRealtime() - readStartedAt
                if (readMs >= READ_STALL_THRESHOLD_MS) readStalls += 1

                uiTick += 1
                val updateUi = uiTick >= UI_UPDATE_EVERY_PACKETS
                var sumSquares = 0.0
                PcmInputGain.applyInPlace(samples, samplesRead, config.gain)

                for (index in samples.indices) {
                    val scaled = samples[index].toInt()

                    pcmBytes[index * 2] = (scaled and 0xff).toByte()
                    pcmBytes[index * 2 + 1] = ((scaled ushr 8) and 0xff).toByte()
                    if (updateUi) {
                        sumSquares += scaled.toDouble() * scaled.toDouble()
                    }
                }

                if (sequence == -1) {
                    error(getString(R.string.error_sequence_exhausted))
                }

                // Encode with Opus if the encoder is active; otherwise send raw PCM.
                val payloadBytes: ByteArray = if (activeCodec == AudioCodec.OPUS && opusEncoder != null) {
                    opusEncoder.encode(samples, samplesRead)
                        ?: error(getString(R.string.error_opus_encoding))
                } else {
                    pcmBytes
                }

                val packetBytes = encryptor.encrypt(sequence, payloadBytes)
                // The encryptor reuses its internal packet buffer on the next call, so the
                // queued copy is what makes an asynchronous send safe. One kilobyte per packet
                // is nothing against the queue's 100-packet-per-second throughput.
                queue.trySend(packetBytes.copyOf())
                sequence += 1

                if (updateUi) {
                    uiTick = 0
                    val now = SystemClock.elapsedRealtime()
                    // Android supplies silence during handoff. Keep packet timing and session intact.
                    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q && now - lastCaptureCheck >= 500L) {
                        lastCaptureCheck = now
                        micSilenced = recorder.activeRecordingConfiguration?.isClientSilenced == true
                    }
                    val rms = sqrt(sumSquares / samples.size) / Short.MAX_VALUE
                    val visualLevel = (rms * 4.0).toFloat().coerceIn(0f, 1f)
                    StreamingState.update {
                        it.copy(
                            micSilenced = micSilenced,
                            level = visualLevel,
                            packetsSent = senderTelemetry.sent,
                            sendFailures = senderTelemetry.failures,
                            packetsDropped = senderTelemetry.dropped,
                            readStalls = readStalls,
                            overruns = overruns,
                            sendStallCount = senderTelemetry.stalls,
                            maxSendMillis = senderTelemetry.maxSendMs,
                        )
                    }

                    // An AudioRecord overrun never surfaces as an error code — the hardware
                    // simply drops samples. Comparing the recorder's own frame counter against
                    // what this loop has consumed turns the silent overrun into a number on the
                    // diagnostics screen.
                    val timestamp = AudioTimestamp()
                    if (recorder.getTimestamp(timestamp, AudioTimestamp.TIMEBASE_MONOTONIC) ==
                        AudioRecord.SUCCESS
                    ) {
                        val unconsumed = timestamp.framePosition - framesConsumed
                        val bufferFrames = audioBufferBytes / Short.SIZE_BYTES
                        if (unconsumed > bufferFrames + samplesPerPacket) overruns += 1
                    }

                    // The Wi-Fi lock policy is fed by the live network, so it is re-evaluated
                    // on a slow cadence: a roam across a band boundary should switch modes, and
                    // sustained receiver-side loss should back the sender off LOW_LATENCY.
                    if (now - lastWifiPolicyCheck >= WIFI_POLICY_RECHECK_MS) {
                        lastWifiPolicyCheck = now
                        revalidateWifiLock()
                    }

                    // Ten packets, so a hundred milliseconds. Fast enough that a two-second
                    // statistics timeout is noticed promptly, slow enough that the clock read
                    // and the flow read stay off the ninety percent of iterations that do
                    // nothing but capture and send.
                    when (
                        ReconnectPolicy.evaluateDelivery(
                            streaming = streaming,
                            nowMillis = now,
                            streamStartedAtMillis = streamStartedAt,
                            lastProgressAtMillis = ControlChannel.lastAudioProgressAtMillis.value,
                            lastStatsAtMillis = ControlChannel.lastStatsAtMillis.value,
                            reconnectStartedAtMillis = reconnectStartedAt,
                        )
                    ) {
                        LinkAction.CONTINUE -> Unit

                        LinkAction.ENTER_RECONNECTING -> {
                            streaming = false
                            reconnectStartedAt = now

                            // A lost link usually means the network changed; re-check the lock
                            // policy against whatever the radio is doing now.
                            revalidateWifiLock()

                            // Probing is suppressed during capture to keep broadcast traffic off
                            // the hot path, and that suppression is precisely why the app could
                            // never heal itself. Turn it back on: a receiver that restarted or
                            // moved cannot be found any other way. Use the active endpoint;
                            // a previous recovery may already have changed its port.
                            ControlChannel.startStream(this@MicStreamingService, runToken, this@MicStreamingService, config.pairingKey,
                                targetPort, probe = true, host = targetHost, allowFallback = allowFallback)
                            sendCurrentDspOwnership(config, runToken)
                            StreamingState.update {
                                it.copy(status = StreamStatus.RECONNECTING, reconnectingSinceMillis = now)
                            }
                        }

                        LinkAction.RESUME_STREAMING -> {
                            streaming = true
                            sendCurrentDspOwnership(config, runToken)
                            reconnects += 1
                            reconnectStartedAt = 0L
                            ControlChannel.stopStreamProbing(this@MicStreamingService, runToken)
                            StreamingState.update {
                                it.copy(
                                    status = StreamStatus.STREAMING,
                                    error = null,
                                    reconnects = reconnects,
                                    reconnectingSinceMillis = 0L,
                                )
                            }
                        }

                        LinkAction.GIVE_UP -> error(
                            getString(R.string.error_no_reply_seconds, ReconnectPolicy.GIVE_UP_AFTER_MS / 1_000),
                        )
                    }

                    if (!streaming) {
                        val found = ControlChannel.peer.value as? PeerState.Found
                        if (found != null && found.keyMatches && found.audioProtocolMatches &&
                            ReconnectPolicy.isDifferentTarget(
                                targetHost,
                                targetPort,
                                found.address,
                                found.audioPort,
                            )
                        ) {
                            val resolved = runCatching {
                                InetAddress.getAllByName(found.address)
                                    .firstOrNull { it is Inet4Address }
                            }.getOrNull()

                            if (resolved != null) {
                                targetHost = found.address
                                targetPort = found.audioPort
                                // Move control/liveness ownership together with the audio target.
                                ControlChannel.startStream(this@MicStreamingService, runToken, this@MicStreamingService, config.pairingKey,
                                    targetPort, probe = true, host = targetHost, allowFallback = allowFallback)
                                sendCurrentDspOwnership(config, runToken)
                                sendTarget.endpoint = java.net.InetSocketAddress(resolved, targetPort)
                                redirectTo(config.copy(host = targetHost, port = targetPort), found.hostName)
                            }
                        }
                    }
                }
            }
        } catch (cancelled: CancellationException) {
            throw cancelled
        } catch (error: Exception) {
            terminalError = error.message ?: error.javaClass.simpleName
        } finally {
            opusEncoder?.release()
            if (activeAudioRecord === audioRecord) activeAudioRecord = null
            senderJob?.cancel()
            sendQueue?.close()
            runCatching { audioRecord?.stop() }
            runCatching { audioRecord?.release() }
            runCatching { socket?.close() }
            releaseWakeLock()
            if (!destroying) {
                terminalError?.let { message ->
                    StreamingState.update {
                        it.copy(
                            status = StreamStatus.ERROR,
                            level = 0f,
                            error = message,
                        )
                    }
                }
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
        }
    }

    private fun sendCurrentDspOwnership(config: MicConfig, runToken: Any) {
        // ControlChannel resolves the service-owned endpoint; updating start() first makes this
        // safe for background recovery as well as initial capture and redirect.
        val dsp = if (config.captureMode == CaptureMode.CUSTOM) AppPrefs.loadDsp(this) else null
        ControlChannel.sendStreamDsp(this, runToken, dsp)
    }

    // runStream() verifies RECORD_AUDIO before reaching here; the annotation carries that
    // contract to callers so lint can prove the AudioRecord.Builder call is guarded.
    @RequiresPermission(Manifest.permission.RECORD_AUDIO)
    private fun createStartedAudioRecord(
        mode: CaptureMode,
        format: AudioFormat,
        bufferSizeBytes: Int,
    ): AudioRecord {
        var lastFailure: Exception? = null
        for (source in audioSourceCandidates(mode)) {
            var candidate: AudioRecord? = null
            var keepCandidate = false
            try {
                candidate = AudioRecord.Builder()
                    .setAudioSource(source)
                    .apply {
                        // Voice processing defaults to private capture, outranking foreground apps.
                        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R &&
                            source == MediaRecorder.AudioSource.VOICE_COMMUNICATION
                        ) setPrivacySensitive(false)
                    }
                    .setAudioFormat(format)
                    .setBufferSizeInBytes(bufferSizeBytes)
                    .build()

                if (candidate.state != AudioRecord.STATE_INITIALIZED) {
                    lastFailure = IllegalStateException(getString(R.string.error_source_initialize, audioSourceName(source)))
                    continue
                }

                candidate.startRecording()
                if (candidate.recordingState == AudioRecord.RECORDSTATE_RECORDING) {
                    keepCandidate = true
                    StreamingState.update { it.copy(captureSource = audioSourceName(source)) }
                    return candidate
                }
                lastFailure = IllegalStateException(getString(R.string.error_source_start, audioSourceName(source)))
            } catch (error: Exception) {
                lastFailure = error
            } finally {
                if (!keepCandidate) {
                    runCatching { candidate?.stop() }
                    runCatching { candidate?.release() }
                }
            }
        }

        throw IllegalStateException(
            getString(R.string.error_capture_start),
            lastFailure,
        )
    }

    private fun audioSourceName(source: Int): String = when (source) {
        MediaRecorder.AudioSource.UNPROCESSED -> getString(R.string.audio_source_unprocessed)
        MediaRecorder.AudioSource.VOICE_COMMUNICATION -> getString(R.string.audio_source_voice_communication)
        MediaRecorder.AudioSource.VOICE_RECOGNITION -> getString(R.string.audio_source_voice_recognition)
        MediaRecorder.AudioSource.MIC -> getString(R.string.audio_source_mic)
        else -> getString(R.string.audio_source_other, source)
    }

    private fun audioSourceCandidates(mode: CaptureMode): List<Int> {
        val candidates = mutableListOf<Int>()
        // Android 10 supports automatic handoff but has no privacy override.
        if (mode == CaptureMode.VOICE && Build.VERSION.SDK_INT != Build.VERSION_CODES.Q) {
            candidates += MediaRecorder.AudioSource.VOICE_COMMUNICATION
        } else if (mode != CaptureMode.VOICE && Build.VERSION.SDK_INT >= Build.VERSION_CODES.N) {
            val audioManager = getSystemService(AudioManager::class.java)
            val supportsUnprocessed = audioManager
                ?.getProperty(AudioManager.PROPERTY_SUPPORT_AUDIO_SOURCE_UNPROCESSED)
                ?.toBooleanStrictOrNull() == true
            if (supportsUnprocessed) candidates += MediaRecorder.AudioSource.UNPROCESSED
        }

        candidates += MediaRecorder.AudioSource.VOICE_RECOGNITION
        candidates += MediaRecorder.AudioSource.MIC
        return candidates.distinct()
    }

    /**
     * Points the live stream at a receiver that discovery has just found somewhere other than
     * where audio is currently being sent.
     *
     * Only the destination moves. The microphone, the socket, the cipher and the packet sequence
     * are all untouched, which is the entire reason reconnect is safe: the AES-GCM nonce is the
     * session id followed by the sequence, so anything that restarted the sequence inside a
     * session would reuse a (key, nonce) pair. Redirecting a datagram cannot.
     */
    private fun redirectTo(config: MicConfig, discoveredName: String) {
        peerName = discoveredName
        val destination = describeDestination(config)
        StreamingState.update { it.copy(destination = destination) }

        runCatching {
            getSystemService(NotificationManager::class.java)
                ?.notify(NOTIFICATION_ID, createNotification(config))
        }
    }

    /**
     * Prefers the receiver's own machine name over a bare address: "SPICE-PC-2023" tells you at
     * a glance which machine has your microphone, an IP address does not.
     */
    private fun describeDestination(config: MicConfig): String = if (peerName.isNotBlank()) {
        "$peerName (${config.host})"
    } else {
        "${config.host}:${config.port}"
    }

    private fun stopStreaming() {
        streamJob?.cancel()
        stopActiveAudioRecord()
        stopSelf()
    }

    private fun stopActiveAudioRecord() {
        runCatching { activeAudioRecord?.stop() }
    }

    private fun audioReadError(code: Int): String = when (code) {
        AudioRecord.ERROR_DEAD_OBJECT -> getString(R.string.error_audio_dead_object)
        AudioRecord.ERROR_INVALID_OPERATION -> getString(R.string.error_audio_invalid_operation)
        AudioRecord.ERROR_BAD_VALUE -> getString(R.string.error_audio_bad_value)
        AudioRecord.ERROR -> getString(R.string.error_audio_unspecified)
        else -> getString(R.string.error_audio_read_code, code)
    }

    private fun validate(config: MicConfig): String? = config.validateConnection()

    private fun createNotification(config: MicConfig): Notification {
        val openAppIntent = PendingIntent.getActivity(
            this,
            0,
            Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val stopIntent = PendingIntent.getService(
            this,
            1,
            Intent(this, MicStreamingService::class.java).setAction(ACTION_STOP),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

        val destination = describeDestination(config)

        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setSmallIcon(R.drawable.ic_stat_mic)
            .setContentTitle("PocketMic → $destination")
            .setContentText(getString(R.string.notification_streaming, destination))
            .setContentIntent(openAppIntent)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .addAction(R.drawable.ic_stat_mic, getString(R.string.notification_stop), stopIntent)
            .build()
    }

    private fun createNotificationChannel() {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.O) return
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_ID,
                getString(R.string.notification_channel_name),
                NotificationManager.IMPORTANCE_LOW,
            ).apply {
                description = getString(R.string.notification_channel_description)
            },
        )
    }

    private fun acquireWakeLock() {
        if (wakeLock?.isHeld != true) {
            wakeLock = getSystemService(PowerManager::class.java)
                .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "$packageName:stream")
                .apply {
                    setReferenceCounted(false)
                    acquire()
                }
        }
        acquireWifiLock()
    }

    /**
     * A partial wake lock keeps the CPU running but leaves the Wi-Fi radio free to enter
     * power save, which delivers packets in clumps instead of pacing them. Measured without
     * this lock: median interarrival 0 ms (bursts) with gaps up to 250 ms, against a 10 ms
     * ideal. The lock mode is a policy choice fed by the live network rather than a constant:
     * LOW_LATENCY additionally disables aggregation-induced delay where supported, which helps
     * pacing on a clean 5 GHz link but trades per-packet airtime contention on a crowded or
     * weak one, so it is only preferred where measurements say it wins.
     */
    private fun acquireWifiLock() {
        if (wifiLock?.isHeld == true) return
        val wifiManager = getSystemService(WifiManager::class.java) ?: run {
            publishWifiState(acquired = null)
            return
        }

        val mode = desiredWifiLockMode()
        val acquired = runCatching {
            wifiManager.createWifiLock(mode, "$packageName:stream").apply {
                setReferenceCounted(false)
                acquire()
            }
        }.onFailure { error ->
            Log.w(TAG, "Wi-Fi lock acquisition failed (${error.message}); continuing without it.")
        }.getOrNull()

        wifiLock = acquired
        wifiLockModeHeld = mode
        publishWifiState(acquired)
    }

    /**
     * Re-checks the lock against the current network and mode-change policy, releasing and
     * re-acquiring when the desired mode has changed (a WifiLock's mode is fixed at creation).
     * Called on a ten-second cadence and whenever the link enters RECONNECTING.
     */
    private fun revalidateWifiLock() {
        val current = wifiLock
        if (current?.isHeld != true) {
            acquireWifiLock()
            return
        }
        if (desiredWifiLockMode() == wifiLockModeHeld) return

        releaseWifiLock()
        acquireWifiLock()
    }

    /**
     * Which lock mode the current network warrants.
     *
     * Historical policy rationale: docs/archive/0.1.x/ROADMAP.md.
     * These provisional thresholds do not establish a current physical A/B measurement:
     * LOW_LATENCY fixed clumping and improved p99 on the owner's clean 5 GHz link but left the
     * tail unchanged, and on a weak or crowded radio its aggregation-free per-packet
     * contention is the wrong trade. The band/RSSI rule and the loss gate below encode that;
     * both are policy, not protocol, and should be re-measured on the owner's network.
     */
    @Suppress("DEPRECATION")
    private fun desiredWifiLockMode(): Int {
        // When the screen is off, LOW_LATENCY's aggregation-free per-packet contention
        // is wasteful (no visual feedback, no real-time monitoring) and may drain the
        // battery faster. Fall back to HIGH_PERF which still keeps the radio active but
        // allows normal aggregation, saving power without losing the wake lock benefit.
        if (!screenOn) return WifiManager.WIFI_MODE_FULL_HIGH_PERF

        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.Q) {
            return WifiManager.WIFI_MODE_FULL_HIGH_PERF
        }
        val wifiManager = getSystemService(WifiManager::class.java)
            ?: return WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        val info = runCatching { wifiManager.connectionInfo }.getOrNull()
            ?: return WifiManager.WIFI_MODE_FULL_LOW_LATENCY

        // Receiver statistics are cumulative since the run started, so a cumulative loss rate
        // above 2 % means the link is genuinely losing packets, not one jitter blip.
        val stats = ControlChannel.stats.value
        val sustainedLoss = stats != null && stats.packets > 0 &&
            stats.lost.toDouble() / stats.packets > 0.02

        val fiveGhz = info.frequency >= 4_900
        val strongRssi = info.rssi >= -75
        return if (fiveGhz && strongRssi && !sustainedLoss) {
            WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        } else {
            WifiManager.WIFI_MODE_FULL_HIGH_PERF
        }
    }

    /** Publishes the lock mode plus the live band/RSSI so diagnostics can explain the choice. */
    @Suppress("DEPRECATION")
    private fun publishWifiState(acquired: WifiManager.WifiLock?) {
        val info = runCatching { getSystemService(WifiManager::class.java)?.connectionInfo }.getOrNull()
        val band = when {
            info == null || info.frequency <= 0 -> "unknown"
            info.frequency >= 5_925 -> "6 GHz"
            info.frequency >= 4_900 -> "5 GHz"
            else -> "2.4 GHz"
        }
        StreamingState.update {
            it.copy(
                wifiLockMode = when {
                    acquired?.isHeld != true -> WifiLockMode.UNAVAILABLE
                    wifiLockModeHeld == WifiManager.WIFI_MODE_FULL_LOW_LATENCY -> WifiLockMode.LOW_LATENCY
                    else -> WifiLockMode.HIGH_PERFORMANCE
                },
                wifiBand = band,
                wifiRssi = info?.rssi ?: 0,
            )
        }
    }

    private fun releaseWifiLock() {
        runCatching {
            wifiLock?.let { lock ->
                if (lock.isHeld) lock.release()
            }
        }
        wifiLock = null
        wifiLockModeHeld = 0
    }

    private fun releaseWakeLock() {
        releaseWifiLock()
        wakeLock?.let { lock ->
            if (lock.isHeld) lock.release()
        }
        wakeLock = null
    }

    /**
     * Listens for screen on/off to drive Wi-Fi lock policy: when the screen is off the stream
     * continues, but LOW_LATENCY is downgraded to HIGH_PERF to avoid unnecessary airtime
     * contention. The 10-second revalidation cadence also picks this up, but the receiver
     * makes the transition immediate so the mode switch is not delayed by a stale timer.
     */
    private fun registerScreenReceiver() {
        if (screenReceiver != null) return
        val filter = IntentFilter().apply {
            addAction(Intent.ACTION_SCREEN_OFF)
            addAction(Intent.ACTION_SCREEN_ON)
        }
        screenReceiver = object : BroadcastReceiver() {
            override fun onReceive(context: Context, intent: Intent) {
                when (intent.action) {
                    Intent.ACTION_SCREEN_OFF -> {
                        screenOn = false
                        revalidateWifiLock()
                    }
                    Intent.ACTION_SCREEN_ON -> {
                        screenOn = true
                        revalidateWifiLock()
                    }
                }
            }
        }
        @Suppress("DEPRECATION")
        registerReceiver(screenReceiver, filter)
    }

    private fun unregisterScreenReceiver() {
        screenReceiver?.let { receiver ->
            runCatching { unregisterReceiver(receiver) }
        }
        screenReceiver = null
        screenOn = true
    }

    companion object {
        const val TAG = "PocketMic"

        const val ACTION_START = "com.canopydigital.pocketmic.START"
        const val ACTION_STOP = "com.canopydigital.pocketmic.STOP"
        const val EXTRA_HOST = "host"
        const val EXTRA_PORT = "port"
        const val EXTRA_KEY = "key"
        const val EXTRA_MODE = "mode"
        const val EXTRA_GAIN = "gain"
        const val EXTRA_PEER_NAME = "peer_name"
        const val EXTRA_CODEC = "codec"

        private const val SAMPLE_RATE = 48_000
        private const val PACKETS_PER_SECOND = 100
        private const val UI_UPDATE_EVERY_PACKETS = 10

        /** Four 10 ms packets gives the recorder room to survive short scheduler stalls. */
        private const val MIN_BUFFER_PACKET_MULTIPLIER = 4

        private const val UDP_SEND_BUFFER_BYTES = 256 * 1024

        /**
         * Minimum spacing between UDP sends, matching the 10 ms packet interval
         * (48 kHz / 100 packets-per-second = 480 samples = 10 ms). Keeps the
         * transmission even rather than bursty, which is what the receiver's jitter
         * buffer is sized for.
         */
        private const val PACING_INTERVAL_MS = 10L

        /**
         * How many packets the send queue may hold before the oldest is dropped. Eight packets
         * is 80 ms of audio: enough to absorb a send() spike without ever growing into a
         * latency problem, because the queue bounds latency by construction.
         */
        private const val SEND_QUEUE_PACKETS = 8

        /** A socket.send() slower than this counts as a send stall, for diagnostics. */
        private const val SEND_STALL_THRESHOLD_MS = 25L

        /** A read-loop iteration slower than this counts as a read stall, for diagnostics. */
        private const val READ_STALL_THRESHOLD_MS = 30L

        /** Target Opus bitrate in bits per second. 48 kbit/s is the sweet spot for
         *  48 kHz mono VOIP: transparent quality with Opus, well under 150 bytes per frame. */
        private const val OPUS_BITRATE = 48_000

        /** How often the Wi-Fi lock policy is re-evaluated against the live network. */
        private const val WIFI_POLICY_RECHECK_MS = 10_000L
        private const val NETWORK_RECHECK_MS = 1_000L

        private const val CHANNEL_ID = "mic_stream"
        private const val NOTIFICATION_ID = 10001
        private val secureRandom = SecureRandom()
    }
}

/**
 * Counters the send coroutine publishes for the UI tick to read. Separate object rather than
 * plain locals because the sender runs on its own coroutine; every field is written by exactly
 * one thread and read at 10 Hz, so @Volatile is all the synchronisation these need.
 */
internal class SenderTelemetry {
    @Volatile
    var sent = 0L
        private set

    @Volatile
    var failures = 0L
        private set

    // A local UDP send can succeed even when no receiver is listening. Only stats prove delivery.
    fun send(write: () -> Unit) {
        try {
            write()
            sent++
        } catch (_: java.io.IOException) {
            failures++
        } catch (_: SecurityException) {
            failures++
        }
    }

    @Volatile
    var dropped = 0L

    @Volatile
    var stalls = 0

    @Volatile
    var maxSendMs = 0
}

/**
 * The packet's destination, read by the send coroutine on every packet. Local to one stream so
 * a discovery redirect can repoint the sender without touching the socket; @Volatile because
 * the redirect happens on the capture coroutine.
 */
private class SendTarget(address: InetAddress, port: Int) {
    // One volatile reference prevents the sender observing a new host with the previous port.
    @Volatile var endpoint = java.net.InetSocketAddress(address, port)
}
