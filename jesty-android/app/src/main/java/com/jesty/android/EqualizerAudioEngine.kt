package com.jesty.android

import android.content.Context
import androidx.media3.common.AudioAttributes
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.exoplayer.DefaultRenderersFactory
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.audio.AudioOffloadSupport
import androidx.media3.exoplayer.audio.AudioSink
import androidx.media3.exoplayer.audio.DefaultAudioSink

/**
 * Builds every ExoPlayer in the app with the equalizer AudioProcessor in the
 * audio sink chain. Each player gets its own processor instance so two decks
 * (crossfade) keep independent filter state while sharing the runtime curve.
 */
object JestyAudioEngine {
    fun createExoPlayer(
        context: Context,
        audioAttributes: AudioAttributes,
        handleAudioFocus: Boolean,
        handleAudioBecomingNoisy: Boolean = false,
    ): ExoPlayer {
        EqualizerRuntime.initialize(context)
        val processor = EqualizerAudioProcessor()
        val renderersFactory = EqualizerRenderersFactory(context, processor)
        return ExoPlayer.Builder(context, renderersFactory)
            .setAudioAttributes(audioAttributes, handleAudioFocus)
            .setHandleAudioBecomingNoisy(handleAudioBecomingNoisy)
            .build()
    }
}

private class EqualizerRenderersFactory(
    context: Context,
    private val processor: AudioProcessor,
) : DefaultRenderersFactory(context) {

    init {
        // Float output bypasses the AudioProcessor chain in Media3 1.5.1. Force
        // integer output so the equalizer is always in the active pipeline.
        setEnableAudioFloatOutput(false)
    }

    override fun buildAudioSink(
        context: Context,
        enableFloatOutput: Boolean,
        enableAudioTrackPlaybackParams: Boolean,
    ): AudioSink {
        return DefaultAudioSink.Builder(context)
            .setEnableFloatOutput(false)
            .setEnableAudioTrackPlaybackParams(enableAudioTrackPlaybackParams)
            .setAudioProcessors(arrayOf(processor))
            // Never let offload skip the equalizer.
            .setAudioOffloadSupportProvider { _, _ -> AudioOffloadSupport.DEFAULT_UNSUPPORTED }
            .build()
    }
}
