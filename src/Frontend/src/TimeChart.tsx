import { gql } from '@apollo/client'
import { useRef, useState } from 'react'
import { skipToken, useQuery } from '@apollo/client/react'
import {
  chartsByType,
  fromUtcInputValue,
  toUtcInputValue,
  type ChartModel,
  type TimeBucketPoint,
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
  query ChartByTime($from: DateTime!, $to: DateTime!, $location: String, $type: String) {
    aggregationsByTime(
      from: $from
      to: $to
      bucket: HOUR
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

function lineColor(index: number): string {
  const hue = (index * 47) % 360
  return `hsl(${hue} 42% 34%)`
}

function seriesColor(name: string): string {
  const index = (readingPlaces as readonly string[]).indexOf(name)
  return lineColor(index < 0 ? 0 : index)
}

const bucketFormat = new Intl.DateTimeFormat('en-GB', {
  day: 'numeric',
  month: 'short',
  hour: '2-digit',
  minute: '2-digit',
  timeZone: 'UTC',
  hourCycle: 'h23',
})

function formatBucket(value: string): string {
  return bucketFormat.format(new Date(value))
}

type TipRow = {
  dataKey?: unknown
  value?: unknown
}

function axisTicks(plot: ParentNode | null): { value: number; y: number }[] {
  if (!plot) {
    return []
  }
  return [...plot.querySelectorAll('text')].flatMap((node) => {
    const raw = node.textContent ?? ''
    if (raw.includes('Dec')) {
      return []
    }
    const value = Number(raw.replace(/,/g, ''))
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
}: {
  active?: boolean
  payload?: readonly TipRow[]
  label?: string | number
  focus: string | null
  pointerY: number | null
  plot: ParentNode | null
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
      <p>{formatUtc(String(label))}</p>
      <p>
        <span>{seriesLabel(String(chosen.dataKey))}</span>
        <strong>{formatNumber(Number(chosen.value))}</strong>
      </p>
    </div>
  )
}

function TypePlot({ type, model }: { type: string; model: ChartModel }) {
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
            <CartesianGrid stroke="#d5dee8" vertical={false} />
            <XAxis
              dataKey="bucketStart"
              tickFormatter={formatBucket}
              minTickGap={28}
              tick={{ fill: '#5c6b7c', fontSize: 12, fontFamily: 'Century Gothic, Futura, sans-serif' }}
              axisLine={false}
              tickLine={false}
            />
            <YAxis
              domain={type === 'motion' ? [0, 1] : [0, 'auto']}
              tick={{ fill: '#5c6b7c', fontSize: 12, fontFamily: 'Century Gothic, Futura, sans-serif' }}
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
                />
              )}
            />
            {model.series.map((name) => {
              const dimmed = focus !== null && focus !== name
              return (
                <Area
                  key={name}
                  type="monotone"
                  dataKey={name}
                  baseValue={0}
                  fill={seriesColor(name)}
                  fillOpacity={dimmed ? 0.03 : focus === name ? 0.28 : 0.1}
                  stroke={seriesColor(name)}
                  strokeWidth={focus === name ? 3 : 2}
                  strokeOpacity={dimmed ? 0.2 : 1}
                  dot={false}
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
  const chart = useQuery<ChartByTimeData>(
    ChartByTimeQuery,
    range
      ? {
          variables: {
            from: range.from,
            to: range.to,
            location: optionalFilter(filters.location),
            type: optionalFilter(filters.type),
          },
          notifyOnNetworkStatusChange: false,
        }
      : skipToken,
  )

  const loading =
    interval.waiting || (range !== null && chart.loading && chart.data === undefined)
  const error = interval.error ?? (chart.data === undefined ? chart.error : undefined)
  const charts = chart.data ? chartsByType(chart.data.aggregationsByTime, readingTypes) : []
  const empty = !loading && !error && (interval.newestEmpty || charts.length === 0)

  return (
    <section className="panel-chart" aria-labelledby="chart" aria-busy={loading}>
      <div className="section-head">
        <h2 id="chart">Chart</h2>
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
      {loading ? <p className="status">Loading</p> : null}
      {!loading && error ? (
        <p className="status error" role="alert">
          Could not draw the chart. {error.message}
        </p>
      ) : null}
      {empty ? <p className="status">No readings</p> : null}
      {!loading && !error && charts.length > 0 ? (
        <div className={charts.length > 1 ? 'chart-grid' : undefined}>
          {charts.map((item) => (
            <TypePlot key={item.type} type={item.type} model={item.model} />
          ))}
        </div>
      ) : null}
    </section>
  )
}
