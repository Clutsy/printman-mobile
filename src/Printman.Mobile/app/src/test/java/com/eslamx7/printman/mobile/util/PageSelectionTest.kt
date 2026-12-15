package com.eslamx7.printman.mobile.util

import org.junit.Assert.assertEquals
import org.junit.Test

class PageSelectionTest {
    @Test
    fun modeForRecognizesAllMarkers() {
        assertEquals("all", PageSelection.modeFor("all"))
        assertEquals("even", PageSelection.modeFor("even"))
        assertEquals("odd", PageSelection.modeFor("ODD"))
    }

    @Test
    fun modeForRecognizesSingleAndRange() {
        assertEquals("single", PageSelection.modeFor("7"))
        assertEquals("range", PageSelection.modeFor("1-3,5"))
        assertEquals("range", PageSelection.modeFor("2-"))
    }

    @Test
    fun evenOddBuildsExplicitPageLists() {
        assertEquals("2,4,6", PageSelection.evenOdd(6, even = true))
        assertEquals("1,3,5", PageSelection.evenOdd(6, even = false))
    }

    @Test
    fun evenOddHandlesEmptyAndSinglePageDocuments() {
        assertEquals("", PageSelection.evenOdd(0, even = true))
        assertEquals("", PageSelection.evenOdd(1, even = true))
        assertEquals("1", PageSelection.evenOdd(1, even = false))
    }
}
