package com.eslamx7.printman.mobile.data

data class ServerConfig(
    val id: String,
    val name: String,
    val url: String,
    val pin: String,
    val isDefault: Boolean,
    val addedAt: Long = System.currentTimeMillis()
)

data class PaperSize(
    val name: String,
    val widthMm: Double,
    val heightMm: Double,
    val keyword: String? = null,
    val rawKind: Int? = null
)

data class Printer(
    val name: String,
    val isDefault: Boolean = false,
    val status: String = "Ready",
    val portName: String? = null,
    val driverName: String? = null,
    val supportsColor: Boolean = false,
    val canDuplex: Boolean = false,
    val paperSizes: List<PaperSize> = emptyList(),
    val resolutions: List<String> = emptyList()
) {
    val isOffline: Boolean
        get() = status.contains("offline", ignoreCase = true) ||
            status.contains("unavailable", ignoreCase = true) ||
            status.contains("not available", ignoreCase = true)
}

data class PrinterStatusInfo(
    val printerName: String = "",
    val statusText: String = "Ready",
    val isOnline: Boolean = true,
    val hasError: Boolean = false,
    val isPaperJam: Boolean = false,
    val isOutOfPaper: Boolean = false,
    val isDoorOpen: Boolean = false,
    val isBusy: Boolean = false,
    val isPaused: Boolean = false,
    val queuedJobCount: Int = 0
) {
    val kind: PrinterStatusKind
        get() = when {
            !isOnline -> PrinterStatusKind.OFFLINE
            isPaperJam -> PrinterStatusKind.PAPER_JAM
            isOutOfPaper -> PrinterStatusKind.OUT_OF_PAPER
            isDoorOpen -> PrinterStatusKind.DOOR_OPEN
            isPaused -> PrinterStatusKind.PAUSED
            hasError -> PrinterStatusKind.ERROR
            isBusy -> PrinterStatusKind.BUSY
            else -> PrinterStatusKind.READY
        }
}

enum class PrinterStatusKind { READY, OFFLINE, ERROR, PAPER_JAM, OUT_OF_PAPER, PAUSED, BUSY, DOOR_OPEN }

enum class JobStatusKind { QUEUED, SPOOLING, PRINTING, PAUSED, ERROR, PAPER_JAM, PAPER_OUT, OFFLINE, DELETING, COMPLETED, UNKNOWN }

data class PrintJob(
    val jobId: Int,
    val pipelineJobId: String?,
    val printerName: String?,
    val documentName: String,
    val userName: String?,
    val totalPages: Int,
    val pagesPrinted: Int,
    val sizeBytes: Long,
    val submittedAt: String?,
    val statusCode: Int,
    val statusDescription: String,
    val isPipeline: Boolean,
    val canCancel: Boolean
) {
    /** Cancel target: pipeline jobs must be cancelled by their string id, spooler jobs by numeric id. */
    val cancelTarget: String
        get() = pipelineJobId?.takeIf { it.isNotBlank() } ?: jobId.toString()

    val statusKind: JobStatusKind
        get() = when (statusCode) {
            0 -> JobStatusKind.QUEUED
            1 -> JobStatusKind.SPOOLING
            2 -> JobStatusKind.PRINTING
            3 -> JobStatusKind.PAUSED
            4 -> JobStatusKind.ERROR
            5 -> JobStatusKind.PAPER_JAM
            6 -> JobStatusKind.PAPER_OUT
            7 -> JobStatusKind.OFFLINE
            8 -> JobStatusKind.DELETING
            9 -> JobStatusKind.COMPLETED
            else -> JobStatusKind.UNKNOWN
        }
}

data class QueueSnapshot(
    val printer: String?,
    val status: PrinterStatusInfo?,
    val jobs: List<PrintJob>
)

data class PrintEvent(
    val id: String?,
    val type: String,
    val batchId: String?,
    val batchState: String?,
    val jobId: String?,
    val fileName: String?,
    val printer: String?,
    val message: String,
    val pagesPrinted: Int?,
    val totalPages: Int?,
    val timestamp: String?
)

data class UploadResponse(
    val fileId: String,
    val fileName: String,
    val fileSize: Long,
    val pageCount: Int,
    val isDuplicate: Boolean,
    val extension: String
)

data class PrintRequestItem(
    val fileId: String,
    val pages: String?,
    val copies: Int,
    val paperSize: String?,
    val orientation: String?,
    val duplex: String?,
    val color: String?
)

data class PrintSubmissionResponse(
    val status: String,
    val position: Int,
    val count: Int,
    val batchId: String?,
    val clientRequestId: String?
)

data class BatchStatus(
    val batchId: String,
    val clientRequestId: String?,
    val printer: String?,
    val state: String,
    val message: String?,
    val itemCount: Int,
    val pagesPrinted: Int
) {
    val isTerminal: Boolean
        get() = state == "completed" || state == "failed" || state == "canceled"
}

data class ServerTestInfo(
    val serverVersion: String,
    val platform: String,
    val printerCount: Int,
    val capabilities: Capabilities,
    val authRequired: Boolean
)

data class Capabilities(
    val apiVersion: Int = 1,
    val serverVersion: String = "unknown",
    val platform: String = "unknown",
    val authRequired: Boolean = false,
    val maxUploadMb: Int = 50,
    val maxUploadBytes: Long = 50L * 1024L * 1024L,
    val supportedExtensions: List<String> = LEGACY_EXTENSIONS,
    val features: Map<String, Boolean> = emptyMap(),
    val extendedApi: Boolean = false
) {
    fun supportsExtension(extension: String): Boolean {
        val ext = if (extension.startsWith(".")) extension.lowercase() else ".${extension.lowercase()}"
        return supportedExtensions.any { it.equals(ext, ignoreCase = true) }
    }

    fun supports(fileName: String): Boolean {
        val dot = fileName.lastIndexOf('.')
        if (dot < 0) return false
        return supportsExtension(fileName.substring(dot))
    }

    fun feature(name: String): Boolean = features[name] == true

    companion object {
        val LEGACY_EXTENSIONS = listOf(
            ".pdf", ".png", ".jpg", ".jpeg", ".bmp", ".tiff", ".tif",
            ".txt", ".log", ".csv", ".json", ".md", ".pwg", ".urf"
        )

        fun legacy(maxUploadMb: Int = 50, authRequired: Boolean = false): Capabilities {
            val mb = maxUploadMb.coerceAtLeast(1)
            return Capabilities(
                apiVersion = 1,
                serverVersion = "unknown",
                platform = "unknown",
                authRequired = authRequired,
                maxUploadMb = mb,
                maxUploadBytes = mb * 1024L * 1024L,
                supportedExtensions = LEGACY_EXTENSIONS,
                features = emptyMap(),
                extendedApi = false
            )
        }
    }
}

data class SavedPrintOptions(
    val copies: Int = 1,
    val pages: String = "all",
    val paper: String? = null,
    val orientation: String = "auto",
    val duplex: String = "default",
    val color: String = "default",
    val remember: Boolean = true
)

data class LogEntry(
    val id: String,
    val timestamp: Long,
    val type: String,
    val message: String,
    val printer: String? = null,
    val serverId: String? = null,
    val source: String = "app"
)
