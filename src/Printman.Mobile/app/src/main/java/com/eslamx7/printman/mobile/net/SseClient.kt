package com.eslamx7.printman.mobile.net

import com.eslamx7.printman.mobile.data.JsonParsers
import com.eslamx7.printman.mobile.data.PrintEvent
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import org.json.JSONObject
import java.io.IOException

/**
 * Opens GET /api/events and keeps it alive with automatic reconnection.
 * The server sends "data: {json}" lines plus ": keep-alive" comments.
 */
class SseClient(private val api: PrintmanApi) {

    suspend fun stream(
        onConnected: (Boolean) -> Unit,
        onEvent: (PrintEvent) -> Unit
    ) {
        var backoffMs = 1500L
        while (currentCoroutineContext().isActive) {
            var request: okhttp3.Request? = null
            try {
                request = api.prepareSseRequest()
                val call = SharedHttp.sseClient.newCall(request)
                val job = currentCoroutineContext()[kotlinx.coroutines.Job]
                val cancelHandle = job?.invokeOnCompletion { call.cancel() }
                try {
                    call.execute().use { response ->
                        if (response.code == 401) {
                            api.invalidateSession()
                            delay(1000)
                        } else if (!response.isSuccessful) {
                            onConnected(false)
                            delay(backoffMs)
                            backoffMs = (backoffMs * 2).coerceAtMost(15000)
                        } else {
                            backoffMs = 1500L
                            onConnected(true)
                            val source = response.body?.source()
                            if (source != null) {
                                while (currentCoroutineContext().isActive) {
                                    val line = source.readUtf8Line() ?: break
                                    if (line.startsWith("data:")) {
                                        val payload = line.substring(5).trim()
                                        if (payload.isNotEmpty()) {
                                            try {
                                                val event = JsonParsers.parsePrintEvent(JSONObject(payload))
                                                onEvent(event)
                                            } catch (_: Exception) {
                                                // Ignore malformed lines; keep the stream open.
                                            }
                                        }
                                    }
                                }
                            }
                            onConnected(false)
                        }
                    }
                } finally {
                    cancelHandle?.dispose()
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                onConnected(false)
                if (e is ApiException.Unauthorized || e is ApiException.PinRequired) {
                    delay(5000)
                } else if (e is IOException || e is ApiException) {
                    delay(backoffMs)
                    backoffMs = (backoffMs * 2).coerceAtMost(15000)
                } else {
                    delay(backoffMs)
                }
            }
            if (currentCoroutineContext().isActive) {
                delay(1200)
            }
        }
        onConnected(false)
    }
}
