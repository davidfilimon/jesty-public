import { describe, expect, it } from 'vitest'
import { formatCompactPopularity } from './popularity'

describe('formatCompactPopularity', () => {
  it('uses compact K/M/B suffixes instead of exact ranks', () => {
    expect(formatCompactPopularity(912_345)).toBe('912K')
    expect(formatCompactPopularity(10_500)).toBe('11K')
    expect(formatCompactPopularity(9_500)).toBe('9.5K')
    expect(formatCompactPopularity(1_234_567)).toBe('1.2M')
    expect(formatCompactPopularity(12_345_678)).toBe('12M')
  })

  it('promotes values that round up to the next unit', () => {
    expect(formatCompactPopularity(999_500)).toBe('1M')
    expect(formatCompactPopularity(999_999)).toBe('1M')
    expect(formatCompactPopularity(999_700_000)).toBe('1B')
  })

  it('leaves small values as-is and ignores missing ranks', () => {
    expect(formatCompactPopularity(850)).toBe('850')
    expect(formatCompactPopularity(null)).toBeNull()
    expect(formatCompactPopularity(undefined)).toBeNull()
    expect(formatCompactPopularity(0)).toBeNull()
  })
})
