/*
 * ReleaseFilter.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.tv

import androidx.annotation.StringRes
import org.moire.ultrasonic.R
import org.moire.ultrasonic.util.ReleaseKind

/** The choices above lists of albums. */
enum class ReleaseFilter(@param:StringRes val labelRes: Int) {
    ALL(R.string.tv_filter_all),
    ALBUMS(R.string.tv_filter_albums),
    EPS(R.string.tv_filter_eps),
    SINGLES(R.string.tv_filter_singles);

    /** What nothing is known about counts as an album: most are. */
    fun matches(kind: ReleaseKind?): Boolean = when (this) {
        ALL -> true
        ALBUMS -> kind != ReleaseKind.EP && kind != ReleaseKind.SINGLE
        EPS -> kind == ReleaseKind.EP
        SINGLES -> kind == ReleaseKind.SINGLE
    }
}
