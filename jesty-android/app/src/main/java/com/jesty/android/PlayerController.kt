package com.jesty.android

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.media3.common.MediaItem
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player
import androidx.media3.exoplayer.ExoPlayer
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.util.UUID
import kotlin.math.max
import kotlin.math.min
import kotlin.math.pow
import kotlin.math.roundToInt

class PlayerController(private val vm: JestyViewModel, context: Context) {
    private val exo = ExoPlayer.Builder(context.applicationContext).build()
    private val scope = CoroutineScope(Dispatchers.Main + SupervisorJob())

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

    private var originalQueue: List<Song> = emptyList()
    private var baseVolume = 1f
    private var lastGainDb: Double? = null
    private var fadeJob: Job? = null
    private var fadeOutStarted = false
    private var playGeneration = 0
    private var loadingTail = false

    private var sessionId = UUID.randomUUID().toString()
    private var lastPlayAt = 0L
    private var activePlaySongId: String? = null
    private var activePlaySessionId: String? = null
    private var activePlayReason: String? = null
    private var listenedSeconds = 0.0
    private var lastPosition = 0.0

    init {
        exo.addListener(object : Player.Listener {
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
        })

        scope.launch {
            while (isActive) {
                updateProgress()
                delay(500)
            }
        }
    }

    private fun updateProgress() {
        val current = exo.currentPosition
        if (current >= 0) {
            position = current / 1000.0
        }
        val total = exo.duration
        if (total > 0 && total != androidx.media3.common.C.TIME_UNSET) {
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
        val start = exo.volume
        val totalSteps = max(1, (seconds * 20).roundToInt())
        val stepDelay = max(10L, (seconds * 1000 / totalSteps).toLong())
        fadeJob = scope.launch {
            for (step in 1..totalSteps) {
                if (!isActive) return@launch
                val progress = step.toFloat() / totalSteps
                exo.volume = (start + (target - start) * progress).coerceIn(0f, 1f)
                delay(stepDelay)
            }
        }
    }

    fun onPreferencesChanged() {
        baseVolume = gainToVolume(lastGainDb)
        if (fadeJob?.isActive != true) {
            exo.volume = if (fadeOutStarted) 0f else baseVolume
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
        finishActivePlay()
        originalQueue = list
        shuffle = false
        queue = list
        queueIndex = if (index in list.indices) index else 0
        currentSong = song
        isRadio = false
        radioStation = null
        error = null
        startSong(song, reason)
    }

    fun playQueueIndex(index: Int) {
        if (!queue.indices.contains(index)) return
        finishActivePlay()
        queueIndex = index
        currentSong = queue[index]
        isRadio = false
        radioStation = null
        error = null
        startSong(queue[index], null)
    }

    private fun startSong(song: Song, reason: String?) {
        val generation = ++playGeneration
        fadeJob?.cancel()
        fadeOutStarted = false
        scope.launch {
            try {
                val ticket = vm.playbackTicket(song.id)
                if (generation != playGeneration) return@launch
                val url = vm.streamUrl(ticket)
                lastGainDb = ticket.gainDb
                baseVolume = gainToVolume(ticket.gainDb)
                fadeJob?.cancel()
                exo.volume = if (vm.crossfadeSeconds > 0) 0f else baseVolume
                exo.setMediaItem(MediaItem.fromUri(url))
                exo.prepare()
                exo.playWhenReady = true
                position = 0.0
                duration = (song.durationSeconds ?: 0).toDouble()
                lastPosition = 0.0
                error = null
                if (vm.crossfadeSeconds > 0) {
                    fadeVolume(baseVolume, min(0.5, vm.crossfadeSeconds * 0.25))
                }
                beginActivePlay(song, reason)
            } catch (failure: Exception) {
                if (generation != playGeneration) return@launch
                error = failure.message ?: "Could not start playback."
                isPlaying = false
            }
        }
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
        error = null
        lastGainDb = null
        baseVolume = 1f
        exo.volume = 1f
        position = 0.0
        duration = 0.0
        exo.setMediaItem(MediaItem.fromUri(station.streamUrl))
        exo.prepare()
        exo.playWhenReady = true
    }

    fun togglePlayPause() {
        if (currentSong == null && !isRadio) return
        if (isRadio) {
            if (exo.isPlaying) exo.pause() else {
                if (exo.playbackState == Player.STATE_IDLE) {
                    radioStation?.let { station ->
                        exo.setMediaItem(MediaItem.fromUri(station.streamUrl))
                        exo.prepare()
                    }
                }
                exo.playWhenReady = true
            }
            return
        }
        if (exo.playbackState == Player.STATE_IDLE || exo.playbackState == Player.STATE_ENDED) {
            val song = currentSong ?: return
            startSong(song, null)
            return
        }
        if (exo.isPlaying) {
            fadeJob?.cancel()
            exo.pause()
        } else {
            exo.playWhenReady = true
            if (fadeOutStarted && duration > 0) {
                val remaining = duration - position
                if (remaining > 0.05) fadeVolume(0f, remaining)
            }
        }
    }

    fun next() {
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
        scope.launch {
            try {
                val fresh = vm.fetchRecommendations(exclude, seed, 10)
                    .map { it.song }
                    .filter { candidate -> queue.none { it.id == candidate.id } }
                if (fresh.isNotEmpty()) {
                    val start = queue.size
                    queue = queue + fresh
                    finishActivePlay()
                    queueIndex = start
                    currentSong = queue[start]
                    startSong(queue[start], null)
                } else {
                    exo.pause()
                }
            } catch (_: Exception) {
                exo.pause()
            } finally {
                loadingTail = false
            }
        }
    }

    fun previous() {
        if (isRadio) return
        if (position > 5) {
            seekTo(0.0)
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
        if (isRadio) return
        val limit = if (duration > 0) duration else seconds
        val clamped = seconds.coerceIn(0.0, limit)
        exo.seekTo((clamped * 1000).toLong())
        position = clamped
        lastPosition = clamped
        fadeOutStarted = false
        fadeJob?.cancel()
        exo.volume = baseVolume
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
        val updated = queue.toMutableList()
        updated.removeAll { it.id == song.id }
        val currentIndex = updated.indexOfFirst { it.id == currentSong?.id }.coerceAtLeast(0)
        updated.add(min(currentIndex + 1, updated.size), song)
        queue = updated
        queueIndex = updated.indexOfFirst { it.id == currentSong?.id }.coerceAtLeast(0)
    }

    fun addToQueue(song: Song) {
        if (currentSong == null) return
        val updated = queue.filter { it.id != song.id } + song
        val currentId = currentSong?.id
        queue = updated
        queueIndex = updated.indexOfFirst { it.id == currentId }.coerceAtLeast(0)
    }

    fun stop() {
        finishActivePlay()
        playGeneration++
        fadeJob?.cancel()
        fadeOutStarted = false
        exo.stop()
        exo.clearMediaItems()
        currentSong = null
        queue = emptyList()
        queueIndex = -1
        originalQueue = emptyList()
        shuffle = false
        isPlaying = false
        isBuffering = false
        isRadio = false
        radioStation = null
        error = null
        position = 0.0
        duration = 0.0
        lastGainDb = null
        baseVolume = 1f
    }

    fun release() {
        finishActivePlay()
        scope.launch {
            // Give the result a moment to leave before the player goes away.
            delay(200)
            exo.release()
        }
    }
}
