import { gql } from '@apollo/client'
import { useQuery } from '@apollo/client/react'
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

export default function LatestReadings({ filters }: { filters: ReadingFilters }) {
  const { loading, error, data } = useQuery<LatestReadingsData>(LatestReadingsQuery, {
    variables: { where: readingWhere(filters) },
    notifyOnNetworkStatusChange: false,
  })
  const rooms = data ? roomCards(pickLatest(data.readings.nodes)) : []
  const waiting = loading && data === undefined
  const failed = Boolean(error) && data === undefined

  return (
    <section className="panel-latest" aria-labelledby="latest" aria-busy={waiting}>
      <h2 id="latest">Latest</h2>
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
            <article className="room-card" key={room.location}>
              <h3>{room.location}</h3>
              <ul>
                {room.metrics.map((row) => (
                  <li key={row.id} className={row.type === 'motion' ? 'is-motion' : undefined}>
                    <span className="metric-name">
                      <MetricName type={row.type} />
                    </span>
                    <strong>{metricValue(row)}</strong>
                  </li>
                ))}
              </ul>
              {room.updatedAt ? <time dateTime={room.updatedAt}>{formatUtc(room.updatedAt)}</time> : null}
            </article>
          ))}
        </div>
      ) : null}
    </section>
  )
}
