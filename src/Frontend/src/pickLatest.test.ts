import { describe, expect, it } from 'vitest'
import { pickLatest, type ReadingRow } from './pickLatest.ts'

function row(
  id: string,
  ingestedAt: string,
  value: number,
  location = 'kitchen',
  type = 'energy',
): ReadingRow {
  return { id, location, type, value, ingestedAt }
}

describe('pickLatest', () => {
  it('keeps the newer row for the same location and type', () => {
    const latest = pickLatest([
      row('early', '2026-03-02T08:00:00.000Z', 1),
      row('late', '2026-03-02T09:00:00.000Z', 2),
    ])

    expect(latest).toEqual([row('late', '2026-03-02T09:00:00.000Z', 2)])
  })

  it('keeps the greater id when the time is the same', () => {
    const latest = pickLatest([
      row('a', '2026-03-02T09:00:00.000Z', 1),
      row('b', '2026-03-02T09:00:00.000Z', 2),
    ])

    expect(latest).toEqual([row('b', '2026-03-02T09:00:00.000Z', 2)])
  })

  it('keeps different pairs and sorts them by location and type', () => {
    const latest = pickLatest([
      row('motion', '2026-03-02T09:00:00.000Z', 1, 'hall', 'motion'),
      row('energy', '2026-03-02T08:00:00.000Z', 3, 'hall', 'energy'),
      row('kitchen', '2026-03-02T09:00:00.000Z', 4, 'kitchen', 'energy'),
    ])

    expect(latest.map((item) => `${item.location}:${item.type}`)).toEqual([
      'hall:energy',
      'hall:motion',
      'kitchen:energy',
    ])
  })

  it('returns no rows when the response is empty', () => {
    expect(pickLatest([])).toEqual([])
  })
})
