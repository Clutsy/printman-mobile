package com.eslamx7.printman.mobile.ui

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.pdf.PdfRenderer
import android.os.ParcelFileDescriptor
import android.view.LayoutInflater
import android.view.MotionEvent
import android.view.ScaleGestureDetector
import android.view.View
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.databinding.DialogPreviewBinding
import com.eslamx7.printman.mobile.util.StagedFile
import com.eslamx7.printman.mobile.util.StageStatus
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.FileInputStream
import java.io.InputStreamReader

/**
 * In-app document preview: renders PDF pages with [PdfRenderer], shows images,
 * and displays plain text before the user sends the file to the printer.
 */
class PreviewDialog private constructor(
    private val context: Context,
    private val file: StagedFile
) {
    private val binding = DialogPreviewBinding.inflate(LayoutInflater.from(context))
    private val dialog = MaterialAlertDialogBuilder(context).setView(binding.root).create()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var renderJob: Job? = null
    private var bitmap: Bitmap? = null
    private var pageIndex = 0
    private var pageCount = 1
    private var kind = Kind.MESSAGE
    private val scaleDetector = ScaleGestureDetector(context, object : ScaleGestureDetector.SimpleOnScaleGestureListener() {
        override fun onScale(detector: ScaleGestureDetector): Boolean {
            val next = (binding.previewImage.scaleX * detector.scaleFactor).coerceIn(1f, 5f)
            binding.previewImage.scaleX = next
            binding.previewImage.scaleY = next
            return true
        }
    })

    private enum class Kind { PDF, IMAGE, TEXT, MESSAGE }

    private fun show() {
        binding.previewTitle.text = file.originalName
        binding.previewCloseButton.setOnClickListener { dialog.dismiss() }
        binding.previewPrevButton.setOnClickListener { goToPage(pageIndex - 1) }
        binding.previewNextButton.setOnClickListener { goToPage(pageIndex + 1) }
        binding.previewImage.setOnTouchListener { _, event ->
            scaleDetector.onTouchEvent(event)
            if (event.actionMasked == MotionEvent.ACTION_UP && binding.previewImage.scaleX <= 1.01f) {
                resetZoom()
            }
            true
        }
        dialog.setOnDismissListener {
            renderJob?.cancel()
            scope.cancel()
            clearBitmap()
        }
        dialog.show()
        loadInitial()
    }

    private fun loadInitial() {
        val local = file.localFile
        if (file.status != StageStatus.READY || local == null || !local.exists()) {
            showMessage(context.getString(R.string.preview_unavailable))
            return
        }
        when (val ext = local.extension.lowercase()) {
            "pdf" -> {
                kind = Kind.PDF
                showLoading()
                renderJob = scope.launch {
                    try {
                        val result = withContext(Dispatchers.IO) { loadPdfPage(local, 0) }
                        if (result == null) {
                            showMessage(context.getString(R.string.preview_error))
                        } else {
                            pageCount = result.second.coerceAtLeast(1)
                            pageIndex = 0
                            showBitmap(result.first)
                            updatePageUi()
                        }
                    } catch (e: CancellationException) {
                        throw e
                    } catch (_: Throwable) {
                        showMessage(context.getString(R.string.preview_error))
                    }
                }
            }
            in IMAGE_EXTENSIONS -> {
                kind = Kind.IMAGE
                showLoading()
                renderJob = scope.launch {
                    try {
                        val image = withContext(Dispatchers.IO) { decodeImage(local) }
                        if (image == null) {
                            showMessage(context.getString(R.string.preview_unavailable))
                        } else {
                            showBitmap(image)
                            binding.previewNav.visibility = View.GONE
                        }
                    } catch (e: CancellationException) {
                        throw e
                    } catch (_: Throwable) {
                        showMessage(context.getString(R.string.preview_error))
                    }
                }
            }
            in TEXT_EXTENSIONS -> {
                kind = Kind.TEXT
                showLoading()
                renderJob = scope.launch {
                    try {
                        val text = withContext(Dispatchers.IO) { readTextPreview(local) }
                        if (text.isBlank()) {
                            showMessage(context.getString(R.string.preview_unavailable))
                        } else {
                            binding.previewMessageContainer.visibility = View.GONE
                            binding.previewImage.visibility = View.GONE
                            binding.previewTextScroll.visibility = View.VISIBLE
                            binding.previewText.text = text
                            binding.previewNav.visibility = View.GONE
                        }
                    } catch (e: CancellationException) {
                        throw e
                    } catch (_: Throwable) {
                        showMessage(context.getString(R.string.preview_error))
                    }
                }
            }
            else -> {
                kind = Kind.MESSAGE
                val info = buildString {
                    append(context.getString(R.string.preview_unavailable))
                    append("\n\n")
                    append(file.originalName)
                    if (file.sizeBytes > 0) append(" · ").append(ErrorMessages.formatBytes(file.sizeBytes))
                    if (file.pageCount > 0) append(" · ").append(context.getString(R.string.file_pages, file.pageCount))
                }
                showMessage(info)
            }
        }
    }

    private fun goToPage(target: Int) {
        if (kind != Kind.PDF || target < 0 || target >= pageCount) return
        val local = file.localFile ?: return
        resetZoom()
        renderJob?.cancel()
        renderJob = scope.launch {
            try {
                val result = withContext(Dispatchers.IO) { loadPdfPage(local, target) }
                if (result == null) {
                    showMessage(context.getString(R.string.preview_error))
                    return@launch
                }
                pageIndex = target
                pageCount = result.second.coerceAtLeast(1)
                showBitmap(result.first)
                updatePageUi()
            } catch (e: CancellationException) {
                throw e
            } catch (_: Throwable) {
                showMessage(context.getString(R.string.preview_error))
            }
        }
    }

    private fun showLoading() {
        resetZoom()
        binding.previewZoomHint.visibility = View.GONE
        binding.previewMessageContainer.visibility = View.VISIBLE
        binding.previewLoading.visibility = View.VISIBLE
        binding.previewMessage.setText(R.string.preview_loading)
        binding.previewImage.visibility = View.GONE
        binding.previewTextScroll.visibility = View.GONE
        binding.previewNav.visibility = View.GONE
    }

    private fun showMessage(message: String) {
        resetZoom()
        binding.previewZoomHint.visibility = View.GONE
        clearBitmap()
        binding.previewMessageContainer.visibility = View.VISIBLE
        binding.previewLoading.visibility = View.GONE
        binding.previewMessage.text = message
        binding.previewImage.visibility = View.GONE
        binding.previewTextScroll.visibility = View.GONE
        binding.previewNav.visibility = View.GONE
    }

    private fun showBitmap(image: Bitmap) {
        resetZoom()
        clearBitmap()
        bitmap = image
        binding.previewMessageContainer.visibility = View.GONE
        binding.previewTextScroll.visibility = View.GONE
        binding.previewImage.visibility = View.VISIBLE
        binding.previewImage.setImageBitmap(image)
        binding.previewZoomHint.visibility = View.VISIBLE
    }

    private fun resetZoom() {
        binding.previewImage.scaleX = 1f
        binding.previewImage.scaleY = 1f
    }

    private fun updatePageUi() {
        binding.previewNav.visibility = if (pageCount > 1) View.VISIBLE else View.GONE
        binding.previewPageText.text = context.getString(R.string.preview_page_of, pageIndex + 1, pageCount)
        binding.previewPrevButton.isEnabled = pageIndex > 0
        binding.previewNextButton.isEnabled = pageIndex < pageCount - 1
        binding.previewPrevButton.alpha = if (pageIndex > 0) 1f else 0.35f
        binding.previewNextButton.alpha = if (pageIndex < pageCount - 1) 1f else 0.35f
    }

    private fun clearBitmap() {
        binding.previewImage.setImageDrawable(null)
        try {
            bitmap?.recycle()
        } catch (_: Exception) {
        }
        bitmap = null
    }

    private fun loadPdfPage(local: File, index: Int): Pair<Bitmap, Int>? {
        var pfd: ParcelFileDescriptor? = null
        var renderer: PdfRenderer? = null
        try {
            pfd = ParcelFileDescriptor.open(local, ParcelFileDescriptor.MODE_READ_ONLY)
            renderer = PdfRenderer(pfd)
            val count = renderer.pageCount
            if (count <= 0 || index < 0 || index >= count) return null
            renderer.openPage(index).use { page ->
                val maxWidth = (context.resources.displayMetrics.widthPixels * 1.4f).toInt().coerceIn(800, 1600)
                val scale = maxWidth.toFloat() / page.width.coerceAtLeast(1)
                val width = maxWidth
                val height = (page.height * scale).toInt().coerceAtLeast(1).coerceAtMost(3000)
                val result = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
                result.eraseColor(Color.WHITE)
                page.render(result, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                return result to count
            }
        } catch (_: Throwable) {
            return null
        } finally {
            try {
                renderer?.close()
            } catch (_: Exception) {
            }
            try {
                pfd?.close()
            } catch (_: Exception) {
            }
        }
    }

    private fun decodeImage(local: File): Bitmap? {
        return try {
            val bounds = BitmapFactory.Options().apply { inJustDecodeBounds = true }
            BitmapFactory.decodeFile(local.absolutePath, bounds)
            if (bounds.outWidth <= 0 || bounds.outHeight <= 0) return null
            var sample = 1
            val maxSide = maxOf(bounds.outWidth, bounds.outHeight)
            while (maxSide / sample > 2000) sample *= 2
            val options = BitmapFactory.Options().apply { inSampleSize = sample }
            BitmapFactory.decodeFile(local.absolutePath, options)
        } catch (_: Throwable) {
            null
        }
    }

    private fun readTextPreview(local: File): String {
        val limit = 120_000
        val builder = StringBuilder()
        InputStreamReader(FileInputStream(local), Charsets.UTF_8).use { reader ->
            val buffer = CharArray(8192)
            while (builder.length < limit) {
                val wanted = minOf(buffer.size, limit - builder.length)
                val read = reader.read(buffer, 0, wanted)
                if (read <= 0) break
                builder.append(buffer, 0, read)
            }
            if (builder.length >= limit) {
                builder.append(context.getString(R.string.preview_text_truncated))
            }
        }
        return builder.toString()
    }

    private val File.extension: String
        get() {
            val name = this@PreviewDialog.file.preparedName.ifBlank { this@PreviewDialog.file.originalName }
            val dot = name.lastIndexOf('.')
            return if (dot >= 0 && dot < name.length - 1) name.substring(dot + 1).lowercase() else ""
        }

    companion object {
        private val IMAGE_EXTENSIONS = setOf("png", "jpg", "jpeg", "gif", "bmp", "tif", "tiff")
        private val TEXT_EXTENSIONS = setOf(
            "txt", "log", "csv", "json", "md", "xml", "ini", "yaml", "yml", "sql", "cmd", "ps1"
        )

        fun show(context: Context, file: StagedFile) {
            try {
                PreviewDialog(context, file).show()
            } catch (_: Exception) {
                context.toast(context.getString(R.string.preview_error))
            }
        }
    }
}
