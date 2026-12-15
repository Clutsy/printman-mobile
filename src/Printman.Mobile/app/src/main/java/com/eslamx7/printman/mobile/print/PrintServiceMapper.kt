package com.eslamx7.printman.mobile.print

import com.eslamx7.printman.mobile.data.Printer
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min

/** Pure conversion helpers from Android print attributes to Printman API values (unit tested on the JVM). */
object PrintServiceMapper {

    fun pageRangeString(ranges: List<Pair<Int, Int>>?, allPages: Boolean = false): String {
        if (allPages || ranges.isNullOrEmpty()) return "all"
        val parts = mutableListOf<String>()
        for ((start, end) in ranges) {
            if (start <= 0 && end >= Int.MAX_VALUE) return "all"
            if (start <= 0 || end <= 0) continue
            if (end == Int.MAX_VALUE) {
                parts.add("$start-")
            } else if (start == end) {
                parts.add("$start")
            } else {
                val lo = min(start, end)
                val hi = max(start, end)
                parts.add("$lo-$hi")
            }
        }
        return if (parts.isEmpty()) "all" else parts.joinToString(",")
    }

    fun colorString(colorMode: Int, colorConstant: Int, monochromeConstant: Int): String? = when (colorMode) {
        colorConstant -> "color"
        monochromeConstant -> "mono"
        else -> null
    }

    fun duplexString(duplexMode: Int, noneConstant: Int, longEdgeConstant: Int, shortEdgeConstant: Int): String? = when (duplexMode) {
        noneConstant -> "simplex"
        longEdgeConstant -> "vertical"
        shortEdgeConstant -> "horizontal"
        else -> null
    }

    fun matchPaperName(printer: Printer?, mediaId: String?, widthMils: Int, heightMils: Int): String? {
        if (printer == null || printer.paperSizes.isEmpty()) return null
        if (!mediaId.isNullOrBlank()) {
            printer.paperSizes.firstOrNull { paper ->
                paper.name.equals(mediaId, ignoreCase = true) ||
                    (!paper.keyword.isNullOrBlank() && paper.keyword.equals(mediaId, ignoreCase = true))
            }?.let { return it.name }
        }
        if (widthMils > 0 && heightMils > 0) {
            val wMm = widthMils / 1000.0 * 25.4
            val hMm = heightMils / 1000.0 * 25.4
            var best: com.eslamx7.printman.mobile.data.PaperSize? = null
            var bestDiff = Double.MAX_VALUE
            for (paper in printer.paperSizes) {
                val direct = maxOf(abs(paper.widthMm - wMm), abs(paper.heightMm - hMm))
                val rotated = maxOf(abs(paper.widthMm - hMm), abs(paper.heightMm - wMm))
                val diff = min(direct, rotated)
                if (diff < bestDiff) {
                    bestDiff = diff
                    best = paper
                }
            }
            if (best != null && bestDiff <= 4.0) return best.name
        }
        return null
    }

    fun safeUploadName(label: String?): String {
        var base = label?.trim().orEmpty()
        if (base.isEmpty()) base = "document"
        if (base.lowercase().endsWith(".pdf")) base = base.dropLast(4)
        base = base.replace(Regex("[^A-Za-z0-9._() \\-]"), "_").trim('.', ' ')
        if (base.isEmpty() || base.none { it.isLetterOrDigit() }) base = "document"
        if (base.length > 80) base = base.substring(0, 80)
        return "$base.pdf"
    }
}
