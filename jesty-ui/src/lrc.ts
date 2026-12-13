export interface LyricLine {
  time: number
  text: string
}

const timestampLinePattern = /^((?:\[\d{1,2}:\d{2}(?:[.:]\d{1,3})?\])+)(.*)$/
const timestampTagPattern = /\[(\d{1,2}):(\d{2})(?:[.:](\d{1,3}))?\]/g
const wordTimingPattern = /<\d{1,2}:\d{2}(?:[.:]\d{1,3})?>/g
const offsetPattern = /^\[offset:\s*([+-]?\d+(?:\.\d+)?)\s*\]$/i

/** Parses an LRC file into sorted lines, supporting multiple timestamps per line. */
export function parseLrc(input: string): LyricLine[] {
  const lines: LyricLine[] = []
  let offsetSeconds = 0

  for (const rawLine of input.split(/\r?\n/)) {
    const line = rawLine.trim()
    if (!line) continue

    const offsetMatch = offsetPattern.exec(line)
    if (offsetMatch) {
      offsetSeconds = Number(offsetMatch[1]) / 1000
      continue
    }

    const match = timestampLinePattern.exec(line)
    if (!match) continue

    const text = (match[2] ?? '').replace(wordTimingPattern, '').trim()
    for (const tag of (match[1] ?? '').matchAll(timestampTagPattern)) {
      const minutes = Number(tag[1])
      const seconds = Number(tag[2])
      const fraction = Number((tag[3] ?? '0').padEnd(3, '0').slice(0, 3)) / 1000
      lines.push({
        time: Math.max(0, minutes * 60 + seconds + fraction + offsetSeconds),
        text,
      })
    }
  }

  return lines.sort((left, right) => left.time - right.time)
}
