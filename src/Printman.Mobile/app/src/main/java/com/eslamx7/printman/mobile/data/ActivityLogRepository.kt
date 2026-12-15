package com.eslamx7.printman.mobile.data

import android.content.Context
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.SharedFlow
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class ActivityLogRepository(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("printman_activity_log", Context.MODE_PRIVATE)
    private val lock = Any()
    private val _updates = MutableSharedFlow<Unit>(extraBufferCapacity = 8)
    val updates: SharedFlow<Unit> = _updates

    fun snapshot(): List<LogEntry> = synchronized(lock) { readAll() }

    fun add(entry: LogEntry): LogEntry = synchronized(lock) {
        val entries = readAll().toMutableList()
        entries.add(0, entry)
        while (entries.size > MAX_ENTRIES) entries.removeAt(entries.size - 1)
        writeAll(entries)
        entry
    }

    fun add(type: String, message: String, printer: String? = null, serverId: String? = null, source: String = "app"): LogEntry {
        val entry = LogEntry(
            id = java.util.UUID.randomUUID().toString(),
            timestamp = System.currentTimeMillis(),
            type = type,
            message = message,
            printer = printer,
            serverId = serverId,
            source = source
        )
        add(entry)
        _updates.tryEmit(Unit)
        return entry
    }

    fun clear() = synchronized(lock) {
        prefs.edit().remove(KEY_LOG).apply()
        _updates.tryEmit(Unit)
    }

    fun formatAllForCopy(entries: List<LogEntry>): String {
        val format = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.getDefault())
        return entries.asReversed().joinToString("\n") { entry ->
            val printerPart = entry.printer?.takeIf { it.isNotBlank() }?.let { " [$it]" } ?: ""
            "${format.format(Date(entry.timestamp))} ${entry.type.uppercase()}$printerPart ${entry.message}"
        }
    }

    private fun readAll(): List<LogEntry> {
        val raw = prefs.getString(KEY_LOG, null) ?: return emptyList()
        return try {
            val array = JSONArray(raw)
            val result = mutableListOf<LogEntry>()
            for (i in 0 until array.length()) {
                val o = array.optJSONObject(i) ?: continue
                result.add(
                    LogEntry(
                        id = o.optString("id", ""),
                        timestamp = o.optLong("timestamp", 0L),
                        type = o.optString("type", "info"),
                        message = o.optString("message", ""),
                        printer = if (o.has("printer") && !o.isNull("printer")) o.optString("printer") else null,
                        serverId = if (o.has("serverId") && !o.isNull("serverId")) o.optString("serverId") else null,
                        source = o.optString("source", "app")
                    )
                )
            }
            result
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun writeAll(entries: List<LogEntry>) {
        val array = JSONArray()
        for (entry in entries) {
            val o = JSONObject()
            o.put("id", entry.id)
            o.put("timestamp", entry.timestamp)
            o.put("type", entry.type)
            o.put("message", entry.message)
            o.put("printer", entry.printer ?: JSONObject.NULL)
            o.put("serverId", entry.serverId ?: JSONObject.NULL)
            o.put("source", entry.source)
            array.put(o)
        }
        prefs.edit().putString(KEY_LOG, array.toString()).apply()
    }

    companion object {
        private const val KEY_LOG = "entries"
        private const val MAX_ENTRIES = 200
    }
}
