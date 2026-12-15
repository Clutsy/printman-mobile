package com.eslamx7.printman.mobile.util

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class PairUrlParserTest {

    private fun success(input: String?): PairUrlParser.Parsed {
        val result = PairUrlParser.parse(input)
        assertTrue("Expected success for $input but got $result", result is PairUrlParser.Result.Success)
        return (result as PairUrlParser.Result.Success).parsed
    }

    private fun failureReason(input: String?): PairUrlParser.Reason {
        val result = PairUrlParser.parse(input)
        assertTrue("Expected failure for $input but got $result", result is PairUrlParser.Result.Failure)
        return (result as PairUrlParser.Result.Failure).reason
    }

    @Test
    fun parsesPlainUrlsAndStripsPathAndQuery() {
        assertEquals("http://192.168.1.20:5000", success("http://192.168.1.20:5000").url)
        assertEquals("http://192.168.1.20:5000", success("http://192.168.1.20:5000/?pin=123456").url)
        assertEquals("123456", success("http://192.168.1.20:5000/?pin=123456").pin)
        assertEquals("https://print.example.com", success("https://print.example.com/web").url)
        assertEquals("http://printman.local", success("printman.local").url)
        assertEquals("http://[::1]:5000", success("http://[::1]:5000/").url)
    }

    @Test
    fun parsesPairingDeepLinkWithEncodedUrl() {
        val parsed = success("printman://pair?url=http%3A%2F%2F192.168.1.9%3A5000%2F&pin=654321")
        assertEquals("http://192.168.1.9:5000", parsed.url)
        assertEquals("654321", parsed.pin)

        val withoutPin = success("printman://pair?server=http%3A%2F%2Flan-host%3A5050")
        assertEquals("http://lan-host:5050", withoutPin.url)
        assertNull(withoutPin.pin)
    }

    @Test
    fun rejectsInvalidInputs() {
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason(""))
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason(null))
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason("ftp://host"))
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason("http://"))
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason("http://host:99999"))
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason("printman://pair?pin=123456"))
        assertEquals(PairUrlParser.Reason.INVALID_PIN, failureReason("http://host:5000/?pin=12"))
        assertEquals(PairUrlParser.Reason.INVALID_PIN, failureReason("http://host:5000/?pin=has%20space"))
        assertEquals(PairUrlParser.Reason.INVALID_URL, failureReason("http://host:5000/?pin=has space"))
        assertEquals(PairUrlParser.Reason.INVALID_PIN, failureReason("printman://pair?url=http%3A%2F%2Fhost%3A5000&pin=x"))
    }

    @Test
    fun pinValidation() {
        assertTrue(PairUrlParser.isValidPin(""))
        assertTrue(PairUrlParser.isValidPin("1234"))
        assertTrue(PairUrlParser.isValidPin("12345678"))
        assertFalse(PairUrlParser.isValidPin("123"))
        assertFalse(PairUrlParser.isValidPin("123456789"))
        assertFalse(PairUrlParser.isValidPin("12 456"))
    }

    @Test
    fun normalizeBaseUrlReturnsNullOnFailure() {
        assertEquals("http://host:5000", PairUrlParser.normalizeBaseUrl("host:5000/anything?pin=1234"))
        assertNull(PairUrlParser.normalizeBaseUrl("not a url with spaces"))
    }
}
