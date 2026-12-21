package org.moire.ultrasonic.di

import org.koin.android.ext.koin.androidContext
import org.koin.dsl.module
import org.moire.ultrasonic.data.LocalPlaylists
import org.moire.ultrasonic.data.LocalStars
import org.moire.ultrasonic.data.SdCardLibraryDatabase
import org.moire.ultrasonic.data.UnifiedLibraryRepository
import org.moire.ultrasonic.lyrics.LyricsLoader
import org.moire.ultrasonic.service.RadioStarter
import org.moire.ultrasonic.sync.syncModule
import org.moire.ultrasonic.util.SdCardLibraryScanner

/**
 * Registers the SD-card local library feature (docs/local-library-design.md). Kept separate
 * from [applicationModule] since this is additive and independent of server/download state.
 */
val localLibraryModule = module {
    includes(syncModule)
    single { SdCardLibraryDatabase.getInstance().sdCardLibraryDao() }
    single { SdCardLibraryScanner(get()) }
    single { LocalStars() }
    single { UnifiedLibraryRepository(get(), get(), get()) }
    single { LyricsLoader(androidContext(), get(), get()) }
    single { LocalPlaylists(androidContext(), get()) }
    single { RadioStarter(get(), get(), get(), get()) }
}
