package com.eslamx7.printman.mobile.net

import com.eslamx7.printman.mobile.data.BatchStatus
import com.eslamx7.printman.mobile.data.Capabilities
import com.eslamx7.printman.mobile.data.JsonParsers
import com.eslamx7.printman.mobile.data.PrintJob
import com.eslamx7.printman.mobile.data.PrintRequestItem
import com.eslamx7.printman.mobile.data.PrintSubmissionResponse
import com.eslamx7.printman.mobile.data.Printer
import com.eslamx7.printman.mobile.data.QueueSnapshot
import com.eslamx7.printman.mobile.data.ServerConfig
import com.eslamx7.printman.mobile.data.ServerTestInfo
import com.eslamx7.printman.mobile.data.UploadResponse
import com.eslamx7.printman.mobile.util.PairUrlParser
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import okhttp3.Call
import okhttp3.Callback
import okhttp3.HttpUrl
import okhttp3.HttpUrl.Companion.toHttpUrlOrNull
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.MultipartBody
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.RequestBody
import okhttp3.RequestBody.Companion.toRequestBody
import okhttp3.Response
import org.json.JSONArray
import org.json.JSONObject
import org.json.JSONTokener
import java.io.File
import java.io.IOException
import java.net.ConnectException
import java.net.SocketTimeoutException
import java.net.UnknownHostException
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLException
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

object SharedHttp {
    val client: OkHttpClient by lazy {
        OkHttpClient.Builder()
            .connectTimeout(6, TimeUnit.SECONDS)
            .readTimeout(30, TimeUnit.SECONDS)
            .writeTimeout(120, TimeUnit.SECONDS)
            .callTimeout(0, TimeUnit.SECONDS)
            .retryOnConnectionFailure(true)
            .build()
    }

    val sseClient: OkHttpClient by lazy {
        client.newBuilder()
            .readTimeout(0, TimeUnit.MILLISECONDS)
            .build()
    }
}

class PrintmanApi(
    server: ServerConfig,
    private val client: OkHttpClient = SharedHttp.client
) {
    @Volatile
    var server: ServerConfig = server
        private set
    private val pin: String get() = server.pin

    @Volatile
    private var token: String? = null

    @Volatile
    private var sessionValid: Boolean = false

    private val lock = Any()

    fun updateConfig(newServer: ServerConfig) = synchronized(lock) {
        if (server.url != newServer.url || server.pin != newServer.pin) {
            token = null
            sessionValid = false
        }
        server = newServer
    }

    fun invalidateSession() {
        token = null
        sessionValid = false
    }

    // ---------------------------------------------------------------------
    // Public API
    // ---------------------------------------------------------------------

    suspend fun authStatus(): Pair<Boolean, Boolean> {
        val text = requestText(
            method = "GET", path = "/api/auth/status", body = null,
            authenticated = false, sendCredentials = true, allow404 = false, retryOn401 = false
        ) ?: throw ApiException.Incompatible()
        val obj = parseObject(text)
        return JsonParsers.parseAuthStatus(obj)
    }

    /** Verifies credentials, probes capabilities and printers. Used for "Test connection" and before saving. */
    suspend fun testConnection(): ServerTestInfo {
        val (required, _) = authStatus()
        if (required) {
            if (pin.isBlank()) throw ApiException.PinRequired()
            val newToken = verifyPinInternal(pin)
            token = newToken
        }
        sessionValid = true
        val capsText = requestText("GET", "/api/capabilities", null, authenticated = true, allow404 = true)
        val capabilities = if (capsText.isNullOrBlank()) {
            Capabilities.legacy(50, required)
        } else {
            JsonParsers.parseCapabilities(parseObject(capsText))
        }
        val printersText = requestText("GET", "/api/printers", null, authenticated = true) ?: "[]"
        val printers = JsonParsers.parsePrinters(parseArray(printersText))
        return ServerTestInfo(
            serverVersion = if (capabilities.extendedApi) capabilities.serverVersion else "legacy",
            platform = capabilities.platform,
            printerCount = printers.size,
            capabilities = capabilities.copy(authRequired = required),
            authRequired = required
        )
    }

    suspend fun getCapabilities(): Capabilities? {
        ensureSession()
        val text = requestText("GET", "/api/capabilities", null, authenticated = true, allow404 = true) ?: return null
        if (text.isBlank()) return null
        return JsonParsers.parseCapabilities(parseObject(text))
    }

    suspend fun getForceMonochrome(): Boolean {
        ensureSession()
        val text = requestText("GET", "/api/settings", null, authenticated = true) ?: throw ApiException.WebUiOff()
        return JsonParsers.parseForceMonochrome(parseObject(text))
    }

    suspend fun getPrinters(): List<Printer> {
        ensureSession()
        val text = requestText("GET", "/api/printers", null, authenticated = true) ?: throw ApiException.WebUiOff()
        return JsonParsers.parsePrinters(parseArray(text))
    }

    suspend fun getQueue(printer: String?): QueueSnapshot {
        ensureSession()
        val url = buildUrl("/api/queue", if (printer.isNullOrBlank()) emptyMap() else mapOf("printer" to printer))
        val text = requestText("GET", url = url, authenticated = true) ?: throw ApiException.WebUiOff()
        return JsonParsers.parseQueue(parseObject(text))
    }

    suspend fun getAllQueues(useAllQueuesEndpoint: Boolean, knownPrinters: List<String>? = null): List<QueueSnapshot> {
        ensureSession()
        if (useAllQueuesEndpoint) {
            val url = buildUrl("/api/queues")
            val text = requestText("GET", url = url, authenticated = true, allow404 = true)
            if (text != null) {
                return JsonParsers.parseQueues(parseAny(text))
            }
        }
        val names = knownPrinters ?: getPrinters().map { it.name }
        val result = mutableListOf<QueueSnapshot>()
        for (name in names) {
            result.add(getQueue(name))
        }
        return result
    }

    suspend fun uploadFile(
        file: File,
        uploadName: String,
        maxBytes: Long,
        onProgress: (Long, Long) -> Unit = { _, _ -> }
    ): UploadResponse {
        ensureSession()
        if (file.length() > maxBytes) throw ApiException.PayloadTooLarge(maxBytes)
        val progressBody = ProgressRequestBody(file) { sent, total -> onProgress(sent, total) }
        val multipart = MultipartBody.Builder()
            .setType(MultipartBody.FORM)
            .addFormDataPart("file", uploadName, progressBody)
            .build()
        val url = buildUrl("/api/upload")
        // Upload uses a longer read/write timeout to survive slow LANs.
        val text = requestText(
            method = "POST", url = url, body = multipart, authenticated = true,
            allow404 = false, retryOn401 = true, overrideClient = uploadClient
        ) ?: throw ApiException.WebUiOff()
        return JsonParsers.parseUpload(parseObject(text))
    }

    private val uploadClient: OkHttpClient by lazy {
        client.newBuilder()
            .readTimeout(180, TimeUnit.SECONDS)
            .writeTimeout(180, TimeUnit.SECONDS)
            .build()
    }

    suspend fun submitPrint(
        printerName: String,
        items: List<PrintRequestItem>,
        clientRequestId: String
    ): PrintSubmissionResponse {
        ensureSession()
        val root = JSONObject()
        root.put("printer", printerName)
        root.put("clientRequestId", clientRequestId)
        val array = JSONArray()
        for (item in items) {
            val o = JSONObject()
            o.put("fileId", item.fileId)
            if (!item.pages.isNullOrBlank()) o.put("pages", item.pages)
            o.put("copies", item.copies.coerceIn(1, 99))
            if (!item.paperSize.isNullOrBlank()) o.put("paperSize", item.paperSize)
            if (!item.orientation.isNullOrBlank() && item.orientation != "auto") o.put("orientation", item.orientation)
            if (!item.duplex.isNullOrBlank() && item.duplex != "default") o.put("duplex", item.duplex)
            if (!item.color.isNullOrBlank() && item.color != "default") o.put("color", item.color)
            array.put(o)
        }
        root.put("items", array)
        val body = root.toString().toRequestBody(JSON_MEDIA)
        val url = buildUrl("/api/print")
        val text = requestText("POST", url = url, body = body, authenticated = true) ?: throw ApiException.WebUiOff()
        return JsonParsers.parsePrintResponse(parseObject(text))
    }

    suspend fun getBatchStatus(batchId: String): BatchStatus? {
        ensureSession()
        val url = buildUrl("/api/batches/$batchId")
        val text = requestText("GET", url = url, authenticated = true, allow404 = true) ?: return null
        if (text.isBlank()) return null
        return JsonParsers.parseBatchStatus(parseObject(text))
    }

    suspend fun cancelJob(printerName: String, jobId: String) {
        ensureSession()
        val body = JSONObject().put("printer", printerName).put("jobId", jobId).toString().toRequestBody(JSON_MEDIA)
        val text = requestText("POST", url = buildUrl("/api/queue/cancel"), body = body, authenticated = true) ?: throw ApiException.WebUiOff()
        val obj = parseObject(text)
        if (obj.has("success") && !obj.optBoolean("success", false)) {
            throw ApiException.Http(400, JsonParsers.optStringAny(obj, "error") ?: JsonParsers.optStringAny(obj, "message"))
        }
    }

    suspend fun purgeQueue(printerName: String): Int {
        ensureSession()
        val body = JSONObject().put("printer", printerName).toString().toRequestBody(JSON_MEDIA)
        val text = requestText("POST", url = buildUrl("/api/queue/purge"), body = body, authenticated = true) ?: throw ApiException.WebUiOff()
        return parseObject(text).optInt("purged", 0)
    }

    suspend fun prepareSseRequest(): Request {
        ensureSession()
        return buildRequest("GET", buildUrl("/api/events"), null, sendCredentials = true)
    }

    // ---------------------------------------------------------------------
    // Networking internals
    // ---------------------------------------------------------------------

    private suspend fun ensureSession() {
        if (sessionValid) return
        val (required, _) = authStatus()
        if (required) {
            if (pin.isBlank()) throw ApiException.PinRequired()
            val newToken = verifyPinInternal(pin)
            token = newToken
        }
        sessionValid = true
    }

    private suspend fun verifyPinInternal(pinValue: String): String {
        if (!PairUrlParser.isValidPin(pinValue)) throw ApiException.InvalidPinFormat()
        val body = JSONObject().put("pin", pinValue).toString().toRequestBody(JSON_MEDIA)
        val text = try {
            requestText(
                method = "POST", url = buildUrl("/api/auth/verify"), body = body,
                authenticated = false, sendCredentials = false, allow404 = false, retryOn401 = false
            ) ?: ""
        } catch (_: ApiException.Unauthorized) {
            throw ApiException.Unauthorized(wrongPin = true)
        } catch (e: ApiException.Http) {
            if (e.code == 400 || e.code == 401 || e.code == 403) throw ApiException.Unauthorized(wrongPin = true)
            throw e
        }
        val (success, newToken) = try {
            JsonParsers.parseVerify(parseObject(text))
        } catch (_: Exception) {
            throw ApiException.Incompatible()
        }
        if (!success) throw ApiException.Unauthorized(wrongPin = true)
        return newToken
    }

    private sealed class HttpResult {
        data class Text(val value: String) : HttpResult()
        data class NotFound(val html: Boolean) : HttpResult()
    }

    private suspend fun requestText(
        method: String,
        path: String? = null,
        url: HttpUrl? = null,
        body: RequestBody? = null,
        authenticated: Boolean = true,
        sendCredentials: Boolean = true,
        allow404: Boolean = false,
        retryOn401: Boolean = true,
        overrideClient: OkHttpClient? = null
    ): String? {
        return when (val result = execute(method, path, url, body, authenticated, sendCredentials, allow404, retryOn401, overrideClient)) {
            is HttpResult.NotFound -> null
            is HttpResult.Text -> result.value
        }
    }

    private suspend fun execute(
        method: String,
        path: String?,
        url: HttpUrl?,
        body: RequestBody?,
        authenticated: Boolean,
        sendCredentials: Boolean,
        allow404: Boolean,
        retryOn401: Boolean,
        overrideClient: OkHttpClient?,
        isRetry: Boolean = false
    ): HttpResult {
        if (authenticated) ensureSession()
        val target = url ?: buildUrl(path ?: "/")
        val request = buildRequest(method, target, body, authenticated && sendCredentials)
        val response = try {
            executeCall(request, overrideClient ?: client)
        } catch (e: ApiException) {
            throw e
        } catch (e: IOException) {
            throw mapIOException(e)
        }

        response.use { res ->
            val code = res.code
            if (code == 401) {
                if (authenticated && retryOn401 && !isRetry && pin.isNotBlank()) {
                    invalidateSession()
                    ensureSession()
                    return execute(method, path, url, body, authenticated, sendCredentials, allow404, retryOn401, overrideClient, isRetry = true)
                }
                throw if (pin.isBlank()) ApiException.PinRequired() else ApiException.Unauthorized(wrongPin = false)
            }

            // Reading the response body is a blocking socket operation; never run it on the main thread.
            val raw = try {
                withContext(Dispatchers.IO) { res.body?.string().orEmpty() }
            } catch (e: IOException) {
                throw mapIOException(e)
            }

            if (code == 404) {
                if (allow404) return HttpResult.NotFound(raw.trimStart().startsWith("<"))
                // Printman share-only servers return 404 outside /ipp/*; HTML 404s come from other servers.
                val trimmed = raw.trimStart()
                if (trimmed.startsWith("<") || trimmed.isEmpty()) throw ApiException.WebUiOff()
                throw ApiException.WebUiOff()
            }

            if (code == 413) throw ApiException.PayloadTooLarge(0)
            if (code !in 200..299) {
                throw ApiException.Http(code, extractErrorMessage(raw))
            }

            val trimmed = raw.trimStart()
            if (trimmed.startsWith("<")) throw ApiException.Incompatible()
            return HttpResult.Text(raw)
        }
    }

    private fun buildRequest(method: String, url: HttpUrl, body: RequestBody?, sendCredentials: Boolean): Request {
        val builder = Request.Builder()
            .url(url)
            .header("Accept", "application/json")
            .header("X-Requested-With", "Printman")
        if (sendCredentials) {
            val currentToken = token
            if (!currentToken.isNullOrBlank()) {
                builder.header("X-Printer-Auth", currentToken)
            } else if (pin.isNotBlank()) {
                builder.header("X-Printer-Pin", pin)
            }
        }
        when (method.uppercase()) {
            "GET" -> builder.get()
            "POST" -> builder.post(body ?: EMPTY_BODY)
            "PUT" -> builder.put(body ?: EMPTY_BODY)
            "DELETE" -> builder.delete()
            else -> builder.method(method.uppercase(), body)
        }
        return builder.build()
    }

    private fun buildUrl(path: String, query: Map<String, String> = emptyMap()): HttpUrl {
        val base = server.url.trimEnd('/')
        val raw = if (path.startsWith("/")) "$base$path" else "$base/$path"
        val parsed = raw.toHttpUrlOrNull() ?: throw ApiException.Incompatible()
        val builder = parsed.newBuilder()
        for ((key, value) in query) builder.addQueryParameter(key, value)
        return builder.build()
    }

    private suspend fun executeCall(request: Request, httpClient: OkHttpClient): Response =
        suspendCancellableCoroutine { continuation ->
            val call = httpClient.newCall(request)
            continuation.invokeOnCancellation { call.cancel() }
            call.enqueue(object : Callback {
                override fun onFailure(call: Call, e: IOException) {
                    if (continuation.isActive) continuation.resumeWithException(mapIOException(e))
                }

                override fun onResponse(call: Call, response: Response) {
                    if (continuation.isActive) {
                        continuation.resume(response)
                    } else {
                        response.close()
                    }
                }
            })
        }

    private fun mapIOException(e: IOException): ApiException = when (e) {
        is SocketTimeoutException -> ApiException.Timeout(e)
        is ConnectException, is UnknownHostException, is SSLException -> ApiException.Unreachable(e)
        else -> ApiException.Unreachable(e)
    }

    private fun extractErrorMessage(raw: String): String? {
        val trimmed = raw.trim()
        if (trimmed.isEmpty()) return null
        return try {
            val obj = JSONObject(trimmed)
            JsonParsers.optStringAny(obj, "error")
                ?: JsonParsers.optStringAny(obj, "message")
                ?: JsonParsers.optStringAny(obj, "detail")
                ?: JsonParsers.optStringAny(obj, "title")
        } catch (_: Exception) {
            null
        }
    }

    private fun parseObject(text: String): JSONObject = try {
        JSONObject(text)
    } catch (_: Exception) {
        throw ApiException.Incompatible()
    }

    private fun parseArray(text: String): JSONArray = try {
        JSONArray(text)
    } catch (_: Exception) {
        throw ApiException.Incompatible()
    }

    private fun parseAny(text: String): Any? = try {
        JSONTokener(text).nextValue()
    } catch (_: Exception) {
        throw ApiException.Incompatible()
    }

    private class ProgressRequestBody(
        private val file: File,
        private val onProgress: (Long, Long) -> Unit
    ) : RequestBody() {
        override fun contentType() = "application/octet-stream".toMediaType()
        override fun contentLength(): Long = file.length()

        override fun writeTo(sink: okio.BufferedSink) {
            val total = file.length()
            var written = 0L
            var lastReported = -1
            file.inputStream().use { input ->
                val buffer = ByteArray(16 * 1024)
                while (true) {
                    val read = input.read(buffer)
                    if (read == -1) break
                    sink.write(buffer, 0, read)
                    written += read
                    val percent = if (total > 0) ((written * 100) / total).toInt() else 0
                    if (percent != lastReported) {
                        lastReported = percent
                        onProgress(written, total)
                    }
                }
            }
        }
    }

    companion object {
        val JSON_MEDIA = "application/json; charset=utf-8".toMediaType()
        private val EMPTY_BODY = ByteArray(0).toRequestBody(null)
    }
}
