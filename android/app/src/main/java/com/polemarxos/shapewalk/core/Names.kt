package com.polemarxos.shapewalk.core

/** File and device names that come from another device are never trusted as they are. */
object Names {
    private const val MAX_PATH = 1024
    private const val MAX_DEPTH = 64

    /** Turns a received path (parts separated by /) into safe folder and file names. Null = refuse it. */
    fun safeParts(path: String): List<String>? {
        if (path.isEmpty() || path.length > MAX_PATH) return null
        val parts = path.split('/')
        if (parts.size > MAX_DEPTH || parts.any { it.isEmpty() || it == "." || it == ".." }) return null
        return parts.map(::safeName)
    }

    private fun isDirectionMark(v: Int) = v in 0x200E..0x200F || v in 0x202A..0x202E || v in 0x2066..0x2069 || v == 0x61C

    /** One plain name, with nothing hidden in it. Characters that shared storage and Windows don't allow become _. */
    fun safeName(name: String): String {
        val sb = StringBuilder()
        var i = 0
        while (i < name.length) {
            val c = name.codePointAt(i)
            i += Character.charCount(c)
            if (Character.getType(c) == Character.CONTROL.toInt() || Character.getType(c) == Character.SURROGATE.toInt() || isDirectionMark(c)) continue
            if (c < 128 && c.toChar() in "<>:\"/\\|?*") sb.append('_') else sb.appendCodePoint(c)
        }
        var s = sb.toString().trimEnd('.', ' ').trimStart(' ')
        if (s.isEmpty()) s = "_"
        if (s.startsWith(".")) s = "_$s"          // a hidden file or folder would seem lost, and .nomedia hides others
        // Android's file system counts bytes (255), and "name (2)" must still fit
        val dot = s.lastIndexOf('.').takeIf { it > 0 && s.length - it <= 20 } ?: s.length
        var stem = s.take(dot)
        val ext = s.substring(dot)
        while ((stem + ext).toByteArray().size > 220) stem = stem.dropLast(if (stem.last().isLowSurrogate()) 2 else 1)
        return stem.trimEnd('.', ' ').ifEmpty { "_" } + ext
    }

    /** The name of another device, for the screen. */
    fun deviceName(name: String): String {
        val sb = StringBuilder()
        var i = 0
        while (i < name.length) {
            val c = name.codePointAt(i)
            i += Character.charCount(c)
            val t = Character.getType(c)
            if (t == Character.CONTROL.toInt() || t == Character.LINE_SEPARATOR.toInt() || t == Character.PARAGRAPH_SEPARATOR.toInt() || t == Character.SURROGATE.toInt() || isDirectionMark(c)) continue
            if (sb.length + Character.charCount(c) > 40) break
            sb.appendCodePoint(c)
        }
        return sb.toString().trim().ifEmpty { "?" }
    }

    fun size(bytes: Long): String {
        var v = bytes.toDouble()
        for (u in listOf("B", "KB", "MB", "GB")) {
            if (v < 1000) return (if (u == "B" || v >= 100) "%.0f".format(v) else "%.1f".format(v).trimEnd('0').trimEnd('.', ',')) + " " + u
            v /= 1024
        }
        return "%.2f TB".format(v)
    }

    /** "name (2).ext" */
    fun numbered(name: String, n: Int): String {
        if (n < 2) return name
        val dot = name.lastIndexOf('.').takeIf { it > 0 } ?: name.length
        return name.take(dot) + " ($n)" + name.substring(dot)
    }
}
