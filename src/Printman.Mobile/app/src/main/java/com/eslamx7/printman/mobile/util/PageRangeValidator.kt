package com.eslamx7.printman.mobile.util

/** Client-side mirror of the server PageRange rules, used to validate before upload. */
object PageRangeValidator {
    private val syntax = Regex("^(?:(?<start>\\d+)\\s*[:\\-]\\s*(?<end>\\d+)|(?<single>\\d+)|(?<from>\\d+)\\s*[:\\-]|[:\\-]\\s*(?<to>\\d+))$")

    fun isValid(expression: String?): Boolean {
        if (expression.isNullOrBlank()) return true
        val trimmed = expression.trim()
        if (trimmed.equals("all", ignoreCase = true)) return true
        val parts = trimmed.split(',').map { it.trim() }.filter { it.isNotEmpty() }
        // An expression made only of separators is accepted by the server as "no pages".
        if (parts.isEmpty()) return trimmed.all { it == ',' || it.isWhitespace() }
        for (part in parts) {
            val match = syntax.matchEntire(part) ?: return false
            val single = match.groups["single"]?.value
            val start = match.groups["start"]?.value
            val end = match.groups["end"]?.value
            val from = match.groups["from"]?.value
            val to = match.groups["to"]?.value
            if (single != null) {
                val p = single.toIntOrNull() ?: return false
                if (p < 1 || p > 50000) return false
            } else if (start != null && end != null) {
                val s = start.toIntOrNull() ?: return false
                val e = end.toIntOrNull() ?: return false
                if (s < 1 || e < 1 || s > 50000 || e > 50000) return false
                val lo = minOf(s, e)
                val hi = maxOf(s, e)
                if (hi - lo > 10000) return false
            } else if (from != null) {
                val f = from.toIntOrNull() ?: return false
                if (f < 1 || f > 50000) return false
            } else if (to != null) {
                val t = to.toIntOrNull() ?: return false
                if (t < 1 || t > 50000) return false
            } else {
                return false
            }
        }
        return true
    }
}
