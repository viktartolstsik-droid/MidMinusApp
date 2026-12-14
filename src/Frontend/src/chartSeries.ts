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
): TypeChartModel[] {
  const present = new Set(rows.map((row) => row.type))
  const ordered = [
    ...typeOrder.filter((type) => present.has(type)),
    ...[...present].filter((type) => !typeOrder.includes(type)).sort(),
  ]
  return ordered
    .map((type) => ({ type, model: toLocationChart(rows.filter((row) => row.type === type)) }))
    .filter((chart) => chart.model.points.length > 0)
}

function toLocationChart(rows: readonly TimeBucketPoint[]): ChartModel {
  const names = new Set<string>()
  const byBucket = new Map<string, ChartPoint>()
  for (const row of rows) {
    names.add(row.location)
    const point: ChartPoint = byBucket.get(row.bucketStart) ?? { bucketStart: row.bucketStart }
    point[row.location] = row.avg
    byBucket.set(row.bucketStart, point)
  }
  return {
    series: [...names].sort((left, right) => left.localeCompare(right)),
    points: [...byBucket.values()].sort(
      (left, right) => Date.parse(left.bucketStart) - Date.parse(right.bucketStart),
    ),
  }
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
