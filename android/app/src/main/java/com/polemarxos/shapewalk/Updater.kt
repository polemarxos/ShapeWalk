package com.polemarxos.shapewalk

import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

/** Is there a newer release on GitHub? Only looks: the user downloads it from the app's page. */
object Updater {
    const val PAGE = "https://polemarxos.github.io/app/shapewalk-android/"

    fun versionFrom(url: String?) = Regex("https://github\\.com/polemarxos/ShapeWalk/releases/tag/(\\d{1,5}\\.\\d{1,5}\\.\\d{1,5})", RegexOption.IGNORE_CASE).matchEntire(url ?: "")?.groupValues?.get(1)

    fun isNewer(a: String, b: String): Boolean {
        val x = a.split('.').map { it.toIntOrNull() ?: 0 }
        val y = b.split('.').map { it.toIntOrNull() ?: 0 }
        for (i in 0..2) { val d = x.getOrElse(i) { 0 } - y.getOrElse(i) { 0 }; if (d != 0) return d > 0 }
        return false
    }

    /** Not on the main thread. */
    fun newer(): String? {
        val c = URL("https://github.com/polemarxos/ShapeWalk/releases/latest").openConnection() as HttpURLConnection
        c.instanceFollowRedirects = false; c.connectTimeout = 10_000; c.readTimeout = 10_000
        try {
            if (c.responseCode !in 300..399) throw IOException("HTTP ${c.responseCode}")
            return versionFrom(c.getHeaderField("Location"))?.takeIf { isNewer(it, BuildConfig.VERSION_NAME) }
        } finally { c.disconnect() }
    }
}
