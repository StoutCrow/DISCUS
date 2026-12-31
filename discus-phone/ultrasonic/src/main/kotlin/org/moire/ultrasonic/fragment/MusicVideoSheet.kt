/*
 * MusicVideoSheet.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.fragment

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.OpenableColumns
import android.view.View
import android.view.ViewGroup.LayoutParams.MATCH_PARENT
import android.view.ViewGroup.LayoutParams.WRAP_CONTENT
import android.widget.LinearLayout
import android.widget.TextView
import androidx.activity.result.ActivityResultLauncher
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.net.toUri
import androidx.core.widget.NestedScrollView
import androidx.fragment.app.Fragment
import com.google.android.material.R as MaterialR
import com.google.android.material.bottomsheet.BottomSheetDialog
import com.google.android.material.button.MaterialButton
import com.google.android.material.button.MaterialButtonToggleGroup
import com.google.android.material.color.MaterialColors
import org.koin.core.context.GlobalContext
import org.moire.ultrasonic.domain.Track
import org.moire.ultrasonic.service.MusicVideoLink
import org.moire.ultrasonic.service.MusicVideos
import org.moire.ultrasonic.service.PlayableVideo
import org.moire.ultrasonic.service.VideoSourceMode
import org.moire.ultrasonic.subsonic.VideoPlayer
import org.moire.ultrasonic.util.UiUtil.toast
import org.moire.ultrasonic.util.Util

/**
 * Bottom sheet for linking, configuring, and playing a song's music video (local-first, ready
 * for Jellyfin server URLs later).
 */
class MusicVideoSheet(
    private val fragment: Fragment,
    private val track: Track,
    private val musicVideos: MusicVideos = MusicVideos()
) {
    private val context: Context = fragment.requireContext()
    private val pad = (PADDING_DP * context.resources.displayMetrics.density).toInt()
    private val smallGap = (SMALL_GAP_DP * context.resources.displayMetrics.density).toInt()

    fun show() {
        val dialog = BottomSheetDialog(context)
        val body = LinearLayout(context).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(pad, pad / 2, pad, pad)
        }
        dialog.setContentView(NestedScrollView(context).apply { addView(body) })

        var launcher: ActivityResultLauncher<Array<String>>? = null
        val refresh: () -> Unit = {
            renderContent(dialog, body) {
                launcher?.launch(arrayOf("video/*"))
            }
        }

        launcher = fragment.requireActivity().activityResultRegistry.register(
            "music_video_picker_${System.identityHashCode(this)}",
            ActivityResultContracts.OpenDocument()
        ) { uri ->
            if (uri != null) {
                takePersistableReadPermission(uri)
                musicVideos.setLocalUri(track, uri.toString())
                refresh()
            }
        }

        dialog.setOnDismissListener { launcher.unregister() }
        refresh()
        dialog.show()
    }

    private fun renderContent(
        dialog: BottomSheetDialog,
        body: LinearLayout,
        onPickLocal: () -> Unit
    ) {
        body.removeAllViews()
        val key = MusicVideos.songKey(track)
        val link = musicVideos.get(key)

        val songTitle = track.title?.takeIf { it.isNotBlank() } ?: "Unknown track"
        val artistName = track.artist?.takeIf { it.isNotBlank() }
        addHeading(body, "Music video", MaterialR.attr.textAppearanceTitleLarge)
        addBodyText(
            body,
            if (artistName != null) "$songTitle — $artistName" else songTitle,
            quiet = false
        )
        addBodyText(body, "Canonical link: $key", quiet = true)
        addBodyText(body, formatLinkStatus(link), quiet = true)

        addHeading(body, "Source mode", MaterialR.attr.textAppearanceTitleSmall)
        val modeGroup = MaterialButtonToggleGroup(context).apply {
            isSingleSelection = true
            isSelectionRequired = true
        }
        val modeButtons = linkedMapOf<VideoSourceMode, MaterialButton>()
        val modes = listOf(
            VideoSourceMode.LOCAL to "Local",
            VideoSourceMode.SERVER to "Server (Jellyfin later)",
            VideoSourceMode.BOTH to "Both — Local first"
        )
        modes.forEach { (mode, label) ->
            modeButtons[mode] = MaterialButton(
                context,
                null,
                MaterialR.attr.materialButtonOutlinedStyle
            ).apply {
                text = label
                id = View.generateViewId()
                modeGroup.addView(this)
            }
        }
        val activeMode = link?.mode ?: VideoSourceMode.BOTH
        modeButtons[activeMode]?.let { modeGroup.check(it.id) }
        modeGroup.addOnButtonCheckedListener { _, checkedId, isChecked ->
            if (!isChecked) return@addOnButtonCheckedListener
            val chosen = modeButtons.entries.firstOrNull { it.value.id == checkedId }?.key
                ?: return@addOnButtonCheckedListener
            musicVideos.setMode(track, chosen)
        }
        body.addView(
            modeGroup,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        val pickButton = MaterialButton(
            context,
            null,
            MaterialR.attr.materialButtonOutlinedStyle
        ).apply {
            text = "Pick video on phone..."
            setOnClickListener { onPickLocal() }
        }
        body.addView(
            pickButton,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = pad / 2 }
        )

        val playable = musicVideos.resolvePlayable(
            key,
            canReachLocal = isLocalUriReadable(link?.localUri),
            canReachServer = Util.hasUsableNetwork()
        )
        val playButton = MaterialButton(context).apply {
            text = "Play music video"
            isEnabled = playable != null
            setOnClickListener {
                val resolved = musicVideos.resolvePlayable(
                    key,
                    canReachLocal = isLocalUriReadable(musicVideos.get(key)?.localUri),
                    canReachServer = Util.hasUsableNetwork()
                )
                if (resolved == null) {
                    fragment.toast("No playable music video source available")
                    return@setOnClickListener
                }
                val videoPlayer: VideoPlayer = GlobalContext.get().get()
                videoPlayer.playUri(
                    context = context,
                    uriString = resolved.target,
                    isLocal = resolved is PlayableVideo.Local
                )
                dialog.dismiss()
            }
        }
        body.addView(
            playButton,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )

        if (link != null && (link.localUri != null || link.serverUrl != null)) {
            val unlinkButton = MaterialButton(
                context,
                null,
                MaterialR.attr.materialButtonOutlinedStyle
            ).apply {
                text = "Unlink"
                setOnClickListener {
                    musicVideos.unlink(key)
                    renderContent(dialog, body, onPickLocal)
                }
            }
            body.addView(
                unlinkButton,
                LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
            )
        }
    }

    private fun takePersistableReadPermission(uri: Uri) {
        try {
            context.contentResolver.takePersistableUriPermission(
                uri,
                Intent.FLAG_GRANT_READ_URI_PERMISSION
            )
        } catch (_: SecurityException) {
            // Some document providers do not grant persistable permissions.
        }
    }

    private fun isLocalUriReadable(uriString: String?): Boolean {
        if (uriString.isNullOrBlank()) return false
        return try {
            context.contentResolver.openAssetFileDescriptor(uriString.toUri(), "r")?.use { true }
                ?: false
        } catch (_: Exception) {
            false
        }
    }

    private fun formatLinkStatus(link: MusicVideoLink?): String {
        if (link == null || (link.localUri == null && link.serverUrl == null)) {
            return "No video linked yet."
        }
        val parts = mutableListOf<String>()
        link.localUri?.let { uriStr ->
            val name = queryDisplayName(uriStr.toUri()) ?: uriStr
            parts += "Local: $name"
        }
        link.serverUrl?.let { url ->
            parts += "Server: $url"
        }
        return parts.joinToString("\n")
    }

    private fun queryDisplayName(uri: Uri): String? = try {
        context.contentResolver.query(
            uri,
            arrayOf(OpenableColumns.DISPLAY_NAME),
            null,
            null,
            null
        )?.use { cursor ->
            if (cursor.moveToFirst()) {
                val idx = cursor.getColumnIndex(OpenableColumns.DISPLAY_NAME)
                if (idx >= 0) cursor.getString(idx) else null
            } else {
                null
            }
        }
    } catch (_: Exception) {
        null
    }

    private fun addHeading(body: LinearLayout, text: String, attr: Int) {
        val view = TextView(context).apply {
            this.text = text
            setTextAppearance(resolveAttr(attr))
        }
        body.addView(
            view,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = pad / 2 }
        )
    }

    private fun addBodyText(body: LinearLayout, text: String, quiet: Boolean): TextView {
        val view = TextView(context).apply {
            this.text = text
            if (quiet) {
                setTextColor(
                    MaterialColors.getColor(this, MaterialR.attr.colorOnSurfaceVariant)
                )
            }
        }
        body.addView(
            view,
            LinearLayout.LayoutParams(MATCH_PARENT, WRAP_CONTENT).apply { topMargin = smallGap }
        )
        return view
    }

    private fun resolveAttr(attr: Int): Int {
        val out = android.util.TypedValue()
        context.theme.resolveAttribute(attr, out, true)
        return out.resourceId
    }

    private companion object {
        const val PADDING_DP = 20
        const val SMALL_GAP_DP = 8
    }
}
