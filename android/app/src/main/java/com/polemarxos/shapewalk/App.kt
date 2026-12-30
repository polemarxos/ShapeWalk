package com.polemarxos.shapewalk

import android.app.Application
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.wifi.WifiManager
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.PowerManager
import com.polemarxos.shapewalk.core.*
import com.polemarxos.shapewalk.core.State
import kotlinx.coroutines.flow.MutableStateFlow
import java.io.File
import java.io.IOException

data class Device(val peer: Peer, val online: Boolean)
/** One scan on its way to the computer. [folder]: which scan. */
data class Sending(val folder: String, val device: String, val state: State, val error: String, val done: Long, val total: Long) {
    val isOver get() = state == State.Done || state == State.Failed || state == State.Cancelled
}

/** The connection with the computers. This phone only sends: nothing is ever received. */
object Hub : Questions, Node.Listener {
    lateinit var app: Application
    lateinit var prefs: Prefs
    lateinit var node: Node
    private lateinit var lan: PhoneLan
    private val main = Handler(Looper.getMainLooper())
    @Volatile private var current: Pair<String, Transfer>? = null

    val devices = MutableStateFlow(emptyList<Device>())
    val sending = MutableStateFlow<Sending?>(null)
    val network = MutableStateFlow(true)

    fun start(a: Application) {
        app = a
        prefs = Prefs(a)
        Lang.use(prefs.language)
        Log.open(File(a.filesDir, "log.txt"))
        lan = PhoneLan(a) { if (::node.isInitialized) node.networkChanged(); network.value = lan.hasNetwork }
        node = Node(DeviceKey.load(), prefs, this, lan, { throw IOException("This phone doesn't receive") }, log = Log::write)
        node.listener = this
        node.start()
        network.value = lan.hasNetwork
        peersChanged()
    }

    override fun peersChanged() { devices.value = prefs.peers.map { Device(it, node.isOnline(it)) } }
    override fun paired(p: Peer) = peersChanged()
    override fun sameCode(name: String, code: String, stop: Stop) = false
    override fun receive(name: String, title: String, files: Int, bytes: Long, stop: Stop) = false
    override fun transferChanged(t: Transfer) {
        val c = current?.takeIf { it.second === t } ?: return
        sending.value = Sending(c.first, t.peer.name, t.state, t.error, t.done, t.total)
        main.post { SendService.update(app) }
        if (t.state == State.Done && t.filesFailed == 0) Scan.read(File(c.first))?.with(sent = System.currentTimeMillis())
    }

    val isBusy get() = current?.second?.isOver == false

    fun send(p: Peer, s: Scan) {
        if (isBusy) return
        val t = node.send(p, s.name) { s.items() }
        current = s.dir.path to t
        transferChanged(t)
    }
    fun cancel() { current?.second?.cancel() }
}

class App : Application() {
    companion object {
        private var shown = 0
        private var multicast: WifiManager.MulticastLock? = null
        val visible get() = shown > 0
        fun onStart(c: Context) {
            if (shown++ > 0) return
            multicast = (multicast ?: c.applicationContext.getSystemService(WifiManager::class.java)?.createMulticastLock("shapewalk")?.apply { setReferenceCounted(false) })?.apply { acquire() }
            Hub.node.watching = true
        }
        fun onStop() {
            if (--shown > 0) return
            multicast?.release()
            Hub.node.watching = false
        }
    }

    override fun onCreate() {
        super.onCreate()
        val old = Thread.getDefaultUncaughtExceptionHandler()
        Hub.start(this)
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel("sending", L("Sending to the computer", "Αποστολή στον υπολογιστή"), NotificationManager.IMPORTANCE_LOW))
        Thread.setDefaultUncaughtExceptionHandler { t, e -> Log.write("Crash: " + e.stackTraceToString().take(1400)); old?.uncaughtException(t, e) }
    }
}

fun status(s: Sending): String = when (s.state) {
    State.Connecting, State.Asking -> L("Looking for ", "Αναζήτηση: ") + s.device + "..."
    State.Reconnecting -> L("Connection lost. It continues by itself when the Wi-Fi is back.", "Χάθηκε η σύνδεση. Συνεχίζει μόνο του όταν επανέλθει το Wi-Fi.")
    State.Running -> L("Sending to ", "Αποστολή: ") + s.device + "  ·  " + Names.size(s.done) + L(" of ", " από ") + Names.size(s.total)
    State.Done -> L("Sent. It has opened as a new model on ", "Στάλθηκε. Άνοιξε ως νέο μοντέλο: ") + s.device
    State.Cancelled -> L("Cancelled", "Ακυρώθηκε")
    State.Failed -> explain(s.error)
}

/** Keeps the app alive while photos are on their way. */
class SendService : Service() {
    private var wake: PowerManager.WakeLock? = null
    private var wifi: WifiManager.WifiLock? = null

    override fun onBind(i: Intent?): IBinder? = null
    override fun onStartCommand(i: Intent?, flags: Int, id: Int): Int { here = this; show(); if (!Hub.isBusy) stopSelf(); return START_NOT_STICKY }

    private fun note(): Notification {
        val s = Hub.sending.value
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK), PendingIntent.FLAG_IMMUTABLE)
        val b = Notification.Builder(this, "sending").setSmallIcon(R.drawable.ic_mono).setColor(0xFF2F86D6.toInt()).setContentIntent(open).setContentTitle("ShapeWalk").setOngoing(true).setOnlyAlertOnce(true).setShowWhen(false)
        if (s != null) b.setContentText(status(s)).setProgress(1000, if (s.total > 0) (s.done * 1000 / s.total).toInt() else 0, s.state != State.Running)
        return b.build()
    }

    private fun show() {
        try { startForeground(1, note(), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE) } catch (e: Exception) { Log.write("The service can't stay: $e"); stopSelf(); return }
        if (wake == null) {
            wake = getSystemService(PowerManager::class.java).newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "shapewalk:send").apply { setReferenceCounted(false); acquire(3 * 3600_000L) }
            @Suppress("DEPRECATION") val mode = WifiManager.WIFI_MODE_FULL_HIGH_PERF
            wifi = applicationContext.getSystemService(WifiManager::class.java)?.createWifiLock(mode, "shapewalk:send")?.apply { setReferenceCounted(false); acquire() }
        }
    }
    override fun onDestroy() { wake?.release(); wifi?.release(); if (here === this) here = null; super.onDestroy() }

    companion object {
        private var here: SendService? = null
        fun update(c: Context) {
            val s = here
            if (!Hub.isBusy) { s?.stopSelf(); return }
            if (s != null) { s.show(); return }
            if (!App.visible) return          // Android allows starting it only from the screen
            try { c.startForegroundService(Intent(c, SendService::class.java)) } catch (e: Exception) { Log.write("The service didn't start: $e") }
        }
    }
}
