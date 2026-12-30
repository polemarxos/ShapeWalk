package com.polemarxos.shapewalk.core

import java.io.Closeable
import java.io.IOException
import java.io.InputStream
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.Socket
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/** A device the user has connected with this one. */
data class Peer(val id: String, val name: String, val kind: String, val ip: String = "", val port: Int = 0)

/** Settings the engine needs. Changes are saved at once. */
interface Settings {
    val name: String
    val askBefore: Boolean
    var peers: List<Peer>
}

/** Questions that only the user can answer. Both may block until answered or until [Stop] is set. */
interface Questions {
    /** Is the same code on both screens? */
    fun sameCode(name: String, code: String, stop: Stop): Boolean
    fun receive(name: String, title: String, files: Int, bytes: Long, stop: Stop): Boolean
}

/** A signal that can be waited for. */
class Stop {
    private val latch = CountDownLatch(1)
    private val then = ArrayList<() -> Unit>()
    val isSet get() = latch.count == 0L
    fun set() {
        val run: List<() -> Unit>
        synchronized(then) { if (isSet) return; latch.countDown(); run = then.toList(); then.clear() }
        run.forEach { it() }
    }
    /** True when it was set. */
    fun sleep(ms: Long) = latch.await(ms, TimeUnit.MILLISECONDS)
    fun check() { if (isSet) throw ProtocolException("cancel") }
    fun onSet(a: () -> Unit): Closeable {
        val now = synchronized(then) { if (isSet) true else { then.add(a); false } }
        if (now) a()
        return Closeable { synchronized(then) { then.remove(a) } }
    }
}

/** One file or empty folder. [path] uses / between folders; [open] only on the sending side. */
class Item(val path: String, val size: Long, val time: Long, val isFolder: Boolean = false, val open: (() -> InputStream)? = null)

/** Where received files go: a folder the user chose, or Downloads. Survives a lost connection. */
interface Incoming : Closeable {
    val hasPart: Boolean
    val written: Long
    /** For the Open button: a content address, or empty for "several things". */
    val result: String
    fun freeSpace(): Long
    fun begin(item: Item)
    fun write(data: ByteArray, offset: Int, count: Int)
    /** Checks the file and gives it its final name. False: the content is not what was sent. */
    fun commit(item: Item, sha: String): Boolean
    fun makeFolder(item: Item)
    fun dropPart()
}

enum class State { Connecting, Asking, Running, Reconnecting, Done, Failed, Cancelled }

/** What the screen shows for one transfer. */
class Transfer(val id: String, val outgoing: Boolean, val peer: Peer, private val changed: (Transfer) -> Unit) {
    @Volatile var state = State.Connecting; private set
    @Volatile var error = ""; private set
    @Volatile var files = 0
    @Volatile var filesDone = 0
    @Volatile var filesFailed = 0
    @Volatile var total = 0L
    @Volatile var done = 0L
    @Volatile var title = ""
    @Volatile var current = ""
    @Volatile var speed = 0.0; private set
    @Volatile var result = ""
    val stop = Stop()
    private var mark = 0L
    private var markAt = now()

    val isOver get() = state == State.Done || state == State.Failed || state == State.Cancelled

    fun set(s: State, err: String = "") {
        synchronized(this) { if (isOver) return; error = err; if (s != State.Running) speed = 0.0; state = s }
        touch()
    }
    fun progress(bytes: Long) {
        done = bytes
        val dt = now() - markAt
        if (dt < 400) return
        val s = maxOf(0L, bytes - mark) * 1000.0 / dt
        speed = if (speed <= 0) s else speed * 0.6 + s * 0.4
        mark = bytes; markAt = now()
        touch()
    }
    fun restart(bytes: Long) { mark = bytes; markAt = now(); done = bytes }
    fun touch() = changed(this)
    fun cancel() = stop.set()
}

fun now() = System.nanoTime() / 1_000_000

/** The networks this device is on. ShapeWalk talks only to devices on them. */
open class Lan {
    class Net(val ip: Inet4Address, val prefix: Int, val broadcast: Inet4Address?)

    open val allowLoopback get() = false
    /** The Wi-Fi's router, if known. */
    open fun gateways(): List<String> = emptyList()
    /** Keeps the traffic on the Wi-Fi when a VPN is on. */
    open fun bind(s: Socket) {}
    open fun bind(s: DatagramSocket) {}

    open fun nets(): List<Net> = try {
        NetworkInterface.getNetworkInterfaces()?.toList().orEmpty()
            .filter { it.isUp && !it.isLoopback && !it.isPointToPoint && !isMobile(it.name) }
            .flatMap { n -> n.interfaceAddresses.filter { it.address is Inet4Address }.map { Net(it.address as Inet4Address, it.networkPrefixLength.toInt(), it.broadcast as? Inet4Address) } }
    } catch (_: IOException) { emptyList() }

    private fun isMobile(name: String) = listOf("rmnet", "ccmni", "pdp", "dummy", "tun", "wg", "v4-").any { name.startsWith(it) }

    /** Connections from the internet are dropped before anything is read. */
    fun isLocal(a: InetAddress?): Boolean {
        if (a !is Inet4Address) return false
        if (a.isLoopbackAddress) return allowLoopback
        if (a.isSiteLocalAddress || a.isLinkLocalAddress) return true
        return nets().any { it.prefix >= 8 && bits(a) ushr (32 - it.prefix) == bits(it.ip) ushr (32 - it.prefix) }
    }
    private fun bits(a: Inet4Address) = java.nio.ByteBuffer.wrap(a.address).int

    /** Only numbers: a name would be looked up on the internet. */
    fun parse(ip: String): InetAddress? {
        val p = ip.split('.').map { if (it.length in 1..3) it.toIntOrNull() ?: -1 else -1 }
        if (p.size != 4 || p.any { it !in 0..255 }) return null
        return InetAddress.getByAddress(ByteArray(4) { p[it].toByte() })
    }
}
