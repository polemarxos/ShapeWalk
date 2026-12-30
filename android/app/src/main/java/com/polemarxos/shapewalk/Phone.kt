package com.polemarxos.shapewalk

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import com.polemarxos.shapewalk.core.*
import java.io.IOException
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.Socket
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.PrivateKey
import java.security.spec.ECGenParameterSpec

/** The phone's key lives in the Android Keystore: it can sign, but nobody can copy it, not even this app. */
object DeviceKey {
    private const val ALIAS = "shapewalk-device"
    fun load(): Identity {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? PrivateKey)?.let { k -> return Identity(Curve.raw(ks.getCertificate(ALIAS).publicKey), k) }
        val pair = KeyPairGenerator.getInstance(KeyProperties.KEY_ALGORITHM_EC, "AndroidKeyStore").apply {
            initialize(KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_SIGN).setAlgorithmParameterSpec(ECGenParameterSpec("secp256r1")).setDigests(KeyProperties.DIGEST_SHA256).build())
        }.generateKeyPair()
        return Identity(Curve.raw(pair.public), pair.private)
    }
}

/** The Wi-Fi (or cable), also when a VPN is on. */
class PhoneLan(c: Context, private val changed: () -> Unit) : Lan() {
    private val cm = c.getSystemService(ConnectivityManager::class.java)
    @Volatile private var net: Network? = null
    @Volatile private var link: LinkProperties? = null
    /** A VPN that is on doesn't let ShapeWalk use the Wi-Fi. */
    @Volatile var vpnBlocks = false; private set
    val hasNetwork get() = nets().isNotEmpty()

    private val callback = object : ConnectivityManager.NetworkCallback() {
        override fun onLinkPropertiesChanged(n: Network, l: LinkProperties) {
            val other = n != net || l.linkAddresses != link?.linkAddresses
            net = n; link = l
            if (other) { vpnBlocks = false; changed() }
        }
        override fun onLost(n: Network) { if (n == net) { net = null; link = null; vpnBlocks = false; changed() } }
    }

    init {
        // NOT_VPN is part of every request by default, so a VPN over the Wi-Fi is never taken for the Wi-Fi itself
        cm.registerNetworkCallback(NetworkRequest.Builder().addTransportType(NetworkCapabilities.TRANSPORT_WIFI).addTransportType(NetworkCapabilities.TRANSPORT_ETHERNET)
            .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET).build(), callback)
    }

    override fun gateways() = link?.routes.orEmpty().filter { it.isDefaultRoute }.mapNotNull { (it.gateway as? Inet4Address)?.hostAddress }.filter { it != "0.0.0.0" }

    private fun tryBind(a: (Network) -> Unit) {
        val n = net ?: return
        try { a(n); vpnBlocks = false } catch (e: IOException) {
            // refused by a VPN without bypass: the ordinary way may still work
            if (!vpnBlocks) Log.write("The Wi-Fi can't be used directly: $e")
            vpnBlocks = true
        }
    }
    override fun bind(s: Socket) = tryBind { it.bindSocket(s) }
    override fun bind(s: DatagramSocket) = tryBind { it.bindSocket(s) }
}
