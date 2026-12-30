package com.polemarxos.shapewalk.core

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.net.Socket
import java.security.MessageDigest
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicInteger
import java.util.concurrent.atomic.AtomicReference
import java.util.concurrent.locks.ReentrantLock
import kotlin.concurrent.thread
import kotlin.concurrent.withLock

/** A device nearby that is also showing "Add device". [id]: the first 32 characters. */
data class Nearby(val id: String, val name: String, val kind: String, val ip: String, val port: Int, val seen: Long)

/** Finds the user's other devices on the network, connects with them, sends and receives. The same rules as Node.vb. */
class Node(
    val me: Identity, val settings: Settings, private val questions: Questions, private val lan: Lan,
    private val newIncoming: () -> Incoming, private val kind: String = "android", private val udpPort: Int = PORT,
    private val log: (String) -> Unit = {},
) {
    companion object {
        const val PORT = 45830
        private const val ALIVE = 25_000L
        private const val RETRY_FOR = 120_000L
        const val MAX_ITEMS = 100_000
        private const val PER_MESSAGE = 400
    }

    interface Listener {
        fun peersChanged() {}
        fun nearbyChanged() {}
        fun paired(p: Peer) {}
        fun transferAdded(t: Transfer) {}
        fun transferChanged(t: Transfer) {}
    }
    var listener: Listener = object : Listener {}

    private class Hint(val ip: String, val port: Int, val seen: Long)
    private var server: ServerSocket? = null
    @Volatile private var udp: DatagramSocket? = null
    @Volatile private var over = false
    private val strangers = AtomicInteger()
    private val strangersByIp = HashMap<String, Int>()
    private val hints = ConcurrentHashMap<String, Hint>()
    private val nearbyMap = ConcurrentHashMap<String, Nearby>()
    private val calls = ConcurrentHashMap<String, ArrayBlockingQueue<SecureChannel>>()
    private val called = ConcurrentHashMap<String, Long>()
    private val jobs = ConcurrentHashMap<String, Job>()
    /** Finished transfers (number of failed files) or -1 = cancelled or failed: a late reconnection must not start them again. */
    private val ended = ConcurrentHashMap<String, Pair<Int, Long>>()
    @Volatile private var visibleUntil = 0L
    private val token = AtomicReference<ByteArray?>()
    private val asking = AtomicBoolean()
    /** True while the app is on the screen: looks for the devices more often. */
    @Volatile var watching = false
        set(v) { field = v; if (v) thread(isDaemon = true) { ask() } }
    val port get() = server?.localPort ?: 0
    val isRunning get() = server != null && !over

    private fun run(name: String, a: () -> Unit) = thread(isDaemon = true, name = name) {
        try { a() } catch (e: Exception) { log("$name ended: $e") }
    }

    fun start() {
        server = try { listen(udpPort) } catch (e: IOException) { log("Port $udpPort is taken: $e"); listen(0) }
        run("accept", ::accept)
        run("discovery", ::listenUdp)
        run("beat", ::beat)
        log("Ready on port $port")
    }

    private fun listen(p: Int) = ServerSocket().apply { reuseAddress = true; bind(InetSocketAddress(p), 16) }

    fun stop() {
        over = true
        quietly { server?.close() }
        quietly { udp?.close() }
        jobs.values.forEach { it.view.cancel(); it.drop() }
    }

    /** The phone moved to another network: a new socket, and a hello to everyone. */
    fun networkChanged() { quietly { udp?.close() } }

    private fun quietly(a: () -> Unit) { try { a() } catch (_: IOException) {} catch (_: IllegalStateException) {} }

    // ---- finding each other ----

    /** While on, devices nearby can see this one and ask to connect. Turns itself off after five minutes. */
    var visible: Boolean
        get() = now() < visibleUntil
        set(v) {
            visibleUntil = if (v) now() + 300_000 else 0
            if (v) thread(isDaemon = true) { ask() } else { token.set(null); nearbyMap.clear() }
        }

    fun nearby(): List<Nearby> = nearbyMap.values.filter { now() - it.seen < 12_000 }.sortedBy { it.name }
    fun isOnline(p: Peer) = hints[p.id]?.let { now() - it.seen < ALIVE } == true

    private fun packet(type: String): ByteArray {
        val o = JSONObject().put("sw", 1).put("t", type).put("i", me.id.take(32)).put("p", port)
        if (visible) o.put("n", settings.name).put("k", kind)
        // "please connect to me": for when a firewall there stops connections from outside
        val c = calls.keys.take(8).map { it.take(32) }
        if (c.isNotEmpty()) o.put("c", JSONArray(c))
        return o.toString().toByteArray()
    }

    /** Asks the network who is there, and the last known addresses directly. */
    fun ask() {
        val s = udp ?: return
        val data = packet("q")
        val targets = LinkedHashSet<InetAddress>()
        lan.nets().forEach { n -> n.broadcast?.let(targets::add) }
        (lan.gateways() + settings.peers.map { it.ip }).mapNotNullTo(targets) { ip -> lan.parse(ip)?.takeIf(lan::isLocal) }
        for (t in targets) quietly { s.send(DatagramPacket(data, data.size, t, udpPort)) }
    }

    private fun beat() {
        var online = emptySet<String>()
        while (!over) {
            if (settings.peers.isNotEmpty() || visible) if (watching || visible || calls.isNotEmpty()) ask()
            Thread.sleep(3000)
            val n = settings.peers.filter(::isOnline).map { it.id }.toSet()
            if (n != online) { online = n; listener.peersChanged() }
        }
    }

    private fun listenUdp() {
        while (!over) {
            try {
                val s = DatagramSocket(null).apply { reuseAddress = true; broadcast = true; bind(InetSocketAddress(udpPort)) }
                lan.bind(s)
                udp = s
                ask()
                val buf = ByteArray(2048)
                while (!over) {
                    val d = DatagramPacket(buf, buf.size)
                    s.receive(d)
                    if (d.length > 2000 || !lan.isLocal(d.address)) continue
                    try { heard(s, String(buf, 0, d.length, Charsets.UTF_8), d.address, d.port) } catch (_: JSONException) {} catch (_: StackOverflowError) {}
                }
            } catch (e: IOException) {
                quietly { udp?.close() }
                if (over) return
                Thread.sleep(500)
            }
        }
    }

    /** Nothing in these packets is trusted: they only say where to try. The connection then proves who is there. */
    private fun heard(s: DatagramSocket, text: String, from: InetAddress, fromPort: Int) {
        val o = JSONObject(text)
        if (J.num(o, "sw") != 1L) return
        val id = J.str(o, "i")
        val port_ = J.num(o, "p").coerceIn(0, 65535).toInt()
        if (id.length != 32 || port_ == 0 || id == me.id.take(32)) return
        val p = settings.peers.find { it.id.startsWith(id) }
        if (p == null && !visible) return          // strangers learn nothing, not even that this phone has ShapeWalk
        if (J.str(o, "t") == "q") { val r = packet("r"); quietly { s.send(DatagramPacket(r, r.size, from, fromPort)) } }
        val ip = from.hostAddress ?: return
        if (p != null) {
            val was = isOnline(p)
            hints[p.id] = Hint(ip, port_, now())
            if (!was) listener.peersChanged()
            if (J.arr(o, "c").any { it == me.id.take(32) }) callBack(p, ip, port_)
        } else if (J.str(o, "n") != "") {
            if (nearbyMap.size >= 30 && !nearbyMap.containsKey(id)) return
            nearbyMap[id] = Nearby(id, Names.deviceName(J.str(o, "n")), J.str(o, "k"), ip, port_, now())
            listener.nearbyChanged()
        }
    }

    private fun callBack(p: Peer, ip: String, port_: Int) {
        if (now() - (called[p.id] ?: -10_000) < 3000) return
        called[p.id] = now()
        run("callback") { serve(dial(ip, port_, p.id, "pull"), p) }
    }

    // ---- connections ----

    private fun hello(want: String): JSONObject = J.msg("hello").put("n", settings.name).put("k", kind).put("p", port).apply { if (want != "") put("w", want) }

    /** Connects, proves both identities and says what this is about. Throws when it can't. */
    private fun dial(ip: String, port_: Int, expectedId: String?, want: String, token: String = "", expectedShort: String? = null): SecureChannel {
        val a = lan.parse(ip)
        if (a == null || !lan.isLocal(a)) throw ProtocolException("offline")
        val s = Socket()
        try { lan.bind(s); s.connect(InetSocketAddress(a, port_), 2000) } catch (e: IOException) { quietly { s.close() }; throw e }
        val ch = SecureChannel.open(s, true, me, expectedId)
        try {
            if (expectedShort != null && !ch.peerId.startsWith(expectedShort)) throw ProtocolException("identity")
            ch.send(hello(want).apply { if (token != "") put("token", token) })
            val r = ch.read()
            if (J.str(r, "t") == "no") throw ProtocolException(J.str(r, "why", "refused"))
            if (J.str(r, "t") != "hello") throw ProtocolException("order")
            seen(ch, r)
            return ch
        } catch (e: Exception) { ch.close(); throw e }
    }

    /** Remembers name and address of a device that has proved who it is. */
    private fun seen(ch: SecureChannel, h: JSONObject) {
        val port_ = J.num(h, "p").coerceIn(0, 65535).toInt()
        val changed = synchronized(settings) {
            val p = settings.peers.find { it.id == ch.peerId } ?: return
            hints[p.id] = Hint(ch.remoteIp, port_, now())
            val n = p.copy(name = Names.deviceName(J.str(h, "n")), ip = ch.remoteIp, port = port_)
            if (n != p) settings.peers = settings.peers.map { if (it.id == p.id) n else it }
            n != p
        }
        if (changed) listener.peersChanged()
    }

    private fun accept() {
        while (!over) {
            val c = try { server!!.accept() } catch (e: IOException) { if (over) return; Thread.sleep(200); continue }
            val ip = c.inetAddress.hostAddress ?: ""
            // not more than 24 unknown connections at once, 6 from one address
            val ok = lan.isLocal(c.inetAddress) && strangers.get() < 24 && synchronized(strangersByIp) {
                val n = strangersByIp[ip] ?: 0
                if (n < 6) strangersByIp[ip] = n + 1
                n < 6
            }
            if (!ok) { quietly { c.close() }; continue }
            strangers.incrementAndGet()
            run("incoming") { welcome(c, ip) }
        }
    }

    private fun leave(ip: String) {
        strangers.decrementAndGet()
        synchronized(strangersByIp) { val n = (strangersByIp[ip] ?: 1) - 1; if (n <= 0) strangersByIp.remove(ip) else strangersByIp[ip] = n }
    }

    private fun welcome(c: Socket, ip: String) {
        var ch: SecureChannel? = null
        try {
            val h: JSONObject
            try {
                ch = SecureChannel.open(c, false, me, null)
                h = ch.read()
            } finally { if (ch == null) quietly { c.close() }; leave(ip) }
            val mine = ch!!
            if (J.str(h, "t") != "hello") throw ProtocolException("order")
            val want = J.str(h, "w")
            if (want == "pair") { answerPairing(mine, h); return }
            val p = settings.peers.find { it.id == mine.peerId }
            if (p == null) { refuse(mine, "unpaired"); return }
            seen(mine, h)
            if (want == "pull") {
                val q = calls[p.id]
                if (q == null) { refuse(mine, "nothing"); return }
                mine.send(hello(""))
                if (q.offer(mine)) {
                    ch = null           // the waiting transfer has it now
                    if (calls[p.id] !== q && q.remove(mine)) mine.close()
                }
                return
            }
            mine.send(hello(""))
            ch = null
            serve(mine, p)
        } catch (e: ProtocolException) { log("A connection was refused: ${e.code}") } catch (_: IOException) {} finally { ch?.close() }
    }

    private fun refuse(ch: SecureChannel, why: String) { ch.send(J.msg("no").put("why", why)); ch.finish() }

    // ---- pairing ----

    private fun answerPairing(ch: SecureChannel, h: JSONObject) {
        val name = Names.deviceName(J.str(h, "n"))
        val given = J.str(h, "token")
        if (given != "") {
            val good = token.getAndSet(null)          // one try per code
            val ok = visible && good != null && try { MessageDigest.isEqual(unB64(given), good) } catch (_: IllegalArgumentException) { false }
            if (!ok) { refuse(ch, "token"); listener.nearbyChanged(); return }
            ch.send(hello(""))
            addPeer(ch, h)
            ch.finish()
            return
        }
        if (!visible) { refuse(ch, "closed"); return }
        if (!asking.compareAndSet(false, true)) { refuse(ch, "busy"); return }
        try {
            ch.send(hello(""))
            if (compare(ch, name)) addPeer(ch, h)
        } finally { asking.set(false) }
    }

    /** Signs of life on their own thread, so the other side knows this one is only waiting. */
    private fun <T> alive(ch: SecureChannel, a: () -> T): T {
        val end = Stop()
        thread(isDaemon = true) { try { while (!end.sleep(3000)) ch.say("wait") } catch (_: Exception) {} }
        try { return a() } finally { end.set() }
    }

    /** Both users look at the code. True only if both say it is the same. */
    private fun compare(ch: SecureChannel, name: String): Boolean {
        val gone = Stop()
        val theirs = AtomicBoolean()
        val reader = thread(isDaemon = true) {
            try { if (J.str(ch.read(), "t") == "yes") theirs.set(true) else gone.set() } catch (_: Exception) { gone.set() }
        }
        val limit = thread(isDaemon = true) { gone.sleep(120_000); gone.set() }
        try {
            return alive(ch) {
                val mine = questions.sameCode(name, ch.code, gone) && !gone.isSet
                ch.say(if (mine) "yes" else "no")
                if (mine) reader.join(120_000)
                mine && theirs.get()
            }
        } catch (e: IOException) { return false } finally { ch.finish(); gone.set(); limit.join(1000) }
    }

    private fun addPeer(ch: SecureChannel, h: JSONObject) {
        val p = Peer(ch.peerId, Names.deviceName(J.str(h, "n")), if (J.str(h, "k") == "android") "android" else "windows", ch.remoteIp, J.num(h, "p").coerceIn(0, 65535).toInt())
        synchronized(settings) { settings.peers = settings.peers.filter { it.id != p.id } + p }
        hints[p.id] = Hint(p.ip, p.port, now())
        nearbyMap.remove(p.id.take(32))
        log("Connected with a new device")
        listener.paired(p)
        listener.peersChanged()
    }

    /** Asks a device from the nearby list. Both screens then show the same code. Throws ProtocolException with the reason. */
    fun pairWith(n: Nearby) {
        if (!asking.compareAndSet(false, true)) throw ProtocolException("busy")
        try {
            val ch = try { dial(n.ip, n.port, null, "pair", expectedShort = n.id) } catch (e: IOException) { throw ProtocolException("offline") }
            if (!compare(ch, n.name)) throw ProtocolException("refused")
            addPeer(ch, JSONObject().put("n", n.name).put("k", n.kind).put("p", n.port))
        } finally { asking.set(false) }
    }

    /** Uses the text of a QR code from the Windows app. The code holds the PC's identity, so nobody else can answer. */
    fun pairWithQr(text: String) {
        if (!text.startsWith("SHAPEWALK1:") || text.length > 3000) throw ProtocolException("token")
        val o = try { JSONObject(String(java.util.Base64.getUrlDecoder().decode(text.substring(11).trimEnd('=').replace('+', '-').replace('/', '_')))) }
        catch (e: IllegalArgumentException) { throw ProtocolException("token") } catch (e: JSONException) { throw ProtocolException("token") }
        val id = J.str(o, "i")
        val port_ = J.num(o, "p").toInt()
        if (id.length != 64 || port_ !in 1..65535) throw ProtocolException("token")
        for (a in J.arr(o, "a").take(6)) {
            val ch = try { dial(a.toString(), port_, id, "pair", J.str(o, "k")) } catch (e: IOException) { continue }
            catch (e: ProtocolException) { if (e.code == "offline" || e.code == "identity") continue else throw e }
            addPeer(ch, JSONObject().put("n", J.str(o, "n")).put("k", "windows").put("p", port_))
            ch.finish()
            return
        }
        throw ProtocolException("offline")
    }

    fun forget(p: Peer) {
        synchronized(settings) { settings.peers = settings.peers.filter { it.id != p.id } }
        hints.remove(p.id)
        jobs.values.filter { it.view.peer.id == p.id }.forEach { it.view.cancel() }
        listener.peersChanged()
    }

    // ---- sending ----

    /** [read] lists the files; it runs on the transfer's own thread because it can take long. */
    fun send(p: Peer, title: String, read: () -> List<Item>): Transfer {
        val t = Transfer(randomBytes(16).hex(), true, p) { listener.transferChanged(it) }
        t.title = title
        listener.transferAdded(t)
        run("send") {
            try {
                val items = read()
                if (items.isEmpty()) throw ProtocolException("nofiles")
                if (items.size > MAX_ITEMS) throw ProtocolException("toomany")
                t.title = items[0].path.substringBefore('/')
                t.files = items.count { !it.isFolder }
                t.total = items.sumOf { it.size }
                sendAll(t, p, items)
            } catch (e: ProtocolException) { t.set(if (t.stop.isSet) State.Cancelled else State.Failed, e.code) }
            catch (e: Exception) { log("Sending failed: $e"); t.set(if (t.stop.isSet) State.Cancelled else State.Failed, "error") }
        }
        return t
    }

    private fun tellCancel(ch: SecureChannel) { run("cancel") { quietly { ch.say("cancel") }; ch.finish() } }

    private fun sendAll(t: Transfer, p: Peer, items: List<Item>) {
        var began = false
        var giveUp = now() + 15_000
        while (true) {
            t.stop.check()
            val before = t.done
            var ch: SecureChannel? = null
            try {
                ch = reach(p, giveUp, t.stop) ?: throw ProtocolException(if (began) "lost" else "offline")
                t.stop.onSet { tellCancel(ch) }.use { sendOver(t, ch, items) { began = true } }
                ch.finish()
                return
            } catch (e: IOException) {
                if (!t.stop.isSet) ch?.close()        // else tellCancel closes it, after the other side has heard
                t.stop.check()
                if (!began) { if (now() > giveUp) throw ProtocolException("offline") }
                else {
                    if (t.state != State.Reconnecting || t.done > before) giveUp = now() + RETRY_FOR
                    t.set(State.Reconnecting)
                }
                t.stop.sleep(700)
            } catch (e: Exception) { if (!t.stop.isSet) ch?.close(); throw e }
        }
    }

    /** Tries every address where the device may be. If nothing can get through, asks it to connect to this one instead. */
    private fun reach(p0: Peer, until: Long, stop: Stop): SecureChannel? {
        val box = ArrayBlockingQueue<SecureChannel>(1)
        val mine = calls.putIfAbsent(p0.id, box) == null
        var problem: ProtocolException? = null
        try {
            var round = 0
            do {
                stop.check()
                val p = settings.peers.find { it.id == p0.id } ?: throw ProtocolException("unpaired")
                val targets = LinkedHashSet<Pair<String, Int>>()
                hints[p.id]?.let { targets.add(it.ip to it.port) }
                if (p.ip != "" && p.port > 0) targets.add(p.ip to p.port)
                if (round > 0 && p.kind == "android") lan.gateways().forEach { targets.add(it to PORT) }
                if (round > 0 || targets.isEmpty()) ask()
                for ((ip, port_) in targets) {
                    try { return dial(ip, port_, p.id, "send") }
                    catch (e: ProtocolException) { if (e.code !in setOf("identity", "offline", "version", "commit")) throw e; if (e.code != "offline") problem = e }
                    catch (_: IOException) {}
                    if (mine && box.isNotEmpty()) break
                }
                if (mine) box.poll(1000, TimeUnit.MILLISECONDS)?.let { return it } else stop.sleep(1000)
                round++
            } while (now() < until)
            problem?.let { throw it }
            return null
        } finally { if (mine) { calls.remove(p0.id, box); box.poll()?.close() } }
    }

    private fun sendOver(t: Transfer, ch: SecureChannel, items: List<Item>, begun: () -> Unit) {
        ch.send(J.msg("offer").put("id", t.id).put("count", items.size).put("total", t.total))
        for (part in items.chunked(PER_MESSAGE)) {
            val a = JSONArray()
            for (i in part) a.put(JSONObject().put("p", i.path).apply { if (i.isFolder) put("d", true) else put("s", i.size).put("m", i.time) })
            ch.send(J.msg("items").put("a", a))
        }
        if (t.state != State.Reconnecting) t.set(State.Asking)
        val r = ch.read()
        if (J.str(r, "t") == "no") throw refusal(r)
        if (J.str(r, "t") != "go") throw ProtocolException("order")
        val next = J.num(r, "next")
        val offset = J.num(r, "off")
        if (next !in 0..items.size || offset < 0 || (next < items.size && offset > items[next.toInt()].size)) throw ProtocolException("order")
        begun()
        t.restart(items.take(next.toInt()).sumOf { it.size } + offset)
        t.set(State.Running)

        // the other side reports what it has written, and may stop the transfer
        val results = LinkedBlockingQueue<Any>()
        val failure = AtomicReference<Exception>()
        thread(isDaemon = true) {
            try {
                while (true) {
                    val m = ch.read()
                    when (J.str(m, "t")) {
                        "at" -> { t.filesDone = J.num(m, "f").coerceIn(0, items.size.toLong()).toInt(); t.progress(J.num(m, "b").coerceIn(0, t.total)) }
                        "result" -> { results.add(m); if (J.arr(m, "bad").isEmpty()) return@thread }
                        "cancel" -> throw ProtocolException("refused")
                        "no" -> throw refusal(m)
                        else -> throw ProtocolException("order")
                    }
                }
            } catch (e: Exception) { failure.set(e); if (!t.stop.isSet) ch.close(); results.add(e) }
        }
        try {
            alive(ch) {
                for (i in next.toInt() until items.size) if (!items[i].isFolder) sendFile(t, ch, items[i], i, if (i.toLong() == next) offset else 0)
                while (true) {
                    ch.say("done")
                    val m = results.take() as? JSONObject ?: throw IOException("closed")
                    val bad = J.arr(m, "bad")
                    if (bad.isEmpty()) {
                        t.filesFailed = J.num(m, "failed").coerceIn(0, items.size.toLong()).toInt()
                        t.filesDone = t.files - t.filesFailed
                        t.current = ""
                        if (t.filesFailed == 0) t.done = t.total
                        t.set(State.Done)
                        break
                    }
                    for (b in bad) {
                        val i = b as? Int ?: throw ProtocolException("order")
                        if (i !in items.indices || items[i].isFolder) throw ProtocolException("order")
                        sendFile(t, ch, items[i], i, 0)
                    }
                }
            }
        } catch (e: IOException) {
            (failure.get() as? ProtocolException)?.let { throw it }
            throw e
        }
    }

    private fun refusal(m: JSONObject) = ProtocolException(if (J.str(m, "why") == "folder") "theirfolder" else J.str(m, "why", "refused"))

    private fun sendFile(t: Transfer, ch: SecureChannel, it: Item, index: Int, offset: Long) {
        t.current = it.path
        fun skip() = ch.send(J.msg("skip").put("i", index))
        val input = try { it.open!!() } catch (e: Exception) { log("A file could not be read: $e"); skip(); return }
        input.use { s ->
            val md = MessageDigest.getInstance("SHA-256")
            val buf = ByteArray(262_144)
            var pos = 0L
            ch.send(J.msg("file").put("i", index).put("off", offset))
            while (pos < it.size) {
                t.stop.check()
                // the part that is already there is only read again for the final check
                val want = minOf(buf.size.toLong(), (if (pos < offset) offset else it.size) - pos).toInt()
                var n = 0
                try { while (n < want) { val k = s.read(buf, n, want - n); if (k <= 0) break; n += k } } catch (e: Exception) { n = 0 }
                if (n < want) { skip(); return }          // it became smaller, or can't be read any more
                md.update(buf, 0, n)
                if (pos >= offset) ch.writeFrame(SecureChannel.DATA, buf, 0, n)
                pos += n
            }
            ch.send(J.msg("end").put("i", index).put("sha", md.digest().hex()))
        }
    }

    // ---- receiving ----

    private class Job(val view: Transfer, val items: List<Item>, val store: Incoming) {
        var next = 0
        var before = 0L
        var bad = ArrayList<Int>()
        var retry: MutableList<Int>? = null
        var round = 0
        var failed = 0
        @Volatile var channel: SecureChannel? = null
        @Volatile var lostAt = 0L
        val busy = ReentrantLock()
        fun drop() {
            channel?.close()
            if (busy.tryLock(3, TimeUnit.SECONDS)) try { store.close() } catch (_: Exception) {} finally { busy.unlock() }
        }
    }

    private fun items(a: List<Any?>, into: ArrayList<Item>, limit: Int): Long {
        var sum = 0L
        for (o in a) {
            if (o !is JSONObject || into.size >= limit) throw ProtocolException("items")
            val folder = J.bool(o, "d")
            val it = Item(J.str(o, "p"), if (folder) 0 else J.num(o, "s"), J.num(o, "m"), folder)
            if (Names.safeParts(it.path) == null || it.size < 0 || it.size > (1L shl 50)) throw ProtocolException("items")
            sum += it.size
            into.add(it)
        }
        return sum
    }

    /** The other device is connected and wants to send. */
    private fun serve(ch: SecureChannel, p: Peer) {
        var job: Job? = null
        var key = ""
        try {
            val o = ch.read()
            if (J.str(o, "t") != "offer") throw ProtocolException("order")
            val id = J.str(o, "id")
            val count = J.num(o, "count")
            val total = J.num(o, "total")
            if (!Regex("[0-9a-f]{32}").matches(id) || count !in 1..MAX_ITEMS) throw ProtocolException("items")
            val list = ArrayList<Item>()
            var sum = 0L
            while (list.size < count) {
                val m = ch.read()
                val a = J.arr(m, "a")
                if (J.str(m, "t") != "items" || a.isEmpty()) throw ProtocolException("order")
                sum += items(a, list, count.toInt())
                if (sum > (1L shl 52)) throw ProtocolException("items")
            }
            if (sum != total) throw ProtocolException("items")
            key = p.id + "/" + id
            ended[key]?.let { (failed, _) ->
                if (failed < 0) refuse(ch, "refused")
                else {
                    ch.send(J.msg("go").put("next", list.size).put("off", 0))
                    if (J.str(ch.read(), "t") == "done") ch.send(J.msg("result").put("failed", failed))
                    ch.finish()
                }
                return
            }
            job = jobs[key]
            if (job != null) {
                if (job.items.size != list.size || job.view.total != total) throw ProtocolException("items")
                job.channel?.close()          // the lost connection may still look alive here
            } else {
                job = prepare(ch, p, id, list, total) ?: return
                jobs[key] = job
                listener.transferAdded(job.view)
            }
            val j = job
            j.busy.withLock {
                if (j.view.isOver) { refuse(ch, "refused"); return }
                j.channel = ch
                j.view.stop.onSet { tellCancel(ch) }.use { alive(ch) { take(j, ch) } }
            }
            close(key, j)
            ch.finish()
        } catch (e: ProtocolException) {
            log("Receiving stopped: ${e.code}")
            job?.let { it.view.set(if (e.code == "cancel" || it.view.stop.isSet) State.Cancelled else State.Failed, e.code); close(key, it) }
        } catch (e: IOException) {
            val j = job
            if (j == null || j.channel !== ch) return          // a newer connection has taken over
            if (j.view.stop.isSet) { j.view.set(State.Cancelled, "cancel"); close(key, j) }
            else if (!j.view.isOver) {
                j.view.set(State.Reconnecting)
                val mark = now()
                j.lostAt = mark
                run("wait") {
                    j.view.stop.sleep(RETRY_FOR + 30_000)
                    if (j.lostAt == mark && j.view.state == State.Reconnecting) {
                        j.view.set(if (j.view.stop.isSet) State.Cancelled else State.Failed, if (j.view.stop.isSet) "cancel" else "lost")
                        close(key, j)
                    }
                }
            }
        } finally { if (job?.view?.stop?.isSet != true) ch.close() }
    }

    private fun close(key: String, job: Job) {
        ended.entries.removeIf { now() - it.value.second > 1_800_000 }
        ended[key] = (if (job.view.state == State.Done) job.view.filesFailed else -1) to now()
        jobs.remove(key)
        if (job.view.stop.isSet) Thread.sleep(300)          // the "cancel" goes out first
        job.drop()
    }

    private fun prepare(ch: SecureChannel, p: Peer, id: String, list: List<Item>, total: Long): Job? {
        val v = Transfer(id, false, p) { listener.transferChanged(it) }
        v.files = list.count { !it.isFolder }
        v.total = total
        v.title = Names.safeName(list[0].path.substringBefore('/'))
        if (jobs.values.count { it.view.peer.id == p.id } >= 8) { refuse(ch, "busy"); return null }
        if (settings.askBefore) {
            val gone = Stop()
            thread(isDaemon = true) { try { repeat(60) { if (gone.sleep(2000)) return@thread; ch.say("wait") } } catch (_: Exception) {}; gone.set() }
            val yes = try { questions.receive(p.name, v.title, v.files, total, gone) && !gone.isSet } finally { gone.set() }
            if (!yes) { refuse(ch, "refused"); return null }
        }
        val store = try { newIncoming() } catch (e: Exception) {
            log("The folder for received files can't be used: $e")
            listener.transferAdded(v)
            v.set(State.Failed, "folder")
            refuse(ch, "folder")
            return null
        }
        if (store.freeSpace() - 50_000_000 < total) { store.close(); refuse(ch, "space"); return null }
        return Job(v, list, store)
    }

    private fun <T> disk(ch: SecureChannel, a: () -> T): T = try { a() } catch (e: ProtocolException) { throw e } catch (e: Exception) {
        log("Can't write received files: $e")
        val why = if (generateSequence<Throwable>(e) { it.cause }.any { it.message?.contains("ENOSPC") == true || it.message?.contains("No space") == true }) "space" else "folder"
        quietly { refuse(ch, why) }
        throw ProtocolException(why)
    }

    private fun take(job: Job, ch: SecureChannel) {
        val v = job.view
        val st = job.store
        job.retry?.let {
            // the connection was lost while damaged files were sent again: ask for them once more after the reconnection
            job.bad = ArrayList((job.bad + it).distinct())
            job.retry = null
            st.dropPart()
        }
        ch.send(J.msg("go").put("next", job.next).put("off", if (st.hasPart) st.written else 0))
        v.restart(job.before + st.written)
        v.set(State.Running)
        var open = -1
        var told = 0L
        fun report(force: Boolean) {
            if (!force && now() - told < 300) return
            told = now()
            ch.send(J.msg("at").put("b", v.done).put("f", v.filesDone))
        }
        fun passFolders() { while (job.next < job.items.size && job.items[job.next].isFolder) { disk(ch) { st.makeFolder(job.items[job.next]) }; job.next++ } }
        fun allowed(i: Long) { val r = job.retry; if (if (r != null) r.none { it.toLong() == i } else i != job.next.toLong()) throw ProtocolException("order") }
        fun advance(i: Int) { val r = job.retry; if (r != null) r.remove(i) else { job.before += job.items[i].size; job.next = i + 1 } }
        while (true) {
            val f = ch.readFrame()
            if (f.type == SecureChannel.DATA) {
                if (open < 0 || st.written + f.length > job.items[open].size) throw ProtocolException("size")
                disk(ch) { st.write(f.data, f.offset, f.length) }
                if (job.retry == null) v.progress(job.before + st.written)
                report(false)
                continue
            }
            val m = SecureChannel.parse(f)
            val i = J.num(m, "i", -1)
            when (J.str(m, "t")) {
                "wait" -> {}
                "file" -> {
                    if (open >= 0) throw ProtocolException("order")
                    passFolders()
                    allowed(i)
                    if (i !in job.items.indices) throw ProtocolException("order")
                    val off = J.num(m, "off")
                    open = i.toInt()
                    if (off != 0L) { if (job.retry != null || !st.hasPart || off != st.written) throw ProtocolException("order") }
                    else disk(ch) { st.begin(job.items[open]) }
                    v.current = Names.safeParts(job.items[open].path)!!.joinToString("/")
                }
                "end" -> {
                    if (open < 0 || i != open.toLong()) throw ProtocolException("order")
                    if (disk(ch) { st.commit(job.items[open], J.str(m, "sha")) }) v.filesDone++ else job.bad.add(open)
                    advance(open)
                    open = -1
                    v.result = st.result
                    report(false)
                }
                "skip" -> {
                    passFolders()
                    allowed(i)
                    if (i !in job.items.indices) throw ProtocolException("order")
                    st.dropPart()
                    job.failed++
                    advance(i.toInt())
                    open = -1
                }
                "done" -> {
                    passFolders()
                    if (open >= 0 || job.next < job.items.size || job.retry?.isNotEmpty() == true) throw ProtocolException("order")
                    report(true)
                    if (job.bad.isNotEmpty() && job.round < 2) {
                        job.round++
                        job.retry = job.bad
                        job.bad = ArrayList()
                        ch.send(J.msg("result").put("bad", JSONArray(job.retry)))
                        continue
                    }
                    v.filesFailed = job.failed + job.bad.size
                    ch.send(J.msg("result").put("failed", v.filesFailed))
                    v.current = ""
                    v.result = st.result
                    if (v.filesFailed == 0) v.done = v.total
                    v.set(State.Done)
                    return
                }
                "cancel" -> throw ProtocolException("cancel")
                else -> throw ProtocolException("order")
            }
        }
    }
}
