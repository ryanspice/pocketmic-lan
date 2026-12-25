package com.canopydigital.pocketmic

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.os.SystemClock
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.detectDragGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.consumeWindowInsets
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.relocation.BringIntoViewRequester
import androidx.compose.foundation.relocation.bringIntoViewRequester
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Card
import androidx.compose.material3.CardDefaults
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.ExtendedFloatingActionButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Surface
import androidx.compose.material3.Slider
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.unit.dp
import androidx.compose.material3.AlertDialog
import androidx.core.content.ContextCompat
import androidx.lifecycle.ViewModel
import androidx.lifecycle.ViewModelProvider
import kotlinx.coroutines.delay
import kotlin.math.roundToInt

class MainActivity : ComponentActivity() {
    private var incomingPairing by mutableStateOf<QrPairingData?>(null)
    private var uiStarted by mutableStateOf(false)

    override fun onStart() {
        super.onStart()
        ControlChannel.acquireUi(this)
        uiStarted = true
    }

    override fun onStop() {
        uiStarted = false
        ControlChannel.releaseUi(this)
        super.onStop()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        incomingPairing = intent.dataString?.let(::parseQrPairingData)
        val startState = ViewModelProvider(this)[MicStartState::class.java]
        setContent {
            PocketMicTheme {
                PocketMicScreen(startState, incomingPairing, this@MainActivity, uiStarted) {
                    incomingPairing = null
                    intent.data = null
                }
            }
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        incomingPairing = intent.dataString?.let(::parseQrPairingData)
    }
}

// Warm paper + gold, matching the web design system (web/styles.css): dark slate-grey becomes
// a warm near-black, and the accent is the same gold rgba(184,138,59) the web surface uses.
internal val Background = Color(0xFF171411)
internal val Surface = Color(0xFF1F1B16)
internal val SurfaceRaised = Color(0xFF27211C)
internal val Accent = Color(0xFFD4A95C)
internal val Danger = Color(0xFFFF756B)
internal val Caution = Color(0xFFFFC46B)
internal val TextPrimary = Color(0xFFE9E1D4)
internal val TextMuted = Color(0xFFA79E8D)

/** Debounce for pushing DSP slider changes to the receiver, so dragging does not flood UDP. */
private const val DSP_PUSH_DEBOUNCE_MS = 120L

/** How often the "is the PC confirming delivery" indicator is re-derived. */
private const val LINK_ALIVE_POLL_MS = 500L

/** Input cap for the pairing key field. */
private const val PAIRING_KEY_MAX_CHARS = 64

/** Input cap for the port field: 65,535 is five digits. */
private const val PORT_INPUT_MAX_DIGITS = 5

@Composable
private fun PocketMicTheme(content: @Composable () -> Unit) {
    MaterialTheme(
        colorScheme = darkColorScheme(
            primary = Accent,
            onPrimary = Color(0xFF221A08),
            background = Background,
            onBackground = TextPrimary,
            surface = Surface,
            onSurface = TextPrimary,
            error = Danger,
        ),
        content = content,
    )
}

private enum class InvalidConnectionField { HOST, PORT, KEY }

// Keep key material in memory across rotation. Process death cancels any unconfirmed start.
internal class MicStartState : ViewModel() {
    class Request(val config: MicConfig, val peerName: String)

    var editedKey by mutableStateOf<String?>(null)
    var pending by mutableStateOf<Request?>(null)
        private set

    fun prompt(config: MicConfig, peerName: String) {
        pending = Request(config, peerName)
    }

    fun cancel() {
        pending = null
    }

    fun confirm(start: (MicConfig, String) -> Unit) {
        val request = pending ?: return
        pending = null
        start(request.config, request.peerName)
    }
}

@Composable
private fun PocketMicScreen(startState: MicStartState, incomingPairing: QrPairingData? = null, owner: Any, uiStarted: Boolean, onPairingLinkHandled: () -> Unit = {}) {
    val context = LocalContext.current
    val initial = remember { AppPrefs.load(context) }
    val initialUi = remember { AppPrefs.loadUi(context) }
    val snapshot by StreamingState.state.collectAsState()
    val peer by ControlChannel.peer.collectAsState()
    val receivers by ControlChannel.receivers.collectAsState()
    val stats by ControlChannel.stats.collectAsState()
    val lastProgressAt by ControlChannel.lastAudioProgressAtMillis.collectAsState()
    val lastStatsAt by ControlChannel.lastStatsAtMillis.collectAsState()
    val idleAllowed by ControlChannel.idleAllowed.collectAsState()

    var host by rememberSaveable { mutableStateOf(initial.host) }
    var portText by rememberSaveable { mutableStateOf(initial.port.toString()) }
    val pairingKey = startState.editedKey ?: initial.pairingKey
    var captureModeWire by rememberSaveable { mutableStateOf(initial.captureMode.wireValue) }
    var gain by rememberSaveable { mutableStateOf(initial.gain) }
    var codecWire by rememberSaveable { mutableStateOf(initial.codec.wireValue) }
    var autoConnect by rememberSaveable { mutableStateOf(initialUi.autoConnect) }
    var validationError by rememberSaveable { mutableStateOf<String?>(null) }
    var invalidField by remember { mutableStateOf<InvalidConnectionField?>(null) }
    var showInfo by rememberSaveable { mutableStateOf(false) }
    var showDiagnostics by rememberSaveable { mutableStateOf(false) }
    var showQrScanner by rememberSaveable { mutableStateOf(false) }
    var dsp by remember { mutableStateOf(AppPrefs.loadDsp(context)) }

    val captureMode = CaptureMode.fromWireValue(captureModeWire)
    val codec = AudioCodec.fromWireValue(codecWire)
    val isActive = snapshot.status == StreamStatus.CONNECTING ||
        snapshot.status == StreamStatus.STREAMING ||
        snapshot.status == StreamStatus.RECONNECTING
    val port = portText.toIntOrNull()
        ?.takeIf { it in MIN_PORT..MAX_PORT }
        ?: DEFAULT_PORT

    fun applyPairing(data: QrPairingData) {
        host = data.host
        portText = data.port.toString()
        startState.editedKey = data.pairingKey
        autoConnect = false
        AppPrefs.saveAutoConnect(context, false)
        showQrScanner = false
        validationError = null
        invalidField = null
        AppPrefs.save(context, MicConfig(data.host, data.port, data.pairingKey, captureMode, gain, codec))
    }

    if (!isActive && incomingPairing != null) {
        // Links can originate in any browser or app. Persist a new destination only after consent.
        AlertDialog(
            onDismissRequest = onPairingLinkHandled,
            title = { Text(stringResource(R.string.pairing_link_title)) },
            text = { Text(stringResource(R.string.pairing_link_message, incomingPairing.host, incomingPairing.port)) },
            confirmButton = {
                TextButton(onClick = {
                    applyPairing(incomingPairing)
                    onPairingLinkHandled()
                }) { Text(stringResource(R.string.pairing_link_confirm)) }
            },
            dismissButton = {
                TextButton(onClick = onPairingLinkHandled) { Text(stringResource(R.string.pairing_link_cancel)) }
            },
        )
    }

    // Probe while idle, and again while reconnecting. During healthy capture the receiver's own
    // statistics feed answers everything a probe would, so broadcasting then is pure radio cost
    // on the hot path — but once that feed stops, probing is the only way back, which is exactly
    // why suppressing it unconditionally left the app unable to heal itself.
    //
    // MicStreamingService owns probing during capture, including with this activity destroyed.
    DisposableEffect(pairingKey, port, host, autoConnect, isActive, uiStarted, idleAllowed) {
        // The service owns the active endpoint, including any rediscovered port. An activity
        // recomposition must not put its old form values back over a recovered connection.
        if (uiStarted && idleAllowed && !isActive) ControlChannel.startIdle(owner, context, pairingKey, port, host, autoConnect)
        onDispose { }
    }

    // Auto-fill from a fresh, authenticated discovery result. Starting capture stays manual.
    // A receiver whose protocol this app cannot speak is not adopted: pointing at it silently
    // would produce a stream it rejects every packet of.
    LaunchedEffect(peer, autoConnect) {
        val found = peer as? PeerState.Found ?: return@LaunchedEffect
        val fresh = found.discoveredAtMillis > 0L &&
            SystemClock.elapsedRealtime() - found.discoveredAtMillis < ControlChannel.FOUND_TTL_MS
        if (autoConnect && fresh && found.keyMatches && found.audioProtocolMatches &&
            !isActive && (host != found.address || port != found.audioPort)
        ) {
            host = found.address
            portText = found.audioPort.toString()
            AppPrefs.save(
                context,
                MicConfig(found.address, found.audioPort, pairingKey, captureMode, gain, codec),
            )
        }
    }

    // Push slider changes to the receiver, debounced so dragging does not flood the channel.
    val dspPeer = (peer as? PeerState.Found)?.let { "${it.address}:${it.audioPort}:${it.keyMatches}" }
    LaunchedEffect(dsp, captureMode, dspPeer) {
        delay(DSP_PUSH_DEBOUNCE_MS)
        if (captureMode == CaptureMode.CUSTOM) {
            AppPrefs.saveDsp(context, dsp)
            ControlChannel.sendConfig(dsp)
        } else {
            ControlChannel.releaseDsp()
        }
    }

    var linkAlive by remember { mutableStateOf(false) }
    var nowMillis by remember { mutableLongStateOf(SystemClock.elapsedRealtime()) }
    LaunchedEffect(isActive) {
        while (isActive) {
            nowMillis = SystemClock.elapsedRealtime()
            // Monotonic clock: liveness must not be fooled by a wall-clock jump backwards.
            linkAlive = lastProgressAt > 0L && nowMillis - lastProgressAt < ReconnectPolicy.DELIVERY_TIMEOUT_MS &&
                lastStatsAt > 0L && nowMillis - lastStatsAt < ControlChannel.STATS_TIMEOUT_MS
            delay(LINK_ALIVE_POLL_MS)
        }
        linkAlive = false
    }

    val permissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestMultiplePermissions(),
    ) { grants ->
        val granted = grants[Manifest.permission.RECORD_AUDIO] == true ||
            ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
            PackageManager.PERMISSION_GRANTED
        if (granted) {
            startService(context, AppPrefs.load(context), discoveredName(ControlChannel.peer.value))
        } else {
            validationError = "Microphone permission is required."
        }
    }

    val cameraPermissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { granted ->
        showQrScanner = granted
        if (!granted) validationError =
            "Camera permission is required to scan a QR code. Allow it in Android app settings, or enter the PC address and key below."
    }

    fun attemptStart() {
        validationError = null
        val parsedPort = portText.toIntOrNull()
        invalidField = when {
            host.isBlank() -> InvalidConnectionField.HOST
            parsedPort == null || parsedPort !in MIN_PORT..MAX_PORT -> InvalidConnectionField.PORT
            pairingKey.length < MIN_PAIRING_KEY_LENGTH -> InvalidConnectionField.KEY
            else -> null
        }
        val config = when {
            host.isBlank() -> null.also {
                validationError = if (autoConnect) {
                    "No receiver found yet. Turn off auto-connect to enter the PC address manually."
                } else {
                    "Enter the Windows PC IP address."
                }
            }

            parsedPort == null || parsedPort !in MIN_PORT..MAX_PORT ->
                null.also { validationError = "Enter a valid UDP port." }

            pairingKey.length < MIN_PAIRING_KEY_LENGTH ->
                null.also {
                    validationError = "Pairing key must be at least $MIN_PAIRING_KEY_LENGTH characters."
                }

            else -> MicConfig(host.trim(), parsedPort, pairingKey, captureMode, gain, codec)
        } ?: return

        // Catch the unreachable-network case before opening the microphone, rather than
        // streaming into a black hole and reporting success.
        ControlChannel.subnetWarning(context, config.host)?.let {
            invalidField = InvalidConnectionField.HOST
            validationError = it
            return
        }

        // And catch a receiver that has already told us it speaks a different audio protocol.
        // Every packet would be rejected, and a rejection count is how a version problem gets
        // misread as a pairing-key problem.
        val discovered = peer as? PeerState.Found
        if (discovered != null && discovered.address == config.host && !discovered.audioProtocolMatches) {
            validationError =
                "That receiver sends audio protocol v${discovered.audioProtocolVersion} and this app " +
                "speaks v${PacketCrypto.VERSION}. Update the PC receiver and the phone app to the " +
                "same release."
            return
        }

        AppPrefs.save(context, config)
        val missing = buildList {
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) !=
                PackageManager.PERMISSION_GRANTED
            ) {
                add(Manifest.permission.RECORD_AUDIO)
            }
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
                ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
                PackageManager.PERMISSION_GRANTED
            ) {
                add(Manifest.permission.POST_NOTIFICATIONS)
            }
        }
        val name = discoveredName(peer)
        if (missing.isEmpty()) {
            // Before starting, check whether battery optimization may throttle the service.
            // The wake lock keeps the CPU alive, but Doze mode can still restrict network
            // access. Prompting for an exemption once is enough; the setting persists.
            val pm = context.getSystemService(PowerManager::class.java)
            val exempt = pm?.isIgnoringBatteryOptimizations(context.packageName) == true
            if (!exempt) {
                startState.prompt(config, name)
                return
            }
            startService(context, config, name)
        } else {
            permissionLauncher.launch(missing.toTypedArray())
        }
    }

    Scaffold(
        containerColor = Background,
        bottomBar = {
            Surface(color = Background, tonalElevation = 3.dp,
                modifier = Modifier.navigationBarsPadding().imePadding()) {
                Button(
                    onClick = { if (isActive) stopService(context) else attemptStart() },
                    modifier = Modifier.fillMaxWidth().padding(horizontal = 18.dp, vertical = 10.dp),
                    colors = ButtonDefaults.buttonColors(containerColor = if (isActive) Danger else Accent),
                ) {
                    Text(stringResource(if (isActive) R.string.action_stop else R.string.action_start))
                }
            }
        },
    ) { padding ->
        Box(
            modifier = Modifier
                .fillMaxSize()
                .padding(padding)
                .consumeWindowInsets(padding),
        ) {
            Column(
                modifier = Modifier
                    .fillMaxSize()
                    // Content is sized to fit this device at rest; the scroll container exists
                    // only so fields stay reachable when the keyboard is up or on short screens.
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 18.dp, vertical = 14.dp),
                verticalArrangement = Arrangement.spacedBy(12.dp),
            ) {
                Row(
                    modifier = Modifier.fillMaxWidth(),
                    horizontalArrangement = Arrangement.SpaceBetween,
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = "PocketMic",
                        style = MaterialTheme.typography.headlineMedium,
                        fontWeight = FontWeight.Bold,
                    )
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        TextButton(onClick = { showDiagnostics = true }) { Text(stringResource(R.string.action_diagnostics)) }
                        TextButton(onClick = { showInfo = true }) { Text(stringResource(R.string.action_info)) }
                    }
                }

                StatusCard(snapshot, stats, linkAlive, peer, nowMillis,
                    isActive && lastStatsAt > 0L && nowMillis - lastStatsAt < ControlChannel.STATS_TIMEOUT_MS)

                validationError?.let { Text(it, color = Danger, style = MaterialTheme.typography.bodyMedium) }
                snapshot.error?.let { Text(it, color = Danger, style = MaterialTheme.typography.bodyMedium) }

                ConnectionCard(
                    idleOwner = owner,
                    autoConnect = autoConnect,
                    onAutoConnectChange = {
                        host = ""
                        portText = DEFAULT_PORT.toString()
                        AppPrefs.clearReceiverTarget(context)
                        autoConnect = it
                        AppPrefs.saveAutoConnect(context, it)
                    },
                    peer = peer,
                    receivers = receivers,
                    onReceiverSelected = { receiver ->
                        host = receiver.address
                        val selectedPort = if (receiver.keyMatches) receiver.audioPort else port
                        portText = selectedPort.toString()
                        autoConnect = false
                        AppPrefs.saveAutoConnect(context, false)
                        AppPrefs.save(context, MicConfig(host, selectedPort, pairingKey, captureMode, gain, codec))
                        validationError = if (receiver.keyMatches) null else
                            "Scan this PC's QR code or enter its pairing key to connect."
                    },
                    snapshot = snapshot,
                    linkAlive = linkAlive,
                    host = host,
                    onHostChange = {
                        validationError = null
                        invalidField = null
                        host = it
                        autoConnect = false
                        AppPrefs.saveAutoConnect(context, false)
                    },
                    portText = portText,
                    onPortChange = { portText = it.filter { digit -> digit in '0'..'9' }.take(PORT_INPUT_MAX_DIGITS); validationError = null; invalidField = null },
                    pairingKey = pairingKey,
                    onKeyChange = { startState.editedKey = it.take(PAIRING_KEY_MAX_CHARS); validationError = null; invalidField = null },
                    validationError = validationError,
                    invalidField = invalidField,
                    enabled = !isActive,
                    showQrScanner = showQrScanner,
                    onShowQrScannerChange = { show ->
                        validationError = null
                        if (!show) showQrScanner = false
                        else if (ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) ==
                            PackageManager.PERMISSION_GRANTED
                        ) showQrScanner = true
                        else cameraPermissionLauncher.launch(Manifest.permission.CAMERA)
                    },
                    onQrScanned = ::applyPairing,
                )

                CaptureCard(
                    captureMode = captureMode,
                    onModeChange = { captureModeWire = it.wireValue },
                    codec = codec,
                    onCodecChange = {
                        codecWire = it.wireValue
                        AppPrefs.saveCodec(context, it)
                    },
                    gain = gain,
                    onGainChange = { gain = it },
                    enabled = !isActive,
                    snapshot = snapshot,
                    dsp = dsp,
                    onDspChange = { dsp = it },
                )

                ControlChannel.bindError.collectAsState().value?.let {
                    Text(it, color = Caution, style = MaterialTheme.typography.bodySmall)
                }

            }
        }
    }

    if (showInfo) {
        InfoSheet(onDismiss = { showInfo = false })
    }

    // Drawn over the main screen rather than routed to, because the app has no navigation graph
    // and adding one for a single diagnostics page would cost more than it explains.
    if (showDiagnostics) {
        BackHandler { showDiagnostics = false }
        DiagnosticsScreen(onBack = { showDiagnostics = false })
    }

    if (startState.pending != null) {
        BatteryOptimizationDialog(
            onCancel = startState::cancel,
            onAllow = {
                val intent = Intent(android.provider.Settings.ACTION_REQUEST_IGNORE_BATTERY_OPTIMIZATIONS).apply {
                    data = Uri.parse("package:${context.packageName}")
                }
                context.startActivity(intent)
                // Start the stream after prompting — the exemption takes effect on return.
                startState.confirm { config, name -> startService(context, config, name) }
            },
            onContinue = {
                startState.confirm { config, name -> startService(context, config, name) }
            },
        )
    }
}

/**
 * Snaps to a corner rather than resting anywhere it is released, so it can never end up
 * covering a text field or drifting off-screen after a rotation.
 */
@Composable
private fun StatusCard(
    snapshot: StreamingSnapshot,
    stats: ReceiverStats?,
    linkAlive: Boolean,
    peer: PeerState,
    nowMillis: Long,
    pcReachable: Boolean,
) {
    val label = when (snapshot.status) {
        StreamStatus.IDLE -> stringResource(R.string.status_ready)
        StreamStatus.CONNECTING -> stringResource(R.string.status_connecting)
        StreamStatus.STREAMING -> stringResource(when {
            snapshot.micSilenced -> R.string.status_mic_silenced
            linkAlive -> R.string.status_live_confirmed
            else -> R.string.status_sending_waiting
        })
        StreamStatus.RECONNECTING -> {
            val seconds = ((nowMillis - snapshot.reconnectingSinceMillis) / 1000).toInt()
            if (seconds > 0) stringResource(R.string.status_reconnecting_seconds, seconds)
            else stringResource(R.string.status_reconnecting)
        }
        StreamStatus.ERROR -> stringResource(R.string.status_stopped_error)
    }
    val statusColor = when {
        snapshot.status == StreamStatus.ERROR -> Danger
        snapshot.status == StreamStatus.STREAMING && linkAlive && !snapshot.micSilenced -> Accent
        snapshot.status == StreamStatus.STREAMING -> Caution
        snapshot.status == StreamStatus.RECONNECTING -> Caution
        else -> TextMuted
    }

    Card(
        colors = CardDefaults.cardColors(containerColor = SurfaceRaised),
        shape = RoundedCornerShape(16.dp),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.spacedBy(8.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Box(Modifier.size(9.dp).background(statusColor, CircleShape))
                Text(label, color = statusColor, fontWeight = FontWeight.Bold)
            }

            if (pcReachable && !linkAlive) {
                Text(stringResource(R.string.status_pc_reachable_stalled), color = Caution)
            }
            if (pcReachable && linkAlive) {
                Text(stringResource(if (stats?.playing == true) R.string.status_output_started
                    else R.string.status_output_waiting), color = TextMuted, style = MaterialTheme.typography.bodySmall)
            }
            snapshot.activeCodec?.let { activeCodec ->
                Text(
                    stringResource(if (activeCodec == AudioCodec.OPUS) R.string.codec_using_opus else R.string.codec_using_pcm),
                    color = TextMuted,
                    style = MaterialTheme.typography.bodySmall,
                )
            }
            snapshot.codecNotice?.let {
                Text(it, color = Caution, style = MaterialTheme.typography.bodySmall)
            }

            Box(
                modifier = Modifier
                    .fillMaxWidth()
                    .height(10.dp)
                    .background(Background, RoundedCornerShape(6.dp)),
            ) {
                Box(
                    modifier = Modifier
                        .fillMaxWidth(snapshot.level.coerceIn(0f, 1f))
                        .height(10.dp)
                        .background(Accent, RoundedCornerShape(6.dp)),
                )
            }

            if (snapshot.packetsSent > 0 || snapshot.sendFailures > 0) {
                Row(
                    modifier = Modifier.fillMaxWidth().semantics(mergeDescendants = true) {},
                    horizontalArrangement = Arrangement.spacedBy(8.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        stringResource(R.string.diagnostics_packets_sent),
                        modifier = Modifier.weight(1f),
                        color = TextMuted,
                        style = MaterialTheme.typography.bodySmall,
                    )
                    Text(
                        snapshot.packetsSent.toString(),
                        fontFamily = FontFamily.Monospace,
                        color = TextPrimary,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }

            stats?.let {
                Text(
                    stringResource(R.string.stats_pc_summary, it.packets, it.lost, it.bufferMillis),
                    color = TextMuted,
                    style = MaterialTheme.typography.bodySmall,
                )
                if (it.rejected > 0) {
                    Text(
                        stringResource(R.string.stats_pc_rejected_key, it.rejected),
                        color = Danger,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }

            // Surface version mismatches discovered during reconnecting: the user needs to
            // know WHY reconnect is not resolving, not just that it hasn't yet.
            if (snapshot.status == StreamStatus.RECONNECTING) {
                if (snapshot.sendFailures > 0) {
                    Text(
                        "${stringResource(R.string.diagnostics_send_failures)}: ${snapshot.sendFailures}",
                        color = Caution,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                val found = peer as? PeerState.Found
                if (found != null && !found.audioProtocolMatches) {
                    Text(
                        "Found ${found.hostName.ifBlank { "receiver" }} at ${found.address} but " +
                            "audio protocol v${found.audioProtocolVersion} ≠ v${PacketCrypto.VERSION}. " +
                            "Update both sides to the same release.",
                        color = Danger,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
                val mismatch = peer as? PeerState.VersionMismatch
                if (mismatch != null) {
                    Text(
                        "Found receiver at ${mismatch.address} but control protocol " +
                            "v${mismatch.receiverControlVersion} ≠ v${ControlProtocol.VERSION}. " +
                            "Update both sides to the same release.",
                        color = Danger,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            }

            if (snapshot.wifiLockMode == WifiLockMode.UNAVAILABLE) {
                Text(
                    stringResource(R.string.warning_wifi_lock),
                    color = Caution,
                    style = MaterialTheme.typography.bodySmall,
                )
            }
        }
    }
}

/** Tracks whether the phone's default network is a VPN; many VPNs block LAN traffic to the receiver. */
@Composable
private fun rememberVpnActive(): Boolean {
    val context = LocalContext.current
    val connectivity = remember(context) { context.getSystemService(ConnectivityManager::class.java) }
    var active by remember { mutableStateOf(false) }
    DisposableEffect(connectivity) {
        if (connectivity == null) return@DisposableEffect onDispose {}
        fun isVpn(network: Network?) =
            connectivity.getNetworkCapabilities(network)?.hasTransport(NetworkCapabilities.TRANSPORT_VPN) == true
        active = isVpn(connectivity.activeNetwork)
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onCapabilitiesChanged(network: Network, capabilities: NetworkCapabilities) {
                active = capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
            }
            override fun onLost(network: Network) { active = isVpn(connectivity.activeNetwork) }
        }
        connectivity.registerDefaultNetworkCallback(callback)
        onDispose { connectivity.unregisterNetworkCallback(callback) }
    }
    return active
}
@Composable
private fun ConnectionCard(
    idleOwner: Any,
    autoConnect: Boolean,
    onAutoConnectChange: (Boolean) -> Unit,
    peer: PeerState,
    receivers: List<PeerState.Found>,
    onReceiverSelected: (PeerState.Found) -> Unit,
    snapshot: StreamingSnapshot,
    linkAlive: Boolean,
    host: String,
    onHostChange: (String) -> Unit,
    portText: String,
    onPortChange: (String) -> Unit,
    pairingKey: String,
    onKeyChange: (String) -> Unit,
    validationError: String?,
    invalidField: InvalidConnectionField?,
    enabled: Boolean,
    showQrScanner: Boolean,
    onShowQrScannerChange: (Boolean) -> Unit,
    onQrScanned: (QrPairingData) -> Unit,
) {
    val context = LocalContext.current
    val streaming = !enabled
    var revealKey by remember { mutableStateOf(false) }
    var replacementPending by rememberSaveable { mutableStateOf(false) }
    val hostFocus = remember { FocusRequester() }
    val portFocus = remember { FocusRequester() }
    val keyFocus = remember { FocusRequester() }
    val hostView = remember { BringIntoViewRequester() }
    val portView = remember { BringIntoViewRequester() }
    val keyView = remember { BringIntoViewRequester() }
    LaunchedEffect(enabled) { revealKey = false }
    LaunchedEffect(linkAlive) { if (linkAlive) replacementPending = false }
    LaunchedEffect(validationError, invalidField, enabled) {
        if (enabled && validationError != null) when (invalidField) {
            InvalidConnectionField.HOST -> { hostFocus.requestFocus(); hostView.bringIntoView() }
            InvalidConnectionField.PORT -> { portFocus.requestFocus(); portView.bringIntoView() }
            InvalidConnectionField.KEY -> { keyFocus.requestFocus(); keyView.bringIntoView() }
            null -> Unit
        }
    }
    var confirmKeyReplacement by rememberSaveable { mutableStateOf(false) }

    Card(
        colors = CardDefaults.cardColors(containerColor = Surface),
        shape = RoundedCornerShape(16.dp),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(10.dp),
        ) {
            Text(stringResource(R.string.pairing_qr_title), fontWeight = FontWeight.SemiBold)
            Text(stringResource(R.string.pairing_qr_explanation),
                color = TextMuted, style = MaterialTheme.typography.bodySmall)
            if (enabled) {
                OutlinedButton(onClick = { onShowQrScannerChange(!showQrScanner) }, modifier = Modifier.fillMaxWidth()) {
                    Text(if (showQrScanner) stringResource(R.string.action_hide_camera) else stringResource(R.string.action_scan_qr))
                }
                if (showQrScanner) QrScannerView(onScanned = { replacementPending = false; onQrScanned(it) })
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(stringResource(R.string.connection_auto), fontWeight = FontWeight.SemiBold)
                Switch(checked = autoConnect, onCheckedChange = onAutoConnectChange, enabled = enabled)
            }

            if (rememberVpnActive()) {
                Text(stringResource(R.string.connection_vpn_warning), color = Caution, style = MaterialTheme.typography.bodySmall)
            }

            if (streaming) {
                // While the stream is up, discovery is not the source of truth — the receiver's
                // own statistics feed is. Reporting the last idle discovery result here is how a
                // phone that was streaming happily came to display "Searching for a PocketMic
                // receiver…" indefinitely: probing had been suppressed, so the label was frozen
                // at whatever it read the moment capture began.
                val (message, colour) = when {
                    snapshot.status == StreamStatus.RECONNECTING ->
                        stringResource(R.string.connection_delivery_unconfirmed, snapshot.destination) to Caution

                    linkAlive -> stringResource(R.string.connection_connected, snapshot.destination) to Accent

                    else -> stringResource(R.string.connection_waiting_reply, snapshot.destination) to Caution
                }
                Text(message, color = colour, style = MaterialTheme.typography.bodyMedium)

                // During reconnecting, discovery may find a receiver that cannot be used.
                // Surface that so the user knows why reconnect is not resolving.
                if (snapshot.status == StreamStatus.RECONNECTING) {
                    val found = peer as? PeerState.Found
                    if (found != null && !found.keyMatches) {
                        Text(
                            stringResource(
                                R.string.connection_receiver_key_mismatch,
                                found.hostName.ifBlank { stringResource(R.string.diagnostics_receiver_fallback) },
                                found.address,
                            ),
                            color = Danger,
                            style = MaterialTheme.typography.bodySmall,
                        )
                    } else if (found != null && !found.audioProtocolMatches) {
                        Text(
                            stringResource(
                                R.string.connection_receiver_audio_mismatch,
                                found.hostName.ifBlank { stringResource(R.string.diagnostics_receiver_fallback) },
                                found.address,
                                found.audioProtocolVersion,
                                PacketCrypto.VERSION,
                            ),
                            color = Danger,
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                    val mismatch = peer as? PeerState.VersionMismatch
                    if (mismatch != null) {
                        Text(
                            stringResource(
                                R.string.connection_receiver_control_mismatch,
                                mismatch.address,
                                mismatch.receiverControlVersion,
                                ControlProtocol.VERSION,
                            ),
                            color = Danger,
                            style = MaterialTheme.typography.bodySmall,
                        )
                    }
                }

                if (snapshot.reconnects > 0) {
                    Text(
                        stringResource(
                            if (snapshot.reconnects == 1) R.string.connection_recovered_one
                            else R.string.connection_recovered_many,
                            snapshot.reconnects,
                        ),
                        color = TextMuted,
                        style = MaterialTheme.typography.bodySmall,
                    )
                }
            } else if (autoConnect) {
                val (message, colour) = when (val current = peer) {
                    is PeerState.Searching -> stringResource(R.string.connection_searching) to TextMuted
                    is PeerState.NotFound -> stringResource(R.string.connection_not_found) to Caution

                    // Reported as a version disagreement rather than as an absent receiver,
                    // which is what it would otherwise look like: a frame this app cannot parse
                    // is dropped, and a dropped frame is indistinguishable from no reply at all.
                    is PeerState.VersionMismatch ->
                        stringResource(
                            R.string.connection_receiver_control_mismatch,
                            current.address,
                            current.receiverControlVersion,
                            ControlProtocol.VERSION,
                        ) to Danger

                    is PeerState.Found -> when {
                        !current.keyMatches ->
                            stringResource(
                                R.string.connection_receiver_key_mismatch,
                                current.hostName.ifBlank { stringResource(R.string.diagnostics_receiver_fallback) },
                                current.address,
                            ) to Danger

                        !current.audioProtocolMatches ->
                            stringResource(
                                R.string.connection_receiver_audio_mismatch,
                                current.hostName.ifBlank { stringResource(R.string.diagnostics_receiver_fallback) },
                                current.address,
                                current.audioProtocolVersion,
                                PacketCrypto.VERSION,
                            ) to Danger

                        else -> {
                            val receiverName = current.hostName.ifBlank {
                                stringResource(R.string.diagnostics_receiver_fallback)
                            }
                            val identity = if (current.versionsKnown && current.buildVersion.isNotBlank()) {
                                stringResource(
                                    R.string.connection_receiver_identity_version,
                                    receiverName,
                                    current.address,
                                    current.frontEnd,
                                    current.buildVersion,
                                )
                            } else {
                                stringResource(
                                    R.string.connection_receiver_identity,
                                    receiverName,
                                    current.address,
                                )
                            }
                            identity to Accent
                        }
                    }
                }
                Text(message, color = colour, style = MaterialTheme.typography.bodyMedium)
            }
            if (enabled) {
                Text("Available PCs", fontWeight = FontWeight.SemiBold)
                TextButton(onClick = { ControlChannel.startIdle(idleOwner, context, pairingKey, portText.toIntOrNull()
                    ?.takeIf { it in MIN_PORT..MAX_PORT } ?: DEFAULT_PORT, host, autoConnect) }) {
                    Text("Refresh PCs")
                }
                if (receivers.isEmpty()) {
                    Text("Looking for running receivers on this network…", color = TextMuted,
                        style = MaterialTheme.typography.bodySmall)
                }
                for (receiver in receivers) {
                    OutlinedButton(onClick = { onReceiverSelected(receiver) }, modifier = Modifier.fillMaxWidth()) {
                        Column(modifier = Modifier.fillMaxWidth()) {
                            Text(receiver.hostName.ifBlank { "PC at ${receiver.address}" })
                            Text(if (receiver.keyMatches) "${receiver.address}:${receiver.audioPort}" else
                                "${receiver.address} · Scan QR or enter this PC's key",
                                style = MaterialTheme.typography.bodySmall)
                        }
                    }
                }
            }
            if (replacementPending) {
                Text(stringResource(R.string.pairing_replacement_pending), color = Caution)
                TextButton(onClick = { replacementPending = false }) { Text(stringResource(R.string.pairing_dismiss_reminder)) }
            }
            if (enabled && (!autoConnect || peer !is PeerState.Found || !peer.keyMatches || invalidField != null)) {
                OutlinedTextField(
                    value = host,
                    onValueChange = onHostChange,
                    label = { Text(stringResource(R.string.connection_pc_ip)) },
                    isError = invalidField == InvalidConnectionField.HOST && validationError != null,
                    placeholder = { Text("192.168.1.25") },
                    supportingText = { if (invalidField == InvalidConnectionField.HOST && validationError != null) Text(validationError) },
                    singleLine = true,
                    enabled = enabled,
                    modifier = Modifier.fillMaxWidth().focusRequester(hostFocus).bringIntoViewRequester(hostView),
                )
                Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedTextField(
                        value = portText,
                        onValueChange = onPortChange,
                        label = { Text(stringResource(R.string.connection_udp_port)) },
                        supportingText = { if (invalidField == InvalidConnectionField.PORT && validationError != null) Text(validationError) },
                        isError = invalidField == InvalidConnectionField.PORT && validationError != null,
                        singleLine = true,
                        enabled = enabled,
                        modifier = Modifier.width(140.dp).focusRequester(portFocus).bringIntoViewRequester(portView),
                    )
                }
                OutlinedTextField(
                    value = pairingKey,
                    onValueChange = onKeyChange,
                    label = { Text(stringResource(R.string.connection_pairing_key)) },
                    supportingText = { if (invalidField == InvalidConnectionField.KEY && validationError != null) Text(validationError) },
                    singleLine = true,
                    enabled = enabled,
                    isError = invalidField == InvalidConnectionField.KEY && validationError != null,
                    visualTransformation = if (revealKey) VisualTransformation.None else PasswordVisualTransformation(),
                    trailingIcon = {
                        TextButton(onClick = { revealKey = !revealKey }) {
                            Text(stringResource(if (revealKey) R.string.action_hide_key else R.string.action_show_key))
                        }
                    },
                    modifier = Modifier.fillMaxWidth().focusRequester(keyFocus).bringIntoViewRequester(keyView),
                )
                FlowRow(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
                    OutlinedButton(onClick = {
                        context.getSystemService(ClipboardManager::class.java)
                            ?.setPrimaryClip(ClipData.newPlainText("PocketMic pairing key", pairingKey))
                    }) { Text(stringResource(R.string.action_copy_key)) }
                    OutlinedButton(
                        onClick = { confirmKeyReplacement = true },
                        enabled = enabled,
                    ) { Text(stringResource(R.string.action_generate)) }
                }
                if (confirmKeyReplacement) AlertDialog(
                    onDismissRequest = { confirmKeyReplacement = false },
                    title = { Text(stringResource(R.string.pairing_replace_title)) },
                    text = { Text(stringResource(R.string.pairing_replace_message)) },
                    confirmButton = { TextButton(onClick = {
                        onKeyChange(AppPrefs.generatePairingKey()); replacementPending = true; revealKey = false; confirmKeyReplacement = false
                    }) { Text(stringResource(R.string.action_generate)) } },
                    dismissButton = { TextButton(onClick = { confirmKeyReplacement = false }) {
                        Text(stringResource(R.string.pairing_replace_cancel))
                    } },
                )
            }
        }
    }
}

@Composable
private fun DspSlider(
    label: String,
    value: String,
    current: Float,
    range: ClosedFloatingPointRange<Float>,
    onChange: (Float) -> Unit,
) {
    Row(
        modifier = Modifier.fillMaxWidth(),
        horizontalArrangement = Arrangement.SpaceBetween,
    ) {
        Text(label, style = MaterialTheme.typography.bodySmall, color = TextMuted)
        Text(value, style = MaterialTheme.typography.bodySmall, color = Accent)
    }
    Slider(value = current, onValueChange = onChange, valueRange = range)
}

@Composable
private fun CaptureCard(
    captureMode: CaptureMode,
    onModeChange: (CaptureMode) -> Unit,
    codec: AudioCodec,
    onCodecChange: (AudioCodec) -> Unit,
    gain: Float,
    onGainChange: (Float) -> Unit,
    enabled: Boolean,
    snapshot: StreamingSnapshot,
    dsp: DspSettings,
    onDspChange: (DspSettings) -> Unit,
) {
    Card(
        colors = CardDefaults.cardColors(containerColor = Surface),
        shape = RoundedCornerShape(16.dp),
    ) {
        Column(
            modifier = Modifier.padding(14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = captureMode == CaptureMode.CLEAN,
                    onClick = { onModeChange(CaptureMode.CLEAN) },
                    label = { Text(stringResource(R.string.capture_clean)) },
                    enabled = enabled,
                )
                FilterChip(
                    selected = captureMode == CaptureMode.VOICE,
                    onClick = { onModeChange(CaptureMode.VOICE) },
                    label = { Text(stringResource(R.string.capture_voice)) },
                    enabled = enabled,
                )
                FilterChip(
                    selected = captureMode == CaptureMode.CUSTOM,
                    onClick = { onModeChange(CaptureMode.CUSTOM) },
                    label = { Text(stringResource(R.string.capture_custom)) },
                    enabled = enabled,
                )
            }
            Text(stringResource(R.string.codec_title), style = MaterialTheme.typography.bodyMedium)
            FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilterChip(
                    selected = codec == AudioCodec.PCM,
                    onClick = { onCodecChange(AudioCodec.PCM) },
                    label = { Text(stringResource(R.string.codec_pcm)) },
                    enabled = enabled,
                )
                FilterChip(
                    selected = codec == AudioCodec.OPUS,
                    onClick = { onCodecChange(AudioCodec.OPUS) },
                    label = { Text(stringResource(R.string.codec_opus)) },
                    enabled = enabled,
                )
            }
            Text(stringResource(R.string.gain_label, "%.1f".format(gain)), style = MaterialTheme.typography.bodyMedium)
            Slider(
                value = gain,
                onValueChange = { onGainChange((it * 10).roundToInt() / 10f) },
                valueRange = 0.5f..3.0f,
                enabled = enabled,
            )

            // Custom exposes the receiver's chain directly. These take effect live — the PC is
            // doing the processing, so there is no need to stop the stream to retune.
            if (captureMode == CaptureMode.CUSTOM) {
                DspSlider(stringResource(R.string.dsp_high_pass), "${dsp.highPassHz} Hz", dsp.highPassHz.toFloat(), 20f..300f) {
                    onDspChange(dsp.copy(highPassHz = it.roundToInt()))
                }
                DspSlider(stringResource(R.string.dsp_noise_gate), "${dsp.gate}%", dsp.gate.toFloat(), 0f..100f) {
                    onDspChange(dsp.copy(gate = it.roundToInt()))
                }
                DspSlider(stringResource(R.string.dsp_compressor), "${dsp.compressor}%", dsp.compressor.toFloat(), 0f..100f) {
                    onDspChange(dsp.copy(compressor = it.roundToInt()))
                }
                DspSlider(stringResource(R.string.dsp_presence), "${"%.1f".format(dsp.presenceDb)} dB", dsp.presenceDb, 0f..12f) {
                    onDspChange(dsp.copy(presenceDb = (it * 10).roundToInt() / 10f))
                }
                DspSlider(stringResource(R.string.dsp_make_up), "${dsp.makeup}%", dsp.makeup.toFloat(), 0f..100f) {
                    onDspChange(dsp.copy(makeup = it.roundToInt()))
                }
                Text(
                    stringResource(R.string.dsp_pc_note),
                    color = TextMuted,
                    style = MaterialTheme.typography.bodySmall,
                )
            }

            if (snapshot.captureSource.isNotBlank()) {
                Text(
                    stringResource(R.string.dsp_source_in_use, snapshot.captureSource),
                    color = TextMuted,
                    style = MaterialTheme.typography.bodySmall,
                )
            }
        }
    }
}

@Composable
private fun BatteryOptimizationDialog(
    onCancel: () -> Unit,
    onAllow: () -> Unit,
    onContinue: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onCancel,
        containerColor = Surface,
        title = { Text(stringResource(R.string.dialog_battery_title)) },
        text = {
            Text(
                stringResource(R.string.dialog_battery_message),
                style = MaterialTheme.typography.bodyMedium,
            )
        },
        confirmButton = {
            TextButton(onClick = onAllow) { Text(stringResource(R.string.action_allow)) }
        },
        dismissButton = {
            TextButton(onClick = onContinue) { Text(stringResource(R.string.action_continue_anyway)) }
        },
    )
}

@OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class)
@Composable
private fun InfoSheet(onDismiss: () -> Unit) {
    ModalBottomSheet(
        onDismissRequest = onDismiss,
        sheetState = rememberModalBottomSheetState(),
        containerColor = Surface,
    ) {
        Column(
            modifier = Modifier.padding(20.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            Text(stringResource(R.string.dialog_about_title), fontWeight = FontWeight.Bold, style = MaterialTheme.typography.titleMedium)
            Text(
                stringResource(R.string.dialog_about_message),
                color = TextMuted,
            )
            Text(
                stringResource(R.string.dialog_routing_note),
                color = TextMuted,
            )
            Text(stringResource(R.string.dialog_capture_modes_title), fontWeight = FontWeight.SemiBold)
            Text(
                stringResource(R.string.dialog_capture_modes_message),
                color = TextMuted,
                style = MaterialTheme.typography.bodySmall,
            )
            Text(stringResource(R.string.dialog_security_title), fontWeight = FontWeight.SemiBold)
            Text(
                stringResource(R.string.dialog_security_message),
                color = TextMuted,
                style = MaterialTheme.typography.bodySmall,
            )
            Spacer(Modifier.height(12.dp))
        }
    }
}

internal fun startService(context: Context, config: MicConfig, peerName: String = "") {
    val intent = Intent(context, MicStreamingService::class.java)
        .setAction(MicStreamingService.ACTION_START)
        .putExtra(MicStreamingService.EXTRA_HOST, config.host)
        .putExtra(MicStreamingService.EXTRA_PORT, config.port)
        .putExtra(MicStreamingService.EXTRA_KEY, config.pairingKey)
        .putExtra(MicStreamingService.EXTRA_MODE, config.captureMode.wireValue)
        .putExtra(MicStreamingService.EXTRA_GAIN, config.gain)
        .putExtra(MicStreamingService.EXTRA_CODEC, config.codec.wireValue)
        .putExtra(MicStreamingService.EXTRA_PEER_NAME, peerName)
    ContextCompat.startForegroundService(context, intent)
}

/** Only a key-verified announce may name the machine in the notification. */
private fun discoveredName(peer: PeerState): String =
    (peer as? PeerState.Found)?.takeIf { it.keyMatches }?.hostName.orEmpty()

private fun stopService(context: Context) {
    context.startService(
        Intent(context, MicStreamingService::class.java)
            .setAction(MicStreamingService.ACTION_STOP),
    )
}
