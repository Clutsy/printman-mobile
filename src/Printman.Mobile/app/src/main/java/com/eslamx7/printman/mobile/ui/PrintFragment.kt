package com.eslamx7.printman.mobile.ui

import android.content.Intent
import android.content.res.ColorStateList
import android.net.Uri
import android.os.Bundle
import android.os.SystemClock
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.result.PickVisualMediaRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import androidx.core.widget.doAfterTextChanged
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.eslamx7.printman.mobile.AppGraph
import com.eslamx7.printman.mobile.PrintmanApp
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.ServerEditActivity
import com.eslamx7.printman.mobile.data.BatchStatus
import com.eslamx7.printman.mobile.data.Capabilities
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.data.PrintRequestItem
import com.eslamx7.printman.mobile.data.PrintSubmissionResponse
import com.eslamx7.printman.mobile.data.Printer
import com.eslamx7.printman.mobile.data.SavedPrintOptions
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.data.UploadResponse
import com.eslamx7.printman.mobile.databinding.FragmentPrintBinding
import com.eslamx7.printman.mobile.databinding.ItemStagedFileBinding
import com.eslamx7.printman.mobile.net.ApiException
import com.eslamx7.printman.mobile.net.PrintmanApi
import com.eslamx7.printman.mobile.util.PageRangeValidator
import com.eslamx7.printman.mobile.util.PageSelection
import com.eslamx7.printman.mobile.util.StageError
import com.eslamx7.printman.mobile.util.StageStatus
import com.eslamx7.printman.mobile.util.StagedFile
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.UUID

class PrintFragment : Fragment() {

    private var _binding: FragmentPrintBinding? = null
    private val binding get() = _binding!!

    private lateinit var graph: AppGraph
    private lateinit var serverSpinner: SpinnerHelper<String>
    private lateinit var printerSpinner: SpinnerHelper<String>
    private lateinit var paperSpinner: SpinnerHelper<String?>
    private lateinit var pagesModeSpinner: SpinnerHelper<String>
    private lateinit var orientationSpinner: SpinnerHelper<String>
    private lateinit var duplexSpinner: SpinnerHelper<String>
    private lateinit var colorSpinner: SpinnerHelper<String>

    private var servers: List<ServerConfig> = emptyList()
    private var activeServer: ServerConfig? = null
    private var activeApi: PrintmanApi? = null
    private var loadedServerKey: String? = null
    private var capabilities: Capabilities = Capabilities.legacy()
    private var printers: List<Printer> = emptyList()
    private var forceMonochrome = false
    private var currentPrinterName: String? = null
    private var userColorChoice: String = "default"
    private var pagesMode: String = "all"
    private var lastQueueRefreshAt = 0L

    private val stagedFiles = mutableListOf<StagedFile>()
    private val stageJobs = mutableMapOf<String, Job>()
    private val queuedNamesByPrinter = mutableMapOf<String, Set<String>>()

    private var loadJob: Job? = null
    private var batchJob: Job? = null
    private var loadGeneration = 0
    private var serverLoaded = false
    private var uploading = false
    private var batchActive = false
    private var suppressOptionEvents = false
    private var lastBatchId: String? = null
    private var lastBatchPrinter: String? = null
    private var cancelRequested = false

    private val pickFiles = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNotEmpty()) addUris(uris, null)
    }

    private val pickPdf = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
        if (uris.isNotEmpty()) addUris(uris, "application/pdf")
    }

    private val pickImages = registerForActivityResult(ActivityResultContracts.PickMultipleVisualMedia(20)) { uris ->
        if (uris.isNotEmpty()) addUris(uris, null)
    }

    private val editServerLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        loadedServerKey = null
        reloadServers()
    }

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        _binding = FragmentPrintBinding.inflate(inflater, container, false)
        return binding.root
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        graph = (requireActivity().application as PrintmanApp).graph

        serverSpinner = SpinnerHelper(binding.serverSpinner, requireContext())
        printerSpinner = SpinnerHelper(binding.printerSpinner, requireContext())
        paperSpinner = SpinnerHelper(binding.paperSpinner, requireContext())
        pagesModeSpinner = SpinnerHelper(binding.pagesModeSpinner, requireContext())
        orientationSpinner = SpinnerHelper(binding.orientationSpinner, requireContext())
        duplexSpinner = SpinnerHelper(binding.duplexSpinner, requireContext())
        colorSpinner = SpinnerHelper(binding.colorSpinner, requireContext())

        pagesModeSpinner.setItems(
            listOf(
                "all" to getString(R.string.pages_mode_all),
                "even" to getString(R.string.pages_mode_even),
                "odd" to getString(R.string.pages_mode_odd),
                "range" to getString(R.string.pages_mode_range),
                "single" to getString(R.string.pages_mode_single)
            ),
            "all"
        )
        pagesModeSpinner.onSelected = { mode ->
            pagesMode = mode
            updatePagesInputVisibility()
        }
        binding.pagesValueInput.doAfterTextChanged { binding.pagesValueInput.error = null }
        updatePagesInputVisibility()

        orientationSpinner.setItems(
            listOf(
                "auto" to getString(R.string.orientation_auto),
                "portrait" to getString(R.string.orientation_portrait),
                "landscape" to getString(R.string.orientation_landscape)
            ),
            "auto"
        )
        duplexSpinner.setItems(
            listOf(
                "default" to getString(R.string.duplex_default),
                "simplex" to getString(R.string.duplex_simplex),
                "vertical" to getString(R.string.duplex_vertical),
                "horizontal" to getString(R.string.duplex_horizontal)
            ),
            "default"
        )
        colorSpinner.setItems(
            listOf(
                "default" to getString(R.string.color_default),
                "color" to getString(R.string.color_color),
                "mono" to getString(R.string.color_mono)
            ),
            "default"
        )

        serverSpinner.onSelected = { id -> onServerSelected(id) }
        printerSpinner.onSelected = { name ->
            if (!suppressOptionEvents && name != currentPrinterName) {
                saveCurrentOptionsIfRemembered()
                currentPrinterName = name
                applyPrinterSelection(name, loadSaved = true)
                updateDuplicateWarning()
            }
        }
        paperSpinner.onSelected = { }
        orientationSpinner.onSelected = { }
        duplexSpinner.onSelected = { }
        colorSpinner.onSelected = { value ->
            if (!suppressOptionEvents && binding.colorSpinner.isEnabled) {
                userColorChoice = value
            }
        }

        binding.chooseFilesButton.setOnClickListener { showFileSourceDialog() }
        binding.headerAddServerButton.setOnClickListener { launchServerEdit() }
        binding.noServerAddButton.setOnClickListener { launchServerEdit() }
        binding.printButton.setOnClickListener { startPrint() }
        binding.resetButton.setOnClickListener { resetOptions() }
        binding.printRefreshButton.setOnClickListener { refreshPrintersClicked() }
        binding.copiesMinusButton.setOnClickListener { changeCopies(-1) }
        binding.copiesPlusButton.setOnClickListener { changeCopies(1) }
        binding.cancelBatchButton.setOnClickListener { cancelActiveBatch() }
        binding.creditMobileLink.setOnClickListener {
            requireContext().openUrl("https://github.com/Clutsy/printman-mobile")
        }
        binding.creditUpstreamLink.setOnClickListener {
            requireContext().openUrl("https://github.com/EslaMx7/printman")
        }
        binding.rememberCheckBox.isChecked = graph.settings.rememberSettings
        binding.rememberCheckBox.setOnCheckedChangeListener { _, checked ->
            if (!suppressOptionEvents) {
                graph.settings.rememberSettings = checked
            }
        }

        updateUiState()
    }

    override fun onResume() {
        super.onResume()
        reloadServers()
        consumePendingShares()
        maybeRefreshQueueNames()
    }

    override fun onHiddenChanged(hidden: Boolean) {
        super.onHiddenChanged(hidden)
        if (!hidden) {
            reloadServers()
            consumePendingShares()
            maybeRefreshQueueNames()
        }
    }

    override fun onDestroyView() {
        loadJob?.cancel()
        batchJob?.cancel()
        super.onDestroyView()
        _binding = null
    }

    // ---------------------------------------------------------------------
    // Servers and loading
    // ---------------------------------------------------------------------

    private fun launchServerEdit() {
        editServerLauncher.launch(Intent(requireContext(), ServerEditActivity::class.java))
    }

    private fun showFileSourceDialog() {
        val options = arrayOf(
            getString(R.string.source_gallery),
            getString(R.string.source_files),
            getString(R.string.source_pdf)
        )
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.choose_source_title)
            .setItems(options) { _, which ->
                when (which) {
                    0 -> pickImages.launch(
                        PickVisualMediaRequest(ActivityResultContracts.PickVisualMedia.ImageOnly)
                    )
                    1 -> pickFiles.launch(arrayOf("*/*"))
                    2 -> pickPdf.launch(arrayOf("application/pdf"))
                }
            }
            .show()
    }

    private fun updatePagesInputVisibility() {
        val b = _binding ?: return
        val needsValue = pagesMode == "range" || pagesMode == "single"
        b.pagesValueInput.visibility = if (needsValue) View.VISIBLE else View.GONE
        if (needsValue) {
            b.pagesValueInput.hint = getString(
                if (pagesMode == "single") R.string.pages_single_hint else R.string.pages_range_hint
            )
        }
        b.pagesValueInput.error = null
    }

    private fun applyPagesExpression(expression: String) {
        val trimmed = expression.trim().ifBlank { "all" }
        val mode = PageSelection.modeFor(trimmed)
        pagesMode = mode
        pagesModeSpinner.select(mode)
        if (mode == "range" || mode == "single") {
            binding.pagesValueInput.setText(trimmed)
        } else {
            binding.pagesValueInput.setText("")
        }
        updatePagesInputVisibility()
    }

    private fun pagesExpressionForSave(): String = when (pagesMode) {
        "even" -> "even"
        "odd" -> "odd"
        "range", "single" -> binding.pagesValueInput.text.toString().trim().ifBlank { "all" }
        else -> "all"
    }

    private fun pagesForFile(file: StagedFile): String = when (pagesMode) {
        "even" -> buildEvenOddPages(file.pageCount, even = true)
        "odd" -> buildEvenOddPages(file.pageCount, even = false)
        "range", "single" -> binding.pagesValueInput.text.toString().trim().ifBlank { "all" }
        else -> "all"
    }

    private fun buildEvenOddPages(pageCount: Int, even: Boolean): String =
        PageSelection.evenOdd(pageCount, even)

    private fun reloadServers() {
        val b = _binding ?: return
        val fresh = graph.servers.all()
        servers = fresh
        if (fresh.isEmpty()) {
            activeServer = null
            activeApi = null
            serverLoaded = false
            loadedServerKey = null
            printers = emptyList()
            currentPrinterName = null
            loadJob?.cancel()
            loadGeneration++
            b.connectionStatusText.text = ""
            serverSpinner.setItems(emptyList())
            renderPrinterChips(null)
            updateUiState()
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
        val key = "${server.id}|${server.url}|${server.pin}"
        if (key == loadedServerKey && serverLoaded) {
            activeServer = server
            return
        }
        val previousServer = activeServer
        if (previousServer != null && previousServer.id != server.id) {
            saveCurrentOptionsFor(previousServer.id, currentPrinterName)
        }
        loadServer(server)
    }

    private fun loadServer(server: ServerConfig) {
        val b = _binding ?: return
        val gen = ++loadGeneration
        activeServer = server
        activeApi = graph.apiFor(server)
        serverLoaded = false
        loadedServerKey = "${server.id}|${server.url}|${server.pin}"
        capabilities = Capabilities.legacy()
        printers = emptyList()
        currentPrinterName = null
        forceMonochrome = false
        batchJob?.cancel()
        batchActive = false
        cancelRequested = false
        hideBatchCard()
        queuedNamesByPrinter.clear()
        b.connectionStatusText.setTextColor(ContextCompat.getColor(requireContext(), R.color.hero_text_secondary))
        b.connectionStatusText.text = getString(R.string.server_status_connecting)
        updateUiState()

        loadJob?.cancel()
        loadJob = viewLifecycleOwner.lifecycleScope.launch {
            try {
                val api = activeApi ?: return@launch
                val (mono, caps, list) = coroutineScope {
                    val monoJob = async { api.getForceMonochrome() }
                    val capsJob = async { api.getCapabilities() ?: Capabilities.legacy() }
                    val printersJob = async { api.getPrinters() }
                    Triple(monoJob.await(), capsJob.await(), printersJob.await())
                }
                if (gen != loadGeneration) return@launch
                graph.capabilities[server.id] = caps
                graph.printers[server.id] = list
                capabilities = caps
                printers = list
                forceMonochrome = mono
                serverLoaded = true
                b.connectionStatusText.setTextColor(ContextCompat.getColor(requireContext(), R.color.hero_text_secondary))
                b.connectionStatusText.text = getString(R.string.server_status_ready, server.name.ifBlank { server.url })
                b.uploadLimitText.text = getString(R.string.max_upload_hint, ErrorMessages.formatBytes(caps.maxUploadBytes))
                bindPrinters()
                revalidateStagedSizes()
                refreshQueueNames(api, gen)
                updateUiState()
                graph.events.selectServer(server.id)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (gen != loadGeneration || _binding == null) return@launch
                serverLoaded = false
                loadedServerKey = null
                printers = emptyList()
                currentPrinterName = null
                b.connectionStatusText.setTextColor(ContextCompat.getColor(requireContext(), R.color.hero_text_error))
                b.connectionStatusText.text = ErrorMessages.describe(requireContext(), e)
                printerSpinner.setItems(emptyList())
                paperSpinner.setItems(listOf(null to getString(R.string.paper_default)))
                renderPrinterChips(null)
                b.uploadLimitText.text = ""
                updateUiState()
            }
        }
    }

    private fun bindPrinters() {
        val labels = printers.map { printer ->
            printer.name to (printer.name + if (printer.isDefault) getString(R.string.default_printer_suffix) else "")
        }
        val previous = currentPrinterName?.takeIf { name -> printers.any { it.name == name } }
        val selected = previous ?: printers.firstOrNull { it.isDefault }?.name ?: printers.firstOrNull()?.name
        printerSpinner.setItems(labels, selected)
        if (selected == null) {
            currentPrinterName = null
            binding.printerStatusBadge.visibility = View.GONE
            renderPrinterChips(null)
            paperSpinner.setItems(listOf(null to getString(R.string.paper_default)), null)
            updateUiState()
            return
        }
        currentPrinterName = selected
        applyPrinterSelection(selected, loadSaved = true)
    }

    private fun currentPrinter(): Printer? = printers.firstOrNull { it.name == currentPrinterName }

    private fun applyPrinterSelection(name: String, loadSaved: Boolean) {
        val printer = printers.firstOrNull { it.name == name } ?: return
        currentPrinterName = name

        val paperItems = mutableListOf<Pair<String?, String>>(null to getString(R.string.paper_default))
        for (paper in printer.paperSizes) {
            paperItems.add(paper.name to paper.name)
        }
        paperSpinner.setItems(paperItems, null)

        if (printer.isOffline) {
            applyBadge(binding.printerStatusBadge, getString(R.string.printer_offline), R.color.status_error)
        } else if (printer.status.isBlank() || printer.status.equals("Ready", ignoreCase = true) || printer.status.equals("Idle", ignoreCase = true)) {
            applyBadge(binding.printerStatusBadge, getString(R.string.status_ready), R.color.status_success)
        } else {
            applyBadge(binding.printerStatusBadge, printer.status, R.color.status_warning)
        }
        renderPrinterChips(printer)

        if (loadSaved && binding.rememberCheckBox.isChecked) {
            val saved = activeServer?.let { graph.settings.loadOptions(it.id, name) }
            if (saved != null) {
                applyOptions(saved)
                return
            }
        }
        if (loadSaved) {
            applyOptions(SavedPrintOptions(remember = graph.settings.rememberSettings))
        } else {
            applyColorConstraint()
        }
    }

    private fun applyOptions(options: SavedPrintOptions) {
        suppressOptionEvents = true
        binding.copiesInput.setText(options.copies.coerceIn(1, 99).toString())
        applyPagesExpression(options.pages)
        paperSpinner.select(options.paper)
        orientationSpinner.select(options.orientation)
        duplexSpinner.select(options.duplex)
        userColorChoice = options.color
        binding.rememberCheckBox.isChecked = options.remember
        suppressOptionEvents = false
        applyColorConstraint()
    }

    private fun applyColorConstraint() {
        val printer = currentPrinter()
        val noColor = printer != null && !printer.supportsColor
        val disableColor = forceMonochrome || noColor
        binding.colorSpinner.isEnabled = !disableColor
        if (disableColor) {
            colorSpinner.select("mono")
            binding.forceMonoNote.visibility = View.VISIBLE
            binding.forceMonoNote.text = getString(
                if (forceMonochrome) R.string.force_mono_note else R.string.printer_no_color_note
            )
        } else {
            binding.forceMonoNote.visibility = View.GONE
            colorSpinner.select(if (userColorChoice in setOf("default", "color", "mono")) userColorChoice else "default")
        }
        val canDuplex = printer?.canDuplex == true
        binding.duplexSpinner.isEnabled = canDuplex
        if (!canDuplex) {
            duplexSpinner.select("default")
        } else if (duplexSpinner.selected() == null) {
            duplexSpinner.select("default")
        }
    }

    private fun resetOptions() {
        val server = activeServer
        val printer = currentPrinterName
        if (server != null && printer != null) {
            graph.settings.clearOptions(server.id, printer)
        }
        userColorChoice = "default"
        applyOptions(SavedPrintOptions(remember = binding.rememberCheckBox.isChecked))
        requireContext().toast(getString(R.string.settings_reset))
    }

    private fun collectOptions(): SavedPrintOptions {
        val copies = binding.copiesInput.text.toString().toIntOrNull()?.coerceIn(1, 99) ?: 1
        val color = if (currentPrinter()?.supportsColor == true) {
            userColorChoice.takeIf { it in setOf("default", "color", "mono") } ?: "default"
        } else {
            "default"
        }
        return SavedPrintOptions(
            copies = copies,
            pages = pagesExpressionForSave(),
            paper = paperSpinner.selected(),
            orientation = orientationSpinner.selected() ?: "auto",
            duplex = duplexSpinner.selected() ?: "default",
            color = color,
            remember = binding.rememberCheckBox.isChecked
        )
    }

    private fun saveCurrentOptionsFor(serverId: String, printerName: String?) {
        if (printerName == null) return
        if (!binding.rememberCheckBox.isChecked) return
        if (activeServer?.id == serverId) {
            graph.settings.saveOptions(serverId, printerName, collectOptions())
        }
    }

    private fun saveCurrentOptionsIfRemembered() {
        val server = activeServer ?: return
        val printer = currentPrinterName ?: return
        saveCurrentOptionsFor(server.id, printer)
    }

    private fun changeCopies(delta: Int) {
        val current = binding.copiesInput.text.toString().toIntOrNull() ?: 1
        val next = (current + delta).coerceIn(1, 99)
        binding.copiesInput.setText(next.toString())
        binding.copiesInput.error = null
    }

    private fun refreshPrintersClicked() {
        if (uploading || batchActive) return
        val server = activeServer
        if (server == null) {
            reloadServers()
            return
        }
        loadServer(server)
    }

    private fun renderPrinterChips(printer: Printer?) {
        val b = _binding ?: return
        b.printerChipsContainer.removeAllViews()
        if (printer == null) {
            b.printerChipsScroll.visibility = View.GONE
            return
        }
        val chips = mutableListOf<String>()
        chips.add(getString(if (printer.supportsColor) R.string.chip_color else R.string.chip_mono_only))
        chips.add(getString(if (printer.canDuplex) R.string.chip_duplex else R.string.chip_duplex_none))
        if (printer.paperSizes.isNotEmpty()) {
            chips.add(getString(R.string.chip_papers_count, printer.paperSizes.size))
        }
        val density = resources.displayMetrics.density
        val padH = (10 * density).toInt()
        val padV = (5 * density).toInt()
        for (text in chips) {
            val chip = TextView(requireContext())
            chip.text = text
            chip.setTextSize(android.util.TypedValue.COMPLEX_UNIT_SP, 11f)
            chip.setTextColor(ContextCompat.getColor(requireContext(), R.color.brand_on_container))
            chip.background = ContextCompat.getDrawable(requireContext(), R.drawable.bg_badge)
            chip.backgroundTintList = ColorStateList.valueOf(ContextCompat.getColor(requireContext(), R.color.brand_container))
            chip.setPadding(padH, padV, padH, padV)
            val params = LinearLayout.LayoutParams(
                LinearLayout.LayoutParams.WRAP_CONTENT,
                LinearLayout.LayoutParams.WRAP_CONTENT
            )
            params.marginEnd = (6 * density).toInt()
            b.printerChipsContainer.addView(chip, params)
        }
        b.printerChipsScroll.visibility = if (chips.isEmpty()) View.GONE else View.VISIBLE
    }

    // ---------------------------------------------------------------------
    // Files
    // ---------------------------------------------------------------------

    private fun addUris(uris: List<Uri>, mimeType: String?) {
        for (uri in uris) {
            addSingleUri(uri, mimeType)
        }
        updateUiState()
    }

    private fun addSingleUri(uri: Uri, mimeType: String?): Pair<StagedFile, Job> {
        val placeholder = graph.fileStager.createPlaceholderForUri(uri)
        stagedFiles.add(placeholder)
        renderStagedFiles()
        val resolvedMime = try {
            if (mimeType != null) mimeType else requireContext().contentResolver.getType(uri)
        } catch (_: Exception) {
            mimeType
        }
        val caps = activeServer?.takeIf { serverLoaded }?.let { graph.capabilitiesFor(it.id) } ?: capabilities
        val job = viewLifecycleOwner.lifecycleScope.launch(start = CoroutineStart.LAZY) {
            try {
                val result = graph.fileStager.stageUri(placeholder, uri, resolvedMime, caps)
                if (_binding != null && stagedFiles.contains(result)) {
                    renderStagedFiles()
                    updateUiState()
                } else {
                    graph.fileStager.cleanup(result)
                }
            } finally {
                stageJobs.remove(placeholder.id)
                if (!stagedFiles.contains(placeholder)) {
                    graph.fileStager.cleanup(placeholder)
                }
            }
        }
        stageJobs[placeholder.id] = job
        job.start()
        return placeholder to job
    }

    fun consumePendingShares() {
        val inputs = synchronized(graph.pendingShareUris) {
            val copy = graph.pendingShareUris.toList()
            graph.pendingShareUris.clear()
            copy
        }
        val sharedText = graph.pendingShareText
        graph.pendingShareText = null
        if (inputs.isEmpty() && sharedText == null) return
        val newJobs = mutableListOf<Job>()
        if (!sharedText.isNullOrEmpty()) {
            val placeholder = graph.fileStager.createPlaceholderForText()
            stagedFiles.add(placeholder)
            renderStagedFiles()
            val job = viewLifecycleOwner.lifecycleScope.launch(start = CoroutineStart.LAZY) {
                try {
                    val result = graph.fileStager.stageText(placeholder, sharedText)
                    if (_binding != null && stagedFiles.contains(result)) {
                        renderStagedFiles()
                        updateUiState()
                    }
                } finally {
                    stageJobs.remove(placeholder.id)
                    if (!stagedFiles.contains(placeholder)) graph.fileStager.cleanup(placeholder)
                }
            }
            stageJobs[placeholder.id] = job
            job.start()
            newJobs.add(job)
        }
        for (input in inputs) {
            newJobs.add(addSingleUri(input.uri, input.mimeType).second)
        }
        updateUiState()
        if (newJobs.isNotEmpty()) {
            viewLifecycleOwner.lifecycleScope.launch {
                newJobs.forEach { job ->
                    try { job.join() } catch (_: Exception) { }
                }
                if (_binding == null) return@launch
                val failed = stagedFiles.filter { it.status == StageStatus.ERROR }
                val hasReady = stagedFiles.any { it.status == StageStatus.READY || it.status == StageStatus.PREPARING }
                if (failed.isNotEmpty() && !hasReady) {
                    val office = failed.all { it.error == StageError.OFFICE }
                    requireContext().toast(getString(if (office) R.string.share_unsupported_office else R.string.share_unsupported_generic))
                }
            }
        }
    }

    private fun removeStaged(file: StagedFile) {
        stageJobs.remove(file.id)?.cancel()
        stagedFiles.remove(file)
        graph.fileStager.cleanup(file)
        renderStagedFiles()
        updateUiState()
    }

    private fun renderStagedFiles() {
        val b = _binding ?: return
        b.stagedFilesContainer.removeAllViews()
        val inflater = LayoutInflater.from(requireContext())
        for (file in stagedFiles.toList()) {
            val row = ItemStagedFileBinding.inflate(inflater, b.stagedFilesContainer, false)
            row.stagedFileName.text = file.originalName
            val (meta, iconTint, metaColor) = when (file.status) {
                StageStatus.PREPARING -> Triple(getString(R.string.file_preparing), R.color.brand_primary, R.color.on_surface_variant)
                StageStatus.READY -> Triple(
                    "${ErrorMessages.formatBytes(file.sizeBytes)} · ${pagesLabel(file.pageCount)} · ${getString(R.string.file_ready)}",
                    R.color.status_success,
                    R.color.on_surface_variant
                )
                StageStatus.ERROR -> Triple(errorMessageFor(file), R.color.status_error, R.color.status_error)
            }
            row.stagedFileMeta.text = meta
            row.stagedFileMeta.setTextColor(ContextCompat.getColor(requireContext(), metaColor))
            row.stagedFileIcon.setColorFilter(ContextCompat.getColor(requireContext(), iconTint))
            row.stagedFileRemoveButton.setOnClickListener { removeStaged(file) }
            val canPreview = file.status == StageStatus.READY && file.localFile != null
            row.stagedFilePreviewButton.visibility = if (canPreview) View.VISIBLE else View.GONE
            if (canPreview) {
                row.stagedFilePreviewButton.setOnClickListener { PreviewDialog.show(requireContext(), file) }
                row.root.setOnClickListener { PreviewDialog.show(requireContext(), file) }
            }
            b.stagedFilesContainer.addView(row.root)
        }
        b.filesPreviewHint.visibility = if (stagedFiles.any { it.status == StageStatus.READY }) View.VISIBLE else View.GONE
    }

    private fun pagesLabel(count: Int): String {
        if (count <= 0) return ""
        return if (count == 1) getString(R.string.file_page_one) else getString(R.string.file_pages, count)
    }

    private fun errorMessageFor(file: StagedFile): String = when (file.error) {
        StageError.OFFICE -> getString(R.string.share_unsupported_office)
        StageError.TOO_LARGE -> getString(R.string.file_too_large, ErrorMessages.formatBytes(file.errorLimitBytes))
        StageError.EMPTY -> getString(R.string.file_empty_error)
        StageError.COPY_FAILED -> getString(R.string.file_copy_failed)
        StageError.UNSUPPORTED, StageError.CONVERT_FAILED, null -> getString(R.string.share_unsupported_generic)
    }

    private fun revalidateStagedSizes() {
        val maxBytes = capabilities.maxUploadBytes
        var changed = false
        for (file in stagedFiles) {
            if (file.status == StageStatus.READY && file.sizeBytes > maxBytes) {
                file.status = StageStatus.ERROR
                file.error = StageError.TOO_LARGE
                file.errorLimitBytes = maxBytes
                changed = true
            }
        }
        if (changed) renderStagedFiles()
    }

    private fun updateDuplicateWarning() {
        val b = _binding ?: return
        val ready = stagedFiles.filter { it.status == StageStatus.READY }
        val inQueue = currentPrinterName?.let { printer ->
            val names = queuedNamesByPrinter[printer.lowercase()].orEmpty()
            ready.any { names.contains(it.preparedName.lowercase()) || names.contains(it.originalName.lowercase()) }
        } ?: false
        val inFiles = ready.groupBy { it.preparedName.lowercase() }.any { it.value.size > 1 }
        when {
            inQueue -> {
                b.duplicateWarningText.text = getString(R.string.duplicate_warning)
                b.duplicateWarningText.visibility = View.VISIBLE
            }
            inFiles -> {
                b.duplicateWarningText.text = getString(R.string.duplicate_in_files)
                b.duplicateWarningText.visibility = View.VISIBLE
            }
            else -> b.duplicateWarningText.visibility = View.GONE
        }
    }

    private fun maybeRefreshQueueNames() {
        val api = activeApi ?: return
        if (!serverLoaded) return
        if (SystemClock.elapsedRealtime() - lastQueueRefreshAt < 60_000L) return
        refreshQueueNames(api, loadGeneration)
    }

    private fun refreshQueueNames(api: PrintmanApi, gen: Int) {
        lastQueueRefreshAt = SystemClock.elapsedRealtime()
        viewLifecycleOwner.lifecycleScope.launch {
            try {
                val queues = api.getAllQueues(
                    useAllQueuesEndpoint = capabilities.feature("allQueues"),
                    knownPrinters = printers.map { it.name }
                )
                if (gen != loadGeneration || _binding == null) return@launch
                queuedNamesByPrinter.clear()
                for (queue in queues) {
                    val printerName = queue.printer ?: queue.jobs.firstOrNull()?.printerName ?: continue
                    val names = queue.jobs.map { it.documentName.lowercase() }.toMutableSet()
                    queuedNamesByPrinter[printerName.lowercase()] = names
                }
                updateDuplicateWarning()
            } catch (_: CancellationException) {
            } catch (_: Exception) {
                // Duplicate warning is best effort; ignore queue fetch failures here.
            }
        }
    }

    // ---------------------------------------------------------------------
    // Printing
    // ---------------------------------------------------------------------

    private fun startPrint() {
        val b = _binding ?: return
        if (uploading || batchActive) return
        val server = activeServer ?: return
        val api = activeApi ?: return
        if (!serverLoaded) {
            requireContext().toast(getString(R.string.server_unreachable_short))
            return
        }
        val printerName = currentPrinterName
        if (printerName == null) {
            requireContext().toast(getString(R.string.select_printer_first))
            return
        }
        if (stagedFiles.any { it.status == StageStatus.PREPARING }) {
            requireContext().toast(getString(R.string.processing_files))
            return
        }
        var readyFiles = stagedFiles.filter { it.status == StageStatus.READY && it.localFile != null }
        if (readyFiles.isEmpty()) {
            requireContext().toast(getString(R.string.choose_files_first))
            return
        }

        val copies = binding.copiesInput.text.toString().toIntOrNull()
        if (copies == null || copies !in 1..99) {
            binding.copiesInput.error = getString(R.string.copies_invalid)
            requireContext().toast(getString(R.string.copies_invalid))
            return
        }
        val pagesValue = binding.pagesValueInput.text.toString().trim()
        if (pagesMode == "range" || pagesMode == "single") {
            if (pagesValue.isBlank()) {
                binding.pagesValueInput.error = getString(R.string.pages_value_required)
                requireContext().toast(getString(R.string.pages_value_required))
                return
            }
            if (pagesMode == "single" && !pagesValue.matches(Regex("\\d+"))) {
                binding.pagesValueInput.error = getString(R.string.pages_single_invalid)
                requireContext().toast(getString(R.string.pages_single_invalid))
                return
            }
            if (!PageRangeValidator.isValid(pagesValue)) {
                binding.pagesValueInput.error = getString(R.string.pages_invalid)
                requireContext().toast(getString(R.string.pages_invalid))
                return
            }
        }
        if (pagesMode == "even" || pagesMode == "odd") {
            if (readyFiles.any { it.pageCount <= 0 }) {
                requireContext().toast(getString(R.string.pages_unknown_count))
                return
            }
            if (readyFiles.any { buildEvenOddPages(it.pageCount, pagesMode == "even").isEmpty() }) {
                requireContext().toast(getString(R.string.pages_none_match))
                return
            }
        }
        binding.pagesValueInput.error = null
        binding.copiesInput.error = null

        revalidateStagedSizes()
        if (stagedFiles.any { it.status == StageStatus.ERROR && it.error == StageError.TOO_LARGE }) {
            requireContext().toast(getString(R.string.file_too_large, ErrorMessages.formatBytes(capabilities.maxUploadBytes)))
            updateUiState()
            return
        }
        readyFiles = stagedFiles.filter { it.status == StageStatus.READY && it.localFile != null }
        if (readyFiles.isEmpty()) {
            requireContext().toast(getString(R.string.choose_files_first))
            return
        }

        if (binding.rememberCheckBox.isChecked) {
            graph.settings.rememberSettings = true
            saveCurrentOptionsFor(server.id, printerName)
        }
        val paper = paperSpinner.selected()
        val orientation = orientationSpinner.selected() ?: "auto"
        val duplex = duplexSpinner.selected() ?: "default"
        val color = if (binding.colorSpinner.isEnabled) {
            (colorSpinner.selected() ?: "default").also { userColorChoice = it }
        } else {
            "mono"
        }

        val caps = capabilities
        val filesToPrint = readyFiles.toList()
        uploading = true
        cancelRequested = false
        hideBatchCard()
        b.uploadProgressBar.progress = 0
        b.uploadProgressText.text = getString(R.string.upload_wait)
        updateUiState()

        viewLifecycleOwner.lifecycleScope.launch {
            try {
                val uploaded = mutableListOf<UploadResponse>()
                for ((index, file) in filesToPrint.withIndex()) {
                    val local = file.localFile ?: throw IllegalStateException("Missing file")
                    val fileNumber = index + 1
                    val response = api.uploadFile(local, file.preparedName, caps.maxUploadBytes) { sent, total ->
                        val percent = if (total > 0) ((sent * 100) / total).toInt().coerceIn(0, 100) else 0
                        binding.root.post {
                            val current = _binding ?: return@post
                            if (uploading) {
                                current.uploadProgressBar.progress = percent
                                current.uploadProgressText.text = getString(
                                    R.string.upload_progress, fileNumber, filesToPrint.size, percent
                                )
                            }
                        }
                    }
                    uploaded.add(response)
                }

                val items = uploaded.mapIndexed { index, up ->
                    PrintRequestItem(
                        fileId = up.fileId,
                        pages = pagesForFile(filesToPrint[index]),
                        copies = copies,
                        paperSize = paper,
                        orientation = orientation,
                        duplex = duplex,
                        color = color
                    )
                }
                val requestId = UUID.randomUUID().toString()
                val submission = submitWithOptionalRetry(api, printerName, items, requestId, caps)
                uploading = false
                if (_binding == null) return@launch
                b.uploadProgressContainer.visibility = View.GONE
                graph.log.add(
                    "queued",
                    "Sent ${filesToPrint.size} file(s) to '$printerName'.",
                    printerName,
                    server.id,
                    "app"
                )
                handleSubmission(submission, printerName, api, server, caps)
            } catch (e: CancellationException) {
                uploading = false
                throw e
            } catch (e: Exception) {
                uploading = false
                if (_binding == null) return@launch
                b.uploadProgressContainer.visibility = View.GONE
                val message = ErrorMessages.describe(requireContext(), e)
                requireContext().toast(message)
                graph.log.add("error", "Print request failed: $message", printerName, server.id, "app")
                updateUiState()
            }
        }
    }

    private suspend fun submitWithOptionalRetry(
        api: PrintmanApi,
        printerName: String,
        items: List<PrintRequestItem>,
        requestId: String,
        caps: Capabilities
    ): PrintSubmissionResponse {
        return try {
            api.submitPrint(printerName, items, requestId)
        } catch (e: ApiException) {
            if (caps.feature("requestIdempotency") && (e is ApiException.Unreachable || e is ApiException.Timeout)) {
                delay(700)
                api.submitPrint(printerName, items, requestId)
            } else {
                throw e
            }
        }
    }

    private fun handleSubmission(
        submission: PrintSubmissionResponse,
        printerName: String,
        api: PrintmanApi,
        server: ServerConfig,
        caps: Capabilities
    ) {
        updateUiState()
        refreshQueueNames(api, loadGeneration)
        if (submission.batchId.isNullOrBlank()) {
            val message = getString(R.string.legacy_queued)
            val b = _binding ?: return
            batchActive = false
            lastBatchId = null
            lastBatchPrinter = null
            cancelRequested = false
            b.batchCard.visibility = View.VISIBLE
            b.cancelBatchButton.visibility = View.GONE
            b.batchProgressBar.isIndeterminate = false
            b.batchProgressBar.progress = 100
            b.batchMessageText.setTextColor(ContextCompat.getColor(requireContext(), R.color.status_success))
            b.batchMessageText.text = message
            requireContext().toast(message)
            clearStagedAfterSuccess()
            updateUiState()
            return
        }
        followBatch(submission.batchId, printerName, api, server, caps)
    }

    private fun followBatch(
        batchId: String,
        printerName: String,
        api: PrintmanApi,
        server: ServerConfig,
        caps: Capabilities
    ) {
        val b = _binding ?: return
        batchActive = true
        cancelRequested = false
        lastBatchId = batchId
        lastBatchPrinter = printerName
        b.batchCard.visibility = View.VISIBLE
        b.batchProgressBar.isIndeterminate = true
        b.batchMessageText.setTextColor(ContextCompat.getColor(requireContext(), R.color.on_surface))
        b.batchMessageText.text = getString(R.string.print_starting)
        b.cancelBatchButton.visibility = View.VISIBLE
        b.cancelBatchButton.isEnabled = true
        updateUiState()

        batchJob?.cancel()
        batchJob = viewLifecycleOwner.lifecycleScope.launch {
            var consecutiveErrors = 0
            try {
                while (isActive) {
                    val status: BatchStatus? = try {
                        api.getBatchStatus(batchId)
                    } catch (e: CancellationException) {
                        throw e
                    } catch (e: Exception) {
                        consecutiveErrors++
                        if (consecutiveErrors >= 5) throw e
                        delay(900L * consecutiveErrors)
                        continue
                    }
                    consecutiveErrors = 0
                    if (_binding == null) return@launch
                    if (status == null) {
                        onBatchTerminal("failed", getString(R.string.print_failed), printerName, server, api, caps, batchId)
                        return@launch
                    }
                    if (status.isTerminal) {
                        val errorSuffix = status.message?.takeIf { it.isNotBlank() }?.let { " ($it)" } ?: ""
                        when (status.state) {
                            "completed" -> onBatchTerminal("completed", getString(R.string.print_success), printerName, server, api, caps, batchId)
                            "canceled" -> onBatchTerminal("canceled", getString(R.string.print_canceled), printerName, server, api, caps, batchId)
                            else -> onBatchTerminal("failed", getString(R.string.print_failed) + errorSuffix, printerName, server, api, caps, batchId)
                        }
                        return@launch
                    }
                    updateBatchUi(status)
                    delay(1200)
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (_binding != null) {
                    val msg = getString(R.string.print_failed) + ": " + ErrorMessages.describe(requireContext(), e)
                    onBatchTerminal("failed", msg, printerName, server, api, caps, batchId)
                }
            }
        }
    }

    private fun updateBatchUi(status: BatchStatus) {
        val b = _binding ?: return
        val stateText = when (status.state) {
            "pending" -> getString(R.string.batch_state_pending)
            "processing" -> getString(R.string.batch_state_processing)
            else -> status.message ?: status.state
        }
        val suffix = status.message?.takeIf { it.isNotBlank() && !stateText.contains(it) }?.let { "\n$it" } ?: ""
        b.batchMessageText.text = stateText + suffix
        if (cancelRequested) {
            b.batchMessageText.text = getString(R.string.batch_canceling)
        }
        b.batchProgressBar.isIndeterminate = true
    }

    private fun onBatchTerminal(
        state: String,
        message: String,
        printerName: String,
        server: ServerConfig,
        api: PrintmanApi,
        caps: Capabilities,
        batchId: String
    ) {
        batchActive = false
        cancelRequested = false
        val b = _binding ?: return
        b.batchCard.visibility = View.VISIBLE
        b.cancelBatchButton.visibility = View.GONE
        b.batchProgressBar.isIndeterminate = false
        when (state) {
            "completed" -> {
                b.batchProgressBar.progress = 100
                b.batchMessageText.setTextColor(ContextCompat.getColor(requireContext(), R.color.status_success))
                b.batchMessageText.text = message
                graph.log.add("completed", "Print job completed on '$printerName'.", printerName, server.id, "app")
                requireContext().toast(message)
                clearStagedAfterSuccess()
            }
            "canceled" -> {
                b.batchProgressBar.progress = 0
                b.batchMessageText.setTextColor(ContextCompat.getColor(requireContext(), R.color.status_warning))
                b.batchMessageText.text = message
                graph.log.add("canceled", "Print job canceled on '$printerName'.", printerName, server.id, "app")
                requireContext().toast(message)
            }
            else -> {
                b.batchProgressBar.progress = 0
                b.batchMessageText.setTextColor(ContextCompat.getColor(requireContext(), R.color.status_error))
                b.batchMessageText.text = message
                graph.log.add("error", message, printerName, server.id, "app")
                requireContext().toast(message)
            }
        }
        updateUiState()
        refreshQueueNames(api, loadGeneration)
    }

    private fun clearStagedAfterSuccess() {
        for (file in stagedFiles) {
            stageJobs.remove(file.id)?.cancel()
            graph.fileStager.cleanup(file)
        }
        stagedFiles.clear()
        renderStagedFiles()
    }

    private fun cancelActiveBatch() {
        val batchId = lastBatchId ?: return
        val printerName = lastBatchPrinter ?: return
        val api = activeApi ?: return
        if (!batchActive || cancelRequested) return
        cancelRequested = true
        val b = _binding ?: return
        b.cancelBatchButton.isEnabled = false
        b.batchMessageText.text = getString(R.string.batch_canceling)
        viewLifecycleOwner.lifecycleScope.launch {
            try {
                api.cancelJob(printerName, batchId)
                requireContext().toast(getString(R.string.job_canceled))
                graph.log.add("cancel_requested", "Cancellation requested for '$printerName'.", printerName, activeServer?.id, "app")
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                cancelRequested = false
                if (_binding == null) return@launch
                b.cancelBatchButton.isEnabled = true
                requireContext().toast(getString(R.string.job_cancel_failed))
            }
        }
    }

    private fun hideBatchCard() {
        val b = _binding ?: return
        b.batchCard.visibility = View.GONE
        b.cancelBatchButton.visibility = View.GONE
        b.batchProgressBar.isIndeterminate = true
        lastBatchId = null
        lastBatchPrinter = null
        cancelRequested = false
    }

    private fun updateUiState() {
        val b = _binding ?: return
        val noServers = servers.isEmpty()
        b.serverCard.visibility = if (noServers) View.GONE else View.VISIBLE
        b.noServerCard.visibility = if (noServers) View.VISIBLE else View.GONE
        b.printContent.visibility = if (noServers) View.GONE else View.VISIBLE
        b.headerAddServerButton.visibility = if (noServers) View.GONE else View.VISIBLE
        b.printRefreshButton.isEnabled = !uploading && !batchActive
        b.printRefreshButton.alpha = if (uploading || batchActive) 0.4f else 1f
        b.filesCountText.text = resources.getQuantityString(R.plurals.files_count, stagedFiles.size, stagedFiles.size)
        b.filesEmptyText.visibility = if (stagedFiles.isEmpty()) View.VISIBLE else View.GONE
        b.filesPreparingText.visibility = if (stagedFiles.any { it.status == StageStatus.PREPARING }) View.VISIBLE else View.GONE
        b.chooseFilesButton.isEnabled = !uploading && !batchActive
        b.resetButton.isEnabled = !uploading
        b.printButton.isEnabled = !uploading && !batchActive && serverLoaded && printers.isNotEmpty() &&
            stagedFiles.any { it.status == StageStatus.READY } && stagedFiles.none { it.status == StageStatus.PREPARING }
        b.uploadProgressContainer.visibility = if (uploading) View.VISIBLE else View.GONE
        updateDuplicateWarning()
    }
}
