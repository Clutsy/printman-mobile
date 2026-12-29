package com.eslamx7.printman.mobile.print

import com.eslamx7.printman.mobile.data.PaperSize
import com.eslamx7.printman.mobile.data.Printer
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PrintServiceMapperTest {

    @Test
    fun pageRangesMapFromAndroidZeroBasedToServerOneBased() {
        assertEquals("all", PrintServiceMapper.pageRangeString(null))
        assertEquals("all", PrintServiceMapper.pageRangeString(emptyList()))
        assertEquals("all", PrintServiceMapper.pageRangeString(listOf(0 to 3), allPages = true))
        assertEquals("all", PrintServiceMapper.pageRangeString(listOf(0 to Int.MAX_VALUE)))
        // Android 0..0 is the first page; the server starts at page 1.
        assertEquals("1", PrintServiceMapper.pageRangeString(listOf(0 to 0)))
        // Android 0..2 is the first three pages.
        assertEquals("1-3", PrintServiceMapper.pageRangeString(listOf(0 to 2)))
        // Android 1..3 becomes pages 2 through 4 on the server.
        assertEquals("2-4", PrintServiceMapper.pageRangeString(listOf(1 to 3)))
        assertEquals("3", PrintServiceMapper.pageRangeString(listOf(2 to 2)))
        assertEquals("1-3,6,8-", PrintServiceMapper.pageRangeString(listOf(0 to 2, 5 to 5, 7 to Int.MAX_VALUE)))
        // Reversed ranges are normalized.
        assertEquals("2-4", PrintServiceMapper.pageRangeString(listOf(3 to 1)))
    }

    @Test
    fun androidEnumsMapToStrings() {
        assertEquals("color", PrintServiceMapper.colorString(2, 2, 1))
        assertEquals("mono", PrintServiceMapper.colorString(1, 2, 1))
        assertNull(PrintServiceMapper.colorString(0, 2, 1))
        assertEquals("simplex", PrintServiceMapper.duplexString(1, 1, 2, 4))
        assertEquals("vertical", PrintServiceMapper.duplexString(2, 1, 2, 4))
        assertEquals("horizontal", PrintServiceMapper.duplexString(4, 1, 2, 4))
        assertNull(PrintServiceMapper.duplexString(0, 1, 2, 4))
    }

    @Test
    fun paperMatchingByIdAndDimensions() {
        val printer = Printer(
            name = "Lab",
            paperSizes = listOf(
                PaperSize("A4", 210.0, 297.0, keyword = "iso_a4_210x297mm"),
                PaperSize("Letter", 215.9, 279.4, keyword = "na_letter_8.5x11in")
            )
        )
        assertEquals("Letter", PrintServiceMapper.matchPaperName(printer, "na_letter_8.5x11in", 0, 0))
        assertEquals("A4", PrintServiceMapper.matchPaperName(printer, "A4", 0, 0))
        // 210 x 297 mm -> 8268 x 11693 mils
        assertEquals("A4", PrintServiceMapper.matchPaperName(printer, "unknown", 8268, 11693))
        // Rotated Letter should match Letter.
        assertEquals("Letter", PrintServiceMapper.matchPaperName(printer, null, 11000, 8500))
        // Too different -> no mapping (server default).
        assertNull(PrintServiceMapper.matchPaperName(printer, null, 5000, 5000))
        assertNull(PrintServiceMapper.matchPaperName(printer, "A4", 0, 0).let { if (it == "A4") null else it })
        assertNull(PrintServiceMapper.matchPaperName(null, "A4", 8268, 11693))
        assertNull(PrintServiceMapper.matchPaperName(Printer("Empty"), "A4", 8268, 11693))
    }

    @Test
    fun uploadNamesAreSafe() {
        assertEquals("document.pdf", PrintServiceMapper.safeUploadName(null))
        assertEquals("document.pdf", PrintServiceMapper.safeUploadName("   "))
        assertEquals("report.pdf", PrintServiceMapper.safeUploadName("report.pdf"))
        assertEquals("my_report_2.pdf", PrintServiceMapper.safeUploadName("my/report:2"))
        assertEquals("document.pdf", PrintServiceMapper.safeUploadName("***"))
        val long = PrintServiceMapper.safeUploadName("a".repeat(200))
        assertEquals(84, long.length) // 80 chars + ".pdf"
        assertEquals(true, long.endsWith(".pdf"))
    }
}
