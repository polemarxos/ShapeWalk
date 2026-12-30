package com.polemarxos.shapewalk.core

import kotlin.math.abs
import kotlin.math.hypot

/** Brightness only, 0 to 255. */
class Grey(val w: Int, val h: Int, val d: IntArray) {
    val mean by lazy { d.average().toFloat() }

    /** The average of blocks: a small picture for quick comparison. */
    fun small(nw: Int, nh: Int): Grey {
        val o = IntArray(nw * nh)
        for (y in 0 until nh) for (x in 0 until nw) {
            var s = 0; var n = 0
            for (j in y * h / nh until (y + 1) * h / nh) for (i in x * w / nw until (x + 1) * w / nw) { s += d[j * w + i]; n++ }
            o[y * nw + x] = if (n == 0) 0 else s / n
        }
        return Grey(nw, nh, o)
    }

    /** How strongly neighbouring pixels differ, in the sharpest quarter of the picture: a blurred background is normal. */
    fun sharpness(): Double {
        val t = 8
        val tiles = ArrayList<Double>()
        for (ty in 0 until t) for (tx in 0 until t) {
            var s = 0.0; var q = 0.0; var n = 0
            for (y in maxOf(1, ty * h / t)..minOf(h - 2, (ty + 1) * h / t - 1)) for (x in maxOf(1, tx * w / t)..minOf(w - 2, (tx + 1) * w / t - 1)) {
                val i = y * w + x
                val l = (4 * d[i] - d[i - 1] - d[i + 1] - d[i - w] - d[i + w]).toDouble()
                s += l; q += l * l; n++
            }
            if (n > 0) tiles.add(q / n - (s / n) * (s / n))
        }
        tiles.sort()
        return tiles.drop(tiles.size * 3 / 4).average().let { if (it.isNaN()) 0.0 else it }
    }

    /** How far the picture has moved since [o], as a part of its width. 1 = something else is in front of the camera. */
    fun moved(o: Grey): Float {
        require(w == o.w && h == o.h)
        val mx = w / 2; val my = h / 4
        var best = Double.MAX_VALUE; var bx = 0; var by = 0
        for (dy in -my..my) for (dx in -mx..mx) {
            var s = 0L; var n = 0; var a = 0L; var b = 0L
            for (y in maxOf(0, dy) until minOf(h, h + dy) step 2) for (x in maxOf(0, dx) until minOf(w, w + dx) step 2) { a += d[y * w + x]; b += o.d[(y - dy) * w + x - dx]; n++ }
            val off = if (n > 0) (a - b).toInt() / n else 0          // the light may have changed a little
            for (y in maxOf(0, dy) until minOf(h, h + dy) step 2) for (x in maxOf(0, dx) until minOf(w, w + dx) step 2) s += abs(d[y * w + x] - o.d[(y - dy) * w + x - dx] - off)
            val e = s.toDouble() / n + 0.02 * hypot(dx.toDouble(), dy.toDouble())
            if (e < best) { best = e; bx = dx; by = dy }
        }
        val spread = d.sumOf { abs(it - mean).toDouble() } / d.size
        if (spread > 6 && best > spread * 0.85) return 1f
        return hypot(bx.toFloat(), by.toFloat()) / w
    }
}

/** Finds the shaken photos of one scan: much less sharp than the others. */
class BlurCheck {
    private val seen = ArrayList<Double>()
    fun isBlurry(sharpness: Double): Boolean {
        if (seen.size >= 4 && sharpness < seen.sorted()[seen.size / 2] * 0.3) return true
        seen.add(sharpness)
        return false
    }
    /** The user keeps it, or this side simply has little detail. */
    fun accept(sharpness: Double) { seen.add(sharpness) }
}
