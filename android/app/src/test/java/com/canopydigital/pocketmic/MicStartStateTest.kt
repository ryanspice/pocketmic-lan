package com.canopydigital.pocketmic

import androidx.lifecycle.ViewModelProvider
import androidx.lifecycle.ViewModelStore
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertSame
import org.junit.Test

class MicStartStateTest {
    private val config = MicConfig("10.0.0.2", DEFAULT_PORT, "fixture-key", CaptureMode.VOICE, 1f)

    private fun state(store: ViewModelStore) =
        ViewModelProvider(store, ViewModelProvider.NewInstanceFactory())[MicStartState::class.java]

    @Test fun recreatedOwnerRetainsOneStartOnlyWithinTheSameStore() {
        val store = ViewModelStore()
        val original = state(store)
        original.editedKey = config.pairingKey
        original.prompt(config, "PC")

        val recreated = state(store)
        assertEquals(config.pairingKey, recreated.editedKey)
        var starts = 0
        repeat(2) {
            recreated.confirm { selected, name ->
                assertSame(config, selected)
                assertEquals("PC", name)
                starts++
            }
        }
        assertEquals(1, starts)
        assertNull(recreated.pending)
        val fresh = state(ViewModelStore())
        assertNull(fresh.pending)
        assertNull(fresh.editedKey)
    }

    @Test fun dismissCancelsPendingCapture() {
        val state = MicStartState()
        state.prompt(config, "PC")
        state.cancel()
        assertNull(state.pending)
        state.confirm { _, _ -> error("Dismissed request started capture") }
    }
}
