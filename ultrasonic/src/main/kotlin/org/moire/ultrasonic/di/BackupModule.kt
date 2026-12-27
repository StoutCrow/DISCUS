/*
 * BackupModule.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.di

import android.os.Build
import androidx.core.net.toUri
import java.io.File
import org.koin.android.ext.koin.androidContext
import org.koin.dsl.module
import org.moire.ultrasonic.audiofx.EqualizerController
import org.moire.ultrasonic.backup.BackupMaker
import org.moire.ultrasonic.backup.BackupServer
import org.moire.ultrasonic.backup.Backups
import org.moire.ultrasonic.backup.PhoneData
import org.moire.ultrasonic.backup.PhoneSettings
import org.moire.ultrasonic.backup.Restore
import org.moire.ultrasonic.backup.RestorePlanner
import org.moire.ultrasonic.backup.WidgetCopies
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.discs.DiscDevice
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.provider.UltrasonicAppWidgetProvider
import org.moire.ultrasonic.service.AllSongs
import org.moire.ultrasonic.service.HistorySharing
import org.moire.ultrasonic.service.MusicServiceFactory
import org.moire.ultrasonic.service.RatingManager
import org.moire.ultrasonic.service.SharedHistory
import org.moire.ultrasonic.service.UltrasonicBus
import org.moire.ultrasonic.util.DocumentHistoryFolder
import org.moire.ultrasonic.util.Settings

val backupModule = module {
    single { PhoneData(get(), get(), get(), get(), get(), get(), get(), get()) }
    single { PhoneSettings(WidgetCopies.OnHomeScreen(androidContext())) { Settings.preferences } }
    single {
        val servers = get<ActiveServerProvider>()
        BackupServer(
            id = { servers.getSelectedServerId().takeUnless { servers.isOffline() } },
            user = { servers.getActiveServer().userName },
            service = { get<MusicServiceFactory>().getMusicService() },
            songs = { get<AllSongs>().onServer() }
        )
    }
    single {
        val history = get<SharedHistory>()
        val ratings = get<RatingManager>()
        Backups(
            androidContext(),
            folder = {
                HistorySharing.folder.takeIf { it.isNotEmpty() }?.let {
                    DocumentHistoryFolder(
                        androidContext(),
                        it.toUri(),
                        DocumentHistoryFolder.BACKUPS,
                        writes = true
                    )
                }
            },
            BackupMaker(
                get(),
                get(),
                get(),
                DiscDevice(HistorySharing::device, Build.MODEL.orEmpty())
            ),
            RestorePlanner(get(), get(), get()) { history.state.value.plays },
            Restore(
                get(),
                get(),
                get(),
                rate = { update ->
                    ratings.process(update).also { if (it) ratings.clearMark(update) }
                },
                notes = File(androidContext().filesDir, "restore-undo.jsonl")
            ),
            onChanged = { settings ->
                history.refresh()
                UltrasonicAppWidgetProvider.refresh(androidContext())
                // What runs would write its old sound over the restored one.
                EqualizerController.get().value?.loadSettings()
                if (settings) UltrasonicBus.publishThemeChanged()
            }
        )
    }
}
