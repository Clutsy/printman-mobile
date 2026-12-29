package com.eslamx7.printman.mobile.ui

import android.content.ActivityNotFoundException
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.provider.Settings
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.fragment.app.Fragment
import androidx.lifecycle.lifecycleScope
import com.eslamx7.printman.mobile.AppGraph
import com.eslamx7.printman.mobile.BuildConfig
import com.eslamx7.printman.mobile.PrintmanApp
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.ServerEditActivity
import com.eslamx7.printman.mobile.data.ErrorMessages
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.databinding.FragmentSettingsBinding
import com.eslamx7.printman.mobile.databinding.ItemServerSettingsBinding
import com.eslamx7.printman.mobile.net.PrintmanApi
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.launch

class SettingsFragment : Fragment() {

    private var _binding: FragmentSettingsBinding? = null
    private val binding get() = _binding!!

    private lateinit var graph: AppGraph
    private lateinit var themeSpinner: SpinnerHelper<String>
    private lateinit var languageSpinner: SpinnerHelper<String>
    private lateinit var app: PrintmanApp

    private val editServerLauncher = registerForActivityResult(ActivityResultContracts.StartActivityForResult()) {
        refreshServers()
        updateDiagnosticsInfo()
    }

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        _binding = FragmentSettingsBinding.inflate(inflater, container, false)
        return binding.root
    }

    override fun onViewCreated(view: View, savedInstanceState: Bundle?) {
        super.onViewCreated(view, savedInstanceState)
        app = requireActivity().application as PrintmanApp
        graph = app.graph

        themeSpinner = SpinnerHelper(binding.themeSpinner, requireContext())
        languageSpinner = SpinnerHelper(binding.languageSpinner, requireContext())
        themeSpinner.setItems(
            listOf(
                "system" to getString(R.string.theme_system),
                "light" to getString(R.string.theme_light),
                "dark" to getString(R.string.theme_dark)
            ),
            graph.settings.themeMode
        )
        languageSpinner.setItems(
            listOf(
                "system" to getString(R.string.language_system),
                "en" to getString(R.string.language_english),
                "it" to getString(R.string.language_italian),
                "es" to getString(R.string.language_spanish),
                "fr" to getString(R.string.language_french),
                "de" to getString(R.string.language_german),
                "pt" to getString(R.string.language_portuguese)
            ),
            graph.settings.languageTag
        )
        themeSpinner.onSelected = { mode ->
            if (mode != graph.settings.themeMode) {
                graph.settings.themeMode = mode
                app.applyTheme(mode)
            }
        }
        languageSpinner.onSelected = { tag ->
            if (tag != graph.settings.languageTag) {
                graph.settings.languageTag = tag
                app.applyLanguage(tag)
            }
        }

        binding.settingsAddServerButton.setOnClickListener { launchServerEdit(null) }
        binding.openPrintSettingsButton.setOnClickListener { openAndroidPrintSettings() }
        binding.testConnectionButton.setOnClickListener { runDiagnostics() }
        binding.aboutVersionText.text = getString(R.string.about_version, BuildConfig.VERSION_NAME)
        binding.creditMobileLink.setOnClickListener {
            requireContext().openUrl("https://github.com/Clutsy/printman-mobile")
        }
        binding.creditUpstreamLink.setOnClickListener {
            requireContext().openUrl("https://github.com/EslaMx7/printman")
        }
        updatePrintServiceStatus()
        updateDiagnosticsInfo()
    }

    override fun onResume() {
        super.onResume()
        refreshServers()
        updatePrintServiceStatus()
        updateDiagnosticsInfo()
    }

    override fun onHiddenChanged(hidden: Boolean) {
        super.onHiddenChanged(hidden)
        if (!hidden) {
            refreshServers()
            updatePrintServiceStatus()
            updateDiagnosticsInfo()
        }
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }

    private fun launchServerEdit(serverId: String?) {
        val intent = Intent(requireContext(), ServerEditActivity::class.java)
        if (serverId != null) intent.putExtra(ServerEditActivity.EXTRA_SERVER_ID, serverId)
        editServerLauncher.launch(intent)
    }

    private fun refreshServers() {
        val b = _binding ?: return
        b.serversContainer.removeAllViews()
        val servers = graph.servers.all()
        if (servers.isEmpty()) {
            val empty = TextView(requireContext())
            empty.text = getString(R.string.servers_empty)
            empty.setTextAppearance(R.style.TextAppearance_Printman_Muted)
            empty.setPadding(0, dp(8), 0, dp(8))
            b.serversContainer.addView(empty)
            return
        }
        val inflater = LayoutInflater.from(requireContext())
        for (server in servers) {
            val row = ItemServerSettingsBinding.inflate(inflater, b.serversContainer, false)
            row.serverNameText.text = server.name.ifBlank { server.url }
            row.serverUrlText.text = server.url
            row.serverDefaultRadio.isChecked = server.isDefault
            row.serverDefaultBadge.visibility = if (server.isDefault) View.VISIBLE else View.GONE
            row.serverDefaultRadio.setOnClickListener { setDefault(server) }
            row.root.setOnClickListener { setDefault(server) }
            row.editServerButton.setOnClickListener { launchServerEdit(server.id) }
            row.deleteServerButton.setOnClickListener { confirmDelete(server) }
            b.serversContainer.addView(row.root)
        }
    }

    private fun setDefault(server: ServerConfig) {
        if (server.isDefault) return
        graph.servers.setDefault(server.id)
        graph.events.selectServer(server.id)
        refreshServers()
        updateDiagnosticsInfo()
    }

    private fun confirmDelete(server: ServerConfig) {
        MaterialAlertDialogBuilder(requireContext())
            .setTitle(R.string.delete_server)
            .setMessage(getString(R.string.delete_server_confirm, server.name.ifBlank { server.url }))
            .setNegativeButton(R.string.cancel, null)
            .setPositiveButton(R.string.delete) { _, _ ->
                graph.servers.delete(server.id)
                graph.clearServerCache(server.id)
                graph.log.add("info", "Server removed: ${server.name.ifBlank { server.url }}", null, server.id, "app")
                val nextDefault = graph.servers.defaultServer()
                graph.events.selectServer(nextDefault?.id)
                refreshServers()
                updateDiagnosticsInfo()
            }
            .show()
    }

    private fun isPrintServiceEnabled(): Boolean {
        return try {
            val value = Settings.Secure.getString(requireContext().contentResolver, "enabled_print_services")
            value != null && value.contains("PrintmanPrintService")
        } catch (_: Exception) {
            false
        }
    }

    private fun updatePrintServiceStatus() {
        val b = _binding ?: return
        val enabled = isPrintServiceEnabled()
        val label = getString(if (enabled) R.string.service_enabled_yes else R.string.service_enabled_no)
        b.printServiceStatusText.text = getString(R.string.print_service_status, label)
    }

    private fun openAndroidPrintSettings() {
        try {
            startActivity(Intent(Settings.ACTION_PRINT_SETTINGS))
        } catch (_: ActivityNotFoundException) {
            try {
                startActivity(Intent(Settings.ACTION_SETTINGS))
            } catch (_: Exception) {
                requireContext().toast(getString(R.string.error_generic, "settings"))
            }
        }
    }

    private fun updateDiagnosticsInfo() {
        val b = _binding ?: return
        val server = graph.servers.defaultServer()
        if (server == null) {
            b.diagnosticsServerText.text = getString(R.string.diagnostics_none)
            b.testConnectionButton.isEnabled = false
            b.diagnosticsResultText.text = ""
        } else {
            b.diagnosticsServerText.text = "${server.name.ifBlank { server.url }}\n" + getString(R.string.diagnostics_url, server.url)
            b.testConnectionButton.isEnabled = true
        }
    }

    private fun runDiagnostics() {
        val b = _binding ?: return
        val server = graph.servers.defaultServer() ?: return
        val api = graph.apiFor(server)
        b.testConnectionButton.isEnabled = false
        b.diagnosticsResultText.text = getString(R.string.diagnostics_testing)
        viewLifecycleOwner.lifecycleScope.launch {
            try {
                val info = api.testConnection()
                if (_binding == null) return@launch
                graph.capabilities[server.id] = info.capabilities
                val versionPart = buildString {
                    append(server.name.ifBlank { server.url })
                    append(" (")
                    append(info.serverVersion)
                    if (info.platform != "unknown" && info.platform.isNotBlank()) append(" · ${info.platform}")
                    append(")")
                }
                val text = buildString {
                    append(getString(R.string.diagnostics_ok, versionPart))
                    append("\n")
                    append(getString(R.string.diagnostics_url, server.url))
                    append("\n")
                    append(getString(R.string.diagnostics_printers, info.printerCount))
                    append("\n")
                    append(
                        getString(
                            R.string.diagnostics_capabilities,
                            getString(if (info.capabilities.extendedApi) R.string.diagnostics_yes else R.string.diagnostics_no)
                        )
                    )
                }
                b.diagnosticsResultText.text = text
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                if (_binding == null) return@launch
                b.diagnosticsResultText.text = ErrorMessages.describe(requireContext(), e)
            } finally {
                if (_binding != null) b.testConnectionButton.isEnabled = true
            }
        }
    }

    private fun dp(value: Int): Int = (value * resources.displayMetrics.density).toInt()
}
