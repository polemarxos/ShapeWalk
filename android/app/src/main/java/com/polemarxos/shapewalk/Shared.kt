package com.polemarxos.shapewalk

import android.content.Context
import android.os.Build
import android.provider.Settings.Global
import com.polemarxos.shapewalk.core.*
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

object Lang {
    @Volatile var greek = false
    fun use(language: String) { greek = if (language == "") Locale.getDefault().language == "el" else language == "el" }
}

/** English or Greek text. */
fun L(en: String, el: String) = if (Lang.greek) el else en

/** An error code in words for the user. */
fun explain(code: String): String = when (code) {
    "offline" -> L("The computer didn't answer. Open ShapeWalk there, and check that both are on the same Wi-Fi.", "Ο υπολογιστής δεν απάντησε. Άνοιξε εκεί το ShapeWalk και έλεγξε ότι είστε στο ίδιο Wi-Fi.")
    "lost" -> L("The connection was lost and didn't come back.", "Η σύνδεση χάθηκε και δεν επανήλθε.")
    "identity" -> L("A different computer answered, so the connection was stopped for your safety.", "Απάντησε άλλος υπολογιστής, οπότε η σύνδεση σταμάτησε για την ασφάλειά σου.")
    "unpaired" -> L("The computer no longer knows this phone. Connect them again.", "Ο υπολογιστής δεν γνωρίζει πια αυτό το κινητό. Σύνδεσέ τα ξανά.")
    "space" -> L("There isn't enough free space on the computer.", "Δεν υπάρχει αρκετός ελεύθερος χώρος στον υπολογιστή.")
    "theirfolder", "folder" -> L("The computer can't write to ShapeWalk's folder.", "Ο υπολογιστής δεν μπορεί να γράψει στον φάκελο του ShapeWalk.")
    "closed", "token" -> L("This QR code is not valid any more. Scan the one that shows now in ShapeWalk on the computer.", "Αυτό το QR δεν ισχύει. Σκάναρε αυτό που φαίνεται τώρα στο ShapeWalk του υπολογιστή.")
    "busy" -> L("The computer is busy with another request.", "Ο υπολογιστής είναι απασχολημένος με άλλο αίτημα.")
    "version" -> L("ShapeWalk on the phone and on the computer don't match. Update both.", "Το ShapeWalk στο κινητό και στον υπολογιστή δεν ταιριάζουν. Ενημέρωσέ τα και τα δύο.")
    "nofiles" -> L("There are no photos to send.", "Δεν υπάρχουν φωτογραφίες για αποστολή.")
    "cancel" -> L("Cancelled", "Ακυρώθηκε")
    else -> L("Something went wrong with the connection.", "Κάτι πήγε στραβά με τη σύνδεση.")
}

/** Settings on this phone. */
class Prefs(private val c: Context) : Settings {
    private val p = c.getSharedPreferences("settings", Context.MODE_PRIVATE)

    override val name: String
        get() = Names.deviceName((try { Global.getString(c.contentResolver, Global.DEVICE_NAME) } catch (_: SecurityException) { null }) ?: Build.MODEL ?: "Android")
    override val askBefore = true
    var language: String get() = p.getString("lang", "")!!; set(v) = p.edit().putString("lang", v).apply()
    /** Photos by itself at every step, or only with the button. */
    var auto: Boolean get() = p.getBoolean("auto", true); set(v) = p.edit().putBoolean("auto", v).apply()

    override var peers: List<Peer> = read()
        @Synchronized set(v) {
            field = v
            val a = JSONArray()
            for (x in v) a.put(JSONObject().put("id", x.id).put("name", x.name).put("kind", x.kind).put("ip", x.ip).put("port", x.port))
            p.edit().putString("peers", a.toString()).commit()
        }

    private fun read(): List<Peer> = try {
        val a = JSONArray(p.getString("peers", "[]"))
        List(a.length()) { a.getJSONObject(it) }.map { Peer(J.str(it, "id"), J.str(it, "name"), J.str(it, "kind"), J.str(it, "ip"), J.num(it, "port").toInt()) }.filter { it.id.length == 64 }
    } catch (_: org.json.JSONException) { emptyList() }
}

/** Last 300 lines. Never holds keys or codes. */
object Log {
    private val lines = ArrayDeque<String>()
    private var file: File? = null
    fun open(f: File) { file = f; try { if (f.exists()) synchronized(lines) { lines.addAll(f.readLines().takeLast(300)) } } catch (_: java.io.IOException) {} }
    fun write(s: String) = synchronized(lines) {
        android.util.Log.i("ShapeWalk", s)
        lines.addLast(SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.ROOT).format(Date()) + "  " + s.replace('\n', ' ').take(1500))
        while (lines.size > 300) lines.removeFirst()
        try { file?.writeText(lines.joinToString("\n")) } catch (_: java.io.IOException) {}
    }
    fun text() = synchronized(lines) { lines.joinToString("\n") }
}
