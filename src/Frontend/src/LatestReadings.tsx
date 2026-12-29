import { gql } from '@apollo/client'
import { useQuery } from '@apollo/client/react'
import { useEffect, useRef, useState } from 'react'
import { changedMetricKeys, metricKey, snapshotValues } from './changedMetrics.ts'
import { formatMotion, formatNumber, formatUtc } from './labels.ts'
import { MetricName } from './MetricName.tsx'
import { pickLatest, type ReadingRow } from './pickLatest.ts'
import { readingPlaces, readingTypes, readingWhere, type ReadingFilters } from './readingFilters.ts'

const LatestReadingsQuery = gql`
  query LatestReadings($where: ReadingFilterInput) {
    readings(first: 100, order: [{ ingestedAt: DESC }], where: $where) {
      nodes {
        id
        location
        type
        value
        ingestedAt
      }
    }
  }
`

type LatestReadingsData = {
  readings: {
    nodes: ReadingRow[]
  }
}

type RoomCard = {
  location: string
  updatedAt: string
  metrics: ReadingRow[]
}

const highlightMs = 1400

function roomCards(rows: ReadingRow[]): RoomCard[] {
  const byPlace = new Map<string, ReadingRow[]>()
  for (const row of rows) {
    const list = byPlace.get(row.location) ?? []
    list.push(row)
    byPlace.set(row.location, list)
  }

  const knownPlaces = new Set<string>(readingPlaces)
  const orderedPlaces = [
    ...readingPlaces.filter((place) => byPlace.has(place)),
    ...[...byPlace.keys()].filter((place) => !knownPlaces.has(place)).sort(),
  ]

  return orderedPlaces.map((location) => {
    const metrics = byPlace.get(location) ?? []
    const ordered = [...metrics].sort(
      (left, right) => readingTypes.indexOf(left.type as (typeof readingTypes)[number])
        - readingTypes.indexOf(right.type as (typeof readingTypes)[number]),
    )
    const updatedAt = ordered.reduce(
      (latest, row) => (row.ingestedAt > latest ? row.ingestedAt : latest),
      ordered[0]?.ingestedAt ?? '',
    )
    return { location, updatedAt, metrics: ordered }
  })
}

function metricValue(row: ReadingRow): string {
  return row.type === 'motion' ? formatMotion(row.value) : formatNumber(row.value)
}

function placeTone(location: string): number {
  const index = (readingPlaces as readonly string[]).indexOf(location)
  return index < 0 ? 0 : index
}

export default function LatestReadings({ filters }: { filters: ReadingFilters }) {
  const { loading, error, data } = useQuery<LatestReadingsData>(LatestReadingsQuery, {
    variables: { where: readingWhere(filters) },
    // Live updates refresh only the open tab, so a reopened tab has to ask the server again.
    fetchPolicy: 'cache-and-network',
    notifyOnNetworkStatusChange: false,
  })
  const latest = data ? pickLatest(data.readings.nodes) : []
  const rooms = data ? roomCards(latest) : []
  const waiting = loading && data === undefined
  const failed = Boolean(error) && data === undefined
  const seen = useRef(new Map<string, number>())
  const highlightTimer = useRef<number | undefined>(undefined)
  const [changed, setChanged] = useState<ReadonlySet<string>>(new Set())

  useEffect(() => {
    return () => {
      if (highlightTimer.current !== undefined) {
        window.clearTimeout(highlightTimer.current)
      }
    }
  }, [])

  useEffect(() => {
    if (!data) {
      return
    }
    const next = snapshotValues(pickLatest(data.readings.nodes))
    const moved = changedMetricKeys(seen.current, next)
    for (const [key, value] of next) {
      seen.current.set(key, value)
    }
    if (moved.size === 0) {
      return
    }
    setChanged(moved)
    if (highlightTimer.current !== undefined) {
      window.clearTimeout(highlightTimer.current)
    }
    highlightTimer.current = window.setTimeout(() => {
      setChanged(new Set())
      highlightTimer.current = undefined
    }, highlightMs)
  }, [data])

  return (
    <section className="panel-latest" aria-labelledby="latest" aria-busy={waiting}>
      <h2 id="latest">Latest in each room</h2>
      {waiting ? <p className="status">Loading</p> : null}
      {failed ? (
        <p className="status error" role="alert">
          Could not load readings. {error?.message}
        </p>
      ) : null}
      {!waiting && !failed && data !== undefined && rooms.length === 0 ? (
        <p className="status">No readings</p>
      ) : null}
      {!waiting && !failed && rooms.length > 0 ? (
        <div className="room-grid">
          {rooms.map((room) => (
            <article className={`room-card place-${placeTone(room.location)}`} key={room.location}>
              <h3>{room.location}</h3>
              <ul>
                {room.metrics.map((row) => {
                  const key = metricKey(row.location, row.type)
                  return (
                    <li
                      key={row.type}
                      className={[
                        row.type === 'motion' ? 'is-motion' : '',
                        changed.has(key) ? 'is-changed' : '',
                      ]
                        .filter(Boolean)
                        .join(' ') || undefined}
                    >
                      <span className="metric-name">
                        <MetricName type={row.type} />
                      </span>
                      <strong>{metricValue(row)}</strong>
                    </li>
                  )
                })}
              </ul>
              {room.updatedAt ? <time dateTime={room.updatedAt}>{formatUtc(room.updatedAt)}</time> : null}
            </article>
          ))}
        </div>
      ) : null}
    </section>
  )
}
