package com.jesty.android

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.media.AudioManager
import android.media.MediaPlayer
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

enum class UpNextTuner(val id: String, val label: String) {
    All("all", "All"),
    Similar("similar", "Similar"),
    Same("same", "Same type"),
    Familiar("familiar", "Familiar"),
    Discover("discover", "Discover"),
}

private const val RADIO_TAIL = 10
private const val RADIO_DJ_DUCK_RATIO = 0.18f
private const val RADIO_DJ_FADE_IN_MS = 60L

/// UI-side controller for the player living in PlaybackService. A MediaController
/// keeps playback in the foreground service (background audio, lock screen and
/// Bluetooth controls), while the ViewModel still owns the queue and play log.
class PlayerController(private val vm: JestyViewModel, context: Context) : PlaybackBridgeController {
    private val appContext = context.applicationContext
    private val scope = CoroutineScope(Dispatchers.Main + SupervisorJob())
    private var controller: MediaController? = null
    private val pendingActions = mutableListOf<(Player) -> Unit>()

    var currentSong by mutableStateOf<Song?>(null)
        private set
    var queue by mutableStateOf<List<Song>>(emptyList())
        private set
    var queueIndex by mutableIntStateOf(-1)
        private set
    var isPlaying by mutableStateOf(false)
        private set
    var isBuffering by mutableStateOf(false)
        private set
    var position by mutableStateOf(0.0)
        private set
    var duration by mutableStateOf(0.0)
        private set
    var error by mutableStateOf<String?>(null)
        private set
    var isRadio by mutableStateOf(false)
        private set
    var radioStation by mutableStateOf<RadioStation?>(null)
        private set
    var shuffle by mutableStateOf(false)
        private set
    var upNextTuner by mutableStateOf(UpNextTuner.All)
        private set
    var radioDjSpeaking by mutableStateOf(false)
        private set
    var radioDjScript by mutableStateOf<String?>(null)
        private set
    var radioDjVoiceLabel by mutableStateOf<String?>(null)
        private set

    private var originalQueue: List<Song> = emptyList()
    private var baseVolume = 1f
    private var partyHostOnlyAudio = false
    private fun audible(volume: Float): Float = if (partyHostOnlyAudio) 0f else volume
    private var lastGainDb: Double? = null
    private var playGeneration = 0

    private data class PreparedNext(
        val songId: String,
        val url: String,
        val ticket: PlaybackTicket?,
        val gainDb: Double?,
    )

    private data class CrossfadeState(
        val nextIndex: Int,
        val nextSong: Song,
        val nextItem: MediaItem,
        val targetVolume: Float,
        val gainDb: Double?,
        val oldVolume: Float,
    )

    private class PendingHandoff(
        val secondary: ExoPlayer,
        val targetVolume: Float,
        val generation: Int,
    ) {
        var started = false
    }

    private var preparedNext: PreparedNext? = null
    private var prefetchJob: Job? = null
    private var crossfadePlayer: ExoPlayer? = null
    private var crossfadeJob: Job? = null
    private var crossfadeState: CrossfadeState? = null
    private var pendingHandoff: PendingHandoff? = null
    private var noisyReceiverRegistered = false
    private var streamRetrySongId: String? = null
    // Unplugging headphones/Bluetooth during a crossfade or Radio DJ clip must
    // pause both decks, not only the primary ExoPlayer.
    private val noisyReceiver = object : BroadcastReceiver() {
        override fun onReceive(context: Context?, intent: Intent?) {
            if (intent?.action == AudioManager.ACTION_AUDIO_BECOMING_NOISY) {
                handleAudioInterruption()
            }
        }
    }
    // A queue owned by the radio keeps RADIO_TAIL tracks queued after the one
    // playing. Playlists and albums keep their own length until they end.
    private var radioTailMode = false
    // The generation whose tail request is in flight; every skip waits for it
    // instead of starting a second fetch.
    private var tailLoadingGeneration: Int? = null
    private var pendingAdvanceWhenTailReady = false
    private var pendingAdvanceManual = false
    // Liked songs, the library and smart playlists can hold the whole collection.
    // They feed the queue lazily instead of queueing every row at once; the
    // recommendation radio takes over once the local source is exhausted.
    private var localRadioQueue: List<Song> = emptyList()
    private var localRadioCursor = 0
    private var applyingPartyCommand = false
    private var pendingTransferSeek: Double? = null

    private data class PreparedDj(
        val forSongId: String,
        val script: String,
        val voiceLabel: String,
        val bytes: ByteArray,
        val clipId: String? = null,
    )

    private data class HostRadioDjClip(
        val clipId: String,
        val script: String,
        val voiceLabel: String,
        val startedAt: Long,
    )

    private data class GuestRadioDjClip(
        val clipId: String,
        val script: String,
        val voiceLabel: String,
        val positionSeconds: Double,
        val receivedAt: Long,
    )

    private var preparedDj: PreparedDj? = null
    private var hostRadioDj: HostRadioDjClip? = null
    private var guestRadioDj: GuestRadioDjClip? = null
    private var guestRadioDjKey: String? = null
    private var guestRadioDjJob: Job? = null
    private var djPrefetchKey: String? = null
    private var djPrefetchRetryKey: String? = null
    private var djPrefetchRetryAt = 0L
    private var djEligibleSongId: String? = null
    private var songsSinceDj = 0
    private var manualSkipStreak = 0
    private var lastManualSkipAt = 0L
    private var lastStartedSongId: String? = null
    private var djSettleJob: Job? = null
    private var djDuckFactor = 1f
    private var djVolumeJob: Job? = null
    private var djStartJob: Job? = null
    private var djClipVolumeJob: Job? = null
    private var djPlayer: MediaPlayer? = null
    private var djFile: File? = null
    private var djPendingFile: File? = null
    private var djPlaybackGeneration = 0

    private var sessionId = UUID.randomUUID().toString()
    private var lastPlayAt = 0L
    private var activePlaySongId: String? = null
    private var activePlaySessionId: String? = null
    private var activePlayReason: String? = null
    private var listenedSeconds = 0.0
    private var lastPosition = 0.0

    private val playerListener = object : Player.Listener {
        override fun onIsPlayingChanged(playing: Boolean) {
            if (playing) streamRetrySongId = null
            if (crossfadeState == null && pendingHandoff == null) {
                isPlaying = playing
            }
            if (playing && pendingHandoff?.started == true) {
                completeHandoff()
            }
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            isBuffering = playbackState == Player.STATE_BUFFERING
            val handoff = pendingHandoff
            if (handoff != null && !handoff.started && playbackState == Player.STATE_READY) {
                startHandoffPlayback(handoff)
            }
            if (playbackState == Player.STATE_ENDED) {
                val state = crossfadeState
                if (state != null) completeCrossfade(state) else next(auto = true)
            }
        }

        override fun onPlayerError(playerError: PlaybackException) {
            if (pendingHandoff != null) {
                pendingHandoff = null
                releaseCrossfadePlayer()
            }
            error = playerError.message ?: "Could not play this song."
            isPlaying = false
            val song = currentSong
            // A streaming ticket expires after 30 minutes: a track resumed after a
            // long pause or a long mix fails with the old URL. Fetch a fresh ticket
            // once and continue from the same position instead of stopping.
            if (!isRadio && song != null && streamRetrySongId != song.id) {
                streamRetrySongId = song.id
                val resumeMs = try {
                    controller?.currentPosition?.coerceAtLeast(0L) ?: 0L
                } catch (_: Exception) {
                    0L
                }
                val generation = playGeneration
                scope.launch {
                    val ticket = try {
                        vm.playbackTicket(song.id)
                    } catch (_: Exception) {
                        null
                    }
                    if (ticket == null) {
                        if (generation == playGeneration && currentSong?.id == song.id) {
                            error = "Could not play this song."
                        }
                        return@launch
                    }
                    if (generation != playGeneration || currentSong?.id != song.id) return@launch
                    error = null
                    lastGainDb = ticket.gainDb
                    baseVolume = gainToVolume(lastGainDb)
                    val item = songMediaItem(song, vm.streamUrl(ticket, song.id), ticket)
                    withPlayer { player ->
                        player.setMediaItem(item, resumeMs)
                        player.volume = audible(baseVolume * djDuckFactor)
                        player.prepare()
                        player.play()
                    }
                }
            }
        }

        override fun onPlaybackSuppressionReasonChanged(suppressionReason: Int) {
            // A call or another app took audio focus. ExoPlayer pauses the main
            // deck itself, but the crossfade / handoff / Radio DJ decks are
            // separate players and must pause too.
            if (suppressionReason != Player.PLAYBACK_SUPPRESSION_REASON_NONE) {
                if (crossfadeState != null || pendingHandoff != null || radioDjSpeaking || djPlayer != null) {
                    handleAudioInterruption()
                }
            }
        }
    }

    init {
        val sessionToken = SessionToken(
            appContext,
            ComponentName(appContext, PlaybackService::class.java),
        )
        val future = MediaController.Builder(appContext, sessionToken).buildAsync()
        future.addListener({
            try {
                val connected = future.get()
                controller = connected
                connected.addListener(playerListener)
                isPlaying = connected.isPlaying
                isBuffering = connected.playbackState == Player.STATE_BUFFERING
                val queued = pendingActions.toList()
                pendingActions.clear()
                queued.forEach { action -> action(connected) }
                restorePlaybackSnapshot(connected)
            } catch (_: Exception) {
                error = "Could not connect to the audio service."
            }
        }, ContextCompat.getMainExecutor(appContext))
        try {
            @Suppress("UnspecifiedRegisterReceiverFlag")
            ContextCompat.registerReceiver(
                appContext,
                noisyReceiver,
                IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY),
                ContextCompat.RECEIVER_NOT_EXPORTED,
            )
            noisyReceiverRegistered = true
        } catch (_: Exception) {
            // The primary ExoPlayer still pauses on its own becoming-noisy listener.
        }

        scope.launch {
            while (isActive) {
                updateProgress()
                delay(500)
            }
        }
    }

    private fun withPlayer(action: (Player) -> Unit) {
        val connected = controller
        if (connected != null) {
            action(connected)
        } else {
            pendingActions.add(action)
        }
    }

    private fun updateProgress() {
        val connected = controller ?: return
        val handoff = pendingHandoff
        val fadeState = crossfadeState
        if (handoff != null) {
            // The secondary deck is still audible while the main player opens and
            // prepares the same stream, so UI state and the listening clock follow
            // it until the handoff completes.
            val secondary = handoff.secondary
            isPlaying = try {
                secondary.isPlaying
            } catch (_: Exception) {
                false
            }
            isBuffering = try {
                secondary.playbackState == Player.STATE_BUFFERING
            } catch (_: Exception) {
                false
            }
            val secondaryPosition = try {
                secondary.currentPosition
            } catch (_: Exception) {
                -1L
            }
            if (secondaryPosition >= 0) {
                position = secondaryPosition / 1000.0
            }
            if (connected.isPlaying) {
                completeHandoff()
            } else if (!handoff.started && connected.playbackState == Player.STATE_READY) {
                startHandoffPlayback(handoff)
            }
        } else if (fadeState != null) {
            // Once the overlap starts the incoming track is the active one; the
            // old deck still fades out on the primary player, so progress and the
            // listening clock must follow the secondary deck.
            val secondary = crossfadePlayer
            if (secondary != null) {
                isPlaying = try {
                    secondary.isPlaying || secondary.playWhenReady
                } catch (_: Exception) {
                    true
                }
                isBuffering = try {
                    secondary.playbackState == Player.STATE_BUFFERING
                } catch (_: Exception) {
                    false
                }
                val secondaryPosition = try {
                    secondary.currentPosition
                } catch (_: Exception) {
                    -1L
                }
                if (secondaryPosition >= 0) {
                    position = secondaryPosition / 1000.0
                }
                val secondaryDuration = try {
                    secondary.duration
                } catch (_: Exception) {
                    C.TIME_UNSET
                }
                if (secondaryDuration > 0 && secondaryDuration != C.TIME_UNSET) {
                    duration = secondaryDuration / 1000.0
                }
            } else {
                isPlaying = connected.isPlaying
                isBuffering = connected.playbackState == Player.STATE_BUFFERING
            }
        } else {
            // Keep the Compose state in step with the real ExoPlayer even if a
            // listener callback is missed while the app is in the background.
            isPlaying = connected.isPlaying
            isBuffering = connected.playbackState == Player.STATE_BUFFERING
            val current = connected.currentPosition
            if (current >= 0) {
                val nextPosition = current / 1000.0
                if (abs(nextPosition - position) > 0.05) {
                    position = nextPosition
                }
            }
            val total = connected.duration
            if (total > 0 && total != C.TIME_UNSET) {
                duration = total / 1000.0
            }
        }
        if (isPlaying && !isRadio && activePlaySongId != null) {
            val delta = position - lastPosition
            if (delta > 0 && delta <= 2) {
                listenedSeconds += delta
            }
        }
        lastPosition = position

        if (isPlaying && !isRadio && duration > 0 && !vm.party.isFollowing) {
            val crossfade = vm.crossfadeSeconds.toDouble()
            if (crossfade > 0) {
                val remaining = duration - position
                if (remaining > 0.15 && remaining <= crossfade) {
                    maybeStartCrossfade(remaining)
                }
            }
        }
        updateRadioDjTick()
    }

    private fun updateRadioDjTick() {
        if (!vm.radioDjEnabled) {
            if (guestRadioDj != null || guestRadioDjKey != null || guestRadioDjJob != null) {
                clearGuestRadioDj(restoreDurationMs = 300)
            }
            if (radioDjSpeaking || djPlayer != null || preparedDj != null) {
                stopRadioDj(restoreDurationMs = 300)
                clearPreparedDj()
                resetRadioDjPrefetch()
                djEligibleSongId = null
            }
            return
        }
        if (isRadio) {
            if (guestRadioDj != null || guestRadioDjKey != null || guestRadioDjJob != null) {
                clearGuestRadioDj(restoreDurationMs = 300)
            }
            if (radioDjSpeaking || djPlayer != null) {
                stopRadioDj(restoreDurationMs = 250)
            }
            return
        }
        // A party guest follows the host's shared clip from followParty().
        if (vm.party.isFollowing) return
        vm.ensureRadioDjStatus()
        if (!vm.radioDjServerReady) return
        maybeSpeakRadioDj(requirePlaying = true)
        maybePrefetchRadioDj()
    }

    private fun duckTargetVolume(volume: Float): Float = volume * djDuckFactor

    private fun applyDjDuckVolume() {
        val factor = djDuckFactor
        val state = crossfadeState
        val handoff = pendingHandoff
        if (state != null && crossfadeJob != null) return
        when {
            handoff != null && !handoff.started -> {
                val secondary = crossfadePlayer
                if (secondary != null && secondary === handoff.secondary) {
                    try {
                        secondary.volume = audible(handoff.targetVolume * factor)
                    } catch (_: Exception) {
                        // The secondary deck may already be released.
                    }
                }
            }
            handoff != null -> {
                withPlayer { player -> player.volume = audible(handoff.targetVolume * factor) }
                val secondary = crossfadePlayer
                if (secondary != null) {
                    try {
                        secondary.volume = audible(handoff.targetVolume * factor)
                    } catch (_: Exception) {
                        // The secondary deck may already be released.
                    }
                }
            }
            state != null -> {
                val secondary = crossfadePlayer
                if (secondary != null) {
                    try {
                        secondary.volume = audible(state.targetVolume * factor)
                    } catch (_: Exception) {
                        // The secondary deck may already be released.
                    }
                }
            }
            else -> withPlayer { player -> player.volume = audible(baseVolume * factor) }
        }
    }

    private fun duckMusic() {
        djVolumeJob?.cancel()
        djVolumeJob = scope.launch {
            val from = djDuckFactor
            val to = RADIO_DJ_DUCK_RATIO
            val steps = 9
            for (step in 1..steps) {
                if (!isActive) return@launch
                val progress = step.toFloat() / steps
                djDuckFactor = from + (to - from) * progress
                applyDjDuckVolume()
                delay(20)
            }
            djDuckFactor = to
            applyDjDuckVolume()
        }
    }

    private fun restoreMusic(durationMs: Long = 1100) {
        djVolumeJob?.cancel()
        val started = djDuckFactor
        if (started >= 0.999f) {
            djDuckFactor = 1f
            applyDjDuckVolume()
            return
        }
        djVolumeJob = scope.launch {
            val steps = max(1, (durationMs / 28).toInt())
            val stepDelay = max(10L, durationMs / steps)
            for (step in 1..steps) {
                if (!isActive) return@launch
                val progress = step.toFloat() / steps
                djDuckFactor = started + (1f - started) * progress
                applyDjDuckVolume()
                delay(stepDelay)
            }
            djDuckFactor = 1f
            applyDjDuckVolume()
        }
    }

    private fun releaseDjPlayer() {
        djStartJob?.cancel()
        djStartJob = null
        djClipVolumeJob?.cancel()
        djClipVolumeJob = null
        val player = djPlayer
        djPlayer = null
        if (player != null) {
            try {
                player.setOnCompletionListener(null)
                player.setOnErrorListener(null)
                if (player.isPlaying) player.stop()
            } catch (_: Exception) {
                // The clip player may already be released.
            }
            try {
                player.release()
            } catch (_: Exception) {
                // Ignore cleanup errors on a detached player.
            }
        }
        djFile?.let { file ->
            try {
                file.delete()
            } catch (_: Exception) {
                // Best effort cleanup.
            }
        }
        djFile = null
        djPendingFile?.let { file ->
            try {
                if (file.exists()) file.delete()
            } catch (_: Exception) {
                // Best effort cleanup.
            }
        }
        djPendingFile = null
    }

    private fun stopRadioDj(restoreDurationMs: Long? = 250, applyVolume: Boolean = true): Boolean {
        val wasSpeaking = radioDjSpeaking || djPlayer != null || djStartJob != null || djDuckFactor < 0.999f
        hostRadioDj = null
        djPlaybackGeneration++
        releaseDjPlayer()
        radioDjSpeaking = false
        radioDjScript = null
        radioDjVoiceLabel = null
        if (!wasSpeaking) return false
        if (restoreDurationMs != null && restoreDurationMs > 0 && applyVolume) {
            restoreMusic(restoreDurationMs)
        } else {
            djVolumeJob?.cancel()
            djVolumeJob = null
            djDuckFactor = 1f
            if (applyVolume) applyDjDuckVolume()
        }
        return wasSpeaking
    }

    private fun clearPreparedDj() {
        preparedDj = null
        djPrefetchKey = null
    }

    private fun resetRadioDjPrefetch() {
        djPrefetchKey = null
        djPrefetchRetryKey = null
        djPrefetchRetryAt = 0L
    }

    private fun scheduleRadioDjRetry(key: String, delayMs: Long) {
        djPrefetchKey = null
        djPrefetchRetryKey = key
        djPrefetchRetryAt = System.currentTimeMillis() + delayMs
    }

    private fun noteTrackStart(song: Song, manual: Boolean) {
        if (song.id == lastStartedSongId) return
        val hadPrevious = lastStartedSongId != null
        lastStartedSongId = song.id
        if (isRadio || vm.party.isFollowing) {
            djEligibleSongId = null
            return
        }
        if (!hadPrevious) {
            djEligibleSongId = song.id
            return
        }
        val now = System.currentTimeMillis()
        if (manual) {
            manualSkipStreak = if (now - lastManualSkipAt <= 120_000) manualSkipStreak + 1 else 1
            lastManualSkipAt = now
        } else {
            manualSkipStreak = 0
        }
        songsSinceDj += 1
        if (manual && manualSkipStreak >= 3) {
            clearPreparedDj()
            djEligibleSongId = null
        } else {
            djEligibleSongId = song.id
        }
        if (manual) scheduleSkipSpreeReset()
    }

    private fun scheduleSkipSpreeReset() {
        djSettleJob?.cancel()
        djSettleJob = scope.launch {
            delay(5000)
            if (isActive) manualSkipStreak = 0
        }
    }

    private fun maybeSpeakRadioDj(requirePlaying: Boolean) {
        if (!vm.radioDjEnabled || isRadio || vm.party.isFollowing) return
        if (radioDjSpeaking || djPlayer != null) return
        val song = currentSong ?: return
        if (djEligibleSongId != song.id) return
        val prepared = preparedDj ?: return
        if (prepared.forSongId != song.id) return
        if (requirePlaying) {
            if (!isPlaying) return
            if (position > 4.0) return
        }
        startRadioDj(prepared)
    }

    /// Host clips are mastered at -16 LUFS while music is normalised towards
    /// -14 LUFS. A quiet track has a positive ReplayGain, but playback never
    /// boosts above volume 1, so attenuate the host by that unapplied boost to
    /// keep the voice in proportion with the music.
    private fun radioDjHostVolume(): Float {
        val gainDb = lastGainDb
        if (gainDb == null || !gainDb.isFinite() || gainDb <= 0.0) return 1f
        return 10.0.pow(-gainDb / 20.0).toFloat().coerceIn(0.25f, 1f)
    }

    /// The host's current Radio DJ clip, published in the party snapshot so
    /// guests with Radio DJ enabled hear the same voice.
    fun partyRadioDjSnapshot(): PartyRadioDjUpdate? {
        val clip = hostRadioDj ?: return null
        if (!radioDjSpeaking) return null
        return PartyRadioDjUpdate(
            clipId = clip.clipId,
            script = clip.script,
            voiceLabel = clip.voiceLabel,
            positionSeconds = max(0.0, (System.currentTimeMillis() - clip.startedAt) / 1000.0),
        )
    }

    private fun startRadioDj(prepared: PreparedDj) {
        preparedDj = null
        djPrefetchKey = null
        djPrefetchRetryKey = null
        djPrefetchRetryAt = 0L
        if (djEligibleSongId == prepared.forSongId) djEligibleSongId = null
        songsSinceDj = 0
        radioDjSpeaking = true
        radioDjScript = prepared.script.takeIf { it.isNotBlank() }
        radioDjVoiceLabel = prepared.voiceLabel.takeIf { it.isNotBlank() }
        hostRadioDj = prepared.clipId?.takeIf { it.isNotBlank() }?.let { clipId ->
            HostRadioDjClip(
                clipId = clipId,
                script = prepared.script.trim(),
                voiceLabel = prepared.voiceLabel,
                startedAt = System.currentTimeMillis(),
            )
        }
        duckMusic()
        val hostVolume = radioDjHostVolume()
        val generation = ++djPlaybackGeneration
        val target = File(appContext.cacheDir, "radio_dj_clip_${generation}.wav")
        djPendingFile = target
        djStartJob = scope.launch {
            val file = try {
                withContext(Dispatchers.IO) {
                    target.outputStream().use { it.write(prepared.bytes) }
                }
                target
            } catch (_: Exception) {
                if (generation == djPlaybackGeneration) {
                    djPendingFile = null
                    stopRadioDj(restoreDurationMs = 300)
                }
                return@launch
            }
            if (generation != djPlaybackGeneration || !radioDjSpeaking) {
                try {
                    file.delete()
                } catch (_: Exception) {
                    // Best effort cleanup.
                }
                if (djPendingFile === file) djPendingFile = null
                return@launch
            }
            if (djPendingFile === file) djPendingFile = null
            var player: MediaPlayer? = null
            try {
                val created = MediaPlayer()
                player = created
                created.setAudioAttributes(
                    android.media.AudioAttributes.Builder()
                        .setUsage(android.media.AudioAttributes.USAGE_MEDIA)
                        .setContentType(android.media.AudioAttributes.CONTENT_TYPE_SPEECH)
                        .build()
                )
                created.setDataSource(file.absolutePath)
                created.setVolume(0f, 0f)
                created.setOnCompletionListener { finished ->
                    if (djPlayer !== finished) return@setOnCompletionListener
                    stopRadioDj(restoreDurationMs = 1100)
                }
                created.setOnErrorListener { failed, _, _ ->
                    if (djPlayer === failed) {
                        stopRadioDj(restoreDurationMs = 1100)
                    }
                    true
                }
                created.prepare()
                djPlayer = created
                djFile = file
                created.start()
                djClipVolumeJob?.cancel()
                djClipVolumeJob = scope.launch {
                    val steps = 4
                    val stepDelay = max(10L, RADIO_DJ_FADE_IN_MS / steps)
                    for (step in 1..steps) {
                        if (!isActive || djPlayer !== created) return@launch
                        val level = hostVolume * step.toFloat() / steps
                        try {
                            created.setVolume(level, level)
                        } catch (_: Exception) {
                            return@launch
                        }
                        delay(stepDelay)
                    }
                }
            } catch (_: Exception) {
                val failed = player
                if (failed != null && djPlayer !== failed) {
                    try {
                        failed.release()
                    } catch (_: Exception) {
                        // Ignore cleanup errors on a failed player.
                    }
                }
                try {
                    file.delete()
                } catch (_: Exception) {
                    // Best effort cleanup.
                }
                if (generation == djPlaybackGeneration) {
                    stopRadioDj(restoreDurationMs = 400)
                }
            }
        }
    }

    /// Stores the host's latest shared clip and, for a guest with Radio DJ
    /// enabled, starts it at the host's current position.
    private fun setGuestRadioDjInfo(info: PartyRadioDjInfo?, receivedAtMillis: Long) {
        if (!vm.party.isFollowing || !vm.radioDjEnabled || partyHostOnlyAudio || info == null) {
            clearGuestRadioDj(restoreDurationMs = 250)
            return
        }
        guestRadioDj = GuestRadioDjClip(
            clipId = info.clipId,
            script = info.script,
            voiceLabel = info.voiceLabel,
            positionSeconds = info.positionSeconds,
            receivedAt = receivedAtMillis,
        )
    }

    private fun syncGuestRadioDj() {
        if (!vm.party.isFollowing || partyHostOnlyAudio) return
        val current = guestRadioDj
        if (!vm.radioDjEnabled || current == null) {
            clearGuestRadioDj(restoreDurationMs = 250)
            return
        }
        if (guestRadioDjKey == current.clipId) return
        val clipId = current.clipId
        guestRadioDjJob?.cancel()
        stopRadioDj(restoreDurationMs = 250)
        guestRadioDjKey = clipId
        guestRadioDjJob = scope.launch {
            val bytes = try {
                vm.radioDjClipBytes("/api/radio-dj/clips/$clipId")
            } catch (_: Exception) {
                if (guestRadioDjKey == clipId) guestRadioDjKey = null
                return@launch
            }
            if (!vm.radioDjEnabled || !vm.party.isFollowing || guestRadioDjKey != clipId) return@launch
            guestRadioDjJob = null
            if (bytes.isEmpty()) {
                stopRadioDj(restoreDurationMs = 300)
                return@launch
            }
            val startAt = max(
                0.0,
                current.positionSeconds +
                    (System.currentTimeMillis() - current.receivedAt) / 1000.0,
            )
            startGuestRadioDj(
                clipId = clipId,
                script = current.script,
                voiceLabel = current.voiceLabel,
                bytes = bytes,
                startAtSeconds = startAt,
            )
        }
    }

    private fun startGuestRadioDj(
        clipId: String,
        script: String,
        voiceLabel: String,
        bytes: ByteArray,
        startAtSeconds: Double,
    ) {
        radioDjSpeaking = true
        radioDjScript = script.trim().takeIf { it.isNotBlank() }
        radioDjVoiceLabel = voiceLabel.trim().takeIf { it.isNotBlank() }
        duckMusic()
        val hostVolume = radioDjHostVolume()
        val generation = ++djPlaybackGeneration
        val target = File(appContext.cacheDir, "radio_dj_clip_${generation}.wav")
        djPendingFile = target
        djStartJob = scope.launch {
            val file = try {
                withContext(Dispatchers.IO) {
                    target.outputStream().use { it.write(bytes) }
                }
                target
            } catch (_: Exception) {
                if (generation == djPlaybackGeneration && guestRadioDjKey == clipId) {
                    djPendingFile = null
                    stopRadioDj(restoreDurationMs = 300)
                }
                return@launch
            }
            if (generation != djPlaybackGeneration || !radioDjSpeaking || guestRadioDjKey != clipId) {
                try {
                    file.delete()
                } catch (_: Exception) {
                    // Best effort cleanup.
                }
                if (djPendingFile === file) djPendingFile = null
                return@launch
            }
            if (djPendingFile === file) djPendingFile = null
            var player: MediaPlayer? = null
            try {
                val created = MediaPlayer()
                player = created
                created.setAudioAttributes(
                    android.media.AudioAttributes.Builder()
                        .setUsage(android.media.AudioAttributes.USAGE_MEDIA)
                        .setContentType(android.media.AudioAttributes.CONTENT_TYPE_SPEECH)
                        .build()
                )
                created.setDataSource(file.absolutePath)
                created.setVolume(0f, 0f)
                created.setOnCompletionListener { finished ->
                    if (djPlayer !== finished) return@setOnCompletionListener
                    stopRadioDj(restoreDurationMs = 1100)
                }
                created.setOnErrorListener { failed, _, _ ->
                    if (djPlayer === failed) stopRadioDj(restoreDurationMs = 1100)
                    true
                }
                created.prepare()
                val durationMs = try {
                    created.duration
                } catch (_: Exception) {
                    0
                }
                val offsetMs = (startAtSeconds * 1000.0).coerceAtLeast(0.0).toLong()
                if (durationMs > 0 && offsetMs >= durationMs) {
                    // The host's clip already ended before the guest joined it.
                    try {
                        created.release()
                    } catch (_: Exception) {
                        // Ignore cleanup errors on a detached player.
                    }
                    try {
                        file.delete()
                    } catch (_: Exception) {
                        // Best effort cleanup.
                    }
                    stopRadioDj(restoreDurationMs = 300)
                    return@launch
                }
                djPlayer = created
                djFile = file
                if (offsetMs > 0) created.seekTo(offsetMs.toInt())
                created.start()
                djClipVolumeJob?.cancel()
                djClipVolumeJob = scope.launch {
                    val steps = 4
                    val stepDelay = max(10L, RADIO_DJ_FADE_IN_MS / steps)
                    for (step in 1..steps) {
                        if (!isActive || djPlayer !== created) return@launch
                        val level = hostVolume * step.toFloat() / steps
                        try {
                            created.setVolume(level, level)
                        } catch (_: Exception) {
                            return@launch
                        }
                        delay(stepDelay)
                    }
                }
            } catch (_: Exception) {
                val failed = player
                if (failed != null && djPlayer !== failed) {
                    try {
                        failed.release()
                    } catch (_: Exception) {
                        // Ignore cleanup errors on a failed player.
                    }
                }
                try {
                    file.delete()
                } catch (_: Exception) {
                    // Best effort cleanup.
                }
                if (generation == djPlaybackGeneration && guestRadioDjKey == clipId) {
                    stopRadioDj(restoreDurationMs = 400)
                }
            }
        }
    }

    private fun clearGuestRadioDj(restoreDurationMs: Long = 300) {
        val hadGuest = guestRadioDjKey != null || guestRadioDjJob != null
        guestRadioDj = null
        guestRadioDjKey = null
        guestRadioDjJob?.cancel()
        guestRadioDjJob = null
        if (!hadGuest) return
        stopRadioDj(restoreDurationMs = restoreDurationMs)
    }

    fun partyMembershipDidChange(isFollowing: Boolean) {
        if (!isFollowing) {
            val wasMuted = partyHostOnlyAudio
            clearGuestRadioDj(restoreDurationMs = 250)
            applyPartyHostOnlyAudio(false)
            // Leaving a host-only (silent) party must not suddenly turn the
            // host's stream up on this device.
            if (wasMuted) pauseForOtherDevice()
        }
    }

    /// Keeps a party guest's player running for sync while silencing its output
    /// when the host chose to play audio only on the host device.
    private fun applyPartyHostOnlyAudio(muted: Boolean) {
        if (partyHostOnlyAudio == muted) return
        partyHostOnlyAudio = muted
        if (muted) clearGuestRadioDj(restoreDurationMs = 250)
        djVolumeJob?.cancel()
        djVolumeJob = null
        djDuckFactor = 1f
        applyDjDuckVolume()
        val secondary = crossfadePlayer
        if (secondary != null) {
            try {
                secondary.volume = audible(baseVolume)
            } catch (_: Exception) {
                // The secondary deck may already be released.
            }
        }
    }

    private fun maybePrefetchRadioDj() {
        if (!vm.radioDjEnabled || isRadio || vm.party.isFollowing) return
        if (!vm.radioDjServerReady) return
        if (manualSkipStreak >= 3) return
        val current = currentSong ?: return
        val nextSong = queue.getOrNull(queueIndex + 1) ?: return
        if (songsSinceDj + 1 < vm.radioDjEverySongs) return
        if (preparedDj?.forSongId == nextSong.id) return
        if (duration > 35) {
            if (position < 12.0) return
            if (duration - position > 55.0) return
        }
        val key = current.id + ":" + nextSong.id
        if (djPrefetchKey == key) return
        if (djPrefetchRetryKey == key && System.currentTimeMillis() < djPrefetchRetryAt) return
        djPrefetchKey = key
        val generation = playGeneration
        val hour = java.util.Calendar.getInstance().get(java.util.Calendar.HOUR_OF_DAY)
        scope.launch {
            try {
                val intro = vm.radioDjIntro(nextSong.id, current.id, hour)
                if (!intro.hasAudio || intro.audioUrl.isNullOrBlank()) {
                    scheduleRadioDjRetry(key, 30_000)
                    return@launch
                }
                val bytes = vm.radioDjClipBytes(intro.audioUrl)
                if (!vm.radioDjEnabled || isRadio || vm.party.isFollowing) {
                    djPrefetchKey = null
                    return@launch
                }
                val stillNext = queue.getOrNull(queueIndex + 1)?.id == nextSong.id
                val nowCurrent = currentSong?.id == nextSong.id
                if (!stillNext && !nowCurrent) {
                    djPrefetchKey = null
                    return@launch
                }
                if (generation != playGeneration && !nowCurrent) {
                    djPrefetchKey = null
                    return@launch
                }
                preparedDj = PreparedDj(
                    forSongId = nextSong.id,
                    script = intro.script,
                    voiceLabel = intro.voiceLabel,
                    bytes = bytes,
                    clipId = intro.clipId,
                )
                djPrefetchKey = null
                djPrefetchRetryKey = null
                djPrefetchRetryAt = 0L
                if (nowCurrent && djEligibleSongId == nextSong.id) {
                    maybeSpeakRadioDj(requirePlaying = true)
                }
            } catch (_: Exception) {
                scheduleRadioDjRetry(key, 15_000)
            }
        }
    }

    fun muteRadioDj() {
        stopRadioDj(restoreDurationMs = 300)
        clearPreparedDj()
        djEligibleSongId = null
    }

    private fun gainToVolume(gainDb: Double?): Float {
        if (!vm.normalizeLoudness || gainDb == null || !gainDb.isFinite()) return 1f
        return 10.0.pow(gainDb / 20.0).toFloat().coerceIn(0f, 1f)
    }

    fun onPreferencesChanged() {
        baseVolume = gainToVolume(lastGainDb)
        if (!vm.radioDjEnabled) {
            clearGuestRadioDj(restoreDurationMs = 250)
            stopRadioDj(restoreDurationMs = null, applyVolume = false)
            clearPreparedDj()
            resetRadioDjPrefetch()
            djEligibleSongId = null
        }
        // An in-flight handoff is already playing the next track on the secondary
        // deck; let it finish instead of cutting the audio off.
        if (pendingHandoff != null) return
        if (vm.crossfadeSeconds <= 0) {
            if (crossfadeState != null) settleCrossfade(keepPlaying = isPlaying) else cancelCrossfade()
        } else if (crossfadeState == null) {
            withPlayer { player -> player.volume = audible(baseVolume * djDuckFactor) }
            prefetchNextForCrossfade()
        }
    }

    private fun ensureCrossfadePlayer(): ExoPlayer {
        crossfadePlayer?.let { return it }
        val attributes = AudioAttributes.Builder()
            .setUsage(C.USAGE_MEDIA)
            .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
            .build()
        // The primary player owns audio focus; the short overlapping deck must
        // not steal it or it would pause the outgoing track mid-fade.
        val player = JestyAudioEngine.createExoPlayer(
            context = appContext,
            audioAttributes = attributes,
            handleAudioFocus = false,
            handleAudioBecomingNoisy = true,
        )
        crossfadePlayer = player
        return player
    }

    private fun releaseCrossfadePlayer() {
        crossfadePlayer?.let { player ->
            try {
                player.stop()
            } catch (_: Exception) {
                // The deck may already be released.
            }
            player.release()
        }
        crossfadePlayer = null
    }

    private fun cancelCrossfade() {
        crossfadeJob?.cancel()
        crossfadeJob = null
        crossfadeState = null
        pendingHandoff = null
        releaseCrossfadePlayer()
        withPlayer { player -> player.volume = audible(baseVolume * djDuckFactor) }
    }

    /// Queue edits only need to stop a fade that is still in progress; the
    /// incoming track is already the current one, so settle it on the main
    /// player instead of dropping it.
    private fun cancelCrossfadeIfActive() {
        if (crossfadeState != null) settleCrossfade(keepPlaying = isPlaying)
    }

    /// Transfers the already-active incoming track onto the main player at its
    /// current position when the neighbour operation needs one deck (seek,
    /// pause, queue edit). Releases the fading-out deck.
    private fun settleCrossfade(keepPlaying: Boolean) {
        val state = crossfadeState ?: return
        val secondary = crossfadePlayer
        val elapsedMs = secondary?.currentPosition?.coerceAtLeast(0L) ?: 0L
        val elapsedSeconds = elapsedMs / 1000.0
        val secondaryDuration = secondary?.duration ?: C.TIME_UNSET
        val durationSeconds = if (secondaryDuration > 0 && secondaryDuration != C.TIME_UNSET) {
            secondaryDuration / 1000.0
        } else {
            (state.nextSong.durationSeconds ?: 0).toDouble()
        }
        crossfadeJob?.cancel()
        crossfadeJob = null
        crossfadeState = null
        pendingHandoff = null
        withPlayer { player ->
            player.volume = audible(duckTargetVolume(state.targetVolume))
            player.setMediaItem(state.nextItem, elapsedMs)
            player.prepare()
            if (keepPlaying) player.play() else player.pause()
        }
        releaseCrossfadePlayer()
        position = elapsedSeconds
        lastPosition = elapsedSeconds
        if (durationSeconds > 0) duration = durationSeconds
        baseVolume = state.targetVolume
        lastGainDb = state.gainDb
        isPlaying = keepPlaying
        isBuffering = false
        vm.onPlaybackChanged()
    }

    private fun startHandoffPlayback(handoff: PendingHandoff) {
        if (pendingHandoff !== handoff || handoff.started) return
        val connected = controller ?: return
        val secondaryPosition = try {
            handoff.secondary.currentPosition.coerceAtLeast(0L)
        } catch (_: Exception) {
            0L
        }
        handoff.started = true
        try {
            connected.volume = 0f
            if (secondaryPosition > 0) connected.seekTo(secondaryPosition)
            connected.play()
        } catch (_: Exception) {
            // Keep the secondary deck audible if the main player refuses the handoff.
            handoff.started = false
        }
    }

    private fun completeHandoff() {
        val handoff = pendingHandoff ?: return
        pendingHandoff = null
        if (handoff.generation == playGeneration) {
            withPlayer { player -> player.volume = audible(duckTargetVolume(handoff.targetVolume)) }
        }
        if (crossfadePlayer === handoff.secondary) {
            releaseCrossfadePlayer()
        }
    }

    private fun ticketExpired(ticket: PlaybackTicket?): Boolean {
        val raw = ticket?.expiresAt?.takeIf { it.isNotBlank() } ?: return false
        return try {
            java.time.OffsetDateTime.parse(raw).toInstant()
                .isBefore(java.time.Instant.now().plusSeconds(15))
        } catch (_: Exception) {
            false
        }
    }

    private fun maybeStartCrossfade(remaining: Double) {
        if (crossfadeState != null || crossfadeJob != null || pendingHandoff != null) return
        if (isRadio || vm.party.isFollowing) return
        val nextIndex = queueIndex + 1
        if (!queue.indices.contains(nextIndex)) return
        val nextSong = queue[nextIndex]
        val prepared = preparedNext
        if (prepared == null || prepared.songId != nextSong.id) return
        if (ticketExpired(prepared.ticket)) {
            // The cached ticket is past its expiry; fetch a fresh one instead of
            // starting the incoming deck on a dead URL.
            preparedNext = null
            prefetchNextForCrossfade()
            return
        }
        val currentLevel = (controller?.volume ?: baseVolume) / djDuckFactor.coerceAtLeast(0.01f)
        val oldVolume = currentLevel.coerceAtLeast(0.0001f)
        val targetVolume = gainToVolume(prepared.gainDb)
        val item = songMediaItem(nextSong, prepared.url, prepared.ticket)
        val secondary = ensureCrossfadePlayer()
        val fadeDuration = min(max(remaining, 0.25), vm.crossfadeSeconds.toDouble())
        try {
            secondary.volume = 0f
            secondary.setMediaItem(item)
            secondary.prepare()
            secondary.playWhenReady = true
        } catch (_: Exception) {
            releaseCrossfadePlayer()
            return
        }
        val state = CrossfadeState(
            nextIndex = nextIndex,
            nextSong = nextSong,
            nextItem = item,
            targetVolume = targetVolume,
            gainDb = prepared.gainDb,
            oldVolume = oldVolume,
        )
        crossfadeState = state
        preparedNext = null
        // Switch the queue/UI to the incoming track as soon as the overlap
        // starts. The old deck keeps fading out underneath, so the last few
        // seconds belong to the next song and a skip moves past it instead of
        // replaying it from the start.
        promoteCrossfade(state)
        val steps = max(1, (fadeDuration * 20).roundToInt())
        val stepDelay = max(10L, (fadeDuration * 1000 / steps).toLong())
        crossfadeJob = scope.launch {
            for (step in 1..steps) {
                if (!isActive) return@launch
                if (crossfadeState !== state) return@launch
                val progress = step.toFloat() / steps
                val angle = progress * (Math.PI / 2.0)
                val oldLevel = (oldVolume * kotlin.math.cos(angle)).toFloat().coerceIn(0f, 1f)
                val newLevel = (targetVolume * kotlin.math.sin(angle)).toFloat().coerceIn(0f, 1f)
                withPlayer { player -> player.volume = audible(oldLevel * djDuckFactor) }
                secondary.volume = audible(newLevel * djDuckFactor)
                delay(stepDelay)
            }
            if (isActive && crossfadeState === state) {
                completeCrossfade(state)
            }
        }
    }

    /// Makes the incoming track the active one while the overlap is still
    /// running on both decks. The fade job keeps the old primary track audibly
    /// fading out until [completeCrossfade] hands the stream back to it.
    private fun promoteCrossfade(state: CrossfadeState) {
        if (radioDjSpeaking || djPlayer != null) stopRadioDj(restoreDurationMs = 300)
        finishActivePlay()
        queueIndex = state.nextIndex
        currentSong = state.nextSong
        isRadio = false
        radioStation = null
        error = null
        position = 0.0
        lastPosition = 0.0
        duration = (state.nextSong.durationSeconds ?: 0).toDouble()
        baseVolume = state.targetVolume
        lastGainDb = state.gainDb
        playGeneration++
        syncMediaSession()
        isPlaying = true
        isBuffering = false
        beginActivePlay(state.nextSong, null, 0.0)
        noteTrackStart(state.nextSong, manual = false)
        maybeSpeakRadioDj(requirePlaying = false)
        prefetchNextForCrossfade()
        ensureRadioTail()
        vm.onPlaybackChanged()
    }

    /// Stops the old deck after the overlap finishes and hands the incoming
    /// track back to the main player at the position it reached while fading.
    private fun completeCrossfade(state: CrossfadeState) {
        if (crossfadeState !== state) return
        crossfadeState = null
        crossfadeJob?.cancel()
        crossfadeJob = null
        val secondary = crossfadePlayer
        val elapsedMs = secondary?.currentPosition?.coerceAtLeast(0L) ?: 0L
        val elapsedSeconds = elapsedMs / 1000.0
        val secondaryDuration = secondary?.duration ?: C.TIME_UNSET
        val durationSeconds = if (secondaryDuration > 0 && secondaryDuration != C.TIME_UNSET) {
            secondaryDuration / 1000.0
        } else {
            (state.nextSong.durationSeconds ?: 0).toDouble()
        }
        position = elapsedSeconds
        lastPosition = elapsedSeconds
        duration = durationSeconds
        val generation = playGeneration
        if (secondary != null) {
            // Keep the incoming track audible on the secondary deck while the main
            // player opens the stream and prepares the same item. The handoff
            // completes once the main player is actually rendering, so streamed
            // tracks no longer drop audio at the end of the fade.
            pendingHandoff = PendingHandoff(secondary, state.targetVolume, generation)
            withPlayer { player ->
                player.volume = 0f
                player.setMediaItem(state.nextItem, elapsedMs)
                player.prepare()
                player.pause()
            }
        } else {
            releaseCrossfadePlayer()
            withPlayer { player ->
                player.volume = audible(duckTargetVolume(state.targetVolume))
                player.setMediaItem(state.nextItem, elapsedMs)
                player.prepare()
                player.play()
            }
        }
        vm.onPlaybackChanged()
    }

    private fun prefetchNextForCrossfade() {
        prefetchJob?.cancel()
        prefetchJob = null
        preparedNext = null
        if (isRadio || vm.party.isFollowing) return
        val nextIndex = queueIndex + 1
        if (!queue.indices.contains(nextIndex)) return
        val nextSong = queue[nextIndex]
        val generation = playGeneration
        val currentId = currentSong?.id
        prefetchJob = scope.launch {
            try {
                val local = vm.offlineFile(nextSong.id)
                val prepared = if (local != null) {
                    PreparedNext(nextSong.id, Uri.fromFile(local).toString(), null, null)
                } else {
                    val ticket = vm.playbackTicket(nextSong.id)
                    PreparedNext(nextSong.id, vm.streamUrl(ticket, nextSong.id), ticket, ticket.gainDb)
                }
                if (generation == playGeneration &&
                    queueIndex + 1 == nextIndex &&
                    queue.getOrNull(nextIndex)?.id == nextSong.id &&
                    currentSong?.id == currentId
                ) {
                    preparedNext = prepared
                }
            } catch (_: Exception) {
                // The next track can still be fetched by the normal handoff.
            }
        }
    }

    private fun beginActivePlay(song: Song, reason: String?, initialPosition: Double = 0.0) {
        val now = System.currentTimeMillis()
        if (lastPlayAt > 0 && now - lastPlayAt > 30 * 60 * 1000) {
            sessionId = UUID.randomUUID().toString()
        }
        lastPlayAt = now
        activePlaySongId = song.id
        activePlaySessionId = sessionId
        activePlayReason = reason
        listenedSeconds = 0.0
        lastPosition = initialPosition
        val playSession = sessionId
        scope.launch { vm.recordPlay(song.id, playSession, reason) }
    }

    private fun finishActivePlay() {
        val songId = activePlaySongId ?: return
        val playSession = activePlaySessionId ?: sessionId
        val listened = max(0, listenedSeconds.roundToInt())
        activePlaySongId = null
        activePlaySessionId = null
        activePlayReason = null
        listenedSeconds = 0.0
        val completed = listened >= 30
        scope.launch { vm.recordListened(songId, playSession, listened, completed) }
    }

    fun play(
        song: Song,
        list: List<Song>,
        index: Int,
        reason: String? = null,
        radioQueue: List<Song>? = null,
    ) {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(
                action = "playSong",
                songId = song.id,
                queue = list.map { it.id },
                queueIndex = index,
            )
            return
        }
        stopRadioDj(restoreDurationMs = 250)
        finishActivePlay()
        originalQueue = list
        shuffle = false
        upNextTuner = UpNextTuner.All
        radioTailMode = list.size <= 1
        pendingAdvanceWhenTailReady = false
        queue = list
        queueIndex = if (index in list.indices) index else 0
        if (radioTailMode && radioQueue != null && radioQueue.isNotEmpty()) {
            val sourceIndex = radioQueue.indexOfFirst { it.id == song.id }
            localRadioQueue = radioQueue
            localRadioCursor = if (sourceIndex >= 0) sourceIndex + 1 else 0
            val local = takeLocalRadioSongs(RADIO_TAIL)
            if (local.isNotEmpty()) queue = list + local
        } else {
            resetLocalRadio()
        }
        currentSong = song
        isRadio = false
        radioStation = null
        error = null
        syncMediaSession()
        startSong(song, reason)
        ensureRadioTail()
    }

    /// Keeps the system media controls' Next/Previous in step with whether the
    /// queue can be controlled (music playing, not a live radio stream).
    private fun syncMediaSession() {
        val controllable = currentSong != null && !isRadio
        PlaybackBridge.update(this, next = controllable, previous = controllable)
    }

    override fun skipToNext() {
        next()
    }

    override fun skipToPrevious() {
        previous()
    }

    fun playQueueIndex(index: Int) {
        if (!queue.indices.contains(index)) return
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(
                action = "playSong",
                songId = queue[index].id,
                queue = queue.map { it.id },
                queueIndex = index,
            )
            return
        }
        stopRadioDj(restoreDurationMs = 250)
        finishActivePlay()
        upNextTuner = UpNextTuner.All
        queueIndex = index
        currentSong = queue[index]
        isRadio = false
        radioStation = null
        error = null
        syncMediaSession()
        startSong(queue[index], null)
        ensureRadioTail()
    }

    /// A MediaItem carrying the metadata shown on the lock screen, Bluetooth
    /// head units and Android Auto. The artwork URL uses the same song-scoped
    /// playback ticket as the stream, so it works without an Authorization header.
    private fun songMediaItem(song: Song, url: String, ticket: PlaybackTicket?): MediaItem {
        val artworkUri = ticket?.ticket?.takeIf { it.isNotBlank() }?.let { token ->
            Uri.parse(vm.artworkUrl(song.id, token))
        }
        val metadata = MediaMetadata.Builder()
            .setTitle(song.title)
            .setArtist(song.artist ?: "Unknown artist")
            .setAlbumTitle(song.album ?: "")
            .apply { if (artworkUri != null) setArtworkUri(artworkUri) }
            .build()
        return MediaItem.Builder()
            .setUri(url)
            .setMediaId(song.id)
            .setMediaMetadata(metadata)
            .build()
    }

    private fun radioMediaItem(station: RadioStation): MediaItem {
        val metadata = MediaMetadata.Builder()
            .setTitle(station.name)
            .setArtist(station.metaLine())
            .apply {
                station.favicon?.takeIf { it.isNotBlank() }?.let { favicon ->
                    setArtworkUri(Uri.parse(favicon))
                }
            }
            .build()
        return MediaItem.Builder()
            .setUri(station.streamUrl)
            .setMediaId(station.id)
            .setMediaMetadata(metadata)
            .build()
    }

    private fun startSong(
        song: Song,
        reason: String?,
        startPositionSeconds: Double? = null,
        autoPlay: Boolean = true,
        manual: Boolean = true,
    ) {
        val prepared = preparedNext?.takeIf {
            it.songId == song.id
                && startPositionSeconds == null
                && pendingTransferSeek == null
                && !ticketExpired(it.ticket)
        }
        stopRadioDj(restoreDurationMs = 250)
        if (preparedDj?.forSongId != song.id) {
            clearPreparedDj()
        }
        cancelCrossfade()
        prefetchJob?.cancel()
        prefetchJob = null
        preparedNext = null
        val generation = ++playGeneration
        scope.launch {
            try {
                val local = vm.offlineFile(song.id)
                val ticket = when {
                    local != null -> null
                    prepared != null -> prepared.ticket
                    else -> vm.playbackTicket(song.id)
                }
                if (generation != playGeneration) return@launch
                val url = when {
                    local != null -> Uri.fromFile(local).toString()
                    prepared != null -> prepared.url
                    else -> vm.streamUrl(ticket!!, song.id)
                }
                lastGainDb = prepared?.gainDb ?: ticket?.gainDb
                baseVolume = gainToVolume(lastGainDb)
                val startPosition = startPositionSeconds ?: pendingTransferSeek.also { pendingTransferSeek = null }
                val item = songMediaItem(song, url, ticket)
                withPlayer { player ->
                    player.volume = audible(baseVolume * djDuckFactor)
                    player.setMediaItem(item)
                    player.prepare()
                    if (startPosition != null && startPosition > 0) {
                        player.seekTo((startPosition * 1000).toLong())
                    }
                    if (autoPlay) player.play() else player.pause()
                }
                position = startPosition ?: 0.0
                lastPosition = position
                duration = (song.durationSeconds ?: 0).toDouble()
                error = null
                beginActivePlay(song, reason, position)
                noteTrackStart(song, manual)
                if (autoPlay) maybeSpeakRadioDj(requirePlaying = false)
                prefetchNextForCrossfade()
                vm.onPlaybackChanged()
            } catch (failure: Exception) {
                if (generation != playGeneration) return@launch
                val local = vm.offlineFile(song.id)
                if (local != null) {
                    val item = songMediaItem(song, Uri.fromFile(local).toString(), null)
                    withPlayer { player ->
                        player.volume = audible(baseVolume * djDuckFactor)
                        player.setMediaItem(item)
                        player.prepare()
                        if (startPositionSeconds != null && startPositionSeconds > 0) {
                            player.seekTo((startPositionSeconds * 1000).toLong())
                        }
                        if (autoPlay) player.play() else player.pause()
                    }
                    error = null
                    beginActivePlay(song, reason, startPositionSeconds ?: 0.0)
                    noteTrackStart(song, manual)
                    if (autoPlay) maybeSpeakRadioDj(requirePlaying = false)
                    vm.onPlaybackChanged()
                    return@launch
                }
                error = failure.message ?: "Could not start playback."
                isPlaying = false
            }
        }
    }

    fun playTransferred(song: Song, positionSeconds: Double?) {
        pendingTransferSeek = positionSeconds
        play(song, listOf(song), 0)
    }

    fun runPartyCommand(block: () -> Unit) {
        val previous = applyingPartyCommand
        applyingPartyCommand = true
        try {
            block()
        } finally {
            applyingPartyCommand = previous
        }
    }

    fun followParty(
        song: Song,
        queue: List<Song>,
        index: Int,
        position: Double,
        isPlaying: Boolean,
        radioDj: PartyRadioDjInfo? = null,
        hostOnlyAudio: Boolean = false,
        receivedAtMillis: Long,
    ) {
        if (vm.party.isHost) return
        applyPartyHostOnlyAudio(hostOnlyAudio)
        clearPreparedDj()
        djEligibleSongId = null
        // Keep the host's shared clip running while it is the same one.
        if (guestRadioDjKey == null && (radioDjSpeaking || djPlayer != null)) {
            stopRadioDj(restoreDurationMs = 250)
        }
        val elapsed = if (isPlaying) {
            ((System.currentTimeMillis() - receivedAtMillis).coerceAtLeast(0L)) / 1000.0
        } else {
            0.0
        }
        val targetPosition = position + elapsed
        val sameQueue = this.queue.map { it.id } == queue.map { it.id } &&
            queueIndex == index && currentSong?.id == song.id
        if (!sameQueue) {
            finishActivePlay()
            resetLocalRadio()
            radioTailMode = false
            pendingAdvanceWhenTailReady = false
            originalQueue = queue
            shuffle = false
            this.queue = queue
            queueIndex = index
            currentSong = song
            isRadio = false
            radioStation = null
            error = null
            syncMediaSession()
            setGuestRadioDjInfo(radioDj, receivedAtMillis)
            startSong(song, null, startPositionSeconds = targetPosition, autoPlay = isPlaying)
            syncGuestRadioDj()
            return
        }
        setGuestRadioDjInfo(radioDj, receivedAtMillis)
        val limit = (song.durationSeconds ?: 0).toDouble()
        val clamped = if (limit > 0) targetPosition.coerceIn(0.0, limit) else targetPosition.coerceAtLeast(0.0)
        val connected = controller
        if (connected != null) {
            if (connected.isPlaying != isPlaying) {
                if (isPlaying) connected.play() else connected.pause()
            }
        } else {
            withPlayer { player ->
                if (isPlaying) player.play() else player.pause()
            }
        }
        if (kotlin.math.abs(clamped - this.position) > 0.35) {
            seekInternal(clamped)
        }
        syncGuestRadioDj()
    }

    fun pauseForOtherDevice() {
        if (!isPlaying || vm.party.isActive) return
        stopRadioDj(restoreDurationMs = 400)
        if (crossfadeState != null) settleCrossfade(keepPlaying = false) else cancelCrossfade()
        withPlayer { player -> player.pause() }
    }

    fun playRadio(station: RadioStation) {
        stopRadioDj(restoreDurationMs = null, applyVolume = false)
        clearPreparedDj()
        resetRadioDjPrefetch()
        djEligibleSongId = null
        songsSinceDj = 0
        lastStartedSongId = null
        manualSkipStreak = 0
        finishActivePlay()
        resetLocalRadio()
        radioTailMode = false
        pendingAdvanceWhenTailReady = false
        playGeneration++
        prefetchJob?.cancel()
        prefetchJob = null
        preparedNext = null
        cancelCrossfade()
        isRadio = true
        radioStation = station
        currentSong = null
        queue = emptyList()
        queueIndex = -1
        originalQueue = emptyList()
        shuffle = false
        upNextTuner = UpNextTuner.All
        error = null
        lastGainDb = null
        baseVolume = 1f
        position = 0.0
        duration = 0.0
        syncMediaSession()
        val item = radioMediaItem(station)
        withPlayer { player ->
            player.volume = audible(1f)
            player.setMediaItem(item)
            player.prepare()
            player.play()
        }
        vm.onPlaybackChanged()
    }

    fun togglePlayPause() {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = if (isPlaying) "pause" else "play")
            return
        }
        if (currentSong == null && !isRadio) return
        if (isRadio) {
            stopRadioDj(restoreDurationMs = null, applyVolume = false)
        } else if (isPlaying || crossfadeState != null) {
            stopRadioDj(restoreDurationMs = 400)
        }
        val connected = controller
        if (connected == null) {
            withPlayer { player ->
                if (isRadio) {
                    player.play()
                } else if (player.isPlaying) {
                    player.pause()
                } else {
                    player.play()
                }
            }
            return
        }
        if (isRadio) {
            if (connected.isPlaying) {
                connected.pause()
            } else {
                if (connected.playbackState == Player.STATE_IDLE) {
                    radioStation?.let { station ->
                        connected.setMediaItem(radioMediaItem(station))
                        connected.prepare()
                    }
                }
                connected.play()
            }
            return
        }
        if (crossfadeState != null) {
            settleCrossfade(keepPlaying = !isPlaying)
            return
        }
        if (connected.playbackState == Player.STATE_IDLE || connected.playbackState == Player.STATE_ENDED) {
            val song = currentSong ?: return
            startSong(song, null, manual = false)
            return
        }
        if (connected.isPlaying) {
            cancelCrossfade()
            connected.pause()
        } else {
            connected.play()
        }
        vm.onPlaybackChanged()
    }

    fun tuneUpNext(tuner: UpNextTuner) {
        if (isRadio || vm.party.isFollowing) return
        upNextTuner = tuner
        if (currentSong == null || queueIndex !in queue.indices) return
        // Keep the listening history and the current track, and hand the rest of
        // the queue back to the radio so the next pick follows the new tuner.
        cancelCrossfadeIfActive()
        resetLocalRadio()
        playGeneration++
        radioTailMode = true
        pendingAdvanceWhenTailReady = false
        if (queue.size > queueIndex + 1) {
            queue = queue.take(queueIndex + 1)
        }
        shuffle = false
        prefetchNextForCrossfade()
        ensureRadioTail()
        vm.onPlaybackChanged()
    }

    fun next(auto: Boolean = false) {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "next")
            return
        }
        if (isRadio) return
        stopRadioDj(restoreDurationMs = 250)
        val manual = !auto
        cancelCrossfade()
        prefetchJob?.cancel()
        prefetchJob = null
        val nextIndex = queueIndex + 1
        if (nextIndex in queue.indices) {
            finishActivePlay()
            queueIndex = nextIndex
            currentSong = queue[nextIndex]
            startSong(queue[nextIndex], null, manual = manual)
            ensureRadioTail()
            return
        }
        if (queue.isEmpty()) return
        if (tailLoadingGeneration == playGeneration) {
            pendingAdvanceWhenTailReady = true
            pendingAdvanceManual = manual
            return
        }
        // The end of a playlist is where the radio takes over.
        radioTailMode = true
        pendingAdvanceWhenTailReady = false
        val chunkSize = RADIO_TAIL + 1
        val local = takeLocalRadioSongs(chunkSize)
        if (local.size >= chunkSize) {
            val start = queue.size
            queue = queue + local
            finishActivePlay()
            queueIndex = start
            currentSong = queue[start]
            startSong(queue[start], null, manual = manual)
            prefetchNextForCrossfade()
            return
        }
        val generation = playGeneration
        tailLoadingGeneration = generation
        val seed = local.lastOrNull()?.id ?: currentSong?.id ?: queue.lastOrNull()?.id
        val exclude = queue.takeLast(50).map { it.id } + local.map { it.id }
        val needed = chunkSize - local.size
        val tuner = upNextTuner
        val filters = radioFilters(tuner)
        scope.launch {
            var started = false
            try {
                val fetched = if (tuner == UpNextTuner.Similar && seed != null) {
                    vm.fetchSimilarSongs(seed, 20, exclude).map { it.song }
                } else {
                    vm.fetchRecommendations(exclude, seed, needed, filters).map { it.song }
                }
                // Stopped, signed out or replaced while the recommendations loaded.
                if (generation != playGeneration) return@launch
                val fresh = fetched
                    .filter { candidate ->
                        queue.none { it.id == candidate.id } && local.none { it.id == candidate.id }
                    }
                    .take(needed)
                val chunk = local + fresh
                if (chunk.isNotEmpty()) {
                    val start = queue.size
                    queue = queue + chunk
                    finishActivePlay()
                    queueIndex = start
                    currentSong = queue[start]
                    startSong(queue[start], null, manual = manual)
                    started = true
                    pendingAdvanceWhenTailReady = false
                } else {
                    withPlayer { player -> player.pause() }
                }
            } catch (_: Exception) {
                // A newer play/skip may have replaced the queue while the request
                // was failing; never append this stale chunk to the new queue.
                if (generation != playGeneration) return@launch
                if (local.isNotEmpty()) {
                    val start = queue.size
                    queue = queue + local
                    finishActivePlay()
                    queueIndex = start
                    currentSong = queue[start]
                    startSong(queue[start], null, manual = manual)
                    started = true
                    pendingAdvanceWhenTailReady = false
                } else {
                    withPlayer { player -> player.pause() }
                }
            } finally {
                if (tailLoadingGeneration == generation) tailLoadingGeneration = null
                if (started && generation == playGeneration) {
                    prefetchNextForCrossfade()
                    ensureRadioTail()
                }
            }
        }
    }

    /// Keeps RADIO_TAIL tracks queued after the one playing for radio-owned
    /// queues. Playlists keep their own length until they end.
    private fun ensureRadioTail() {
        if (!radioTailMode || isRadio || queue.isEmpty() || queueIndex < 0) return
        if (tailLoadingGeneration == playGeneration) return
        val remaining = queue.size - 1 - queueIndex
        if (remaining >= RADIO_TAIL) return
        val needed = RADIO_TAIL - remaining
        val local = takeLocalRadioSongs(needed)
        val serverNeeded = needed - local.size
        if (serverNeeded <= 0) {
            if (local.isNotEmpty()) {
                queue = queue + local
                prefetchNextForCrossfade()
                vm.onPlaybackChanged()
            }
            return
        }
        val generation = playGeneration
        tailLoadingGeneration = generation
        val seed = local.lastOrNull()?.id ?: currentSong?.id ?: queue.lastOrNull()?.id
        val exclude = queue.takeLast(50).map { it.id } + local.map { it.id }
        val tuner = upNextTuner
        val filters = radioFilters(tuner)
        scope.launch {
            try {
                val fetched = if (tuner == UpNextTuner.Similar && seed != null) {
                    vm.fetchSimilarSongs(seed, 20, exclude).map { it.song }
                } else {
                    vm.fetchRecommendations(exclude, seed, serverNeeded, filters).map { it.song }
                }
                if (generation != playGeneration) return@launch
                val fresh = fetched
                    .filter { candidate ->
                        queue.none { it.id == candidate.id } && local.none { it.id == candidate.id }
                    }
                    .take(serverNeeded)
                val chunk = local + fresh
                if (chunk.isNotEmpty()) {
                    queue = queue + chunk
                    prefetchNextForCrossfade()
                    vm.onPlaybackChanged()
                }
            } catch (_: Exception) {
                if (local.isNotEmpty() && generation == playGeneration) {
                    queue = queue + local
                    prefetchNextForCrossfade()
                    vm.onPlaybackChanged()
                }
            } finally {
                if (tailLoadingGeneration == generation) tailLoadingGeneration = null
                if (generation == playGeneration && pendingAdvanceWhenTailReady) {
                    pendingAdvanceWhenTailReady = false
                    if (queueIndex + 1 in queue.indices) next(auto = !pendingAdvanceManual)
                }
            }
        }
    }

    private fun radioFilters(tuner: UpNextTuner): HomeFilters {
        val baseFilters = vm.homeFilters
        return when (tuner) {
            UpNextTuner.Familiar -> baseFilters.copy(familiarity = 1.0, sameType = false)
            UpNextTuner.Discover -> baseFilters.copy(familiarity = 0.0, sameType = false)
            UpNextTuner.Same -> baseFilters.copy(sameType = true)
            else -> baseFilters.copy(sameType = false)
        }
    }

    private fun resetLocalRadio() {
        localRadioQueue = emptyList()
        localRadioCursor = 0
    }

    private fun takeLocalRadioSongs(count: Int): List<Song> {
        if (localRadioQueue.isEmpty() || count <= 0) return emptyList()
        val known = queue.mapTo(HashSet()) { it.id }
        val picked = ArrayList<Song>(minOf(count, localRadioQueue.size - localRadioCursor))
        while (localRadioCursor < localRadioQueue.size && picked.size < count) {
            val song = localRadioQueue[localRadioCursor]
            localRadioCursor += 1
            if (!known.add(song.id)) continue
            picked.add(song)
        }
        if (localRadioCursor >= localRadioQueue.size) resetLocalRadio()
        return picked
    }

    fun previous() {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "previous")
            return
        }
        if (isRadio) return
        if (position > 5) {
            seekInternal(0.0)
            return
        }
        stopRadioDj(restoreDurationMs = 250)
        cancelCrossfade()
        val previousIndex = queueIndex - 1
        if (previousIndex in queue.indices) {
            finishActivePlay()
            queueIndex = previousIndex
            currentSong = queue[previousIndex]
            startSong(queue[previousIndex], null, manual = true)
            ensureRadioTail()
        }
    }

    fun seekTo(seconds: Double) {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "seek", positionSeconds = seconds)
            return
        }
        seekInternal(seconds)
    }

    private fun seekInternal(seconds: Double) {
        if (isRadio) return
        val limit = if (duration > 0) duration else seconds
        val clamped = seconds.coerceIn(0.0, limit)
        val wasPlaying = isPlaying
        if (crossfadeState != null) {
            settleCrossfade(keepPlaying = wasPlaying)
        } else {
            cancelCrossfade()
        }
        val wasDj = stopRadioDj(restoreDurationMs = 180)
        withPlayer { player ->
            player.seekTo((clamped * 1000).toLong())
            if (!wasDj) player.volume = audible(baseVolume)
            if (wasPlaying && !player.playWhenReady) {
                player.play()
            }
        }
        position = clamped
        lastPosition = clamped
        vm.onPlaybackChanged()
    }

    val canShuffle: Boolean
        get() = !isRadio && !radioTailMode && queue.size > 1

    fun toggleShuffle() {
        if (!canShuffle) return
        cancelCrossfadeIfActive()
        shuffle = !shuffle
        val current = currentSong
        if (shuffle) {
            originalQueue = queue
            val rest = queue.filter { it.id != current?.id }.shuffled()
            queue = if (current != null) listOf(current) + rest else rest
            queueIndex = if (current != null) 0 else queueIndex
        } else {
            val base = if (originalQueue.isNotEmpty()) originalQueue else queue
            // Songs added while shuffled (play next / add to queue) are not in the
            // original snapshot; keep them instead of dropping them on unshuffle.
            val known = base.mapTo(HashSet()) { it.id }
            val added = queue.filter { it.id != current?.id && it.id !in known }
            val restored = base + added
            queue = restored
            queueIndex = current?.let { song -> restored.indexOfFirst { it.id == song.id } }
                ?.takeIf { it >= 0 } ?: queueIndex
        }
        prefetchNextForCrossfade()
    }

    fun playNext(song: Song) {
        if (currentSong == null) return
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "queueNext", songId = song.id)
            return
        }
        val currentId = currentSong?.id
        val updated = queue.toMutableList()
        // Adding the playing track again must not remove the row that is playing.
        if (song.id != currentId) {
            updated.removeAll { it.id == song.id }
        }
        val currentIndex = updated.indexOfFirst { it.id == currentId }.coerceAtLeast(0)
        updated.add(min(currentIndex + 1, updated.size), song)
        cancelCrossfadeIfActive()
        queue = updated
        queueIndex = updated.indexOfFirst { it.id == currentSong?.id }.coerceAtLeast(0)
        prefetchNextForCrossfade()
        vm.onPlaybackChanged()
    }

    fun addToQueue(song: Song) {
        if (currentSong == null) return
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "queueEnd", songId = song.id)
            return
        }
        val currentId = currentSong?.id
        val updated = queue.filter { it.id == currentId || it.id != song.id } + song
        cancelCrossfadeIfActive()
        queue = updated
        queueIndex = updated.indexOfFirst { it.id == currentId }.coerceAtLeast(0)
        prefetchNextForCrossfade()
        vm.onPlaybackChanged()
    }

    fun removeFromQueue(songId: String) {
        if (vm.party.isFollowing && !applyingPartyCommand) return
        val index = queue.indexOfFirst { it.id == songId }
        if (index < 0 || index == queueIndex) return
        cancelCrossfadeIfActive()
        queue = queue.filterIndexed { position, _ -> position != index }
        if (index < queueIndex) queueIndex -= 1
        prefetchNextForCrossfade()
        vm.onPlaybackChanged()
    }

    fun replaceInQueue(songId: String) {
        if (vm.party.isFollowing || isRadio) return
        val index = queue.indexOfFirst { it.id == songId }
        if (index < 0 || index == queueIndex) return
        val known = queue.map { it.id }
        val seed = currentSong?.id ?: queue.getOrNull(queueIndex)?.id
        val filters = when (upNextTuner) {
            UpNextTuner.Same -> vm.homeFilters.copy(sameType = true)
            UpNextTuner.Familiar -> vm.homeFilters.copy(familiarity = 1.0, sameType = false)
            UpNextTuner.Discover -> vm.homeFilters.copy(familiarity = 0.0, sameType = false)
            else -> vm.homeFilters.copy(sameType = false)
        }
        scope.launch {
            try {
                val replacement = vm.fetchRecommendations(known.takeLast(200), seed, 5, filters)
                    .map { it.song }
                    .firstOrNull { candidate -> known.none { it == candidate.id } }
                    ?: return@launch
                val updated = queue.toMutableList()
                if (index !in updated.indices) return@launch
                updated[index] = replacement
                cancelCrossfadeIfActive()
                queue = updated
                prefetchNextForCrossfade()
                vm.onPlaybackChanged()
            } catch (_: Exception) {
                // Keep the queue as it is when the radio cannot answer.
            }
        }
    }

    fun moveQueueItem(songId: String, to: Int) {
        val from = queue.indexOfFirst { it.id == songId }
        if (from < 0) return
        moveQueueItemAt(from, to)
    }

    fun moveQueueItemAt(from: Int, to: Int) {
        if (from !in queue.indices) return
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "queueMove", songId = queue[from].id, queueIndex = to)
            return
        }
        val mutable = queue.toMutableList()
        val item = mutable.removeAt(from)
        val target = to.coerceIn(0, mutable.size)
        mutable.add(target, item)
        cancelCrossfadeIfActive()
        queue = mutable
        queueIndex = when {
            queueIndex == from -> target
            from < queueIndex && target >= queueIndex -> queueIndex - 1
            from > queueIndex && target <= queueIndex -> queueIndex + 1
            else -> queueIndex
        }.coerceIn(0, (mutable.size - 1).coerceAtLeast(0))
        prefetchNextForCrossfade()
        vm.onPlaybackChanged()
    }

    fun stop() {
        stopRadioDj(restoreDurationMs = null, applyVolume = false)
        clearPreparedDj()
        resetRadioDjPrefetch()
        djEligibleSongId = null
        songsSinceDj = 0
        lastStartedSongId = null
        manualSkipStreak = 0
        djSettleJob?.cancel()
        djSettleJob = null
        finishActivePlay()
        playGeneration++
        prefetchJob?.cancel()
        prefetchJob = null
        preparedNext = null
        cancelCrossfade()
        withPlayer { player ->
            player.stop()
            player.clearMediaItems()
            player.volume = audible(1f)
        }
        currentSong = null
        queue = emptyList()
        queueIndex = -1
        resetLocalRadio()
        radioTailMode = false
        pendingAdvanceWhenTailReady = false
        originalQueue = emptyList()
        shuffle = false
        upNextTuner = UpNextTuner.All
        isPlaying = false
        isBuffering = false
        isRadio = false
        radioStation = null
        error = null
        position = 0.0
        duration = 0.0
        lastGainDb = null
        baseVolume = 1f
        syncMediaSession()
    }

    private fun restorePlaybackSnapshot(connected: Player) {
        val saved = PlaybackBridge.saved ?: return
        if (connected.currentMediaItem == null) {
            PlaybackBridge.clearSnapshot()
            return
        }
        currentSong = saved.currentSong
        queue = saved.queue
        queueIndex = saved.queueIndex
        originalQueue = saved.originalQueue
        shuffle = saved.shuffle
        upNextTuner = saved.upNextTuner
        isRadio = saved.isRadio
        radioStation = saved.radioStation
        radioTailMode = saved.radioTailMode
        localRadioQueue = saved.localRadioQueue
        localRadioCursor = saved.localRadioCursor
        position = saved.position
        duration = saved.duration
        lastGainDb = saved.gainDb
        baseVolume = saved.baseVolume
        isPlaying = connected.isPlaying
        isBuffering = connected.playbackState == Player.STATE_BUFFERING
        val currentPosition = try { connected.currentPosition } catch (_: Exception) { -1L }
        if (currentPosition >= 0) position = currentPosition / 1000.0
        syncMediaSession()
        if (!isRadio && currentSong != null) {
            prefetchNextForCrossfade()
            ensureRadioTail()
        }
        vm.onPlaybackChanged()
    }

    /// Pauses every deck the controller owns: the primary ExoPlayer in the
    /// service plus the crossfade / handoff / Radio DJ players. Used for calls,
    /// audio-focus loss and unplugged headphones.
    private fun handleAudioInterruption() {
        if (crossfadeState != null) {
            settleCrossfade(keepPlaying = false)
        }
        pendingHandoff?.let { handoff ->
            try {
                handoff.secondary.pause()
            } catch (_: Exception) {
                // The secondary deck may already be released.
            }
            completeHandoff()
        }
        if (radioDjSpeaking || djPlayer != null || djStartJob != null) {
            stopRadioDj(restoreDurationMs = null, applyVolume = true)
        }
        withPlayer { player ->
            try {
                if (player.playWhenReady || player.isPlaying) player.pause()
            } catch (_: Exception) {
                // The service may be disconnecting.
            }
        }
        isPlaying = false
        vm.onPlaybackChanged()
    }

    override fun handleSystemPlay(): Boolean {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "play")
            return true
        }
        if (crossfadeState != null) settleCrossfade(keepPlaying = true)
        pendingHandoff?.let { completeHandoff() }
        return false
    }

    override fun handleSystemPause(): Boolean {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "pause")
            return true
        }
        stopRadioDj(restoreDurationMs = 400)
        if (crossfadeState != null) settleCrossfade(keepPlaying = false)
        pendingHandoff?.let { handoff ->
            try {
                handoff.secondary.pause()
            } catch (_: Exception) {
                // Already released.
            }
            completeHandoff()
        }
        return false
    }

    override fun handleSystemSeek(positionMs: Long): Boolean {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "seek", positionSeconds = positionMs / 1000.0)
            return true
        }
        if (crossfadeState != null) settleCrossfade(keepPlaying = isPlaying)
        pendingHandoff?.let { handoff ->
            try {
                handoff.secondary.pause()
            } catch (_: Exception) {
                // Already released.
            }
            completeHandoff()
        }
        position = positionMs / 1000.0
        lastPosition = positionMs / 1000.0
        vm.onPlaybackChanged()
        return false
    }

    fun release() {
        val connectedPlaying = try {
            controller?.let { it.isPlaying || it.playWhenReady } ?: false
        } catch (_: Exception) {
            false
        }
        val continuesPlaying = isPlaying || connectedPlaying || crossfadeState != null || pendingHandoff != null
        if (continuesPlaying) {
            if (crossfadeState != null) settleCrossfade(keepPlaying = true)
            PlaybackBridge.saveSnapshot(
                SavedPlaybackState(
                    currentSong = currentSong,
                    queue = queue,
                    queueIndex = queueIndex,
                    originalQueue = originalQueue,
                    shuffle = shuffle,
                    upNextTuner = upNextTuner,
                    isRadio = isRadio,
                    radioStation = radioStation,
                    position = position,
                    duration = duration,
                    gainDb = lastGainDb,
                    baseVolume = baseVolume,
                    radioTailMode = radioTailMode,
                    localRadioQueue = localRadioQueue,
                    localRadioCursor = localRadioCursor,
                )
            )
        } else {
            PlaybackBridge.clearSnapshot()
        }
        if (noisyReceiverRegistered) {
            try {
                appContext.unregisterReceiver(noisyReceiver)
            } catch (_: Exception) {
                // Already unregistered.
            }
            noisyReceiverRegistered = false
        }
        PlaybackBridge.detach(this)
        djSettleJob?.cancel()
        djSettleJob = null
        guestRadioDjJob?.cancel()
        guestRadioDjJob = null
        guestRadioDj = null
        guestRadioDjKey = null
        stopRadioDj(restoreDurationMs = null, applyVolume = false)
        clearPreparedDj()
        finishActivePlay()
        prefetchJob?.cancel()
        prefetchJob = null
        cancelCrossfade()
        scope.launch {
            // Give the result a moment to leave before the controller goes away.
            delay(250)
            controller?.removeListener(playerListener)
            controller?.release()
            controller = null
            scope.cancel()
        }
    }
}
