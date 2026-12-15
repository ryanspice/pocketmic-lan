package com.canopydigital.pocketmic

internal enum class ShadeControlRequest { START, STOP, OPEN_SETUP, IGNORE }

internal fun shadeControlRequest(command: String?, active: Boolean, microphoneAllowed: Boolean, configured: Boolean): ShadeControlRequest = when (command) {
    "stop" -> ShadeControlRequest.STOP
    "start" -> when {
        active -> ShadeControlRequest.IGNORE
        !microphoneAllowed || !configured -> ShadeControlRequest.OPEN_SETUP
        else -> ShadeControlRequest.START
    }
    else -> ShadeControlRequest.IGNORE
}
