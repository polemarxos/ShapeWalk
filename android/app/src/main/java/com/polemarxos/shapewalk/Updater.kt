package com.polemarxos.shapewalk

import android.content.Context
import android.content.Intent
import android.content.pm.PackageInfo
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.Settings
import androidx.core.content.FileProvider
import com.polemarxos.shapewalk.core.hex
import java.io.File
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/** Finds a newer release on GitHub, downloads it, checks it and hands it to Android's installer. */
object Updater {
    private const val PAGE = "https://github.com/polemarxos/ShapeWalk/releases"
    private const val APK = "ShapeWalk.apk"

    fun versionFrom(url: String?) = Regex("https://github\\.com/polemarxos/ShapeWalk/releases/tag/(\\d{1,5}\\.\\d{1,5}\\.\\d{1,5})", RegexOption.IGNORE_CASE).matchEntire(url ?: "")?.groupValues?.get(1)

    fun isNewer(a: String, b: String): Boolean {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }
        val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0..2) { val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }; if (d != 0) return d > 0 }
        return false
    }

    fun hashFor(sums: String, file: String) = sums.lines().firstNotNullOfOrNull { Regex("([0-9a-fA-F]{64}) [ *](.+)").matchEntire(it.trim())?.takeIf { m -> m.groupValues[2] == file }?.groupValues?.get(1)?.lowercase() }

    private fun open(url: String, follow: Boolean) = (URL(url).openConnection() as HttpURLConnection).apply { instanceFollowRedirects = follow; connectTimeout = 15_000; readTimeout = 30_000 }

    /** A newer version, or null. Not on the main thread. */
    fun newer(): String? {
        val c = open("$PAGE/latest", false)
        try {
            if (c.responseCode !in 300..399) throw IOException("HTTP ${c.responseCode}")
            return versionFrom(c.getHeaderField("Location"))?.takeIf { isNewer(it, BuildConfig.VERSION_NAME) }
        } finally { c.disconnect() }
    }

    /** Downloads and checks. Not on the main thread. */
    fun download(ctx: Context, version: String, progress: (Int) -> Unit): File {
        val base = "$PAGE/download/$version/"
        val s = open(base + "SHA256SUMS.txt", true)
        val sums = try { if (s.responseCode != 200) throw IOException("HTTP ${s.responseCode}"); s.inputStream.use { it.readBytes().toString(Charsets.UTF_8) } } finally { s.disconnect() }
        val expected = hashFor(sums, APK) ?: throw IOException("$APK is not in the list")
        val dir = File(ctx.cacheDir, "update").apply { deleteRecursively(); mkdirs() }
        val f = File(dir, APK)
        val md = MessageDigest.getInstance("SHA-256")
        val c = open(base + APK, true)
        try {
            if (c.responseCode != 200) throw IOException("HTTP ${c.responseCode}")
            val total = c.contentLengthLong
            var done = 0L; var last = -1
            c.inputStream.use { i -> f.outputStream().use { o ->
                val b = ByteArray(65536)
                while (true) {
                    val n = i.read(b); if (n < 0) break
                    o.write(b, 0, n); md.update(b, 0, n); done += n
                    val p = if (total > 0) (done * 100 / total).toInt() else 0
                    if (p != last) { last = p; progress(p) }
                }
            } }
        } finally { c.disconnect() }
        if (md.digest().hex() != expected || !isOurs(ctx, f)) { f.delete(); throw IOException(L("The download is not what was published, so it is not installed.", "Η λήψη δεν είναι αυτή που δημοσιεύτηκε, γι' αυτό δεν εγκαθίσταται.")) }
        return f
    }

    private fun signers(p: PackageInfo?) = p?.signingInfo?.apkContentsSigners?.map { it.toCharsString() }?.toSet().orEmpty()

    /** The same app, signed with the same key, and newer. Android checks the key once more when it installs. */
    private fun isOurs(c: Context, apk: File): Boolean {
        val pm = c.packageManager
        val new = pm.getPackageArchiveInfo(apk.path, PackageManager.GET_SIGNING_CERTIFICATES) ?: return false
        val old = pm.getPackageInfo(c.packageName, PackageManager.GET_SIGNING_CERTIFICATES)
        return new.packageName == c.packageName && new.longVersionCode > old.longVersionCode && signers(new).isNotEmpty() && signers(new) == signers(old)
    }

    fun canInstall(c: Context) = c.packageManager.canRequestPackageInstalls()
    fun allowIntent(c: Context) = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${c.packageName}"))
    fun installIntent(c: Context, apk: File) = Intent(Intent.ACTION_VIEW).setDataAndType(FileProvider.getUriForFile(c, "${c.packageName}.files", apk), "application/vnd.android.package-archive")
        .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
}
