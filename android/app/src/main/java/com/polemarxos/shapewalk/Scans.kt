package com.polemarxos.shapewalk

import android.content.Context
import android.net.Uri
import android.webkit.MimeTypeMap
import com.polemarxos.shapewalk.core.*
import org.json.JSONObject
import java.io.File
import java.io.IOException

/** The photos and videos of one object, in a folder of their own. */
class Scan(val dir: File, val name: String, val subject: Subject, val turntable: Boolean, val sent: Long) {
    val files: List<File> = (dir.listFiles() ?: emptyArray()).filter { it.isFile && it.extension.lowercase() in PHOTO + VIDEO }.sortedBy { it.name }
    val photos get() = files.filter { it.extension.lowercase() in PHOTO }
    val videos get() = files.filter { it.extension.lowercase() in VIDEO }
    val bytes get() = files.sumOf { it.length() }

    fun with(name: String = this.name, sent: Long = this.sent) = Scan(dir, name, subject, turntable, sent).also { it.save() }

    private fun json() = JSONObject().put("v", 1).put("name", name).put("subject", subject.key).put("turntable", turntable).put("sent", sent).toString()
    fun save() { File(dir, "scan.json.new").apply { writeText(json()); renameTo(File(dir, "scan.json")) } }

    /** scan.json goes last: when the computer has it, everything has arrived. */
    fun items(): List<Item> {
        val top = Names.safeName(name)
        if (files.isEmpty()) return emptyList()
        val meta = json().toByteArray()
        return files.map { f -> Item("$top/${f.name}", f.length(), f.lastModified()) { f.inputStream() } } + Item("$top/scan.json", meta.size.toLong(), System.currentTimeMillis()) { meta.inputStream() }
    }

    /** The next free name, so that photos stay in the order they were taken. */
    fun next(ext: String): File {
        val n = (files.mapNotNull { it.nameWithoutExtension.toIntOrNull() }.maxOrNull() ?: 0) + 1
        return File(dir, "%04d.%s".format(java.util.Locale.ROOT, n, ext))
    }

    companion object {
        val PHOTO = setOf("jpg", "jpeg", "png", "heic", "heif", "webp", "tif", "tiff", "bmp")
        val VIDEO = setOf("mp4", "mov", "mkv", "webm", "3gp", "m4v", "avi")
        fun read(dir: File): Scan? = try {
            val o = JSONObject(File(dir, "scan.json").readText())
            Scan(dir, J.str(o, "name").ifBlank { "?" }, Subject.of(J.str(o, "subject")), o.optBoolean("turntable"), J.num(o, "sent"))
        } catch (_: IOException) { null } catch (_: org.json.JSONException) { null }
    }
}

object Scans {
    private fun root(c: Context) = File(c.getExternalFilesDir(null) ?: c.filesDir, "scans").apply { mkdirs() }

    fun all(c: Context) = (root(c).listFiles() ?: emptyArray()).filter { it.isDirectory }.sortedByDescending { it.name }.mapNotNull { Scan.read(it) }

    fun create(c: Context, name: String, subject: Subject, turntable: Boolean): Scan {
        var id = System.currentTimeMillis()
        while (File(root(c), "$id").exists()) id++
        val d = File(root(c), "$id")
        if (!d.mkdirs()) throw IOException("No folder for the photos")
        return Scan(d, name.trim().take(60).ifEmpty { freeName(c, subject) }, subject, turntable, 0).also { it.save() }
    }

    fun freeName(c: Context, s: Subject): String {
        val base = subjectName(s)
        val used = all(c).map { it.name }
        return generateSequence(1) { it + 1 }.map { "$base $it" }.first { it !in used }
    }

    fun delete(s: Scan) { s.dir.deleteRecursively() }

    /** Copies photos and videos from the gallery. Returns how many could not be read. */
    fun import(c: Context, s: Scan, uris: List<Uri>): Int {
        var bad = 0
        for (u in uris) {
            val type = c.contentResolver.getType(u) ?: ""
            val ext = when (type) { "image/jpeg" -> "jpg"; "video/quicktime" -> "mov"; else -> MimeTypeMap.getSingleton().getExtensionFromMimeType(type) }
            if (ext == null || ext !in Scan.PHOTO + Scan.VIDEO) { bad++; continue }
            val part = File(s.dir, "import.part")
            try {
                c.contentResolver.openInputStream(u)!!.use { i -> part.outputStream().use { i.copyTo(it) } }
                if (!part.renameTo(Scan.read(s.dir)!!.next(ext))) bad++
            } catch (e: Exception) { Log.write("A picture could not be copied: $e"); part.delete(); bad++ }
        }
        return bad
    }
}

fun subjectName(s: Subject) = when (s) {
    Subject.Object -> L("Object", "Αντικείμενο")
    Subject.Large -> L("Large object", "Μεγάλο αντικείμενο")
    Subject.Person -> L("Person", "Άνθρωπος")
    Subject.Room -> L("Room", "Δωμάτιο")
}
