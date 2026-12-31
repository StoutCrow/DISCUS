/*
 * HomeNetwork.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.link

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.os.Build
import javax.net.SocketFactory
import kotlin.coroutines.resume
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.buffer
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.mapNotNull
import kotlinx.coroutines.suspendCancellableCoroutine
import timber.log.Timber

/** A PC with Discus Desktop that says on the network where it is. */
data class FoundDevice(val id: String, val host: String, val port: Int, val name: String = "")

/** The Wi-Fi or cable at home, past a VPN or mobile data that would otherwise be used. */
class HomeNetwork(context: Context) {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val discovery = context.getSystemService(NsdManager::class.java)

    /** Makes sockets on the home network; null when the phone is not on one or [host] isn't. */
    @Suppress("DEPRECATION") // the newer way is to be told of changes, which nothing here needs
    fun sockets(host: String): SocketFactory? = connectivity.allNetworks.firstOrNull { network ->
        val can = connectivity.getNetworkCapabilities(network)
        can != null && can.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN) &&
            HOME.any(can::hasTransport) && HomeAddress.isNear(host, addressesOn(network))
    }?.socketFactory

    private fun addressesOn(network: Network) =
        connectivity.getLinkProperties(network)?.linkAddresses.orEmpty()
            .map { it.address to it.prefixLength }

    /** The PCs there are now and those that appear later, for as long as this is collected. */
    fun find(): Flow<FoundDevice> = services().buffer(Channel.UNLIMITED).mapNotNull { service ->
        // One after the other: older Android versions refuse a second one meanwhile.
        resolve(service)?.let(::deviceOf)
    }

    private fun services(): Flow<NsdServiceInfo> = callbackFlow {
        val listener = object : NsdManager.DiscoveryListener {
            override fun onServiceFound(service: NsdServiceInfo) {
                trySend(service)
            }

            override fun onServiceLost(service: NsdServiceInfo) = Unit
            override fun onDiscoveryStarted(type: String) = Unit
            override fun onDiscoveryStopped(type: String) = Unit
            override fun onStopDiscoveryFailed(type: String, error: Int) = Unit
            override fun onStartDiscoveryFailed(type: String, error: Int) {
                // The last known address still works.
                Timber.i("Can't look for devices: %d", error)
            }
        }
        discovery.discoverServices(SERVICE, NsdManager.PROTOCOL_DNS_SD, listener)
        awaitClose {
            // It throws when the search never started.
            runCatching { discovery.stopServiceDiscovery(listener) }
        }
    }

    @Suppress("DEPRECATION") // its follower needs Android 14
    private suspend fun resolve(service: NsdServiceInfo): NsdServiceInfo? =
        suspendCancellableCoroutine { waiting ->
            discovery.resolveService(
                service,
                object : NsdManager.ResolveListener {
                    override fun onServiceResolved(info: NsdServiceInfo) {
                        if (waiting.isActive) waiting.resume(info)
                    }

                    override fun onResolveFailed(info: NsdServiceInfo, error: Int) {
                        if (waiting.isActive) waiting.resume(null)
                    }
                }
            )
        }

    @Suppress("DEPRECATION")
    private fun deviceOf(info: NsdServiceInfo): FoundDevice? {
        val id = info.attributes["id"]?.toString(Charsets.UTF_8)
        val host = info.host?.hostAddress?.takeIf(HomeAddress::isUsable)
        return if (id == null ||
            host == null
        ) {
            null
        } else {
            FoundDevice(id, host, info.port, info.serviceName.orEmpty())
        }
    }

    companion object {
        private const val SERVICE = "_discus._tcp"
        private val HOME =
            listOf(NetworkCapabilities.TRANSPORT_WIFI, NetworkCapabilities.TRANSPORT_ETHERNET)

        /** From Android 17 the home network needs a permission that Discus doesn't ask for. */
        val allowed: Boolean get() = Build.VERSION.SDK_INT <= Build.VERSION_CODES.BAKLAVA
    }
}
