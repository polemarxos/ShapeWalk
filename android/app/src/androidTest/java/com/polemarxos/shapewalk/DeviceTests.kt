package com.polemarxos.shapewalk

import android.content.Intent
import android.graphics.BitmapFactory
import androidx.test.ext.junit.runners.AndroidJUnit4
import androidx.test.platform.app.InstrumentationRegistry
import androidx.test.uiautomator.By
import androidx.test.uiautomator.BySelector
import androidx.test.uiautomator.UiDevice
import androidx.test.uiautomator.Until
import com.polemarxos.shapewalk.core.Shot
import com.polemarxos.shapewalk.core.State
import com.polemarxos.shapewalk.core.wrap
import org.junit.Assert.*
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File

/** On a real Android system with a camera, while interop/emulator.py turns the phone: a scan from the first button to the computer. */
@RunWith(AndroidJUnit4::class)
class DeviceTests {
    private val ins = InstrumentationRegistry.getInstrumentation()
    private val c = ins.targetContext
    private val ui = UiDevice.getInstance(ins)
    private fun shot(name: String) = ui.takeScreenshot(File(c.getExternalFilesDir(null), "$name.png"))
    private fun wait(what: String, seconds: Int = 60, f: () -> Boolean) { repeat(seconds * 5) { if (f()) return; Thread.sleep(200) }; shot("missing"); fail("Waited too long: $what\n" + Log.text()) }
    private fun press(s: BySelector) { val o = ui.wait(Until.findObject(s), 30_000); if (o == null) shot("missing"); assertNotNull("$s", o); o.click() }

    @Test fun aWholeScan() {
        Scans.all(c).forEach(Scans::delete)
        Lang.use("en"); Hub.prefs.language = "en"
        val qr = InstrumentationRegistry.getArguments().getString("qr")
        if (qr != null) Hub.node.pairWithQr(qr)
        c.startActivity(Intent(c, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK))
        press(By.text("New scan")); press(By.text("Take photos"))
        wait("the camera") { ui.hasObject(By.desc("Start").enabled(true)) }
        Thread.sleep(1500)
        // 6 degrees a second, then from higher up: photos come by themselves
        val t0 = System.currentTimeMillis()
        Shooter.pretend = { val a = (System.currentTimeMillis() - t0) * 0.006f; Shot(wrap(300f - a), if (a < 380) 20f else 50f) }
        press(By.desc("Start"))
        wait("photos", 150) { (Scans.all(c).firstOrNull()?.photos?.size ?: 0) >= 34 }
        shot("camera")
        press(By.desc("Stop")); Thread.sleep(1500); press(By.desc("Done"))
        val s = Scans.all(c).single()
        for (f in s.photos) { val b = BitmapFactory.decodeFile(f.path); assertNotNull(f.name, b); assertTrue(b.width >= 640) }
        Log.write("Photos: ${s.photos.size}, ${BitmapFactory.decodeFile(s.photos[0].path).let { "${it.width}x${it.height}" }}")

        press(By.text("Video"))
        wait("the video camera") { ui.hasObject(By.desc("Start").enabled(true)) }
        Thread.sleep(1500)
        press(By.desc("Start")); wait("recording") { ui.hasObject(By.desc("Stop")) }; Thread.sleep(5000)
        shot("video")
        press(By.desc("Stop")); wait("the video file") { (Scans.all(c).single().videos.singleOrNull()?.length() ?: 0) > 10_000 }
        Thread.sleep(1000)
        press(By.desc("Done"))
        wait("the scan") { ui.hasObject(By.text("Send to the computer")) }
        shot("scan")
        // the system's photo picker opens and goes away
        press(By.text("From the gallery")); Thread.sleep(4000); shot("gallery")
        assertFalse("the picker is open", ui.hasObject(By.text("Send to the computer")))
        ui.pressBack()
        wait("back from the gallery") { ui.hasObject(By.text("Send to the computer")) }
        if (qr == null) return
        press(By.text("Send to the computer"))
        wait("sent") { Hub.sending.value?.isOver == true }
        assertEquals(Hub.sending.value!!.error, State.Done, Hub.sending.value!!.state)
        wait("the mark") { Scans.all(c).single().sent > 0 }
        Thread.sleep(500); shot("sent")
    }
}
