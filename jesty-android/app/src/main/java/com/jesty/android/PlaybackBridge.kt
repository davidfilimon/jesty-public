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
    private var onCommandsChanged: (() -> Unit)? = null

    @Volatile
    var canSkipNext: Boolean = false
        private set

    @Volatile
    var canSkipPrevious: Boolean = false
        private set

    fun setOnCommandsChanged(listener: (() -> Unit)?) {
        onCommandsChanged = listener
    }

    fun update(owner: PlaybackBridgeController, next: Boolean, previous: Boolean) {
        val changed = canSkipNext != next || canSkipPrevious != previous
        controller = WeakReference(owner)
        canSkipNext = next
        canSkipPrevious = previous
        if (changed) notifyCommandsChanged()
    }

    fun detach(owner: PlaybackBridgeController) {
        if (controller?.get() === owner) {
            val changed = canSkipNext || canSkipPrevious
            controller = null
            canSkipNext = false
            canSkipPrevious = false
            if (changed) notifyCommandsChanged()
        }
    }

    /// MediaSession caches the commands of the wrapped player, so it has to be
    /// told when the queue ownership changes even if ExoPlayer itself emits
    /// nothing (its single MediaItem never changes).
    private fun notifyCommandsChanged() {
        mainHandler.post { onCommandsChanged?.invoke() }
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
