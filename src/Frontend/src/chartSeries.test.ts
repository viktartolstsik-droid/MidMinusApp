import { describe, expect, it } from 'vitest'
import {
  chartsByType,
  fromUtcInputValue,
  toChartModel,
  toUtcInputValue,
  utcDayRange,
} from './chartSeries.ts'

describe('toChartModel', () => {
  it('keeps co2 and pm25 as separate lines and merges one hour into one point', () => {
    const model = toChartModel([
      {
        bucketStart: '2026-11-30T08:00:00.000Z',
        location: 'Bedroom',
        type: 'air_quality.pm25',
        avg: 23,
      },
      {
        bucketStart: '2026-11-30T07:00:00.000Z',
        location: 'Bedroom',
        type: 'air_quality.co2',
        avg: 539,
      },
      {
        bucketStart: '2026-11-30T07:00:00.000Z',
        location: 'Bedroom',
        type: 'air_quality.pm25',
        avg: 20,
      },
    ])

    expect(model.series).toEqual([
      'Bedroom · air_quality.co2',
      'Bedroom · air_quality.pm25',
    ])
    expect(model.points).toEqual([
      {
        bucketStart: '2026-11-30T07:00:00.000Z',
        'Bedroom · air_quality.co2': 539,
        'Bedroom · air_quality.pm25': 20,
      },
      {
        bucketStart: '2026-11-30T08:00:00.000Z',
        'Bedroom · air_quality.pm25': 23,
      },
    ])
  })

  it('returns no lines for an empty window', () => {
    expect(toChartModel([])).toEqual({ series: [], points: [] })
  })

  it('splits types onto their own charts and keys lines by room', () => {
    const charts = chartsByType(
      [
        {
          bucketStart: '2026-11-30T07:00:00.000Z',
          location: 'Kitchen',
          type: 'motion',
          avg: 0,
        },
        {
          bucketStart: '2026-11-30T07:00:00.000Z',
          location: 'Bedroom',
          type: 'motion',
          avg: 1,
        },
        {
          bucketStart: '2026-11-30T07:00:00.000Z',
          location: 'Bedroom',
          type: 'air_quality.co2',
          avg: 640,
        },
      ],
      ['energy', 'motion', 'air_quality.co2'],
    )

    expect(charts.map((chart) => chart.type)).toEqual(['motion', 'air_quality.co2'])
    expect(charts[0]?.model.series).toEqual(['Bedroom', 'Kitchen'])
    expect(charts[0]?.model.points[0]).toMatchObject({ Bedroom: 1, Kitchen: 0 })
  })
})

describe('utc day range', () => {
  it('covers the UTC day of the newest reading', () => {
    expect(utcDayRange('2026-11-30T07:16:58.949Z')).toEqual({
      from: '2026-11-30T00:00:00.000Z',
      to: '2026-11-30T23:59:59.999Z',
    })
  })

  it('reads and writes the input as UTC, not as local time', () => {
    expect(toUtcInputValue('2026-11-30T07:16:58.949Z')).toBe('2026-11-30T07:16')
    expect(fromUtcInputValue('2026-11-30T07:16')).toBe('2026-11-30T07:16:00.000Z')
  })
})
