package com.eslamx7.printman.mobile.net

sealed class ApiException(message: String, cause: Throwable? = null) : Exception(message, cause) {
    class Unreachable(cause: Throwable? = null) : ApiException("unreachable", cause)
    class Timeout(cause: Throwable? = null) : ApiException("timeout", cause)
    class PinRequired : ApiException("pin_required")
    class Unauthorized(val wrongPin: Boolean = false) : ApiException("unauthorized")
    class WebUiOff : ApiException("web_ui_off")
    class Incompatible : ApiException("incompatible")
    class Http(val code: Int, val serverMessage: String? = null) : ApiException(serverMessage ?: "HTTP $code")
    class InvalidPinFormat : ApiException("pin_format")
    class PayloadTooLarge(val maxBytes: Long) : ApiException("too_large")
    class Unknown(cause: Throwable? = null) : ApiException(cause?.message ?: "unknown", cause)
}
