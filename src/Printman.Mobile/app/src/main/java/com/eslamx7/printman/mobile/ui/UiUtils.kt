package com.eslamx7.printman.mobile.ui

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.content.res.ColorStateList
import android.net.Uri
import android.view.View
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.TextView
import android.widget.Toast
import androidx.annotation.ColorRes
import androidx.appcompat.widget.AppCompatSpinner
import androidx.core.content.ContextCompat
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.data.JobStatusKind
import com.eslamx7.printman.mobile.data.PrinterStatusKind

fun Context.toast(message: String) {
    Toast.makeText(this, message, Toast.LENGTH_LONG).show()
}

/** Opens a project or documentation link in the browser. */
fun Context.openUrl(url: String) {
    try {
        startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
    } catch (_: ActivityNotFoundException) {
        toast(getString(R.string.error_generic, url))
    } catch (_: Exception) {
        toast(getString(R.string.error_generic, url))
    }
}

/** Simple value-backed spinner helper that suppresses callbacks during programmatic updates. */
class SpinnerHelper<T>(
    private val spinner: AppCompatSpinner,
    private val context: Context
) {
    private var items: List<Pair<T, String>> = emptyList()
    private var suppress = false
    private var suppressToken = 0
    var onSelected: ((T) -> Unit)? = null

    init {
        spinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: AdapterView<*>?, view: View?, position: Int, id: Long) {
                if (!suppress) {
                    items.getOrNull(position)?.first?.let { onSelected?.invoke(it) }
                }
            }

            override fun onNothingSelected(parent: AdapterView<*>?) {}
        }
    }

    fun setItems(newItems: List<Pair<T, String>>, selected: T? = null) {
        items = newItems
        val labels = newItems.map { it.second }
        val adapter = ArrayAdapter(context, R.layout.item_spinner_selected, labels)
        adapter.setDropDownViewResource(R.layout.item_spinner_dropdown)
        suppress = true
        val token = ++suppressToken
        spinner.adapter = adapter
        val index = if (selected != null) {
            newItems.indexOfFirst { it.first == selected }.takeIf { it >= 0 } ?: 0
        } else 0
        if (newItems.isNotEmpty()) spinner.setSelection(index, false)
        spinner.post { if (token == suppressToken) suppress = false }
    }

    fun select(value: T?) {
        val index = items.indexOfFirst { it.first == value }
        if (index < 0) return
        suppress = true
        val token = ++suppressToken
        spinner.setSelection(index, false)
        spinner.post { if (token == suppressToken) suppress = false }
    }

    fun selected(): T? = items.getOrNull(spinner.selectedItemPosition)?.first

    fun isEmpty(): Boolean = items.isEmpty()
}

fun applyBadge(view: TextView, text: String, @ColorRes colorRes: Int) {
    view.text = text
    view.backgroundTintList = ColorStateList.valueOf(ContextCompat.getColor(view.context, colorRes))
    view.visibility = View.VISIBLE
}

fun friendlyPrinterStatus(kind: PrinterStatusKind): Pair<Int, Int> {
    val labelRes = when (kind) {
        PrinterStatusKind.READY -> R.string.status_ready
        PrinterStatusKind.OFFLINE -> R.string.status_offline
        PrinterStatusKind.ERROR -> R.string.status_error
        PrinterStatusKind.PAPER_JAM -> R.string.status_paper_jam
        PrinterStatusKind.OUT_OF_PAPER -> R.string.status_out_of_paper
        PrinterStatusKind.PAUSED -> R.string.status_paused
        PrinterStatusKind.BUSY -> R.string.status_busy
        PrinterStatusKind.DOOR_OPEN -> R.string.status_door_open
    }
    val colorRes = when (kind) {
        PrinterStatusKind.READY -> R.color.status_success
        PrinterStatusKind.OFFLINE, PrinterStatusKind.ERROR -> R.color.status_error
        else -> R.color.status_warning
    }
    return labelRes to colorRes
}

fun friendlyJobStatus(kind: JobStatusKind): Pair<Int, Int> {
    val labelRes = when (kind) {
        JobStatusKind.QUEUED -> R.string.job_status_queued
        JobStatusKind.SPOOLING -> R.string.job_status_spooling
        JobStatusKind.PRINTING -> R.string.job_status_printing
        JobStatusKind.PAUSED -> R.string.job_status_paused
        JobStatusKind.ERROR -> R.string.job_status_error
        JobStatusKind.PAPER_JAM -> R.string.job_status_paper_jam
        JobStatusKind.PAPER_OUT -> R.string.job_status_paper_out
        JobStatusKind.OFFLINE -> R.string.job_status_offline
        JobStatusKind.DELETING -> R.string.job_status_deleting
        JobStatusKind.COMPLETED -> R.string.job_status_completed
        JobStatusKind.UNKNOWN -> R.string.job_status_unknown
    }
    val colorRes = when (kind) {
        JobStatusKind.COMPLETED -> R.color.status_success
        JobStatusKind.ERROR, JobStatusKind.PAPER_JAM, JobStatusKind.PAPER_OUT, JobStatusKind.OFFLINE -> R.color.status_error
        JobStatusKind.PRINTING, JobStatusKind.SPOOLING -> R.color.brand_primary
        JobStatusKind.PAUSED -> R.color.status_warning
        else -> R.color.status_neutral
    }
    return labelRes to colorRes
}
