package com.jesty.android

import android.os.Handler
import android.os.Looper
import java.lang.ref.WeakReference

/// Implemented by the UI-side PlayerController that owns the queue and play log.
interface PlaybackBridgeController {
    fun skipToNext()
    fun skipToPrevious()
}

/// Process-wide bridge between the MediaSession in PlaybackService and the
/// queue-owning PlayerController. The forwarding player advertises Next/Previous
/// to SystemUI, Bluetooth and Android Auto while a controllable queue is
/// attached, and runs the commands on the main thread.
object PlaybackBridge {
    private val mainHandler = Handler(Looper.getMainLooper())
    private var controller: WeakReference<PlaybackBridgeController>? = null

    @Volatile
    var canSkipNext: Boolean = false
        private set

    @Volatile
    var canSkipPrevious: Boolean = false
        private set

    fun update(owner: PlaybackBridgeController, next: Boolean, previous: Boolean) {
        controller = WeakReference(owner)
        canSkipNext = next
        canSkipPrevious = previous
    }

    fun detach(owner: PlaybackBridgeController) {
        if (controller?.get() === owner) {
            controller = null
            canSkipNext = false
            canSkipPrevious = false
        }
    }

    fun next() {
        val owner = controller?.get() ?: return
        mainHandler.post {
            if (controller?.get() === owner) {
                owner.skipToNext()
            }
        }
    }

    fun previous() {
        val owner = controller?.get() ?: return
        mainHandler.post {
            if (controller?.get() === owner) {
                owner.skipToPrevious()
            }
        }
    }
}
