import { gql } from '@apollo/client'
import { skipToken, useQuery } from '@apollo/client/react'
import { formatNumber, formatUtc, metricLabel, metricUnit } from './labels.ts'
import { optionalFilter, type ReadingFilters } from './readingFilters.ts'
import type { ReadingInterval } from './useReadingRange.ts'

const ByLocationQuery = gql`
  query AggregationsByLocation($from: DateTime!, $to: DateTime!, $type: String) {
    aggregationsByLocation(from: $from, to: $to, type: $type) {
      location
      avg
      min
      max
      count
      latestValue
      latestAt
    }
  }
`

const ByTypeQuery = gql`
  query AggregationsByType($from: DateTime!, $to: DateTime!, $location: String) {
    aggregationsByType(from: $from, to: $to, location: $location) {
      type
      avg
      min
      max
      count
      latestValue
      latestAt
    }
  }
`

type Metric = {
  avg: number | null
  min: number | null
  max: number | null
  count: number
  latestValue: number | null
  latestAt: string | null
}

type LocationData = {
  aggregationsByLocation: (Metric & { location: string })[]
}

type TypeData = {
  aggregationsByType: (Metric & { type: string })[]
}

type SummaryRow = Metric & {
  key: string
  label: string
  unit: string | null
}

function formatValue(value: number | null): string {
  return value === null ? '—' : formatNumber(value)
}

function SummaryFrame({
  id,
  title,
  labelHeader,
  interval,
  rows,
  loading,
  error,
  hint,
}: {
  id: string
  title: string
  labelHeader: string
  interval: ReadingInterval
  rows: SummaryRow[]
  loading: boolean
  error?: { message: string }
  hint?: string
}) {
  if (hint) {
    return (
      <section aria-labelledby={id}>
        <h2 id={id}>{title}</h2>
        <p className="status">{hint}</p>
      </section>
    )
  }

  const showLoading = interval.waiting || (interval.range !== null && loading && rows.length === 0)
  const showError = interval.error ?? (!showLoading && rows.length === 0 ? error : undefined)
  const empty = !showLoading && !showError && (interval.newestEmpty || rows.length === 0)

  return (
    <section className={id === 'by-location' ? 'panel-location' : 'panel-types'} aria-labelledby={id} aria-busy={showLoading}>
      <h2 id={id}>{title}</h2>
      {showLoading ? <p className="status">Loading</p> : null}
      {!showLoading && showError ? (
        <p className="status error" role="alert">
          Could not load the summary. {showError.message}
        </p>
      ) : null}
      {empty ? <p className="status">No readings</p> : null}
      {!showLoading && !showError && rows.length > 0 ? (
        <div className="table-wrap">
          {/* Phones lay the rows out as cards; explicit roles keep this a table for screen readers. */}
          <table className="summary-table" role="table">
            <thead role="rowgroup">
              <tr role="row">
                <th role="columnheader">{labelHeader}</th>
                <th role="columnheader" className="num">Average</th>
                <th role="columnheader" className="num">Minimum</th>
                <th role="columnheader" className="num">Maximum</th>
                <th role="columnheader" className="num">Count</th>
                <th role="columnheader" className="num">Latest</th>
              </tr>
            </thead>
            <tbody role="rowgroup">
              {rows.map((row) => (
                <tr role="row" key={row.key}>
                  <td role="cell" className="row-name">
                    {row.label}
                    {row.unit ? <span className="metric-unit">{row.unit}</span> : null}
                  </td>
                  <td role="cell" className="num" data-label="Average">{formatValue(row.avg)}</td>
                  <td role="cell" className="num" data-label="Minimum">{formatValue(row.min)}</td>
                  <td role="cell" className="num" data-label="Maximum">{formatValue(row.max)}</td>
                  <td role="cell" className="num" data-label="Count">{row.count}</td>
                  <td role="cell" className="num is-latest" data-label="Latest">
                    {formatValue(row.latestValue)}
                    {row.latestAt ? (
                      <time dateTime={row.latestAt}>{formatUtc(row.latestAt)}</time>
                    ) : null}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : null}
    </section>
  )
}

function useSummaryQuery<TData>(
  query: typeof ByLocationQuery,
  interval: ReadingInterval,
  extra: { location?: string | null; type?: string | null },
  skip = false,
) {
  return useQuery<TData>(
    query,
    interval.range && !skip
      ? {
          variables: {
            from: interval.range.from,
            to: interval.range.to,
            ...extra,
          },
          fetchPolicy: 'cache-and-network',
          notifyOnNetworkStatusChange: false,
        }
      : skipToken,
  )
}

export function LocationSummary({
  interval,
  filters,
}: {
  interval: ReadingInterval
  filters: ReadingFilters
}) {
  const type = optionalFilter(filters.type)
  // Without a type the average would mix energy, CO₂, humidity, and motion.
  const result = useSummaryQuery<LocationData>(ByLocationQuery, interval, { type }, type === null)
  const rows =
    result.data?.aggregationsByLocation.map((row) => ({
      ...row,
      key: row.location,
      label: row.location,
      unit: null,
    })) ?? []

  return (
    <SummaryFrame
      id="by-location"
      title="By location"
      labelHeader="Location"
      hint={type === null ? 'Choose a type above to compare rooms.' : undefined}
      interval={interval}
      rows={rows}
      loading={result.loading}
      error={result.error}
    />
  )
}

export function TypeSummary({
  interval,
  filters,
}: {
  interval: ReadingInterval
  filters: ReadingFilters
}) {
  const result = useSummaryQuery<TypeData>(ByTypeQuery, interval, {
    location: optionalFilter(filters.location),
  })
  const rows =
    result.data?.aggregationsByType.map((row) => ({
      ...row,
      key: row.type,
      label: metricLabel(row.type),
      unit: metricUnit(row.type),
    })) ?? []

  return (
    <SummaryFrame
      id="by-type"
      title="By type"
      labelHeader="Type"
      interval={interval}
      rows={rows}
      loading={result.loading}
      error={result.error}
    />
  )
}
