package com.eslamx7.printman.mobile

import android.content.Context
import com.eslamx7.printman.mobile.data.ActivityLogRepository
import com.eslamx7.printman.mobile.data.Capabilities
import com.eslamx7.printman.mobile.data.Printer
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.data.ServerRepository
import com.eslamx7.printman.mobile.data.SettingsRepository
import com.eslamx7.printman.mobile.net.PrintmanApi
import com.eslamx7.printman.mobile.net.SseClient
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharedFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.concurrent.ConcurrentHashMap

private typealias PrintEventData = com.eslamx7.printman.mobile.data.PrintEvent

class AppGraph(context: Context) {
    private val appContext = context.applicationContext
    val servers = ServerRepository(appContext)
    val settings = SettingsRepository(appContext)
    val log = ActivityLogRepository(appContext)
    val fileStager = com.eslamx7.printman.mobile.util.FileStager(appContext)
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    val capabilities = ConcurrentHashMap<String, Capabilities>()
    val printers = ConcurrentHashMap<String, List<Printer>>()

    private val apiLock = Any()
    private val apiCache = HashMap<String, PrintmanApi>()

    val events = EventStreamManager(servers, log, { server -> apiFor(server) }, { id -> apiForId(id) }, scope)

    fun apiFor(server: ServerConfig): PrintmanApi = synchronized(apiLock) {
        val existing = apiCache[server.id]
        if (existing != null) {
            existing.updateConfig(server)
            existing
        } else {
            PrintmanApi(server).also { apiCache[server.id] = it }
        }
    }

    private fun apiForId(serverId: String): PrintmanApi? {
        val server = servers.getById(serverId) ?: return null
        return apiFor(server)
    }

    fun capabilitiesFor(serverId: String): Capabilities =
        capabilities[serverId] ?: Capabilities.legacy()

    fun clearServerCache(serverId: String) {
        capabilities.remove(serverId)
        printers.remove(serverId)
        synchronized(apiLock) { apiCache.remove(serverId) }
    }

    /** Pending files shared from other apps, consumed by PrintFragment. */
    val pendingShareUris = java.util.Collections.synchronizedList(mutableListOf<SharedInput>())
    @Volatile
    var pendingShareText: String? = null

    data class SharedInput(val uri: android.net.Uri, val mimeType: String?)
}

class EventStreamManager(
    private val servers: ServerRepository,
    private val log: ActivityLogRepository,
    private val apiProvider: (ServerConfig) -> PrintmanApi,
    private val apiById: (String) -> PrintmanApi?,
    private val scope: CoroutineScope
) {
    data class ServerEvent(val serverId: String, val event: PrintEventData)

    private val _events = MutableSharedFlow<ServerEvent>(extraBufferCapacity = 64)
    val events: SharedFlow<ServerEvent> = _events

    private val _connected = MutableStateFlow(false)
    val connected: StateFlow<Boolean> = _connected

    private val _serverId = MutableStateFlow<String?>(null)
    val serverId: StateFlow<String?> = _serverId

    private val lock = Any()
    private var desiredServerId: String? = null
    private var active = false
    private var streamJob: Job? = null
    private var generation = 0
    private var streamingServerId: String? = null
    private val recent = LinkedHashMap<String, Long>()

    fun selectServer(id: String?) {
        val restart: Boolean
        synchronized(lock) {
            desiredServerId = id
            restart = active && (streamingServerId != id || streamJob?.isActive != true)
            if (restart) startLocked()
        }
    }

    fun setActive(activeNow: Boolean) {
        synchronized(lock) {
            active = activeNow
            if (activeNow) {
                if (streamingServerId != desiredServerId || streamJob?.isActive != true) startLocked()
            } else {
                stopLocked()
            }
        }
    }

    fun stop() {
        synchronized(lock) {
            active = false
            stopLocked()
        }
    }

    private fun stopLocked() {
        generation++
        streamJob?.cancel()
        streamJob = null
        streamingServerId = null
        _connected.value = false
    }

    private fun startLocked() {
        generation++
        val gen = generation
        streamJob?.cancel()
        streamJob = null
        _connected.value = false
        val id = desiredServerId
        _serverId.value = id
        streamingServerId = id
        if (id == null) return
        val api = apiById(id) ?: return

        streamJob = scope.launch {
            val client = SseClient(api)
            client.stream(
                onConnected = { connected ->
                    synchronized(lock) {
                        if (gen == generation) _connected.value = connected
                    }
                },
                onEvent = { event ->
                    if (!isActive) return@stream
                    if (gen == generation) handleEvent(id, event)
                }
            )
        }
    }

    private fun handleEvent(serverId: String, event: PrintEventData) {
        val now = System.currentTimeMillis()
        synchronized(recent) {
            val id = event.id
            if (!id.isNullOrBlank()) {
                val seen = recent[id]
                if (seen != null && now - seen < 60_000) return
                recent[id] = now
            }
            if (recent.size > 100) {
                val iterator = recent.entries.iterator()
                while (iterator.hasNext()) {
                    val entry = iterator.next()
                    if (now - entry.value > 60_000) iterator.remove() else if (recent.size > 200) iterator.remove()
                }
            }
        }
        log.add(
            type = event.type,
            message = event.message,
            printer = event.printer,
            serverId = serverId,
            source = "server"
        )
        _events.tryEmit(ServerEvent(serverId, event))
    }
}
