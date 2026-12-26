import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { playRadioDjClip, radioDjHostVolume } from './radioDj'

interface FakeGainParam {
  value: number
  cancelScheduledValues: (time: number) => void
  setValueAtTime: (value: number, time: number) => void
  linearRampToValueAtTime: (value: number, time: number) => void
}

class FakeAudioElement {
  static instances: FakeAudioElement[] = []
  static nextReadyState = 0
  static nextDuration = 10
  src: string
  volume = 1
  currentTime = 0
  duration = 10
  readyState = 0
  paused = false
  ended = false
  onended: (() => void) | null = null
  onerror: (() => void) | null = null
  metadataListeners: (() => void)[] = []
  addEventListener = vi.fn((event: string, listener: () => void) => {
    if (event === 'loadedmetadata') this.metadataListeners.push(listener)
  })
  removeEventListener = vi.fn((event: string, listener: () => void) => {
    if (event === 'loadedmetadata') {
      this.metadataListeners = this.metadataListeners.filter((item) => item !== listener)
    }
  })
  pause = vi.fn()
  removeAttribute = vi.fn()
  play = vi.fn(() => Promise.resolve())

  constructor(src = '') {
    this.src = src
    this.readyState = FakeAudioElement.nextReadyState
    this.duration = FakeAudioElement.nextDuration
    FakeAudioElement.instances.push(this)
  }
}

const gainParams: FakeGainParam[] = []

class FakeAudioContext {
  state = 'running'
  currentTime = 0
  destination = {}
  close = vi.fn(() => Promise.resolve())
  resume = vi.fn(() => Promise.resolve())
  createMediaElementSource = vi.fn(() => ({ connect: vi.fn() }))
  createBiquadFilter = vi.fn(() => ({
    type: '',
    frequency: { value: 0 },
    Q: { value: 0 },
    gain: { value: 0 },
    connect: vi.fn(),
  }))
  createDynamicsCompressor = vi.fn(() => ({
    threshold: { value: 0 },
    ratio: { value: 0 },
    attack: { value: 0 },
    release: { value: 0 },
    connect: vi.fn(),
  }))
  createGain = vi.fn(() => {
    const param: FakeGainParam = {
      value: 1,
      cancelScheduledValues: vi.fn(),
      setValueAtTime: vi.fn(),
      linearRampToValueAtTime: vi.fn(),
    }
    gainParams.push(param)
    return { gain: param, connect: vi.fn() }
  })
}

describe('playRadioDjClip', () => {
  const originalAudio = window.Audio
  const originalAudioContext = window.AudioContext

  beforeEach(() => {
    FakeAudioElement.instances = []
    FakeAudioElement.nextReadyState = 0
    FakeAudioElement.nextDuration = 10
    gainParams.length = 0
    Object.defineProperty(window, 'Audio', {
      configurable: true,
      value: FakeAudioElement,
    })
    Object.defineProperty(window, 'AudioContext', {
      configurable: true,
      value: FakeAudioContext,
    })
  })

  afterEach(() => {
    vi.useRealTimers()
    Object.defineProperty(window, 'Audio', { configurable: true, value: originalAudio })
    Object.defineProperty(window, 'AudioContext', {
      configurable: true,
      value: originalAudioContext,
    })
  })

  it('ramps the voice down briefly before stopping and reports done once', () => {
    vi.useFakeTimers()
    const onDone = vi.fn()
    const playback = playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.8,
      onDone,
    })
    const master = gainParams[1]
    if (!master) throw new Error('Master gain node was not created')

    playback.stop()
    playback.stop()
    expect(onDone).not.toHaveBeenCalled()
    expect(master.cancelScheduledValues).toHaveBeenCalled()
    expect(master.linearRampToValueAtTime).toHaveBeenCalledWith(0, 0.09)

    vi.advanceTimersByTime(109)
    expect(onDone).not.toHaveBeenCalled()
    vi.advanceTimersByTime(1)
    expect(onDone).toHaveBeenCalledTimes(1)
    expect(FakeAudioElement.instances[0]!.pause).toHaveBeenCalled()
  })

  it('fades the voice in when playback starts', async () => {
    vi.useFakeTimers()
    playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.8,
      onDone: vi.fn(),
    })
    await Promise.resolve()
    const master = gainParams[1]
    if (!master) throw new Error('Master gain node was not created')
    expect(master.cancelScheduledValues).toHaveBeenCalled()
    expect(master.linearRampToValueAtTime).toHaveBeenCalledWith(1, 0.06)
  })

  it('respects a low user volume instead of enforcing an audible floor', () => {
    playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.1,
      onDone: vi.fn(),
    })
    expect(FakeAudioElement.instances[0]!.volume).toBe(0.1)
  })

  it('waits for metadata before playing a shared party clip partway through', () => {
    playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.8,
      startAtSeconds: 4.5,
      onDone: vi.fn(),
    })
    const audio = FakeAudioElement.instances[0]!
    expect(audio.currentTime).toBe(0)
    expect(audio.play).not.toHaveBeenCalled()
    expect(audio.addEventListener).toHaveBeenCalledWith(
      'loadedmetadata',
      expect.any(Function),
      { once: true },
    )
    for (const listener of audio.metadataListeners) listener()
    expect(audio.currentTime).toBe(4.5)
    expect(audio.play).toHaveBeenCalledTimes(1)
  })

  it('finishes after metadata when the shared party clip already ended', () => {
    const onDone = vi.fn()
    playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.8,
      startAtSeconds: 12,
      onDone,
    })
    const audio = FakeAudioElement.instances[0]!
    for (const listener of audio.metadataListeners) listener()
    expect(onDone).toHaveBeenCalledTimes(1)
    expect(audio.play).not.toHaveBeenCalled()
    expect(audio.pause).toHaveBeenCalled()
  })

  it('finishes without waiting when metadata is ready and the clip already ended', async () => {
    FakeAudioElement.nextReadyState = 1
    const onDone = vi.fn()
    playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.8,
      startAtSeconds: 12,
      onDone,
    })
    const audio = FakeAudioElement.instances[0]!
    expect(audio.play).not.toHaveBeenCalled()
    await Promise.resolve()
    expect(onDone).toHaveBeenCalledTimes(1)
    expect(audio.pause).toHaveBeenCalled()
  })

  it('lets the audio tail drain before closing the context at the natural end', () => {
    vi.useFakeTimers()
    const onDone = vi.fn()
    playRadioDjClip({
      blobUrl: 'blob:voice',
      volume: 0.8,
      onDone,
    })
    FakeAudioElement.instances[0]!.onended?.()
    expect(onDone).not.toHaveBeenCalled()
    vi.advanceTimersByTime(179)
    expect(onDone).not.toHaveBeenCalled()
    vi.advanceTimersByTime(1)
    expect(onDone).toHaveBeenCalledTimes(1)
    expect(FakeAudioElement.instances[0]!.pause).toHaveBeenCalled()
  })
})

describe('radioDjHostVolume', () => {
  it('keeps the user volume for normal or loud masters', () => {
    expect(radioDjHostVolume(0.8, null)).toBeCloseTo(0.8)
    expect(radioDjHostVolume(0.8, 0)).toBeCloseTo(0.8)
    expect(radioDjHostVolume(0.8, -6)).toBeCloseTo(0.8)
  })

  it('attenuates the host for quiet tracks with a positive gain', () => {
    expect(radioDjHostVolume(1, 10)).toBeCloseTo(10 ** (-10 / 20), 4)
    expect(radioDjHostVolume(0.5, 12)).toBeCloseTo(0.5 * 10 ** (-12 / 20), 4)
  })

  it('clamps the compensation and the final volume', () => {
    expect(radioDjHostVolume(1, 40)).toBeCloseTo(0.25, 4)
    expect(radioDjHostVolume(-1, 6)).toBe(0)
    expect(radioDjHostVolume(2, 6)).toBeLessThanOrEqual(1)
  })
})
