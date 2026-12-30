package com.polemarxos.shapewalk.core

import org.json.JSONException
import org.json.JSONObject
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.DataInputStream
import java.io.IOException
import java.math.BigInteger
import java.net.Socket
import java.nio.ByteBuffer
import java.security.AlgorithmParameters
import java.security.GeneralSecurityException
import java.security.KeyFactory
import java.security.KeyPairGenerator
import java.security.MessageDigest
import java.security.PrivateKey
import java.security.PublicKey
import java.security.SecureRandom
import java.security.Signature
import java.security.interfaces.ECPublicKey
import java.security.spec.ECGenParameterSpec
import java.security.spec.ECParameterSpec
import java.security.spec.ECPoint
import java.security.spec.ECPublicKeySpec
import java.util.Timer
import java.util.concurrent.atomic.AtomicBoolean
import javax.crypto.Cipher
import javax.crypto.KeyAgreement
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlin.concurrent.schedule

/** The other side broke the rules, or is not who it should be. The connection is closed. */
class ProtocolException(val code: String) : Exception(code)

fun sha256(vararg parts: ByteArray): ByteArray = MessageDigest.getInstance("SHA-256").run { parts.forEach { update(it) }; digest() }
fun ByteArray.hex(): String = joinToString("") { "%02x".format(it) }
fun ByteArray.b64(): String = java.util.Base64.getEncoder().encodeToString(this)
fun unB64(s: String): ByteArray = java.util.Base64.getDecoder().decode(s)
fun randomBytes(n: Int) = ByteArray(n).also { SecureRandom().nextBytes(it) }
private fun ascii(s: String) = s.toByteArray(Charsets.US_ASCII)

/** P-256 points as 65 bytes (4, X, Y). Points that are not on the curve are refused. */
object Curve {
    private val P = BigInteger("115792089210356248762697446949407573530086143415290314195533631308867097853951")
    private val B = BigInteger("41058363725152142129326129780047268409114441015993725554835256314039467401291")
    private val params: ECParameterSpec by lazy {
        AlgorithmParameters.getInstance("EC").apply { init(ECGenParameterSpec("secp256r1")) }.getParameterSpec(ECParameterSpec::class.java)
    }

    private fun fixed(v: BigInteger): ByteArray {
        val b = v.toByteArray()
        return if (b.size > 32) b.copyOfRange(b.size - 32, b.size) else ByteArray(32 - b.size) + b
    }

    fun raw(k: PublicKey): ByteArray = (k as ECPublicKey).w.let { byteArrayOf(4) + fixed(it.affineX) + fixed(it.affineY) }

    fun key(raw: ByteArray): PublicKey {
        if (raw.size != 65 || raw[0] != 4.toByte()) throw ProtocolException("key")
        val x = BigInteger(1, raw.copyOfRange(1, 33))
        val y = BigInteger(1, raw.copyOfRange(33, 65))
        if (x >= P || y >= P || y.multiply(y).mod(P) != (x.pow(3) - x.multiply(BigInteger.valueOf(3)) + B).mod(P)) throw ProtocolException("key")
        return KeyFactory.getInstance("EC").generatePublic(ECPublicKeySpec(ECPoint(x, y), params))
    }

    fun newPair(): java.security.KeyPair = KeyPairGenerator.getInstance("EC").apply { initialize(ECGenParameterSpec("secp256r1")) }.generateKeyPair()
}

/** The key pair of this device. On a phone the private key stays inside the Android Keystore. */
class Identity(val publicKey: ByteArray, private val privateKey: PrivateKey) {
    val id = idOf(publicKey)

    @Synchronized fun sign(data: ByteArray): ByteArray = Signature.getInstance("SHA256withECDSA").run { initSign(privateKey); update(data); sign() }

    companion object {
        fun idOf(publicKey: ByteArray) = sha256(publicKey).hex()
        fun create() = Curve.newPair().let { Identity(Curve.raw(it.public), it.private) }
        fun verify(publicKey: ByteArray, data: ByteArray, signature: ByteArray): Boolean = try {
            Signature.getInstance("SHA256withECDSA").run { initVerify(Curve.key(publicKey)); update(data); verify(signature) }
        } catch (e: GeneralSecurityException) { false }
    }
}

/**
 * An encrypted connection between two devices. Fresh P-256 keys for every connection (ECDH), AES-256-GCM, and both sides sign
 * the whole exchange with their device key. The starter first sends only a hash of its key, so nobody in the middle can choose
 * keys that lead to the same 6-digit code on both screens. The same as SecureChannel in the Windows app.
 */
class SecureChannel private constructor(private val socket: Socket) : Closeable {
    class Frame(val type: Byte, val data: ByteArray, val offset: Int, val length: Int)

    private val input = DataInputStream(socket.getInputStream())
    private val output = socket.getOutputStream()
    private lateinit var sendKey: SecretKeySpec
    private lateinit var recvKey: SecretKeySpec
    private val enc = Cipher.getInstance("AES/GCM/NoPadding")
    private val dec = Cipher.getInstance("AES/GCM/NoPadding")
    private var sendNo = 0L
    private var recvNo = 0L
    private var inBuf = ByteArray(65536)
    private var plain = ByteArray(65536)
    private var clear = ByteArray(65536)
    private var outBuf = ByteArray(65600)
    private val writeGate = Any()
    private val closed = AtomicBoolean()

    var peerId = ""; private set
    /** Six digits, the same on both devices only if nobody is in the middle. */
    var code = ""; private set
    val remoteIp: String = socket.inetAddress?.hostAddress ?: ""
    val isClosed get() = closed.get()

    private fun handshake(starter: Boolean, me: Identity, expectedId: String?) {
        val eph = Curve.newPair()
        val myPoint = Curve.raw(eph.public)
        val myRnd = randomBytes(32)
        val m1: ByteArray; val m2: ByteArray; val m3: ByteArray; val other: ByteArray
        if (starter) {
            m1 = MAGIC + sha256(ascii("ShapeWalk commit 1"), myPoint, myRnd)
            writePlain(m1)
            m2 = readPlain(MAGIC.size + 97)
            if (!m2.copyOf(MAGIC.size).contentEquals(MAGIC)) throw ProtocolException("version")
            other = m2.copyOfRange(MAGIC.size, MAGIC.size + 65)
            m3 = myPoint + myRnd
            writePlain(m3)
        } else {
            m1 = readPlain(MAGIC.size + 32)
            if (!m1.copyOf(MAGIC.size).contentEquals(MAGIC)) throw ProtocolException("version")
            m2 = MAGIC + myPoint + myRnd
            writePlain(m2)
            m3 = readPlain(97)
            other = m3.copyOf(65)
            if (!MessageDigest.isEqual(sha256(ascii("ShapeWalk commit 1"), m3), m1.copyOfRange(MAGIC.size, m1.size))) throw ProtocolException("commit")
        }
        val th = sha256(ascii("ShapeWalk transcript 1"), m1, m2, m3)
        val secret = KeyAgreement.getInstance("ECDH").run { init(eph.private); doPhase(Curve.key(other), true); generateSecret() }
        val keys = hkdf(secret, th, ascii("ShapeWalk keys 1"), 64)
        secret.fill(0)
        val start = SecretKeySpec(keys, 0, 32, "AES")
        val answer = SecretKeySpec(keys, 32, 32, "AES")
        keys.fill(0)
        sendKey = if (starter) start else answer
        recvKey = if (starter) answer else start
        val n = (ByteBuffer.wrap(sha256(ascii("ShapeWalk code 1"), th)).int.toLong() and 0xFFFFFFFFL) % 1_000_000
        code = "%06d".format(java.util.Locale.ROOT, n).let { it.take(3) + " " + it.drop(3) }

        val mine = me.publicKey + me.sign(ascii(if (starter) "ShapeWalk starter 1" else "ShapeWalk answer 1") + th + me.publicKey)
        if (starter) {
            readIdentity("ShapeWalk answer 1", th, expectedId)
            writeFrame(0, mine, 0, mine.size)
        } else {
            writeFrame(0, mine, 0, mine.size)
            readIdentity("ShapeWalk starter 1", th, expectedId)
        }
    }

    private fun readIdentity(label: String, th: ByteArray, expectedId: String?) {
        val f = readFrame()
        if (f.type != 0.toByte() || f.length !in 66..200) throw ProtocolException("identity")
        val pub = f.data.copyOfRange(f.offset, f.offset + 65)
        val sig = f.data.copyOfRange(f.offset + 65, f.offset + f.length)
        if (!Identity.verify(pub, ascii(label) + th + pub, sig)) throw ProtocolException("identity")
        peerId = Identity.idOf(pub)
        if (expectedId != null && peerId != expectedId) throw ProtocolException("identity")
    }

    private fun writePlain(d: ByteArray) = output.write(ByteBuffer.allocate(d.size + 4).putInt(d.size).put(d).array())

    private fun readPlain(expected: Int): ByteArray {
        if (input.readInt() != expected) throw ProtocolException("version")
        return ByteArray(expected).also { input.readFully(it) }
    }

    private fun iv(counter: Long) = GCMParameterSpec(128, ByteBuffer.allocate(12).putInt(0).putLong(counter).array())

    /** The returned data is valid until the next call. Only one thread reads. */
    fun readFrame(): Frame {
        val head = ByteArray(4)
        input.readFully(head)
        val len = ByteBuffer.wrap(head).int
        if (len < 17 || len > MAX_FRAME) throw IOException("frame")
        if (inBuf.size < len) inBuf = ByteArray(len)
        if (plain.size < len + 16) plain = ByteArray(len + 16)
        input.readFully(inBuf, 0, len)
        try {
            dec.init(Cipher.DECRYPT_MODE, recvKey, iv(recvNo++))
            dec.updateAAD(head)
            dec.doFinal(inBuf, 0, len, plain, 0)
        } catch (e: GeneralSecurityException) {
            throw IOException("tampered", e)      // damaged on the way, or by someone: this connection is over
        }
        return Frame(plain[0], plain, 1, len - 17)
    }

    fun writeFrame(type: Byte, data: ByteArray, offset: Int, count: Int) = synchronized(writeGate) {
        if (isClosed) throw IOException("closed")
        val len = count + 17
        if (len > MAX_FRAME) throw IOException("frame")
        if (clear.size < count + 1) clear = ByteArray(count + 1)
        if (outBuf.size < len + 20) outBuf = ByteArray(len + 20)
        ByteBuffer.wrap(outBuf).putInt(len)
        clear[0] = type
        System.arraycopy(data, offset, clear, 1, count)
        enc.init(Cipher.ENCRYPT_MODE, sendKey, iv(sendNo++))
        enc.updateAAD(outBuf, 0, 4)
        enc.doFinal(clear, 0, count + 1, outBuf, 4)
        output.write(outBuf, 0, len + 4)
    }

    fun send(o: JSONObject) { val b = o.toString().toByteArray(); writeFrame(JSON, b, 0, b.size) }
    fun say(type: String) = send(J.msg(type))

    /** Next message that is not a sign of life. */
    fun read(): JSONObject {
        while (true) { val o = parse(readFrame()); if (J.str(o, "t") != "wait") return o }
    }

    override fun close() {
        if (closed.getAndSet(true)) return
        try { socket.close() } catch (_: IOException) {}
    }

    /** Lets the last message out before closing. */
    fun finish() {
        try {
            socket.shutdownOutput()
            socket.soTimeout = 1500
            val b = ByteArray(1024)
            val until = System.nanoTime() + 1_500_000_000
            while (System.nanoTime() < until && socket.getInputStream().read(b) > 0) { /* wait for the other side to close */ }
        } catch (_: IOException) {}
        close()
    }

    companion object {
        const val MAX_FRAME = 1_100_000
        const val JSON: Byte = 1
        const val DATA: Byte = 2
        private val MAGIC = ascii("SWALK1")
        private val guard = Timer("handshake", true)

        /** Runs the handshake. [expectedId]: the only device that is accepted (null = any, the caller decides). */
        fun open(socket: Socket, starter: Boolean, me: Identity, expectedId: String?): SecureChannel {
            socket.tcpNoDelay = true
            socket.soTimeout = 20_000
            val ch = SecureChannel(socket)
            // a slow or silent stranger can't keep the connection for longer than this
            val task = guard.schedule(10_000) { ch.close() }
            try {
                ch.handshake(starter, me, expectedId)
                return ch
            } catch (e: Exception) {
                ch.close()
                if (e is ProtocolException || e is IOException) throw e
                throw IOException("handshake", e)
            } finally { task.cancel() }
        }

        fun parse(f: Frame): JSONObject {
            if (f.type != JSON) throw ProtocolException("order")
            try { return JSONObject(String(f.data, f.offset, f.length, Charsets.UTF_8)) }
            catch (e: JSONException) { throw ProtocolException("json") }
            catch (e: StackOverflowError) { throw ProtocolException("json") }
        }

        fun hkdf(secret: ByteArray, salt: ByteArray, info: ByteArray, size: Int): ByteArray {
            fun mac(key: ByteArray) = Mac.getInstance("HmacSHA256").apply { init(SecretKeySpec(key, "HmacSHA256")) }
            val prk = mac(salt).doFinal(secret)
            val out = ByteArrayOutputStream()
            var t = ByteArray(0)
            var i = 1
            while (out.size() < size) { t = mac(prk).run { update(t); update(info); doFinal(byteArrayOf(i++.toByte())) }; out.write(t) }
            return out.toByteArray().copyOf(size)
        }
    }
}

/** Careful reading of messages: a missing or wrong field gives the default value. */
object J {
    fun msg(type: String): JSONObject = JSONObject().put("t", type)
    fun str(o: JSONObject?, name: String, def: String = ""): String = o?.opt(name) as? String ?: def
    fun num(o: JSONObject?, name: String, def: Long = 0): Long = when (val v = o?.opt(name)) { is Int -> v.toLong(); is Long -> v; else -> def }
    fun bool(o: JSONObject?, name: String) = o?.opt(name) == true
    fun arr(o: JSONObject?, name: String): List<Any?> = o?.optJSONArray(name)?.let { a -> List(a.length()) { a.opt(it) } } ?: emptyList()
}
