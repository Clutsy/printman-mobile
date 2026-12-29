package com.eslamx7.printman.mobile.ui

import android.net.Uri
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.core.content.ContextCompat
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.eslamx7.printman.mobile.PrintmanApp
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.data.QueueSnapshot
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.databinding.FragmentQueueBinding
import com.eslamx7.printman.mobile.databinding.ItemQueueJobBinding
import com.eslamx7.printman.mobile.databinding.ItemQueuePrinterBinding
import com.eslamx7.printman.mobile.net.PrintmanApi
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch

class QueueFragment : Fragment() {

    private var _binding: FragmentQueueBinding? = null
    private val binding get() = _binding!!

    private lateinit var serverSpinner: SpinnerHelper<String>
    private lateinit var graph: com.eslamx7.printman.mobile.AppGraph

    private var servers: List<ServerConfig> = emptyList()
    private var activeServer: ServerConfig? = null
    private var activeApi: PrintmanApi? = null
    private var pollJob: Job? = null
    private var debounceJob: Job? = null
    private var refreshing = false
    private var generation = 0
    private var resumed = false

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        _binding = FragmentQueueBinding.inflate(inflater, container, false)
        return binding.root
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        graph = (requireActivity().application as PrintmanApp).graph
        serverSpinner = SpinnerHelper(binding.queueServerSpinner, requireContext())
        serverSpinner.onSelected = { id -> onServerSelected(id) }

        binding.queueRefreshButton.setOnClickListener { refresh(showError = true) }

        viewLifecycleOwner.lifecycleScope.launch {
            graph.events.connected.collect { connected ->
                updateLiveText()
                if (!isHidden && connected && graph.events.serverId.value == activeServer?.id) {
                    refresh(showError = false)
                }
            }
        }
        viewLifecycleOwner.lifecycleScope.launch {
            graph.events.serverId.collect { updateLiveText() }
        }
        viewLifecycleOwner.lifecycleScope.launch {
            graph.events.events.collect { serverEvent ->
                if (!isHidden && serverEvent.serverId == activeServer?.id) {
                    scheduleRefresh()
                }
            }
        }
        updateLiveText()
    }

    override fun onResume() {
        super.onResume()
        resumed = true
        reloadServers()
        if (!isHidden) startPolling()
    }

    override fun onHiddenChanged(hidden: Boolean) {
        super.onHiddenChanged(hidden)
        if (hidden) {
            // Stop polling when the user opens another tab.
            pollJob?.cancel()
            debounceJob?.cancel()
        } else {
            reloadServers()
            refresh(showError = false)
            if (resumed) startPolling()
        }
    }

    override fun onPause() {
        resumed = false
        pollJob?.cancel()
        debounceJob?.cancel()
        super.onPause()
    }

    override fun onDestroyView() {
        pollJob?.cancel()
        debounceJob?.cancel()
        super.onDestroyView()
        _binding = null
    }

    private fun reloadServers() {
        val b = _binding ?: return
        val fresh = graph.servers.all()
        servers = fresh
        if (fresh.isEmpty()) {
            activeServer = null
            activeApi = null
            generation++
            serverSpinner.setItems(emptyList())
            b.queuesContainer.removeAllViews()
            b.queueEmptyCard.visibility = View.VISIBLE
            b.queueEmptyTitle.text = getString(R.string.no_server_queue)
            b.queueEmptyHint.text = getString(R.string.queue_empty_hint)
            updateLiveText()
            return
        }
        val previousId = activeServer?.id
        val desiredId = previousId?.takeIf { id -> fresh.any { it.id == id } } ?: graph.servers.defaultServer()?.id ?: fresh.first().id
        val labels = fresh.map { server ->
            val host = try { Uri.parse(server.url).host } catch (_: Exception) { null } ?: server.url
            server.id to server.name.ifBlank { host }
        }
        serverSpinner.setItems(labels, desiredId)
        onServerSelected(desiredId)
    }

    private fun onServerSelected(id: String) {
        val server = servers.firstOrNull { it.id == id } ?: return
        if (activeServer?.id == server.id && activeApi != null) {
            activeServer = server
            graph.events.selectServer(server.id)
            return
        }
        generation++
        activeServer = server
        activeApi = graph.apiFor(server)
        graph.events.selectServer(server.id)
        refresh(showError = false)
        updateLiveText()
    }

    private fun startPolling() {
        pollJob?.cancel()
        pollJob = viewLifecycleOwner.lifecycleScope.launch {
            while (isActive) {
                delay(8000)
                val server = activeServer ?: continue
                // Live server events (SSE) already refresh the queue. Poll only as a fallback.
                val live = graph.events.connected.value && graph.events.serverId.value == server.id
                if (!live) refresh(showError = false)
            }
        }
    }

    private fun scheduleRefresh() {
        if (isHidden) return
        debounceJob?.cancel()
        debounceJob = viewLifecycleOwner.lifecycleScope.launch {
            delay(500)
            if (!isHidden) refresh(showError = false)
        }
    }

    private fun updateLiveText() {
        val b = _binding ?: return
        val server = activeServer
        if (server == null) {
            b.queueLiveText.text = ""
            return
        }
        val live = graph.events.connected.value && graph.events.serverId.value == server.id
        b.queueLiveText.text = getString(if (live) R.string.live_connected else R.string.live_polling)
    }

    private fun refresh(showError: Boolean) {
        val b = _binding ?: return
        val server = activeServer ?: return
        val api = activeApi ?: return
        if (refreshing) return
        refreshing = true
        val gen = generation
        viewLifecycleOwner.lifecycleScope.launch {
            try {
                val caps = graph.capabilities[server.id]
                val useAllQueues = caps?.feature("allQueues") == true
                var knownPrinters = graph.printers[server.id]?.map { it.name }
                if (!useAllQueues && knownPrinters.isNullOrEmpty()) {
                    val fetched = api.getPrinters()
                    graph.printers[server.id] = fetched
                    knownPrinters = fetched.map { it.name }
                }
                val queues = api.getAllQueues(useAllQueues, knownPrinters)
                if (gen != generation || _binding == null) return@launch
                renderQueues(queues)
                b.queueLiveText.setTextColor(ContextCompat.getColor(requireContext(), R.color.on_surface_variant))
                updateLiveText()
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (gen == generation && _binding != null && showError) {
                    b.queueLiveText.setTextColor(ContextCompat.getColor(requireContext(), R.color.status_error))
                    b.queueLiveText.text = getString(R.string.refresh_failed, ErrorMessages.describe(requireContext(), e))
                }
            } finally {
                refreshing = false
            }
        }
    }

    private fun renderQueues(queues: List<QueueSnapshot>) {
        val b = _binding ?: return
        b.queuesContainer.removeAllViews()
        if (queues.isEmpty()) {
            b.queueEmptyCard.visibility = View.VISIBLE
            b.queueEmptyTitle.text = getString(R.string.no_printers_queue)
            b.queueEmptyHint.text = ""
            return
        }
        b.queueEmptyCard.visibility = View.GONE
        val inflater = LayoutInflater.from(requireContext())
        val server = activeServer
        for (queue in queues) {
            val printerName = queue.printer ?: queue.jobs.firstOrNull()?.printerName ?: "Printer"
            val printerRow = ItemQueuePrinterBinding.inflate(inflater, b.queuesContainer, false)
            printerRow.queuePrinterName.text = printerName

            val status = queue.status
            if (status != null) {
                val (labelRes, colorRes) = friendlyPrinterStatus(status.kind)
                applyBadge(printerRow.queuePrinterStatus, getString(labelRes), colorRes)
                val detail = status.statusText.takeIf {
                    it.isNotBlank() && !it.equals(getString(labelRes), ignoreCase = true)
                }.orEmpty()
                printerRow.queuePrinterDetail.text = detail
                printerRow.queuePrinterDetail.visibility = if (detail.isBlank()) View.GONE else View.VISIBLE
            } else {
                printerRow.queuePrinterStatus.visibility = View.GONE
                printerRow.queuePrinterDetail.text = ""
            }

            printerRow.queueJobsContainer.removeAllViews()
            for (job in queue.jobs) {
                val jobRow = ItemQueueJobBinding.inflate(inflater, printerRow.queueJobsContainer, false)
                jobRow.queueJobName.text = job.documentName
                val (jobLabelRes, jobColorRes) = friendlyJobStatus(job.statusKind)
                applyBadge(jobRow.queueJobStatus, getString(jobLabelRes), jobColorRes)
                if (job.isPipeline) {
                    applyBadge(jobRow.queueJobSource, getString(R.string.pipeline_badge), R.color.brand_primary)
                } else {
                    applyBadge(jobRow.queueJobSource, getString(R.string.spooler_badge), R.color.lane_web)
                }
                jobRow.queueJobPages.text = when {
                    job.totalPages > 0 -> getString(R.string.pages_progress, job.pagesPrinted, job.totalPages)
                    job.pagesPrinted > 0 -> getString(R.string.pages_progress_unknown, job.pagesPrinted)
                    else -> job.statusDescription
                }
                jobRow.queueJobCancelButton.visibility = if (job.canCancel) View.VISIBLE else View.GONE
                jobRow.queueJobCancelButton.setOnClickListener {
                    cancelJob(printerName, job.cancelTarget)
                }
                printerRow.queueJobsContainer.addView(jobRow.root)
            }
            printerRow.queuePrinterEmpty.visibility = if (queue.jobs.isEmpty()) View.VISIBLE else View.GONE
            printerRow.queuePurgeButton.isEnabled = queue.jobs.isNotEmpty()
            printerRow.queuePurgeButton.setOnClickListener { confirmPurge(printerName) }
            b.queuesContainer.addView(printerRow.root)
        }
    }

    private fun cancelJob(printerName: String, cancelTarget: String) {
        val api = activeApi ?: return
        val server = activeServer ?: return
        viewLifecycleOwner.lifecycleScope.launch {
            try {
                api.cancelJob(printerName, cancelTarget)
                if (_binding == null) return@launch
                requireContext().toast(getString(R.string.job_canceled))
                graph.log.add("cancel_requested", "Cancellation requested for job $cancelTarget.", printerName, server.id, "app")
                refresh(showError = false)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (_binding == null) return@launch
                requireContext().toast(getString(R.string.job_cancel_failed))
                graph.log.add("error", "Cancel failed: ${ErrorMessages.describe(requireContext(), e)}", printerName, server.id, "app")
            }
        }
    }

    private fun confirmPurge(printerName: String) {
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.purge_confirm_title)
            .setMessage(getString(R.string.purge_confirm_message, printerName))
            .setNegativeButton(R.string.cancel, null)
            .setPositiveButton(R.string.purge_queue) { _, _ -> purgeQueue(printerName) }
            .show()
    }

    private fun purgeQueue(printerName: String) {
        val api = activeApi ?: return
        val server = activeServer ?: return
        viewLifecycleOwner.lifecycleScope.launch {
            try {
                api.purgeQueue(printerName)
                if (_binding == null) return@launch
                requireContext().toast(getString(R.string.purge_success))
                graph.log.add("purged", "Queue purged for '$printerName'.", printerName, server.id, "app")
                refresh(showError = false)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (_binding == null) return@launch
                requireContext().toast(ErrorMessages.describe(requireContext(), e))
            }
        }
    }
}
