package com.eslamx7.printman.mobile.data

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class JsonParsersTest {

    @Test
    fun printCapabilities_fullExtendedServer() {
        val o = JSONObject(
            """
            {
              "apiVersion": 2,
              "serverVersion": "2.6.0",
              "platform": "windows",
              "authRequired": true,
              "maxUploadMb": 100,
              "maxUploadBytes": 104857600,
              "supportedExtensions": [".pdf", "PNG", ".txt", ".gif"],
              "features": {"batches": true, "allQueues": true, "requestIdempotency": true, "futureFeature": false}
            }
            """.trimIndent()
        )
        val caps = JsonParsers.parseCapabilities(o)
        assertEquals(2, caps.apiVersion)
        assertEquals("2.6.0", caps.serverVersion)
        assertEquals("windows", caps.platform)
        assertTrue(caps.authRequired)
        assertEquals(100, caps.maxUploadMb)
        assertEquals(104857600L, caps.maxUploadBytes)
        assertTrue(caps.extendedApi)
        assertTrue(caps.supportsExtension(".pdf"))
        assertTrue(caps.supportsExtension("png"))
        assertTrue(caps.supportsExtension(".gif"))
        assertTrue(caps.supports("report.PDF"))
        assertFalse(caps.supports("photo.heic"))
        assertTrue(caps.feature("batches"))
        assertTrue(caps.feature("allQueues"))
        assertTrue(caps.feature("requestIdempotency"))
        assertFalse(caps.feature("futureFeature"))
        assertFalse(caps.feature("missing"))
    }

    @Test
    fun printCapabilities_minimalUsesDefaults() {
        val caps = JsonParsers.parseCapabilities(JSONObject("{}"))
        assertEquals(1, caps.apiVersion)
        assertEquals("unknown", caps.serverVersion)
        assertEquals("unknown", caps.platform)
        assertFalse(caps.authRequired)
        assertEquals(50, caps.maxUploadMb)
        assertEquals(50L * 1024 * 1024, caps.maxUploadBytes)
        assertTrue(caps.supports(".pdf"))
        assertFalse(caps.feature("allQueues"))
        assertTrue(caps.extendedApi)
    }

    @Test
    fun legacyCapabilities_hasNoExtendedFeatures() {
        val caps = Capabilities.legacy(25, true)
        assertEquals(25, caps.maxUploadMb)
        assertEquals(25L * 1024 * 1024, caps.maxUploadBytes)
        assertTrue(caps.authRequired)
        assertFalse(caps.extendedApi)
        assertTrue(caps.supports(".jpg"))
        assertFalse(caps.supportsExtension(".gif"))
        assertFalse(caps.feature("batches")) // legacy sends submission without batchId
    }

    @Test
    fun parsePrinters_legacyFixture() {
        val array = JSONArray(
            """
            [
              {"name":"Samsung CLX","isDefault":true,"status":"Ready","supportsColor":true,"canDuplex":true,
               "supportedPaperSizes":[{"name":"A4","widthMm":210,"heightMm":297},{"name":"Letter","widthMm":215.9,"heightMm":279.4}],
               "supportedResolutions":["600x600"]},
              {"name":"Old Printer","status":"Offline"}
            ]
            """.trimIndent()
        )
        val printers = JsonParsers.parsePrinters(array)
        assertEquals(2, printers.size)
        val first = printers[0]
        assertEquals("Samsung CLX", first.name)
        assertTrue(first.isDefault)
        assertTrue(first.supportsColor)
        assertTrue(first.canDuplex)
        assertFalse(first.isOffline)
        assertEquals(2, first.paperSizes.size)
        assertEquals("A4", first.paperSizes[0].name)
        assertEquals(listOf("600x600"), first.resolutions)
        assertTrue(printers[1].isOffline)
        assertFalse(printers[1].supportsColor)
    }

    @Test
    fun parseQueue_spoolerAndPipelineJobs() {
        val o = JSONObject(
            """
            {
              "printer": "Lab",
              "status": {"printerName":"Lab","statusText":"Printing","isOnline":true,"isBusy":true,"queuedJobCount":2},
              "jobs": [
                {"jobId": 7, "printerName":"Lab", "documentName":"a.pdf", "totalPages":3, "pagesPrinted":1, "statusCode":2},
                {"jobId": 8, "pipelineJobId":"batch-123", "printerName":"Lab", "documentName":"b.pdf", "statusCode":"queued",
                 "isPrintmanPipelineJob": true, "canCancel": false}
              ]
            }
            """.trimIndent()
        )
        val queue = JsonParsers.parseQueue(o)
        assertEquals("Lab", queue.printer)
        assertEquals(PrinterStatusKind.BUSY, queue.status?.kind)
        assertEquals(2, queue.jobs.size)
        val spooler = queue.jobs[0]
        assertEquals("7", spooler.cancelTarget)
        assertFalse(spooler.isPipeline)
        assertEquals(JobStatusKind.PRINTING, spooler.statusKind)
        assertTrue(spooler.canCancel)
        val pipeline = queue.jobs[1]
        assertEquals("batch-123", pipeline.cancelTarget)
        assertTrue(pipeline.isPipeline)
        assertEquals(JobStatusKind.QUEUED, pipeline.statusKind)
        assertFalse(pipeline.canCancel)
        assertEquals("Queued", pipeline.statusDescription)
    }

    @Test
    fun parseQueues_acceptsObjectAndArray() {
        val json = """[{"printer":"A","jobs":[{"jobId":1,"documentName":"x.pdf"}]},{"printer":"B","jobs":[]}]"""
        assertEquals(2, JsonParsers.parseQueues(JSONObject("""{"queues":$json}""")).size)
        assertEquals(2, JsonParsers.parseQueues(JSONArray(json)).size)
        assertTrue(JsonParsers.parseQueues(JSONObject("{}")).isEmpty())
    }

    @Test
    fun parsePrintResponse_handlesNewAndLegacy() {
        val modern = JsonParsers.parsePrintResponse(
            JSONObject("""{"status":"queued","position":2,"count":3,"batchId":"b-1","clientRequestId":"req-1"}""")
        )
        assertEquals("b-1", modern.batchId)
        assertEquals("req-1", modern.clientRequestId)
        assertEquals(2, modern.position)
        assertEquals(3, modern.count)

        val legacy = JsonParsers.parsePrintResponse(JSONObject("""{"status":"queued","position":1}"""))
        assertNull(legacy.batchId)
        assertNull(legacy.clientRequestId)
        assertEquals(1, legacy.position)
        assertEquals(0, legacy.count)
    }

    @Test
    fun parseBatchStatus_terminalStates() {
        val completed = JsonParsers.parseBatchStatus(
            JSONObject("""{"batchId":"b","state":"COMPLETED","message":"ok","itemCount":1,"pagesPrinted":4,"clientRequestId":"r"}""")
        )
        assertEquals("completed", completed.state)
        assertTrue(completed.isTerminal)
        assertEquals(4, completed.pagesPrinted)
        assertEquals("r", completed.clientRequestId)

        val pending = JsonParsers.parseBatchStatus(JSONObject("""{"batchId":"b","state":"processing"}"""))
        assertFalse(pending.isTerminal)
        assertEquals("processing", pending.state)
        assertTrue(JsonParsers.parseBatchStatus(JSONObject("""{"state":"failed"}""")).isTerminal)
        assertTrue(JsonParsers.parseBatchStatus(JSONObject("""{"state":"canceled"}""")).isTerminal)
    }

    @Test
    fun parseEvent_readsBatchAndProgressFields() {
        val event = JsonParsers.parsePrintEvent(
            JSONObject(
                """{"id":"e1","type":"batch_state","batchId":"b1","batchState":"FAILED","printer":"Lab",
                    "message":"Paper jam","pagesPrinted":2,"totalPages":5,"timestamp":"2026-01-01T10:00:00Z"}"""
            )
        )
        assertEquals("e1", event.id)
        assertEquals("b1", event.batchId)
        assertEquals("failed", event.batchState)
        assertEquals(2, event.pagesPrinted)
        assertEquals(5, event.totalPages)
        assertEquals("Lab", event.printer)
    }

    @Test
    fun parseAuxiliaryPayloads() {
        assertEquals(true to true, JsonParsers.parseAuthStatus(JSONObject("""{"required":true,"authenticated":true}""")))
        assertEquals(true to "tok", JsonParsers.parseVerify(JSONObject("""{"success":true,"token":"tok"}""")))
        assertTrue(JsonParsers.parseForceMonochrome(JSONObject("""{"forceMonochrome":true}""")))
        val upload = JsonParsers.parseUpload(
            JSONObject("""{"fileId":"f1","fileName":"a.pdf","fileSize":123,"pageCount":2,"isDuplicate":true,"extension":"pdf"}""")
        )
        assertEquals("f1", upload.fileId)
        assertEquals(2, upload.pageCount)
        assertTrue(upload.isDuplicate)
    }
}
