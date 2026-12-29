import { describe, expect, it } from 'vitest'
import { changedMetricKeys, metricKey, snapshotValues } from './changedMetrics.ts'
import type { ReadingRow } from './pickLatest.ts'

function row(location: string, type: string, value: number): ReadingRow {
  return { id: `${location}-${type}`, location, type, value, ingestedAt: '2026-12-28T12:00:00.000Z' }
}

describe('changedMetricKeys', () => {
  it('stays quiet on the first snapshot', () => {
    const next = snapshotValues([row('Kitchen', 'energy', 10)])
    expect([...changedMetricKeys(new Map(), next)]).toEqual([])
  })

  it('ignores a new reading with the same value', () => {
    const previous = snapshotValues([row('Kitchen', 'energy', 10)])
    const next = snapshotValues([row('Kitchen', 'energy', 10)])
    expect([...changedMetricKeys(previous, next)]).toEqual([])
  })

  it('marks only the metric whose number moved', () => {
    const previous = snapshotValues([
      row('Kitchen', 'energy', 10),
      row('Kitchen', 'motion', 0),
    ])
    const next = snapshotValues([
      row('Kitchen', 'energy', 12),
      row('Kitchen', 'motion', 0),
    ])
    expect([...changedMetricKeys(previous, next)]).toEqual([metricKey('Kitchen', 'energy')])
  })

  it('marks a metric that appears after the first snapshot', () => {
    const previous = snapshotValues([row('Kitchen', 'energy', 10)])
    const next = snapshotValues([
      row('Kitchen', 'energy', 10),
      row('Kitchen', 'motion', 1),
    ])
    expect([...changedMetricKeys(previous, next)]).toEqual([metricKey('Kitchen', 'motion')])
  })
})
