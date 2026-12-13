import { describe, expect, it } from 'vitest'
import { parseLrc } from './lrc'

describe('parseLrc', () => {
  it('sorts timestamped lines and expands lines with several timestamps', () => {
    const lines = parseLrc('[00:10.00]Second\n[00:05.50][00:20.00]First')

    expect(lines).toEqual([
      { time: 5.5, text: 'First' },
      { time: 10, text: 'Second' },
      { time: 20, text: 'First' },
    ])
  })

  it('applies the offset tag and strips enhanced word timings', () => {
    const lines = parseLrc('[offset:+500]\n[00:01.00]<00:01.00>Hello <00:02.00>there')

    expect(lines).toEqual([{ time: 1.5, text: 'Hello there' }])
  })

  it('ignores metadata tags and blank lines', () => {
    expect(parseLrc('[ar:Deftones]\n[ti:Risk]\n\n[00:02.00]Risk')).toEqual([
      { time: 2, text: 'Risk' },
    ])
  })

  it('parses minutes, seconds and millisecond fractions', () => {
    expect(parseLrc('[01:02.345]Line')).toEqual([{ time: 62.345, text: 'Line' }])
    expect(parseLrc('[01:02]Line')).toEqual([{ time: 62, text: 'Line' }])
  })
})
