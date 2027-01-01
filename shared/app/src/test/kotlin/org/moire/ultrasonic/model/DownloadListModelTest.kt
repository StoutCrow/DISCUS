package org.moire.ultrasonic.model

import android.content.Context
import android.content.res.Resources
import android.os.Looper
import androidx.lifecycle.MutableLiveData
import androidx.room.Room
import androidx.test.core.app.ApplicationProvider
import java.io.File
import org.amshove.kluent.shouldBeEqualTo
import org.junit.Test
import org.junit.runner.RunWith
import org.mockito.kotlin.any
import org.mockito.kotlin.anyVararg
import org.mockito.kotlin.mock
import org.mockito.kotlin.whenever
import org.moire.ultrasonic.R
import org.moire.ultrasonic.adapters.SectionBinder.Section
import org.moire.ultrasonic.data.ActiveServerProvider
import org.moire.ultrasonic.data.MetaDatabase
import org.moire.ultrasonic.data.toLocalMediaCatalogEntry
import org.moire.ultrasonic.domain.Identifiable
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.DownloadLists
import org.moire.ultrasonic.service.DownloadManager
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf

@RunWith(RobolectricTestRunner::class)
class DownloadListModelTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()

    @Test
    fun `failed songs come first, then the saved ones, newest first and only if they exist`() {
        val database = Room.inMemoryDatabaseBuilder(context, MetaDatabase::class.java)
            .allowMainThreadQueries().build()
        fun save(id: String, at: Long, exists: Boolean = true) {
            val file = File(context.cacheDir, "$id.mp3")
            if (exists) file.writeText("music")
            database.localMediaCatalogDao().upsert(
                Track(id = id, title = id).toLocalMediaCatalogEntry(1, file.path, true)
                    .copy(lastReconciledAt = at)
            )
        }
        save("old", 1)
        save("new", 2)
        save("gone", 3, exists = false)
        save("failed", 4)

        val servers: ActiveServerProvider = mock()
        whenever(servers.offlineMetaDatabase).thenReturn(database)
        val downloads: DownloadManager = mock()
        val lists = DownloadLists(failed = listOf(Track(id = "failed")))
        whenever(downloads.observableDownloads).thenReturn(MutableLiveData(lists))
        val resources: Resources = mock()
        whenever(resources.getQuantityString(any(), any(), anyVararg())).thenAnswer {
            it.arguments[1].toString()
        }
        val app: Context = mock()
        whenever(app.resources).thenReturn(resources)
        whenever(app.applicationContext).thenReturn(context)

        val model = DownloadListModel(app, servers, mock(), mock(), downloads)
        var rows: List<Identifiable>? = null
        model.page.observeForever { rows = it }
        val end = System.currentTimeMillis() + 10_000
        while (rows == null && System.currentTimeMillis() < end) {
            Thread.sleep(50)
            shadowOf(Looper.getMainLooper()).idle()
        }

        rows!!.map { if (it is Section) it.title else it.id } shouldBeEqualTo listOf(
            R.string.downloads_failed,
            "failed",
            R.string.downloads_saved,
            "new",
            "old"
        )
        database.close()
    }
}
