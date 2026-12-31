package org.moire.ultrasonic.sync

import org.amshove.kluent.shouldBeEqualTo
import org.amshove.kluent.shouldBeFalse
import org.amshove.kluent.shouldBeNull
import org.amshove.kluent.shouldBeTrue
import org.junit.Test

class RatingMergeTest {
    private fun decide(
        base: Int?,
        local: Int?,
        remote: Int?,
        mode: SyncMode = SyncMode.MIRROR,
        master: Boolean = false,
        hasBase: Boolean = true,
        import: Boolean = true
    ) = RatingMerge.decide(hasBase, base, local, remote, mode, master, import)

    @Test
    fun `agreeing sides do nothing`() {
        decide(3, 4, 4).action shouldBeEqualTo MergeAction.NONE
        decide(null, null, null).action shouldBeEqualTo MergeAction.NONE
    }

    @Test
    fun `only local changed pushes, only remote changed pulls`() {
        decide(3, 5, 3).action shouldBeEqualTo MergeAction.PUSH
        decide(3, 5, 3).value shouldBeEqualTo 5
        decide(3, 3, 1).action shouldBeEqualTo MergeAction.PULL
        decide(3, 3, 1).value shouldBeEqualTo 1
        // clearing is a change: null is not 0 and not "same as before"
        decide(3, null, 3).action shouldBeEqualTo MergeAction.PUSH
        decide(3, null, 3).value.shouldBeNull()
    }

    @Test
    fun `both changed is a conflict, device wins unless the server is master`() {
        val device = decide(3, 5, 1)
        device.conflict.shouldBeTrue()
        device.action shouldBeEqualTo MergeAction.PUSH
        val server = decide(3, 5, 1, master = true)
        server.conflict.shouldBeTrue()
        server.action shouldBeEqualTo MergeAction.PULL
        server.value shouldBeEqualTo 1
    }

    @Test
    fun `pull only and push only decide conflicts their own way and never cross`() {
        decide(3, 5, 1, SyncMode.PULL_ONLY).action shouldBeEqualTo MergeAction.PULL
        decide(3, 5, 1, SyncMode.PUSH_ONLY).action shouldBeEqualTo MergeAction.PUSH
        decide(3, 5, 3, SyncMode.PULL_ONLY).action shouldBeEqualTo MergeAction.NONE
        decide(3, 3, 1, SyncMode.PUSH_ONLY).action shouldBeEqualTo MergeAction.NONE
        decide(3, 5, 1, SyncMode.OFF).action shouldBeEqualTo MergeAction.NONE
    }

    @Test
    fun `first link never pushes and only imports into unrated`() {
        val import = decide(null, null, 4, hasBase = false)
        import.action shouldBeEqualTo MergeAction.PULL
        import.firstLink.shouldBeTrue()
        // device has a value: left alone, even when the server has none
        decide(null, 2, null, hasBase = false).action shouldBeEqualTo MergeAction.SKIP
        decide(null, 2, 4, hasBase = false).action shouldBeEqualTo MergeAction.SKIP
        // import switched off
        decide(null, null, 4, hasBase = false, import = false).action shouldBeEqualTo
            MergeAction.SKIP
        // push only server never imports
        decide(null, null, 4, SyncMode.PUSH_ONLY, hasBase = false).action shouldBeEqualTo
            MergeAction.SKIP
    }

    @Test
    fun `star flags use the same rule`() {
        val star = RatingMerge.decide(true, null, "1", null, SyncMode.MIRROR, false)
        star.action shouldBeEqualTo MergeAction.PUSH
        RatingMerge.decide(true, null, null, "1", SyncMode.MIRROR, false).action shouldBeEqualTo
            MergeAction.PULL
        normalizeRating(0).shouldBeNull()
        normalizeRating(6).shouldBeNull()
        normalizeRating(5) shouldBeEqualTo 5
        SyncMode.parse("nonsense") shouldBeEqualTo SyncMode.OFF
        SyncMode.MIRROR.canPush.shouldBeTrue()
        SyncMode.PULL_ONLY.canPush.shouldBeFalse()
    }
}
