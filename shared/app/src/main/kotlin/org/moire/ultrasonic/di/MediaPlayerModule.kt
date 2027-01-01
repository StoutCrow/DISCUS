package org.moire.ultrasonic.di

import android.content.Context
import org.koin.android.ext.koin.androidContext
import org.koin.core.module.dsl.viewModel
import org.koin.dsl.module
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.model.NowPlayingViewModel
import org.moire.ultrasonic.model.PlayerViewModel
import org.moire.ultrasonic.service.DefaultMediaControllerProvider
import org.moire.ultrasonic.service.ExternalStorageMonitor
import org.moire.ultrasonic.service.MediaControllerProvider
import org.moire.ultrasonic.service.MediaPlayerManager
import org.moire.ultrasonic.service.PlaybackQueueActions
import org.moire.ultrasonic.service.PlaybackRepository
import org.moire.ultrasonic.service.PlaybackStateSerializer
import org.moire.ultrasonic.service.RatingManager
import org.moire.ultrasonic.service.Taste
import org.moire.ultrasonic.subsonic.NetworkAndStorageChecker
import org.moire.ultrasonic.subsonic.ShareHandler
import org.moire.ultrasonic.sync.RatingSync
import org.moire.ultrasonic.sync.ServerConfigSource

/**
 * This Koin module contains the registration of classes related to the media player
 */
val mediaPlayerModule = module {

    // These are dependency-free
    single { PlaybackStateSerializer(androidContext()) }
    single { ExternalStorageMonitor() }
    single { NetworkAndStorageChecker(get()) }
    single { ShareHandler(get()) }

    single<MediaControllerProvider> { DefaultMediaControllerProvider(get()) }
    single<PlaybackRepository> { MediaPlayerManager(get()) }
    single {
        val taste = lazy { get<Taste>() }
        PlaybackQueueActions(get(), taste = { taste.value.book.value })
    }
    // createdAtStart: the RatingManager has to listen for rating events from the beginning.
    single(createdAtStart = true) {
        // The overlay is resolved lazily: opening its database must not slow down app start.
        RatingManager(
            get(),
            sync = lazy { get<RatingSync>() },
            configs = lazy { get<ServerConfigSource>() },
            activeServerId = { get<ActiveServerProvider>().getSelectedServerId() },
            isOffline = { get<ActiveServerProvider>().isOffline() },
            taste = lazy { get<Taste>() }
        )
    }
    viewModel { NowPlayingViewModel(get()) }
    viewModel { PlayerViewModel(get()) }
}
