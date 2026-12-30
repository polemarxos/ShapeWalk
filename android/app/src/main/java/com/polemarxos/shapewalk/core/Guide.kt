package com.polemarxos.shapewalk.core

import kotlin.math.abs
import kotlin.math.asin
import kotlin.math.atan2
import kotlin.math.floor

/** What is being photographed. [key] is the same word the Windows app uses. */
enum class Subject(val key: String) {
    Object("object"), Large("large"), Person("person"), Room("room");
    companion object { fun of(key: String) = entries.find { it.key == key } ?: Object }
}

/** One walk around, at one height. [from] and [to]: how many degrees the camera looks down. */
class Ring(val from: Float, val to: Float, val parts: Int, val needed: Boolean)

/** Where one photo was taken: [heading] in degrees clockwise, [down] in degrees below the horizon. */
data class Shot(val heading: Float, val down: Float)

fun wrap(a: Float): Float { val x = a % 360f; return if (x < 0) x + 360f else x }
/** The short way from [a] to [b]: -180 to 180. */
fun turn(a: Float, b: Float): Float { val d = wrap(b - a); return if (d > 180f) d - 360f else d }

/** Where the back camera points, from the sensor's rotation matrix (phone to world). */
fun cameraDirection(r: FloatArray): Shot {
    val x = -r[2]; val y = -r[5]; val z = -r[8]
    return Shot(wrap(Math.toDegrees(atan2(x, y).toDouble()).toFloat()), Math.toDegrees(asin((-z).coerceIn(-1f, 1f)).toDouble()).toFloat())
}

/** Remembers which sides have a photo and finds the ones that are missing. */
class Guide(val subject: Subject) {
    val rings: List<Ring> = when (subject) {
        Subject.Object -> listOf(Ring(-90f, 33f, 30, true), Ring(33f, 66f, 24, true), Ring(66f, 91f, 6, false))
        Subject.Large -> listOf(Ring(-90f, 18f, 36, true), Ring(18f, 91f, 24, false))
        Subject.Person -> listOf(Ring(-90f, 12f, 36, true), Ring(12f, 91f, 24, true))
        Subject.Room -> emptyList()
    }
    private val filled = rings.map { BooleanArray(it.parts) }
    private val shots = rings.map { ArrayList<Shot>() }

    /** Heading at the start: that place is at the bottom of the map. */
    var start: Float? = null

    fun ringOf(down: Float) = rings.indexOfFirst { down >= it.from && down < it.to }
    fun partOf(ring: Int, heading: Float): Int { val n = rings[ring].parts; return floor(wrap(heading - (start ?: 0f)) / 360f * n).toInt().coerceIn(0, n - 1) }
    fun has(ring: Int, part: Int) = filled[ring][part]
    fun count(ring: Int) = filled[ring].count { it }
    fun isDone(ring: Int) = count(ring) == rings[ring].parts
    val allDone get() = rings.isNotEmpty() && rings.indices.all { !rings[it].needed || isDone(it) }

    /** Is this a side without a photo, far enough from the photos next to it? */
    fun wants(s: Shot): Boolean {
        val r = ringOf(s.down)
        if (r < 0 || filled[r][partOf(r, s.heading)]) return false
        // less than half a part, so that a part between two photos at its edges can still be filled
        val near = 360f / rings[r].parts * 0.45f
        return shots[r].none { abs(turn(it.heading, s.heading)) < near }
    }

    fun add(s: Shot) {
        if (start == null) start = s.heading
        val r = ringOf(s.down)
        if (r < 0) return
        filled[r][partOf(r, s.heading)] = true
        shots[r].add(s)
    }

    /** The object turns on a plate: the next part of the walk at this height. */
    fun addNext(down: Float) {
        val r = ringOf(down)
        if (r < 0) return
        val i = filled[r].indexOf(false)
        if (i >= 0) filled[r][i] = true
    }

    /** Degrees to the nearest side without a photo at this height; below 0 = walk to the right. Null: nothing missing. */
    fun toNextGap(s: Shot): Float? {
        val r = ringOf(s.down)
        if (r < 0) return null
        val w = 360f / rings[r].parts
        return filled[r].indices.filter { !filled[r][it] }.map { turn(s.heading, wrap((start ?: 0f) + (it + 0.5f) * w)) }.minByOrNull { abs(it) }
    }
}
