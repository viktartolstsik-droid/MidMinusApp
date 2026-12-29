import type { ReadingRow } from './pickLatest.ts'

export function metricKey(location: string, type: string): string {
  return `${location}\0${type}`
}

export function snapshotValues(rows: readonly ReadingRow[]): Map<string, number> {
  const values = new Map<string, number>()
  for (const row of rows) {
    values.set(metricKey(row.location, row.type), row.value)
  }
  return values
}

export function changedMetricKeys(
  previous: ReadonlyMap<string, number>,
  next: ReadonlyMap<string, number>,
): Set<string> {
  const changed = new Set<string>()
  if (previous.size === 0) {
    return changed
  }
  for (const [key, value] of next) {
    const before = previous.get(key)
    if (before === undefined || before !== value) {
      changed.add(key)
    }
  }
  return changed
}
