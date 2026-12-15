package com.eslamx7.printman.mobile

import android.content.res.ColorStateList
import android.os.Bundle
import android.view.View
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.lifecycle.lifecycleScope
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.data.ServerTestInfo
import com.eslamx7.printman.mobile.databinding.ActivityServerEditBinding
import com.eslamx7.printman.mobile.net.ApiException
import com.eslamx7.printman.mobile.net.PrintmanApi
import com.eslamx7.printman.mobile.print.PrintmanPrintService
import com.eslamx7.printman.mobile.ui.applyEdgeToEdge
import com.eslamx7.printman.mobile.ui.toast
import com.eslamx7.printman.mobile.util.PairUrlParser
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import com.journeyapps.barcodescanner.ScanContract
import com.journeyapps.barcodescanner.ScanOptions
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

class ServerEditActivity : AppCompatActivity() {

    private lateinit var binding: ActivityServerEditBinding
    private lateinit var graph: AppGraph
    private var editingId: String? = null
    private var testing = false
    private var testJob: Job? = null
    private var lastTestedKey: String? = null
    private var lastTestInfo: ServerTestInfo? = null

    private data class Inputs(val url: String, val pin: String, val name: String)

    private val scanLauncher = registerForActivityResult(ScanContract()) { result ->
        val contents = result.contents
        if (!contents.isNullOrBlank()) {
            applyScannedText(contents)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityServerEditBinding.inflate(layoutInflater)
        setContentView(binding.root)
        applyEdgeToEdge(binding.root)
        graph = (application as PrintmanApp).graph
        editingId = intent.getStringExtra(EXTRA_SERVER_ID)

        val existing = editingId?.let { graph.servers.getById(it) }
        if (existing != null) {
            binding.serverEditTitle.setText(R.string.edit_server_title)
            binding.serverNameInput.setText(existing.name)
            binding.serverUrlInput.setText(existing.url)
            binding.serverPinInput.setText(existing.pin)
            binding.serverDefaultCheckBox.isChecked = existing.isDefault
        } else {
            binding.serverEditTitle.setText(R.string.add_server_title)
            binding.serverDefaultCheckBox.isChecked = graph.servers.all().isEmpty()
        }

        binding.scanQrButton.setOnClickListener { launchQrScan() }
        binding.testConnectionButton.setOnClickListener { testConnectionClicked() }
        binding.saveServerButton.setOnClickListener { saveClicked() }
    }

    override fun onDestroy() {
        testJob?.cancel()
        super.onDestroy()
    }

    private fun launchQrScan() {
        try {
            val options = ScanOptions()
                .setPrompt(getString(R.string.scan_qr))
                .setBeepEnabled(false)
                .setOrientationLocked(false)
            scanLauncher.launch(options)
        } catch (_: Exception) {
            showStatus(getString(R.string.qr_scan_error), isError = true)
        }
    }

    private fun applyScannedText(contents: String) {
        when (val parsed = PairUrlParser.parse(contents)) {
            is PairUrlParser.Result.Success -> {
                binding.serverUrlInput.setText(parsed.parsed.url)
                if (!parsed.parsed.pin.isNullOrBlank()) {
                    binding.serverPinInput.setText(parsed.parsed.pin)
                }
                if (binding.serverNameInput.text.isNullOrBlank()) {
                    binding.serverNameInput.setText(parsed.parsed.url.substringAfter("://").substringBefore(":"))
                }
                clearStatus()
            }
            is PairUrlParser.Result.Failure -> {
                val message = if (parsed.reason == PairUrlParser.Reason.INVALID_PIN) {
                    getString(R.string.error_pin_format)
                } else {
                    getString(R.string.qr_scan_error)
                }
                showStatus(message, isError = true)
            }
        }
    }

    private fun validateInputs(): Inputs? {
        val rawUrl = binding.serverUrlInput.text?.toString()?.trim().orEmpty()
        val parsed = when (val result = PairUrlParser.parse(rawUrl)) {
            is PairUrlParser.Result.Success -> result.parsed
            is PairUrlParser.Result.Failure -> {
                val message = if (result.reason == PairUrlParser.Reason.INVALID_PIN) {
                    getString(R.string.error_pin_format)
                } else {
                    getString(R.string.error_invalid_url)
                }
                showStatus(message, isError = true)
                return null
            }
        }
        val typedPin = binding.serverPinInput.text?.toString()?.trim().orEmpty()
        val pin = typedPin.ifEmpty { parsed.pin.orEmpty() }
        if (pin.isNotEmpty() && !PairUrlParser.isValidPin(pin)) {
            showStatus(getString(R.string.error_pin_format), isError = true)
            return null
        }
        val name = binding.serverNameInput.text?.toString()?.trim().orEmpty()
        return Inputs(parsed.url, pin, name)
    }

    private fun testConnectionClicked() {
        if (testing) return
        val inputs = validateInputs() ?: return
        runTest(inputs)
    }

    private fun runTest(inputs: Inputs, onFinished: ((Result<ServerTestInfo>) -> Unit)? = null) {
        testing = true
        setButtonsEnabled(false)
        showStatus(getString(R.string.server_testing), isError = false)
        testJob?.cancel()
        testJob = lifecycleScope.launch {
            val candidate = ServerConfig(id = "test", name = inputs.name.ifBlank { "Printman" }, url = inputs.url, pin = inputs.pin, isDefault = false)
            val result: Result<ServerTestInfo> = try {
                Result.success(PrintmanApi(candidate).testConnection())
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Result.failure(e)
            }
            testing = false
            if (isFinishing || isDestroyed) return@launch
            setButtonsEnabled(true)
            result.onSuccess { info ->
                lastTestedKey = "${inputs.url}|${inputs.pin}"
                lastTestInfo = info
                onCreateTestSuccess(info, inputs)
            }
            result.onFailure { error ->
                showStatus(ErrorMessages.describe(this@ServerEditActivity, error), isError = true)
            }
            onFinished?.invoke(result)
        }
    }

    private fun onCreateTestSuccess(info: ServerTestInfo, inputs: Inputs) {
        val version = if (info.capabilities.extendedApi) info.serverVersion else "Printman"
        showStatus(getString(R.string.server_ok, version, info.printerCount), isError = false)
    }

    private fun saveClicked() {
        if (testing) return
        val inputs = validateInputs() ?: return
        val key = "${inputs.url}|${inputs.pin}"
        if (lastTestedKey == key && lastTestInfo != null) {
            persist(inputs)
            return
        }
        runTest(inputs) { result ->
            result.onSuccess {
                persist(inputs)
            }
            result.onFailure { error ->
                if (error is ApiException.Unauthorized || error is ApiException.PinRequired || error is ApiException.InvalidPinFormat) {
                    // Wrong or missing PIN: keep the form open.
                    return@onFailure
                }
                val message = ErrorMessages.describe(this, error)
                MaterialAlertDialogBuilder(this)
                    .setTitle(R.string.save_anyway_title)
                    .setMessage(getString(R.string.save_anyway_message, message))
                    .setNegativeButton(R.string.cancel, null)
                    .setPositiveButton(R.string.save_server) { _, _ -> persist(inputs) }
                    .show()
            }
        }
    }

    private fun persist(inputs: Inputs) {
        val existing = editingId?.let { graph.servers.getById(it) }
        val duplicate = graph.servers.findByUrl(inputs.url)
        val id = existing?.id ?: duplicate?.id ?: graph.servers.newId()
        val host = inputs.url.substringAfter("://").substringBefore("/").substringBefore(":")
        val baseName = when {
            inputs.name.isNotBlank() -> inputs.name
            existing != null && existing.name.isNotBlank() -> existing.name
            duplicate != null && duplicate.name.isNotBlank() -> duplicate.name
            else -> host.ifBlank { getString(R.string.server_name_optional) }
        }
        val server = ServerConfig(
            id = id,
            name = baseName,
            url = inputs.url,
            pin = inputs.pin,
            isDefault = binding.serverDefaultCheckBox.isChecked,
            addedAt = existing?.addedAt ?: duplicate?.addedAt ?: System.currentTimeMillis()
        )
        val makeDefault = binding.serverDefaultCheckBox.isChecked || existing?.isDefault == true && graph.servers.all().none { it.isDefault && it.id != id }
        graph.servers.save(server, makeDefault)
        graph.clearServerCache(id)
        PrintmanPrintService.refreshDiscoveryNow()
        graph.log.add("info", "Server saved: $baseName (${inputs.url})", null, id, "app")
        if (editingId != null && editingId != id) {
            graph.servers.delete(editingId!!)
            graph.clearServerCache(editingId!!)
        }
        if (makeDefault) {
            graph.events.selectServer(id)
        }
        toast(getString(R.string.saved_server))
        setResult(RESULT_OK)
        finish()
    }

    private fun setButtonsEnabled(enabled: Boolean) {
        binding.testConnectionButton.isEnabled = enabled
        binding.saveServerButton.isEnabled = enabled
        binding.scanQrButton.isEnabled = enabled
    }

    private fun showStatus(message: String, isError: Boolean) {
        binding.serverEditStatusText.visibility = View.VISIBLE
        binding.serverEditStatusText.text = message
        val bgRes = if (isError) R.color.alert_error_bg else R.color.alert_success_bg
        val fgRes = if (isError) R.color.alert_error_fg else R.color.alert_success_fg
        binding.serverEditStatusText.backgroundTintList =
            ColorStateList.valueOf(ContextCompat.getColor(this, bgRes))
        binding.serverEditStatusText.setTextColor(ContextCompat.getColor(this, fgRes))
    }

    private fun clearStatus() {
        binding.serverEditStatusText.visibility = View.GONE
        binding.serverEditStatusText.text = ""
    }

    companion object {
        const val EXTRA_SERVER_ID = "server_id"
    }
}
