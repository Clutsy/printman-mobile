package com.eslamx7.printman.mobile.net

import com.eslamx7.printman.mobile.data.PrintRequestItem
import com.eslamx7.printman.mobile.data.ServerConfig
import kotlinx.coroutines.runBlocking
import okhttp3.mockwebserver.MockResponse
import okhttp3.mockwebserver.MockWebServer
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Before
import org.junit.Test

class PrintmanApiTest {

    private lateinit var server: MockWebServer

    @Before
    fun setUp() {
        server = MockWebServer()
        server.start()
    }

    @After
    fun tearDown() {
        server.shutdown()
    }

    private fun config(pin: String = ""): ServerConfig =
        ServerConfig(id = "s1", name = "Test", url = server.url("/").toString().trimEnd('/'), pin = pin, isDefault = true)

    private fun json(body: String, code: Int = 200): MockResponse =
        MockResponse().setResponseCode(code).setHeader("Content-Type", "application/json").setBody(body)

    @Test
    fun authFlow_verifiesPinAndUsesTokenHeader() = runBlocking {
        server.enqueue(json("""{"required":true,"authenticated":false}"""))
        server.enqueue(json("""{"success":true,"token":"tok-1"}"""))
        server.enqueue(json("""[{"name":"Lab","isDefault":true}]"""))

        val printers = PrintmanApi(config("246810")).getPrinters()
        assertEquals(1, printers.size)
        assertEquals("Lab", printers[0].name)

        val r1 = server.takeRequest()
        assertEquals("/api/auth/status", r1.path)
        assertEquals("Printman", r1.getHeader("X-Requested-With"))
        assertNull(r1.getHeader("X-Printer-Pin"))

        val r2 = server.takeRequest()
        assertEquals("/api/auth/verify", r2.path)
        assertNull(r2.getHeader("X-Printer-Pin"))
        assertTrue(r2.body.readUtf8().contains("\"pin\":\"246810\""))

        val r3 = server.takeRequest()
        assertEquals("/api/printers", r3.path)
        assertEquals("tok-1", r3.getHeader("X-Printer-Auth"))
        assertNull(r3.getHeader("X-Printer-Pin"))
    }

    @Test
    fun authFlow_wrongPinMapsToUnauthorized() = runBlocking {
        server.enqueue(json("""{"required":true,"authenticated":false}"""))
        server.enqueue(json("""{"error":"bad pin"}""", 401))
        try {
            PrintmanApi(config("000000")).getPrinters()
            fail("Expected Unauthorized")
        } catch (e: ApiException.Unauthorized) {
            assertTrue(e.wrongPin)
        }
    }

    @Test
    fun authFlow_missingPinOnProtectedServerFailsWithoutVerifyCall() = runBlocking {
        server.enqueue(json("""{"required":true,"authenticated":false}"""))
        try {
            PrintmanApi(config("")).getPrinters()
            fail("Expected PinRequired")
        } catch (_: ApiException.PinRequired) {
        }
        assertEquals(1, server.requestCount)
    }

    @Test
    fun testConnection_legacyServerFallsBackWhenCapabilities404() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(MockResponse().setResponseCode(404).setBody("Not Found"))
        server.enqueue(json("""[{"name":"A"},{"name":"B"}]"""))

        val info = PrintmanApi(config()).testConnection()
        assertEquals("legacy", info.serverVersion)
        assertEquals(2, info.printerCount)
        assertFalse(info.capabilities.extendedApi)
        assertFalse(info.authRequired)
    }

    @Test
    fun testConnection_extendedServerParsesCapabilities() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(
            json(
                """{"apiVersion":2,"serverVersion":"2.6.0","platform":"linux","maxUploadMb":10,
                    "supportedExtensions":[".pdf",".gif"],"features":{"batchStatus":true}}"""
            )
        )
        server.enqueue(json("""[{"name":"A"}]"""))

        val info = PrintmanApi(config()).testConnection()
        assertEquals("2.6.0", info.serverVersion)
        assertEquals("linux", info.platform)
        assertEquals(1, info.printerCount)
        assertTrue(info.capabilities.extendedApi)
        assertTrue(info.capabilities.supports(".gif"))
    }

    @Test
    fun queues_legacyServerFallsBackToPerPrinterQueries() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(json("""{"printer":"Lab","jobs":[{"jobId":5,"documentName":"a.pdf"}]}"""))
        server.enqueue(json("""{"printer":"Office","jobs":[]}"""))

        val api = PrintmanApi(config())
        val queues = api.getAllQueues(useAllQueuesEndpoint = false, knownPrinters = listOf("Lab", "Office"))
        assertEquals(2, queues.size)
        assertEquals("Lab", queues[0].printer)
        assertEquals(1, queues[0].jobs.size)
        assertEquals("5", queues[0].jobs[0].cancelTarget)
        server.takeRequest() // auth/status
        assertTrue(server.takeRequest().path!!.startsWith("/api/queue?printer=Lab"))
        assertTrue(server.takeRequest().path!!.startsWith("/api/queue?printer=Office"))
    }

    @Test
    fun queues_extendedAllQueuesFallsBackOn404() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(MockResponse().setResponseCode(404).setBody("Not Found"))
        server.enqueue(json("""[{"name":"Lab"}]"""))
        server.enqueue(json("""{"printer":"Lab","jobs":[]}"""))

        val api = PrintmanApi(config())
        val queues = api.getAllQueues(useAllQueuesEndpoint = true, knownPrinters = null)
        assertEquals(1, queues.size)
        assertEquals("Lab", queues[0].printer)
    }

    @Test
    fun submitPrint_sendsClientRequestIdAndParsesBatchId() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(json("""{"status":"queued","position":1,"count":1,"batchId":"batch-9","clientRequestId":"req-1"}"""))

        val api = PrintmanApi(config())
        val item = PrintRequestItem(
            fileId = "f1", pages = "1-2", copies = 2, paperSize = "A4",
            orientation = "landscape", duplex = "vertical", color = "color"
        )
        val response = api.submitPrint("Lab", listOf(item), "req-1")
        assertEquals("batch-9", response.batchId)
        assertEquals("req-1", response.clientRequestId)

        server.takeRequest() // auth/status
        val submit = server.takeRequest()
        assertEquals("/api/print", submit.path)
        assertEquals("POST", submit.method)
        val body = submit.body.readUtf8()
        assertTrue(body.contains("\"printer\":\"Lab\""))
        assertTrue(body.contains("\"clientRequestId\":\"req-1\""))
        assertTrue(body.contains("\"fileId\":\"f1\""))
        assertTrue(body.contains("\"pages\":\"1-2\""))
        assertTrue(body.contains("\"copies\":2"))
        assertTrue(body.contains("\"duplex\":\"vertical\""))
        assertTrue(body.contains("\"color\":\"color\""))
    }

    @Test
    fun submitPrint_omitsDefaultOptions() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(json("""{"status":"queued","position":1}"""))
        val api = PrintmanApi(config())
        val item = PrintRequestItem("f1", pages = null, copies = 1, paperSize = null, orientation = "auto", duplex = "default", color = "default")
        val response = api.submitPrint("Lab", listOf(item), "req")
        assertNull(response.batchId)
        server.takeRequest()
        val body = server.takeRequest().body.readUtf8()
        assertFalse(body.contains("\"pages\""))
        assertFalse(body.contains("\"orientation\""))
        assertFalse(body.contains("\"duplex\""))
        assertFalse(body.contains("\"color\""))
        assertTrue(body.contains("\"copies\":1"))
    }

    @Test
    fun batchStatus_returnsNullWhenEndpointMissing() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(MockResponse().setResponseCode(404).setBody("Not Found"))
        val api = PrintmanApi(config())
        assertNull(api.getBatchStatus("missing-batch"))
    }

    @Test
    fun batchStatus_parsesResponse() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(json("""{"batchId":"b1","state":"processing","message":"Printing","pagesPrinted":1,"itemCount":2,"printer":"Lab"}"""))
        val status = PrintmanApi(config()).getBatchStatus("b1")
        assertNotNull(status)
        assertEquals("processing", status!!.state)
        assertEquals(1, status.pagesPrinted)
        assertEquals(2, status.itemCount)
        assertEquals("Lab", status.printer)
    }

    @Test
    fun cancelAndPurge_handleSuccessAndFailure() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(json("""{"success":true}"""))
        server.enqueue(json("""{"success":false,"error":"Job not found"}"""))
        server.enqueue(json("""{"purged":3}"""))
        server.enqueue(json("""{"forceMonochrome":true}"""))
        server.enqueue(MockResponse().setResponseCode(404).setBody("Not Found"))

        val api = PrintmanApi(config())
        api.cancelJob("Lab", "batch-1")
        try {
            api.cancelJob("Lab", "missing")
            fail("Expected Http")
        } catch (e: ApiException.Http) {
            assertEquals(400, e.code)
            assertEquals("Job not found", e.serverMessage)
        }
        assertEquals(3, api.purgeQueue("Lab"))
        assertTrue(api.getForceMonochrome())
        assertNull(api.getCapabilities())
    }

    @Test
    fun queueEndpoint404_mapsToWebUiOffForNormalRequests() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(MockResponse().setResponseCode(404).setHeader("Content-Type", "text/html").setBody("<html>not found</html>"))
        try {
            PrintmanApi(config()).getPrinters()
            fail("Expected WebUiOff")
        } catch (_: ApiException.WebUiOff) {
        }
    }

    @Test
    fun serverReturnsHtml_mapsToIncompatible() = runBlocking {
        server.enqueue(json("""{"required":false,"authenticated":true}"""))
        server.enqueue(MockResponse().setResponseCode(200).setBody("<html><body>Other server</body></html>"))
        try {
            PrintmanApi(config()).getPrinters()
            fail("Expected Incompatible")
        } catch (_: ApiException.Incompatible) {
        }
    }
}
