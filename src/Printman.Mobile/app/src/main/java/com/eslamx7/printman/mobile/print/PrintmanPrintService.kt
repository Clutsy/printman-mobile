package com.eslamx7.printman.mobile.print

import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.SharedPreferences
import android.os.Build
import android.os.ParcelFileDescriptor
import android.os.SystemClock
import android.util.Log
import android.print.PrintAttributes
import android.print.PrintJobInfo
import android.print.PrinterCapabilitiesInfo
import android.print.PrinterId
import android.print.PrinterInfo
import android.printservice.PrintJob
import android.printservice.PrintService
import android.printservice.PrinterDiscoverySession
import com.eslamx7.printman.mobile.AppGraph
import com.eslamx7.printman.mobile.MainActivity
import com.eslamx7.printman.mobile.PrintmanApp
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.data.Capabilities
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.data.PaperSize
import com.eslamx7.printman.mobile.data.PrintRequestItem
import com.eslamx7.printman.mobile.data.Printer
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.net.ApiException
import com.eslamx7.printman.mobile.net.PrintmanApi
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.util.Collections
import java.util.concurrent.ConcurrentHashMap
import kotlin.math.roundToInt

/**
 * Android PrintService: publishes every printer of every saved Printman server in the system
 * print dialog. Source apps hand over a print-ready PDF, which is uploaded and printed by the server.
 */
class PrintmanPrintService : PrintService() {

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private lateinit var graph: AppGraph
    private lateinit var store: PrintServiceStore
    private lateinit var serverPrefs: SharedPreferences
    private val tracked = ConcurrentHashMap<String, TrackedJob>()
    private val printJobRefs = ConcurrentHashMap<String, PrintJob>()
    private val sessions = Collections.synchronizedSet(mutableSetOf<DiscoverySession>())

    private val serverPrefsListener = SharedPreferences.OnSharedPreferenceChangeListener { _, key ->
        if (key == null || key == "servers") {
            refreshAllSessions()
        }
    }

    private class TrackedJob(
        val printJobId: String,
        val serverId: String,
        val printerName: String,
        val clientRequestId: String,
        val fileName: String
    ) {
        @Volatile var batchId: String? = null
        @Volatile var cancelRequested: Boolean = false
        @Volatile var job: Job? = null
        @Volatile var tempDir: File? = null
    }

    override fun onCreate() {
        super.onCreate()
        instance = this
        graph = (application as PrintmanApp).graph
        store = PrintServiceStore(applicationContext)
        serverPrefs = applicationContext.getSharedPreferences("printman_servers", Context.MODE_PRIVATE)
        serverPrefs.registerOnSharedPreferenceChangeListener(serverPrefsListener)
    }

    override fun onDestroy() {
        try {
            serverPrefs.unregisterOnSharedPreferenceChangeListener(serverPrefsListener)
        } catch (_: Exception) {
        }
        if (instance === this) instance = null
        scope.cancel()
        super.onDestroy()
    }

    override fun onConnected() {
        resumePersistedJobs()
        refreshAllSessions()
    }

    override fun onDisconnected() {
        // Keep active job coroutines running; the system reconnects while jobs are active.
    }

    /** Re-runs discovery on every live session, for example after a server is added or edited. */
    private fun refreshAllSessions() {
        val copy = sessions.toList()
        if (copy.isEmpty()) return
        scope.launch {
            for (session in copy) {
                try {
                    session.requestRefresh(includeCachedFirst = false)
                } catch (_: Throwable) {
                }
            }
        }
    }

    // ---------------------------------------------------------------------
    // Printer discovery
    // ---------------------------------------------------------------------

    override fun onCreatePrinterDiscoverySession(): PrinterDiscoverySession {
        val session = DiscoverySession()
        sessions.add(session)
        return session
    }

    private inner class DiscoverySession : PrinterDiscoverySession() {
        private var discoveryJob: Job? = null
        private var lastRefreshAt = 0L
        private val added = LinkedHashMap<String, PrinterInfo>()

        override fun onStartPrinterDiscovery(priorityList: MutableList<PrinterId>) {
            Log.d(TAG, "onStartPrinterDiscovery")
            requestRefresh(includeCachedFirst = true)
        }

        override fun onStopPrinterDiscovery() {
            discoveryJob?.cancel()
        }

        override fun onValidatePrinters(printerIds: MutableList<PrinterId>) {
            requestRefresh(includeCachedFirst = false, debounceMs = 500, minIntervalMs = 2000)
        }

        override fun onStartPrinterStateTracking(printerId: PrinterId) {
            requestRefresh(includeCachedFirst = false, debounceMs = 500, minIntervalMs = 2000)
        }

        override fun onStopPrinterStateTracking(printerId: PrinterId) {
        }

        override fun onDestroy() {
            discoveryJob?.cancel()
            sessions.remove(this)
        }

        fun requestRefresh(includeCachedFirst: Boolean, debounceMs: Long = 0, minIntervalMs: Long = 0) {
            if (isDestroyed) return
            if (minIntervalMs > 0 && SystemClock.elapsedRealtime() - lastRefreshAt < minIntervalMs) return
            discoveryJob?.cancel()
            discoveryJob = scope.launch {
                try {
                    if (debounceMs > 0) delay(debounceMs)
                    refreshInternal(includeCachedFirst)
                    lastRefreshAt = SystemClock.elapsedRealtime()
                } catch (e: CancellationException) {
                    throw e
                } catch (t: Throwable) {
                    // Never let a printer discovery failure crash the print service process.
                    Log.e(TAG, "Printer discovery failed", t)
                }
            }
        }

        private fun safeAdd(infos: List<PrinterInfo>) {
            if (infos.isEmpty() || isDestroyed) return
            try {
                addPrinters(infos)
                Log.d(TAG, "addPrinters: ${infos.size} printers")
            } catch (t: Throwable) {
                Log.e(TAG, "addPrinters failed", t)
            }
        }

        private fun safeRemove(ids: List<PrinterId>) {
            if (ids.isEmpty() || isDestroyed) return
            try {
                removePrinters(ids)
            } catch (t: Throwable) {
                Log.e(TAG, "removePrinters failed", t)
            }
        }

        private suspend fun refreshInternal(includeCachedFirst: Boolean) {
            if (isDestroyed) return
            val servers = graph.servers.all()
            if (servers.isEmpty()) {
                val stale = added.values.map { it.id }
                added.clear()
                safeRemove(stale)
                return
            }

            if (includeCachedFirst && added.isEmpty()) {
                val cachedList = mutableListOf<PrinterInfo>()
                for (server in servers) {
                    val cached = store.loadPrinters(server.id)
                    for (printer in cached) {
                        val info = try {
                            buildPrinterInfo(server, printer, fromCache = true)
                        } catch (t: Throwable) {
                            Log.e(TAG, "Cached printer build failed: ${printer.name}", t)
                            null
                        }
                        if (info != null) {
                            cachedList.add(info)
                            added[info.id.localId] = info
                        }
                    }
                }
                safeAdd(cachedList)
            }

            val liveRaw = LinkedHashMap<String, List<Printer>>()
            val reachableServers = Collections.synchronizedSet(mutableSetOf<String>())
            coroutineScope {
                for (server in servers) {
                    launch(Dispatchers.IO) {
                        val api = graph.apiFor(server)
                        try {
                            val caps = api.getCapabilities()
                            if (caps != null) graph.capabilities[server.id] = caps
                            val printers = api.getPrinters()
                            graph.printers[server.id] = printers
                            store.savePrinters(server.id, printers)
                            reachableServers.add(server.id)
                            synchronized(liveRaw) { liveRaw[server.id] = printers }
                        } catch (e: CancellationException) {
                            throw e
                        } catch (e: Exception) {
                            // Unreachable server: cached printers stay visible as unavailable.
                            Log.w(TAG, "Server ${server.url} discovery failed: ${e.javaClass.simpleName}: ${e.message}")
                        }
                    }
                }
            }
            if (!kotlin.coroutines.coroutineContext.isActive || isDestroyed) return

            val finalList = LinkedHashMap<String, PrinterInfo>()
            for (server in servers) {
                val raw: List<Pair<Printer, Boolean>> = if (server.id in reachableServers) {
                    synchronized(liveRaw) { liveRaw[server.id].orEmpty().toList() }.map { it to false }
                } else {
                    store.loadPrinters(server.id).map { it to true }
                }
                for ((printer, fromCache) in raw) {
                    val info = try {
                        buildPrinterInfo(server, printer, fromCache)
                    } catch (t: Throwable) {
                        Log.e(TAG, "Printer build failed: ${printer.name}", t)
                        null
                    }
                    if (info != null) finalList[info.id.localId] = info
                }
            }
            Log.d(TAG, "Discovery result: servers=${servers.size}, printers=${finalList.size}, reachable=${reachableServers.size}")

            val staleKeys = added.keys.filter { it !in finalList }
            val toRemove = staleKeys.mapNotNull { added[it]?.id }
            staleKeys.forEach { added.remove(it) }
            safeRemove(toRemove)

            val toAdd = finalList.values.toList()
            for (info in toAdd) added[info.id.localId] = info
            safeAdd(toAdd)
        }
    }

    private fun localId(serverId: String, printerName: String): String = "$serverId$SEP$printerName"

    private fun buildPrinterInfo(server: ServerConfig, printer: Printer, fromCache: Boolean): PrinterInfo {
        val printerId = generatePrinterId(localId(server.id, printer.name))
        val status = if (fromCache || printer.isOffline) PrinterInfo.STATUS_UNAVAILABLE else PrinterInfo.STATUS_IDLE
        val serverName = server.name.ifBlank { server.url }
        val description = buildString {
            append(serverName)
            if (printer.status.isNotBlank()) append(" · ${printer.status}")
            if (fromCache) append(" · ").append(getString(R.string.print_service_cached))
        }
        val builder = PrinterInfo.Builder(printerId, printer.name, status)
            .setDescription(description)
            .setCapabilities(buildCapabilities(printerId, printer))
        if (Build.VERSION.SDK_INT >= 24) {
            try {
                builder.setIconResourceId(R.drawable.ic_print)
            } catch (_: Throwable) {
            }
        }
        try {
            val flags = PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE
            val intent = Intent(this@PrintmanPrintService, MainActivity::class.java)
            builder.setInfoIntent(PendingIntent.getActivity(this@PrintmanPrintService, 0, intent, flags))
        } catch (_: Exception) {
        }
        return builder.build()
    }

    private fun buildCapabilities(printerId: PrinterId, printer: Printer): PrinterCapabilitiesInfo {
        val builder = PrinterCapabilitiesInfo.Builder(printerId)
        val papers: List<PaperSize> = printer.paperSizes.ifEmpty { listOf(PaperSize("A4", 210.0, 297.0)) }
        val defaultIndex = papers.indexOfFirst { it.name.equals("A4", ignoreCase = true) }.let { if (it >= 0) it else 0 }
        val usedIds = mutableSetOf<String>()
        papers.forEachIndexed { index, paper ->
            val baseId = (paper.keyword?.takeIf { it.isNotBlank() } ?: paper.name.ifBlank { "paper" }).trim()
            var mediaId = baseId
            var suffix = 1
            while (!usedIds.add(mediaId)) {
                mediaId = "${baseId}_$suffix"
                suffix++
            }
            val widthMm = paper.widthMm.takeIf { it.isFinite() && it > 0.0 } ?: 210.0
            val heightMm = paper.heightMm.takeIf { it.isFinite() && it > 0.0 } ?: 297.0
            val widthMils = (widthMm / 25.4 * 1000.0).roundToInt().coerceIn(100, 30000)
            val heightMils = (heightMm / 25.4 * 1000.0).roundToInt().coerceIn(100, 30000)
            val media = PrintAttributes.MediaSize(mediaId, paper.name.ifBlank { mediaId }, widthMils, heightMils)
            builder.addMediaSize(media, index == defaultIndex)
        }
        builder.setMinMargins(PrintAttributes.Margins(0, 0, 0, 0))
        builder.addResolution(PrintAttributes.Resolution("300dpi", "300 dpi", 300, 300), true)
        if (printer.supportsColor) {
            builder.setColorModes(
                PrintAttributes.COLOR_MODE_COLOR or PrintAttributes.COLOR_MODE_MONOCHROME,
                PrintAttributes.COLOR_MODE_COLOR
            )
        } else {
            builder.setColorModes(
                PrintAttributes.COLOR_MODE_MONOCHROME,
                PrintAttributes.COLOR_MODE_MONOCHROME
            )
        }
        if (printer.canDuplex) {
            builder.setDuplexModes(
                PrintAttributes.DUPLEX_MODE_NONE or PrintAttributes.DUPLEX_MODE_LONG_EDGE or PrintAttributes.DUPLEX_MODE_SHORT_EDGE,
                PrintAttributes.DUPLEX_MODE_NONE
            )
        } else {
            builder.setDuplexModes(PrintAttributes.DUPLEX_MODE_NONE, PrintAttributes.DUPLEX_MODE_NONE)
        }
        return builder.build()
    }

    // ---------------------------------------------------------------------
    // Print jobs
    // ---------------------------------------------------------------------

    override fun onPrintJobQueued(printJob: PrintJob) {
        val id = printJob.id?.toString() ?: return
        val info = printJob.info ?: run {
            printJob.fail(getString(R.string.print_failed))
            return
        }
        val local = info.printerId?.localId ?: return
        val serverId = local.substringBefore(SEP, "")
        val printerName = local.substringAfter(SEP, "")
        if (serverId.isBlank() || printerName.isBlank()) {
            printJob.fail(getString(R.string.print_failed))
            return
        }
        val server = graph.servers.getById(serverId)
        if (server == null) {
            printJob.fail("Server not configured")
            return
        }
        if (tracked.containsKey(id)) return
        printJobRefs[id] = printJob
        try {
            if (printJob.isQueued) printJob.start()
        } catch (_: Exception) {
        }

        val persisted = store.getJob(id)
        val fileName = persisted?.fileName ?: PrintServiceMapper.safeUploadName(info.label ?: "document")
        val requestId = persisted?.clientRequestId ?: "printjob-$serverId-$id"
        val trackedJob = TrackedJob(id, serverId, printerName, requestId, fileName)
        tracked[id] = trackedJob
        store.putJob(PersistedPrintJob(id, serverId, printerName, requestId, "", fileName, System.currentTimeMillis()))

        val existingBatch = persisted?.batchId?.takeIf { it.isNotBlank() }
        if (existingBatch != null) {
            trackedJob.batchId = existingBatch
            val api = graph.apiFor(server)
            trackedJob.job = graph.scope.launch(Dispatchers.IO) {
                followBatchLoop(id, server, printerName, existingBatch, api)
            }
            return
        }

        val document = try { printJob.document } catch (_: Exception) { null }
        val pfd = try { document?.data } catch (_: Exception) { null }
        if (pfd == null) {
            failTracked(id, getString(R.string.share_unsupported_generic))
            return
        }
        launchProcessing(info, trackedJob, server, pfd)
    }

    override fun onRequestCancelPrintJob(printJob: PrintJob) {
        val id = printJob.id?.toString() ?: return
        val trackedJob = tracked.remove(id)
        val persisted = store.getJob(id)
        printJobRefs.remove(id)
        store.removeJob(id)
        if (trackedJob != null) {
            trackedJob.cancelRequested = true
            trackedJob.job?.cancel()
            cleanupTemp(trackedJob.tempDir)
            trackedJob.tempDir = null
            val batchId = trackedJob.batchId
            if (!batchId.isNullOrBlank()) {
                val server = graph.servers.getById(trackedJob.serverId)
                if (server != null) {
                    val api = graph.apiFor(server)
                    graph.scope.launch(Dispatchers.IO) {
                        try {
                            api.cancelJob(trackedJob.printerName, batchId)
                            graph.log.add(
                                "cancel_requested",
                                "Cancellation requested from Android print dialog for '${trackedJob.printerName}'.",
                                trackedJob.printerName,
                                server.id,
                                "printservice"
                            )
                        } catch (_: Exception) {
                        }
                    }
                }
            }
        } else if (persisted != null && !persisted.batchId.isNullOrBlank()) {
            val server = graph.servers.getById(persisted.serverId)
            if (server != null) {
                val api = graph.apiFor(server)
                graph.scope.launch(Dispatchers.IO) {
                    try { api.cancelJob(persisted.printerName, persisted.batchId!!) } catch (_: Exception) { }
                }
            }
        }
        try {
            printJob.cancel()
        } catch (_: Exception) {
        }
    }

    private fun launchProcessing(printJobInfo: PrintJobInfo?, trackedJob: TrackedJob, server: ServerConfig, pfd: ParcelFileDescriptor) {
        val id = trackedJob.printJobId
        val dir = File(cacheDir, "printservice/$id").apply { mkdirs() }
        trackedJob.tempDir = dir
        trackedJob.job = graph.scope.launch(Dispatchers.IO) {
            var closed = false
            try {
                val pdfFile = File(dir, "document.pdf")
                ParcelFileDescriptor.AutoCloseInputStream(pfd).use { input ->
                    FileOutputStream(pdfFile).use { output -> input.copyTo(output) }
                }
                closed = true
                if (pdfFile.length() == 0L) throw IOException("Empty print document")
                if (trackedJob.cancelRequested) return@launch

                val api = graph.apiFor(server)
                val caps = api.getCapabilities() ?: Capabilities.legacy()
                if (pdfFile.length() > caps.maxUploadBytes) {
                    failTracked(id, getString(R.string.file_too_large, ErrorMessages.formatBytes(caps.maxUploadBytes)))
                    return@launch
                }

                // PrintJob.info/pages must only be read on the main thread; onPrintJobQueued
                // captures this PrintDocumentInfo before the upload coroutine starts.
                val info = printJobInfo
                val attrs = info?.attributes
                var printer = graph.printers[server.id]?.firstOrNull { it.name == trackedJob.printerName }
                if (printer == null) {
                    try {
                        val list = api.getPrinters()
                        graph.printers[server.id] = list
                        printer = list.firstOrNull { it.name == trackedJob.printerName }
                    } catch (_: Exception) {
                    }
                }

                val pages = if (Build.VERSION.SDK_INT >= 24) info?.pages?.map { it.start to it.end } else null
                val pageString = PrintServiceMapper.pageRangeString(pages)
                val paperName = PrintServiceMapper.matchPaperName(
                    printer,
                    attrs?.mediaSize?.id,
                    attrs?.mediaSize?.widthMils ?: 0,
                    attrs?.mediaSize?.heightMils ?: 0
                )
                val color = if (attrs != null) {
                    PrintServiceMapper.colorString(
                        attrs.colorMode,
                        PrintAttributes.COLOR_MODE_COLOR,
                        PrintAttributes.COLOR_MODE_MONOCHROME
                    )
                } else null
                val duplex = if (attrs != null) {
                    PrintServiceMapper.duplexString(
                        attrs.duplexMode,
                        PrintAttributes.DUPLEX_MODE_NONE,
                        PrintAttributes.DUPLEX_MODE_LONG_EDGE,
                        PrintAttributes.DUPLEX_MODE_SHORT_EDGE
                    )
                } else null
                val copies = if (Build.VERSION.SDK_INT >= 24) (info?.copies ?: 1).coerceIn(1, 99) else 1

                val upload = api.uploadFile(pdfFile, trackedJob.fileName, caps.maxUploadBytes)
                if (trackedJob.cancelRequested) return@launch
                val requestItem = PrintRequestItem(
                    fileId = upload.fileId,
                    pages = pageString,
                    copies = copies,
                    paperSize = paperName,
                    orientation = null,
                    duplex = duplex,
                    color = color
                )
                val submission = submitWithRetry(api, trackedJob.printerName, requestItem, trackedJob.clientRequestId, caps)
                if (trackedJob.cancelRequested) {
                    if (!submission.batchId.isNullOrBlank()) {
                        try { api.cancelJob(trackedJob.printerName, submission.batchId) } catch (_: Exception) { }
                    }
                    return@launch
                }
                graph.log.add(
                    "queued",
                    "Print service sent '${trackedJob.fileName}' to '${trackedJob.printerName}'.",
                    trackedJob.printerName,
                    server.id,
                    "printservice"
                )
                val batchId = submission.batchId
                if (batchId.isNullOrBlank()) {
                    // Legacy server: no batch status endpoint. The job is now in the server queue.
                    completeLegacyTracked(id)
                    return@launch
                }
                trackedJob.batchId = batchId
                store.putJob(
                    PersistedPrintJob(
                        trackedJob.printJobId, trackedJob.serverId, trackedJob.printerName,
                        trackedJob.clientRequestId, batchId, trackedJob.fileName, System.currentTimeMillis()
                    )
                )
                followBatchLoop(id, server, trackedJob.printerName, batchId, api)
            } catch (e: CancellationException) {
                if (!closed) {
                    try { pfd.close() } catch (_: Exception) { }
                }
                if (!trackedJob.cancelRequested) {
                    cleanupTracked(id)
                }
                throw e
            } catch (t: Throwable) {
                if (!closed) {
                    try { pfd.close() } catch (_: Throwable) { }
                }
                if (!trackedJob.cancelRequested) {
                    Log.e(TAG, "Print job processing failed", t)
                    val message = getString(R.string.print_failed) + ": " + ErrorMessages.describe(this@PrintmanPrintService, t)
                    failTracked(id, message)
                }
            }
        }
    }

    private suspend fun submitWithRetry(
        api: PrintmanApi,
        printerName: String,
        item: PrintRequestItem,
        requestId: String,
        caps: Capabilities
    ) = try {
        api.submitPrint(printerName, listOf(item), requestId)
    } catch (e: ApiException) {
        if (caps.feature("requestIdempotency") && (e is ApiException.Unreachable || e is ApiException.Timeout)) {
            delay(800)
            api.submitPrint(printerName, listOf(item), requestId)
        } else {
            throw e
        }
    }

    private suspend fun followBatchLoop(
        id: String,
        server: ServerConfig,
        printerName: String,
        batchId: String,
        api: PrintmanApi
    ) {
        var consecutiveErrors = 0
        while (kotlin.coroutines.coroutineContext.isActive) {
            val trackedJob = tracked[id] ?: return
            if (trackedJob.cancelRequested) return
            val status = try {
                api.getBatchStatus(batchId)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                consecutiveErrors++
                if (consecutiveErrors >= 5) {
                    failTracked(id, getString(R.string.print_failed) + ": " + ErrorMessages.describe(this, e))
                    return
                }
                delay(1000L * consecutiveErrors)
                continue
            }
            consecutiveErrors = 0
            if (status == null) {
                failTracked(id, getString(R.string.print_failed))
                return
            }
            when (status.state) {
                "completed" -> {
                    completeTracked(id)
                    graph.log.add("completed", "Print job completed on '$printerName'.", printerName, server.id, "printservice")
                    return
                }
                "failed" -> {
                    val message = getString(R.string.print_failed) + (status.message?.let { ": $it" } ?: "")
                    failTracked(id, message)
                    return
                }
                "canceled" -> {
                    cancelTracked(id)
                    return
                }
            }
            delay(1200)
        }
    }

    private fun completeLegacyTracked(id: String) {
        scope.launch {
            val ref = printJobRefs[id]
            if (ref != null) {
                try { ref.complete() } catch (_: Exception) { }
            }
            cleanupTracked(id)
        }
    }

    private fun completeTracked(id: String) {
        scope.launch {
            val ref = printJobRefs[id]
            if (ref != null) {
                try {
                    if (!ref.isCompleted && !ref.isCancelled && !ref.isFailed) ref.complete()
                } catch (_: Exception) {
                }
            }
            cleanupTracked(id)
        }
    }

    private fun failTracked(id: String, message: String) {
        scope.launch {
            val ref = printJobRefs[id]
            if (ref != null) {
                try {
                    if (!ref.isCompleted && !ref.isCancelled && !ref.isFailed) ref.fail(message)
                } catch (_: Exception) {
                }
            }
            val persisted = store.getJob(id)
            if (persisted != null) {
                graph.log.add("error", message, persisted.printerName, persisted.serverId, "printservice")
            }
            cleanupTracked(id)
        }
    }

    private fun cancelTracked(id: String) {
        scope.launch {
            val ref = printJobRefs[id]
            if (ref != null) {
                try { if (!ref.isCancelled && !ref.isCompleted) ref.cancel() } catch (_: Exception) { }
            }
            cleanupTracked(id)
        }
    }

    private fun cleanupTracked(id: String) {
        val trackedJob = tracked.remove(id)
        printJobRefs.remove(id)
        store.removeJob(id)
        cleanupTemp(trackedJob?.tempDir)
        trackedJob?.tempDir = null
    }

    private fun cleanupTemp(dir: File?) {
        try {
            dir?.deleteRecursively()
        } catch (_: Exception) {
        }
    }

    // ---------------------------------------------------------------------
    // Resume after process death
    // ---------------------------------------------------------------------

    private fun resumePersistedJobs() {
        if (Build.VERSION.SDK_INT < 24) return
        val active = try {
            getActivePrintJobs()
        } catch (_: Throwable) {
            return
        }
        val activeIds = active.mapNotNull { it.id?.toString() }.toSet()
        for (persisted in store.loadJobs()) {
            if (persisted.printJobId !in activeIds) {
                store.removeJob(persisted.printJobId)
            }
        }
        for (printJob in active) {
            val id = printJob.id?.toString() ?: continue
            if (tracked.containsKey(id)) continue
            printJobRefs[id] = printJob
            try {
                if (printJob.isQueued) printJob.start()
            } catch (_: Exception) {
            }
            val info = printJob.info ?: continue
            val local = info.printerId?.localId ?: continue
            val serverId = local.substringBefore(SEP, "")
            val printerName = local.substringAfter(SEP, "")
            val server = graph.servers.getById(serverId) ?: continue
            val persisted = store.getJob(id)
            val fileName = persisted?.fileName ?: PrintServiceMapper.safeUploadName(info.label ?: "document")
            val requestId = persisted?.clientRequestId ?: "printjob-$serverId-$id"
            val trackedJob = TrackedJob(id, serverId, printerName, requestId, fileName)
            tracked[id] = trackedJob

            val batchId = persisted?.batchId?.takeIf { it.isNotBlank() }
            if (batchId != null) {
                trackedJob.batchId = batchId
                val api = graph.apiFor(server)
                trackedJob.job = graph.scope.launch(Dispatchers.IO) {
                    followBatchLoop(id, server, printerName, batchId, api)
                }
            } else {
                store.putJob(PersistedPrintJob(id, serverId, printerName, requestId, "", fileName, System.currentTimeMillis()))
                val pfd = try { printJob.document?.data } catch (_: Exception) { null }
                if (pfd == null) {
                    failTracked(id, getString(R.string.print_failed))
                } else {
                    launchProcessing(info, trackedJob, server, pfd)
                }
            }
        }
    }

    companion object {
        private const val TAG = "PrintmanPrintService"
        private const val SEP = "\u001F"

        @Volatile
        private var instance: PrintmanPrintService? = null

        /** Asks the running print service to re-discover printers after a server change. */
        fun refreshDiscoveryNow() {
            instance?.refreshAllSessions()
        }
    }
}
