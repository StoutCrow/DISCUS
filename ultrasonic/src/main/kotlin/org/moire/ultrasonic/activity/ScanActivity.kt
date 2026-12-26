/*
 * ScanActivity.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.activity

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import android.view.HapticFeedbackConstants
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContract
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.StringRes
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.isVisible
import androidx.core.view.updatePadding
import androidx.lifecycle.lifecycleScope
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.dialog.MaterialAlertDialogBuilder
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.koin.android.ext.android.inject
import org.moire.ultrasonic.R
import org.moire.ultrasonic.api.subsonic.models.AlbumListType
import org.moire.ultrasonic.discs.BarcodeReader
import org.moire.ultrasonic.discs.Disc
import org.moire.ultrasonic.discs.DiscForm
import org.moire.ultrasonic.discs.DiscFormat
import org.moire.ultrasonic.discs.DiscShelf
import org.moire.ultrasonic.discs.ScanCamera
import org.moire.ultrasonic.discs.offer
import org.moire.ultrasonic.domain.Album
import org.moire.ultrasonic.service.LibraryAlbums
import org.moire.ultrasonic.util.SongText
import timber.log.Timber

/**
 * Reads the barcode of a record, CD or tape and says whether it is owned or wanted, also without a
 * network, as in a shop. From there it goes on either list.
 */
/** Only reads a barcode; null when that was given up. */
class ScanCode : ActivityResultContract<Unit, String?>() {
    override fun createIntent(context: Context, input: Unit) =
        Intent(context, ScanActivity::class.java).putExtra(ONLY, true)

    override fun parseResult(resultCode: Int, intent: Intent?) = intent?.getStringExtra(CODE)

    internal companion object {
        const val ONLY = "only_code"
        const val CODE = "code"
    }
}

class ScanActivity : AppCompatActivity() {
    private val shelf: DiscShelf by inject()
    private val libraryAlbums: LibraryAlbums by inject()
    private var albums: List<Album> = emptyList()
    private lateinit var camera: ScanCamera
    private lateinit var text: TextView
    private lateinit var results: ViewGroup
    private lateinit var next: View
    private val isOnlyCode get() = intent.getBooleanExtra(ScanCode.ONLY, false)

    /** The format in the last disc's place: a pile is mostly of one kind. */
    private var format = DiscFormat.CD

    private val permission =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { given ->
            if (given) camera.start() else text.setText(R.string.scan_no_camera)
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        WindowCompat.setDecorFitsSystemWindows(window, false)
        setContentView(R.layout.scan)
        ViewCompat.setOnApplyWindowInsetsListener(findViewById(R.id.scan_page)) { page, insets ->
            val bars = insets.getInsets(
                WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout()
            )
            page.updatePadding(top = bars.top, bottom = bars.bottom)
            insets
        }
        text = findViewById(R.id.scan_text)
        results = findViewById(R.id.scan_results)
        next = findViewById(R.id.scan_next)
        camera = ScanCamera(this, findViewById(R.id.scan_picture), ::onCode) {
            text.setText(R.string.scan_camera_failed)
        }
        findViewById<View>(R.id.scan_close).setOnClickListener { finish() }
        findViewById<MaterialButton>(R.id.scan_light).apply {
            isVisible = packageManager.hasSystemFeature(PackageManager.FEATURE_CAMERA_FLASH)
            addOnCheckedChangeListener { _, on -> camera.torch = on }
        }
        findViewById<View>(R.id.scan_type).setOnClickListener { askForNumber() }
        findViewById<View>(R.id.scan_name).apply {
            isVisible = !isOnlyCode
            setOnClickListener { askForName(null) }
        }
        next.setOnClickListener { scanOn() }
        scanOn()
        lifecycleScope.launch {
            withContext(Dispatchers.IO) { shelf.refresh() }
            albums = libraryAlbums.load(AlbumListType.SORTED_BY_NAME, ALBUMS)
        }
        if (!mayUseCamera()) permission.launch(Manifest.permission.CAMERA)
    }

    private fun mayUseCamera() = ContextCompat.checkSelfPermission(
        this,
        Manifest.permission.CAMERA
    ) == PackageManager.PERMISSION_GRANTED

    override fun onResume() {
        super.onResume()
        if (mayUseCamera()) camera.start()
    }

    override fun onPause() {
        camera.stop()
        super.onPause()
    }

    private fun scanOn() {
        results.removeAllViews()
        next.isVisible = false
        text.setText(R.string.scan_hint)
        camera.readOn()
    }

    private fun onCode(code: String) {
        text.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
        if (isOnlyCode) {
            setResult(RESULT_OK, Intent().putExtra(ScanCode.CODE, code))
            finish()
            return
        }
        lifecycleScope.launch {
            val found = withContext(Dispatchers.IO) { shelf.find(code) }
            results.removeAllViews()
            next.isVisible = true
            if (found.isEmpty()) {
                text.text = getString(R.string.scan_unknown, code)
                askForName(code)
                return@launch
            }
            text.text =
                if (found.size == 1) code else getString(R.string.scan_several, code)
            found.forEach(::show)
        }
    }

    private fun askForNumber() {
        val view = View.inflate(this, R.layout.scan_number, null)
        val number = view.findViewById<EditText>(R.id.scan_number)
        MaterialAlertDialogBuilder(this)
            .setTitle(R.string.scan_type)
            .setView(view)
            .setNegativeButton(R.string.common_cancel, null)
            .setPositiveButton(R.string.disc_check) { _, _ ->
                val code = number.text.toString()
                if (BarcodeReader.isValid(code)) {
                    onCode(code)
                } else {
                    text.setText(R.string.scan_wrong_number)
                }
            }
            .show()
        number.requestFocus()
    }

    private fun askForName(code: String?) {
        val empty = Disc(format, "", "", barcode = code)
        DiscForm.show(this, empty, albums, R.string.disc_check) { disc ->
            results.removeAllViews()
            next.isVisible = true
            text.text = disc.barcode.orEmpty()
            show(shelf.about(disc))
        }
    }

    /** One album with what is had of it, and the ways to change that. */
    private fun show(found: DiscShelf.Found) {
        val view = layoutInflater.inflate(R.layout.scan_album, results, false)
        results.addView(view)
        var disc = found.disc
        if (!found.sureOfFormat) disc = disc.copy(format = format)
        val answer = view.findViewById<TextView>(R.id.scan_answer)
        val own = view.findViewById<View>(R.id.scan_own)
        val want = view.findViewById<View>(R.id.scan_want)
        view.findViewById<TextView>(R.id.scan_album).text = disc.album
        view.findViewById<TextView>(R.id.scan_artist).text =
            SongText.line(SongText.artists(disc.artist), disc.year?.toString())

        fun fill() {
            val now = shelf.about(disc)
            answer.text = answer(now)
            own.isEnabled = disc.format !in now.owned
            want.isEnabled = disc.format !in now.owned && disc.format !in now.wanted
        }
        view.findViewById<MaterialButtonToggleGroup>(R.id.disc_formats).offer(disc.format) {
            // The release that was found is one of the other format.
            disc = disc.copy(format = it, releaseId = null)
            fill()
        }
        own.setOnClickListener { save({ shelf.own(disc) }, disc, ::fill) }
        want.setOnClickListener { save({ shelf.wish(disc) }, disc, ::fill) }
        fill()
    }

    private fun save(change: () -> Unit, disc: Disc, then: () -> Unit) {
        format = disc.format
        lifecycleScope.launch {
            try {
                withContext(Dispatchers.IO) { change() }
                then()
            } catch (e: IOException) {
                Timber.w(e, "A disc could not be saved")
                text.setText(R.string.disc_not_saved)
            }
        }
    }

    private fun answer(found: DiscShelf.Found): String {
        fun say(@StringRes line: Int, formats: List<DiscFormat>) = formats
            .takeIf { it.isNotEmpty() }
            ?.let { all -> getString(line, all.joinToString { getString(it.title) }) }
        return listOfNotNull(
            say(R.string.disc_owned, found.owned),
            say(R.string.disc_wanted, found.wanted)
        ).joinToString("\n").ifEmpty { getString(R.string.disc_not_owned) }
    }

    private companion object {
        const val ALBUMS = 500
    }
}
