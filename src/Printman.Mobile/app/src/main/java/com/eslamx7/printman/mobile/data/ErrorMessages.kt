package com.eslamx7.printman.mobile.data

import android.content.Context
import com.eslamx7.printman.mobile.R
import com.eslamx7.printman.mobile.net.ApiException

object ErrorMessages {
    fun describe(context: Context, error: Throwable): String = when (error) {
        is ApiException.PinRequired -> context.getString(R.string.error_pin_required)
        is ApiException.Unauthorized -> context.getString(R.string.error_pin_invalid)
        is ApiException.InvalidPinFormat -> context.getString(R.string.error_pin_format)
        is ApiException.Unreachable -> context.getString(R.string.error_unreachable)
        is ApiException.Timeout -> context.getString(R.string.error_timeout)
        is ApiException.WebUiOff -> context.getString(R.string.error_ipp_only)
        is ApiException.Incompatible -> context.getString(R.string.error_incompatible)
        is ApiException.PayloadTooLarge -> context.getString(R.string.file_too_large, formatBytes(error.maxBytes))
        is ApiException.Http -> if (error.code == 401 || error.code == 403) {
            context.getString(R.string.error_pin_invalid)
        } else {
            context.getString(R.string.error_http, error.code, error.serverMessage ?: context.getString(R.string.unknown))
        }
        else -> context.getString(R.string.error_generic, error.message ?: error.javaClass.simpleName)
    }

    fun formatBytes(bytes: Long): String {
        if (bytes <= 0) return "0 B"
        val kb = 1024.0
        return when {
            bytes < kb -> "$bytes B"
            bytes < kb * kb -> String.format(java.util.Locale.US, "%.1f KB", bytes / kb)
            else -> String.format(java.util.Locale.US, "%.1f MB", bytes / (kb * kb))
        }
    }
}
