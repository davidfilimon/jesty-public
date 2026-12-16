package com.jesty.android

import android.app.PendingIntent
import android.content.Intent
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.ForwardingPlayer
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService

/// Hosts the shared ExoPlayer for the app. Running it in a MediaSessionService
/// keeps audio alive when the screen locks or the app goes to the background and
/// publishes the media notification plus lock-screen / Bluetooth controls.
class PlaybackService : MediaSessionService() {
    private var mediaSession: MediaSession? = null
    private var exoPlayer: ExoPlayer? = null

    override fun onCreate() {
        super.onCreate()
        val audioAttributes = AudioAttributes.Builder()
            .setUsage(C.USAGE_MEDIA)
            .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
            .build()
        val player = ExoPlayer.Builder(this)
            // Pause for calls, other apps taking audio focus, and when headphones
            // are unplugged (becoming noisy) instead of playing over them.
            .setAudioAttributes(audioAttributes, true)
            .setHandleAudioBecomingNoisy(true)
            .build()
        exoPlayer = player
        val sessionActivity = PendingIntent.getActivity(
            this,
            0,
            Intent(this, MainActivity::class.java).apply {
                flags = Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP
            },
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )
        val forwardingPlayer = JestyForwardingPlayer(player)
        PlaybackBridge.setOnCommandsChanged { forwardingPlayer.notifyCommandsChanged() }
        mediaSession = MediaSession.Builder(this, forwardingPlayer)
            .setSessionActivity(sessionActivity)
            .build()
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? =
        mediaSession

    /// Swiping the app away stops the service unless music is still playing.
    override fun onTaskRemoved(rootIntent: Intent?) {
        val player = mediaSession?.player
        if (player == null
            || !player.playWhenReady
            || player.mediaItemCount == 0
            || player.playbackState == Player.STATE_ENDED
        ) {
            stopSelf()
        }
    }

    override fun onDestroy() {
        PlaybackBridge.setOnCommandsChanged(null)
        mediaSession?.release()
        mediaSession = null
        exoPlayer?.release()
        exoPlayer = null
        super.onDestroy()
    }
}

/// ExoPlayer only holds the current MediaItem, while the queue lives in the UI
/// PlayerController. This forwarding player exposes Next/Previous to the media
/// session (lock screen, Bluetooth headsets, Android Auto) and routes them to
/// the real queue owner through PlaybackBridge.
private class JestyForwardingPlayer(player: Player) : ForwardingPlayer(player) {
    private val nextCommands = intArrayOf(
        Player.COMMAND_SEEK_TO_NEXT,
        Player.COMMAND_SEEK_TO_NEXT_MEDIA_ITEM,
    )
    private val previousCommands = intArrayOf(
        Player.COMMAND_SEEK_TO_PREVIOUS,
        Player.COMMAND_SEEK_TO_PREVIOUS_MEDIA_ITEM,
    )
    private val listenerProxies = mutableMapOf<Player.Listener, Player.Listener>()

    override fun addListener(listener: Player.Listener) {
        val proxy = object : Player.Listener by listener {
            override fun onAvailableCommandsChanged(availableCommands: Player.Commands) {
                listener.onAvailableCommandsChanged(this@JestyForwardingPlayer.availableCommands)
            }
        }
        synchronized(listenerProxies) { listenerProxies[listener] = proxy }
        super.addListener(proxy)
    }

    override fun removeListener(listener: Player.Listener) {
        val proxy = synchronized(listenerProxies) { listenerProxies.remove(listener) }
        if (proxy != null) super.removeListener(proxy)
    }

    /// ForwardingPlayer relays onAvailableCommandsChanged with ExoPlayer's
    /// single-item commands, so MediaSession is told about our overrides instead.
    fun notifyCommandsChanged() {
        val commands = availableCommands
        val snapshot = synchronized(listenerProxies) { listenerProxies.values.toList() }
        for (proxy in snapshot) {
            proxy.onAvailableCommandsChanged(commands)
        }
    }

    override fun isCommandAvailable(command: Int): Boolean =
        availableCommands.contains(command)

    override fun getAvailableCommands(): Player.Commands {
        val builder = super.getAvailableCommands().buildUpon()
        for (command in nextCommands) {
            if (PlaybackBridge.canSkipNext) {
                builder.add(command)
            } else {
                builder.remove(command)
            }
        }
        for (command in previousCommands) {
            if (PlaybackBridge.canSkipPrevious) {
                builder.add(command)
            } else {
                builder.remove(command)
            }
        }
        return builder.build()
    }

    override fun hasNextMediaItem(): Boolean =
        PlaybackBridge.canSkipNext || super.hasNextMediaItem()

    override fun hasPreviousMediaItem(): Boolean =
        PlaybackBridge.canSkipPrevious || super.hasPreviousMediaItem()

    override fun seekToNext() {
        if (PlaybackBridge.canSkipNext) PlaybackBridge.next() else super.seekToNext()
    }

    override fun seekToNextMediaItem() {
        if (PlaybackBridge.canSkipNext) PlaybackBridge.next() else super.seekToNextMediaItem()
    }

    override fun seekToPrevious() {
        if (PlaybackBridge.canSkipPrevious) PlaybackBridge.previous() else super.seekToPrevious()
    }

    override fun seekToPreviousMediaItem() {
        if (PlaybackBridge.canSkipPrevious) PlaybackBridge.previous() else super.seekToPreviousMediaItem()
    }
}
