package com.canopydigital.pocketmic

import org.junit.Assert.assertEquals
import org.junit.Test

class ShadeControlPolicyTest {
    @Test fun unknownCommandNeverStarts() {
        listOf(null,"toggle","START","").forEach { assertEquals(ShadeControlRequest.IGNORE, shadeControlRequest(it,false,true,true)) }
    }
    @Test fun startRequiresSavedConfiguration() = assertEquals(ShadeControlRequest.OPEN_SETUP,shadeControlRequest("start",false,true,false))
    @Test fun startRequiresExistingMicrophonePermission() = assertEquals(ShadeControlRequest.OPEN_SETUP,shadeControlRequest("start",false,false,true))
    @Test fun duplicateStartKeepsExistingSession() = assertEquals(ShadeControlRequest.IGNORE,shadeControlRequest("start",true,true,true))
    @Test fun validExplicitStartUsesSavedConfiguration() = assertEquals(ShadeControlRequest.START,shadeControlRequest("start",false,true,true))
    @Test fun stopNeverNeedsMicrophoneOrConfiguration() = assertEquals(ShadeControlRequest.STOP,shadeControlRequest("stop",true,false,false))
}
