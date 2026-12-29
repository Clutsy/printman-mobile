package com.eslamx7.printman.mobile.util

import android.content.ContentResolver
import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.graphics.pdf.PdfDocument
import android.graphics.pdf.PdfRenderer
import android.net.Uri
import android.os.Build
import android.os.CancellationSignal
import android.os.ParcelFileDescriptor
import android.print.PageRange
import android.print.PrintAttributes
import android.print.PrintDocumentAdapter
import android.print.PrintDocumentInfo
import android.provider.OpenableColumns
import android.text.Html
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import com.eslamx7.printman.mobile.data.Capabilities
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import org.json.JSONObject
import java.io.ByteArrayInputStream
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.InputStreamReader
import java.io.OutputStreamWriter
import java.nio.ByteBuffer
import java.nio.CharBuffer
import java.nio.charset.CharacterCodingException
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction
import java.nio.charset.StandardCharsets
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.UUID
import kotlin.coroutines.coroutineContext
import kotlin.math.ceil
import kotlin.math.max

enum class StageStatus { PREPARING, READY, ERROR }
enum class StageError { OFFICE, UNSUPPORTED, TOO_LARGE, EMPTY, COPY_FAILED, CONVERT_FAILED }

class StagedFile(
    val id: String = UUID.randomUUID().toString(),
    var originalName: String = "File",
    var preparedName: String = originalName,
    var localFile: File? = null,
    var workDir: File? = null,
    var sizeBytes: Long = 0L,
    var pageCount: Int = 0,
    var status: StageStatus = StageStatus.PREPARING,
    var error: StageError? = null,
    var errorLimitBytes: Long = 0L
)

class FileStager(private val context: Context) {
    private val resolver: ContentResolver = context.contentResolver
    private val stagingRoot = File(context.cacheDir, "staging").apply { mkdirs() }

    private val officeExtensions = setOf(
        "doc", "docx", "xls", "xlsx", "ppt", "pptx", "odt", "ods", "odp",
        "rtf", "epub", "pages", "numbers", "key", "vsd", "vsdx", "msg"
    )
    private val directTextExtensions = setOf(
        "txt", "log", "csv", "json", "md", "xml", "ini", "yaml", "yml", "sql", "cmd", "ps1"
    )
    private val directImageExtensions = setOf("png", "jpg", "jpeg", "bmp", "gif", "tiff", "tif")

    private enum class Kind { PDF, PNG, JPEG, GIF, BMP, TIFF, PWG, URF, HTML, TEXT, OTHER_IMAGE, BINARY }

    private class TooLargeException(val limit: Long) : Exception()
    private class EmptyFileException : Exception()

    fun displayName(uri: Uri): String {
        var name: String? = null
        try {
            resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val index = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                    if (index >= 0) name = cursor.getString(index)
                }
            }
        } catch (_: Exception) {
        }
        val raw = name?.takeIf { it.isNotBlank() }
            ?: uri.lastPathSegment?.substringAfterLast('/')?.takeIf { it.isNotBlank() }
            ?: "file"
        return sanitizeDisplayName(raw)
    }

    fun createPlaceholderForUri(uri: Uri): StagedFile =
        StagedFile(originalName = displayName(uri), preparedName = displayName(uri))

    fun createPlaceholderForText(): StagedFile =
        StagedFile(originalName = "shared-text.txt", preparedName = "shared-text.txt")

    fun cleanup(staged: StagedFile) {
        try {
            staged.workDir?.deleteRecursively()
        } catch (_: Exception) {
        }
        staged.localFile = null
    }

    fun cleanupOldStagingFiles(maxAgeMs: Long = 24 * 60 * 60 * 1000L) {
        try {
            val cutoff = System.currentTimeMillis() - maxAgeMs
            stagingRoot.listFiles()?.forEach { dir ->
                if (dir.lastModified() < cutoff) {
                    dir.deleteRecursively()
                }
            }
        } catch (_: Exception) {
        }
    }

    suspend fun stageText(placeholder: StagedFile, text: String): StagedFile = withContext(Dispatchers.IO) {
        val dir = File(stagingRoot, placeholder.id).apply { mkdirs() }
        placeholder.workDir = dir
        try {
            val out = File(dir, "shared.txt")
            out.writeText(text, Charsets.UTF_8)
            placeholder.localFile = out
            placeholder.preparedName = "shared-text.txt"
            placeholder.sizeBytes = out.length()
            placeholder.pageCount = estimateTextPages(out, StandardCharsets.UTF_8)
            placeholder.status = StageStatus.READY
        } catch (_: Exception) {
            fail(placeholder, StageError.COPY_FAILED)
        }
        placeholder
    }

    suspend fun stageUri(
        placeholder: StagedFile,
        uri: Uri,
        mimeType: String?,
        capabilities: Capabilities
    ): StagedFile = withContext(Dispatchers.IO) {
        val maxBytes = capabilities.maxUploadBytes
        val dir = File(stagingRoot, placeholder.id).apply { mkdirs() }
        placeholder.workDir = dir

        val knownSize = querySize(uri)
        if (knownSize != null && knownSize > maxBytes) {
            fail(placeholder, StageError.TOO_LARGE, maxBytes)
            return@withContext placeholder
        }

        val rawName = displayName(uri)
        placeholder.originalName = rawName
        placeholder.preparedName = rawName
        val rawExt = extensionOf(rawName)
        val lowerMime = mimeType?.lowercase(Locale.US).orEmpty()

        val rawFile = File(dir, "source.bin")
        try {
            copyUri(uri, rawFile, maxBytes)
        } catch (e: TooLargeException) {
            rawFile.delete()
            fail(placeholder, StageError.TOO_LARGE, maxBytes)
            return@withContext placeholder
        } catch (e: EmptyFileException) {
            rawFile.delete()
            fail(placeholder, StageError.EMPTY)
            return@withContext placeholder
        } catch (e: kotlinx.coroutines.CancellationException) {
            rawFile.delete()
            throw e
        } catch (_: Exception) {
            rawFile.delete()
            fail(placeholder, StageError.COPY_FAILED)
            return@withContext placeholder
        }

        if (rawFile.length() == 0L) {
            fail(placeholder, StageError.EMPTY)
            return@withContext placeholder
        }
        placeholder.sizeBytes = rawFile.length()

        try {
            prepareFile(placeholder, dir, rawFile, rawName, rawExt, lowerMime, capabilities)
        } catch (e: kotlinx.coroutines.CancellationException) {
            throw e
        } catch (_: Throwable) {
            fail(placeholder, StageError.CONVERT_FAILED)
        }
        placeholder
    }

    private suspend fun prepareFile(
        placeholder: StagedFile,
        dir: File,
        rawFile: File,
        rawName: String,
        rawExt: String,
        lowerMime: String,
        capabilities: Capabilities
    ) {
        val kind = detectKind(rawFile)

        // Resolve extension/MIME conflicts with the detected content type.
        when (kind) {
            Kind.PDF -> {
                passThrough(placeholder, rawFile, "pdf", pdfPageCount(rawFile))
                return
            }
            Kind.PNG, Kind.JPEG, Kind.GIF, Kind.BMP, Kind.TIFF -> {
                val ext = when (kind) {
                    Kind.PNG -> "png"
                    Kind.JPEG -> "jpg"
                    Kind.GIF -> "gif"
                    Kind.BMP -> "bmp"
                    Kind.TIFF -> "tiff"
                    else -> "png"
                }
                if (capabilities.supportsExtension(".$ext")) {
                    passThrough(placeholder, rawFile, ext, 1)
                } else if (kind == Kind.GIF && capabilities.supportsExtension(".pdf")) {
                    convertToPdf(placeholder, dir, rawFile)
                } else {
                    fail(placeholder, StageError.UNSUPPORTED)
                }
                return
            }
            Kind.PWG -> {
                if (capabilities.supportsExtension(".pwg")) passThrough(placeholder, rawFile, "pwg", 1)
                else fail(placeholder, StageError.UNSUPPORTED)
                return
            }
            Kind.URF -> {
                if (capabilities.supportsExtension(".urf")) passThrough(placeholder, rawFile, "urf", 1)
                else fail(placeholder, StageError.UNSUPPORTED)
                return
            }
            Kind.HTML -> {
                handleHtml(placeholder, dir, rawFile, rawName)
                return
            }
            Kind.TEXT -> {
                if (rawExt == "html" || rawExt == "htm" || lowerMime == "text/html" || lowerMime == "application/xhtml+xml") {
                    handleHtml(placeholder, dir, rawFile, rawName)
                } else {
                    handleText(placeholder, dir, rawFile, rawName, rawExt, capabilities)
                }
                return
            }
            Kind.OTHER_IMAGE -> {
                if (convertToPdf(placeholder, dir, rawFile)) return
                fail(placeholder, StageError.UNSUPPORTED)
                return
            }
            Kind.BINARY -> {
                if (rawExt in officeExtensions || isOfficeMime(lowerMime)) {
                    fail(placeholder, StageError.OFFICE)
                    return
                }
                val imageLike = lowerMime.startsWith("image/") ||
                    rawExt in setOf("webp", "heic", "heif", "avif", "jfif")
                if (imageLike && convertToPdf(placeholder, dir, rawFile)) return
                if (rawExt in officeExtensions || isOfficeMime(lowerMime)) {
                    fail(placeholder, StageError.OFFICE)
                } else {
                    fail(placeholder, StageError.UNSUPPORTED)
                }
                return
            }
        }
    }

    private suspend fun handleHtml(placeholder: StagedFile, dir: File, rawFile: File, rawName: String) {
        val html = readTextFlexible(rawFile)
        val pdfFile = File(dir, "output.pdf")
        val converted = withContext(Dispatchers.Main) { htmlToPdf(html, pdfFile) }
        if (converted && pdfFile.length() > 0) {
            placeholder.localFile = pdfFile
            placeholder.preparedName = buildPreparedName(rawName, "pdf")
            placeholder.sizeBytes = pdfFile.length()
            placeholder.pageCount = pdfPageCount(pdfFile).let { if (it > 0) it else 1 }
            placeholder.status = StageStatus.READY
            return
        }
        // Fallback: convert HTML to plain text.
        val plain = try {
            Html.fromHtml(html, Html.FROM_HTML_MODE_LEGACY).toString()
        } catch (_: Throwable) {
            html.replace(Regex("<[^>]+>"), " ")
        }
        val txtFile = File(dir, "normalized.txt")
        txtFile.writeText(plain, Charsets.UTF_8)
        placeholder.localFile = txtFile
        placeholder.preparedName = buildPreparedName(rawName, "txt")
        placeholder.sizeBytes = txtFile.length()
        placeholder.pageCount = estimateTextPages(txtFile, StandardCharsets.UTF_8)
        placeholder.status = StageStatus.READY
    }

    private fun handleText(
        placeholder: StagedFile,
        dir: File,
        rawFile: File,
        rawName: String,
        rawExt: String,
        capabilities: Capabilities
    ) {
        val outExt = if (rawExt in directTextExtensions && capabilities.supportsExtension(".$rawExt")) rawExt else "txt"
        val outFile = File(dir, "normalized.$outExt")
        val encoding = detectTextCharset(rawFile)
        val pageCount = normalizeTextToUtf8(rawFile, outFile, encoding)
        placeholder.localFile = outFile
        placeholder.preparedName = buildPreparedName(rawName, outExt)
        placeholder.sizeBytes = outFile.length()
        placeholder.pageCount = pageCount
        placeholder.status = StageStatus.READY
    }

    private fun passThrough(placeholder: StagedFile, rawFile: File, ext: String, pageCount: Int) {
        placeholder.localFile = rawFile
        placeholder.preparedName = buildPreparedName(placeholder.originalName, ext)
        placeholder.sizeBytes = rawFile.length()
        placeholder.pageCount = if (pageCount > 0) pageCount else 1
        placeholder.status = StageStatus.READY
    }

    private fun convertToPdf(placeholder: StagedFile, dir: File, rawFile: File): Boolean {
        val out = File(dir, "output.pdf")
        if (!imageToPdf(rawFile, out)) return false
        placeholder.localFile = out
        placeholder.preparedName = buildPreparedName(placeholder.originalName, "pdf")
        placeholder.sizeBytes = out.length()
        placeholder.pageCount = pdfPageCount(out).let { if (it > 0) it else 1 }
        placeholder.status = StageStatus.READY
        return true
    }

    private fun imageToPdf(input: File, output: File): Boolean {
        val bitmap = decodeBitmap(input) ?: return false
        var document: PdfDocument? = null
        return try {
            document = PdfDocument()
            val width = bitmap.width.coerceAtLeast(1)
            val height = bitmap.height.coerceAtLeast(1)
            // Point-based page size that preserves the image aspect ratio.
            val pageWidth = 595
            val pageHeight = (595.0 * height / width).toInt().coerceIn(100, 2400)
            val pageInfo = PdfDocument.PageInfo.Builder(pageWidth, pageHeight, 1).create()
            val page = document.startPage(pageInfo)
            val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG)
            page.canvas.drawColor(Color.WHITE)
            page.canvas.drawBitmap(bitmap, null, RectF(0f, 0f, pageWidth.toFloat(), pageHeight.toFloat()), paint)
            document.finishPage(page)
            FileOutputStream(output).use { document.writeTo(it) }
            output.length() > 0
        } catch (_: Throwable) {
            try { output.delete() } catch (_: Exception) {}
            false
        } finally {
            try { document?.close() } catch (_: Exception) {}
            try { bitmap.recycle() } catch (_: Exception) {}
        }
    }

    private fun decodeBitmap(input: File): Bitmap? {
        if (Build.VERSION.SDK_INT >= 28) {
            try {
                val source = android.graphics.ImageDecoder.createSource(input)
                val bitmap = android.graphics.ImageDecoder.decodeBitmap(source) { decoder, info, _ ->
                    decoder.allocator = android.graphics.ImageDecoder.ALLOCATOR_SOFTWARE
                    val maxDimension = 2400
                    val maxSide = max(info.size.width, info.size.height)
                    if (maxSide > maxDimension) {
                        val scale = maxDimension.toDouble() / maxSide
                        decoder.setTargetSize(
                            (info.size.width * scale).toInt().coerceAtLeast(1),
                            (info.size.height * scale).toInt().coerceAtLeast(1)
                        )
                    }
                }
                return bitmap
            } catch (_: Throwable) {
                // Fall through to BitmapFactory (WebP, PNG, JPEG on API 28+ also work there).
            }
        }
        return try {
            val options = BitmapFactory.Options()
            options.inJustDecodeBounds = true
            BitmapFactory.decodeFile(input.absolutePath, options)
            if (options.outWidth <= 0 || options.outHeight <= 0) return null
            var sample = 1
            val maxSide = max(options.outWidth, options.outHeight)
            while (maxSide / sample > 2400) sample *= 2
            val opts = BitmapFactory.Options()
            opts.inSampleSize = sample
            BitmapFactory.decodeFile(input.absolutePath, opts)
        } catch (_: Throwable) {
            null
        }
    }

    @Suppress("DEPRECATION")
    private suspend fun htmlToPdf(html: String, output: File): Boolean {
        var webView: WebView? = null
        var bitmap: Bitmap? = null
        return try {
            webView = WebView(context)
            webView.setBackgroundColor(Color.WHITE)
            webView.settings.javaScriptEnabled = false
            webView.settings.allowFileAccess = false
            webView.settings.allowContentAccess = false
            webView.settings.databaseEnabled = false
            webView.settings.cacheMode = WebSettings.LOAD_NO_CACHE
            @Suppress("DEPRECATION")
            webView.settings.blockNetworkImage = true
            webView.settings.blockNetworkLoads = true
            val loaded = kotlinx.coroutines.CompletableDeferred<Unit>()
            webView.webViewClient = object : WebViewClient() {
                override fun onPageFinished(view: WebView?, url: String?) {
                    if (!loaded.isCompleted) loaded.complete(Unit)
                }

                override fun shouldOverrideUrlLoading(view: WebView?, request: WebResourceRequest?): Boolean = true

                @Suppress("DEPRECATION")
                override fun shouldOverrideUrlLoading(view: WebView?, url: String?): Boolean = true

                override fun shouldInterceptRequest(view: WebView?, request: WebResourceRequest?): WebResourceResponse? =
                    blockNonLocalRequest(request?.url)

                @Suppress("DEPRECATION")
                override fun shouldInterceptRequest(view: WebView?, url: String?): WebResourceResponse? =
                    blockNonLocalRequest(url?.let { Uri.parse(it) })
            }
            webView.loadDataWithBaseURL(null, html, "text/html", "utf-8", null)
            withTimeoutOrNull(8000) { loaded.await() }
            kotlinx.coroutines.delay(80)

            // Render the whole page into one bitmap, then slice it across A4 PDF pages.
            val width = 1000
            webView.measure(
                android.view.View.MeasureSpec.makeMeasureSpec(width, android.view.View.MeasureSpec.EXACTLY),
                android.view.View.MeasureSpec.makeMeasureSpec(0, android.view.View.MeasureSpec.UNSPECIFIED)
            )
            val contentHeight = webView.measuredHeight.coerceIn(1, 20000)
            webView.layout(0, 0, webView.measuredWidth.coerceAtLeast(width), contentHeight)
            val maxBitmapHeight = 6000
            val height = if (contentHeight > maxBitmapHeight) maxBitmapHeight else contentHeight
            val bmp = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            bitmap = bmp
            val canvas = Canvas(bmp)
            canvas.drawColor(Color.WHITE)
            canvas.save()
            canvas.scale(
                width.toFloat() / webView.width.coerceAtLeast(1),
                height.toFloat() / contentHeight.coerceAtLeast(1)
            )
            webView.draw(canvas)
            canvas.restore()

            val document = PdfDocument()
            val pageWidth = 595
            val pageHeight = 842
            val rowsPerPage = ((pageHeight.toFloat() / pageWidth) * width).toInt().coerceAtLeast(1)
            var row = 0
            var pageNumber = 1
            val paint = Paint(Paint.FILTER_BITMAP_FLAG)
            val src = android.graphics.Rect()
            val dst = RectF()
            while (row < height) {
                val rows = minOf(rowsPerPage, height - row)
                val page = document.startPage(PdfDocument.PageInfo.Builder(pageWidth, pageHeight, pageNumber).create())
                page.canvas.drawColor(Color.WHITE)
                src.set(0, row, width, row + rows)
                dst.set(0f, 0f, pageWidth.toFloat(), pageHeight.toFloat() * rows / rowsPerPage)
                page.canvas.drawBitmap(bmp, src, dst, paint)
                document.finishPage(page)
                row += rowsPerPage
                pageNumber++
            }
            FileOutputStream(output).use { out -> document.writeTo(out) }
            document.close()
            output.length() > 0
        } catch (_: Throwable) {
            false
        } finally {
            try { bitmap?.recycle() } catch (_: Exception) {}
            try { webView?.destroy() } catch (_: Exception) {}
        }
    }

    /**
     * Stops shared HTML from loading external or LAN resources. Only inline data: and about: URLs
     * are allowed; every other request (http, https, file, content, ftp...) gets an empty reply.
     */
    private fun blockNonLocalRequest(uri: Uri?): WebResourceResponse? {
        val scheme = uri?.scheme?.lowercase(Locale.US)
        if (scheme == "data" || scheme == "about") return null
        return WebResourceResponse("text/plain", "utf-8", ByteArrayInputStream(ByteArray(0)))
    }

    private fun normalizeTextToUtf8(input: File, output: File, charset: Charset): Int {
        var visualLines = 0
        FileInputStream(input).use { fis ->
            if (charset == StandardCharsets.UTF_8) {
                if (hasUtf8Bom(input)) fis.skip(3L)
            } else if (charset == StandardCharsets.UTF_16LE || charset == StandardCharsets.UTF_16BE) {
                if (hasUtf16Bom(input, charset)) fis.skip(2L)
            }
            InputStreamReader(fis, charset).use { reader ->
                OutputStreamWriter(FileOutputStream(output), StandardCharsets.UTF_8).use { writer ->
                    val buffer = CharArray(8192)
                    var lineLength = 0
                    while (true) {
                        val read = reader.read(buffer)
                        if (read == -1) break
                        var start = 0
                        for (i in 0 until read) {
                            val c = buffer[i]
                            if (c == '\n' || c == '\r' || c == '\u000C') {
                                visualLines += (lineLength / 80) + 1
                                lineLength = 0
                            } else {
                                lineLength++
                            }
                        }
                        writer.write(buffer, start, read)
                    }
                    if (lineLength > 0 || visualLines == 0) {
                        visualLines += (lineLength / 80) + 1
                    }
                }
            }
        }
        return ceil(visualLines / 60.0).toInt().coerceAtLeast(1)
    }

    private fun estimateTextPages(file: File, charset: Charset): Int {
        var visualLines = 0
        try {
            InputStreamReader(FileInputStream(file), charset).use { reader ->
                val buffer = CharArray(8192)
                var lineLength = 0
                while (true) {
                    val read = reader.read(buffer)
                    if (read == -1) break
                    for (i in 0 until read) {
                        val c = buffer[i]
                        if (c == '\n' || c == '\r' || c == '\u000C') {
                            visualLines += (lineLength / 80) + 1
                            lineLength = 0
                        } else lineLength++
                    }
                }
                if (lineLength > 0 || visualLines == 0) visualLines += (lineLength / 80) + 1
            }
        } catch (_: Exception) {
            return 1
        }
        return ceil(visualLines / 60.0).toInt().coerceAtLeast(1)
    }

    private fun detectTextCharset(file: File): Charset {
        val header = ByteArray(4)
        val read = try {
            FileInputStream(file).use { it.read(header) }
        } catch (_: Exception) {
            0
        }
        if (read >= 3 && header[0] == 0xEF.toByte() && header[1] == 0xBB.toByte() && header[2] == 0xBF.toByte()) {
            return StandardCharsets.UTF_8
        }
        if (read >= 2 && header[0] == 0xFF.toByte() && header[1] == 0xFE.toByte()) {
            return StandardCharsets.UTF_16LE
        }
        if (read >= 2 && header[0] == 0xFE.toByte() && header[1] == 0xFF.toByte()) {
            return StandardCharsets.UTF_16BE
        }
        // Validate the full stream as UTF-8; if it is invalid, fall back to Windows-1252.
        return if (isValidUtf8(file)) StandardCharsets.UTF_8 else Charset.forName("windows-1252")
    }

    /**
     * The three-argument decode() returns a CoderResult and does not throw on bad input.
     * Check result.isError on every call, including the final decode and flush.
     */
    private fun isValidUtf8(file: File): Boolean {
        val decoder = StandardCharsets.UTF_8.newDecoder()
            .onMalformedInput(CodingErrorAction.REPORT)
            .onUnmappableCharacter(CodingErrorAction.REPORT)
        val input = ByteBuffer.allocate(8192).apply { limit(0) }
        val output = CharBuffer.allocate(8192)
        return try {
            var valid = true
            FileInputStream(file).use { fis ->
                val channel = fis.channel
                while (true) {
                    input.compact()
                    val read = channel.read(input)
                    input.flip()
                    val endOfInput = read == -1
                    while (true) {
                        val result = decoder.decode(input, output, endOfInput)
                        output.clear()
                        if (result.isError) {
                            valid = false
                            return@use
                        }
                        if (!result.isOverflow) break
                    }
                    if (endOfInput) {
                        if (decoder.flush(output).isError) valid = false
                        return@use
                    }
                }
            }
            valid
        } catch (_: CharacterCodingException) {
            false
        } catch (_: Exception) {
            false
        }
    }

    private fun readTextFlexible(file: File): String {
        val charset = detectTextCharset(file)
        FileInputStream(file).use { fis ->
            if (charset == StandardCharsets.UTF_8 && hasUtf8Bom(file)) fis.skip(3)
            else if ((charset == StandardCharsets.UTF_16LE || charset == StandardCharsets.UTF_16BE) && hasUtf16Bom(file, charset)) {
                fis.skip(2)
            }
            return InputStreamReader(fis, charset).readText()
        }
    }

    private fun hasUtf8Bom(file: File): Boolean {
        if (file.length() < 3) return false
        return try {
            val h = ByteArray(3)
            FileInputStream(file).use { if (it.read(h) != 3) return false }
            h[0] == 0xEF.toByte() && h[1] == 0xBB.toByte() && h[2] == 0xBF.toByte()
        } catch (_: Exception) {
            false
        }
    }

    private fun hasUtf16Bom(file: File, charset: Charset): Boolean {
        if (file.length() < 2) return false
        return try {
            val h = ByteArray(2)
            FileInputStream(file).use { if (it.read(h) != 2) return false }
            if (charset == StandardCharsets.UTF_16LE) {
                h[0] == 0xFF.toByte() && h[1] == 0xFE.toByte()
            } else {
                h[0] == 0xFE.toByte() && h[1] == 0xFF.toByte()
            }
        } catch (_: Exception) {
            false
        }
    }

    private fun detectKind(file: File): Kind {
        val header = ByteArray(4096)
        val read = try {
            FileInputStream(file).use { it.read(header) }
        } catch (_: Exception) {
            -1
        }
        if (read <= 0) return Kind.BINARY

        fun startsWith(vararg bytes: Int, offset: Int = 0): Boolean {
            if (read < offset + bytes.size) return false
            for (i in bytes.indices) {
                if ((header[offset + i].toInt() and 0xFF) != bytes[i]) return false
            }
            return true
        }

        if (startsWith(0x25, 0x50, 0x44, 0x46)) return Kind.PDF // %PDF
        if (startsWith(0x89, 0x50, 0x4E, 0x47)) return Kind.PNG
        if (startsWith(0xFF, 0xD8, 0xFF)) return Kind.JPEG
        if (startsWith(0x47, 0x49, 0x46, 0x38)) return Kind.GIF // GIF8
        if (startsWith(0x42, 0x4D)) return Kind.BMP // BM
        if (startsWith(0x49, 0x49, 0x2A, 0x00) || startsWith(0x4D, 0x4D, 0x00, 0x2A)) return Kind.TIFF
        if (startsWith(0x52, 0x61, 0x53, 0x32)) return Kind.PWG // RaS2
        if (startsWith(0x55, 0x4E, 0x49, 0x52, 0x41, 0x53, 0x54)) return Kind.URF // UNIRAST

        // RIFF....WEBP
        if (startsWith(0x52, 0x49, 0x46, 0x46) && read >= 12 &&
            (header[8].toInt() and 0xFF) == 0x57 && (header[9].toInt() and 0xFF) == 0x45 &&
            (header[10].toInt() and 0xFF) == 0x42 && (header[11].toInt() and 0xFF) == 0x50
        ) return Kind.OTHER_IMAGE

        // ISO base media (HEIC/HEIF/AVIF): ....ftyp
        if (read >= 12 && (header[4].toInt() and 0xFF) == 0x66 && (header[5].toInt() and 0xFF) == 0x74 &&
            (header[6].toInt() and 0xFF) == 0x79 && (header[7].toInt() and 0xFF) == 0x70
        ) return Kind.OTHER_IMAGE

        // UTF-16 BOM: text
        if (startsWith(0xFF, 0xFE) || startsWith(0xFE, 0xFF)) return Kind.TEXT

        // UTF-8 BOM: check for HTML or generic text
        if (startsWith(0xEF, 0xBB, 0xBF)) {
            val str = String(header, 3, read - 3, StandardCharsets.UTF_8).trimStart().lowercase(Locale.US)
            return if (str.startsWith("<!doctype html") || str.startsWith("<html")) Kind.HTML else Kind.TEXT
        }

        var nul = 0
        var control = 0
        for (i in 0 until minOf(read, 1024)) {
            val b = header[i].toInt() and 0xFF
            if (b == 0) nul++
            else if (b < 0x09 || (b in 0x0E..0x1F)) control++
        }
        if (nul > 0) return Kind.BINARY
        if (control > minOf(read, 1024) / 10) return Kind.BINARY

        // ZIP/OLE office files are binary without magic above (ZIP starts PK).
        if (startsWith(0x50, 0x4B, 0x03, 0x04) || startsWith(0xD0, 0xCF, 0x11, 0xE0)) return Kind.BINARY

        val head = String(header, 0, minOf(read, 1024), Charsets.ISO_8859_1).trimStart().lowercase(Locale.US)
        if (head.startsWith("<!doctype html") || head.startsWith("<html") ||
            head.startsWith("<?xml") && head.contains("<html") || head.startsWith("<body") || head.startsWith("<head")
        ) return Kind.HTML

        return Kind.TEXT
    }

    private fun querySize(uri: Uri): Long? {
        return try {
            resolver.query(uri, arrayOf(OpenableColumns.SIZE), null, null, null)?.use { cursor ->
                if (cursor.moveToFirst()) {
                    val index = cursor.getColumnIndex(OpenableColumns.SIZE)
                    if (index >= 0 && !cursor.isNull(index)) cursor.getLong(index) else null
                } else null
            }
        } catch (_: Exception) {
            null
        }
    }

    private suspend fun copyUri(uri: Uri, destination: File, maxBytes: Long) {
        val input = resolver.openInputStream(uri) ?: throw java.io.IOException("Cannot open input stream")
        input.use { source ->
            FileOutputStream(destination).use { out ->
                val buffer = ByteArray(32 * 1024)
                var total = 0L
                while (true) {
                    coroutineContext.ensureActive()
                    val read = source.read(buffer)
                    if (read == -1) break
                    total += read
                    if (total > maxBytes) throw TooLargeException(maxBytes)
                    out.write(buffer, 0, read)
                }
                if (total == 0L) throw EmptyFileException()
            }
        }
    }

    private fun pdfPageCount(file: File): Int {
        return try {
            ParcelFileDescriptor.open(file, ParcelFileDescriptor.MODE_READ_ONLY).use { pfd ->
                PdfRenderer(pfd).use { renderer -> renderer.pageCount }
            }
        } catch (_: Throwable) {
            0
        }
    }

    private fun fail(placeholder: StagedFile, error: StageError, limitBytes: Long = 0L) {
        placeholder.status = StageStatus.ERROR
        placeholder.error = error
        placeholder.errorLimitBytes = limitBytes
        placeholder.localFile = null
    }

    private fun isOfficeMime(mime: String): Boolean =
        mime.contains("msword") || mime.contains("officedocument") || mime.contains("ms-excel") ||
            mime.contains("ms-powerpoint") || mime.contains("opendocument") || mime.contains("rtf") ||
            mime.contains("epub") || mime == "application/vnd.ms-visio.drawing"

    private fun extensionOf(name: String): String {
        val dot = name.lastIndexOf('.')
        if (dot < 0 || dot == name.length - 1) return ""
        return name.substring(dot + 1).lowercase(Locale.US).take(10)
    }

    private fun sanitizeDisplayName(raw: String): String {
        var name = raw.replace('\\', '/').substringAfterLast('/')
        name = name.replace(Regex("[\\u0000-\\u001F\\u007F]"), "").trim()
        if (name.isEmpty()) name = "file"
        if (name.length > 140) {
            val dot = name.lastIndexOf('.')
            name = if (dot > 0 && name.length - dot <= 12) {
                name.substring(0, 120) + name.substring(dot)
            } else name.substring(0, 140)
        }
        return name
    }

    private fun buildPreparedName(originalName: String, ext: String): String {
        var base = originalName
        val dot = base.lastIndexOf('.')
        if (dot > 0) base = base.substring(0, dot)
        base = base.replace(Regex("[^A-Za-z0-9._() \\-]"), "_").trim('.', ' ')
        if (base.isBlank()) base = "document"
        if (base.length > 80) base = base.substring(0, 80)
        return "$base.${ext.lowercase(Locale.US)}"
    }
}
