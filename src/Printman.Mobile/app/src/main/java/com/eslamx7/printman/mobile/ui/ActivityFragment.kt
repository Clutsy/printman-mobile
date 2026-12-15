package com.eslamx7.printman.mobile.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.net.Uri
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.core.content.ContextCompat
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import androidx.recyclerview.widget.LinearLayoutManager
import androidx.recyclerview.widget.RecyclerView
import com.eslamx7.printman.mobile.AppGraph
import com.eslamx7.printman.mobile.PrintmanApp
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.data.LogEntry
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.databinding.FragmentActivityBinding
import com.eslamx7.printman.mobile.databinding.ItemActivityLogBinding
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.launch
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

class ActivityFragment : Fragment() {

    private var _binding: FragmentActivityBinding? = null
    private val binding get() = _binding!!

    private lateinit var graph: AppGraph
    private lateinit var serverSpinner: SpinnerHelper<String>
    private lateinit var adapter: LogAdapter
    private var servers: List<ServerConfig> = emptyList()
    private var activeServerId: String? = null
    private var entries: List<LogEntry> = emptyList()

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        _binding = FragmentActivityBinding.inflate(inflater, container, false)
        return binding.root
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        graph = (requireActivity().application as PrintmanApp).graph
        serverSpinner = SpinnerHelper(binding.activityServerSpinner, requireContext())
        serverSpinner.onSelected = { id ->
            activeServerId = id
            graph.events.selectServer(id)
            updateLiveText()
        }

        adapter = LogAdapter()
        binding.activityList.layoutManager = LinearLayoutManager(requireContext())
        binding.activityList.adapter = adapter

        binding.copyLogButton.setOnClickListener { copyLog() }
        binding.clearLogButton.setOnClickListener { confirmClear() }

        viewLifecycleOwner.lifecycleScope.launch {
            graph.log.updates.collect { reloadLogs() }
        }
        viewLifecycleOwner.lifecycleScope.launch {
            graph.events.connected.collect { updateLiveText() }
        }
        viewLifecycleOwner.lifecycleScope.launch {
            graph.events.serverId.collect { updateLiveText() }
        }
        reloadLogs()
    }

    override fun onResume() {
        super.onResume()
        reloadServers()
        reloadLogs()
    }

    override fun onHiddenChanged(hidden: Boolean) {
        super.onHiddenChanged(hidden)
        if (!hidden) {
            reloadServers()
            reloadLogs()
        }
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }

    private fun reloadServers() {
        val b = _binding ?: return
        servers = graph.servers.all()
        if (servers.isEmpty()) {
            activeServerId = null
            serverSpinner.setItems(emptyList())
            graph.events.selectServer(null)
            updateLiveText()
            return
        }
        val previous = activeServerId?.takeIf { id -> servers.any { it.id == id } }
        val desired = previous ?: graph.servers.defaultServer()?.id ?: servers.first().id
        val labels = servers.map { server ->
            val host = try { Uri.parse(server.url).host } catch (_: Exception) { null } ?: server.url
            server.id to server.name.ifBlank { host }
        }
        serverSpinner.setItems(labels, desired)
        activeServerId = desired
        graph.events.selectServer(desired)
        updateLiveText()
    }

    private fun updateLiveText() {
        val b = _binding ?: return
        if (servers.isEmpty()) {
            b.activityLiveText.text = getString(R.string.no_server_activity)
            return
        }
        val live = graph.events.connected.value && graph.events.serverId.value == activeServerId
        b.activityLiveText.text = getString(if (live) R.string.live_connected else R.string.live_polling)
    }

    private fun reloadLogs() {
        val b = _binding ?: return
        entries = graph.log.snapshot()
        adapter.submit(entries)
        b.activityEmptyView.visibility = if (entries.isEmpty()) View.VISIBLE else View.GONE
        b.activityEmptyHint.text = if (servers.isEmpty()) getString(R.string.no_server_activity) else getString(R.string.activity_empty_hint)
    }

    private fun copyLog() {
        if (entries.isEmpty()) {
            requireContext().toast(getString(R.string.activity_empty))
            return
        }
        val clipboard = requireContext().getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        clipboard.setPrimaryClip(ClipData.newPlainText("Printman activity log", graph.log.formatAllForCopy(entries)))
        requireContext().toast(getString(R.string.copied))
    }

    private fun confirmClear() {
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.clear_confirm_title)
            .setMessage(R.string.clear_confirm_message)
            .setNegativeButton(R.string.cancel, null)
            .setPositiveButton(R.string.clear) { _, _ ->
                graph.log.clear()
                reloadLogs()
                requireContext().toast(getString(R.string.log_cleared))
            }
            .show()
    }

    private inner class LogAdapter : RecyclerView.Adapter<LogAdapter.Holder>() {
        private var items: List<LogEntry> = emptyList()
        private val timeFormat = SimpleDateFormat("dd/MM HH:mm:ss", Locale.getDefault())

        fun submit(newItems: List<LogEntry>) {
            items = newItems
            @Suppress("NotifyDataSetChanged")
            notifyDataSetChanged()
        }

        override fun onCreateViewHolder(parent: ViewGroup, viewType: Int): Holder {
            val binding = ItemActivityLogBinding.inflate(LayoutInflater.from(parent.context), parent, false)
            return Holder(binding)
        }

        override fun getItemCount(): Int = items.size

        override fun onBindViewHolder(holder: Holder, position: Int) {
            holder.bind(items[position])
        }

        inner class Holder(private val row: ItemActivityLogBinding) : RecyclerView.ViewHolder(row.root) {
            fun bind(entry: LogEntry) {
                row.logMessage.text = entry.message
                val printerPart = entry.printer?.takeIf { it.isNotBlank() }?.let { " · $it" } ?: ""
                val sourcePart = if (entry.source == "server") " · server" else ""
                row.logMeta.text = "${timeFormat.format(Date(entry.timestamp))}$printerPart · ${entry.type}$sourcePart"
                val colorRes = when (entry.type.lowercase()) {
                    "completed", "purged" -> R.color.status_success
                    "error" -> R.color.status_error
                    "canceled", "cancel_requested", "warning" -> R.color.status_warning
                    "queued", "progress", "queue_updated" -> R.color.brand_primary
                    else -> R.color.status_neutral
                }
                row.logTypeDot.backgroundTintList =
                    android.content.res.ColorStateList.valueOf(ContextCompat.getColor(requireContext(), colorRes))
            }
        }
    }
}
