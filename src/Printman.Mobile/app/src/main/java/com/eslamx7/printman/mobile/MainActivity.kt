package com.eslamx7.printman.mobile

import android.content.ContentResolver
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.os.Bundle
import androidx.appcompat.app.AppCompatActivity
import androidx.fragment.app.Fragment
import com.eslamx7.printman.mobile.databinding.ActivityMainBinding
import com.eslamx7.printman.mobile.ui.ActivityFragment
import com.eslamx7.printman.mobile.ui.PrintFragment
import com.eslamx7.printman.mobile.ui.QueueFragment
import com.eslamx7.printman.mobile.ui.SettingsFragment
import com.eslamx7.printman.mobile.ui.applyEdgeToEdge

class MainActivity : AppCompatActivity() {

    private lateinit var binding: ActivityMainBinding
    private lateinit var graph: AppGraph
    private var currentTab = R.id.nav_print

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)
        applyEdgeToEdge(binding.root, binding.bottomNav)
        graph = (application as PrintmanApp).graph

        val startTab = savedInstanceState?.getInt(KEY_TAB, R.id.nav_print) ?: R.id.nav_print
        currentTab = startTab
        // Select the initial item before attaching the listener, so the first tab is added once.
        binding.bottomNav.selectedItemId = startTab
        binding.bottomNav.setOnItemSelectedListener { item ->
            showTab(item.itemId)
            true
        }
        showTab(startTab)

        if (savedInstanceState == null) {
            handleShareIntent(intent)
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        if (handleShareIntent(intent)) {
            binding.bottomNav.selectedItemId = R.id.nav_print
            if (currentTab == R.id.nav_print) {
                (supportFragmentManager.findFragmentByTag(R.id.nav_print.toString()) as? PrintFragment)?.consumePendingShares()
            }
        }
    }

    override fun onStart() {
        super.onStart()
        graph.events.setActive(true)
    }

    override fun onStop() {
        graph.events.setActive(false)
        super.onStop()
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        outState.putInt(KEY_TAB, currentTab)
    }

    private fun showTab(tabId: Int) {
        val tag = tabId.toString()
        val fm = supportFragmentManager
        val transaction = fm.beginTransaction()
        for (fragment in fm.fragments) {
            if (fragment.tag != tag && !fragment.isHidden) {
                transaction.hide(fragment)
            }
        }
        val existing = fm.findFragmentByTag(tag)
        if (existing == null) {
            transaction.add(R.id.fragmentContainer, createFragment(tabId), tag)
        } else {
            // Remove duplicates left by an older build that committed the same tab twice.
            for (fragment in fm.fragments.toList()) {
                if (fragment.tag == tag && fragment !== existing) transaction.remove(fragment)
            }
            transaction.show(existing)
        }
        transaction.commitNow()
        currentTab = tabId
    }

    private fun createFragment(tabId: Int): Fragment = when (tabId) {
        R.id.nav_queue -> QueueFragment()
        R.id.nav_activity -> ActivityFragment()
        R.id.nav_settings -> SettingsFragment()
        else -> PrintFragment()
    }

    /** Returns true when the intent contained shared content. */
    private fun handleShareIntent(intent: Intent?): Boolean {
        if (intent == null) return false
        when (intent.action) {
            Intent.ACTION_SEND -> {
                val uri = streamUri(intent)
                if (uri != null) {
                    graph.pendingShareUris.add(
                        AppGraph.SharedInput(uri, intent.type?.takeIf { it != "*/*" } ?: typeOf(uri))
                    )
                    return true
                }
                val text = intent.getStringExtra(Intent.EXTRA_TEXT)?.trim()
                if (!text.isNullOrEmpty()) {
                    graph.pendingShareText = text
                    return true
                }
            }
            Intent.ACTION_SEND_MULTIPLE -> {
                val uris = streamUris(intent)
                if (uris.isNotEmpty()) {
                    for (uri in uris) {
                        graph.pendingShareUris.add(
                            AppGraph.SharedInput(uri, intent.type?.takeIf { it != "*/*" } ?: typeOf(uri))
                        )
                    }
                    return true
                }
            }
        }
        return false
    }

    private fun typeOf(uri: Uri): String? = try {
        contentResolver.getType(uri)
    } catch (_: Exception) {
        null
    }

    /** Only content:// URIs are accepted from share intents, so other apps cannot pass file:// paths. */
    private fun isShareableUri(uri: Uri?): Boolean = uri != null && uri.scheme == ContentResolver.SCHEME_CONTENT

    @Suppress("DEPRECATION")
    private fun streamUri(intent: Intent): Uri? {
        val uri = if (Build.VERSION.SDK_INT >= 33) {
            intent.getParcelableExtra(Intent.EXTRA_STREAM, Uri::class.java)
        } else {
            intent.getParcelableExtra(Intent.EXTRA_STREAM)
        }
        return uri?.takeIf { isShareableUri(it) }
    }

    @Suppress("DEPRECATION")
    private fun streamUris(intent: Intent): List<Uri> {
        val result = LinkedHashSet<Uri>()
        if (Build.VERSION.SDK_INT >= 33) {
            intent.getParcelableArrayListExtra(Intent.EXTRA_STREAM, Uri::class.java)?.let { uris ->
                uris.filterTo(result) { isShareableUri(it) }
            }
        } else {
            intent.getParcelableArrayListExtra<Uri>(Intent.EXTRA_STREAM)?.let { uris ->
                uris.filterTo(result) { isShareableUri(it) }
            }
        }
        val clip = intent.clipData
        if (clip != null) {
            for (i in 0 until clip.itemCount) {
                val uri = clip.getItemAt(i).uri
                if (isShareableUri(uri)) uri?.let { result.add(it) }
            }
        }
        return result.toList()
    }

    companion object {
        private const val KEY_TAB = "tab"
    }
}
