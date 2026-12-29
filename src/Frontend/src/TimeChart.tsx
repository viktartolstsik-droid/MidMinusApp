import { gql } from '@apollo/client'
import { useRef, useState } from 'react'
import { skipToken, useQuery } from '@apollo/client/react'
import {
  chartBucket,
  chartsByType,
  fromUtcInputValue,
  isolatedTimes,
  skipsIdleTime,
  timeTicks,
  toUtcInputValue,
  type ChartBucket,
  type ChartModel,
  type TimeBucketPoint,
  type UtcRange,
} from './chartSeries.ts'
import { formatNumber, formatUtc, metricLabel, seriesLabel } from './labels.ts'
import { SeriesName } from './MetricName.tsx'
import { optionalFilter, readingPlaces, readingTypes, type ReadingFilters } from './readingFilters.ts'
import type { ReadingInterval } from './useReadingRange.ts'
import {
  Area,
  AreaChart,
  CartesianGrid,
  ResponsiveContainer,
  Tooltip,
  XAxis,
  YAxis,
} from 'recharts'

const ChartByTimeQuery = gql`
  query ChartByTime(
    $from: DateTime!
    $to: DateTime!
    $bucket: TimeBucket!
    $location: String
    $type: String
  ) {
    aggregationsByTime(
      from: $from
      to: $to
      bucket: $bucket
      location: $location
      type: $type
    ) {
      bucketStart
      location
      type
      avg
    }
  }
`

type ChartByTimeData = {
  aggregationsByTime: TimeBucketPoint[]
}

function seriesColor(name: string): string {
  const index = (readingPlaces as readonly string[]).indexOf(name)
  return `var(--series-${index < 0 ? 0 : index})`
}

const bucketFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
  hourCycle: 'h23',
})

const hourFormat = new Intl.DateTimeFormat('en-GB', {
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
  hourCycle: 'h23',
})

const dayFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  timeZone: 'UTC',
})

const fullDayFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  timeZone: 'UTC',
})

type TipRow = {
  dataKey?: unknown
  value?: unknown
}

function axisTicks(plot: ParentNode | null): { value: number; y: number }[] {
  if (!plot) {
    return []
  }
  return [...plot.querySelectorAll('text')].flatMap((node) => {
    // Time labels such as 07:00 are not numbers and drop out here.
    const value = Number((node.textContent ?? '').replace(/,/g, ''))
    if (!Number.isFinite(value)) {
      return []
    }
    const box = node.getBoundingClientRect()
    return [{ value, y: box.top + box.height / 2 }]
  })
}

function valueToY(value: number, ticks: { value: number; y: number }[]): number | null {
  const sorted = [...ticks].sort((left, right) => left.value - right.value)
  if (sorted.length < 2) {
    return null
  }
  let lower = sorted[0]
  let upper = sorted[1]
  if (value > sorted[sorted.length - 1].value) {
    lower = sorted[sorted.length - 2]
    upper = sorted[sorted.length - 1]
  }
  for (let index = 0; index < sorted.length - 1; index += 1) {
    if (value >= sorted[index].value && value <= sorted[index + 1].value) {
      lower = sorted[index]
      upper = sorted[index + 1]
      break
    }
  }
  const span = upper.value - lower.value
  if (span === 0) {
    return lower.y
  }
  return lower.y + ((upper.y - lower.y) * (value - lower.value)) / span
}

function nearestRow(rows: TipRow[], pointerY: number | null, plot: ParentNode | null): TipRow | null {
  if (pointerY === null) {
    return null
  }
  const ticks = axisTicks(plot)
  let best: TipRow | null = null
  let bestDistance = Number.POSITIVE_INFINITY
  for (const row of rows) {
    const value = Number(row.value)
    if (!Number.isFinite(value)) {
      continue
    }
    const y = valueToY(value, ticks)
    if (y === null) {
      continue
    }
    const distance = Math.abs(y - pointerY)
    if (distance < bestDistance) {
      best = row
      bestDistance = distance
    }
  }
  return best
}

function ChartTip({
  active,
  payload,
  label,
  focus,
  pointerY,
  plot,
  daily,
}: {
  active?: boolean
  payload?: readonly TipRow[]
  label?: string | number
  focus: string | null
  pointerY: number | null
  plot: ParentNode | null
  daily: boolean
}) {
  if (!active || !payload?.length) {
    return null
  }
  const rows = payload.filter((row) => row.value !== null && row.value !== undefined)
  const chosen = focus ? rows.find((row) => row.dataKey === focus) : nearestRow(rows, pointerY, plot)
  if (!chosen || chosen.value === null || chosen.value === undefined) {
    return null
  }
  return (
    <div className="chart-tip">
      <p>
        {daily
          ? `${fullDayFormat.format(Number(label))}, daily average`
          : formatUtc(new Date(Number(label)).toISOString())}
      </p>
      <p>
        <span>{seriesLabel(String(chosen.dataKey))}</span>
        <strong>{formatNumber(Number(chosen.value))}</strong>
      </p>
    </div>
  )
}

function TypePlot({
  type,
  model,
  range,
  bucket,
}: {
  type: string
  model: ChartModel
  range: UtcRange
  bucket: ChartBucket
}) {
  const daily = bucket.name === 'DAY'
  const skipIdle = skipsIdleTime(range)
  // A bucket is drawn at its start, which can be earlier than the chosen time.
  const from = Math.floor(Date.parse(range.from) / bucket.ms) * bucket.ms
  const to = Date.parse(range.to)
  const tickFormat = daily ? dayFormat : skipIdle ? bucketFormat : hourFormat
  const plot = useRef<HTMLDivElement>(null)
  const pointerY = useRef<number | null>(null)
  const [pinned, setPinned] = useState<string | null>(null)
  const [hovered, setHovered] = useState<string | null>(null)
  const pinnedVisible = pinned !== null && model.series.includes(pinned) ? pinned : null
  const focus = hovered ?? pinnedVisible

  function togglePinned(name: string) {
    setPinned((current) => (current === name ? null : name))
  }

  return (
    <article className="type-chart">
      <h3>{metricLabel(type)}</h3>
      <div
        className="chart-box"
        ref={plot}
        onMouseMoveCapture={(event) => {
          pointerY.current = event.clientY
          const target = event.target
          const onLine =
            target instanceof Element &&
            Boolean(target.closest('.recharts-area-curve, .chart-tip'))
          if (!onLine) {
            setHovered((current) => (current === null ? current : null))
          }
        }}
        onMouseLeave={() => {
          pointerY.current = null
          setHovered(null)
        }}
      >
        <ResponsiveContainer width="100%" height="100%">
          <AreaChart data={model.points} margin={{ top: 8, right: 8, left: 0, bottom: 0 }}>
            <CartesianGrid stroke="var(--line)" vertical={false} />
            <XAxis
              dataKey="time"
              type={skipIdle ? 'category' : 'number'}
              domain={skipIdle ? undefined : [from, to]}
              ticks={skipIdle ? undefined : timeTicks(from, to)}
              tickFormatter={(value: number) => tickFormat.format(value)}
              minTickGap={28}
              tick={{ fill: 'var(--muted)', fontSize: 12, fontFamily: 'var(--font-ui)' }}
              axisLine={false}
              tickLine={false}
            />
            <YAxis
              domain={type === 'motion' ? [0, 1] : [0, 'auto']}
              tick={{ fill: 'var(--muted)', fontSize: 12, fontFamily: 'var(--font-ui)' }}
              axisLine={false}
              tickLine={false}
              width={48}
            />
            <Tooltip
              content={(state) => (
                <ChartTip
                  active={state.active}
                  payload={state.payload}
                  label={state.label}
                  focus={focus}
                  pointerY={pointerY.current}
                  plot={plot.current}
                  daily={daily}
                />
              )}
            />
            {model.series.map((name) => {
              const dimmed = focus !== null && focus !== name
              const alone = isolatedTimes(model.points, name)
              return (
                <Area
                  key={name}
                  type="monotone"
                  dataKey={name}
                  baseValue={0}
                  fill={seriesColor(name)}
                  // Several translucent fills add up to a grey block, so only one line gets a fill.
                  fillOpacity={focus === name ? 0.28 : model.series.length === 1 ? 0.12 : 0}
                  stroke={seriesColor(name)}
                  strokeWidth={focus === name ? 3 : 2}
                  strokeOpacity={dimmed ? 0.2 : 1}
                  dot={({ key, cx, cy, payload }) =>
                    alone.has(payload.time) ? (
                      <circle
                        key={key}
                        cx={cx}
                        cy={cy}
                        r={3.5}
                        fill={seriesColor(name)}
                        opacity={dimmed ? 0.2 : 1}
                      />
                    ) : (
                      <g key={key} />
                    )
                  }
                  connectNulls={false}
                  style={{ cursor: 'pointer' }}
                  onMouseEnter={() => setHovered(name)}
                  onMouseLeave={() => setHovered((current) => (current === name ? null : current))}
                  onClick={() => togglePinned(name)}
                />
              )
            })}
          </AreaChart>
        </ResponsiveContainer>
      </div>
      <ul className={focus ? 'legend is-focused' : 'legend'}>
        {model.series.map((name) => (
          <li key={name}>
            <button
              type="button"
              className={name === pinnedVisible ? 'is-pinned' : name === focus ? 'is-active' : undefined}
              aria-pressed={name === pinnedVisible}
              onMouseEnter={() => setHovered(name)}
              onMouseLeave={() => setHovered((current) => (current === name ? null : current))}
              onClick={() => togglePinned(name)}
            >
              <span className="swatch" style={{ background: seriesColor(name) }} />
              <SeriesName seriesKey={name} />
            </button>
          </li>
        ))}
      </ul>
    </article>
  )
}

export default function TimeChart({
  interval,
  filters,
}: {
  interval: ReadingInterval
  filters: ReadingFilters
}) {
  const { range } = interval
  const bucket: ChartBucket | null = range ? chartBucket(range) : null
  const skipIdle = range !== null && skipsIdleTime(range)
  const chart = useQuery<ChartByTimeData>(
    ChartByTimeQuery,
    range && bucket
      ? {
          variables: {
            from: range.from,
            to: range.to,
            bucket: bucket.name,
            location: optionalFilter(filters.location),
            type: optionalFilter(filters.type),
          },
          fetchPolicy: 'cache-and-network',
          notifyOnNetworkStatusChange: false,
        }
      : skipToken,
  )

  const loading =
    interval.waiting || (range !== null && chart.loading && chart.data === undefined)
  const error = interval.error ?? (chart.data === undefined ? chart.error : undefined)
  const charts = chart.data
    ? chartsByType(
        chart.data.aggregationsByTime,
        readingTypes,
        skipIdle ? Number.POSITIVE_INFINITY : bucket?.ms,
      )
    : []
  const empty = !loading && !error && (interval.newestEmpty || charts.length === 0)

  return (
    <section className="panel-chart" aria-labelledby="chart" aria-busy={loading}>
      <div className="section-head">
        <h2 id="chart">Through the day</h2>
        {range ? (
          <div className="chart-range">
            <label>
              From, UTC
              <input
                type="datetime-local"
                value={toUtcInputValue(range.from)}
                onChange={(event) => {
                  if (event.target.value) {
                    interval.setRange({ ...range, from: fromUtcInputValue(event.target.value) })
                  }
                }}
              />
            </label>
            <label>
              To, UTC
              <input
                type="datetime-local"
                value={toUtcInputValue(range.to)}
                onChange={(event) => {
                  if (event.target.value) {
                    interval.setRange({ ...range, to: fromUtcInputValue(event.target.value) })
                  }
                }}
              />
            </label>
          </div>
        ) : null}
      </div>
      {skipIdle && charts.length > 0 ? (
        <p className="status">
          {bucket?.name === 'DAY'
            ? 'Daily averages. Days without readings are skipped.'
            : 'Hourly averages. Hours without readings are skipped.'}
        </p>
      ) : null}
      {loading ? <p className="status">Loading</p> : null}
      {!loading && error ? (
        <p className="status error" role="alert">
          Could not draw the chart. {error.message}
        </p>
      ) : null}
      {empty ? <p className="status">No readings</p> : null}
      {!loading && !error && range && bucket && charts.length > 0 ? (
        <div className={charts.length > 1 ? 'chart-grid' : undefined}>
          {charts.map((item) => (
            <TypePlot key={item.type} type={item.type} model={item.model} range={range} bucket={bucket} />
          ))}
        </div>
      ) : null}
    </section>
  )
}
