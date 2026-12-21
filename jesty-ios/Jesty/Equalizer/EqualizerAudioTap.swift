import AVFoundation
import AudioToolbox
import Foundation
import MediaToolbox
import os

/// Lock-protected snapshot shared between the main-thread settings store and
/// the real-time audio processing tap. The audio callback never touches main
/// thread state or allocates: it copies the ten floats into its own buffer
/// while holding the lock.
struct EqualizerRuntimeSnapshot {
    let version: UInt64
    let enabled: Bool
    let preampDb: Float
}

final class EqualizerRuntime {
    static let shared = EqualizerRuntime()

    private let lock: UnsafeMutablePointer<os_unfair_lock_s> = {
        let pointer = UnsafeMutablePointer<os_unfair_lock_s>.allocate(capacity: 1)
        pointer.initialize(to: os_unfair_lock_s())
        return pointer
    }()

    private let gains: UnsafeMutablePointer<Float> = {
        let pointer = UnsafeMutablePointer<Float>.allocate(capacity: EqualizerConstants.bandCount)
        pointer.initialize(repeating: 0, count: EqualizerConstants.bandCount)
        return pointer
    }()

    private var enabled = false
    private var preampDb: Float = 0
    private var version: UInt64 = 0

    private init() {}

    func update(enabled: Bool, gains: [Double], preampDb: Double) {
        os_unfair_lock_lock(lock)
        self.enabled = enabled
        for index in 0..<EqualizerConstants.bandCount {
            self.gains[index] = Float(gains.indices.contains(index) ? gains[index] : 0)
        }
        self.preampDb = Float(preampDb)
        self.version &+= 1
        os_unfair_lock_unlock(lock)
    }

    func snapshot(into destination: UnsafeMutablePointer<Float>) -> EqualizerRuntimeSnapshot {
        os_unfair_lock_lock(lock)
        for index in 0..<EqualizerConstants.bandCount {
            destination[index] = gains[index]
        }
        let result = EqualizerRuntimeSnapshot(
            version: version,
            enabled: enabled,
            preampDb: preampDb
        )
        os_unfair_lock_unlock(lock)
        return result
    }
}

/// RBJ cookbook peaking biquad chain matching the desktop Web Audio graph:
/// ten bands at the fixed graphic frequencies, Q = 1.41, plus a preamp gain.
private final class EqualizerTapProcessor {
    private static let bandQ = 1.41
    private static let frequencies: [Double] = EqualizerBands.frequencies

    private let coefficients: UnsafeMutablePointer<Double>
    private let gainBuffer: UnsafeMutablePointer<Float>
    private var states: UnsafeMutablePointer<Double>?

    private var maxChannels = 0
    private var sampleRate: Double = 48_000
    private var isFloatFormat = true
    private var isInterleaved = true
    private var bytesPerSample = 4
    private var supportedFormat = false
    private var prepared = false

    private var needsRecompute = true
    private var lastVersion: UInt64 = 0
    private var bypass = true
    private var preampLinear: Double = 1

    init() {
        let coefficientCount = EqualizerConstants.bandCount * 5
        coefficients = UnsafeMutablePointer<Double>.allocate(capacity: coefficientCount)
        coefficients.initialize(repeating: 0, count: coefficientCount)
        gainBuffer = UnsafeMutablePointer<Float>.allocate(capacity: EqualizerConstants.bandCount)
        gainBuffer.initialize(repeating: 0, count: EqualizerConstants.bandCount)
    }

    deinit {
        coefficients.deallocate()
        gainBuffer.deallocate()
        states?.deallocate()
    }

    // MARK: - Tap lifecycle (audio thread)

    func prepare(format: AudioStreamBasicDescription, maxFrames: Int) {
        _ = maxFrames
        states?.deallocate()
        states = nil
        maxChannels = 0
        prepared = true
        needsRecompute = true

        let channels = Int(format.mChannelsPerFrame)
        let bits = Int(format.mBitsPerChannel)
        let flags = format.mFormatFlags
        let isLinearPCM = format.mFormatID == kAudioFormatLinearPCM
        let isFloat = (flags & kAudioFormatFlagIsFloat) != 0
        let isSignedInteger = (flags & kAudioFormatFlagIsSignedInteger) != 0
        let isPacked = (flags & kAudioFormatFlagIsPacked) != 0
        let isNonInterleaved = (flags & kAudioFormatFlagIsNonInterleaved) != 0

        sampleRate = format.mSampleRate > 0 ? format.mSampleRate : 48_000
        isInterleaved = !isNonInterleaved
        isFloatFormat = isFloat && bits == 32
        bytesPerSample = bits / 8
        supportedFormat = isLinearPCM
            && isPacked
            && channels > 0
            && ((isFloat && bits == 32) || (isSignedInteger && bits == 16))

        if supportedFormat {
            let count = channels * EqualizerConstants.bandCount * 2
            let pointer = UnsafeMutablePointer<Double>.allocate(capacity: count)
            pointer.initialize(repeating: 0, count: count)
            states = pointer
            maxChannels = channels
        }
    }

    func unprepare() {
        states?.deallocate()
        states = nil
        maxChannels = 0
        supportedFormat = false
        prepared = false
    }

    func process(
        frames: Int,
        bufferList: UnsafeMutablePointer<AudioBufferList>,
        flags: MTAudioProcessingTapFlags
    ) {
        guard prepared, frames > 0 else { return }
        let snapshot = EqualizerRuntime.shared.snapshot(into: gainBuffer)
        if needsRecompute || snapshot.version != lastVersion {
            applySnapshot(snapshot)
        }
        guard !bypass, supportedFormat, let states else { return }

        if flags & MTAudioProcessingTapFlags(kMTAudioProcessingTapFlag_StartOfStream) != 0 {
            resetStates(states)
        }

        let buffers = UnsafeMutableAudioBufferListPointer(bufferList)
        let bufferCount = buffers.count
        var channelOffset = 0
        for bufferIndex in 0..<bufferCount {
            let buffer = buffers[bufferIndex]
            let channelCount = Int(buffer.mNumberChannels)
            guard channelCount > 0 else { continue }
            guard let data = buffer.mData else {
                channelOffset += channelCount
                continue
            }
            let neededBytes = frames * channelCount * bytesPerSample
            guard Int(buffer.mDataByteSize) >= neededBytes else {
                channelOffset += channelCount
                continue
            }

            if isInterleaved {
                if isFloatFormat {
                    processFloatInterleaved(
                        data.assumingMemoryBound(to: Float.self),
                        frames: frames,
                        channelCount: channelCount,
                        channelOffset: channelOffset,
                        states: states
                    )
                } else {
                    processInt16Interleaved(
                        data.assumingMemoryBound(to: Int16.self),
                        frames: frames,
                        channelCount: channelCount,
                        channelOffset: channelOffset,
                        states: states
                    )
                }
            } else if isFloatFormat {
                processFloatNonInterleaved(
                    data.assumingMemoryBound(to: Float.self),
                    frames: frames,
                    channelCount: channelCount,
                    channelOffset: channelOffset,
                    states: states
                )
            } else {
                processInt16NonInterleaved(
                    data.assumingMemoryBound(to: Int16.self),
                    frames: frames,
                    channelCount: channelCount,
                    channelOffset: channelOffset,
                    states: states
                )
            }
            channelOffset += channelCount
        }
    }

    // MARK: - Coefficients and state

    private func applySnapshot(_ snapshot: EqualizerRuntimeSnapshot) {
        lastVersion = snapshot.version
        needsRecompute = false

        preampLinear = snapshot.enabled ? pow(10.0, Double(snapshot.preampDb) / 20.0) : 1.0
        var anyGain = false
        for index in 0..<EqualizerConstants.bandCount where abs(Double(gainBuffer[index])) >= 0.0001 {
            anyGain = true
        }
        bypass = !snapshot.enabled || (!anyGain && abs(Double(snapshot.preampDb)) < 0.0001)
        guard !bypass else { return }

        let fs = sampleRate > 0 ? sampleRate : 48_000
        let frequencies = Self.frequencies
        for band in 0..<EqualizerConstants.bandCount {
            let gainDb = Double(gainBuffer[band])
            let a = pow(10.0, gainDb / 40.0)
            let w0 = 2.0 * Double.pi * frequencies[band] / fs
            let cosW = cos(w0)
            let sinW = sin(w0)
            let alpha = sinW / (2.0 * Self.bandQ)
            let b0 = 1.0 + alpha * a
            let b1 = -2.0 * cosW
            let b2 = 1.0 - alpha * a
            let a0 = 1.0 + alpha / a
            let a1 = -2.0 * cosW
            let a2 = 1.0 - alpha / a
            let offset = band * 5
            guard a0.isFinite, abs(a0) > 1e-9 else {
                coefficients[offset] = 1
                coefficients[offset + 1] = 0
                coefficients[offset + 2] = 0
                coefficients[offset + 3] = 0
                coefficients[offset + 4] = 0
                continue
            }
            let invA0 = 1.0 / a0
            coefficients[offset] = b0 * invA0
            coefficients[offset + 1] = b1 * invA0
            coefficients[offset + 2] = b2 * invA0
            coefficients[offset + 3] = a1 * invA0
            coefficients[offset + 4] = a2 * invA0
        }
    }

    private func resetStates(_ states: UnsafeMutablePointer<Double>) {
        let count = maxChannels * EqualizerConstants.bandCount * 2
        for index in 0..<count {
            states[index] = 0
        }
    }

    @inline(__always)
    private func processSample(
        channel: Int,
        sample: Double,
        states: UnsafeMutablePointer<Double>
    ) -> Double {
        var value = sample * preampLinear
        let bandBase = channel * EqualizerConstants.bandCount
        var coefficientOffset = 0
        for band in 0..<EqualizerConstants.bandCount {
            let b0 = coefficients[coefficientOffset]
            let b1 = coefficients[coefficientOffset + 1]
            let b2 = coefficients[coefficientOffset + 2]
            let a1 = coefficients[coefficientOffset + 3]
            let a2 = coefficients[coefficientOffset + 4]
            let stateIndex = (bandBase + band) * 2
            let input = value
            let output = b0 * input + states[stateIndex]
            states[stateIndex] = b1 * input - a1 * output + states[stateIndex + 1]
            states[stateIndex + 1] = b2 * input - a2 * output
            value = output
            coefficientOffset += 5
        }
        return value
    }

    // MARK: - Float processing

    private func processFloatInterleaved(
        _ base: UnsafeMutablePointer<Float>,
        frames: Int,
        channelCount: Int,
        channelOffset: Int,
        states: UnsafeMutablePointer<Double>
    ) {
        let channelLimit = maxChannels
        for frame in 0..<frames {
            let row = frame * channelCount
            for localChannel in 0..<channelCount {
                let channel = channelOffset + localChannel
                guard channel < channelLimit else { continue }
                let pointer = base + row + localChannel
                let processed = processSample(
                    channel: channel,
                    sample: Double(pointer.pointee),
                    states: states
                )
                pointer.pointee = Float(processed)
            }
        }
    }

    private func processFloatNonInterleaved(
        _ base: UnsafeMutablePointer<Float>,
        frames: Int,
        channelCount: Int,
        channelOffset: Int,
        states: UnsafeMutablePointer<Double>
    ) {
        let channelLimit = maxChannels
        for localChannel in 0..<channelCount {
            let channel = channelOffset + localChannel
            guard channel < channelLimit else { continue }
            let plane = base + localChannel * frames
            for frame in 0..<frames {
                let pointer = plane + frame
                let processed = processSample(
                    channel: channel,
                    sample: Double(pointer.pointee),
                    states: states
                )
                pointer.pointee = Float(processed)
            }
        }
    }

    // MARK: - Int16 processing

    @inline(__always)
    private func writeInt16(
        _ processed: Double,
        to pointer: UnsafeMutablePointer<Int16>
    ) {
        let scaled = processed.isFinite ? processed * 32768.0 : 0.0
        let clamped = max(-32768.0, min(32767.0, scaled))
        pointer.pointee = Int16(clamped.rounded())
    }

    private func processInt16Interleaved(
        _ base: UnsafeMutablePointer<Int16>,
        frames: Int,
        channelCount: Int,
        channelOffset: Int,
        states: UnsafeMutablePointer<Double>
    ) {
        let channelLimit = maxChannels
        for frame in 0..<frames {
            let row = frame * channelCount
            for localChannel in 0..<channelCount {
                let channel = channelOffset + localChannel
                guard channel < channelLimit else { continue }
                let pointer = base + row + localChannel
                let input = Double(pointer.pointee) / 32768.0
                let processed = processSample(channel: channel, sample: input, states: states)
                writeInt16(processed, to: pointer)
            }
        }
    }

    private func processInt16NonInterleaved(
        _ base: UnsafeMutablePointer<Int16>,
        frames: Int,
        channelCount: Int,
        channelOffset: Int,
        states: UnsafeMutablePointer<Double>
    ) {
        let channelLimit = maxChannels
        for localChannel in 0..<channelCount {
            let channel = channelOffset + localChannel
            guard channel < channelLimit else { continue }
            let plane = base + localChannel * frames
            for frame in 0..<frames {
                let pointer = plane + frame
                let input = Double(pointer.pointee) / 32768.0
                let processed = processSample(channel: channel, sample: input, states: states)
                writeInt16(processed, to: pointer)
            }
        }
    }
}

// MARK: - C callbacks

private func equalizerTapInit(
    tap: MTAudioProcessingTap,
    clientInfo: UnsafeMutableRawPointer?,
    tapStorageOut: UnsafeMutablePointer<UnsafeMutableRawPointer?>
) {
    tapStorageOut.pointee = clientInfo
}

private func equalizerTapFinalize(tap: MTAudioProcessingTap) {
    let storage = MTAudioProcessingTapGetStorage(tap)
    _ = Unmanaged<EqualizerTapProcessor>.fromOpaque(storage).takeRetainedValue()
}

private func equalizerTapPrepare(
    tap: MTAudioProcessingTap,
    maxFrames: CMItemCount,
    processingFormat: UnsafePointer<AudioStreamBasicDescription>
) {
    let processor = Unmanaged<EqualizerTapProcessor>
        .fromOpaque(MTAudioProcessingTapGetStorage(tap))
        .takeUnretainedValue()
    processor.prepare(format: processingFormat.pointee, maxFrames: Int(maxFrames))
}

private func equalizerTapUnprepare(tap: MTAudioProcessingTap) {
    let processor = Unmanaged<EqualizerTapProcessor>
        .fromOpaque(MTAudioProcessingTapGetStorage(tap))
        .takeUnretainedValue()
    processor.unprepare()
}

private func equalizerTapProcess(
    tap: MTAudioProcessingTap,
    numberFrames: CMItemCount,
    flags: MTAudioProcessingTapFlags,
    bufferListInOut: UnsafeMutablePointer<AudioBufferList>,
    numberFramesOut: UnsafeMutablePointer<CMItemCount>,
    flagsOut: UnsafeMutablePointer<MTAudioProcessingTapFlags>
) {
    let status = MTAudioProcessingTapGetSourceAudio(
        tap,
        numberFrames,
        bufferListInOut,
        flagsOut,
        nil,
        numberFramesOut
    )
    guard status == noErr else {
        numberFramesOut.pointee = 0
        flagsOut.pointee = 0
        return
    }
    let processor = Unmanaged<EqualizerTapProcessor>
        .fromOpaque(MTAudioProcessingTapGetStorage(tap))
        .takeUnretainedValue()
    processor.process(
        frames: Int(numberFramesOut.pointee),
        bufferList: bufferListInOut,
        flags: flagsOut.pointee
    )
}

// MARK: - AVPlayerItem helper

enum EqualizerAudioMix {
    /// Builds a fresh audio mix containing a processing tap for one AVPlayerItem.
    /// Each item gets its own tap; the tap reads the shared runtime snapshot so
    /// settings changes apply immediately without rebuilding the item.
    ///
    /// The input parameters must be created with the asset's real audio track
    /// (and its track ID). `AVMutableAudioMixInputParameters()` without a track
    /// keeps `kCMPersistentTrackID_Invalid` (0), and AVFoundation then often
    /// skips the tap altogether on progressive/streamed media.
    static func make(for item: AVPlayerItem) async -> AVAudioMix? {
        let tracks: [AVAssetTrack]
        do {
            tracks = try await item.asset.loadTracks(withMediaType: .audio)
        } catch {
            return nil
        }
        guard !tracks.isEmpty else { return nil }

        var inputs: [AVMutableAudioMixInputParameters] = []
        for track in tracks {
            guard let tap = makeTap() else { continue }
            let parameters = AVMutableAudioMixInputParameters(track: track)
            parameters.trackID = track.trackID
            parameters.audioTapProcessor = tap
            inputs.append(parameters)
        }
        guard !inputs.isEmpty else { return nil }

        let mix = AVMutableAudioMix()
        mix.inputParameters = inputs
        return mix
    }

    private static func makeTap() -> MTAudioProcessingTap? {
        let processor = EqualizerTapProcessor()
        let clientInfo = Unmanaged.passRetained(processor).toOpaque()
        var callbacks = MTAudioProcessingTapCallbacks(
            version: kMTAudioProcessingTapCallbacksVersion_0,
            clientInfo: clientInfo,
            init: equalizerTapInit,
            finalize: equalizerTapFinalize,
            prepare: equalizerTapPrepare,
            unprepare: equalizerTapUnprepare,
            process: equalizerTapProcess
        )
        var tap: MTAudioProcessingTap?
        let status = MTAudioProcessingTapCreate(
            kCFAllocatorDefault,
            &callbacks,
            kMTAudioProcessingTapCreationFlag_PostEffects,
            &tap
        )
        guard status == noErr, let tap else {
            Unmanaged<EqualizerTapProcessor>.fromOpaque(clientInfo).release()
            return nil
        }
        return tap
    }
}
