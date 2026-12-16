package com.eslamx7.printman.mobile.data

import android.content.Context
import org.json.JSONObject

class SettingsRepository(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("printman_settings", Context.MODE_PRIVATE)

    var themeMode: String
        get() = prefs.getString(KEY_THEME, "system") ?: "system"
        set(value) = prefs.edit().putString(KEY_THEME, value).apply()

    var languageTag: String
        get() = prefs.getString(KEY_LANGUAGE, "system") ?: "system"
        set(value) = prefs.edit().putString(KEY_LANGUAGE, value).apply()

    var rememberSettings: Boolean
        get() = prefs.getBoolean(KEY_REMEMBER, true)
        set(value) = prefs.edit().putBoolean(KEY_REMEMBER, value).apply()

    fun loadOptions(serverId: String, printerName: String): SavedPrintOptions? {
        val raw = prefs.getString("opts_${serverId}_${printerName}", null) ?: return null
        return try {
            val o = JSONObject(raw)
            SavedPrintOptions(
                copies = o.optInt("copies", 1).coerceIn(1, 99),
                pages = o.optString("pages", "all"),
                paper = if (o.has("paper") && !o.isNull("paper")) o.optString("paper") else null,
                orientation = o.optString("orientation", "auto"),
                duplex = o.optString("duplex", "default"),
                color = o.optString("color", "default"),
                remember = o.optBoolean("remember", true)
            )
        } catch (_: Exception) {
            null
        }
    }

    fun saveOptions(serverId: String, printerName: String, options: SavedPrintOptions) {
        val o = JSONObject()
        o.put("copies", options.copies.coerceIn(1, 99))
        o.put("pages", options.pages)
        o.put("paper", options.paper ?: JSONObject.NULL)
        o.put("orientation", options.orientation)
        o.put("duplex", options.duplex)
        o.put("color", options.color)
        o.put("remember", options.remember)
        prefs.edit().putString("opts_${serverId}_${printerName}", o.toString()).apply()
    }

    fun clearOptions(serverId: String, printerName: String) {
        prefs.edit().remove("opts_${serverId}_${printerName}").apply()
    }

    companion object {
        private const val KEY_THEME = "theme"
        private const val KEY_LANGUAGE = "language"
        private const val KEY_REMEMBER = "remember"
    }
}
