package com.canopydigital.pocketmic

import java.net.SocketException
import org.junit.Assert.assertEquals
import org.junit.Test

class SenderTelemetryTest {
    @Test fun failedWritesAreSeparateFromSuccessfulSendsAndQueueDrops() {
        val counters = SenderTelemetry()
        counters.send { throw SocketException("Network unavailable") }
        counters.send { throw SecurityException("Network access denied") }
        assertEquals(0L, counters.sent)
        assertEquals(2L, counters.failures)
        assertEquals(0L, counters.dropped)

        counters.send { }
        assertEquals(1L, counters.sent)
        assertEquals(2L, counters.failures)
    }
}
