package com.polemarxos.shapewalk

import com.polemarxos.shapewalk.core.*
import com.polemarxos.shapewalk.core.State
import org.junit.After
import org.junit.Assert.*
import org.junit.Test
import java.io.File
import java.io.IOException
import java.util.Collections
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.sin
import kotlin.random.Random

class CoreTests {
    private val dir = File(System.getProperty("java.io.tmpdir"), "sw-" + randomBytes(6).hex()).apply { mkdirs() }
    @After fun clean() { dir.deleteRecursively() }

    /** Walks around with trembling hands and counts the photos. */
    private fun walk(g: Guide, down: Float, from: Float, step: Float, r: Random): Int {
        var n = 0; var h = from
        while (abs(h - from) < 380) { val s = Shot(wrap(h + r.nextFloat() * 4 - 2), down + r.nextFloat() * 6 - 3); if (g.wants(s)) { g.add(s); n++ }; h += step }
        return n
    }

    @Test fun oneWalkFillsARound() {
        for (seed in 1..40) for (dir in listOf(1.3f, -1.3f)) {
            val g = Guide(Subject.Object); val r = Random(seed)
            val low = walk(g, 15f, 200f, dir, r)
            assertTrue("$seed: ${g.count(0)}", g.isDone(0))
            assertEquals(30, low)
            assertFalse(g.allDone)
            walk(g, 50f, 77f, dir, r)
            assertTrue(g.allDone)
        }
    }

    @Test fun photosAreNeverAtTheSamePlace() {
        val g = Guide(Subject.Large)
        assertTrue(g.wants(Shot(359f, 0f))); g.add(Shot(359f, 0f))
        assertFalse(g.wants(Shot(359f, 0f)))
        assertFalse("just over the edge of the part", g.wants(Shot(1f, 0f)))
        assertTrue(g.wants(Shot(9.5f, 0f)))
        assertTrue("another height", g.wants(Shot(359f, 40f)))
    }

    @Test fun showsTheWayToTheMissingSide() {
        val g = Guide(Subject.Person)
        for (h in 0 until 360 step 10) if (h !in 300..320) g.add(Shot(h + 5f - 5f, 0f))
        val gap = g.toNextGap(Shot(345f, 0f))!!
        assertTrue("$gap", gap < 0)          // a smaller heading: to the right
        assertTrue(g.toNextGap(Shot(270f, 0f))!! > 0)
    }

    @Test fun directionFromTheSensor() {
        // upright phone, back camera to the north: x east, y up, z towards the user (south)
        fun m(heading: Double, down: Double): FloatArray {
            val h = Math.toRadians(heading); val d = Math.toRadians(down)
            val f = doubleArrayOf(sin(h) * cos(d), cos(h) * cos(d), -sin(d))
            val x = doubleArrayOf(cos(h), -sin(h), 0.0)
            val z = f.map { -it }
            val y = doubleArrayOf(z[1] * x[2] - z[2] * x[1], z[2] * x[0] - z[0] * x[2], z[0] * x[1] - z[1] * x[0])
            return floatArrayOf(x[0].toFloat(), y[0].toFloat(), z[0].toFloat(), x[1].toFloat(), y[1].toFloat(), z[1].toFloat(), x[2].toFloat(), y[2].toFloat(), z[2].toFloat())
        }
        for (h in listOf(0.0, 90.0, 200.0, 350.0)) for (d in listOf(-20.0, 0.0, 45.0, 80.0)) {
            val s = cameraDirection(m(h, d))
            assertEquals(0f, turn(s.heading, h.toFloat()), 0.1f); assertEquals(d.toFloat(), s.down, 0.1f)
        }
    }

    private fun scene(w: Int, h: Int, dx: Int, dy: Int, light: Int = 0): Grey {
        val r = Random(5); val big = Array(h * 3) { IntArray(w * 3) { 60 } }
        repeat(60) { val x = r.nextInt(w * 3 - 12); val y = r.nextInt(h * 3 - 10); val v = r.nextInt(220); for (j in y until y + 10) for (i in x until x + 12) big[j][i] = v }
        return Grey(w, h, IntArray(w * h) { big[it / w + h + dy][it % w + w + dx] + light })
    }

    @Test fun seesHowFarThePictureMoved() {
        val a = scene(64, 48, 0, 0)
        assertEquals(0f, scene(64, 48, 0, 0, 9).moved(a), 0.001f)
        assertEquals(10f / 64, scene(64, 48, 10, 0).moved(a), 0.04f)
        assertEquals(20f / 64, scene(64, 48, -20, 3).moved(a), 0.05f)
    }

    @Test fun findsShakenPhotos() {
        val a = scene(640, 480, 0, 0)
        val soft = Grey(640, 480, IntArray(640 * 480) { i -> val y = i / 640; val x = i % 640; var s = 0; for (k in 0 until 14) s += a.d[y * 640 + minOf(639, x + k)]; s / 14 })
        assertTrue(soft.sharpness() < a.sharpness() * 0.8)
        val b = BlurCheck()
        repeat(5) { assertFalse(b.isBlurry(100.0 + it)) }
        assertTrue(b.isBlurry(20.0)); assertFalse(b.isBlurry(70.0))
    }

    @Test fun updates() {
        assertEquals("1.2.0", Updater.versionFrom("https://github.com/polemarxos/ShapeWalk/releases/tag/1.2.0"))
        assertNull(Updater.versionFrom("https://github.com/polemarxos/ShapeWalk/releases"))
        assertTrue(Updater.isNewer("1.10.0", "1.9.9")); assertFalse(Updater.isNewer("1.0.0", "1.0.0"))
        assertEquals("a".repeat(64), Updater.hashFor("b".repeat(64) + "  ShapeWalk-win-x64.zip\n" + "a".repeat(64) + "  ShapeWalk.apk\n", "ShapeWalk.apk"))
        assertNull(Updater.hashFor("a".repeat(64) + "  Other.apk", "ShapeWalk.apk"))
    }

    private fun wait(what: String, f: () -> Boolean) { repeat(400) { if (f()) return; Thread.sleep(50) }; fail("Waited too long: $what") }

    /** A whole scan to the Windows app's own code (interop/), when it has been built. */
    @Test fun aScanArrivesInWindows() {
        val dll = System.getProperty("interop")
        org.junit.Assume.assumeTrue(dll != null)
        val st = object : Settings { override val name = "Phone"; override val askBefore = true; override var peers = listOf<Peer>() }
        val no = object : Questions { override fun sameCode(name: String, code: String, stop: Stop) = false; override fun receive(name: String, title: String, files: Int, bytes: Long, stop: Stop) = false }
        val node = Node(Identity.create(), st, no, object : Lan() { override val allowLoopback = true }, { throw IOException("no") }, udpPort = 48120)
        node.start()
        val p = ProcessBuilder("dotnet", dll, "PC", File(dir, "pc").path, "48121", "loopback").redirectErrorStream(true).start()
        val lines = Collections.synchronizedList(ArrayList<String>())
        Thread { p.inputStream.bufferedReader().forEachLine { lines.add(it) } }.apply { isDaemon = true }.start()
        fun say(s: String) { p.outputStream.write((s + "\n").toByteArray()); p.outputStream.flush() }
        fun line(start: String): String { wait(start) { synchronized(lines) { lines.any { it.startsWith(start) } } }; return synchronized(lines) { lines.last { it.startsWith(start) } } }
        try {
            line("READY"); say("visible on"); say("qr")
            val o = org.json.JSONObject(String(java.util.Base64.getUrlDecoder().decode(line("QR").removePrefix("QR SHAPEWALK1:"))))
            o.put("a", org.json.JSONArray(listOf("127.0.0.1")))
            node.pairWithQr("SHAPEWALK1:" + java.util.Base64.getUrlEncoder().withoutPadding().encodeToString(o.toString().toByteArray()))
            line("PAIRED")
            val d = File(dir, "123").apply { mkdirs() }
            for (i in 1..40) File(d, "%04d.jpg".format(i)).writeBytes(randomBytes(200_000))
            File(d, "photo.part").writeText("half")
            val s = Scan(d, "Άγαλμα: 1/2", Subject.Object, true, 0).also { it.save() }
            repeat(2) { val t = node.send(st.peers[0], s.name) { s.items() }; wait("sent") { t.isOver }; assertEquals(State.Done, t.state) }
            val got = File(dir, "pc/in").listFiles()!!.filter { !it.name.startsWith(".") }.sortedBy { it.name }
            assertEquals("the same scan twice: two folders", 2, got.size)
            for (g in got) {
                assertEquals(41, g.list()!!.size)
                assertArrayEquals(File(d, "0040.jpg").readBytes(), File(g, "0040.jpg").readBytes())
                val back = Scan.read(g)!!
                assertEquals(s.name, back.name); assertEquals(Subject.Object, back.subject); assertTrue(back.turntable)
            }
        } finally { p.destroy(); node.stop() }
    }
}
