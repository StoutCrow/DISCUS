/*
 * ScanCamera.kt
 * Copyright (C) 2009-2026 Ultrasonic developers
 *
 * Distributed under terms of the GNU GPLv3 license.
 */

package org.moire.ultrasonic.discs

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.ImageFormat
import android.graphics.Matrix
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraAccessException
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CaptureRequest
import android.media.ImageReader
import android.os.Handler
import android.os.HandlerThread
import android.util.Size
import android.view.Surface
import android.view.TextureView
import kotlin.math.abs
import timber.log.Timber

/**
 * The camera on the back, shown in [view], which stands upright. [onCode] hears a barcode on the
 * main thread once two pictures in a row show the same one; then it waits for [readOn].
 */
class ScanCamera(
    context: Context,
    private val view: TextureView,
    private val onCode: (String) -> Unit,
    private val onFailed: () -> Unit
) {
    private val manager = context.getSystemService(CameraManager::class.java)
    private var thread: HandlerThread? = null
    private var camera: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var reader: ImageReader? = null
    private var request: CaptureRequest.Builder? = null
    private var last: String? = null

    @Volatile
    private var reading = true

    var torch = false
        set(on) {
            field = on
            repeatRequest()
        }

    fun readOn() {
        last = null
        reading = true
    }

    fun start() {
        if (thread != null) return
        thread = HandlerThread("barcodes").apply { start() }
        if (view.isAvailable) open()
        view.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(texture: SurfaceTexture, w: Int, h: Int) = open()
            override fun onSurfaceTextureSizeChanged(texture: SurfaceTexture, w: Int, h: Int) =
                fit()
            override fun onSurfaceTextureDestroyed(texture: SurfaceTexture) = true
            override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit
        }
    }

    fun stop() {
        view.surfaceTextureListener = null
        session?.close()
        camera?.close()
        reader?.close()
        thread?.quitSafely()
        session = null
        camera = null
        reader = null
        request = null
        thread = null
    }

    @SuppressLint("MissingPermission") // who starts it has asked
    private fun open() {
        val handler = Handler((thread ?: return).looper)
        try {
            val id = manager.cameraIdList.firstOrNull {
                manager.getCameraCharacteristics(it)[CameraCharacteristics.LENS_FACING] ==
                    CameraCharacteristics.LENS_FACING_BACK
            } ?: return onFailed()
            val size = manager.getCameraCharacteristics(id)[
                CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP
            ]?.getOutputSizes(ImageFormat.YUV_420_888)
                ?.minByOrNull { abs(it.width * it.height - WIDTH * HEIGHT) } ?: return onFailed()
            reader = ImageReader.newInstance(size.width, size.height, ImageFormat.YUV_420_888, 2)
                .apply { setOnImageAvailableListener(::look, handler) }
            view.surfaceTexture?.setDefaultBufferSize(size.width, size.height)
            shown = size
            fit()
            manager.openCamera(id, opened, Handler(view.context.mainLooper))
        } catch (e: CameraAccessException) {
            Timber.w(e, "The camera can't be used")
            onFailed()
        }
    }

    private var shown = Size(WIDTH, HEIGHT)

    /** The picture fills the view, and loses what is too much at two sides. */
    private fun fit() {
        val wide = view.width.toFloat()
        val high = view.height.toFloat()
        if (wide == 0f || high == 0f) return
        // The sensor lies on its side.
        val scale = maxOf(wide / shown.height, high / shown.width)
        view.setTransform(
            Matrix().apply {
                setScale(
                    shown.height * scale / wide,
                    shown.width * scale / high,
                    wide / 2,
                    high / 2
                )
            }
        )
    }

    private val opened = object : CameraDevice.StateCallback() {
        override fun onOpened(device: CameraDevice) {
            val texture = view.surfaceTexture
            val pictures = reader
            if (thread == null || texture == null || pictures == null) return device.close()
            camera = device
            show(device, Surface(texture), pictures.surface)
        }

        override fun onDisconnected(device: CameraDevice) = device.close()

        override fun onError(device: CameraDevice, error: Int) {
            Timber.w("The camera stopped with error %d", error)
            device.close()
            onFailed()
        }
    }

    @Suppress("DEPRECATION") // what replaces it needs Android 9
    private fun show(device: CameraDevice, screen: Surface, pictures: Surface) {
        try {
            request = device.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW).apply {
                addTarget(screen)
                addTarget(pictures)
                set(
                    CaptureRequest.CONTROL_AF_MODE,
                    CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE
                )
            }
            device.createCaptureSession(listOf(screen, pictures), ready, null)
        } catch (e: CameraAccessException) {
            Timber.w(e, "The camera can't be used")
            onFailed()
        }
    }

    private val ready = object : CameraCaptureSession.StateCallback() {
        override fun onConfigured(configured: CameraCaptureSession) {
            if (camera == null) return
            session = configured
            repeatRequest()
        }

        override fun onConfigureFailed(failed: CameraCaptureSession) = onFailed()
    }

    private fun repeatRequest() {
        val wish = request ?: return
        wish[CaptureRequest.FLASH_MODE] =
            if (torch) CaptureRequest.FLASH_MODE_TORCH else CaptureRequest.FLASH_MODE_OFF
        try {
            session?.setRepeatingRequest(wish.build(), null, null)
        } catch (e: CameraAccessException) {
            Timber.w(e, "The camera went away")
        } catch (e: IllegalStateException) {
            Timber.i(e, "The camera was just closed")
        }
    }

    private fun look(from: ImageReader) {
        val picture = try {
            from.acquireLatestImage()
        } catch (e: IllegalStateException) {
            Timber.i(e, "The camera was just closed")
            null
        } ?: return
        val grey = picture.use {
            if (!reading) return
            val plane = it.planes[0]
            val bytes = ByteArray(plane.buffer.remaining()).also(plane.buffer::get)
            GreyPicture(bytes, it.width, it.height, plane.rowStride)
        }
        val code = BarcodeReader.read(grey) ?: return
        if (code == last) {
            reading = false
            view.post { onCode(code) }
        }
        last = code
    }

    private companion object {
        const val WIDTH = 1280
        const val HEIGHT = 720
    }
}
