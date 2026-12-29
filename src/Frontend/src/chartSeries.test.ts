import { describe, expect, it } from 'vitest'
import {
  chartBucket,
  chartsByType,
  isolatedTimes,
  skipsIdleTime,
  fromUtcInputValue,
  timeTicks,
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

describe('gaps', () => {
  const row = (bucketStart: string, location: string, avg: number) => ({
    bucketStart,
    location,
    type: 'motion',
    avg,
  })

  it('breaks the line where hours are missing and marks lone values', () => {
    const model = chartsByType(
      [
        row('2026-11-30T07:00:00.000Z', 'Kitchen', 0.2),
        row('2026-11-30T08:00:00.000Z', 'Kitchen', 0.4),
        row('2026-11-30T12:00:00.000Z', 'Kitchen', 0.6),
      ],
      ['motion'],
    )[0]!.model

    expect(model.points.map((point) => [point.bucketStart.slice(11, 13), point.Kitchen])).toEqual([
      ['07', 0.2],
      ['08', 0.4],
      ['09', undefined],
      ['12', 0.6],
    ])
    expect([...isolatedTimes(model.points, 'Kitchen')]).toEqual([
      Date.parse('2026-11-30T12:00:00.000Z'),
    ])
  })

  it('keeps neighbouring days joined when the step is a day', () => {
    const model = chartsByType(
      [row('2026-11-29T00:00:00.000Z', 'Kitchen', 0.2), row('2026-11-30T00:00:00.000Z', 'Kitchen', 0.4)],
      ['motion'],
      24 * 60 * 60 * 1000,
    )[0]!.model
    expect(model.points).toHaveLength(2)
    expect(isolatedTimes(model.points, 'Kitchen').size).toBe(0)
  })

  it('joins readings across idle days on long windows', () => {
    const model = chartsByType(
      [row('2026-12-07T00:00:00.000Z', 'Kitchen', 0.2), row('2026-12-14T00:00:00.000Z', 'Kitchen', 0.4)],
      ['motion'],
      Number.POSITIVE_INFINITY,
    )[0]!.model
    expect(model.points).toHaveLength(2)
    expect(isolatedTimes(model.points, 'Kitchen').size).toBe(0)
  })

  it('skips idle time only when the window is longer than a day', () => {
    expect(skipsIdleTime(utcDayRange('2026-11-30T07:00:00.000Z'))).toBe(false)
    expect(skipsIdleTime({ from: '2026-11-29T00:00:00.000Z', to: '2026-11-30T23:59:00.000Z' })).toBe(true)
  })

  it('keeps hours for a month and switches to days beyond the API limit', () => {
    expect(chartBucket(utcDayRange('2026-11-30T07:00:00.000Z')).name).toBe('HOUR')
    expect(
      chartBucket({ from: '2026-12-01T00:00:00.000Z', to: '2026-12-31T23:59:00.000Z' }).name,
    ).toBe('HOUR')
    expect(
      chartBucket({ from: '2026-11-01T00:00:00.000Z', to: '2026-12-29T23:59:00.000Z' }).name,
    ).toBe('DAY')
  })
})

describe('time ticks', () => {
  const hoursOf = (from: string, to: string) =>
    timeTicks(Date.parse(from), Date.parse(to)).map((tick) => new Date(tick).toISOString().slice(5, 16))

  it('spreads round hours over the whole day', () => {
    expect(hoursOf('2026-11-30T00:00:00.000Z', '2026-11-30T23:59:59.999Z')).toEqual([
      '11-30T00:00',
      '11-30T03:00',
      '11-30T06:00',
      '11-30T09:00',
      '11-30T12:00',
      '11-30T15:00',
      '11-30T18:00',
      '11-30T21:00',
    ])
  })

  it('starts at the next round hour and stays inside the window', () => {
    expect(hoursOf('2026-11-30T07:30:00.000Z', '2026-11-30T09:30:00.000Z')).toEqual([
      '11-30T08:00',
      '11-30T09:00',
    ])
  })

  it('stays short for long and reversed windows', () => {
    expect(hoursOf('2026-01-01T00:00:00.000Z', '2026-12-31T00:00:00.000Z').length).toBeLessThanOrEqual(9)
    expect(hoursOf('2026-11-30T09:00:00.000Z', '2026-11-30T07:00:00.000Z')).toEqual([])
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
