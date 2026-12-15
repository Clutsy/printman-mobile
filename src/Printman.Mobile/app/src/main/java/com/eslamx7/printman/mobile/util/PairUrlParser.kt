package com.eslamx7.printman.mobile.util

import java.net.URI
import java.net.URISyntaxException
import java.net.URLDecoder

/** Parses a Printman pairing URL or QR payload into a normalized server URL and optional PIN. */
object PairUrlParser {

    data class Parsed(val url: String, val pin: String? = null)
    sealed class Result {
        data class Success(val parsed: Parsed) : Result()
        data class Failure(val reason: Reason) : Result()
    }
    enum class Reason { INVALID_URL, INVALID_PIN }

    private val pinRegex = Regex("^[^\\s]{4,8}$")

    fun parse(rawInput: String?): Result {
        var input = rawInput?.trim().orEmpty()
        if (input.isEmpty()) return Result.Failure(Reason.INVALID_URL)

        // Accept printman://pair?url=http%3A%2F%2Fhost%3A5000&pin=1234
        if (input.startsWith("printman://", ignoreCase = true)) {
            val query = input.substringAfter('?', "")
            val params = parseQuery(query)
            val nested = params["url"] ?: params["server"]
            if (!nested.isNullOrBlank()) {
                input = nested
                val nestedResult = parse(input)
                val extraPin = params["pin"]?.trim()?.takeIf { it.isNotEmpty() }
                if (nestedResult is Result.Success && extraPin != null) {
                    if (!pinRegex.matches(extraPin)) return Result.Failure(Reason.INVALID_PIN)
                    return Result.Success(nestedResult.parsed.copy(pin = extraPin))
                }
                return nestedResult
            }
            return Result.Failure(Reason.INVALID_URL)
        }

        if (!input.contains("://")) {
            input = "http://$input"
        }

        val uri: URI = try {
            URI(input)
        } catch (_: URISyntaxException) {
            return Result.Failure(Reason.INVALID_URL)
        }

        val scheme = uri.scheme?.lowercase()
        if (scheme != "http" && scheme != "https") return Result.Failure(Reason.INVALID_URL)
        val host = uri.host
        if (host.isNullOrBlank() || host.any { it.isWhitespace() }) return Result.Failure(Reason.INVALID_URL)
        val port = when {
            uri.port == -1 -> null
            uri.port in 1..65535 -> uri.port
            else -> return Result.Failure(Reason.INVALID_URL)
        }

        val rawQuery = uri.rawQuery ?: ""
        val params = parseQuery(rawQuery)
        val pin = params["pin"]?.trim()?.takeIf { it.isNotEmpty() }
        if (pin != null && !pinRegex.matches(pin)) return Result.Failure(Reason.INVALID_PIN)

        val hostPart = if (host.contains(':') && !host.startsWith("[")) "[$host]" else host
        val authority = if (port != null) "$hostPart:$port" else hostPart
        return Result.Success(Parsed("$scheme://$authority", pin))
    }

    fun normalizeBaseUrl(raw: String?): String? {
        return when (val result = parse(raw)) {
            is Result.Success -> result.parsed.url
            is Result.Failure -> null
        }
    }

    fun isValidPin(pin: String): Boolean = pin.isEmpty() || pinRegex.matches(pin)

    private fun parseQuery(query: String): Map<String, String> {
        if (query.isEmpty()) return emptyMap()
        val map = mutableMapOf<String, String>()
        for (pair in query.split('&')) {
            if (pair.isEmpty()) continue
            val idx = pair.indexOf('=')
            val rawKey = if (idx >= 0) pair.substring(0, idx) else pair
            val rawValue = if (idx >= 0) pair.substring(idx + 1) else ""
            val key = decode(rawKey).lowercase()
            val value = decode(rawValue)
            if (!map.containsKey(key)) map[key] = value
        }
        return map
    }

    private fun decode(value: String): String = try {
        URLDecoder.decode(value, "UTF-8")
    } catch (_: Exception) {
        value
    }
}
