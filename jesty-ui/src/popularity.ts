/**
 * Formats Deezer's track rank (0–1,000,000) as a compact popularity figure.
 * It is deliberately not an exact number: the UI shows 912K instead of a
 * seven-digit rank, matching how music apps show stream counts.
 */
export function formatCompactPopularity(value: number | null | undefined): string | null {
  if (typeof value !== 'number' || !Number.isFinite(value) || value <= 0) return null
  if (value < 1_000) return String(Math.round(value))
  const units: [number, string][] = [
    [1_000_000_000, 'B'],
    [1_000_000, 'M'],
    [1_000, 'K'],
  ]
  for (let index = 0; index < units.length; index += 1) {
    const [threshold, suffix] = units[index]
    if (value >= threshold) {
      const scaled = value / threshold
      const digits = scaled >= 10 ? 0 : 1
      const rounded = Number(scaled.toFixed(digits))
      // 999_700 should read as 1M, not 1000K.
      if (rounded >= 1_000 && index > 0) {
        const promoted = rounded / 1_000
        const text = promoted.toFixed(promoted >= 10 ? 0 : 1).replace(/\.0$/, '')
        return `${text}${units[index - 1][1]}`
      }
      const text = scaled.toFixed(digits).replace(/\.0$/, '')
      return `${text}${suffix}`
    }
  }
  return String(Math.round(value))
}
