package com.jesty.android

import androidx.media3.common.C
import androidx.media3.common.audio.AudioProcessor
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.ByteBuffer
import java.nio.ByteOrder
import kotlin.math.PI
import kotlin.math.cos
import kotlin.math.pow
import kotlin.math.sin
import kotlin.math.sqrt

class EqualizerAudioProcessorTest {
    @Test
    fun peakingCoefficientsAreUnityAtZeroGain() {
        val c = BiquadCoefficients.peaking(48000, 1000.0, 0.0)
        assertEquals(BiquadCoefficients.UNITY, c)
        assertEquals(1.0, c.b0, 1e-12)
        assertEquals(0.0, c.b1, 1e-12)
        assertEquals(0.0, c.b2, 1e-12)
        assertEquals(0.0, c.a1, 1e-12)
        assertEquals(0.0, c.a2, 1e-12)
    }

    @Test
    fun peakingCoefficientsHaveExpectedMagnitudeAtCentre() {
        val sampleRate = 48000
        val frequencies = listOf(31.0, 62.0, 125.0, 250.0, 500.0, 1000.0, 2000.0, 4000.0, 8000.0, 16000.0)
        for (frequency in frequencies) {
            for (gain in listOf(-9.0, -6.0, 6.0, 9.0)) {
                val c = BiquadCoefficients.peaking(sampleRate, frequency, gain)
                val magnitude = magnitudeAt(c, sampleRate, frequency)
                val expected = 10.0.pow(gain / 20.0)
                assertEquals("${frequency}Hz ${gain}dB", expected, magnitude, 1e-6)
                assertTrue("stable a1", kotlin.math.abs(c.a1) < 2.0)
                assertTrue("stable a2", kotlin.math.abs(c.a2) < 1.0)
            }
        }
    }

    @Test
    fun peakingMagnitudeFallsOffSymmetricallyAwayFromCentre() {
        val sampleRate = 48000
        val frequency = 1000.0
        val c = BiquadCoefficients.peaking(sampleRate, frequency, 6.0, EQ_BAND_Q)
        val centre = magnitudeAt(c, sampleRate, frequency)
        val high = magnitudeAt(c, sampleRate, frequency * 2.0)
        val low = magnitudeAt(c, sampleRate, frequency / 2.0)
        assertTrue(centre > high)
        assertTrue(centre > low)
        assertEquals(low, high, 0.05)
        assertTrue(high > 1.0)
    }

    @Test
    fun flatProcessorPassesPcm16ThroughExactly() {
        val processor = EqualizerAudioProcessor { flatDspConfig }
        val format = AudioProcessor.AudioFormat(48000, 2, C.ENCODING_PCM_16BIT)
        assertEquals(format, processor.configure(format))
        assertTrue(processor.isActive())
        processor.flush()

        val samples = shortArrayOf(1000, -2000, 3000, -4000, 12345, -12345)
        val input = ByteBuffer.allocateDirect(samples.size * 2)
            .order(ByteOrder.nativeOrder())
        samples.forEach { input.putShort(it) }
        input.flip()

        processor.queueInput(input)
        val output = processor.getOutput()
        assertEquals(samples.size * 2, output.remaining())
        val result = ShortArray(samples.size) { output.short }
        assertTrue(samples.contentEquals(result))
    }

    @Test
    fun appliesPreampAndClamps16BitOutput() {
        val processor = EqualizerAudioProcessor {
            EqualizerDspConfig(flatGains(), preampDb = -6.0)
        }
        val format = AudioProcessor.AudioFormat(48000, 2, C.ENCODING_PCM_16BIT)
        processor.configure(format)
        processor.flush()

        val input = ByteBuffer.allocateDirect(4).order(ByteOrder.nativeOrder())
        input.putShort(16384).putShort(16384).flip()
        processor.queueInput(input)
        val output = processor.getOutput()
        val expected = (16384.0 * 10.0.pow(-6.0 / 20.0)).toInt()
        val first = output.short.toInt()
        val second = output.short.toInt()
        assertTrue(kotlin.math.abs(expected - first) <= 1)
        assertTrue(kotlin.math.abs(expected - second) <= 1)

        val boostProcessor = EqualizerAudioProcessor {
            EqualizerDspConfig(flatGains(), preampDb = 12.0)
        }
        boostProcessor.configure(format)
        boostProcessor.flush()
        val loud = ByteBuffer.allocateDirect(4).order(ByteOrder.nativeOrder())
        loud.putShort(16000).putShort(-16000).flip()
        boostProcessor.queueInput(loud)
        val boosted = boostProcessor.getOutput()
        assertEquals(32767.toShort(), boosted.short)
        assertEquals((-32768).toShort(), boosted.short)
    }

    @Test
    fun handlesFloatEncodingOneChannelAndPassesUnknownFormats() {
        val processor = EqualizerAudioProcessor { flatDspConfig }
        val floatFormat = AudioProcessor.AudioFormat(44100, 1, C.ENCODING_PCM_FLOAT)
        assertEquals(floatFormat, processor.configure(floatFormat))
        assertTrue(processor.isActive())
        processor.flush()

        val values = floatArrayOf(0.25f, -0.5f, 0.75f)
        val input = ByteBuffer.allocateDirect(values.size * 4).order(ByteOrder.nativeOrder())
        values.forEach { input.putFloat(it) }
        input.flip()
        processor.queueInput(input)
        val output = processor.getOutput()
        assertEquals(values.size * 4, output.remaining())
        val result = FloatArray(values.size) { output.float }
        assertTrue(values.contentEquals(result))

        val preamp = EqualizerAudioProcessor {
            EqualizerDspConfig(flatGains(), preampDb = -6.0)
        }
        preamp.configure(floatFormat)
        preamp.flush()
        val input2 = ByteBuffer.allocateDirect(4).order(ByteOrder.nativeOrder())
        input2.putFloat(0.5f).flip()
        preamp.queueInput(input2)
        val output2 = preamp.getOutput()
        assertEquals(0.5f * 10.0.pow(-6.0 / 20.0).toFloat(), output2.float, 1e-5f)

        val unknown = EqualizerAudioProcessor { flatDspConfig }
        val unknownFormat = AudioProcessor.AudioFormat(48000, 2, C.ENCODING_PCM_24BIT)
        assertEquals(AudioProcessor.AudioFormat.NOT_SET, unknown.configure(unknownFormat))
        assertFalse(unknown.isActive())
    }

    @Test
    fun keepsIndependentPerChannelFilterStateAndFrameSize() {
        val processor = EqualizerAudioProcessor {
            val gains = flatGains().toMutableList()
            gains[0] = 12.0
            EqualizerDspConfig(gains, preampDb = 0.0)
        }
        val format = AudioProcessor.AudioFormat(48000, 2, C.ENCODING_PCM_16BIT)
        processor.configure(format)
        processor.flush()

        val frames = 64
        val input = ByteBuffer.allocateDirect(frames * 4).order(ByteOrder.nativeOrder())
        for (frame in 0 until frames) {
            input.putShort(if (frame == 0) 16000.toShort() else 0)
            input.putShort(0)
        }
        input.flip()
        processor.queueInput(input)
        val output = processor.getOutput()
        assertEquals(frames * 4, output.remaining())

        val left = ShortArray(frames)
        val right = ShortArray(frames)
        for (frame in 0 until frames) {
            left[frame] = output.short
            right[frame] = output.short
        }
        // Right channel was silent and must stay silent; left channel rings.
        assertTrue(left.any { it.toInt() != 0 })
        assertTrue(right.all { it.toInt() == 0 })
    }

    @Test
    fun preservesPartialTrailingFrameBytes() {
        val processor = EqualizerAudioProcessor { flatDspConfig }
        val format = AudioProcessor.AudioFormat(48000, 2, C.ENCODING_PCM_16BIT)
        processor.configure(format)
        processor.flush()

        val input = ByteBuffer.allocateDirect(7).order(ByteOrder.nativeOrder())
        val bytes = byteArrayOf(1, 2, 3, 4, 5, 6, 7)
        input.put(bytes).flip()
        processor.queueInput(input)
        val output = processor.getOutput()
        assertEquals(7, output.remaining())
        val result = ByteArray(7)
        output.get(result)
        assertTrue(bytes.contentEquals(result))
    }

    private fun magnitudeAt(c: BiquadCoefficients, sampleRate: Int, frequency: Double): Double {
        val w = 2.0 * PI * frequency / sampleRate
        val cos1 = cos(w)
        val sin1 = sin(w)
        val cos2 = cos(2.0 * w)
        val sin2 = sin(2.0 * w)
        val numeratorReal = c.b0 + c.b1 * cos1 + c.b2 * cos2
        val numeratorImag = -(c.b1 * sin1 + c.b2 * sin2)
        val denominatorReal = 1.0 + c.a1 * cos1 + c.a2 * cos2
        val denominatorImag = -(c.a1 * sin1 + c.a2 * sin2)
        val num = sqrt(numeratorReal * numeratorReal + numeratorImag * numeratorImag)
        val den = sqrt(denominatorReal * denominatorReal + denominatorImag * denominatorImag)
        return num / den
    }
}
