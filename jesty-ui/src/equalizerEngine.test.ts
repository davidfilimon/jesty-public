import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { createEqualizerGraph } from './equalizerEngine'
import { EQ_BAND_FREQUENCIES } from './equalizerSettings'

class FakeAudioParam {
  value = 0
  ramps: number[] = []

  cancelScheduledValues() {}
  setValueAtTime(value: number) {
    this.value = value
  }
  linearRampToValueAtTime(value: number) {
    this.value = value
    this.ramps.push(value)
  }
}

class FakeNode {
  connections: unknown[] = []
  connect(node: unknown) {
    this.connections.push(node)
  }
}

class FakeGainNode extends FakeNode {
  gain = new FakeAudioParam()
}

class FakeBiquadFilterNode extends FakeNode {
  type: BiquadFilterType = 'lowpass'
  frequency = new FakeAudioParam()
  Q = new FakeAudioParam()
  gain = new FakeAudioParam()
}

class FakeMediaSourceNode extends FakeNode {}

class FakeAudioContext {
  static instances: FakeAudioContext[] = []
  static autoResume = true
  state: AudioContextState = 'suspended'
  currentTime = 0
  destination = new FakeNode()
  gains: FakeGainNode[] = []
  filters: FakeBiquadFilterNode[] = []
  sources: FakeMediaSourceNode[] = []
  resumeCalls = 0
  closed = false
  private listeners = new Map<string, Set<() => void>>()

  constructor() {
    FakeAudioContext.instances.push(this)
  }

  createGain() {
    const node = new FakeGainNode()
    this.gains.push(node)
    return node
  }

  createBiquadFilter() {
    const node = new FakeBiquadFilterNode()
    this.filters.push(node)
    return node
  }

  createMediaElementSource() {
    const node = new FakeMediaSourceNode()
    this.sources.push(node)
    return node
  }

  resume() {
    this.resumeCalls += 1
    if (FakeAudioContext.autoResume) this.setState('running')
    return Promise.resolve()
  }

  close() {
    this.closed = true
    return Promise.resolve()
  }

  addEventListener(type: string, listener: () => void) {
    const set = this.listeners.get(type) ?? new Set()
    set.add(listener)
    this.listeners.set(type, set)
  }

  removeEventListener(type: string, listener: () => void) {
    this.listeners.get(type)?.delete(listener)
  }

  setState(state: AudioContextState) {
    this.state = state
    for (const listener of this.listeners.get('statechange') ?? []) listener()
  }
}

const flush = async () => {
  await Promise.resolve()
  await Promise.resolve()
}

describe('equalizerEngine', () => {
  beforeEach(() => {
    FakeAudioContext.instances = []
    FakeAudioContext.autoResume = true
    vi.stubGlobal('AudioContext', FakeAudioContext)
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('builds one peaking band per frequency and applies the curve after resume', async () => {
    const graph = createEqualizerGraph()
    expect(graph).not.toBeNull()
    const settings = {
      enabled: true,
      preset: 'custom' as const,
      gains: EQ_BAND_FREQUENCIES.map((_, index) => index - 5),
      preampDb: -6,
    }
    graph!.update(settings)
    const deckA = {} as HTMLAudioElement
    const deckB = {} as HTMLAudioElement
    graph!.activate([deckA, deckB])
    await flush()

    const context = FakeAudioContext.instances[0]
    expect(context).toBeTruthy()
    expect(context.filters).toHaveLength(EQ_BAND_FREQUENCIES.length)
    expect(context.filters.map((filter) => filter.frequency.value)).toEqual([...EQ_BAND_FREQUENCIES])
    expect(context.filters.every((filter) => filter.type === 'peaking')).toBe(true)
    expect(context.filters.every((filter) => filter.Q.value === 1.41)).toBe(true)
    expect(context.filters.map((filter) => filter.gain.value)).toEqual(settings.gains)
    expect(context.gains[0].gain.value).toBeCloseTo(10 ** (-6 / 20), 5)

    // Both decks feed the same chain, and re-activating never duplicates them.
    expect(context.sources).toHaveLength(2)
    expect(context.sources.every((source) => source.connections[0] === context.gains[0])).toBe(true)
    expect(context.filters.at(-1)!.connections[0]).toBe(context.destination)
    graph!.activate([deckA, deckB])
    await flush()
    expect(context.sources).toHaveLength(2)
  })

  it('stays on the direct path until the context is running', async () => {
    FakeAudioContext.autoResume = false
    const graph = createEqualizerGraph()
    graph!.activate([{} as HTMLAudioElement])
    const context = FakeAudioContext.instances[0]
    await flush()
    expect(context.state).toBe('suspended')
    expect(context.sources).toHaveLength(0)

    // Once a later interaction lets the context run, the pending source attaches.
    FakeAudioContext.autoResume = true
    graph!.resume()
    await flush()
    expect(context.sources).toHaveLength(1)
  })

  it('flattens every filter when disabled and ramps changes without clicks', () => {
    const graph = createEqualizerGraph()
    graph!.update({
      enabled: true,
      preset: 'custom',
      gains: Array(10).fill(4),
      preampDb: -3,
    })
    graph!.activate([{} as HTMLAudioElement])
    const context = FakeAudioContext.instances[0]
    expect(context.filters.every((filter) => filter.gain.ramps.length > 0)).toBe(true)

    graph!.update({
      enabled: false,
      preset: 'custom',
      gains: Array(10).fill(4),
      preampDb: -3,
    })
    expect(context.filters.every((filter) => filter.gain.value === 0)).toBe(true)
    expect(context.gains[0].gain.value).toBe(1)
  })

  it('does not silence a source when the context is suspended again', async () => {
    const graph = createEqualizerGraph()
    graph!.activate([{} as HTMLAudioElement])
    await flush()
    const context = FakeAudioContext.instances[0]
    expect(context.sources).toHaveLength(1)

    context.setState('suspended')
    await flush()
    expect(context.resumeCalls).toBeGreaterThanOrEqual(2)
    expect(context.state).toBe('running')
  })

  it('closes the context on dispose', () => {
    const graph = createEqualizerGraph()
    graph!.activate([{} as HTMLAudioElement])
    const context = FakeAudioContext.instances[0]
    graph!.dispose()
    expect(context.closed).toBe(true)
  })
})
