package com.eslamx7.printman.mobile.print

import android.content.Context
import com.eslamx7.printman.mobile.data.JsonParsers
import com.eslamx7.printman.mobile.data.Printer
import org.json.JSONArray
import org.json.JSONObject

data class PersistedPrintJob(
    val printJobId: String,
    val serverId: String,
    val printerName: String,
    val clientRequestId: String,
    val batchId: String?,
    val fileName: String,
    val createdAt: Long
)

/** Persists PrintService jobs and printer lists so work survives process death. */
class PrintServiceStore(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("printman_print_service", Context.MODE_PRIVATE)
    private val lock = Any()

    fun loadJobs(): List<PersistedPrintJob> = synchronized(lock) {
        val raw = prefs.getString(KEY_JOBS, null) ?: return emptyList()
        return try {
            val array = JSONArray(raw)
            val result = mutableListOf<PersistedPrintJob>()
            for (i in 0 until array.length()) {
                val o = array.optJSONObject(i) ?: continue
                val id = o.optString("printJobId", "")
                val serverId = o.optString("serverId", "")
                val printer = o.optString("printerName", "")
                if (id.isBlank() || serverId.isBlank() || printer.isBlank()) continue
                result.add(
                    PersistedPrintJob(
                        printJobId = id,
                        serverId = serverId,
                        printerName = printer,
                        clientRequestId = o.optString("clientRequestId", "printjob-$id"),
                        batchId = if (o.has("batchId") && !o.isNull("batchId")) o.optString("batchId").takeIf { it.isNotBlank() } else null,
                        fileName = o.optString("fileName", "document.pdf"),
                        createdAt = o.optLong("createdAt", 0L)
                    )
                )
            }
            result
        } catch (_: Exception) {
            emptyList()
        }
    }

    fun getJob(printJobId: String): PersistedPrintJob? = loadJobs().firstOrNull { it.printJobId == printJobId }

    fun putJob(job: PersistedPrintJob) = synchronized(lock) {
        val jobs = loadJobs().filterNot { it.printJobId == job.printJobId }.toMutableList()
        jobs.add(job)
        val array = JSONArray()
        for (item in jobs) {
            val o = JSONObject()
            o.put("printJobId", item.printJobId)
            o.put("serverId", item.serverId)
            o.put("printerName", item.printerName)
            o.put("clientRequestId", item.clientRequestId)
            o.put("batchId", item.batchId ?: JSONObject.NULL)
            o.put("fileName", item.fileName)
            o.put("createdAt", item.createdAt)
            array.put(o)
        }
        prefs.edit().putString(KEY_JOBS, array.toString()).apply()
    }

    fun removeJob(printJobId: String) = synchronized(lock) {
        val jobs = loadJobs().filterNot { it.printJobId == printJobId }
        if (jobs.isEmpty()) {
            prefs.edit().remove(KEY_JOBS).apply()
            return
        }
        val array = JSONArray()
        for (item in jobs) {
            val o = JSONObject()
            o.put("printJobId", item.printJobId)
            o.put("serverId", item.serverId)
            o.put("printerName", item.printerName)
            o.put("clientRequestId", item.clientRequestId)
            o.put("batchId", item.batchId ?: JSONObject.NULL)
            o.put("fileName", item.fileName)
            o.put("createdAt", item.createdAt)
            array.put(o)
        }
        prefs.edit().putString(KEY_JOBS, array.toString()).apply()
    }

    fun savePrinters(serverId: String, printers: List<Printer>) = synchronized(lock) {
        val array = JSONArray()
        for (printer in printers) {
            val o = JSONObject()
            o.put("name", printer.name)
            o.put("isDefault", printer.isDefault)
            o.put("status", printer.status)
            o.put("portName", printer.portName ?: JSONObject.NULL)
            o.put("driverName", printer.driverName ?: JSONObject.NULL)
            o.put("supportsColor", printer.supportsColor)
            o.put("canDuplex", printer.canDuplex)
            val papers = JSONArray()
            for (paper in printer.paperSizes) {
                val p = JSONObject()
                p.put("name", paper.name)
                p.put("widthMm", paper.widthMm)
                p.put("heightMm", paper.heightMm)
                if (paper.keyword != null) p.put("keyword", paper.keyword)
                if (paper.rawKind != null) p.put("rawKind", paper.rawKind)
                papers.put(p)
            }
            o.put("supportedPaperSizes", papers)
            array.put(o)
        }
        prefs.edit().putString("printers_$serverId", array.toString()).apply()
    }

    fun loadPrinters(serverId: String): List<Printer> = synchronized(lock) {
        val raw = prefs.getString("printers_$serverId", null) ?: return emptyList()
        return try {
            JsonParsers.parsePrinters(JSONArray(raw))
        } catch (_: Exception) {
            emptyList()
        }
    }

    companion object {
        private const val KEY_JOBS = "jobs"
    }
}
