package com.xddock.deskpanel

import org.junit.Assert.assertEquals
import org.junit.Test

/** What the phone does with the app file its computer offers (AppUpdater.decide). */
class AppUpdaterTest {
    private val mine = "a".repeat(64)
    private val theirs = "b".repeat(64)
    private fun offer(sha: String = theirs, code: Long = 63, auto: Boolean = true) = AppUpdater.Offer(sha, code, 3_000_000, auto, 0)

    @Test
    fun theSameFileIsNeverInstalledAgain() =
        assertEquals(AppUpdater.Step.CURRENT, AppUpdater.decide(mine, 63, offer(sha = mine), asked = true, failedSha = ""))

    @Test
    fun aRebuildOfTheSameVersionIsInstalled() =
        assertEquals(AppUpdater.Step.INSTALL, AppUpdater.decide(mine, 63, offer(), asked = false, failedSha = ""))

    @Test
    fun anOlderVersionIsNeverInstalled() =
        assertEquals(AppUpdater.Step.OLDER, AppUpdater.decide(mine, 64, offer(code = 63), asked = true, failedSha = ""))

    @Test
    fun withAutomaticUpdatesOffItWaitsForSendToPhone() {
        assertEquals(AppUpdater.Step.WAIT, AppUpdater.decide(mine, 63, offer(auto = false), asked = false, failedSha = ""))
        assertEquals(AppUpdater.Step.INSTALL, AppUpdater.decide(mine, 63, offer(auto = false), asked = true, failedSha = ""))
    }

    @Test
    fun aFileAndroidRefusedIsTriedAgainOnlyWhenAsked() {
        assertEquals(AppUpdater.Step.FAILED_BEFORE, AppUpdater.decide(mine, 63, offer(), asked = false, failedSha = theirs))
        assertEquals(AppUpdater.Step.INSTALL, AppUpdater.decide(mine, 63, offer(), asked = true, failedSha = theirs))
    }

    @Test
    fun anOfferWithoutAHashIsIgnored() =
        assertEquals(AppUpdater.Step.NOTHING, AppUpdater.decide(mine, 63, offer(sha = ""), asked = true, failedSha = ""))

    @Test
    fun hashesAreLowerCaseHex() = assertEquals("00ff10", AppUpdater.hex(byteArrayOf(0, -1, 16)))
}
