package com.canopydigital.pocketmic

import android.Manifest
import android.app.Activity
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import android.widget.Toast

/** Signature-protected, visible user activation; callers never supply pairing data or permissions. */
class ShadeControlActivity : Activity() {
    private var handled = false
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        handled = savedInstanceState?.getBoolean("handled") == true
    }

    override fun onSaveInstanceState(outState: Bundle) {
        outState.putBoolean("handled", handled)
        super.onSaveInstanceState(outState)
    }

    override fun onPostResume() {
        super.onPostResume()
        if (handled) { finish(); return }
        handled = true
        val config = AppPrefs.load(this)
        val error = config.validateConnection()
        val active = StreamingState.state.value.status in setOf(StreamStatus.CONNECTING, StreamStatus.STREAMING, StreamStatus.RECONNECTING)
        when (shadeControlRequest(intent.getStringExtra("command"), active,
            checkSelfPermission(Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED, error == null)) {
            ShadeControlRequest.STOP -> stopService(Intent(this, MicStreamingService::class.java))
            ShadeControlRequest.OPEN_SETUP -> {
                Toast.makeText(this, error ?: "Allow microphone access in PocketMic first", Toast.LENGTH_LONG).show()
                startActivity(Intent(this, MainActivity::class.java))
            }
            ShadeControlRequest.START -> runCatching { startService(this, config) }.onFailure {
                Toast.makeText(this, "Open PocketMic to start the microphone", Toast.LENGTH_LONG).show()
                startActivity(Intent(this, MainActivity::class.java))
            }
            ShadeControlRequest.IGNORE -> Unit
        }
        finish()
    }
}
