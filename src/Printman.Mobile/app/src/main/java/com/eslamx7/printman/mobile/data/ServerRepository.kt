package com.eslamx7.printman.mobile.data

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.util.UUID

class ServerRepository(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("printman_servers", Context.MODE_PRIVATE)
    private val lock = Any()

    fun all(): List<ServerConfig> = synchronized(lock) { readAll() }

    fun getById(id: String?): ServerConfig? {
        if (id.isNullOrBlank()) return null
        return all().firstOrNull { it.id == id }
    }

    fun defaultServer(): ServerConfig? {
        val servers = all()
        return servers.firstOrNull { it.isDefault } ?: servers.firstOrNull()
    }

    fun findByUrl(url: String): ServerConfig? = all().firstOrNull { it.url.equals(url, ignoreCase = true) }

    fun save(server: ServerConfig, makeDefault: Boolean = server.isDefault): ServerConfig = synchronized(lock) {
        val servers = readAll().toMutableList()
        val existingIndex = servers.indexOfFirst { it.id == server.id }
        val updated = if (existingIndex >= 0) {
            servers[existingIndex] = server
            servers[existingIndex]
        } else {
            servers.add(server)
            server
        }

        val shouldBeDefault = makeDefault || servers.count { it.isDefault } == 0
        val normalized = servers.map { item ->
            if (item.id == updated.id) item.copy(isDefault = shouldBeDefault) else item.copy(isDefault = if (shouldBeDefault) false else item.isDefault)
        }
        val finalList = if (normalized.none { it.isDefault } && normalized.isNotEmpty()) {
            normalized.mapIndexed { index, item -> if (index == 0) item.copy(isDefault = true) else item }
        } else normalized
        writeAll(finalList)
        finalList.first { it.id == updated.id }
    }

    fun delete(id: String) = synchronized(lock) {
        val remaining = readAll().filterNot { it.id == id }.toMutableList()
        if (remaining.isNotEmpty() && remaining.none { it.isDefault }) {
            remaining[0] = remaining[0].copy(isDefault = true)
        }
        writeAll(remaining)
    }

    fun setDefault(id: String) = synchronized(lock) {
        val updated = readAll().map { it.copy(isDefault = it.id == id) }
        if (updated.any { it.isDefault }) writeAll(updated)
    }

    fun newId(): String = UUID.randomUUID().toString()

    private fun readAll(): List<ServerConfig> {
        val raw = prefs.getString(KEY_SERVERS, null) ?: return emptyList()
        return try {
            val array = JSONArray(raw)
            val result = mutableListOf<ServerConfig>()
            for (i in 0 until array.length()) {
                val o = array.optJSONObject(i) ?: continue
                val id = o.optString("id", "")
                val url = o.optString("url", "")
                if (id.isBlank() || url.isBlank()) continue
                result.add(
                    ServerConfig(
                        id = id,
                        name = o.optString("name", "Printman"),
                        url = url,
                        pin = SecureStore.decrypt(o.optString("pinEnc", "")),
                        isDefault = o.optBoolean("isDefault", false),
                        addedAt = o.optLong("addedAt", System.currentTimeMillis())
                    )
                )
            }
            result
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun writeAll(servers: List<ServerConfig>) {
        val array = JSONArray()
        for (server in servers) {
            val o = JSONObject()
            o.put("id", server.id)
            o.put("name", server.name)
            o.put("url", server.url)
            o.put("pinEnc", SecureStore.encrypt(server.pin))
            o.put("isDefault", server.isDefault)
            o.put("addedAt", server.addedAt)
            array.put(o)
        }
        prefs.edit().putString(KEY_SERVERS, array.toString()).apply()
    }

    companion object {
        private const val KEY_SERVERS = "servers"
    }
}
