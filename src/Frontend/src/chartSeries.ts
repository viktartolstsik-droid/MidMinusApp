const hourMs = 60 * 60 * 1000
export const dayMs = 24 * hourMs

export type TimeBucketPoint = {
  bucketStart: string
  location: string
  type: string
  avg: number | null
}

export type ChartPoint = {
  bucketStart: string
} & Record<string, string | number | null>

export type ChartModel = {
  series: string[]
  points: ChartPoint[]
}

export function seriesKey(location: string, type: string): string {
  return `${location} · ${type}`
}

export function toChartModel(rows: readonly TimeBucketPoint[]): ChartModel {
  const names = new Set<string>()
  const byBucket = new Map<string, ChartPoint>()

  for (const row of rows) {
    const key = seriesKey(row.location, row.type)
    names.add(key)
    const point: ChartPoint = byBucket.get(row.bucketStart) ?? { bucketStart: row.bucketStart }
    point[key] = row.avg
    byBucket.set(row.bucketStart, point)
  }

  return {
    series: [...names].sort((left, right) => left.localeCompare(right)),
    points: [...byBucket.values()].sort(
      (left, right) => Date.parse(left.bucketStart) - Date.parse(right.bucketStart),
    ),
  }
}

export type TypeChartModel = {
  type: string
  model: ChartModel
}

export function chartsByType(
  rows: readonly TimeBucketPoint[],
  typeOrder: readonly string[],
  bucketMs: number = hourMs,
): TypeChartModel[] {
  const present = new Set(rows.map((row) => row.type))
  const ordered = [
    ...typeOrder.filter((type) => present.has(type)),
    ...[...present].filter((type) => !typeOrder.includes(type)).sort(),
  ]
  return ordered
    .map((type) => ({ type, model: toLocationChart(rows.filter((row) => row.type === type), bucketMs) }))
    .filter((chart) => chart.model.points.length > 0)
}

/** Puts an empty point into every hole, so a line breaks where nothing was recorded. */
function breakAtGaps(points: readonly ChartPoint[], bucketMs: number): ChartPoint[] {
  return points.flatMap((point, index) => {
    const next = points[index + 1]
    if (!next || Number(next.time) - Number(point.time) <= bucketMs) {
      return [point]
    }
    const time = Number(point.time) + bucketMs
    return [point, { bucketStart: new Date(time).toISOString(), time }]
  })
}

/** Times of values with no neighbour on either side; a line cannot show them. */
export function isolatedTimes(points: readonly ChartPoint[], name: string): Set<number> {
  const has = (index: number) => typeof points[index]?.[name] === 'number'
  return new Set(
    points
      .filter((_, index) => has(index) && !has(index - 1) && !has(index + 1))
      .map((point) => Number(point.time)),
  )
}

function toLocationChart(rows: readonly TimeBucketPoint[], bucketMs: number): ChartModel {
  const names = new Set<string>()
  const byBucket = new Map<string, ChartPoint>()
  for (const row of rows) {
    names.add(row.location)
    const point: ChartPoint = byBucket.get(row.bucketStart) ?? {
      bucketStart: row.bucketStart,
      time: Date.parse(row.bucketStart),
    }
    point[row.location] = row.avg
    byBucket.set(row.bucketStart, point)
  }
  const points = [...byBucket.values()].sort(
    (left, right) => Number(left.time) - Number(right.time),
  )
  return {
    series: [...names].sort((left, right) => left.localeCompare(right)),
    points: breakAtGaps(points, bucketMs),
  }
}

const maxTicks = 8

export type ChartBucket = { name: 'HOUR' | 'DAY'; ms: number }

/** Windows longer than a day show only the hours or days that have readings. */
export function skipsIdleTime(range: UtcRange): boolean {
  return Date.parse(range.to) - Date.parse(range.from) > dayMs
}

/**
 * Hours for as long as the API allows them (31 days), whole days after that.
 * Daily averages flatten the readings, so they are only a fallback.
 */
export function chartBucket(range: UtcRange): ChartBucket {
  const span = Date.parse(range.to) - Date.parse(range.from)
  return span <= 31 * dayMs ? { name: 'HOUR', ms: hourMs } : { name: 'DAY', ms: dayMs }
}

/** Round UTC hours across the whole window, including hours without readings. */
export function timeTicks(from: number, to: number): number[] {
  const hours = (to - from) / hourMs
  const stepHours =
    [1, 2, 3, 4, 6, 12, 24].find((step) => hours / step <= maxTicks) ??
    Math.ceil(hours / 24 / maxTicks) * 24
  const step = stepHours * hourMs
  const ticks: number[] = []
  for (let tick = Math.ceil(from / step) * step; tick <= to; tick += step) {
    ticks.push(tick)
  }
  return ticks
}

export type UtcRange = {
  from: string
  to: string
}

export function utcDayRange(ingestedAt: string): UtcRange {
  const date = new Date(ingestedAt)
  const start = Date.UTC(date.getUTCFullYear(), date.getUTCMonth(), date.getUTCDate())
  return {
    from: new Date(start).toISOString(),
    to: new Date(start + 24 * 60 * 60 * 1000 - 1).toISOString(),
  }
}

export function toUtcInputValue(iso: string): string {
  const date = new Date(iso)
  const pad = (value: number) => String(value).padStart(2, '0')
  return `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())}T${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())}`
}

export function fromUtcInputValue(value: string): string {
  return new Date(`${value}:00.000Z`).toISOString()
}
