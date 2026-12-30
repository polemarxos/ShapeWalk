package com.polemarxos.shapewalk

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.view.HapticFeedbackConstants
import android.view.WindowManager
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.view.PreviewView
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.lifecycleScope
import com.journeyapps.barcodescanner.CaptureActivity
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import com.polemarxos.shapewalk.core.*
import com.polemarxos.shapewalk.ui.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.IOException

class ScanActivity : CaptureActivity()

class MainActivity : ComponentActivity() {
    private var screen by mutableStateOf("home")
    private var scans by mutableStateOf(emptyList<Scan>())
    private var scan by mutableStateOf<Scan?>(null)
    private var video by mutableStateOf(false)
    private var newer by mutableStateOf("")
    private var updating by mutableStateOf("")
    private var allowing = false
    private var looked = 0L
    private var looking: kotlinx.coroutines.Job? = null
    private var tick by mutableIntStateOf(0)
    private var note by mutableStateOf("")
    private var joinBusy by mutableStateOf(false)
    private var joinText by mutableStateOf("")
    private var joinFailed by mutableStateOf(false)
    private var pickComputer by mutableStateOf(false)
    private var afterJoin = false
    private var plan: Plan? = null
    private var shooter: Shooter? = null

    private val cameraAllowed = registerForActivityResult(ActivityResultContracts.RequestPermission()) { ok ->
        tick++
        if (!ok && !shouldShowRequestPermissionRationale(Manifest.permission.CAMERA))
            startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", packageName, null)))
    }
    private val notes = registerForActivityResult(ActivityResultContracts.RequestPermission()) {}
    private val gallery = registerForActivityResult(ActivityResultContracts.PickMultipleVisualMedia()) { uris -> if (uris.isNotEmpty()) import(uris) else plan = null }
    private val qr = registerForActivityResult(ScanContract()) { r -> r.contents?.let(::join) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge(SystemBarStyle.dark(0), SystemBarStyle.dark(0))
        // left behind when the phone closed the app with the camera open
        if (savedInstanceState == null || scan == null) Scans.all(this).filter { it.files.isEmpty() }.forEach(Scans::delete)
        reload()
        setContent { ShapeWalkTheme { tick.let { Content() } } }
    }
    override fun onStart() { super.onStart(); App.onStart(this); reload(); lookForUpdate() }
    override fun onResume() {
        super.onResume()
        // back from the settings, where installing was just allowed
        if (allowing) { allowing = false; if (Updater.canInstall(this)) update() }
    }
    override fun onStop() { super.onStop(); looking?.cancel(); App.onStop() }

    private fun reload() { scans = Scans.all(this); scan = scan?.let { Scan.read(it.dir) } }
    /** Every half hour while the app is open; without internet, again after a minute. */
    private fun lookForUpdate() {
        looking?.cancel()
        looking = lifecycleScope.launch {
            while (newer == "") {
                val now = android.os.SystemClock.elapsedRealtime()
                if (looked == 0L || now - looked >= 1_800_000) try {
                    newer = withContext(Dispatchers.IO) { Updater.newer() } ?: ""
                    looked = now
                } catch (e: IOException) { Log.write("Could not look for updates: $e") }
                kotlinx.coroutines.delay(60_000)
            }
        }
    }

    /** Downloads the new version and opens Android's installer. */
    private fun update() {
        if (updating != "" || newer == "") return
        if (Hub.isBusy) return toast(L("Wait until the photos have been sent, then update.", "Περίμενε να σταλούν οι φωτογραφίες και μετά κάνε την ενημέρωση."))
        if (!Updater.canInstall(this)) {
            toast(L("Allow ShapeWalk to install its updates, then come back.", "Επίτρεψε στο ShapeWalk να εγκαθιστά τις ενημερώσεις του και γύρνα πίσω."))
            allowing = true
            startActivity(Updater.allowIntent(this))
            return
        }
        updating = "0%"
        lifecycleScope.launch {
            try {
                val f = withContext(Dispatchers.IO) { Updater.download(applicationContext, newer) { updating = "$it%" } }
                startActivity(Updater.installIntent(this@MainActivity, f))
            } catch (e: Exception) {
                if (e is kotlinx.coroutines.CancellationException) throw e
                Log.write("The update failed: $e")
                toast(L("The update didn't work. Check the internet and try again.", "Η ενημέρωση δεν έγινε. Έλεγξε το internet και δοκίμασε ξανά."))
            } finally { updating = "" }
        }
    }
    private fun toast(t: String) = Toast.makeText(this, t, Toast.LENGTH_LONG).show()
    private fun hasCamera() = checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

    private fun create(p: Plan): Boolean = try { scan = Scans.create(this, p.name, p.subject, p.turntable); true } catch (e: IOException) { Log.write("$e"); toast(L("The phone is full.", "Το κινητό είναι γεμάτο.")); false }

    private fun shoot(film: Boolean) { video = film; screen = "camera" }

    /** Back from the camera: a scan without photos is not kept. */
    private fun cameraDone() {
        val s = scan?.let { Scan.read(it.dir) }
        if (s == null || s.files.isEmpty()) { s?.let(Scans::delete); scan = null; screen = "home" } else { scan = s; screen = "scan" }
        reload()
    }

    private fun import(uris: List<Uri>) {
        plan?.let { if (!create(it)) return }
        plan = null
        val s = scan ?: return
        screen = "scan"
        note = L("Copying from the gallery...", "Αντιγραφή από τη συλλογή...")
        lifecycleScope.launch {
            val bad = withContext(Dispatchers.IO) { Scans.import(applicationContext, s, uris) }
            note = ""
            reload()
            if (bad > 0) toast(L("$bad could not be read.", "$bad δεν διαβάστηκαν."))
        }
    }
    private fun openGallery() = gallery.launch(PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageAndVideo))

    private fun join(text: String) {
        joinBusy = true; joinText = ""; joinFailed = false
        lifecycleScope.launch {
            val e = withContext(Dispatchers.IO) { try { Hub.node.pairWithQr(text); "" } catch (e: ProtocolException) { e.code } catch (e: Exception) { Log.write("Connecting failed: $e"); "error" } }
            joinBusy = false; joinFailed = e != ""
            joinText = if (e == "") L("Connected!", "Συνδέθηκε!") else explain(e)
            if (e == "" && afterJoin && scan != null) { afterJoin = false; screen = "scan"; send() }
        }
    }

    private fun send() {
        if (scan == null) return
        val all = Hub.devices.value
        val on = all.filter { it.online }
        when {
            all.isEmpty() -> { afterJoin = true; joinText = ""; screen = "computer" }
            all.size == 1 -> send(all[0].peer)
            on.size == 1 -> send(on[0].peer)
            else -> pickComputer = true
        }
    }
    private fun send(p: Peer) {
        if (Build.VERSION.SDK_INT >= 33 && checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED) notes.launch(Manifest.permission.POST_NOTIFICATIONS)
        scan?.let { Hub.send(p, it) }
    }

    @Composable
    private fun Content() {
        val devices by Hub.devices.collectAsState()
        val sending by Hub.sending.collectAsState()
        val network by Hub.network.collectAsState()
        LaunchedEffect(sending?.state) { if (sending?.isOver == true) reload() }
        BackHandler(screen != "home") {
            when (screen) { "camera" -> shooter?.finish(::cameraDone) ?: cameraDone(); "computer" -> { screen = if (afterJoin && scan != null) "scan" else "home"; afterJoin = false }; else -> { screen = "home"; scan = null; reload() } }
        }
        when (screen) {
            "home" -> HomeScreen(scans, devices, { screen = "new" }, { scan = it; screen = "scan" }, { joinText = ""; screen = "computer" }, { screen = "settings" }, 
                if (newer == "") "" else if (updating != "") L("Downloading ", "Λήψη ") + updating else L("Update to ", "Ενημέρωση σε ") + newer, ::update)
            "new" -> NewScreen({ screen = "home" }, { if (create(it)) shoot(false) }, { if (create(it)) shoot(true) }, { plan = it; openGallery() })
            "camera" -> scan?.let { s -> if (hasCamera()) key(s.dir, video) { Finder(s, video) } else NeedCamera({ cameraAllowed.launch(Manifest.permission.CAMERA) }, ::cameraDone) }
            "scan" -> scan?.let { s ->
                ScanScreen(s, sending, network, note, { screen = "home"; scan = null; reload() }, { shoot(false) }, { shoot(true) }, ::openGallery,
                    { it.delete(); reload() }, { Scans.delete(s); scan = null; screen = "home"; reload() }, { scan = s.with(name = it); reload() }, ::send, Hub::cancel)
                if (pickComputer) PickComputer(devices, { pickComputer = false }) { pickComputer = false; send(it) }
            }
            "computer" -> ComputerScreen(devices, joinBusy, joinText, joinFailed, network, { screen = if (afterJoin && scan != null) "scan" else "home"; afterJoin = false },
                { qr.launch(ScanOptions().setCaptureActivity(ScanActivity::class.java).setDesiredBarcodeFormats(ScanOptions.QR_CODE).setBeepEnabled(false).setOrientationLocked(true).setPrompt(L("The QR code in ShapeWalk on the computer", "Το QR στο ShapeWalk του υπολογιστή"))) }, { Hub.node.forget(it) })
            "settings" -> SettingsScreen(Hub.prefs.language, BuildConfig.VERSION_NAME, { screen = "home" }, { Hub.prefs.language = it; Lang.use(it); tick++ }) {
                startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, "ShapeWalk ${BuildConfig.VERSION_NAME}, ${Build.MANUFACTURER} ${Build.MODEL}, Android ${Build.VERSION.RELEASE}\n" + Log.text().takeLast(60_000)), null))
            }
        }
    }

    @Composable
    private fun Finder(s: Scan, film: Boolean) {
        val view = LocalView.current
        val shooter = remember { Shooter(applicationContext, s, film).also { shooter = it } }
        DisposableEffect(Unit) {
            window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
            onDispose { window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON); shooter.close(); this@MainActivity.shooter = null }
        }
        LaunchedEffect(shooter.taken) { if (shooter.taken > 0) view.performHapticFeedback(HapticFeedbackConstants.CLOCK_TICK) }
        CameraScreen(CameraState(film, shooter.running, shooter.auto, shooter.ready, shooter.count, shooter.seconds, shooter.hint, shooter.broken, shooter.guide.takeIf { shooter.hasSensors }, shooter.here, shooter.version, shooter.taken, shooter.scan.photos.lastOrNull(), shooter.locked),
            shooter::press, shooter::chooseAuto, shooter::relock, { shooter.finish(::cameraDone) }) {
            AndroidView({ c -> PreviewView(c).apply { scaleType = PreviewView.ScaleType.FIT_START; implementationMode = PreviewView.ImplementationMode.COMPATIBLE; shooter.open(this@MainActivity, this) } }, Modifier.fillMaxSize().statusBarsPadding())
        }
    }
}
