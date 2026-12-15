package com.eslamx7.printman.mobile

import android.content.Intent
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.widget.LinearLayout
import android.widget.TextView
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.lifecycle.lifecycleScope
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.data.Printer
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.databinding.ActivityPrintServiceSettingsBinding
import com.eslamx7.printman.mobile.databinding.ItemServicePrinterBinding
import com.eslamx7.printman.mobile.print.PrintServiceStore
import com.eslamx7.printman.mobile.print.PrintmanPrintService
import com.eslamx7.printman.mobile.ui.applyEdgeToEdge
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch

/**
 * Settings and "add printers" screen opened from Android print settings.
 * Shows the configured servers and the printers that the Printman print service exposes,
 * lets the user add a server and forces printer discovery to refresh.
 */
class PrintServiceSettingsActivity : AppCompatActivity() {

    private lateinit var binding: ActivityPrintServiceSettingsBinding
    private lateinit var graph: AppGraph
    private lateinit var store: PrintServiceStore
    private var loadJob: Job? = null

    private data class ServerPrinters(
        val server: ServerConfig,
        val printers: List<Printer>?,
        val error: Exception?
    )

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityPrintServiceSettingsBinding.inflate(layoutInflater)
        setContentView(binding.root)
        applyEdgeToEdge(binding.root)
        graph = (application as PrintmanApp).graph
        store = PrintServiceStore(applicationContext)

        binding.openAppButton.setOnClickListener { openMain() }
        binding.addServerButton.setOnClickListener {
            startActivity(Intent(this, ServerEditActivity::class.java))
        }
        binding.refreshPrintersButton.setOnClickListener {
            PrintmanPrintService.refreshDiscoveryNow()
            refresh(showStatus = true)
        }
    }

    override fun onResume() {
        super.onResume()
        PrintmanPrintService.refreshDiscoveryNow()
        refresh(showStatus = false)
    }

    override fun onDestroy() {
        loadJob?.cancel()
        super.onDestroy()
    }

    private fun openMain() {
        val intent = Intent(this, MainActivity::class.java)
            .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP or Intent.FLAG_ACTIVITY_SINGLE_TOP)
        startActivity(intent)
        finish()
    }

    private fun refresh(showStatus: Boolean) {
        loadJob?.cancel()
        val servers = graph.servers.all()
        if (showStatus) {
            binding.refreshPrintersButton.isEnabled = false
            binding.printServiceStatusText.text = getString(R.string.print_service_refreshing)
            binding.printServiceStatusText.setTextColor(
                ContextCompat.getColor(this, R.color.on_surface_variant)
            )
        }
        loadJob = lifecycleScope.launch {
            try {
                val results = if (servers.isEmpty()) {
                    emptyList()
                } else coroutineScope {
                    servers.map { server ->
                        async(Dispatchers.IO) {
                            val api = graph.apiFor(server)
                            try {
                                ServerPrinters(server, api.getPrinters(), null)
                            } catch (e: CancellationException) {
                                throw e
                            } catch (e: Exception) {
                                ServerPrinters(server, null, e)
                            }
                        }
                    }.awaitAll()
                }
                render(results)
                if (showStatus) {
                    val allReachable = results.all { it.printers != null }
                    binding.printServiceStatusText.text = getString(
                        if (allReachable) R.string.print_service_refresh_done else R.string.server_unreachable_short
                    )
                    binding.printServiceStatusText.setTextColor(
                        ContextCompat.getColor(
                            this@PrintServiceSettingsActivity,
                            if (allReachable) R.color.status_success else R.color.status_error
                        )
                    )
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (showStatus) {
                    binding.printServiceStatusText.text = ErrorMessages.describe(this@PrintServiceSettingsActivity, e)
                    binding.printServiceStatusText.setTextColor(
                        ContextCompat.getColor(this@PrintServiceSettingsActivity, R.color.status_error)
                    )
                }
            } finally {
                binding.refreshPrintersButton.isEnabled = true
            }
        }
    }

    private fun render(results: List<ServerPrinters>) {
        val container = binding.printServiceContentContainer
        container.removeAllViews()
        if (results.isEmpty()) {
            container.addView(mutedText(getString(R.string.print_service_no_servers), topDp = 4))
            return
        }
        val inflater = LayoutInflater.from(this)
        var totalPrinters = 0
        for (item in results) {
            val server = item.server
            val serverLabel = server.name.ifBlank { server.url }
            val reachable = item.printers != null
            val cached = if (reachable) emptyList() else store.loadPrinters(server.id)
            val printers = item.printers ?: cached

            val header = TextView(this)
            header.text = serverLabel
            header.setTextAppearance(R.style.TextAppearance_Printman_Section)
            header.setPadding(0, dp(12), 0, 0)
            container.addView(header)

            val url = TextView(this)
            url.text = server.url
            url.setTextAppearance(R.style.TextAppearance_Printman_Muted)
            container.addView(url)

            if (printers.isEmpty()) {
                val message = if (reachable) {
                    getString(R.string.print_service_no_printers)
                } else {
                    getString(R.string.server_unreachable_short)
                }
                container.addView(mutedText(message, topDp = 6))
                continue
            }

            totalPrinters += printers.size
            for (printer in printers) {
                val row = ItemServicePrinterBinding.inflate(inflater, container, false)
                row.servicePrinterName.text = printer.name +
                    if (printer.isDefault) getString(R.string.default_printer_suffix) else ""
                row.servicePrinterDetail.text = buildString {
                    append(
                        if (reachable) printer.status.ifBlank { getString(R.string.status_ready) }
                        else getString(R.string.server_unreachable_short)
                    )
                    append(" · ")
                    append(serverLabel)
                    if (!reachable) {
                        append(" · ")
                        append(getString(R.string.print_service_cached))
                    }
                    append(" · ")
                    append(if (printer.supportsColor) getString(R.string.chip_color) else getString(R.string.chip_mono_only))
                }
                container.addView(row.root)
            }
        }
        if (totalPrinters == 0) {
            container.addView(mutedText(getString(R.string.print_service_no_servers), topDp = 8))
        }
    }

    private fun mutedText(text: String, topDp: Int): TextView {
        val view = TextView(this)
        view.text = text
        view.setTextAppearance(R.style.TextAppearance_Printman_Muted)
        view.setPadding(0, dp(topDp), 0, 0)
        return view
    }

    private fun dp(value: Int): Int = (value * resources.displayMetrics.density).toInt()
}
