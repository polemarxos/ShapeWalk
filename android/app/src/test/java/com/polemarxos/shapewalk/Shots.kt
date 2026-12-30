package com.polemarxos.shapewalk

import android.graphics.Bitmap
import android.graphics.Canvas
import androidx.activity.ComponentActivity
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.test.junit4.createAndroidComposeRule
import androidx.compose.ui.unit.Density
import androidx.compose.ui.graphics.asImageBitmap
import com.polemarxos.shapewalk.core.*
import com.polemarxos.shapewalk.ui.*
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.io.File

/** Pictures of the screens, in both languages and with large text, into build/screens. */
@RunWith(RobolectricTestRunner::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
@Config(sdk = [34], application = android.app.Application::class, qualifiers = "w400dp-h866dp-xhdpi")
class Shots {
    @get:Rule val rule = createAndroidComposeRule<ComponentActivity>()

    private val pc get() = L("Home PC", "Υπολογιστής σπιτιού")
    private val devices get() = listOf(Device(Peer("a", pc, "windows"), true))
    private val root = File(System.getProperty("java.io.tmpdir"), "sw-shots").apply { deleteRecursively(); mkdirs() }
    private val photos = File(System.getProperty("photos") ?: "none").listFiles()?.filter { it.extension == "jpg" }?.sorted().orEmpty()
    private fun scan(id: String, name: String, n: Int, sent: Long = 0): Scan {
        val d = File(root, id).apply { mkdirs() }
        for (i in 0 until n) if (photos.isEmpty()) File(d, "%04d.jpg".format(i + 1)).writeText("x") else photos[(i * 3 + id.length) % photos.size].copyTo(File(d, "%04d.jpg".format(i + 1)), true)
        return Scan(d, name, Subject.Object, false, sent).also { it.save() }
    }
    private val picture by lazy { android.graphics.BitmapFactory.decodeFile(photos[5].path).asImageBitmap() }
    private val one get() = scan("1", L("Buddha head", "Κεφάλι του Βούδα"), 56)
    private val few get() = scan("22", L("Room", "Δωμάτιο"), 6, 5)
    private fun guide(low: Int, high: Int) = Guide(Subject.Object).apply { start = 10f; for (i in 0 until low) add(Shot(10f + i * 12f + 3, 20f)); for (i in 0 until high) add(Shot(10f + i * 15f + 3, 50f)) }
    private fun cam(video: Boolean, running: Boolean, g: Guide, h: Shot, hint: String, auto: Boolean = true) = CameraState(video, running, auto, true, g.count(0) + g.count(1), 47, hint, "", g, h, 0, 0, one.files.first(), running)
    @Composable private fun Look(s: CameraState) = CameraScreen(s, {}, {}, {}, {}) { if (photos.isNotEmpty()) androidx.compose.foundation.Image(picture, null, Modifier.fillMaxSize()) }

    private val screens: List<Pair<String, @Composable () -> Unit>> = listOf(
        "home" to { HomeScreen(listOf(one, few), devices, {}, {}, {}, {}) },
        "home-empty" to { HomeScreen(emptyList(), emptyList(), {}, {}, {}, {}, L("Update to ", "Ενημέρωση σε ") + "1.2.0") },
        "new" to { NewScreen({}, {}, {}, {}) },
        "camera" to { Look(cam(false, true, guide(17, 0), Shot(218f, 20f), L("←  Go on to the left", "←  Συνέχισε προς τα αριστερά"))) },
        "camera-hand" to { Look(cam(false, false, guide(30, 9), Shot(150f, 50f), L("This round is done! Hold the phone higher, looking down, and walk around once more.", "Ο γύρος έγινε! Κράτα το κινητό πιο ψηλά, να κοιτάζει προς τα κάτω, και κάνε άλλον έναν γύρο."), false)) },
        "camera-video" to { Look(cam(true, true, guide(30, 24), Shot(150f, 50f), L("All sides are done. Press the tick.", "Έχεις όλες τις πλευρές. Πάτα το τικ."))) },
        "scan" to { ScanScreen(one, null, true, "", {}, {}, {}, {}, {}, {}, {}, {}, {}) },
        "scan-sending" to { ScanScreen(few, Sending(few.dir.path, pc, com.polemarxos.shapewalk.core.State.Running, "", 91_000_000, 240_000_000), true, "", {}, {}, {}, {}, {}, {}, {}, {}, {}) },
        "computer" to { ComputerScreen(devices, false, "", false, true, {}, {}, {}) },
        "settings" to { SettingsScreen("", "1.0.0", {}, {}, {}) },
        "need-camera" to { NeedCamera({}, {}) },
    )

    @Test fun shots() {
        val dir = File(System.getProperty("outDir") ?: "build/screens").apply { mkdirs() }
        var now by mutableStateOf<Triple<Int, Float, Boolean>?>(null)
        rule.mainClock.autoAdvance = false
        rule.setContent {
            now?.let { (i, font, greek) ->
                key(i, font, greek) { CompositionLocalProvider(LocalDensity provides Density(LocalDensity.current.density, font)) { ShapeWalkTheme { Box(Modifier.fillMaxSize().background(C.Bg)) { screens[i].second() } } } }
            }
        }
        for ((g, font) in listOf(false to 1f, true to 1f, true to 1.4f)) for (i in screens.indices) {
            Lang.greek = g
            now = Triple(i, font, g)
            androidx.compose.runtime.snapshots.Snapshot.sendApplyNotifications()
            repeat(if (photos.isEmpty()) 3 else 8) { Thread.sleep(if (photos.isEmpty()) 0 else 60); rule.mainClock.advanceTimeBy(400); rule.waitForIdle() }
            rule.runOnIdle {
                // a dialog is a window of its own
                val v = org.robolectric.shadows.ShadowDialog.getLatestDialog()?.takeIf { it.isShowing }?.window?.decorView ?: rule.activity.window.decorView
                val b = Bitmap.createBitmap(v.width, v.height, Bitmap.Config.ARGB_8888)
                v.draw(Canvas(b))
                File(dir, "${if (g) "el" else "en"}${if (font > 1) "-big" else ""}-${screens[i].first}.png").outputStream().use { b.compress(Bitmap.CompressFormat.PNG, 90, it) }
            }
        }
        Lang.greek = false
    }
}
