package com.eslamx7.printman.mobile.util

/** Pure helpers for the page-mode UI. The server accepts "all" or explicit page expressions. */
object PageSelection {
    fun modeFor(expression: String): String {
        val trimmed = expression.trim().ifBlank { "all" }
        return when {
            trimmed.equals("all", ignoreCase = true) -> "all"
            trimmed.equals("even", ignoreCase = true) -> "even"
            trimmed.equals("odd", ignoreCase = true) -> "odd"
            trimmed.matches(Regex("\\d+")) -> "single"
            else -> "range"
        }
    }

    fun evenOdd(pageCount: Int, even: Boolean): String {
        if (pageCount <= 0) return ""
        return (1..pageCount).filter { (it % 2 == 0) == even }.joinToString(",")
    }
}
