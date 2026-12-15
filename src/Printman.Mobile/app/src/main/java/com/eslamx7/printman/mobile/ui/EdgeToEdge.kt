package com.eslamx7.printman.mobile.ui

import android.app.Activity
import android.content.res.Configuration
import android.graphics.Color
import android.os.Build
import android.view.View
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.updatePadding

/**
 * Draws the app behind the system bars and pads the root view with the system bar,
 * display cutout and keyboard insets. This prevents overlapping content on Android 15+
 * where edge-to-edge is enforced for apps targeting API 35 and newer.
 *
 * When [bottomInsetTarget] is set, the navigation bar inset is applied as bottom
 * padding on that view instead of on the root. The view's background then fills the
 * system navigation area, so the bottom bar does not look raised above it.
 */
fun Activity.applyEdgeToEdge(root: View, bottomInsetTarget: View? = null) {
    WindowCompat.setDecorFitsSystemWindows(window, false)
    @Suppress("DEPRECATION")
    window.statusBarColor = Color.TRANSPARENT
    @Suppress("DEPRECATION")
    window.navigationBarColor = Color.TRANSPARENT
    if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
        window.isStatusBarContrastEnforced = false
        window.isNavigationBarContrastEnforced = false
    }

    val night = (resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK) ==
        Configuration.UI_MODE_NIGHT_YES
    val controller = WindowCompat.getInsetsController(window, root)
    controller.isAppearanceLightStatusBars = !night
    controller.isAppearanceLightNavigationBars = !night

    val baseLeft = root.paddingLeft
    val baseTop = root.paddingTop
    val baseRight = root.paddingRight
    val baseBottom = root.paddingBottom
    val targetBaseBottom = bottomInsetTarget?.paddingBottom ?: 0

    ViewCompat.setOnApplyWindowInsetsListener(root) { view, insets ->
        val bars = insets.getInsets(
            WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
        )
        val ime = insets.getInsets(WindowInsetsCompat.Type.ime())
        val imeVisible = insets.isVisible(WindowInsetsCompat.Type.ime())
        view.updatePadding(
            left = baseLeft + bars.left,
            top = baseTop + bars.top,
            right = baseRight + bars.right,
            bottom = if (bottomInsetTarget == null) {
                baseBottom + maxOf(bars.bottom, ime.bottom)
            } else {
                // The keyboard lifts the whole root. The navigation inset stays on the bar.
                baseBottom + ime.bottom
            }
        )
        if (bottomInsetTarget != null) {
            bottomInsetTarget.updatePadding(
                bottom = targetBaseBottom + if (imeVisible) 0 else bars.bottom
            )
        }
        insets
    }
    ViewCompat.requestApplyInsets(root)
}
