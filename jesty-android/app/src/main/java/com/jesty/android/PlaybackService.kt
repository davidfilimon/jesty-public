package com.jesty.android

import android.app.PendingIntent
import android.content.Intent
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.DeviceInfo
import androidx.media3.common.ForwardingPlayer
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.Metadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.common.Timeline
import androidx.media3.common.TrackSelectionParameters
import androidx.media3.common.Tracks
import androidx.media3.common.VideoSize
import androidx.media3.common.text.Cue
import androidx.media3.common.text.CueGroup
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
        // Pause for calls, other apps taking audio focus, and when headphones
        // are unplugged (becoming noisy) instead of playing over them.
        val player = JestyAudioEngine.createExoPlayer(
            context = this,
            audioAttributes = audioAttributes,
            handleAudioFocus = true,
            handleAudioBecomingNoisy = true,
        )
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

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? {
        // The service is exported so system media controls can reach it, but an
        // arbitrary installed app must not be able to control playback.
        val trusted = controllerInfo.isTrusted
            || controllerInfo.packageName == packageName
            || controllerInfo.packageName == "com.android.systemui"
            || controllerInfo.packageName == "com.android.bluetooth"
        return if (trusted) mediaSession else null
    }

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

/// Forwards every Player.Listener callback explicitly. Kotlin's interface
/// delegation does not override Java default methods, so a `by listener` proxy
/// silently drops all playback/state callbacks before they reach MediaSession.
@Suppress("DEPRECATION", "OVERRIDE_DEPRECATION")
private class JestyForwardingListener(
    private val owner: JestyForwardingPlayer,
    private val listener: Player.Listener,
) : Player.Listener {
    override fun onEvents(player: Player, events: Player.Events) = listener.onEvents(owner, events)
    override fun onTimelineChanged(timeline: Timeline, reason: Int) = listener.onTimelineChanged(timeline, reason)
    override fun onMediaItemTransition(mediaItem: MediaItem?, reason: Int) = listener.onMediaItemTransition(mediaItem, reason)
    override fun onTracksChanged(tracks: Tracks) = listener.onTracksChanged(tracks)
    override fun onMediaMetadataChanged(mediaMetadata: MediaMetadata) = listener.onMediaMetadataChanged(mediaMetadata)
    override fun onPlaylistMetadataChanged(mediaMetadata: MediaMetadata) = listener.onPlaylistMetadataChanged(mediaMetadata)
    override fun onIsLoadingChanged(isLoading: Boolean) = listener.onIsLoadingChanged(isLoading)
    override fun onLoadingChanged(isLoading: Boolean) = listener.onLoadingChanged(isLoading)
    override fun onAvailableCommandsChanged(availableCommands: Player.Commands) =
        listener.onAvailableCommandsChanged(owner.availableCommands)
    override fun onTrackSelectionParametersChanged(parameters: TrackSelectionParameters) =
        listener.onTrackSelectionParametersChanged(parameters)
    override fun onPlayerStateChanged(playWhenReady: Boolean, playbackState: Int) =
        listener.onPlayerStateChanged(playWhenReady, playbackState)
    override fun onPlaybackStateChanged(playbackState: Int) = listener.onPlaybackStateChanged(playbackState)
    override fun onPlayWhenReadyChanged(playWhenReady: Boolean, reason: Int) =
        listener.onPlayWhenReadyChanged(playWhenReady, reason)
    override fun onPlaybackSuppressionReasonChanged(playbackSuppressionReason: Int) =
        listener.onPlaybackSuppressionReasonChanged(playbackSuppressionReason)
    override fun onIsPlayingChanged(isPlaying: Boolean) = listener.onIsPlayingChanged(isPlaying)
    override fun onRepeatModeChanged(repeatMode: Int) = listener.onRepeatModeChanged(repeatMode)
    override fun onShuffleModeEnabledChanged(shuffleModeEnabled: Boolean) =
        listener.onShuffleModeEnabledChanged(shuffleModeEnabled)
    override fun onPlayerError(error: PlaybackException) = listener.onPlayerError(error)
    override fun onPlayerErrorChanged(error: PlaybackException?) = listener.onPlayerErrorChanged(error)
    override fun onPositionDiscontinuity(reason: Int) = listener.onPositionDiscontinuity(reason)
    override fun onPositionDiscontinuity(
        oldPosition: Player.PositionInfo,
        newPosition: Player.PositionInfo,
        reason: Int,
    ) = listener.onPositionDiscontinuity(oldPosition, newPosition, reason)
    override fun onPlaybackParametersChanged(playbackParameters: PlaybackParameters) =
        listener.onPlaybackParametersChanged(playbackParameters)
    override fun onSeekBackIncrementChanged(seekBackIncrementMs: Long) =
        listener.onSeekBackIncrementChanged(seekBackIncrementMs)
    override fun onSeekForwardIncrementChanged(seekForwardIncrementMs: Long) =
        listener.onSeekForwardIncrementChanged(seekForwardIncrementMs)
    override fun onMaxSeekToPreviousPositionChanged(maxSeekToPreviousPositionMs: Long) =
        listener.onMaxSeekToPreviousPositionChanged(maxSeekToPreviousPositionMs)
    override fun onAudioSessionIdChanged(audioSessionId: Int) = listener.onAudioSessionIdChanged(audioSessionId)
    override fun onAudioAttributesChanged(audioAttributes: AudioAttributes) =
        listener.onAudioAttributesChanged(audioAttributes)
    override fun onVolumeChanged(volume: Float) = listener.onVolumeChanged(volume)
    override fun onSkipSilenceEnabledChanged(skipSilenceEnabled: Boolean) =
        listener.onSkipSilenceEnabledChanged(skipSilenceEnabled)
    override fun onDeviceInfoChanged(deviceInfo: DeviceInfo) = listener.onDeviceInfoChanged(deviceInfo)
    override fun onDeviceVolumeChanged(volume: Int, muted: Boolean) =
        listener.onDeviceVolumeChanged(volume, muted)
    override fun onVideoSizeChanged(videoSize: VideoSize) = listener.onVideoSizeChanged(videoSize)
    override fun onSurfaceSizeChanged(width: Int, height: Int) = listener.onSurfaceSizeChanged(width, height)
    override fun onRenderedFirstFrame() = listener.onRenderedFirstFrame()
    override fun onCues(cues: MutableList<Cue>) = listener.onCues(cues)
    override fun onCues(cueGroup: CueGroup) = listener.onCues(cueGroup)
    override fun onMetadata(metadata: Metadata) = listener.onMetadata(metadata)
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
        val proxy = JestyForwardingListener(this, listener)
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

    // Lock-screen / Bluetooth Play, Pause and Seek must go through the queue
    // owner so party guests and crossfade/Radio DJ decks follow them too.
    override fun play() {
        if (PlaybackBridge.systemPlay()) return
        super.play()
    }

    override fun pause() {
        if (PlaybackBridge.systemPause()) return
        super.pause()
    }

    override fun seekTo(positionMs: Long) {
        if (PlaybackBridge.systemSeek(positionMs)) return
        super.seekTo(positionMs)
    }
}
