package com.jesty.android

import androidx.media3.common.C
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.common.audio.BaseAudioProcessor
import java.nio.ByteBuffer
import kotlin.math.PI
import kotlin.math.abs
import kotlin.math.cos
import kotlin.math.pow
import kotlin.math.roundToInt
import kotlin.math.sin

/** Normalized biquad coefficients (a0 = 1). */
data class BiquadCoefficients(
    val b0: Double,
    val b1: Double,
    val b2: Double,
    val a1: Double,
    val a2: Double,
) {
    companion object {
        val UNITY = BiquadCoefficients(1.0, 0.0, 0.0, 0.0, 0.0)

        /**
         * RBJ cookbook peaking EQ, matching Web Audio's `peaking` biquad with
         * `Q` interpreted as the filter quality factor.
         */
        fun peaking(
            sampleRate: Int,
            frequency: Double,
            gainDb: Double,
            q: Double = EQ_BAND_Q,
        ): BiquadCoefficients {
            if (sampleRate <= 0 || frequency <= 0.0 || gainDb == 0.0 || q <= 0.0) {
                return UNITY
            }
            val a = 10.0.pow(gainDb / 40.0)
            val w0 = 2.0 * PI * frequency / sampleRate.toDouble()
            val cosW0 = cos(w0)
            val alpha = sin(w0) / (2.0 * q)
            val b0 = 1.0 + alpha * a
            val b1 = -2.0 * cosW0
            val b2 = 1.0 - alpha * a
            val a0 = 1.0 + alpha / a
            val a1 = -2.0 * cosW0
            val a2 = 1.0 - alpha / a
            return BiquadCoefficients(
                b0 = b0 / a0,
                b1 = b1 / a0,
                b2 = b2 / a0,
                a1 = a1 / a0,
                a2 = a2 / a0,
            )
        }
    }
}

/**
 * A real-time 10-band graphic equalizer for Media3's audio sink pipeline.
 * Reads a thread-safe immutable settings snapshot on every buffer, recomputes
 * the RBJ peaking coefficients when the curve or sample rate changes, and
 * keeps per-channel filter state for any channel count.
 */
class EqualizerAudioProcessor(
    private val settingsProvider: () -> EqualizerDspConfig = { EqualizerRuntime.dspConfig() },
) : BaseAudioProcessor() {

    private companion object {
        const val BAND_COUNT = 10
        const val SMOOTHING_SECONDS = 0.03
        const val LITTLE_EPSILON_DB = 0.005
    }

    private var sampleRate = 44100
    private var channelCount = 2
    private var encoding = C.ENCODING_PCM_16BIT
    private var bytesPerSample = 2
    private var frameSize = 4

    private val currentGains = DoubleArray(BAND_COUNT)
    private val targetGains = DoubleArray(BAND_COUNT)
    private var currentPreampDb = 0.0
    private var targetPreampDb = 0.0
    private var preampLinearGain = 1.0
    private var isFlat = true
    private val coefficients = Array(BAND_COUNT) { BiquadCoefficients.UNITY }
    private var filterStates = DoubleArray(BAND_COUNT * 2 * 2)

    override fun onConfigure(
        inputAudioFormat: AudioProcessor.AudioFormat,
    ): AudioProcessor.AudioFormat {
        val supported = inputAudioFormat.encoding == C.ENCODING_PCM_16BIT ||
            inputAudioFormat.encoding == C.ENCODING_PCM_FLOAT
        if (!supported) {
            // Unknown encodings pass through untouched by leaving this processor inactive.
            return AudioProcessor.AudioFormat.NOT_SET
        }
        sampleRate = inputAudioFormat.sampleRate.coerceAtLeast(1)
        channelCount = inputAudioFormat.channelCount.coerceAtLeast(1)
        encoding = inputAudioFormat.encoding
        bytesPerSample = if (encoding == C.ENCODING_PCM_FLOAT) 4 else 2
        frameSize = bytesPerSample * channelCount
        filterStates = DoubleArray(BAND_COUNT * channelCount * 2)
        return inputAudioFormat
    }

    override fun onFlush() {
        loadTargetFromProvider()
        // Start each new stream/seek at the target curve instead of ramping up from silence.
        currentGains.indices.forEach { index -> currentGains[index] = targetGains[index] }
        currentPreampDb = targetPreampDb
        resetFilterState()
        applyCurrentConfig()
    }

    override fun onReset() {
        resetFilterState()
        isFlat = true
        currentGains.fill(0.0)
        targetGains.fill(0.0)
        currentPreampDb = 0.0
        targetPreampDb = 0.0
        preampLinearGain = 1.0
        coefficients.fill(BiquadCoefficients.UNITY)
    }

    private fun resetFilterState() {
        if (filterStates.size != BAND_COUNT * channelCount * 2) {
            filterStates = DoubleArray(BAND_COUNT * channelCount * 2)
        } else {
            filterStates.fill(0.0)
        }
    }

    private fun loadTargetFromProvider() {
        val config = settingsProvider()
        for (index in targetGains.indices) {
            val rawGain = config.gains.getOrNull(index)
            targetGains[index] = if (rawGain != null && rawGain.isFinite()) {
                rawGain.coerceIn(-EQ_GAIN_LIMIT, EQ_GAIN_LIMIT)
            } else {
                0.0
            }
        }
        targetPreampDb = if (config.preampDb.isFinite()) {
            config.preampDb.coerceIn(-60.0, 12.0)
        } else {
            0.0
        }
    }

    private fun advanceSmoothing(frames: Int): Boolean {
        val smoothingFrames = sampleRate * SMOOTHING_SECONDS
        val step = if (smoothingFrames <= 0.0) {
            1.0
        } else {
            (frames.toDouble() / smoothingFrames).coerceIn(0.0, 1.0)
        }
        var changed = false
        for (index in currentGains.indices) {
            val current = currentGains[index]
            val target = targetGains[index]
            if (current == target) continue
            val diff = target - current
            var next = if (step >= 1.0 || abs(diff) <= 0.01) {
                target
            } else {
                current + diff * step
            }
            if (next != target && abs(target - next) <= 0.01) next = target
            if (next != current) {
                currentGains[index] = next
                changed = true
            }
        }
        if (currentPreampDb != targetPreampDb) {
            val diff = targetPreampDb - currentPreampDb
            var next = if (step >= 1.0 || abs(diff) <= 0.01) {
                targetPreampDb
            } else {
                currentPreampDb + diff * step
            }
            if (next != targetPreampDb && abs(targetPreampDb - next) <= 0.01) next = targetPreampDb
            if (next != currentPreampDb) {
                currentPreampDb = next
                changed = true
            }
        }
        return changed
    }

    private fun applyCurrentConfig() {
        preampLinearGain = preampLinear(currentPreampDb)
        isFlat = currentPreampDb == 0.0 && currentGains.all { it == 0.0 }
        for (index in coefficients.indices) {
            val gain = currentGains[index]
            coefficients[index] = if (gain == 0.0) {
                BiquadCoefficients.UNITY
            } else {
                BiquadCoefficients.peaking(
                    sampleRate = sampleRate,
                    frequency = EQ_BAND_FREQUENCIES[index].toDouble(),
                    gainDb = gain,
                )
            }
        }
    }

    override fun queueInput(inputBuffer: ByteBuffer) {
        if (!inputBuffer.hasRemaining()) return
        val remaining = inputBuffer.remaining()
        val aligned = (remaining / frameSize) * frameSize
        val output = replaceOutputBuffer(remaining)

        if (aligned == 0) {
            val passthrough = ByteArray(remaining)
            inputBuffer.get(passthrough)
            output.put(passthrough)
            output.flip()
            return
        }

        loadTargetFromProvider()
        val frames = aligned / frameSize
        if (advanceSmoothing(frames)) {
            applyCurrentConfig()
        }

        if (isFlat) {
            // Exact passthrough when disabled or flat; clear stale filter history.
            resetFilterState()
            val passthrough = ByteArray(remaining)
            inputBuffer.get(passthrough)
            output.put(passthrough)
            output.flip()
            return
        }

        if (encoding == C.ENCODING_PCM_16BIT) {
            processPcm16(inputBuffer, output, frames)
        } else {
            processFloat(inputBuffer, output, frames)
        }

        val trailing = remaining - aligned
        if (trailing > 0) {
            val tail = ByteArray(trailing)
            inputBuffer.get(tail)
            output.put(tail)
        }
        output.flip()
    }

    private fun processPcm16(inputBuffer: ByteBuffer, output: ByteBuffer, frames: Int) {
        val inverseScale = 1.0 / 32768.0
        val scale = 32768.0
        for (frame in 0 until frames) {
            for (channel in 0 until channelCount) {
                val input = inputBuffer.short.toDouble() * inverseScale
                val processed = processSample(input, channel)
                val sample = (processed * scale).roundToInt().coerceIn(-32768, 32767)
                output.putShort(sample.toShort())
            }
        }
    }

    private fun processFloat(inputBuffer: ByteBuffer, output: ByteBuffer, frames: Int) {
        for (frame in 0 until frames) {
            for (channel in 0 until channelCount) {
                val input = inputBuffer.float.toDouble()
                val processed = processSample(input, channel)
                output.putFloat(processed.toFloat())
            }
        }
    }

    private fun processSample(input: Double, channel: Int): Double {
        var sample = input * preampLinearGain
        for (band in 0 until BAND_COUNT) {
            val coefficient = coefficients[band]
            val stateOffset = (band * channelCount + channel) * 2
            val z1 = filterStates[stateOffset]
            val z2 = filterStates[stateOffset + 1]
            val y = coefficient.b0 * sample + z1
            filterStates[stateOffset] = coefficient.b1 * sample - coefficient.a1 * y + z2
            filterStates[stateOffset + 1] = coefficient.b2 * sample - coefficient.a2 * y
            sample = y
        }
        return sample
    }
}
