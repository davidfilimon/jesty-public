package com.jesty.android

import android.content.ComponentName
import android.content.Context
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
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
import java.util.UUID
import kotlin.math.abs
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

enum class UpNextTuner(val id: String, val label: String) {
    All("all", "All"),
    Similar("similar", "Similar"),
    Familiar("familiar", "Familiar"),
    Discover("discover", "Discover"),
}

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

    private var originalQueue: List<Song> = emptyList()
    private var baseVolume = 1f
    private var lastGainDb: Double? = null
    private var fadeJob: Job? = null
    private var fadeOutStarted = false
    private var playGeneration = 0
    private var loadingTail = false
    private var applyingPartyCommand = false
    private var pendingTransferSeek: Double? = null

    private var sessionId = UUID.randomUUID().toString()
    private var lastPlayAt = 0L
    private var activePlaySongId: String? = null
    private var activePlaySessionId: String? = null
    private var activePlayReason: String? = null
    private var listenedSeconds = 0.0
    private var lastPosition = 0.0

    private val playerListener = object : Player.Listener {
        override fun onIsPlayingChanged(playing: Boolean) {
            isPlaying = playing
        }

        override fun onPlaybackStateChanged(playbackState: Int) {
            isBuffering = playbackState == Player.STATE_BUFFERING
            if (playbackState == Player.STATE_ENDED) {
                next()
            }
        }

        override fun onPlayerError(playerError: PlaybackException) {
            error = playerError.message ?: "Could not play this song."
            isPlaying = false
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
            } catch (_: Exception) {
                error = "Could not connect to the audio service."
            }
        }, ContextCompat.getMainExecutor(appContext))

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
        if (isPlaying && !isRadio && activePlaySongId != null) {
            val delta = position - lastPosition
            if (delta > 0 && delta <= 2) {
                listenedSeconds += delta
            }
        }
        lastPosition = position

        if (isPlaying && !isRadio && duration > 0) {
            val crossfade = vm.crossfadeSeconds.toDouble()
            if (crossfade > 0) {
                val remaining = duration - position
                if (remaining > 0.05 && remaining <= crossfade) {
                    if (!fadeOutStarted) {
                        fadeOutStarted = true
                        fadeVolume(0f, remaining)
                    }
                } else if (remaining > crossfade && fadeOutStarted) {
                    fadeOutStarted = false
                    fadeVolume(baseVolume, 0.25)
                }
            }
        }
    }

    private fun gainToVolume(gainDb: Double?): Float {
        if (!vm.normalizeLoudness || gainDb == null || !gainDb.isFinite()) return 1f
        return 10.0.pow(gainDb / 20.0).toFloat().coerceIn(0f, 1f)
    }

    private fun fadeVolume(target: Float, seconds: Double) {
        fadeJob?.cancel()
        val start = controller?.volume ?: baseVolume
        val totalSteps = max(1, (seconds * 20).roundToInt())
        val stepDelay = max(10L, (seconds * 1000 / totalSteps).toLong())
        fadeJob = scope.launch {
            for (step in 1..totalSteps) {
                if (!isActive) return@launch
                val progress = step.toFloat() / totalSteps
                val next = (start + (target - start) * progress).coerceIn(0f, 1f)
                withPlayer { player -> player.volume = next }
                delay(stepDelay)
            }
        }
    }

    fun onPreferencesChanged() {
        baseVolume = gainToVolume(lastGainDb)
        if (fadeJob?.isActive != true) {
            withPlayer { player -> player.volume = if (fadeOutStarted) 0f else baseVolume }
        }
    }

    private fun beginActivePlay(song: Song, reason: String?) {
        val now = System.currentTimeMillis()
        if (lastPlayAt > 0 && now - lastPlayAt > 30 * 60 * 1000) {
            sessionId = UUID.randomUUID().toString()
        }
        lastPlayAt = now
        activePlaySongId = song.id
        activePlaySessionId = sessionId
        activePlayReason = reason
        listenedSeconds = 0.0
        lastPosition = 0.0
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

    fun play(song: Song, list: List<Song>, index: Int, reason: String? = null) {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(
                action = "playSong",
                songId = song.id,
                queue = list.map { it.id },
                queueIndex = index,
            )
            return
        }
        finishActivePlay()
        originalQueue = list
        shuffle = false
        upNextTuner = UpNextTuner.All
        queue = list
        queueIndex = if (index in list.indices) index else 0
        currentSong = song
        isRadio = false
        radioStation = null
        error = null
        syncMediaSession()
        startSong(song, reason)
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
        finishActivePlay()
        upNextTuner = UpNextTuner.All
        queueIndex = index
        currentSong = queue[index]
        isRadio = false
        radioStation = null
        error = null
        syncMediaSession()
        startSong(queue[index], null)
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
    ) {
        val generation = ++playGeneration
        fadeJob?.cancel()
        fadeOutStarted = false
        scope.launch {
            try {
                val local = vm.offlineFile(song.id)
                val ticket = if (local == null) vm.playbackTicket(song.id) else null
                if (generation != playGeneration) return@launch
                val url = if (local != null) {
                    Uri.fromFile(local).toString()
                } else {
                    vm.streamUrl(ticket!!)
                }
                lastGainDb = ticket?.gainDb
                baseVolume = gainToVolume(ticket?.gainDb)
                fadeJob?.cancel()
                val startAtZero = autoPlay && vm.crossfadeSeconds > 0
                val startPosition = startPositionSeconds ?: pendingTransferSeek.also { pendingTransferSeek = null }
                val item = songMediaItem(song, url, ticket)
                withPlayer { player ->
                    player.volume = if (startAtZero) 0f else baseVolume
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
                if (startAtZero) {
                    fadeVolume(baseVolume, min(0.5, vm.crossfadeSeconds * 0.25))
                }
                beginActivePlay(song, reason)
                vm.onPlaybackChanged()
            } catch (failure: Exception) {
                if (generation != playGeneration) return@launch
                val local = vm.offlineFile(song.id)
                if (local != null) {
                    val item = songMediaItem(song, Uri.fromFile(local).toString(), null)
                    withPlayer { player ->
                        player.volume = 1f
                        player.setMediaItem(item)
                        player.prepare()
                        if (startPositionSeconds != null && startPositionSeconds > 0) {
                            player.seekTo((startPositionSeconds * 1000).toLong())
                        }
                        if (autoPlay) player.play() else player.pause()
                    }
                    error = null
                    beginActivePlay(song, reason)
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
        receivedAtMillis: Long,
    ) {
        if (vm.party.isHost) return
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
            originalQueue = queue
            shuffle = false
            this.queue = queue
            queueIndex = index
            currentSong = song
            isRadio = false
            radioStation = null
            error = null
            syncMediaSession()
            startSong(song, null, startPositionSeconds = targetPosition, autoPlay = isPlaying)
            return
        }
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
        if (kotlin.math.abs(clamped - this.position) > 1.0) {
            seekInternal(clamped)
        }
    }

    fun pauseForOtherDevice() {
        if (!isPlaying || vm.party.isActive) return
        withPlayer { player -> player.pause() }
    }

    fun playRadio(station: RadioStation) {
        finishActivePlay()
        playGeneration++
        fadeJob?.cancel()
        fadeOutStarted = false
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
            player.volume = 1f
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
        if (connected.playbackState == Player.STATE_IDLE || connected.playbackState == Player.STATE_ENDED) {
            val song = currentSong ?: return
            startSong(song, null)
            return
        }
        if (connected.isPlaying) {
            fadeJob?.cancel()
            connected.pause()
        } else {
            connected.play()
            if (fadeOutStarted && duration > 0) {
                val remaining = duration - position
                if (remaining > 0.05) fadeVolume(0f, remaining)
            }
        }
        vm.onPlaybackChanged()
    }

    fun tuneUpNext(tuner: UpNextTuner) {
        if (isRadio || vm.party.isFollowing) return
        upNextTuner = tuner
        if (currentSong == null || queueIndex !in queue.indices) return
        // Keep the listening history and the current track, and hand the rest of
        // the queue back to the radio so the next pick follows the new tuner.
        if (queue.size > queueIndex + 1) {
            queue = queue.take(queueIndex + 1)
        }
        shuffle = false
        vm.onPlaybackChanged()
    }

    fun next() {
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "next")
            return
        }
        if (isRadio) return
        val nextIndex = queueIndex + 1
        if (nextIndex in queue.indices) {
            finishActivePlay()
            queueIndex = nextIndex
            currentSong = queue[nextIndex]
            startSong(queue[nextIndex], null)
            return
        }
        if (loadingTail || queue.isEmpty()) return
        loadingTail = true
        val seed = currentSong?.id ?: queue.lastOrNull()?.id
        val exclude = queue.takeLast(50).map { it.id }
        val tuner = upNextTuner
        val baseFilters = vm.homeFilters
        val filters = when (tuner) {
            UpNextTuner.Familiar -> baseFilters.copy(familiarity = 1.0)
            UpNextTuner.Discover -> baseFilters.copy(familiarity = 0.0)
            else -> baseFilters
        }
        scope.launch {
            try {
                val fetched = if (tuner == UpNextTuner.Similar && seed != null) {
                    vm.fetchSimilarSongs(seed, 20).map { it.song }
                } else {
                    vm.fetchRecommendations(exclude, seed, 10, filters).map { it.song }
                }
                val fresh = fetched
                    .filter { candidate -> queue.none { it.id == candidate.id } }
                    .take(10)
                if (fresh.isNotEmpty()) {
                    val start = queue.size
                    queue = queue + fresh
                    finishActivePlay()
                    queueIndex = start
                    currentSong = queue[start]
                    startSong(queue[start], null)
                } else {
                    withPlayer { player -> player.pause() }
                }
            } catch (_: Exception) {
                withPlayer { player -> player.pause() }
            } finally {
                loadingTail = false
            }
        }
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
        val previousIndex = queueIndex - 1
        if (previousIndex in queue.indices) {
            finishActivePlay()
            queueIndex = previousIndex
            currentSong = queue[previousIndex]
            startSong(queue[previousIndex], null)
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
        withPlayer { player ->
            player.seekTo((clamped * 1000).toLong())
            player.volume = baseVolume
        }
        position = clamped
        lastPosition = clamped
        fadeOutStarted = false
        fadeJob?.cancel()
        vm.onPlaybackChanged()
    }

    fun toggleShuffle() {
        if (isRadio || queue.size <= 1) return
        shuffle = !shuffle
        val current = currentSong
        if (shuffle) {
            originalQueue = queue
            val rest = queue.filter { it.id != current?.id }.shuffled()
            queue = if (current != null) listOf(current) + rest else rest
            queueIndex = if (current != null) 0 else queueIndex
        } else {
            val restored = if (originalQueue.isNotEmpty()) originalQueue else queue
            queue = restored
            queueIndex = current?.let { song -> restored.indexOfFirst { it.id == song.id } }
                ?.takeIf { it >= 0 } ?: queueIndex
        }
    }

    fun playNext(song: Song) {
        if (currentSong == null) return
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "queueNext", songId = song.id)
            return
        }
        val updated = queue.toMutableList()
        updated.removeAll { it.id == song.id }
        val currentIndex = updated.indexOfFirst { it.id == currentSong?.id }.coerceAtLeast(0)
        updated.add(min(currentIndex + 1, updated.size), song)
        queue = updated
        queueIndex = updated.indexOfFirst { it.id == currentSong?.id }.coerceAtLeast(0)
        vm.onPlaybackChanged()
    }

    fun addToQueue(song: Song) {
        if (currentSong == null) return
        if (vm.party.isFollowing && !applyingPartyCommand) {
            vm.party.sendCommand(action = "queueEnd", songId = song.id)
            return
        }
        val updated = queue.filter { it.id != song.id } + song
        val currentId = currentSong?.id
        queue = updated
        queueIndex = updated.indexOfFirst { it.id == currentId }.coerceAtLeast(0)
        vm.onPlaybackChanged()
    }

    fun removeFromQueue(songId: String) {
        if (vm.party.isFollowing && !applyingPartyCommand) return
        val index = queue.indexOfFirst { it.id == songId }
        if (index < 0 || index == queueIndex) return
        queue = queue.filterIndexed { position, _ -> position != index }
        if (index < queueIndex) queueIndex -= 1
        vm.onPlaybackChanged()
    }

    fun replaceInQueue(songId: String) {
        if (vm.party.isFollowing || isRadio) return
        val index = queue.indexOfFirst { it.id == songId }
        if (index < 0 || index == queueIndex) return
        val known = queue.map { it.id }
        val seed = currentSong?.id ?: queue.getOrNull(queueIndex)?.id
        val filters = vm.homeFilters
        scope.launch {
            try {
                val replacement = vm.fetchRecommendations(known.takeLast(200), seed, 5, filters)
                    .map { it.song }
                    .firstOrNull { candidate -> known.none { it == candidate.id } }
                    ?: return@launch
                val updated = queue.toMutableList()
                if (index !in updated.indices) return@launch
                updated[index] = replacement
                queue = updated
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
        queue = mutable
        queueIndex = when {
            queueIndex == from -> target
            from < queueIndex && target >= queueIndex -> queueIndex - 1
            from > queueIndex && target <= queueIndex -> queueIndex + 1
            else -> queueIndex
        }.coerceIn(0, (mutable.size - 1).coerceAtLeast(0))
        vm.onPlaybackChanged()
    }

    fun stop() {
        finishActivePlay()
        playGeneration++
        fadeJob?.cancel()
        fadeOutStarted = false
        withPlayer { player ->
            player.stop()
            player.clearMediaItems()
            player.volume = 1f
        }
        currentSong = null
        queue = emptyList()
        queueIndex = -1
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

    fun release() {
        PlaybackBridge.detach(this)
        finishActivePlay()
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
