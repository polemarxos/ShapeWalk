package com.polemarxos.shapewalk

import android.content.Context
import android.graphics.BitmapFactory
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import android.hardware.camera2.CaptureRequest
import android.os.Handler
import android.os.Looper
import android.util.Size
import android.view.OrientationEventListener
import android.view.Surface
import androidx.camera.camera2.interop.Camera2CameraControl
import androidx.camera.camera2.interop.CaptureRequestOptions
import androidx.camera.camera2.interop.ExperimentalCamera2Interop
import androidx.camera.core.*
import androidx.camera.core.resolutionselector.AspectRatioStrategy
import androidx.camera.core.resolutionselector.ResolutionSelector
import androidx.camera.core.resolutionselector.ResolutionStrategy
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.video.*
import androidx.camera.view.PreviewView
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.lifecycle.LifecycleOwner
import com.polemarxos.shapewalk.core.*
import java.io.File
import java.util.concurrent.Executors
import kotlin.math.abs
import kotlin.math.sqrt

/** Takes the photos of one scan: watches where the camera points, decides when, and throws shaken photos away. All of it on the main thread. */
class Shooter(private val c: Context, start: Scan, val video: Boolean) : SensorEventListener {
    companion object {
        /** Only for the device test: an emulator can't walk around. */
        @Volatile internal var pretend: (() -> Shot)? = null
        private const val FAST = 0.75f              // radians per second
        private const val PLATE_MS = 1500L          // turntable: a photo every so often
        private const val ROOM_STEP = 0.2f          // a fifth of the picture is new
    }

    var scan by mutableStateOf(start); private set
    val guide = Guide(start.subject)
    /** Bumped when the map has to be drawn again. */
    var version by mutableIntStateOf(0); private set
    var here by mutableStateOf<Shot?>(null); private set
    var running by mutableStateOf(false); private set
    var auto by mutableStateOf(Hub.prefs.auto); private set
    var ready by mutableStateOf(false); private set
    var locked by mutableStateOf(false); private set
    var broken by mutableStateOf(""); private set
    var hint by mutableStateOf(""); private set
    /** Bumped with every photo, for the short flash of the frame. */
    var taken by mutableIntStateOf(0); private set
    var count by mutableIntStateOf(start.files.size); private set
    var seconds by mutableIntStateOf(0); private set

    private val main = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private val sensors = c.getSystemService(SensorManager::class.java)
    private val rotation = sensors?.getDefaultSensor(Sensor.TYPE_GAME_ROTATION_VECTOR) ?: sensors?.getDefaultSensor(Sensor.TYPE_ROTATION_VECTOR)
    private val gyro = sensors?.getDefaultSensor(Sensor.TYPE_GYROSCOPE)
    val hasSensors = rotation != null
    private var speed = 0f
    private var provider: ProcessCameraProvider? = null
    private var camera: Camera? = null
    private var photo: ImageCapture? = null
    private var film: VideoCapture<Recorder>? = null
    private var recording: Recording? = null
    private var busy = false
    private var locking = false
    private var lastAt = 0L
    private var frame: Grey? = null
    private var lastPhotoFrame: Grey? = null
    private var light = 128f
    private val blur = BlurCheck()
    private var shaken = 0
    private var shotAt: Shot? = null
    private var message = ""
    private var messageUntil = 0L
    private var closed = false
    private var turnedTo = Surface.ROTATION_0
    private var view: PreviewView? = null

    private val upright = object : OrientationEventListener(c) {
        override fun onOrientationChanged(o: Int) {
            // one direction for the whole scan: photos of different shapes would confuse the computer
            if (o == ORIENTATION_UNKNOWN || running || count > 0) return
            turnedTo = when (o) { in 60..120 -> Surface.ROTATION_270; in 150..210 -> Surface.ROTATION_180; in 240..300 -> Surface.ROTATION_90; else -> Surface.ROTATION_0 }
        }
    }

    // ---- the camera ----

    fun open(owner: LifecycleOwner, v: PreviewView) {
        view = v
        rotation?.let { sensors?.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
        gyro?.let { sensors?.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
        upright.enable()
        val f = ProcessCameraProvider.getInstance(c)
        f.addListener({
            if (closed) return@addListener
            try {
                val p = f.get(); provider = p
                p.unbindAll()
                val preview = Preview.Builder().build().also { it.surfaceProvider = v.surfaceProvider }
                camera = if (video) {
                    val q = QualitySelector.from(Quality.UHD, FallbackStrategy.lowerQualityOrHigherThan(Quality.UHD))
                    film = VideoCapture.withOutput(Recorder.Builder().setQualitySelector(q).build())
                    p.bindToLifecycle(owner, CameraSelector.DEFAULT_BACK_CAMERA, preview, film)
                } else {
                    // about 12 megapixels: more only makes the computer slower
                    val size = ResolutionSelector.Builder().setAspectRatioStrategy(AspectRatioStrategy.RATIO_4_3_FALLBACK_AUTO_STRATEGY)
                        .setResolutionStrategy(ResolutionStrategy(Size(4000, 3000), ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER)).build()
                    photo = ImageCapture.Builder().setCaptureMode(ImageCapture.CAPTURE_MODE_MAXIMIZE_QUALITY).setJpegQuality(95).setFlashMode(ImageCapture.FLASH_MODE_OFF).setResolutionSelector(size).build()
                    val look = ImageAnalysis.Builder().setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                        .setResolutionSelector(ResolutionSelector.Builder().setResolutionStrategy(ResolutionStrategy(Size(640, 480), ResolutionStrategy.FALLBACK_RULE_CLOSEST_HIGHER_THEN_LOWER)).build()).build()
                    look.setAnalyzer(worker, ::look)
                    p.bindToLifecycle(owner, CameraSelector.DEFAULT_BACK_CAMERA, preview, photo, look)
                }
                ready = true
            } catch (e: Exception) {
                Log.write("The camera didn't open: $e")
                broken = L("The camera didn't open. Close other apps that use it and try again.", "Η κάμερα δεν άνοιξε. Κλείσε άλλες εφαρμογές που τη χρησιμοποιούν και δοκίμασε ξανά.")
            }
        }, ContextCompat.getMainExecutor(c))
        main.post(beat)
    }

    fun close() {
        if (closed) return
        closed = true
        running = false
        recording?.stop(); recording = null
        main.removeCallbacks(beat)
        sensors?.unregisterListener(this)
        upright.disable()
        // a photo or video that is being written ends first
        main.postDelayed({ provider?.unbindAll(); worker.shutdown() }, if (video || busy) 700 else 0)
    }

    /** Same light, colours and focus in all photos, or the model gets stains. */
    @androidx.annotation.OptIn(ExperimentalCamera2Interop::class)
    private fun lock(then: () -> Unit) {
        val cam = camera; val v = view
        if (cam == null || v == null) return
        locking = true
        say(L("Hold still...", "Μείνε ακίνητος..."), 3000)
        val room = scan.subject == Subject.Room
        fun freeze() {
            if (closed) return
            val o = CaptureRequestOptions.Builder().setCaptureRequestOption(CaptureRequest.CONTROL_AWB_LOCK, true)
            // in a room the light really is different from corner to corner
            if (!room) o.setCaptureRequestOption(CaptureRequest.CONTROL_AE_LOCK, true)
            try { Camera2CameraControl.from(cam.cameraControl).setCaptureRequestOptions(o.build()) } catch (e: Exception) { Log.write("The light could not be locked: $e") }
            main.postDelayed({ if (!closed) { locking = false; locked = true; messageUntil = 0; then() } }, 350)
        }
        if (room || v.width == 0) { main.postDelayed(::freeze, 500); return }
        val middle = minOf(v.height.toFloat(), v.width * if (video) 16f / 9 else 4f / 3) / 2          // of the picture, which starts at the top
        val a = FocusMeteringAction.Builder(v.meteringPointFactory.createPoint(v.width / 2f, middle), FocusMeteringAction.FLAG_AF or FocusMeteringAction.FLAG_AE).disableAutoCancel().build()
        var went = false
        val once = { if (!went) { went = true; main.postDelayed(::freeze, 600) } }
        try { cam.cameraControl.startFocusAndMetering(a).addListener({ once() }, ContextCompat.getMainExecutor(c)) } catch (_: Exception) { once() }
        main.postDelayed({ once() }, 3000)
    }

    /** The distance or the light has changed. */
    @androidx.annotation.OptIn(ExperimentalCamera2Interop::class)
    fun relock() {
        val cam = camera ?: return
        if (locking || recording != null) return
        try { Camera2CameraControl.from(cam.cameraControl).clearCaptureRequestOptions(); cam.cameraControl.cancelFocusAndMetering() } catch (_: Exception) {}
        locked = false
        lock {}
    }

    // ---- the big button ----

    fun chooseAuto(on: Boolean) { auto = on; Hub.prefs.auto = on; if (!on) running = false }

    fun press() {
        if (!ready || locking || closed || ending) return
        if (video) { if (recording == null) startFilm() else stopFilm(); return }
        if (!auto) { if (!locked) lock { shoot(true) } else shoot(true); return }
        if (running) { running = false; return }
        lock0 { running = true; lastAt = 0 }
    }
    private fun lock0(then: () -> Unit) = if (locked) then() else lock(then)

    private fun startFilm() = lock0 {
        val f = scan.next("mp4")
        film?.targetRotation = turnedTo
        try {
            recording = film!!.output.prepareRecording(c, FileOutputOptions.Builder(f).build()).start(ContextCompat.getMainExecutor(c)) { e ->
                when (e) {
                    is VideoRecordEvent.Start -> { running = true; seconds = 0 }
                    is VideoRecordEvent.Status -> seconds = (e.recordingStats.recordedDurationNanos / 1_000_000_000).toInt()
                    is VideoRecordEvent.Finalize -> {
                        running = false; recording = null
                        if (e.hasError() && f.length() < 100_000) { Log.write("The video failed: ${e.error}"); f.delete(); say(L("The video was not saved.", "Το βίντεο δεν αποθηκεύτηκε."), 4000) }
                        refresh()
                    }
                }
            }
        } catch (e: Exception) { Log.write("The video didn't start: $e"); say(L("The video didn't start.", "Το βίντεο δεν ξεκίνησε."), 4000) }
    }
    private fun stopFilm() { recording?.stop() }

    /** Closes only after the last photo or the video has been written. */
    fun finish(then: () -> Unit) {
        if (ending) return
        ending = true
        running = false
        recording?.stop()
        val until = now() + 8000
        fun look() { if (closed || (!busy && recording == null) || now() > until) then() else main.postDelayed(::look, 100) }
        look()
    }
    private var ending = false

    private fun refresh() { Scan.read(scan.dir)?.let { scan = it }; count = scan.files.size }

    // ---- photos ----

    private fun shoot(byHand: Boolean) {
        val cap = photo ?: return
        if (busy || closed || ending) return
        busy = true
        val s = here
        shotAt = s
        val at = frame
        val target = scan.next("jpg")
        val part = File(scan.dir, "photo.part")
        cap.targetRotation = turnedTo
        cap.takePicture(ImageCapture.OutputFileOptions.Builder(part).build(), worker, object : ImageCapture.OnImageSavedCallback {
            override fun onImageSaved(o: ImageCapture.OutputFileResults) {
                val sharp = sharpnessOf(part)
                main.post { saved(part, target, sharp, s, at, byHand) }
            }
            override fun onError(e: ImageCaptureException) {
                Log.write("A photo failed: $e")
                part.delete()
                main.post { busy = false; lastAt = now(); say(L("The photo was not taken. Is the phone full?", "Η φωτογραφία δεν βγήκε. Μήπως γέμισε το κινητό;"), 3000) }
            }
        })
    }

    private fun sharpnessOf(f: File): Double {
        val o = BitmapFactory.Options().apply { inJustDecodeBounds = true }
        BitmapFactory.decodeFile(f.path, o)
        var n = 1
        while (maxOf(o.outWidth, o.outHeight) / (n * 2) >= 1000) n *= 2
        val b = BitmapFactory.decodeFile(f.path, BitmapFactory.Options().apply { inSampleSize = n }) ?: return 0.0
        val d = IntArray(b.width * b.height)
        b.getPixels(d, 0, b.width, 0, 0, b.width, b.height)
        for (i in d.indices) { val p = d[i]; d[i] = ((p shr 16 and 255) * 77 + (p shr 8 and 255) * 150 + (p and 255) * 29) shr 8 }
        return Grey(b.width, b.height, d).sharpness().also { b.recycle() }
    }

    private fun saved(part: File, target: File, sharp: Double, s: Shot?, at: Grey?, byHand: Boolean) {
        busy = false
        lastAt = now()
        if (blur.isBlurry(sharp)) {
            // twice at the same place: this side simply has little detail
            if (++shaken < 3) {
                part.delete()
                say(if (byHand) L("Shaken photo, not kept. Hold still and press again.", "Κουνήθηκε και δεν κρατήθηκε. Μείνε ακίνητος και ξαναπάτα.") else L("Shaken photo. I take it again, move more slowly.", "Κουνήθηκε. Την ξαναβγάζω, πήγαινε πιο αργά."), 2500)
                return
            }
            blur.accept(sharp)
        }
        shaken = 0
        if (!part.renameTo(target)) { Log.write("A photo could not be renamed"); return }
        lastPhotoFrame = at
        if (scan.turntable) here?.let { guide.addNext(it.down) } else s?.let { guide.add(it) }
        taken++
        version++
        refresh()
    }

    // ---- where the phone points ----

    private val matrix = FloatArray(9)
    override fun onSensorChanged(e: SensorEvent) {
        if (e.sensor.type == Sensor.TYPE_GYROSCOPE) {
            val v = sqrt(e.values[0] * e.values[0] + e.values[1] * e.values[1] + e.values[2] * e.values[2])
            speed = speed * 0.8f + v * 0.2f
            return
        }
        SensorManager.getRotationMatrixFromVector(matrix, e.values)
        val s = pretend?.invoke() ?: cameraDirection(matrix)
        here = s
        if (guide.rings.isEmpty()) return
        if (video && running && !scan.turntable && guide.wants(s)) { guide.add(s); version++ }
    }
    override fun onAccuracyChanged(s: Sensor?, a: Int) {}

    // ---- the preview picture ----

    private fun look(i: ImageProxy) = i.use {
        val p = i.planes[0]
        val b = p.buffer
        val g = IntArray(64 * 48)
        for (y in 0 until 48) for (x in 0 until 64) {
            // four points of every block are enough
            var s = 0
            for (k in 0..3) s += b.get(((y * 2 + k / 2) * i.height / 96) * p.rowStride + ((x * 2 + k % 2) * i.width / 128) * p.pixelStride).toInt() and 255
            g[y * 64 + x] = s / 4
        }
        val f = Grey(64, 48, g)
        val m = f.mean
        // only a room is measured by the picture
        val far = if (guide.rings.isEmpty()) lastPhotoFrame?.let { f.moved(it) } ?: 1f else 0f
        main.post { frame = f; light = light * 0.8f + m * 0.2f; moved = far }
        Unit
    }
    private var moved = 1f

    // ---- ten times a second ----

    private val beat = object : Runnable {
        override fun run() {
            if (closed) return
            think()
            main.postDelayed(this, 100)
        }
    }

    private fun think() {
        val s = here
        if (running && !video && !busy && !locking) {
            val calm = speed < FAST
            val go = when {
                scan.turntable -> now() - lastAt > PLATE_MS && (s == null || guide.ringOf(s.down).let { it < 0 || !guide.isDone(it) })
                guide.rings.isEmpty() -> calm && moved > ROOM_STEP && now() - lastAt > 600
                s == null -> calm && now() - lastAt > 2000          // no sensors: every two seconds
                else -> calm && guide.wants(s) && now() - lastAt > 250
            }
            if (go) shoot(false)
        }
        // the next side is already passing by while the last photo is still being taken
        val last = shotAt
        if (running && busy && !scan.turntable && s != null && last != null && guide.rings.isNotEmpty() && guide.wants(s) && abs(turn(last.heading, s.heading)) > 20) say(L("More slowly", "Πιο αργά"), 1000)
        hint = words(s)
    }

    private fun say(t: String, ms: Long) { message = t; messageUntil = now() + ms; hint = t }

    private fun words(s: Shot?): String {
        if (now() < messageUntil) return message
        if (!ready) return ""
        if (!video && light < 35) return L("Too dark. Turn on more light.", "Πολύ σκοτεινά. Άναψε περισσότερο φως.")
        val ring = if (s != null && guide.rings.isNotEmpty()) guide.ringOf(s.down) else -1
        if (!running && !(count > 0 && !auto && !video)) return when {
            guide.allDone -> L("All sides are done. Press the tick.", "Έχεις όλες τις πλευρές. Πάτα το τικ.")
            count > 0 && !video -> L("Paused. Press the button to go on.", "Σε παύση. Πάτα το κουμπί για συνέχεια.")
            scan.turntable -> L("Put the phone on a stand, the object on a plate, and press the button.", "Στήριξε το κινητό, βάλε το αντικείμενο σε περιστρεφόμενη βάση και πάτα το κουμπί.")
            scan.subject == Subject.Room -> L("Stand with your back to a wall and press the button.", "Στάσου με την πλάτη σε έναν τοίχο και πάτα το κουμπί.")
            else -> L("Put it in the middle, filling most of the picture, and press the button.", "Βάλ' το στη μέση, να πιάνει τη μεγαλύτερη εικόνα, και πάτα το κουμπί.")
        }
        if (running && speed > FAST) return L("More slowly", "Πιο αργά")
        if (scan.turntable) return if (ring >= 0 && guide.isDone(ring)) higher(ring, true) else L("Turn the object slowly, one full turn in about a minute.", "Γύριζε το αντικείμενο αργά, έναν πλήρη γύρο σε περίπου ένα λεπτό.")
        if (scan.subject == Subject.Room) return L("Walk sideways along the walls, looking across the room. Don't turn on the spot.", "Περπάτα στο πλάι κατά μήκος των τοίχων, κοιτώντας απέναντι. Μη γυρίζεις επί τόπου.")
        if (s == null) return L("Walk slowly around it.", "Περπάτα αργά γύρω του.")
        if (guide.allDone) return L("All sides are done. Press the tick.", "Έχεις όλες τις πλευρές. Πάτα το τικ.")
        if (ring >= 0 && guide.isDone(ring)) return higher(ring, false)
        val gap = guide.toNextGap(s) ?: return ""
        if (guide.count(ring.coerceAtLeast(0)) == 0) return L("Walk slowly around it, always looking at it.", "Περπάτα αργά γύρω του, κοιτώντας το πάντα.")
        return if (gap < 0) L("Go on to the right  →", "Συνέχισε προς τα δεξιά  →") else L("←  Go on to the left", "←  Συνέχισε προς τα αριστερά")
    }

    /** This height is finished: which one is missing? */
    private fun higher(ring: Int, plate: Boolean): String {
        val next = guide.rings.indices.firstOrNull { guide.rings[it].needed && !guide.isDone(it) } ?: return L("All sides are done. Press the tick.", "Έχεις όλες τις πλευρές. Πάτα το τικ.")
        val walk = if (plate) L("and turn it once more.", "και γύρισέ το άλλη μία φορά.") else L("and walk around once more.", "και κάνε άλλον έναν γύρο.")
        return (if (next > ring) L("This round is done! Hold the phone higher, looking down, ", "Ο γύρος έγινε! Κράτα το κινητό πιο ψηλά, να κοιτάζει προς τα κάτω, ")
        else L("This round is done! Hold the phone lower ", "Ο γύρος έγινε! Κράτα το κινητό πιο χαμηλά ")) + walk
    }
}
