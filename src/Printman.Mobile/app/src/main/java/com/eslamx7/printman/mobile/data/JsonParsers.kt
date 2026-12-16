package com.eslamx7.printman.mobile.data

import org.json.JSONArray
import org.json.JSONObject

/**
 * Tolerant JSON readers for the Printman HTTP API.
 * Missing fields get safe defaults and unknown fields are ignored, so old and new servers work.
 */
object JsonParsers {

    fun optStringAny(o: JSONObject, key: String, default: String? = null): String? {
        if (!o.has(key) || o.isNull(key)) return default
        val v = o.opt(key) ?: return default
        return when (v) {
            is String -> v
            is Number, is Boolean -> v.toString()
            else -> v.toString()
        }
    }

    fun optIntAny(o: JSONObject, key: String, default: Int = 0): Int {
        if (!o.has(key) || o.isNull(key)) return default
        return when (val v = o.opt(key)) {
            is Number -> v.toInt()
            is String -> {
                val trimmed = v.trim()
                trimmed.toIntOrNull() ?: statusCodeFromName(trimmed) ?: default
            }
            is Boolean -> if (v) 1 else 0
            else -> default
        }
    }

    fun optLongAny(o: JSONObject, key: String, default: Long = 0L): Long {
        if (!o.has(key) || o.isNull(key)) return default
        return when (val v = o.opt(key)) {
            is Number -> v.toLong()
            is String -> v.trim().toLongOrNull() ?: default
            else -> default
        }
    }

    fun optBoolAny(o: JSONObject, key: String, default: Boolean = false): Boolean {
        if (!o.has(key) || o.isNull(key)) return default
        return when (val v = o.opt(key)) {
            is Boolean -> v
            is Number -> v.toInt() != 0
            is String -> when (v.trim().lowercase()) {
                "true", "1", "yes" -> true
                "false", "0", "no" -> false
                else -> default
            }
            else -> default
        }
    }

    fun optDoubleAny(o: JSONObject, key: String, default: Double = 0.0): Double {
        if (!o.has(key) || o.isNull(key)) return default
        return when (val v = o.opt(key)) {
            is Number -> v.toDouble()
            is String -> v.trim().toDoubleOrNull() ?: default
            else -> default
        }
    }

    private fun statusCodeFromName(name: String): Int? = when (name.lowercase()) {
        "queued" -> 0
        "spooling" -> 1
        "printing" -> 2
        "paused" -> 3
        "error" -> 4
        "paperjam", "paper_jam" -> 5
        "paperout", "paper_out" -> 6
        "offline" -> 7
        "deleting" -> 8
        "completed" -> 9
        "unknown" -> 10
        else -> null
    }

    fun defaultStatusDescription(code: Int): String = when (code) {
        0 -> "Queued"
        1 -> "Spooling"
        2 -> "Printing"
        3 -> "Paused"
        4 -> "Error"
        5 -> "Paper jam"
        6 -> "Out of paper"
        7 -> "Offline"
        8 -> "Deleting"
        9 -> "Completed"
        else -> "Unknown"
    }

    fun parsePaperSize(o: JSONObject): PaperSize {
        val name = optStringAny(o, "name") ?: optStringAny(o, "keyword") ?: "A4"
        var widthMm = optDoubleAny(o, "widthMm", 0.0)
        var heightMm = optDoubleAny(o, "heightMm", 0.0)
        if (widthMm <= 0.0) {
            widthMm = optDoubleAny(o, "widthHundredthsInch", 0.0) * 0.254
        }
        if (heightMm <= 0.0) {
            heightMm = optDoubleAny(o, "heightHundredthsInch", 0.0) * 0.254
        }
        if (widthMm <= 0.0) widthMm = 210.0
        if (heightMm <= 0.0) heightMm = 297.0
        val rawKind = if (o.has("rawKind") && !o.isNull("rawKind")) optIntAny(o, "rawKind", 0) else null
        return PaperSize(
            name = name,
            widthMm = widthMm,
            heightMm = heightMm,
            keyword = optStringAny(o, "keyword"),
            rawKind = rawKind
        )
    }

    fun parsePrinter(o: JSONObject): Printer {
        val papers = mutableListOf<PaperSize>()
        val paperArray = o.optJSONArray("supportedPaperSizes")
        if (paperArray != null) {
            for (i in 0 until paperArray.length()) {
                val item = paperArray.optJSONObject(i) ?: continue
                papers.add(parsePaperSize(item))
            }
        }
        val resolutions = mutableListOf<String>()
        val resArray = o.optJSONArray("supportedResolutions")
        if (resArray != null) {
            for (i in 0 until resArray.length()) {
                when (val entry = resArray.opt(i)) {
                    null -> {}
                    is JSONObject -> {
                        val x = optIntAny(entry, "x", 0)
                        val y = optIntAny(entry, "y", 0)
                        if (x > 0 && y > 0) resolutions.add("${x}x$y")
                    }
                    else -> resolutions.add(entry.toString())
                }
            }
        }
        return Printer(
            name = optStringAny(o, "name") ?: "Printer",
            isDefault = optBoolAny(o, "isDefault", false),
            status = optStringAny(o, "status") ?: "Ready",
            portName = optStringAny(o, "portName"),
            driverName = optStringAny(o, "driverName"),
            supportsColor = optBoolAny(o, "supportsColor", false),
            canDuplex = optBoolAny(o, "canDuplex", false),
            paperSizes = papers,
            resolutions = resolutions
        )
    }

    fun parsePrinters(array: JSONArray): List<Printer> {
        val result = mutableListOf<Printer>()
        for (i in 0 until array.length()) {
            val item = array.optJSONObject(i) ?: continue
            result.add(parsePrinter(item))
        }
        return result
    }

    fun parsePrinterStatus(o: JSONObject): PrinterStatusInfo = PrinterStatusInfo(
        printerName = optStringAny(o, "printerName") ?: "",
        statusText = optStringAny(o, "statusText") ?: "Ready",
        isOnline = optBoolAny(o, "isOnline", true),
        hasError = optBoolAny(o, "hasError", false),
        isPaperJam = optBoolAny(o, "isPaperJam", false),
        isOutOfPaper = optBoolAny(o, "isOutOfPaper", false),
        isDoorOpen = optBoolAny(o, "isDoorOpen", false),
        isBusy = optBoolAny(o, "isBusy", false),
        isPaused = optBoolAny(o, "isPaused", false),
        queuedJobCount = optIntAny(o, "queuedJobCount", 0)
    )

    fun parsePrintJob(o: JSONObject): PrintJob {
        val code = optIntAny(o, "statusCode", 0)
        return PrintJob(
            jobId = optIntAny(o, "jobId", 0),
            pipelineJobId = optStringAny(o, "pipelineJobId")?.takeIf { it.isNotBlank() && it != "null" },
            printerName = optStringAny(o, "printerName"),
            documentName = optStringAny(o, "documentName") ?: "Document",
            userName = optStringAny(o, "userName"),
            totalPages = optIntAny(o, "totalPages", 0),
            pagesPrinted = optIntAny(o, "pagesPrinted", 0),
            sizeBytes = optLongAny(o, "sizeBytes", 0L),
            submittedAt = optStringAny(o, "submittedAt"),
            statusCode = code,
            statusDescription = optStringAny(o, "statusDescription") ?: defaultStatusDescription(code),
            isPipeline = optBoolAny(o, "isPrintmanPipelineJob", false),
            canCancel = optBoolAny(o, "canCancel", true)
        )
    }

    fun parseQueue(o: JSONObject): QueueSnapshot {
        val jobs = mutableListOf<PrintJob>()
        val jobsArray = o.optJSONArray("jobs")
        if (jobsArray != null) {
            for (i in 0 until jobsArray.length()) {
                val item = jobsArray.optJSONObject(i) ?: continue
                jobs.add(parsePrintJob(item))
            }
        }
        val statusObj = o.optJSONObject("status")
        return QueueSnapshot(
            printer = optStringAny(o, "printer"),
            status = statusObj?.let { parsePrinterStatus(it) },
            jobs = jobs
        )
    }

    fun parseQueues(root: Any?): List<QueueSnapshot> {
        val list = mutableListOf<QueueSnapshot>()
        val array: JSONArray? = when (root) {
            is JSONObject -> root.optJSONArray("queues") ?: return emptyList()
            is JSONArray -> root
            else -> null
        }
        if (array != null) {
            for (i in 0 until array.length()) {
                val item = array.optJSONObject(i) ?: continue
                list.add(parseQueue(item))
            }
        }
        return list
    }

    fun parseUpload(o: JSONObject): UploadResponse = UploadResponse(
        fileId = optStringAny(o, "fileId") ?: "",
        fileName = optStringAny(o, "fileName") ?: "",
        fileSize = optLongAny(o, "fileSize", 0L),
        pageCount = optIntAny(o, "pageCount", 1),
        isDuplicate = optBoolAny(o, "isDuplicate", false),
        extension = optStringAny(o, "extension") ?: ""
    )

    fun parseAuthStatus(o: JSONObject): Pair<Boolean, Boolean> =
        optBoolAny(o, "required", false) to optBoolAny(o, "authenticated", false)

    fun parseVerify(o: JSONObject): Pair<Boolean, String> {
        val success = optBoolAny(o, "success", false)
        val token = optStringAny(o, "token") ?: optStringAny(o, "sessionToken") ?: ""
        return success to token
    }

    fun parseForceMonochrome(o: JSONObject): Boolean = optBoolAny(o, "forceMonochrome", false)

    fun parseCapabilities(o: JSONObject): Capabilities {
        val mb = optIntAny(o, "maxUploadMb", 50).coerceAtLeast(1)
        val bytes = optLongAny(o, "maxUploadBytes", mb * 1024L * 1024L).let {
            if (it > 0) it else mb * 1024L * 1024L
        }
        val extensions = mutableListOf<String>()
        val extArray = o.optJSONArray("supportedExtensions")
        if (extArray != null) {
            for (i in 0 until extArray.length()) {
                val s = extArray.optString(i, "")
                if (s.isNotBlank()) {
                    extensions.add(if (s.startsWith(".")) s.lowercase() else ".${s.lowercase()}")
                }
            }
        }
        val features = mutableMapOf<String, Boolean>()
        val featureObj = o.optJSONObject("features")
        if (featureObj != null) {
            val keys = featureObj.keys()
            while (keys.hasNext()) {
                val key = keys.next()
                features[key] = optBoolAny(featureObj, key, false)
            }
        }
        return Capabilities(
            apiVersion = optIntAny(o, "apiVersion", 1),
            serverVersion = optStringAny(o, "serverVersion") ?: "unknown",
            platform = optStringAny(o, "platform") ?: "unknown",
            authRequired = optBoolAny(o, "authRequired", false),
            maxUploadMb = mb,
            maxUploadBytes = bytes,
            supportedExtensions = extensions.ifEmpty { Capabilities.LEGACY_EXTENSIONS },
            features = features,
            extendedApi = true
        )
    }

    fun parsePrintResponse(o: JSONObject): PrintSubmissionResponse = PrintSubmissionResponse(
        status = optStringAny(o, "status") ?: "queued",
        position = optIntAny(o, "position", 1),
        count = optIntAny(o, "count", 0),
        batchId = optStringAny(o, "batchId")?.takeIf { it.isNotBlank() },
        clientRequestId = optStringAny(o, "clientRequestId")?.takeIf { it.isNotBlank() }
    )

    fun parseBatchStatus(o: JSONObject): BatchStatus = BatchStatus(
        batchId = optStringAny(o, "batchId") ?: "",
        clientRequestId = optStringAny(o, "clientRequestId")?.takeIf { it.isNotBlank() },
        printer = optStringAny(o, "printer")?.takeIf { it.isNotBlank() },
        state = (optStringAny(o, "state") ?: "pending").lowercase(),
        message = optStringAny(o, "message")?.takeIf { it.isNotBlank() },
        itemCount = optIntAny(o, "itemCount", 0),
        pagesPrinted = optIntAny(o, "pagesPrinted", 0)
    )

    fun parsePrintEvent(o: JSONObject): PrintEvent = PrintEvent(
        id = optStringAny(o, "id"),
        type = optStringAny(o, "type") ?: "info",
        batchId = optStringAny(o, "batchId")?.takeIf { it.isNotBlank() },
        batchState = optStringAny(o, "batchState")?.takeIf { it.isNotBlank() }?.lowercase(),
        jobId = optStringAny(o, "jobId"),
        fileName = optStringAny(o, "fileName"),
        printer = optStringAny(o, "printer"),
        message = optStringAny(o, "message") ?: "",
        pagesPrinted = if (o.has("pagesPrinted") && !o.isNull("pagesPrinted")) optIntAny(o, "pagesPrinted", 0) else null,
        totalPages = if (o.has("totalPages") && !o.isNull("totalPages")) optIntAny(o, "totalPages", 0) else null,
        timestamp = optStringAny(o, "timestamp")
    )
}
