package com.eslamx7.printman.mobile.util

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class PageRangeValidatorTest {

    @Test
    fun acceptsBlankAndAll() {
        assertTrue(PageRangeValidator.isValid(null))
        assertTrue(PageRangeValidator.isValid(""))
        assertTrue(PageRangeValidator.isValid("   "))
        assertTrue(PageRangeValidator.isValid("all"))
        assertTrue(PageRangeValidator.isValid("ALL"))
        assertTrue(PageRangeValidator.isValid(","))
    }

    @Test
    fun acceptsRangesAndLists() {
        assertTrue(PageRangeValidator.isValid("1"))
        assertTrue(PageRangeValidator.isValid("1:3"))
        assertTrue(PageRangeValidator.isValid("1-3"))
        assertTrue(PageRangeValidator.isValid("1,3,5"))
        assertTrue(PageRangeValidator.isValid("1:3, 5, 8-"))
        assertTrue(PageRangeValidator.isValid(":4"))
        assertTrue(PageRangeValidator.isValid("1:"))
        assertTrue(PageRangeValidator.isValid("3-1"))
        assertTrue(PageRangeValidator.isValid("1, 2:4, 7-"))
    }

    @Test
    fun rejectsInvalidExpressions() {
        assertFalse(PageRangeValidator.isValid("0"))
        assertFalse(PageRangeValidator.isValid("abc"))
        assertFalse(PageRangeValidator.isValid("1::"))
        assertFalse(PageRangeValidator.isValid("1--3"))
        assertFalse(PageRangeValidator.isValid("1:3:5"))
        assertFalse(PageRangeValidator.isValid("1,,abc"))
        assertFalse(PageRangeValidator.isValid("50001"))
        assertFalse(PageRangeValidator.isValid("1-20000"))
        assertFalse(PageRangeValidator.isValid("1.5"))
    }
}
