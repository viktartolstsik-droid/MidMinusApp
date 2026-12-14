export type ReadingRow = {
  id: string
  location: string
  type: string
  value: number
  ingestedAt: string
}

export function pickLatest(rows: readonly ReadingRow[]): ReadingRow[] {
  const byPair = new Map<string, ReadingRow>()
  for (const row of rows) {
    const key = `${row.location}\0${row.type}`
    const current = byPair.get(key)
    if (!current || isNewer(row, current)) {
      byPair.set(key, row)
    }
  }

  return [...byPair.values()].sort(
    (left, right) =>
      left.location.localeCompare(right.location) ||
      left.type.localeCompare(right.type),
  )
}

function isNewer(candidate: ReadingRow, current: ReadingRow): boolean {
  const candidateTime = Date.parse(candidate.ingestedAt)
  const currentTime = Date.parse(current.ingestedAt)
  if (candidateTime !== currentTime) {
    return candidateTime > currentTime
  }

  return candidate.id.localeCompare(current.id) > 0
}
